using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.IntegrationTests.Push;

/// <summary>
/// <see cref="IPushNotification"/> on a temporary database on the local SQL Server, sent by the real worker through a fake
/// transport: users, one device and a broadcast, with the history they leave.
/// </summary>
public sealed class PushNotificationHostIntegrationTests(SqlServerDatabase database) : IAsyncLifetime
{
   private PushTestDb _db = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   public async ValueTask InitializeAsync() => _db = await PushTestDb.CreateAsync(database, withPush: true, Ct);

   public ValueTask DisposeAsync() => ValueTask.CompletedTask;

   private static string Token(string name) => "token-" + name + "-" + Guid.NewGuid().ToString("N");

   private async Task<ta_PushMessage> MessageAsync(string id) {
      await using var db = _db.Context();
      return await db.ta_PushMessages.AsNoTracking().SingleAsync(x => x.cPushMessageId == id, Ct);
   }

   /// <summary>Sends every queued entry the way the worker loop does.</summary>
   private static async Task<List<PushQueueEntry>> DrainAsync(PushHarness h) {
      var sent = new List<PushQueueEntry>();
      while (h.Queue.Snapshot().Waiting.Length > 0) {
         var entry = await h.Queue.TakeAsync(TimeSpan.FromSeconds(5), Ct);
         Assert.NotNull(entry);
         await h.Worker.ProcessAsync(entry, Ct);
         h.Queue.Finish(entry);
         if (entry.TargetKind == PushTargetKind.AllDevices) h.Queue.ReleaseBroadcast(entry.MessageId);
         sent.Add(entry);
      }
      return sent;
   }

   [Fact]
   public async Task SendingToSeveralUsersWritesTheHistoryWithTheDefaultTitleAndSource() {
      var h = new PushHarness(_db);
      var ann = await _db.AddUserAsync("ann");
      var ben = await _db.AddUserAsync("ben");
      var annToken = Token("ann");
      var benToken = Token("ben");
      await _db.AddDeviceAsync(ann, annToken);
      await _db.AddDeviceAsync(ben, benToken);

      Assert.True(h.Notifier.SendMessage([ann, ben, ann], "Your order is ready"));
      var sent = await DrainAsync(h);

      Assert.Equal(2, sent.Count);
      Assert.Equal(2, h.Transport.Calls.Count);
      Assert.All(h.Transport.Calls, c => Assert.Equal("Test App", c.Data[PushDataKeys.Title]));
      Assert.Equal(annToken, Assert.Single(h.Transport.Calls.Single(c => c.Data[PushDataKeys.User] == ann).Tokens));
      Assert.Equal(benToken, Assert.Single(h.Transport.Calls.Single(c => c.Data[PushDataKeys.User] == ben).Tokens));
      foreach (var (entry, account) in sent.Zip(new[] { "ann", "ben" })) {
         var message = await MessageAsync(entry.MessageId);
         Assert.Equal("Test App", message.cPushMessageTitle);
         Assert.Equal("Your order is ready", message.cPushMessageBody);
         Assert.Equal(IPushNotification.DefaultSource, message.cPushMessageSource);
         Assert.Equal((int)PushTargetKind.User, message.cPushMessageTargetKind);
         Assert.Equal(account, message.cPushMessageTarget);
         Assert.Equal((int)PushMessageState.Sent, message.cPushMessageState);
      }
   }

   [Fact]
   public async Task DeviceMessageReachesOnlyThatDeviceAndIsNotSentAfterTheDeviceChangedOwner() {
      var h = new PushHarness(_db);
      var gina = await _db.AddUserAsync("gina");
      var phone = Token("phone");
      var phoneId = await _db.AddDeviceAsync(gina, phone, name: "Pixel");
      await _db.AddDeviceAsync(gina, Token("tablet"), name: "Tab");

      await h.Notifier.SendDeviceMessageAsync(phoneId, new PushNotification {
         Title = "Approval", Body = "Please sign", Navigation = "approval.editor", NavigationArgument = "R1", Source = "Approvals"
      }, Ct);
      var entry = Assert.Single(await DrainAsync(h));

      var call = Assert.Single(h.Transport.Calls);
      Assert.Equal([phone], call.Tokens);
      Assert.Equal(gina, call.Data[PushDataKeys.User]);
      Assert.Equal("approval.editor", call.Data[PushDataKeys.Navigation]);
      var message = await MessageAsync(entry.MessageId);
      Assert.Equal("gina · Pixel", message.cPushMessageTarget);
      Assert.Equal((int)PushTargetKind.Device, message.cPushMessageTargetKind);
      Assert.Equal("Approvals", message.cPushMessageSource);
      Assert.Equal("approval.editor R1", message.cPushMessageNavigation);
      Assert.Equal(gina, message.cUserId);
      Assert.Equal(1, message.cPushMessageDeviceCount);
      Assert.Equal((int)PushMessageState.Sent, message.cPushMessageState);

      // Queued for gina, then the device is registered by another user: it is not sent to.
      Assert.True(h.Notifier.SendDeviceMessage(phoneId, "Only for gina"));
      var hal = await _db.AddUserAsync("hal");
      await using (var db = _db.Context())
         await db.ta_PushDevices.Where(x => x.cPushDeviceId == phoneId).ExecuteUpdateAsync(s => s.SetProperty(x => x.cUserId, hal), Ct);
      var moved = Assert.Single(await DrainAsync(h));
      Assert.Single(h.Transport.Calls);
      var failed = await MessageAsync(moved.MessageId);
      Assert.Equal((int)PushMessageState.Failed, failed.cPushMessageState);
      Assert.Equal(0, failed.cPushMessageDeviceCount);
      Assert.Equal(gina, failed.cUserId);

      Assert.Throws<KeyNotFoundException>(() => h.Notifier.SendDeviceMessage(Ulid.NewUlid().ToString(), "x"));
      await Assert.ThrowsAsync<KeyNotFoundException>(() => h.Notifier.SendDeviceMessageAsync(Ulid.NewUlid().ToString(), "x", Ct));
   }

   [Fact]
   public async Task BroadcastFromHostCodeReachesEveryDeviceAndBlocksTheManagerWhileQueued() {
      var h = new PushHarness(_db);
      var ann = await _db.AddUserAsync("ann");
      var ben = await _db.AddUserAsync("ben");
      string[] tokens = [Token("a1"), Token("a2"), Token("b1")];
      await _db.AddDeviceAsync(ann, tokens[0]);
      await _db.AddDeviceAsync(ann, tokens[1]);
      await _db.AddDeviceAsync(ben, tokens[2]);
      var manager = h.Service(PushHarness.Manager("boss"));

      Assert.True(h.Notifier.Broadcast(new PushNotification { Body = "Maintenance tonight", Navigation = "news" }));
      Assert.False(h.Notifier.Broadcast("Second"));
      var conflict = await Assert.ThrowsAsync<ActionException>(() => manager.PostGetMeta_PushBroadcast(new PushBroadcastRequest { Title = "T", Body = "B" }));
      Assert.Equal(409, conflict.StatusCode);
      var summary = (await manager.GetMeta_PushStatus()).LastBroadcast!;
      Assert.Equal(3, summary.Devices);
      Assert.Equal(2, summary.Users);
      Assert.Equal(IPushNotification.DefaultSource, summary.StartedBy);

      var entry = Assert.Single(await DrainAsync(h));
      Assert.Equal(tokens.Order(), h.Transport.Calls.SelectMany(c => c.Tokens).Order());
      Assert.All(h.Transport.Calls, c => Assert.Equal("news", c.Data[PushDataKeys.Navigation]));
      var message = await MessageAsync(entry.MessageId);
      Assert.Equal(PushDispatcher.AllDevicesTarget, message.cPushMessageTarget);
      Assert.Equal("Test App", message.cPushMessageTitle);
      Assert.Equal(IPushNotification.DefaultSource, message.cPushMessageSource);
      Assert.Equal("news", message.cPushMessageNavigation);
      Assert.Equal(3, message.cPushMessageSentCount);
      Assert.Equal((int)PushMessageState.Sent, message.cPushMessageState);

      // The slot is free again once the broadcast was sent.
      await h.Notifier.BroadcastAsync("Title", "Next", Ct);
   }
}
