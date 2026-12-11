using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.IntegrationTests.Push;

/// <summary>
/// Push notifications on a temporary database built from <c>sets/000-ulid.sql</c>, <c>tables/010-core.sql</c>,
/// <c>tables/140-push.sql</c> and <c>views/vi_PushDevice.sql</c>, with a fake transport: nothing reaches Google.
/// </summary>
public sealed class PushIntegrationTests(SqlServerDatabase database) : IAsyncLifetime
{
   private PushTestDb _db = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   public async ValueTask InitializeAsync() => _db = await PushTestDb.CreateAsync(database, withPush: true, Ct);

   public ValueTask DisposeAsync() => ValueTask.CompletedTask;

   private static PushNotification Note(string title = "Hello", string body = "World") => new() { Title = title, Body = body };

   private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<ActionException>(action)).StatusCode;

   private static string Token(string name) => "token-" + name + "-" + Guid.NewGuid().ToString("N");

   private async Task<ta_PushMessage> MessageAsync(string id) {
      await using var db = _db.Context();
      return await db.ta_PushMessages.AsNoTracking().SingleAsync(x => x.cPushMessageId == id, Ct);
   }

   private async Task<List<ta_PushMessageDevice>> MessageDevicesAsync(string id) {
      await using var db = _db.Context();
      return await db.ta_PushMessageDevices.AsNoTracking().Where(x => x.cPushMessageId == id).ToListAsync(Ct);
   }

   private async Task<List<ta_PushDevice>> DevicesAsync() {
      await using var db = _db.Context();
      return await db.ta_PushDevices.AsNoTracking().ToListAsync(Ct);
   }

   #region Delivery

   [Fact]
   public async Task SendingToAUserReachesEveryTokenAndWritesTheHistory() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("alice");
      string[] tokens = [Token("a"), Token("b"), Token("c")];
      foreach (var token in tokens) await _db.AddDeviceAsync(user, token);

      var report = await h.Dispatcher.SendToUserNowAsync(user, Note("Title é", "Line 1\nLine 2 ✓"), Ct);

      var call = Assert.Single(h.Transport.Calls);
      Assert.Equal(tokens.Order(), call.Tokens.Order());
      Assert.Equal(user, call.Data[PushDataKeys.User]);
      Assert.Equal("Title é", call.Data[PushDataKeys.Title]);
      Assert.False(report.Skipped);
      Assert.Equal(3, report.Devices.Count);
      Assert.All(report.Devices, d => Assert.Equal(PushDeviceResult.Sent, d.Result));
      Assert.All(report.Devices, d => Assert.Equal("alice", d.Account));

      var message = await MessageAsync(report.MessageId);
      Assert.Equal((int)PushMessageState.Sent, message.cPushMessageState);
      Assert.Equal("Title é", message.cPushMessageTitle);
      Assert.Equal("Line 1\nLine 2 ✓", message.cPushMessageBody);
      Assert.Equal("alice", message.cPushMessageTarget);
      Assert.Equal(user, message.cUserId);
      Assert.Equal(3, message.cPushMessageDeviceCount);
      Assert.Equal(3, message.cPushMessageSentCount);
      Assert.NotNull(message.cPushMessageFinishedAt);
      var rows = await MessageDevicesAsync(report.MessageId);
      Assert.Equal(3, rows.Count);
      Assert.All(rows, r => Assert.Equal((int)PushDeviceResult.Sent, r.cPushMessageDeviceResult));
      Assert.Equal(tokens.Select(t => t[^8..]).Order(), rows.Select(r => r.cPushMessageDeviceTokenTail).Order());
      Assert.Equal(3, h.Status().Sent);
   }

   [Fact]
   public async Task UnregisteredAndSenderIdMismatchRemoveTheDeviceRow() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("bob");
      var gone = Token("gone");
      var mismatch = Token("mismatch");
      var live = Token("live");
      var goneId = await _db.AddDeviceAsync(user, gone);
      var mismatchId = await _db.AddDeviceAsync(user, mismatch);
      var liveId = await _db.AddDeviceAsync(user, live);
      h.Transport.Rule = (token, _) =>
         token == gone ? new PushTokenResult(PushTokenOutcome.Unregistered, "UNREGISTERED")
         : token == mismatch ? new PushTokenResult(PushTokenOutcome.Unregistered, "SENDER_ID_MISMATCH")
         : PushTokenResult.Ok;

      var report = await h.Dispatcher.SendToUserNowAsync(user, Note(), Ct);

      Assert.Equal(PushDeviceResult.TokenRemoved, report.Devices.Single(d => d.PushDeviceId == goneId).Result);
      Assert.Equal(PushDeviceResult.TokenRemoved, report.Devices.Single(d => d.PushDeviceId == mismatchId).Result);
      Assert.Equal("SENDER_ID_MISMATCH", report.Devices.Single(d => d.PushDeviceId == mismatchId).Error);
      Assert.Equal([liveId], (await DevicesAsync()).Select(d => d.cPushDeviceId));
      var message = await MessageAsync(report.MessageId);
      Assert.Equal((int)PushMessageState.PartlySent, message.cPushMessageState);
      Assert.Equal(2, message.cPushMessageRemovedCount);
      Assert.Equal(2, h.Status().Removed);
      Assert.Equal(1, h.Status().Sent);
   }

   [Fact]
   public async Task UnavailableIsRetriedAndGivesUpAfterTheRetryCount() {
      var h = new PushHarness(_db, new PushServerOptions { RetryCount = 3 });
      var user = await _db.AddUserAsync("carol");
      var flaky = Token("flaky");
      var down = Token("down");
      await _db.AddDeviceAsync(user, flaky);
      await _db.AddDeviceAsync(user, down);
      h.Transport.Rule = (token, attempt) =>
         token == flaky && attempt >= 3 ? PushTokenResult.Ok : new PushTokenResult(PushTokenOutcome.Retry, "UNAVAILABLE");

      var report = await h.Dispatcher.SendToUserNowAsync(user, Note(), Ct);

      Assert.Equal(PushDeviceResult.Sent, report.Devices.Single(d => d.TokenTail == flaky[^8..]).Result);
      var failed = report.Devices.Single(d => d.TokenTail == down[^8..]);
      Assert.Equal(PushDeviceResult.Failed, failed.Result);
      Assert.Equal("UNAVAILABLE", failed.Error);
      // 1 + RetryCount calls; a retry only carries the tokens still pending.
      Assert.Equal(4, h.Transport.Calls.Count);
      Assert.Equal(2, h.Transport.Calls[0].Tokens.Length);
      Assert.Single(h.Transport.Calls[^1].Tokens);
      var rows = await MessageDevicesAsync(report.MessageId);
      Assert.Equal(4, rows.Single(r => r.cPushMessageDeviceTokenTail == down[^8..]).cPushMessageDeviceAttempts);
      Assert.Equal(3, rows.Single(r => r.cPushMessageDeviceTokenTail == flaky[^8..]).cPushMessageDeviceAttempts);
      Assert.Contains("UNAVAILABLE", h.Status().LastError);
      Assert.Equal(1, h.Status().Failed);
      Assert.Equal(2, (await DevicesAsync()).Count);
   }

   [Fact]
   public async Task TransportFailureIsRetriedLikeAnUnavailableAnswer() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("dave");
      await _db.AddDeviceAsync(user, Token("d"));
      h.Transport.ThrowTimes = 1;
      var report = await h.Dispatcher.SendToUserNowAsync(user, Note(), Ct);
      Assert.Equal(PushDeviceResult.Sent, Assert.Single(report.Devices).Result);
      Assert.Equal(2, h.Transport.Calls.Count);
   }

   [Fact]
   public async Task DeliverySplitsTheTokensIntoCallsOfFiveHundred() {
      var h = new PushHarness(_db);
      var devices = Enumerable.Range(0, 1001).Select(i => new PushTarget(Ulid.NewUlid().ToString(), "U", "tok" + i.ToString("D5"), "", "u")).ToList();
      var outcomes = await h.Delivery.SendAsync(h.Gate.Credential, "U", Note(), devices, Ct);
      Assert.Equal([500, 500, 1], h.Transport.Calls.Select(c => c.Tokens.Length));
      Assert.Equal(1001, outcomes.Count);
      Assert.Equal(devices.Select(d => d.DeviceId), outcomes.Select(o => o.Device.DeviceId));
   }

   [Theory]
   [InlineData(PushWorkerState.SkippingServiceOff, "switched off")]
   [InlineData(PushWorkerState.SkippingNoKey, "no service account key")]
   public async Task MessagesAreSkippedWhenTheServiceIsOffOrThereIsNoKey(PushWorkerState state, string note) {
      var h = new PushHarness(_db);
      h.Gate.State = state;
      var user = await _db.AddUserAsync("erin" + (int)state);
      await _db.AddDeviceAsync(user, Token("e"));

      var report = await h.Dispatcher.SendToUserNowAsync(user, Note(), Ct);
      Assert.True(report.Skipped);
      Assert.Contains(note, report.Note);
      Assert.Empty(report.Devices);

      var entry = PushQueueEntry.ForUser(user, Note("Queued"));
      await h.Worker.ProcessAsync(entry, Ct);

      Assert.Empty(h.Transport.Calls);
      Assert.Equal(2, h.Status().Skipped);
      foreach (var id in new[] { report.MessageId, entry.MessageId }) {
         var message = await MessageAsync(id);
         Assert.Equal((int)PushMessageState.Skipped, message.cPushMessageState);
         Assert.Equal(1, message.cPushMessageDeviceCount);
         Assert.Empty(await MessageDevicesAsync(id));
      }
   }

   [Fact]
   public async Task QueuedMessageKeepsItsNavigationSourceAndTargetInTheHistory() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("nodevice");
      var entry = PushQueueEntry.ForUser(user, new PushNotification {
         Title = "T", Body = "B", Navigation = "orders.editor", NavigationArgument = "42", Source = "Orders"
      });
      await h.Worker.ProcessAsync(entry, Ct);
      var message = await MessageAsync(entry.MessageId);
      Assert.Equal((int)PushMessageState.Failed, message.cPushMessageState);
      Assert.Equal(0, message.cPushMessageDeviceCount);
      Assert.Equal("orders.editor 42", message.cPushMessageNavigation);
      Assert.Equal("Orders", message.cPushMessageSource);
      Assert.Equal("nodevice", message.cPushMessageTarget);
      Assert.Empty(h.Transport.Calls);
   }

   [Fact]
   public async Task QueuedMessageCarriesTheNavigationToTheDevice() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("navigator");
      await _db.AddDeviceAsync(user, Token("n"));
      var entry = PushQueueEntry.ForUser(user, new PushNotification {
         Title = "T", Body = "B", Navigation = "orders.editor", NavigationArgument = "42", Tag = "order-42",
         Data = new() { ["order"] = "42" }
      });
      await h.Worker.ProcessAsync(entry, Ct);
      var data = Assert.Single(h.Transport.Calls).Data;
      Assert.Equal("orders.editor", data[PushDataKeys.Navigation]);
      Assert.Equal("42", data[PushDataKeys.Argument]);
      Assert.Equal("order-42", data[PushDataKeys.Tag]);
      Assert.Equal(user, data[PushDataKeys.User]);
      Assert.Equal("42", data["order"]);
      Assert.Equal((int)PushMessageState.Sent, (await MessageAsync(entry.MessageId)).cPushMessageState);
   }

   [Fact]
   public async Task AFailedHistoryWriteDoesNotFailTheSend() {
      var h = new PushHarness(_db, historyFactory: new BrokenFactory());
      var user = await _db.AddUserAsync("frank");
      await _db.AddDeviceAsync(user, Token("f"));
      var report = await h.Dispatcher.SendToUserNowAsync(user, Note(), Ct);
      Assert.Equal(PushDeviceResult.Sent, Assert.Single(report.Devices).Result);
      await h.Worker.ProcessAsync(PushQueueEntry.ForUser(user, Note()), Ct);
      Assert.Equal(2, h.Transport.Calls.Count);
      await using var db = _db.Context();
      Assert.Equal(0, await db.ta_PushMessages.CountAsync(Ct));
   }

   private sealed class BrokenFactory : IDbContextFactory<ApiCoreContext>
   {
      public ApiCoreContext CreateDbContext() => throw new InvalidOperationException("The history database is not reachable.");
   }

   #endregion

   #region Manager sending and broadcast

   [Fact]
   public async Task ManagerSendsToOneDeviceOrOneUser() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("gina");
      var phone = Token("phone");
      var tablet = Token("tablet");
      var phoneId = await _db.AddDeviceAsync(user, phone, name: "Pixel");
      await _db.AddDeviceAsync(user, tablet, name: "Tab");
      var service = h.Service(PushHarness.Manager("boss"));

      var one = await service.PostGetMeta_PushManagerSend(new PushManagerSendRequest {
         Target = PushTargetKind.Device, PushDeviceId = phoneId, Title = " One ", Body = " device "
      });
      Assert.Equal([phone], h.Transport.Calls[^1].Tokens);
      Assert.Equal("One", h.Transport.Calls[^1].Data[PushDataKeys.Title]);
      Assert.Equal(user, h.Transport.Calls[^1].Data[PushDataKeys.User]);
      var message = await MessageAsync(one.MessageId);
      Assert.Equal("gina · Pixel", message.cPushMessageTarget);
      Assert.Equal("Manager · boss", message.cPushMessageSource);
      Assert.Equal((int)PushTargetKind.Device, message.cPushMessageTargetKind);

      var all = await service.PostGetMeta_PushManagerSend(new PushManagerSendRequest { Target = PushTargetKind.User, UserId = user, Title = "T", Body = "B" });
      Assert.Equal(2, all.Devices.Count);
      Assert.Equal(new[] { phone, tablet }.Order(), h.Transport.Calls[^1].Tokens.Order());
      Assert.Equal((int)PushTargetKind.User, (await MessageAsync(all.MessageId)).cPushMessageTargetKind);

      var none = await _db.AddUserAsync("nobody");
      var empty = await service.PostGetMeta_PushManagerSend(new PushManagerSendRequest { Target = PushTargetKind.User, UserId = none, Title = "T", Body = "B" });
      Assert.Empty(empty.Devices);
      Assert.Equal("The user has no registered device.", empty.Note);

      Assert.Equal(404, await StatusOf(() => service.PostGetMeta_PushManagerSend(new PushManagerSendRequest {
         Target = PushTargetKind.Device, PushDeviceId = Ulid.NewUlid().ToString(), Title = "T", Body = "B" })));
      Assert.Equal(404, await StatusOf(() => service.PostGetMeta_PushManagerSend(new PushManagerSendRequest {
         Target = PushTargetKind.User, UserId = Ulid.NewUlid().ToString(), Title = "T", Body = "B" })));
      Assert.Equal(400, await StatusOf(() => service.PostGetMeta_PushManagerSend(new PushManagerSendRequest { Target = PushTargetKind.AllDevices, Title = "T", Body = "B" })));
      Assert.Equal(400, await StatusOf(() => service.PostGetMeta_PushManagerSend(new PushManagerSendRequest { Target = PushTargetKind.Device, Title = "T", Body = "B" })));
      Assert.Equal(400, await StatusOf(() => service.PostGetMeta_PushManagerSend(new PushManagerSendRequest { Target = PushTargetKind.User, UserId = user, Title = " ", Body = "B" })));
   }

   [Fact]
   public async Task BroadcastGroupsByUserAndRefusesASecondOneWhileQueued() {
      var h = new PushHarness(_db);
      var ann = await _db.AddUserAsync("ann");
      var ben = await _db.AddUserAsync("ben");
      var tokens = new Dictionary<string, string>();
      for (var i = 0; i < 3; i++) tokens[Token("ann" + i)] = ann;
      for (var i = 0; i < 2; i++) tokens[Token("ben" + i)] = ben;
      foreach (var (token, user) in tokens) await _db.AddDeviceAsync(user, token);
      var gone = tokens.Keys.First(t => tokens[t] == ben);
      h.Transport.Rule = (token, _) => token == gone ? new PushTokenResult(PushTokenOutcome.Unregistered, "UNREGISTERED") : PushTokenResult.Ok;
      var service = h.Service(PushHarness.Manager("boss"));

      var queued = await service.PostGetMeta_PushBroadcast(new PushBroadcastRequest { Title = "Everyone", Body = "Hello all" });
      Assert.Equal(5, queued.Devices);
      Assert.Equal(2, queued.Users);
      Assert.Equal(409, await StatusOf(() => service.PostGetMeta_PushBroadcast(new PushBroadcastRequest { Title = "Again", Body = "B" })));
      Assert.Equal(1, h.Status().Enqueued);

      var entry = await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct);
      Assert.NotNull(entry);
      Assert.Equal(PushTargetKind.AllDevices, entry.TargetKind);
      int? stateWhileSending = null;
      h.Transport.During = () => {
         using var db = _db.Context();
         stateWhileSending ??= db.ta_PushMessages.AsNoTracking().Single(x => x.cPushMessageId == entry.MessageId).cPushMessageState;
      };
      await h.Worker.ProcessAsync(entry, Ct);
      // The worker loop releases these after ProcessAsync; done by hand here.
      h.Queue.Finish(entry);
      h.Queue.ReleaseBroadcast(entry.MessageId);

      Assert.Equal((int)PushMessageState.Sending, stateWhileSending);
      Assert.Equal(2, h.Transport.Calls.Count);
      foreach (var call in h.Transport.Calls) {
         var owner = call.Data[PushDataKeys.User];
         Assert.All(call.Tokens, t => Assert.Equal(owner, tokens[t]));
      }
      Assert.Equal(tokens.Keys.Order(), h.Transport.Calls.SelectMany(c => c.Tokens).Order());

      var message = await MessageAsync(entry.MessageId);
      Assert.Equal((int)PushMessageState.PartlySent, message.cPushMessageState);
      Assert.Equal((int)PushTargetKind.AllDevices, message.cPushMessageTargetKind);
      Assert.Equal(PushDispatcher.AllDevicesTarget, message.cPushMessageTarget);
      Assert.Null(message.cUserId);
      Assert.Equal(5, message.cPushMessageDeviceCount);
      Assert.Equal(4, message.cPushMessageSentCount);
      Assert.Equal(1, message.cPushMessageRemovedCount);
      Assert.NotNull(message.cPushMessageFinishedAt);
      Assert.Equal(5, (await MessageDevicesAsync(entry.MessageId)).Count);
      Assert.Equal(4, (await DevicesAsync()).Count);

      var status = await service.GetMeta_PushStatus();
      var summary = status.LastBroadcast!;
      Assert.Equal(queued.MessageId, summary.MessageId);
      Assert.Equal("boss", summary.StartedBy);
      Assert.Equal(5, summary.Devices);
      Assert.Equal(4, summary.Sent);
      Assert.Equal(1, summary.Removed);
      Assert.NotNull(summary.FinishedAtUtc);
      Assert.Equal(4, status.Sent);

      var next = await service.PostGetMeta_PushBroadcast(new PushBroadcastRequest { Title = "Again", Body = "B" });
      Assert.Equal(4, next.Devices);
   }

   [Fact]
   public async Task BroadcastPagesOverMoreThanFiveHundredDevices() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("many");
      await using (var db = _db.Context()) {
         var now = DateTime.UtcNow;
         for (var i = 0; i < 501; i++) {
            var address = Token("m" + i);
            db.ta_PushDevices.Add(new ta_PushDevice {
               cPushDeviceId = Ulid.NewUlid().ToString(), cUserId = user, cPushDeviceInstallId = Ulid.NewUlid().ToString(), cPushDeviceAddress = address,
               cPushDeviceAddressHash = PushDevices.Hash(address), cPushDevicePlatform = "android", cPushDeviceAppId = "a", cPushDeviceName = "d",
               cPushDeviceLastSeen = now, ustamp = now, datestamp = now
            });
         }
         await db.SaveChangesAsync(Ct);
      }
      var queued = await h.Dispatcher.QueueBroadcastAsync(Note(), "boss", Ct);
      var entry = (await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct))!;
      await h.Worker.ProcessAsync(entry, Ct);
      Assert.Equal([500, 1], h.Transport.Calls.Select(c => c.Tokens.Length));
      var message = await MessageAsync(queued.MessageId);
      Assert.Equal((int)PushMessageState.Sent, message.cPushMessageState);
      Assert.Equal(501, message.cPushMessageSentCount);
      Assert.Equal(501, (await MessageDevicesAsync(queued.MessageId)).Count);
   }

   private async Task AddManyDevicesAsync(string user, int count) {
      await using var db = _db.Context();
      var now = DateTime.UtcNow;
      for (var i = 0; i < count; i++) {
         var address = Token("p" + i);
         db.ta_PushDevices.Add(new ta_PushDevice {
            cPushDeviceId = Ulid.NewUlid().ToString(), cUserId = user, cPushDeviceInstallId = Ulid.NewUlid().ToString(), cPushDeviceAddress = address,
            cPushDeviceAddressHash = PushDevices.Hash(address), cPushDevicePlatform = "android", cPushDeviceAppId = "a", cPushDeviceName = "d",
            cPushDeviceLastSeen = now, ustamp = now, datestamp = now
         });
      }
      await db.SaveChangesAsync(Ct);
   }

   [Fact]
   public async Task BroadcastStopsWhenTheKeyIsRemovedBeforeTheNextPage() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("keygone");
      await AddManyDevicesAsync(user, 501);
      var queued = await h.Dispatcher.QueueBroadcastAsync(Note(), "boss", Ct);
      var entry = (await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct))!;
      // The key is removed while the first page is being sent.
      h.Transport.During = () => h.Gate.State = PushWorkerState.SkippingNoKey;
      await h.Worker.ProcessAsync(entry, Ct);

      Assert.Equal([500], h.Transport.Calls.Select(c => c.Tokens.Length));
      var message = await MessageAsync(queued.MessageId);
      Assert.Equal((int)PushMessageState.PartlySent, message.cPushMessageState);
      Assert.Equal(501, message.cPushMessageDeviceCount);
      Assert.Equal(500, message.cPushMessageSentCount);
      Assert.NotNull(message.cPushMessageFinishedAt);
      Assert.Equal(500, (await MessageDevicesAsync(queued.MessageId)).Count);
      Assert.Contains("stopped", h.Status().LastError);
   }

   [Fact]
   public async Task BroadcastStopsBeforeTheNextUserWhenTheKeyIsReplaced() {
      var h = new PushHarness(_db);
      foreach (var name in new[] { "rep1", "rep2", "rep3" }) await _db.AddDeviceAsync(await _db.AddUserAsync(name), Token(name));
      var queued = await h.Dispatcher.QueueBroadcastAsync(Note(), "boss", Ct);
      var entry = (await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct))!;
      h.Transport.During = () => h.Gate.Credential = new PushCredentialMaterial(2, "{}", "demo-project");
      await h.Worker.ProcessAsync(entry, Ct);

      Assert.Single(h.Transport.Calls);
      var message = await MessageAsync(queued.MessageId);
      Assert.Equal((int)PushMessageState.PartlySent, message.cPushMessageState);
      Assert.Equal(3, message.cPushMessageDeviceCount);
      Assert.Equal(1, message.cPushMessageSentCount);
      Assert.NotNull(message.cPushMessageFinishedAt);
   }

   [Fact]
   public async Task BroadcastAbortedByShutdownIsFinishedWithTheCountsSoFar() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("shutdown");
      await AddManyDevicesAsync(user, 501);
      var queued = await h.Dispatcher.QueueBroadcastAsync(Note(), "boss", Ct);
      var entry = (await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct))!;
      using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(Ct);
      h.Transport.During = shutdown.Cancel;
      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Worker.ProcessAsync(entry, shutdown.Token));

      var message = await MessageAsync(queued.MessageId);
      Assert.Equal((int)PushMessageState.PartlySent, message.cPushMessageState);
      Assert.Equal(500, message.cPushMessageSentCount);
      Assert.NotNull(message.cPushMessageFinishedAt);
      Assert.Equal(500, (await MessageDevicesAsync(queued.MessageId)).Count);
   }

   [Fact]
   public async Task StartupFinishesBroadcastsLeftAsSending() {
      var h = new PushHarness(_db);
      var now = DateTime.UtcNow;
      ta_PushMessage Row(PushMessageState state, int devices, int sent) => new() {
         cPushMessageId = Ulid.NewUlid().ToString(), cPushMessageTargetKind = (int)PushTargetKind.AllDevices, cPushMessageTarget = PushDispatcher.AllDevicesTarget,
         cPushMessageTitle = "T", cPushMessageBody = "B", cPushMessageState = (int)state, cPushMessageDeviceCount = devices, cPushMessageSentCount = sent,
         cPushMessageQueuedAt = now.AddMinutes(-10), ustamp = now.AddMinutes(-5), datestamp = now.AddMinutes(-10)
      };
      var partly = Row(PushMessageState.Sending, 5, 2);
      var none = Row(PushMessageState.Sending, 5, 0);
      var all = Row(PushMessageState.Sending, 3, 3);
      var done = Row(PushMessageState.Sent, 1, 1);
      await using (var db = _db.Context()) {
         db.ta_PushMessages.AddRange(partly, none, all, done);
         await db.SaveChangesAsync(Ct);
      }

      var maintenance = new PushMaintenance(_db.Factory, h.Runtime, h.Queue, Microsoft.Extensions.Logging.Abstractions.NullLogger<PushMaintenance>.Instance);
      await maintenance.StartAsync(Ct);
      await maintenance.StopAsync(Ct);

      Assert.Equal((int)PushMessageState.PartlySent, (await MessageAsync(partly.cPushMessageId)).cPushMessageState);
      Assert.Equal((int)PushMessageState.Failed, (await MessageAsync(none.cPushMessageId)).cPushMessageState);
      Assert.Equal((int)PushMessageState.Sent, (await MessageAsync(all.cPushMessageId)).cPushMessageState);
      foreach (var id in new[] { partly.cPushMessageId, none.cPushMessageId, all.cPushMessageId }) Assert.NotNull((await MessageAsync(id)).cPushMessageFinishedAt);
      Assert.Null((await MessageAsync(done.cPushMessageId)).cPushMessageFinishedAt);
   }

   [Fact]
   public async Task BroadcastWhileTheServiceIsOffIsWrittenAsSkipped() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("skipall");
      await _db.AddDeviceAsync(user, Token("s"));
      var queued = await h.Dispatcher.QueueBroadcastAsync(Note(), "boss", Ct);
      h.Gate.State = PushWorkerState.SkippingServiceOff;
      var entry = (await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct))!;
      await h.Worker.ProcessAsync(entry, Ct);
      Assert.Equal((int)PushMessageState.Skipped, (await MessageAsync(queued.MessageId)).cPushMessageState);
      Assert.Empty(h.Transport.Calls);
   }

   #endregion

   #region Registration and retention

   [Fact]
   public async Task RegistrationMovesATokenOfAnotherUserAndTheSameInstallReplacesTheToken() {
      var h = new PushHarness(_db);
      var first = await _db.AddUserAsync("first");
      var second = await _db.AddUserAsync("second");
      var install = Ulid.NewUlid().ToString();
      var token = Token("shared");

      await h.Service(PushHarness.Caller(first)).PostMeta_PushDeviceRegister(new PushDeviceRegistration {
         InstallId = install, Address = token, Platform = "Android", AppId = "app", DeviceName = "Pixel\n8"
      });
      var row = Assert.Single(await DevicesAsync());
      Assert.Equal(first, row.cUserId);
      Assert.Equal("android", row.cPushDevicePlatform);
      Assert.Equal("Pixel8", row.cPushDeviceName);
      Assert.Equal(PushDevices.Hash(token), row.cPushDeviceAddressHash);

      // Another user signs in on the same phone: the token moves to that user.
      await h.Service(PushHarness.Caller(second)).PostMeta_PushDeviceRegister(new PushDeviceRegistration { InstallId = install, Address = token });
      var moved = Assert.Single(await DevicesAsync());
      Assert.Equal(second, moved.cUserId);

      // The same installation gets a new token: the row keeps its id and gets the new address.
      var fresh = Token("fresh");
      await h.Service(PushHarness.Caller(second)).PostMeta_PushDeviceRegister(new PushDeviceRegistration { InstallId = install.ToLowerInvariant(), Address = fresh });
      var replaced = Assert.Single(await DevicesAsync());
      Assert.Equal(moved.cPushDeviceId, replaced.cPushDeviceId);
      Assert.Equal(fresh, replaced.cPushDeviceAddress);

      // The token turns up under another installation: only one row keeps it.
      var other = Ulid.NewUlid().ToString();
      await h.Service(PushHarness.Caller(second)).PostMeta_PushDeviceRegister(new PushDeviceRegistration { InstallId = other, Address = fresh });
      Assert.Equal(other, Assert.Single(await DevicesAsync()).cPushDeviceInstallId);
   }

   [Fact]
   public async Task ALongApplicationIdIsStoredAndReadBackWhole() {
      // Regression: the application id once got the char(26) column type of the ULID ids, which cut it.
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("longapp");
      var appId = "com.example.enterprise.mobile.application." + new string('x', 18);
      Assert.Equal(60, appId.Length);
      var install = Ulid.NewUlid().ToString();
      await h.Service(PushHarness.Caller(user)).PostMeta_PushDeviceRegister(new PushDeviceRegistration {
         InstallId = install, Address = Token("long"), Platform = "android", AppId = appId, DeviceName = "Phone"
      });

      await using (var connection = new SqlConnection(_db.Connection)) {
         await connection.OpenAsync(Ct);
         foreach (var source in new[] { "[dbo].[ta_PushDevice]", "[dbo].[vi_PushDevice]" }) {
            await using var command = new SqlCommand($"SELECT [cPushDeviceAppId] FROM {source} WHERE [cPushDeviceInstallId] = @install", connection);
            command.Parameters.AddWithValue("@install", install);
            Assert.Equal(appId, (string?)await command.ExecuteScalarAsync(Ct));
         }
      }

      await using var db = _db.Context();
      Assert.Equal(appId, (await db.ta_PushDevices.AsNoTracking().SingleAsync(x => x.cPushDeviceAppId == appId, Ct)).cPushDeviceAppId);
      Assert.Equal(appId, (await db.vi_PushDevices.AsNoTracking().SingleAsync(x => x.cPushDeviceAppId == appId, Ct)).cPushDeviceAppId);
      Assert.Equal("varchar(100)", db.Model.FindEntityType(typeof(ta_PushDevice))!.FindProperty(nameof(ta_PushDevice.cPushDeviceAppId))!.GetColumnType());
   }

   [Fact]
   public async Task UnregisterRemovesOnlyTheCallersOwnRows() {
      var h = new PushHarness(_db);
      var owner = await _db.AddUserAsync("owner");
      var stranger = await _db.AddUserAsync("stranger");
      var install = Ulid.NewUlid().ToString();
      var token = Token("own");
      await _db.AddDeviceAsync(owner, token, install);
      var otherToken = Token("other");
      await _db.AddDeviceAsync(owner, otherToken);

      await h.Service(PushHarness.Caller(stranger)).PostMeta_PushDeviceUnregister(new PushDeviceUnregistration { InstallId = install, Address = token });
      Assert.Equal(2, (await DevicesAsync()).Count);

      await h.Service(PushHarness.Caller(owner)).PostMeta_PushDeviceUnregister(new PushDeviceUnregistration { InstallId = install });
      Assert.Equal([otherToken], (await DevicesAsync()).Select(d => d.cPushDeviceAddress));
      await h.Service(PushHarness.Caller(owner)).PostMeta_PushDeviceUnregister(new PushDeviceUnregistration { Address = otherToken });
      Assert.Empty(await DevicesAsync());

      Assert.Equal(400, await StatusOf(() => h.Service(PushHarness.Caller(owner)).PostMeta_PushDeviceUnregister(new PushDeviceUnregistration())));
   }

   [Fact]
   public async Task SystemAndInactiveAccountsCannotRegister() {
      var h = new PushHarness(_db);
      var inactive = await _db.AddUserAsync("inactive", UserState.Inactive);
      var registration = new PushDeviceRegistration { InstallId = Ulid.NewUlid().ToString(), Address = Token("x") };
      var debugger = new ActionRequest { cUserId = Defaults.DebuggerUserId, Source = CallerSource.DebugToken, IsAdmin = true };
      Assert.Equal(400, await StatusOf(() => h.Service(debugger).PostMeta_PushDeviceRegister(registration)));
      Assert.Equal(400, await StatusOf(() => h.Service(PushHarness.Caller(Defaults.AdminUserId)).PostMeta_PushDeviceRegister(registration)));
      Assert.Equal(400, await StatusOf(() => h.Service(PushHarness.Caller(inactive)).PostMeta_PushDeviceRegister(registration)));
      Assert.Equal(400, await StatusOf(() => h.Service(PushHarness.Caller(Ulid.NewUlid().ToString())).PostMeta_PushDeviceRegister(registration)));
      Assert.Equal(400, await StatusOf(() => h.Service(PushHarness.Caller(Defaults.AdminUserId)).PostMeta_PushDeviceUnregister(new PushDeviceUnregistration { Address = "x" })));

      var user = await _db.AddUserAsync("checks");
      var service = h.Service(PushHarness.Caller(user));
      Assert.Equal(400, await StatusOf(() => service.PostMeta_PushDeviceRegister(new PushDeviceRegistration { InstallId = "not-a-ulid", Address = "t" })));
      Assert.Equal(400, await StatusOf(() => service.PostMeta_PushDeviceRegister(new PushDeviceRegistration { InstallId = Ulid.NewUlid().ToString(), Address = " " })));
      Assert.Equal(400, await StatusOf(() => service.PostMeta_PushDeviceRegister(new PushDeviceRegistration {
         InstallId = Ulid.NewUlid().ToString(), Address = "t", AddressKind = PushAddressKind.InstallationId })));
      Assert.Equal(400, await StatusOf(() => service.PostMeta_PushDeviceRegister(new PushDeviceRegistration {
         InstallId = Ulid.NewUlid().ToString(), Address = new string('t', PushDevices.MaxAddressLength + 1) })));
      Assert.Empty(await DevicesAsync());
   }

   [Fact]
   public async Task DeviceRetentionDeletesDevicesNotSeenForSixtyDays() {
      var user = await _db.AddUserAsync("retention");
      var now = DateTime.UtcNow;
      await _db.AddDeviceAsync(user, Token("old"), lastSeen: now.AddDays(-61));
      var keep = await _db.AddDeviceAsync(user, Token("new"), lastSeen: now.AddDays(-59));
      await using var db = _db.Context();
      Assert.Equal(1, await PushDeviceRetention.RunAsync(db, 60, now, Ct));
      Assert.Equal([keep], (await DevicesAsync()).Select(d => d.cPushDeviceId));
   }

   #endregion

   #region Key settings

   private const string KeyJson = """
      {"type":"service_account","project_id":"demo-project","client_email":"push@demo-project.example","private_key_id":"0123456789abcdef","private_key":"-----BEGIN PRIVATE KEY-----\nX\n-----END PRIVATE KEY-----\n"}
      """;

   [Fact]
   public async Task KeyIsStoredEncryptedAndAStaleRevisionGets409() {
      var h = new PushHarness(_db);
      var service = h.Service(PushHarness.Manager("keeper"));

      var saved = await service.PostGetMeta_PushCredentialSave(new PushCredentialUpload { Json = KeyJson, ExpectedRevision = 0 });
      Assert.Equal(1, saved.Revision);
      Assert.Equal("demo-project", saved.ProjectId);
      Assert.Equal("keeper", saved.UpdatedBy);
      Assert.Equal(1, h.Validator.Calls);
      Assert.Equal(1, h.Gate.Invalidations);
      Assert.Equal(1, h.Gate.InvalidatedRevision);

      await using (var db = _db.Context()) {
         var stored = await db.ta_Metas.AsNoTracking().Where(x => x.cMetaKey.StartsWith("Em.Push.")).ToListAsync(Ct);
         Assert.Equal(2, stored.Count);
         Assert.All(stored, m => Assert.DoesNotContain("PRIVATE KEY", m.cMetaValue));
      }
      var credential = await h.Settings.LoadCredentialAsync(Ct);
      Assert.Equal(KeyJson, credential!.Json);
      Assert.Equal("demo-project", credential.ProjectId);

      Assert.Equal(409, await StatusOf(() => service.PostGetMeta_PushCredentialSave(new PushCredentialUpload { Json = KeyJson, ExpectedRevision = 0 })));
      Assert.Equal(409, await StatusOf(() => service.PostGetMeta_PushCredentialDelete(0)));

      var removed = await service.PostGetMeta_PushCredentialDelete(1);
      Assert.Equal(2, removed.Revision);
      Assert.Null(removed.ProjectId);
      Assert.Null(await h.Settings.LoadCredentialAsync(Ct));
   }

   [Theory]
   [InlineData("{ broken")]
   [InlineData("{\"type\":\"user\",\"project_id\":\"p\",\"client_email\":\"e\",\"private_key\":\"k\"}")]
   [InlineData("{\"type\":\"service_account\",\"project_id\":\"p\",\"client_email\":\"e\"}")]
   public async Task BrokenKeyIsRefusedBeforeGoogleIsAsked(string json) {
      var h = new PushHarness(_db);
      var service = h.Service(PushHarness.Manager());
      Assert.Equal(400, await StatusOf(() => service.PostGetMeta_PushCredentialSave(new PushCredentialUpload { Json = json, ExpectedRevision = 0 })));
      Assert.Equal(0, h.Validator.Calls);
      Assert.Equal(0, (await h.Settings.ReadAsync(Ct)).Revision);
   }

   [Fact]
   public async Task StatusTellsAStoredKeyWhileTheServiceIsOff() {
      var h = new PushHarness(_db);
      var service = h.Service(PushHarness.Manager());
      await service.PostGetMeta_PushCredentialSave(new PushCredentialUpload { Json = KeyJson, ExpectedRevision = 0 });
      h.Gate.State = PushWorkerState.SkippingServiceOff;
      var status = await service.GetMeta_PushStatus();
      Assert.True(status.Configured);
      Assert.False(status.ServiceEnabled);
      h.Gate.State = PushWorkerState.SkippingNoKey;
      Assert.False((await service.GetMeta_PushStatus()).Configured);
   }

   #endregion

   #region Device list, queue and history for the manager

   [Fact]
   public async Task ViewShowsOnlyTheTokenTailAndTheDeviceListPagesAndSearches() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("viewer");
      var token = Token("view");
      var id = await _db.AddDeviceAsync(user, token, name: "Galaxy");
      await _db.AddDeviceAsync(user, Token("v2"), name: "Pixel");

      await using (var connection = new SqlConnection(_db.Connection)) {
         await connection.OpenAsync(Ct);
         await using var command = new SqlCommand("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.vi_PushDevice')", connection);
         var columns = new List<string>();
         await using (var reader = await command.ExecuteReaderAsync(Ct))
            while (await reader.ReadAsync(Ct)) columns.Add(reader.GetString(0));
         Assert.Contains("cvPushDeviceAddressTail", columns);
         Assert.DoesNotContain("cPushDeviceAddress", columns);
      }

      var service = h.Service(PushHarness.Manager());
      var page = await service.GetMeta_PushDevices("galax", 1, 50);
      var item = Assert.Single(page.Items);
      Assert.Equal(id, item.cPushDeviceId);
      Assert.Equal(token[^8..], item.cvPushDeviceAddressTail);
      Assert.Equal("viewer", item.cvUserAccount);
      Assert.Equal("Name of viewer", item.cvUserName);
      Assert.Equal(1, page.Total);
      Assert.Equal(2, page.AllDevices);
      Assert.Single((await service.GetMeta_PushDevices(null, 2, 1)).Items);
      Assert.Equal(400, await StatusOf(() => service.GetMeta_PushDevices(null, 0, 10)));
      Assert.Equal(400, await StatusOf(() => service.GetMeta_PushDevices(null, 1, 201)));

      await service.PostMeta_PushDeviceDelete(id);
      Assert.Single(await DevicesAsync());
      Assert.Equal(404, await StatusOf(() => service.PostMeta_PushDeviceDelete(id)));
   }

   [Fact]
   public async Task QueueListsTheCurrentAndWaitingMessagesWithAccounts() {
      var h = new PushHarness(_db);
      var user = await _db.AddUserAsync("queued");
      Assert.True(h.Queue.TryEnqueue(PushQueueEntry.ForUser(user, Note("First"))));
      var unknown = Ulid.NewUlid().ToString();
      Assert.True(h.Queue.TryEnqueue(PushQueueEntry.ForUser(unknown, Note("Unknown user"))));
      await h.Dispatcher.QueueBroadcastAsync(Note("Everyone"), "boss", Ct);
      var current = await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct);
      h.Queue.Progress(1, 4, 0);
      h.Gate.State = PushWorkerState.SkippingNoKey;

      var info = await h.Service(PushHarness.Manager()).GetMeta_PushQueue();
      Assert.Equal(2, info.Count);
      Assert.Equal(h.Options.QueueCapacity, info.Capacity);
      Assert.Equal(PushWorkerState.SkippingNoKey, info.WorkerState);
      Assert.Equal(current!.MessageId, info.Current!.MessageId);
      Assert.Equal(1, info.Current.Processed);
      Assert.Equal(["First", "Unknown user", "Everyone"], info.Items.Select(i => i.Title));
      Assert.True(info.Items[0].Sending);
      Assert.False(info.Items[1].Sending);
      Assert.Equal("queued", info.Items[0].Target);
      Assert.Equal(unknown, info.Items[1].Target);
      Assert.Equal(PushDispatcher.AllDevicesTarget, info.Items[2].Target);
   }

   private async Task<string> AddMessageAsync(string title, PushMessageState state, DateTime queued, string target = "someone", int devices = 1,
      string? id = null) {
      id ??= Ulid.NewUlid().ToString();
      await using var db = _db.Context();
      db.ta_PushMessages.Add(new ta_PushMessage {
         cPushMessageId = id, cPushMessageSource = "Tests", cPushMessageTargetKind = (int)PushTargetKind.User, cPushMessageTarget = target,
         cPushMessageTitle = title, cPushMessageBody = "body", cPushMessageState = (int)state, cPushMessageDeviceCount = devices,
         cPushMessageQueuedAt = queued, cPushMessageFinishedAt = queued, ustamp = queued, datestamp = queued
      });
      for (var i = 0; i < devices; i++)
         db.ta_PushMessageDevices.Add(new ta_PushMessageDevice {
            cPushMessageDeviceId = Ulid.NewUlid().ToString(), cPushMessageId = id, cPushMessageDeviceName = "d" + i,
            cPushMessageDeviceTokenTail = "abcdefgh", cPushMessageDeviceResult = (int)PushDeviceResult.Sent, ustamp = queued, datestamp = queued
         });
      await db.SaveChangesAsync(Ct);
      return id;
   }

   [Fact]
   public async Task HistoryFiltersAndPages() {
      var h = new PushHarness(_db);
      var now = DateTime.UtcNow;
      var sent = await AddMessageAsync("Invoice ready", PushMessageState.Sent, now.AddDays(-1), "alice");
      await AddMessageAsync("Order shipped", PushMessageState.Failed, now.AddDays(-2), "bob");
      await AddMessageAsync("Order cancelled", PushMessageState.Skipped, now.AddDays(-10), "bob");
      await AddMessageAsync("Reminder", PushMessageState.PartlySent, now.AddHours(-1), "carol", devices: 3);
      var service = h.Service(PushHarness.Manager());

      var all = await service.GetMeta_PushHistory(null, null, null, null, 1, 50);
      Assert.Equal(4, all.Total);
      Assert.Equal(4, all.AllMessages);
      Assert.Equal(["Reminder", "Invoice ready", "Order shipped", "Order cancelled"], all.Items.Select(m => m.cPushMessageTitle));

      Assert.Equal(["Invoice ready"], (await service.GetMeta_PushHistory(null, null, (int)PushMessageState.Sent, null, 1, 50)).Items.Select(m => m.cPushMessageTitle));
      var search = await service.GetMeta_PushHistory(null, null, null, "order", 1, 50);
      Assert.Equal(2, search.Total);
      Assert.Equal(4, search.AllMessages);
      Assert.Equal(2, (await service.GetMeta_PushHistory(null, null, null, "bob", 1, 50)).Total);
      Assert.Equal(["Reminder", "Invoice ready"], (await service.GetMeta_PushHistory(now.AddDays(-1.5), now, null, null, 1, 50)).Items.Select(m => m.cPushMessageTitle));
      Assert.Equal(["Order shipped", "Order cancelled"], (await service.GetMeta_PushHistory(null, now.AddDays(-1.5), null, null, 1, 50)).Items.Select(m => m.cPushMessageTitle));
      var second = await service.GetMeta_PushHistory(null, null, null, null, 2, 3);
      Assert.Equal(["Order cancelled"], second.Items.Select(m => m.cPushMessageTitle));
      Assert.Equal(4, second.Total);
      Assert.Equal(400, await StatusOf(() => service.GetMeta_PushHistory(null, null, null, null, 0, 10)));

      var detail = await service.GetMeta_PushHistoryMessage(sent);
      Assert.Equal("Invoice ready", detail.Message.cPushMessageTitle);
      Assert.Single(detail.Devices);
      Assert.Equal(404, await StatusOf(() => service.GetMeta_PushHistoryMessage(Ulid.NewUlid().ToString())));
   }

   [Fact]
   public async Task HistoryRetentionRemovesOldMessagesWithTheirDevicesButKeepsTheCurrentOne() {
      var now = DateTime.UtcNow;
      var old = await AddMessageAsync("old", PushMessageState.Sent, now.AddDays(-31), devices: 2);
      var current = await AddMessageAsync("current", PushMessageState.Sending, now.AddDays(-40));
      var recent = await AddMessageAsync("recent", PushMessageState.Sent, now.AddDays(-29));
      await using (var db = _db.Context())
         Assert.Equal(1, await PushHistoryRetention.RunAsync(db, 30, now, current, Ct));
      await using (var db = _db.Context()) {
         Assert.Equal(new[] { current, recent }.Order(), (await db.ta_PushMessages.Select(m => m.cPushMessageId).ToListAsync(Ct)).Order());
         Assert.Equal(0, await db.ta_PushMessageDevices.CountAsync(d => d.cPushMessageId == old, Ct));
         Assert.Equal(2, await db.ta_PushMessageDevices.CountAsync(Ct));
      }
   }

   [Fact]
   public async Task ClearHistoryRemovesEverythingButTheMessageBeingSent() {
      var h = new PushHarness(_db);
      await AddMessageAsync("a", PushMessageState.Sent, DateTime.UtcNow, devices: 2);
      await AddMessageAsync("b", PushMessageState.Failed, DateTime.UtcNow);
      var service = h.Service(PushHarness.Manager());
      Assert.Equal(2, await service.PostGetMeta_PushHistoryClear());
      await using (var db = _db.Context()) {
         Assert.Equal(0, await db.ta_PushMessages.CountAsync(Ct));
         Assert.Equal(0, await db.ta_PushMessageDevices.CountAsync(Ct));
      }

      // A message the worker is sending right now stays.
      var user = await _db.AddUserAsync("sending");
      h.Queue.TryEnqueue(PushQueueEntry.ForUser(user, Note()));
      var taken = (await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct))!;
      await AddMessageAsync("running", PushMessageState.Sending, DateTime.UtcNow, devices: 1, id: taken.MessageId);
      await AddMessageAsync("gone", PushMessageState.Sent, DateTime.UtcNow);
      Assert.Equal(1, await service.PostGetMeta_PushHistoryClear());
      await using (var db = _db.Context()) {
         Assert.Equal([taken.MessageId], await db.ta_PushMessages.Select(m => m.cPushMessageId).ToListAsync(Ct));
         Assert.Equal(1, await db.ta_PushMessageDevices.CountAsync(Ct));
      }
   }

   #endregion
}
