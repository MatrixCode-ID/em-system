using Em.Api.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>A device a message goes to, read from <c>ta_PushDevice</c> with its owner's account.</summary>
internal sealed record PushTarget(string DeviceId, string UserId, string Address, string DeviceName, string Account)
{
   /// <summary>Never prints the address.</summary>
   public override string ToString() => $"Push device {DeviceId} (…{PushDevices.Tail(Address)})";
}

/// <summary>What happened to a message on one device.</summary>
internal sealed record PushDeviceOutcome(PushTarget Device, PushDeviceResult Result, string? Error, int Attempts);

/// <summary>
/// Sends one notification to the devices of one user: multicast per 500 tokens, retries of temporary failures with a
/// growing pause, removal of tokens Firebase no longer knows, and the counters.
/// </summary>
internal sealed class PushDelivery(IPushTransport transport, IDbContextFactory<ApiCoreContext> factory, PushRuntime runtime, ILogger<PushDelivery> logger)
{
   /// <summary>Pause before the first retry; doubled for each next one.</summary>
   internal TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

   /// <summary>Reads the devices of one user, oldest registration first.</summary>
   public async Task<List<PushTarget>> DevicesOfUserAsync(string userId, CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      return await Targets(db, db.ta_PushDevices.Where(x => x.cUserId == userId)).ToListAsync(ct);
   }

   /// <summary>Joins device rows with their owner's account.</summary>
   internal static IQueryable<PushTarget> Targets(ApiCoreContext db, IQueryable<ta_PushDevice> devices) =>
      from d in devices
      join u in db.ta_Users on d.cUserId equals u.cUserId into users
      from u in users.DefaultIfEmpty()
      orderby d.cPushDeviceId
      select new PushTarget(d.cPushDeviceId, d.cUserId, d.cPushDeviceAddress, d.cPushDeviceName, u == null ? d.cUserId : u.cUserAccount);

   /// <summary>Sends <paramref name="notification"/> to <paramref name="devices"/>, which all belong to <paramref name="userId"/>.</summary>
   public async Task<List<PushDeviceOutcome>> SendAsync(PushCredentialMaterial credential, string userId, PushNotification notification,
      IReadOnlyList<PushTarget> devices, CancellationToken ct) {
      var message = new PushTransportMessage(notification.ToPayload(userId), string.IsNullOrWhiteSpace(notification.Tag) ? null : notification.Tag,
         runtime.Options.TimeToLive);
      var outcomes = new List<PushDeviceOutcome>(devices.Count);
      foreach (var chunk in devices.Chunk(FirebasePushTransport.MaxTokens)) outcomes.AddRange(await SendChunkAsync(credential, message, chunk, ct));

      var removed = outcomes.Where(o => o.Result == PushDeviceResult.TokenRemoved).Select(o => o.Device.DeviceId).ToArray();
      if (removed.Length > 0) {
         try {
            await using var db = await factory.CreateDbContextAsync(ct);
            await PushDevices.DeleteAsync(db, removed, ct);
         }
         catch (Exception ex) when (ex is not OperationCanceledException) {
            logger.LogWarning(ex, "Removing {Count} push devices that Firebase no longer knows failed; they are tried again on the next message.", removed.Length);
         }
      }
      var failed = outcomes.Where(o => o.Result == PushDeviceResult.Failed).ToList();
      runtime.CountSent(outcomes.Count(o => o.Result == PushDeviceResult.Sent));
      runtime.CountRemoved(removed.Length);
      runtime.CountFailed(failed.Count);
      if (failed.Count > 0) {
         var codes = string.Join(", ", failed.GroupBy(o => o.Error ?? "UNKNOWN").Select(g => $"{g.Key} ×{g.Count()}"));
         runtime.ReportError($"Firebase refused a message for {failed.Count} device(s): {codes}.");
      }
      return outcomes;
   }

   private async Task<List<PushDeviceOutcome>> SendChunkAsync(PushCredentialMaterial credential, PushTransportMessage message,
      IReadOnlyList<PushTarget> chunk, CancellationToken ct) {
      var done = new PushDeviceOutcome?[chunk.Count];
      var pending = Enumerable.Range(0, chunk.Count).ToList();
      var lastError = new string?[chunk.Count];
      var attempts = 1 + runtime.Options.RetryCount;
      for (var attempt = 1; attempt <= attempts && pending.Count > 0; attempt++) {
         if (attempt > 1) await Task.Delay(RetryDelay * Math.Pow(2, attempt - 2), ct);
         IReadOnlyList<PushTokenResult> results;
         try { results = await transport.SendAsync(credential, message, [.. pending.Select(i => chunk[i].Address)], ct); }
         catch (Exception ex) when (ex is not OperationCanceledException) {
            logger.LogWarning(ex, "The push transport failed for {Count} device(s).", pending.Count);
            results = Enumerable.Repeat(new PushTokenResult(PushTokenOutcome.Retry, "TRANSPORT"), pending.Count).ToArray();
         }
         var retry = new List<int>();
         for (var n = 0; n < pending.Count; n++) {
            var index = pending[n];
            var result = n < results.Count ? results[n] : new PushTokenResult(PushTokenOutcome.Retry, "NO_RESULT");
            lastError[index] = result.Error;
            switch (result.Outcome) {
               case PushTokenOutcome.Sent: done[index] = new(chunk[index], PushDeviceResult.Sent, null, attempt); break;
               case PushTokenOutcome.Unregistered: done[index] = new(chunk[index], PushDeviceResult.TokenRemoved, result.Error, attempt); break;
               case PushTokenOutcome.Failed: done[index] = new(chunk[index], PushDeviceResult.Failed, result.Error, attempt); break;
               default: retry.Add(index); break;
            }
         }
         pending = retry;
      }
      foreach (var index in pending) done[index] = new(chunk[index], PushDeviceResult.Failed, lastError[index], attempts);
      return [.. done.Select(o => o!)];
   }
}
