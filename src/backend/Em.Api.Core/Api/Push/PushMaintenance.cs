using Em.Api.Core.Models;
using Em.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>Removes devices that have not registered again for <see cref="PushServerOptions.InactiveDeviceDays"/>.</summary>
internal static class PushDeviceRetention
{
   /// <summary>Deletes the expired device rows and returns how many were removed.</summary>
   public static Task<int> RunAsync(ApiCoreContext db, int inactiveDays, DateTime nowUtc, CancellationToken ct) {
      var cutoff = nowUtc.AddDays(-inactiveDays);
      return db.ta_PushDevices.Where(x => x.cPushDeviceLastSeen < cutoff).ExecuteDeleteAsync(ct);
   }
}

/// <summary>Removes messages older than <see cref="PushServerOptions.HistoryDays"/> from the history, with their device results.</summary>
internal static class PushHistoryRetention
{
   /// <summary>Deletes the expired messages and returns how many were removed.</summary>
   /// <param name="db">Core context.</param>
   /// <param name="historyDays">Days a message is kept.</param>
   /// <param name="nowUtc">Current time.</param>
   /// <param name="keepMessageId">A message still being sent, which is never removed.</param>
   /// <param name="ct">Cancellation.</param>
   public static async Task<int> RunAsync(ApiCoreContext db, int historyDays, DateTime nowUtc, string? keepMessageId, CancellationToken ct) {
      var cutoff = nowUtc.AddDays(-historyDays);
      var keep = keepMessageId ?? "";
      var expired = db.ta_PushMessages.Where(x => x.cPushMessageQueuedAt < cutoff && x.cPushMessageId != keep);
      // The foreign key cascades, but the device rows are removed first so the result does not depend on it.
      await db.ta_PushMessageDevices.Where(d => expired.Any(m => m.cPushMessageId == d.cPushMessageId)).ExecuteDeleteAsync(ct);
      return await expired.ExecuteDeleteAsync(ct);
   }

   /// <summary>
   /// Finishes the broadcasts a previous run left in the state sending (the process stopped while sending). The queue
   /// lives in memory, so after a restart nothing can still be sending. The state follows the counts written so far and
   /// the finish time is the last progress of the row. Returns how many rows were finished.
   /// </summary>
   public static Task<int> FinishAbandonedAsync(ApiCoreContext db, CancellationToken ct) {
      const int sending = (int)PushMessageState.Sending;
      const int sent = (int)PushMessageState.Sent;
      const int partlySent = (int)PushMessageState.PartlySent;
      const int failed = (int)PushMessageState.Failed;
      return db.ta_PushMessages.Where(x => x.cPushMessageState == sending).ExecuteUpdateAsync(s => s
         .SetProperty(x => x.cPushMessageState, x =>
            x.cPushMessageSentCount > 0 && x.cPushMessageSentCount == x.cPushMessageDeviceCount ? sent
            : x.cPushMessageSentCount > 0 ? partlySent : failed)
         .SetProperty(x => x.cPushMessageFinishedAt, x => (DateTime?)x.ustamp), ct);
   }

   /// <summary>Deletes the whole history except <paramref name="keepMessageId"/> in one transaction and returns how many messages were removed.</summary>
   public static async Task<int> ClearAsync(ApiCoreContext db, string? keepMessageId, CancellationToken ct) {
      var keep = keepMessageId ?? "";
      await using var tx = await db.Database.BeginTransactionAsync(ct);
      await db.ta_PushMessageDevices.Where(d => d.cPushMessageId != keep).ExecuteDeleteAsync(ct);
      var removed = await db.ta_PushMessages.Where(m => m.cPushMessageId != keep).ExecuteDeleteAsync(ct);
      await tx.CommitAsync(ct);
      return removed;
   }
}

/// <summary>
/// Startup check and daily cleanup of push notifications. At startup the schema must exist, or the host does not
/// start, and broadcasts left as sending by a previous run are finished. Then, shortly after startup and once a day,
/// expired devices and history are removed.
/// </summary>
internal sealed class PushMaintenance(IDbContextFactory<ApiCoreContext> factory, PushRuntime runtime, IPushJobTracker jobs,
   ILogger<PushMaintenance> logger) : BackgroundService
{
   private static readonly TimeSpan FirstRun = TimeSpan.FromMinutes(1);
   private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

   public override async Task StartAsync(CancellationToken ct) {
      await using (var db = await factory.CreateDbContextAsync(ct)) {
         try {
            await EmSqlDialects.For(db).VerifySchemaAsync(db, new EmSchemaRequirement {
               Tables = ["ta_PushDevice", "ta_PushMessage", "ta_PushMessageDevice"],
               Views = ["vi_PushDevice"]
            }, "Push notification tables are missing.", ct);
            await db.ta_PushDevices.OrderBy(x => x.cPushDeviceId).FirstOrDefaultAsync(ct);
            await db.vi_PushDevices.OrderBy(x => x.cPushDeviceId).FirstOrDefaultAsync(ct);
            await db.ta_PushMessages.OrderBy(x => x.cPushMessageId).FirstOrDefaultAsync(ct);
            await db.ta_PushMessageDevices.OrderBy(x => x.cPushMessageDeviceId).FirstOrDefaultAsync(ct);
         }
         catch (Exception ex) {
            throw new InvalidOperationException($"Push notification schema is unavailable. Run {EmSqlDialects.TryFor(db)?.ScriptFolder}/tables/140-push.sql " +
               "and views/vi_PushDevice.sql on the core database, or remove AddPushNotifications() from the host.", ex);
         }
         try {
            var finished = await PushHistoryRetention.FinishAbandonedAsync(db, ct);
            if (finished > 0)
               logger.LogWarning("{Count} push broadcast(s) were still marked as sending from a previous run; they were finished with the counts recorded so far.", finished);
         }
         catch (Exception ex) when (ex is not OperationCanceledException) {
            logger.LogWarning(ex, "Finishing push broadcasts left as sending by a previous run failed.");
         }
      }
      await base.StartAsync(ct);
   }

   protected override async Task ExecuteAsync(CancellationToken ct) {
      var wait = FirstRun;
      while (!ct.IsCancellationRequested) {
         try { await Task.Delay(wait, ct); }
         catch (OperationCanceledException) { return; }
         wait = Interval;
         try {
            await using var db = await factory.CreateDbContextAsync(ct);
            var now = DateTime.UtcNow;
            var devices = await PushDeviceRetention.RunAsync(db, runtime.Options.InactiveDeviceDays, now, ct);
            var messages = await PushHistoryRetention.RunAsync(db, runtime.Options.HistoryDays, now, jobs.CurrentMessageId, ct);
            if (devices > 0 || messages > 0)
               logger.LogInformation("Push notification cleanup removed {Devices} inactive devices and {Messages} old messages.", devices, messages);
         }
         catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return;
         }
         catch (Exception ex) {
            logger.LogError(ex, "Push notification cleanup failed; it runs again tomorrow.");
         }
      }
   }
}
