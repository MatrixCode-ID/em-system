using Em.Api.Core.Log.Audit;
using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Em.Api.Core;

/// <summary>
/// Device registration for the signed-in user and the Push Notification Manager actions. Registered by
/// <c>builder.AddPushNotifications()</c>; without it the actions do not exist and clients receive 404.
/// </summary>
[Module(Defaults.AdministrativeToolsModuleName)]
public sealed class PushNotificationServices : ServicesBase, IPushNotificationServices
{
   private const int MaxPageSize = 200;
   private readonly IDbContextFactory<ApiCoreContext> _factory;
   private readonly PushSettingsStore _settings;
   private readonly IPushKeyValidator _validator;
   private readonly IPushGate _gate;
   private readonly PushRuntime _runtime;
   private readonly PushQueue _queue;
   private readonly PushDispatcher _dispatcher;

   /// <summary>Creates the service in the request scope.</summary>
   public PushNotificationServices(IServiceProvider services) : this(services.GetRequiredService<IDbContextFactory<ApiCoreContext>>(),
      services.GetRequiredService<PushSettingsStore>(), services.GetRequiredService<IPushKeyValidator>(), services.GetRequiredService<IPushGate>(),
      services.GetRequiredService<PushRuntime>(), services.GetRequiredService<PushQueue>(), services.GetRequiredService<PushDispatcher>()) { }

   internal PushNotificationServices(IDbContextFactory<ApiCoreContext> factory, PushSettingsStore settings, IPushKeyValidator validator,
      IPushGate gate, PushRuntime runtime, PushQueue queue, PushDispatcher dispatcher) {
      _factory = factory;
      _settings = settings;
      _validator = validator;
      _gate = gate;
      _runtime = runtime;
      _queue = queue;
      _dispatcher = dispatcher;
   }

   private string Caller => Request.cUserAccount ?? CallerUserId ?? "";

   #region Devices of the caller

   /// <inheritdoc />
   [PostAction]
   public async Task PostMeta_PushDeviceRegister(PushDeviceRegistration registration) {
      var userId = await RequireStoredUserAsync();
      var normalized = PushDevices.Normalize(registration);
      for (var attempt = 1; ; attempt++) {
         try {
            await using var db = await _factory.CreateDbContextAsync(AbortToken);
            await PushDevices.RegisterAsync(db, userId, normalized, DateTime.UtcNow, AbortToken);
            return;
         }
         // Two registrations of the same installation or token at the same moment: the loser simply tries again.
         catch (Exception ex) when (attempt < 3 && (Em.Api.Shared.EmDbErrors.IsDeadlock(ex) || Em.Api.Shared.EmDbErrors.IsUniqueConflict(ex))) {
            await Task.Delay(50 * attempt, AbortToken);
         }
      }
   }

   /// <inheritdoc />
   [PostAction]
   public async Task PostMeta_PushDeviceUnregister(PushDeviceUnregistration registration) {
      var userId = await RequireStoredUserAsync();
      if (registration is null || (string.IsNullOrWhiteSpace(registration.InstallId) && string.IsNullOrWhiteSpace(registration.Address)))
         throw new ActionException("The installation id or the device address is required.", 400);
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      await PushDevices.UnregisterAsync(db, userId, registration.InstallId, registration.Address, AbortToken);
   }

   private async Task<string> RequireStoredUserAsync() {
      var userId = CallerUserId;
      if (string.IsNullOrEmpty(userId) || userId is Defaults.DebuggerUserId or Defaults.AdminUserId)
         throw new ActionException("Built-in system accounts cannot register devices for push notifications.", 400);
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      var state = await db.ta_Users.Where(x => x.cUserId == userId).Select(x => (UserState?)x.cUserState).SingleOrDefaultAsync(AbortToken);
      if (state is null) throw new ActionException("Only stored user accounts can register devices for push notifications.", 400);
      if (state != UserState.Active) throw new ActionException("Only active user accounts can register devices for push notifications.", 400);
      return userId;
   }

   #endregion

   #region Manager: key and status

   /// <inheritdoc />
   [GetAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushStatusInfo> GetMeta_PushStatus() => await StatusAsync(await _settings.ReadAsync(AbortToken));

   /// <inheritdoc />
   [PostAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushStatusInfo> PostGetMeta_PushCredentialSave(PushCredentialUpload upload) {
      if (upload is null) throw new ActionException("The service account key is required.", 400);
      var account = PushServiceAccount.Parse(upload.Json);
      await _validator.ValidateAsync(account, upload.Json, AbortToken);
      var saved = await _settings.SaveAsync(account, upload.Json, upload.ExpectedRevision, Caller, AbortToken);
      _gate.Invalidate(saved.Revision);
      await AuditSystemAsync(SystemAuditCatalog.Push, "key", "key.saved", $"Saved the push service account key of project {account.ProjectId}", "settings",
         new { projectId = account.ProjectId, clientEmail = account.ClientEmail, privateKeyId = account.PrivateKeyId, revision = saved.Revision });
      return await StatusAsync(saved);
   }

   /// <inheritdoc />
   [PostAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushStatusInfo> PostGetMeta_PushCredentialDelete(long expectedRevision) {
      var saved = await _settings.DeleteAsync(expectedRevision, Caller, AbortToken);
      _gate.Invalidate(saved.Revision);
      await AuditSystemAsync(SystemAuditCatalog.Push, "key", "key.removed", "Removed the push service account key", "settings", new { revision = saved.Revision });
      return await StatusAsync(saved);
   }

   private async Task<PushStatusInfo> StatusAsync(PushSettingsDocument document) {
      var state = await _gate.ReadAsync(AbortToken);
      var status = new PushStatusInfo {
         Configured = state.Credential is not null,
         ServiceEnabled = state.State != PushWorkerState.SkippingServiceOff,
         ProjectId = document.ProjectId, ClientEmail = document.ClientEmail, PrivateKeyId = document.PrivateKeyId,
         Revision = document.Revision, UpdatedBy = document.UpdatedBy, UpdatedAtUtc = document.UpdatedAt
      };
      // While the service is off the key is not read; the stored document still tells whether one exists.
      if (state.State == PushWorkerState.SkippingServiceOff) status.Configured = document.Configured;
      _runtime.Fill(status);
      return status;
   }

   #endregion

   #region Manager: devices

   /// <inheritdoc />
   [GetAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushDevicePage> GetMeta_PushDevices(string? search, int page, int pageSize) {
      CheckPage(page, pageSize);
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      var query = db.vi_PushDevices.AsQueryable();
      var text = search?.Trim();
      if (!string.IsNullOrEmpty(text))
         query = query.Where(x => x.cvUserAccount.Contains(text) || (x.cvUserName != null && x.cvUserName.Contains(text)) || x.cPushDeviceName.Contains(text));
      return new PushDevicePage {
         Total = await query.CountAsync(AbortToken),
         AllDevices = await db.vi_PushDevices.CountAsync(AbortToken),
         Items = await query.OrderByDescending(x => x.cPushDeviceLastSeen).ThenBy(x => x.cPushDeviceId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(AbortToken)
      };
   }

   /// <inheritdoc />
   [PostAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task PostMeta_PushDeviceDelete(string pushDeviceId) {
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      var row = await db.ta_PushDevices.SingleOrDefaultAsync(x => x.cPushDeviceId == pushDeviceId, AbortToken)
         ?? throw new ActionException("The push device was not found.", 404);
      await db.ta_PushDevices.Where(x => x.cPushDeviceId == pushDeviceId).ExecuteDeleteAsync(AbortToken);
      var account = await db.ta_Users.Where(x => x.cUserId == row.cUserId).Select(x => x.cUserAccount).SingleOrDefaultAsync(AbortToken);
      await AuditSystemAsync(SystemAuditCatalog.Push, pushDeviceId, "device.deleted",
         $"Deleted push device '{row.cPushDeviceName}' of {account ?? row.cUserId}", "device",
         new { userId = row.cUserId, account, device = row.cPushDeviceName, tokenTail = PushDevices.Tail(row.cPushDeviceAddress) });
   }

   #endregion

   #region Manager: sending

   /// <inheritdoc />
   [PostAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushSendReport> PostGetMeta_PushManagerSend(PushManagerSendRequest request) {
      if (request is null) throw new ActionException("The message is required.", 400);
      var notification = ManagerNotification(request.Title, request.Body);
      var report = request.Target switch {
         PushTargetKind.Device => await _dispatcher.SendToDeviceAsync(Text(request.PushDeviceId, "The device is required."), notification, AbortToken),
         PushTargetKind.User => await _dispatcher.SendToUserNowAsync(Text(request.UserId, "The user is required."), notification, AbortToken),
         _ => throw new ActionException("Send to one device or one user here; use the broadcast to reach every device.", 400)
      };
      await AuditSystemAsync(SystemAuditCatalog.Push, report.MessageId, "sent",
         $"Sent a push notification to {(request.Target == PushTargetKind.Device ? "one device" : "one user")} ({report.Devices.Count} device(s))", "message",
         new { target = request.Target.ToString(), deviceId = request.PushDeviceId, userId = request.UserId, devices = report.Devices.Count, skipped = report.Skipped });
      return report;
   }

   /// <inheritdoc />
   [PostAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushBroadcastQueued> PostGetMeta_PushBroadcast(PushBroadcastRequest request) {
      if (request is null) throw new ActionException("The message is required.", 400);
      var notification = ManagerNotification(request.Title, request.Body);
      var queued = await _dispatcher.QueueBroadcastAsync(notification, Caller, AbortToken);
      await AuditSystemAsync(SystemAuditCatalog.Push, queued.MessageId, "broadcast.queued",
         $"Queued a push notification for every device ({queued.Devices} device(s) of {queued.Users} user(s))", "message",
         new { users = queued.Users, devices = queued.Devices });
      return queued;
   }

   private PushNotification ManagerNotification(string? title, string? body) {
      var notification = new PushNotification { Title = (title ?? "").Trim(), Body = (body ?? "").Trim(), Source = ManagerSource(Caller) };
      try { notification.Validate(); }
      catch (ArgumentException ex) { throw new ActionException(ex.Message, 400); }
      return notification;
   }

   internal static string ManagerSource(string account) {
      var source = "Manager · " + account;
      return source.Length <= PushNotification.MaxSourceLength ? source : source[..PushNotification.MaxSourceLength];
   }

   private static string Text(string? value, string missing) =>
      string.IsNullOrWhiteSpace(value) ? throw new ActionException(missing, 400) : value.Trim();

   #endregion

   #region Manager: queue and history

   /// <inheritdoc />
   [GetAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushQueueInfo> GetMeta_PushQueue() {
      var state = await _gate.ReadAsync(AbortToken);
      var (current, job, waiting) = _queue.Snapshot();
      var entries = current is null ? waiting : [current, .. waiting];
      var userIds = entries.Where(x => x.UserId is not null).Select(x => x.UserId!).Distinct().ToArray();
      var accounts = new Dictionary<string, string>(StringComparer.Ordinal);
      if (userIds.Length > 0) {
         await using var db = await _factory.CreateDbContextAsync(AbortToken);
         foreach (var chunk in userIds.Chunk(500))
            foreach (var user in await db.ta_Users.Where(x => chunk.Contains(x.cUserId)).Select(x => new { x.cUserId, x.cUserAccount }).ToListAsync(AbortToken))
               accounts[user.cUserId] = user.cUserAccount;
      }
      return new PushQueueInfo {
         Count = waiting.Length, Capacity = _queue.Capacity, WorkerState = state.State, Current = job,
         Items = [.. entries.Select(x => new PushQueueItem {
            MessageId = x.MessageId, QueuedAtUtc = x.QueuedAtUtc, Source = x.Source, TargetKind = x.TargetKind, Title = x.Title,
            Target = x.UserId is null ? PushDispatcher.AllDevicesTarget : accounts.GetValueOrDefault(x.UserId, x.UserId),
            Sending = ReferenceEquals(x, current)
         })]
      };
   }

   /// <inheritdoc />
   [GetAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushHistoryPage> GetMeta_PushHistory(DateTime? from, DateTime? to, int? state, string? search, int page, int pageSize) {
      CheckPage(page, pageSize);
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      var query = db.ta_PushMessages.AsQueryable();
      if (from is { } start) query = query.Where(x => x.cPushMessageQueuedAt >= start);
      if (to is { } end) query = query.Where(x => x.cPushMessageQueuedAt <= end);
      if (state is { } value) query = query.Where(x => x.cPushMessageState == value);
      var text = search?.Trim();
      if (!string.IsNullOrEmpty(text))
         query = query.Where(x => x.cPushMessageTarget.Contains(text) || x.cPushMessageTitle.Contains(text) || x.cPushMessageSource.Contains(text));
      return new PushHistoryPage {
         Total = await query.CountAsync(AbortToken),
         AllMessages = await db.ta_PushMessages.CountAsync(AbortToken),
         Items = await query.OrderByDescending(x => x.cPushMessageQueuedAt).ThenByDescending(x => x.cPushMessageId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(AbortToken)
      };
   }

   /// <inheritdoc />
   [GetAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<PushHistoryMessage> GetMeta_PushHistoryMessage(string pushMessageId) {
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      var message = await db.ta_PushMessages.SingleOrDefaultAsync(x => x.cPushMessageId == pushMessageId, AbortToken)
         ?? throw new ActionException("The push message was not found in the history.", 404);
      return new PushHistoryMessage {
         Message = message,
         Devices = await db.ta_PushMessageDevices.Where(x => x.cPushMessageId == pushMessageId)
            .OrderBy(x => x.cPushMessageDeviceResult).ThenBy(x => x.cPushMessageDeviceName).ThenBy(x => x.cPushMessageDeviceId).ToListAsync(AbortToken)
      };
   }

   /// <inheritdoc />
   [PostAction(claim: IPushNotificationServices.ManagerClaim)]
   public async Task<int> PostGetMeta_PushHistoryClear() {
      await using var db = await _factory.CreateDbContextAsync(AbortToken);
      var removed = await PushHistoryRetention.ClearAsync(db, _queue.CurrentMessageId, AbortToken);
      await AuditSystemAsync(SystemAuditCatalog.Push, "history", "history.cleared", $"Cleared the push notification history ({removed} message(s))", "history",
         new { messages = removed });
      return removed;
   }

   private static void CheckPage(int page, int pageSize) {
      if (page < 1) throw new ActionException("The page starts at 1.", 400);
      if (pageSize is < 1 or > MaxPageSize) throw new ActionException($"The page size is 1 to {MaxPageSize}.", 400);
   }

   #endregion
}
