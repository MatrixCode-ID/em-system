using Em.Api.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>
/// Writes processed messages to the history (<c>ta_PushMessage</c>, <c>ta_PushMessageDevice</c>). A failure to write
/// is logged as a warning and never affects sending.
/// </summary>
internal sealed class PushHistoryWriter(IDbContextFactory<ApiCoreContext> factory, ILogger<PushHistoryWriter> logger)
{
   /// <summary>The state of a finished message from its counts.</summary>
   public static PushMessageState StateOf(int devices, int sent) =>
      devices > 0 && sent == devices ? PushMessageState.Sent : sent > 0 ? PushMessageState.PartlySent : PushMessageState.Failed;

   /// <summary>A new history row; the caller fills the counts and the state.</summary>
   public static ta_PushMessage Row(PushQueueEntry entry, string target, string? userId) {
      var now = DateTime.UtcNow;
      return new ta_PushMessage {
         cPushMessageId = entry.MessageId, cPushMessageSource = Cut(entry.Source, 100), cPushMessageTargetKind = (int)entry.TargetKind,
         cPushMessageTarget = Cut(target, 255), cUserId = userId, cPushMessageTitle = Cut(entry.Title, 255), cPushMessageBody = entry.Body,
         cPushMessageNavigation = entry.HistoryNavigation(), cPushMessageQueuedAt = entry.QueuedAtUtc, ustamp = now, datestamp = now
      };
   }

   /// <summary>Writes a finished message and its device results in one transaction.</summary>
   public async Task WriteAsync(ta_PushMessage message, IReadOnlyCollection<PushDeviceOutcome> outcomes, CancellationToken ct) {
      Count(message, outcomes);
      message.cPushMessageState = message.cPushMessageState == 0 ? (int)StateOf(message.cPushMessageDeviceCount, message.cPushMessageSentCount) : message.cPushMessageState;
      message.cPushMessageFinishedAt ??= DateTime.UtcNow;
      await TryAsync(message.cPushMessageId, async db => {
         db.ta_PushMessages.Add(message);
         db.ta_PushMessageDevices.AddRange(Devices(message.cPushMessageId, outcomes));
         await db.SaveChangesAsync(ct);
      }, ct);
   }

   /// <summary>Writes the row of a broadcast that starts sending (state <see cref="PushMessageState.Sending"/>).</summary>
   public Task StartAsync(ta_PushMessage message, CancellationToken ct) {
      message.cPushMessageState = (int)PushMessageState.Sending;
      message.cPushMessageFinishedAt = null;
      return TryAsync(message.cPushMessageId, async db => {
         db.ta_PushMessages.Add(message);
         await db.SaveChangesAsync(ct);
      }, ct);
   }

   /// <summary>Adds the results of one batch of a broadcast and its running totals.</summary>
   public Task AppendAsync(ta_PushMessage message, IReadOnlyCollection<PushDeviceOutcome> outcomes, CancellationToken ct) =>
      TryAsync(message.cPushMessageId, async db => {
         db.ta_PushMessageDevices.AddRange(Devices(message.cPushMessageId, outcomes));
         await db.SaveChangesAsync(ct);
         await Totals(db, message, ct);
      }, ct);

   /// <summary>Sets the final totals, state and finish time of a broadcast.</summary>
   public Task FinishAsync(ta_PushMessage message, CancellationToken ct) {
      message.cPushMessageFinishedAt = DateTime.UtcNow;
      return TryAsync(message.cPushMessageId, db => Totals(db, message, ct), ct);
   }

   /// <summary>Adds the counts of <paramref name="outcomes"/> to the row.</summary>
   public static void Count(ta_PushMessage message, IReadOnlyCollection<PushDeviceOutcome> outcomes) {
      message.cPushMessageSentCount += outcomes.Count(o => o.Result == PushDeviceResult.Sent);
      message.cPushMessageRemovedCount += outcomes.Count(o => o.Result == PushDeviceResult.TokenRemoved);
      message.cPushMessageFailedCount += outcomes.Count(o => o.Result == PushDeviceResult.Failed);
   }

   private static Task Totals(ApiCoreContext db, ta_PushMessage message, CancellationToken ct) {
      var now = DateTime.UtcNow;
      return db.ta_PushMessages.Where(x => x.cPushMessageId == message.cPushMessageId).ExecuteUpdateAsync(s => s
         .SetProperty(x => x.cPushMessageState, message.cPushMessageState)
         .SetProperty(x => x.cPushMessageDeviceCount, message.cPushMessageDeviceCount)
         .SetProperty(x => x.cPushMessageSentCount, message.cPushMessageSentCount)
         .SetProperty(x => x.cPushMessageRemovedCount, message.cPushMessageRemovedCount)
         .SetProperty(x => x.cPushMessageFailedCount, message.cPushMessageFailedCount)
         .SetProperty(x => x.cPushMessageFinishedAt, message.cPushMessageFinishedAt)
         .SetProperty(x => x.ustamp, now), ct);
   }

   private static IEnumerable<ta_PushMessageDevice> Devices(string messageId, IEnumerable<PushDeviceOutcome> outcomes) {
      var now = DateTime.UtcNow;
      return outcomes.Select(o => new ta_PushMessageDevice {
         cPushMessageDeviceId = Ulid.NewUlid().ToString(), cPushMessageId = messageId, cPushDeviceId = o.Device.DeviceId,
         cPushMessageDeviceName = Cut(o.Device.DeviceName, 255), cPushMessageDeviceTokenTail = PushDevices.Tail(o.Device.Address),
         cPushMessageDeviceResult = (int)o.Result, cPushMessageDeviceError = o.Error is null ? null : Cut(o.Error, 100),
         cPushMessageDeviceAttempts = o.Attempts, ustamp = now, datestamp = now
      });
   }

   private async Task TryAsync(string messageId, Func<ApiCoreContext, Task> write, CancellationToken ct) {
      try {
         await using var db = await factory.CreateDbContextAsync(ct);
         await using var tx = await db.Database.BeginTransactionAsync(ct);
         await write(db);
         await tx.CommitAsync(ct);
      }
      catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) {
         logger.LogWarning(ex, "Writing push message {MessageId} to the history failed; sending is not affected.", messageId);
      }
   }

   private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];
}
