using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.Push;

/// <summary>
/// Sending from Push Notification Manager: one device or one user now, bypassing the queue, with the result per
/// device; every device through a single broadcast entry in the queue.
/// </summary>
internal sealed class PushDispatcher(IDbContextFactory<ApiCoreContext> factory, IPushGate gate, PushBroadcaster broadcaster, PushDelivery delivery,
   PushHistoryWriter history, PushRuntime runtime)
{
   /// <summary>Target text of a broadcast in the queue and the history.</summary>
   public const string AllDevicesTarget = "All devices";

   /// <summary>Sends to one device now.</summary>
   /// <exception cref="ActionException">404 when the device does not exist.</exception>
   public async Task<PushSendReport> SendToDeviceAsync(string deviceId, PushNotification notification, CancellationToken ct) {
      PushTarget device;
      await using (var db = await factory.CreateDbContextAsync(ct))
         device = await PushDelivery.Targets(db, db.ta_PushDevices.Where(x => x.cPushDeviceId == deviceId)).SingleOrDefaultAsync(ct)
            ?? throw new ActionException("The push device was not found.", 404);
      var entry = PushQueueEntry.From(notification, PushTargetKind.Device, device.UserId, device.DeviceId);
      return await SendNowAsync(entry, DeviceTarget(device), device.UserId, [device], ct);
   }

   /// <summary>Sends to every device of one user now.</summary>
   /// <exception cref="ActionException">404 when the user does not exist.</exception>
   public async Task<PushSendReport> SendToUserNowAsync(string userId, PushNotification notification, CancellationToken ct) {
      string account;
      await using (var db = await factory.CreateDbContextAsync(ct))
         account = await db.ta_Users.Where(x => x.cUserId == userId).Select(x => x.cUserAccount).SingleOrDefaultAsync(ct)
            ?? throw new ActionException("The user was not found.", 404);
      var devices = await delivery.DevicesOfUserAsync(userId, ct);
      return await SendNowAsync(PushQueueEntry.From(notification, PushTargetKind.User, userId), account, userId, devices, ct);
   }

   /// <summary>Queues one message for every registered device.</summary>
   /// <exception cref="ActionException">409 while another broadcast is queued or running; 503 when the queue is full.</exception>
   public async Task<PushBroadcastQueued> QueueBroadcastAsync(PushNotification notification, string startedBy, CancellationToken ct) {
      var entry = PushQueueEntry.From(notification, PushTargetKind.AllDevices, null, startedBy: startedBy);
      var result = await broadcaster.TryQueueAsync(entry, ct);
      return result.Status switch {
         PushBroadcastStatus.Busy => throw new ActionException(PushBroadcaster.BusyMessage, 409),
         PushBroadcastStatus.QueueFull => throw new ActionException("The push queue is full. Try again later.", 503),
         _ => new PushBroadcastQueued { MessageId = result.MessageId, Users = result.Users, Devices = result.Devices }
      };
   }

   /// <summary>Target text of one device in the queue and the history: the account, then the device name.</summary>
   internal static string DeviceTarget(PushTarget device) =>
      device.DeviceName.Length == 0 ? device.Account : $"{device.Account} · {device.DeviceName}";

   private async Task<PushSendReport> SendNowAsync(PushQueueEntry entry, string target, string userId, IReadOnlyList<PushTarget> devices,
      CancellationToken ct) {
      var row = PushHistoryWriter.Row(entry, target, userId);
      row.cPushMessageDeviceCount = devices.Count;
      var report = new PushSendReport { MessageId = entry.MessageId };
      var state = await gate.ReadAsync(ct);
      if (state.Credential is null) {
         runtime.CountSkipped();
         row.cPushMessageState = (int)PushMessageState.Skipped;
         report.Skipped = true;
         report.Note = state.State == PushWorkerState.SkippingServiceOff
            ? "Not sent: the push notification service is switched off."
            : "Not sent: no service account key is configured.";
         await history.WriteAsync(row, [], ct);
         return report;
      }
      if (devices.Count == 0) report.Note = "The user has no registered device.";
      // The manager waits for this send, so the caller's cancellation does not cut a delivery in half.
      var outcomes = await delivery.SendAsync(state.Credential, userId, entry.ToNotification(), devices, CancellationToken.None);
      await history.WriteAsync(row, outcomes, CancellationToken.None);
      report.Devices = [.. outcomes.Select(o => new PushSendDeviceResult {
         PushDeviceId = o.Device.DeviceId, DeviceName = o.Device.DeviceName, Account = o.Device.Account,
         TokenTail = PushDevices.Tail(o.Device.Address), Result = o.Result, Error = o.Error
      })];
      return report;
   }
}
