using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.Push;

/// <summary>
/// Sends from the manager. No transport is wired yet: every message is counted as skipped and nothing is sent.
/// </summary>
internal sealed class PushDispatcher(IDbContextFactory<ApiCoreContext> factory, PushRuntime runtime)
{
   /// <summary>Target text of a broadcast in the queue and the history.</summary>
   public const string AllDevicesTarget = "All devices";

   private const string NoTransport = "Sending is not available on this server.";

   public async Task<PushSendReport> SendToDeviceAsync(string deviceId, PushNotification notification, CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      if (!await db.ta_PushDevices.AnyAsync(x => x.cPushDeviceId == deviceId, ct)) throw new ActionException("The push device was not found.", 404);
      runtime.CountSkipped();
      return new PushSendReport { MessageId = Ulid.NewUlid().ToString(), Skipped = true, Note = NoTransport };
   }

   public async Task<PushSendReport> SendToUserNowAsync(string userId, PushNotification notification, CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      if (!await db.ta_Users.AnyAsync(x => x.cUserId == userId, ct)) throw new ActionException("The user was not found.", 404);
      runtime.CountSkipped();
      return new PushSendReport { MessageId = Ulid.NewUlid().ToString(), Skipped = true, Note = NoTransport };
   }

   public async Task<PushBroadcastQueued> QueueBroadcastAsync(PushNotification notification, string startedBy, CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      var devices = await db.ta_PushDevices.CountAsync(ct);
      var users = await db.ta_PushDevices.Select(x => x.cUserId).Distinct().CountAsync(ct);
      runtime.CountSkipped();
      return new PushBroadcastQueued { MessageId = Ulid.NewUlid().ToString(), Users = users, Devices = devices };
   }
}
