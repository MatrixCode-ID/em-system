using Em.Api.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>
/// Sends the messages of the in-memory queue one at a time. While the service is switched off or no key is stored,
/// messages are counted and written to the history as skipped. The worker state is logged once at startup and each
/// time it changes, not once per message.
/// </summary>
internal sealed class PushSendWorker(PushQueue queue, IPushGate gate, PushDelivery delivery, PushHistoryWriter history, PushRuntime runtime,
   IDbContextFactory<ApiCoreContext> factory, ILogger<PushSendWorker> logger) : BackgroundService
{
   /// <summary>How often the state is checked while the queue is empty.</summary>
   private static readonly TimeSpan Idle = TimeSpan.FromMinutes(1);

   /// <summary>Devices read per page while a broadcast runs.</summary>
   internal const int BroadcastPage = FirebasePushTransport.MaxTokens;

   protected override async Task ExecuteAsync(CancellationToken ct) {
      // Let the host finish starting (the feature switches are registered when the application is built).
      try { await Task.Delay(TimeSpan.FromSeconds(2), ct); }
      catch (OperationCanceledException) { return; }
      await ObserveAsync(ct);
      while (!ct.IsCancellationRequested) {
         PushQueueEntry? entry;
         try { entry = await queue.TakeAsync(Idle, ct); }
         catch (OperationCanceledException) { return; }
         if (entry is null) {
            await ObserveAsync(ct);
            continue;
         }
         try { await ProcessAsync(entry, ct); }
         catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
         catch (Exception ex) {
            logger.LogError(ex, "Sending push message {MessageId} failed.", entry.MessageId);
            runtime.ReportError("Sending a queued message failed: " + ex.GetType().Name);
         }
         finally {
            queue.Finish(entry);
            if (entry.TargetKind == PushTargetKind.AllDevices) {
               queue.ReleaseBroadcast(entry.MessageId);
               runtime.UpdateBroadcast(entry.MessageId, s => s.FinishedAtUtc ??= DateTime.UtcNow);
            }
         }
      }
   }

   /// <summary>Sends one queued entry; internal so that tests can run it without the hosted loop.</summary>
   internal Task ProcessAsync(PushQueueEntry entry, CancellationToken ct) =>
      entry.TargetKind == PushTargetKind.AllDevices ? BroadcastAsync(entry, ct) : UserAsync(entry, ct);

   private async Task ObserveAsync(CancellationToken ct) {
      try { await gate.ReadAsync(ct); }
      catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
      catch (Exception ex) { logger.LogWarning(ex, "Reading the push notification state failed."); }
   }

   private async Task UserAsync(PushQueueEntry entry, CancellationToken ct) {
      var userId = entry.UserId!;
      var devices = await delivery.DevicesOfUserAsync(userId, ct);
      string account;
      await using (var db = await factory.CreateDbContextAsync(ct))
         account = await db.ta_Users.Where(x => x.cUserId == userId).Select(x => x.cUserAccount).SingleOrDefaultAsync(ct) ?? userId;
      var row = PushHistoryWriter.Row(entry, account, userId);
      row.cPushMessageDeviceCount = devices.Count;
      var state = await gate.ReadAsync(ct);
      if (state.Credential is null) {
         runtime.CountSkipped();
         row.cPushMessageState = (int)PushMessageState.Skipped;
         await history.WriteAsync(row, [], ct);
         return;
      }
      queue.Progress(0, devices.Count, 0);
      var outcomes = await delivery.SendAsync(state.Credential, userId, entry.ToNotification(), devices, ct);
      queue.Progress(outcomes.Count, devices.Count, outcomes.Count(o => o.Result != PushDeviceResult.Sent));
      await history.WriteAsync(row, outcomes, ct);
   }

   private async Task BroadcastAsync(PushQueueEntry entry, CancellationToken ct) {
      int total;
      await using (var db = await factory.CreateDbContextAsync(ct)) total = await db.ta_PushDevices.CountAsync(ct);
      var row = PushHistoryWriter.Row(entry, PushDispatcher.AllDevicesTarget, null);
      row.cPushMessageDeviceCount = total;
      var state = await gate.ReadAsync(ct);
      if (state.Credential is null) {
         runtime.CountSkipped();
         row.cPushMessageState = (int)PushMessageState.Skipped;
         await history.WriteAsync(row, [], ct);
         return;
      }
      await history.StartAsync(row, ct);
      var notification = entry.ToNotification();
      var processed = 0;
      var notSent = 0;
      var after = "";
      while (true) {
         List<PushTarget> page;
         await using (var db = await factory.CreateDbContextAsync(ct)) {
            var last = after;
            page = await PushDelivery.Targets(db, db.ta_PushDevices.Where(x => string.Compare(x.cPushDeviceId, last) > 0)).Take(BroadcastPage).ToListAsync(ct);
         }
         if (page.Count == 0) break;
         after = page[^1].DeviceId;
         var outcomes = new List<PushDeviceOutcome>(page.Count);
         // Grouped per user so that em.user names the real recipient of every device.
         foreach (var user in page.GroupBy(x => x.UserId))
            outcomes.AddRange(await delivery.SendAsync(state.Credential, user.Key, notification, [.. user], ct));
         processed += outcomes.Count;
         notSent += outcomes.Count(o => o.Result != PushDeviceResult.Sent);
         // Devices registered while the broadcast runs are sent too; the total grows with them.
         row.cPushMessageDeviceCount = Math.Max(total, processed);
         PushHistoryWriter.Count(row, outcomes);
         await history.AppendAsync(row, outcomes, ct);
         queue.Progress(processed, row.cPushMessageDeviceCount, notSent);
         runtime.UpdateBroadcast(entry.MessageId, s => {
            s.Devices = row.cPushMessageDeviceCount;
            s.Sent = row.cPushMessageSentCount;
            s.Removed = row.cPushMessageRemovedCount;
            s.Failed = row.cPushMessageFailedCount;
         });
      }
      row.cPushMessageDeviceCount = processed;
      row.cPushMessageState = (int)PushHistoryWriter.StateOf(processed, row.cPushMessageSentCount);
      await history.FinishAsync(row, ct);
      runtime.UpdateBroadcast(entry.MessageId, s => { s.Devices = processed; s.FinishedAtUtc = DateTime.UtcNow; });
   }
}
