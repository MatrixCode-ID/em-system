using Em.Api.Core.Models;

namespace Em.Api.Core.Push;

/// <summary>Whether a broadcast was queued.</summary>
internal enum PushBroadcastStatus
{
   /// <summary>Queued; the send worker takes it in turn.</summary>
   Queued,
   /// <summary>Refused: another broadcast is queued or being sent.</summary>
   Busy,
   /// <summary>Refused: the queue is full; counted as dropped.</summary>
   QueueFull
}

/// <summary>Outcome of queuing a broadcast, with the devices and users counted when it was queued.</summary>
internal sealed record PushBroadcastResult(PushBroadcastStatus Status, string MessageId, int Users, int Devices);

/// <summary>
/// Queues a message for every device through the single broadcast slot. Shared by the manager action and by
/// <see cref="IPushNotification"/>, so a broadcast started by either refuses the other while it runs.
/// </summary>
internal sealed class PushBroadcaster(PushQueue queue, PushRuntime runtime, IPushDeviceDirectory devices)
{
   /// <summary>Message the manager and the async host calls give when another broadcast runs.</summary>
   public const string BusyMessage = "A message for every device is already queued or being sent. Wait until it has finished.";

   /// <summary>Queues <paramref name="entry"/>, counting the devices synchronously.</summary>
   public PushBroadcastResult TryQueue(PushQueueEntry entry) {
      if (!queue.TryReserveBroadcast(entry.MessageId)) return new(PushBroadcastStatus.Busy, entry.MessageId, 0, 0);
      try {
         var (users, count) = devices.Count();
         return Complete(entry, users, count);
      }
      catch {
         Abandon(entry);
         throw;
      }
   }

   /// <summary>Queues <paramref name="entry"/>, counting the devices asynchronously.</summary>
   public async Task<PushBroadcastResult> TryQueueAsync(PushQueueEntry entry, CancellationToken ct) {
      if (!queue.TryReserveBroadcast(entry.MessageId)) return new(PushBroadcastStatus.Busy, entry.MessageId, 0, 0);
      try {
         var (users, count) = await devices.CountAsync(ct);
         return Complete(entry, users, count);
      }
      catch {
         Abandon(entry);
         throw;
      }
   }

   private PushBroadcastResult Complete(PushQueueEntry entry, int users, int count) {
      runtime.SetBroadcast(new PushBroadcastSummary {
         MessageId = entry.MessageId, StartedBy = entry.StartedBy ?? "", QueuedAtUtc = entry.QueuedAtUtc, Users = users, Devices = count
      });
      if (!queue.TryEnqueue(entry)) {
         runtime.CountDropped();
         Abandon(entry);
         return new(PushBroadcastStatus.QueueFull, entry.MessageId, users, count);
      }
      runtime.CountEnqueued();
      return new(PushBroadcastStatus.Queued, entry.MessageId, users, count);
   }

   private void Abandon(PushQueueEntry entry) {
      queue.ReleaseBroadcast(entry.MessageId);
      runtime.UpdateBroadcast(entry.MessageId, s => s.FinishedAtUtc = DateTime.UtcNow);
   }
}
