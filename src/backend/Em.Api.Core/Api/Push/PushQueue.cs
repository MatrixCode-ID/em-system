using System.Threading.Channels;
using Em.Api.Core.Models;

namespace Em.Api.Core.Push;

/// <summary>A message waiting in the in-memory queue or being sent. Copied from the caller's notification when queued.</summary>
internal sealed class PushQueueEntry
{
   public string MessageId { get; init; } = Ulid.NewUlid().ToString();
   public DateTime QueuedAtUtc { get; init; } = DateTime.UtcNow;
   public string Source { get; init; } = "";
   public PushTargetKind TargetKind { get; init; } = PushTargetKind.User;
   /// <summary>Target user of a user message, or owner of the device of a device message; <c>null</c> for a broadcast.</summary>
   public string? UserId { get; init; }
   /// <summary>Target device of a device message; <c>null</c> otherwise.</summary>
   public string? DeviceId { get; init; }
   public string Title { get; init; } = "";
   public string Body { get; init; } = "";
   public string? Navigation { get; init; }
   public string? NavigationArgument { get; init; }
   public string? Tag { get; init; }
   public IReadOnlyDictionary<string, string> Data { get; init; } = new Dictionary<string, string>();
   /// <summary>Account that started a broadcast.</summary>
   public string? StartedBy { get; init; }

   /// <summary>Copies a module's notification for one user; the caller may change its object afterwards.</summary>
   public static PushQueueEntry ForUser(string userId, PushNotification notification) => From(notification, PushTargetKind.User, userId);

   /// <summary>Copies <paramref name="notification"/> for any target; the caller may change its object afterwards.</summary>
   /// <param name="notification">The validated notification.</param>
   /// <param name="kind">Who the message goes to.</param>
   /// <param name="userId">Target user, or owner of <paramref name="deviceId"/>; <c>null</c> for a broadcast.</param>
   /// <param name="deviceId">Target device of a device message.</param>
   /// <param name="startedBy">Account or source that started a broadcast.</param>
   public static PushQueueEntry From(PushNotification notification, PushTargetKind kind, string? userId, string? deviceId = null, string? startedBy = null) => new() {
      Source = (notification.Source ?? "").Trim(), TargetKind = kind, UserId = userId, DeviceId = deviceId, StartedBy = startedBy,
      Title = notification.Title, Body = notification.Body, Navigation = Blank(notification.Navigation),
      NavigationArgument = Blank(notification.NavigationArgument), Tag = Blank(notification.Tag),
      Data = new Dictionary<string, string>(notification.Data, StringComparer.Ordinal)
   };

   /// <summary>The notification this entry was made from, for building the payload of one user.</summary>
   public PushNotification ToNotification() => new() {
      Title = Title, Body = Body, Navigation = Navigation, NavigationArgument = NavigationArgument, Tag = Tag, Source = Source,
      Data = new Dictionary<string, string>(Data, StringComparer.Ordinal)
   };

   /// <summary>The tap navigation stored in the history: <c>em.nav</c>, then <c>em.arg</c> after a space.</summary>
   public string? HistoryNavigation() {
      if (Navigation is null) return null;
      var text = NavigationArgument is null ? Navigation : Navigation + " " + NavigationArgument;
      return text.Length <= 255 ? text : text[..255];
   }

   private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>Knows the message being sent, so the history cleanups leave it alone.</summary>
internal interface IPushJobTracker
{
   /// <summary>History id of the message being sent now, or <c>null</c>.</summary>
   string? CurrentMessageId { get; }
}

/// <summary>
/// The bounded in-memory send queue (<see cref="PushServerOptions.QueueCapacity"/>), with a mirror of the waiting
/// entries and the job being sent so that the manager can list them. One reader, the send worker. Lost on restart.
/// </summary>
internal sealed class PushQueue : IPushJobTracker
{
   private readonly object _gate = new();
   private readonly Channel<PushQueueEntry> _channel;
   private readonly LinkedList<PushQueueEntry> _waiting = new();
   private PushQueueEntry? _current;
   private PushQueueJob? _job;
   private string? _broadcastId;

   public PushQueue(PushServerOptions options) {
      Capacity = options.QueueCapacity;
      _channel = Channel.CreateBounded<PushQueueEntry>(new BoundedChannelOptions(Capacity) {
         SingleReader = true, FullMode = BoundedChannelFullMode.Wait
      });
   }

   public int Capacity { get; }

   public string? CurrentMessageId { get { lock (_gate) return _current?.MessageId; } }

   /// <summary>Adds an entry; <c>false</c> when the queue is full.</summary>
   public bool TryEnqueue(PushQueueEntry entry) {
      lock (_gate) {
         if (!_channel.Writer.TryWrite(entry)) return false;
         _waiting.AddLast(entry);
         return true;
      }
   }

   /// <summary>Reserves the single broadcast slot; <c>false</c> while another broadcast is queued or running.</summary>
   public bool TryReserveBroadcast(string messageId) {
      lock (_gate) {
         if (_broadcastId is not null) return false;
         _broadcastId = messageId;
         return true;
      }
   }

   /// <summary>Frees the broadcast slot of <paramref name="messageId"/>.</summary>
   public void ReleaseBroadcast(string messageId) {
      lock (_gate) if (_broadcastId == messageId) _broadcastId = null;
   }

   /// <summary>Waits for the next entry and marks it as the one being sent; <c>null</c> when the wait timed out.</summary>
   public async Task<PushQueueEntry?> TakeAsync(TimeSpan wait, CancellationToken ct) {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(wait);
      try {
         if (!await _channel.Reader.WaitToReadAsync(timeout.Token)) return null;
      }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
         return null;
      }
      lock (_gate) {
         if (!_channel.Reader.TryRead(out var entry)) return null;
         _waiting.Remove(entry);
         _current = entry;
         _job = new PushQueueJob { MessageId = entry.MessageId, Title = entry.Title, TargetKind = entry.TargetKind };
         return entry;
      }
   }

   /// <summary>Updates the progress of the job being sent.</summary>
   public void Progress(int processed, int total, int failed) {
      lock (_gate) {
         if (_job is null) return;
         _job.Processed = processed;
         _job.Total = total;
         _job.Failed = failed;
      }
   }

   /// <summary>Marks the job being sent as finished.</summary>
   public void Finish(PushQueueEntry entry) {
      lock (_gate) {
         if (_current != entry) return;
         _current = null;
         _job = null;
      }
   }

   /// <summary>The job being sent and the waiting entries, copied under the lock.</summary>
   public (PushQueueEntry? Current, PushQueueJob? Job, PushQueueEntry[] Waiting) Snapshot() {
      lock (_gate) {
         var job = _job is null ? null : new PushQueueJob {
            MessageId = _job.MessageId, Title = _job.Title, TargetKind = _job.TargetKind, Processed = _job.Processed, Total = _job.Total, Failed = _job.Failed
         };
         return (_current, job, [.. _waiting]);
      }
   }
}
