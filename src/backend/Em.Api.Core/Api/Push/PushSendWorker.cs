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

   /// <summary>
   /// Sends a message for one user, or for one device when <see cref="PushQueueEntry.DeviceId"/> is set. A device
   /// removed, or registered by another user, after the message was queued is not sent to: the history row is failed
   /// with no device, so a message never reaches another user than the one it was queued for.
   /// </summary>
   private async Task UserAsync(PushQueueEntry entry, CancellationToken ct) {
      var userId = entry.UserId!;
      List<PushTarget> devices;
      string account;
      await using (var db = await factory.CreateDbContextAsync(ct)) {
         devices = entry.DeviceId is { } deviceId
            ? await PushDelivery.Targets(db, db.ta_PushDevices.Where(x => x.cPushDeviceId == deviceId && x.cUserId == userId)).ToListAsync(ct)
            : await PushDelivery.Targets(db, db.ta_PushDevices.Where(x => x.cUserId == userId)).ToListAsync(ct);
         account = await db.ta_Users.Where(x => x.cUserId == userId).Select(x => x.cUserAccount).SingleOrDefaultAsync(ct) ?? userId;
      }
      var target = entry.DeviceId is not null && devices.Count == 1 ? PushDispatcher.DeviceTarget(devices[0]) : account;
      var row = PushHistoryWriter.Row(entry, target, userId);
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

   /// <summary>
   /// Sends a broadcast page by page. Before each page and each user of a page the gate is read again: when the service
   /// was switched off or the key was replaced or removed meanwhile, the broadcast stops. The devices not reached get
   /// no device row; the device count keeps the devices addressed, so the message ends as partly sent, or as skipped
   /// (one skipped message in the counters) when nothing was processed. A broadcast aborted by an error or by shutdown
   /// is finished in the history with the counts so far, never left as sending.
   /// </summary>
   private async Task BroadcastAsync(PushQueueEntry entry, CancellationToken ct) {
      int total;
      await using (var db = await factory.CreateDbContextAsync(ct)) total = await db.ta_PushDevices.CountAsync(ct);
      var row = PushHistoryWriter.Row(entry, PushDispatcher.AllDevicesTarget, null);
      row.cPushMessageDeviceCount = total;
      var state = await gate.ReadAsync(ct);
      if (state.Credential is not { } credential) {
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
      var stopped = false;
      // Results sent but not counted yet, and results counted whose device rows are not written yet.
      var unsaved = new List<PushDeviceOutcome>();
      var unwritten = new List<PushDeviceOutcome>();

      // Counts the new results and adds them to the history and the progress.
      async Task SaveAsync(CancellationToken token) {
         if (unsaved.Count > 0) {
            processed += unsaved.Count;
            notSent += unsaved.Count(o => o.Result != PushDeviceResult.Sent);
            // Devices registered while the broadcast runs are sent too; the total grows with them.
            row.cPushMessageDeviceCount = Math.Max(row.cPushMessageDeviceCount, processed);
            PushHistoryWriter.Count(row, unsaved);
            unwritten.AddRange(unsaved);
            unsaved.Clear();
         }
         if (unwritten.Count == 0) return;
         await history.AppendAsync(row, unwritten, token);
         unwritten.Clear();
         queue.Progress(processed, row.cPushMessageDeviceCount, notSent);
         runtime.UpdateBroadcast(entry.MessageId, s => {
            s.Devices = row.cPushMessageDeviceCount;
            s.Sent = row.cPushMessageSentCount;
            s.Removed = row.cPushMessageRemovedCount;
            s.Failed = row.cPushMessageFailedCount;
         });
      }

      try {
         while (!stopped) {
            List<PushTarget> page;
            await using (var db = await factory.CreateDbContextAsync(ct)) {
               var last = after;
               page = await PushDelivery.Targets(db, db.ta_PushDevices.Where(x => string.Compare(x.cPushDeviceId, last) > 0)).Take(BroadcastPage).ToListAsync(ct);
            }
            if (page.Count == 0) break;
            after = page[^1].DeviceId;
            // Grouped per user so that em.user names the real recipient of every device.
            foreach (var user in page.GroupBy(x => x.UserId)) {
               if (!await IsCurrentAsync(credential, ct)) {
                  stopped = true;
                  break;
               }
               unsaved.AddRange(await delivery.SendAsync(credential, user.Key, notification, [.. user], ct));
            }
            await SaveAsync(ct);
         }
      }
      catch {
         // Shutdown or an error: keep what was sent and close the row, so it does not stay "sending" forever.
         try {
            await SaveAsync(CancellationToken.None);
            row.cPushMessageState = (int)PushHistoryWriter.StateOf(row.cPushMessageDeviceCount, row.cPushMessageSentCount);
            await history.FinishAsync(row, CancellationToken.None);
            runtime.UpdateBroadcast(entry.MessageId, s => s.FinishedAtUtc = DateTime.UtcNow);
         }
         catch (Exception finishing) {
            logger.LogWarning(finishing, "Closing the history row of the aborted broadcast {MessageId} failed.", entry.MessageId);
         }
         throw;
      }

      if (stopped) {
         logger.LogWarning("Broadcast {MessageId} stopped after {Processed} of {Devices} devices: the push service was switched off or its key changed.",
            entry.MessageId, processed, row.cPushMessageDeviceCount);
         runtime.ReportError($"A broadcast stopped after {processed} of {row.cPushMessageDeviceCount} devices because the service was switched off or its key changed.");
         if (processed == 0) runtime.CountSkipped();
         row.cPushMessageState = (int)(processed == 0
            ? PushMessageState.Skipped
            : PushHistoryWriter.StateOf(row.cPushMessageDeviceCount, row.cPushMessageSentCount));
      }
      else {
         row.cPushMessageDeviceCount = processed;
         row.cPushMessageState = (int)PushHistoryWriter.StateOf(processed, row.cPushMessageSentCount);
      }
      // Not cancelled by shutdown: the row must not stay "sending" once everything was sent.
      await history.FinishAsync(row, CancellationToken.None);
      runtime.UpdateBroadcast(entry.MessageId, s => { s.Devices = row.cPushMessageDeviceCount; s.FinishedAtUtc = DateTime.UtcNow; });
   }

   /// <summary>Whether the service is still on and <paramref name="credential"/> is still the stored key.</summary>
   private async Task<bool> IsCurrentAsync(PushCredentialMaterial credential, CancellationToken ct) =>
      (await gate.ReadAsync(ct)).Credential is { } current && current.Revision == credential.Revision;
}
