using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Api.Core.Tests.Push;

/// <summary>Push notification pieces that need no database: validation, the queue, the key envelope and the device list.</summary>
public sealed class PushUnitTests
{
   private static readonly string InstallA = Ulid.NewUlid().ToString();
   private static readonly string InstallB = Ulid.NewUlid().ToString();

   private static PushNotification Notification() => new() { Title = "Title", Body = "Body" };

   #region Sender and queue

   [Fact]
   public async Task FullQueueReturnsFalseCountsDroppedAndThrowsOnSendToUserAsync() {
      var options = new PushServerOptions { QueueCapacity = 1 };
      var queue = new PushQueue(options);
      var runtime = new PushRuntime(options, NullLogger<PushRuntime>.Instance);
      IPushNotificationSender sender = new PushNotificationSender(queue, runtime, NullLogger<PushNotificationSender>.Instance);

      Assert.True(sender.TrySendToUser("01JUSER", Notification()));
      Assert.False(sender.TrySendToUser("01JUSER", Notification()));
      await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendToUserAsync("01JUSER", Notification(), TestContext.Current.CancellationToken));

      var status = new PushStatusInfo();
      runtime.Fill(status);
      Assert.Equal(1, status.Enqueued);
      Assert.Equal(2, status.Dropped);
      Assert.Single(queue.Snapshot().Waiting);
   }

   [Fact]
   public void SendToSeveralUsersQueuesOneMessagePerDistinctUser() {
      var options = new PushServerOptions();
      var queue = new PushQueue(options);
      var runtime = new PushRuntime(options, NullLogger<PushRuntime>.Instance);
      IPushNotificationSender sender = new PushNotificationSender(queue, runtime, NullLogger<PushNotificationSender>.Instance);

      Assert.True(sender.TrySendToUsers(["A", " A ", "B", "", " "], Notification()));
      var waiting = queue.Snapshot().Waiting;
      Assert.Equal(["A", "B"], waiting.Select(e => e.UserId));
      Assert.All(waiting, e => Assert.Equal(PushTargetKind.User, e.TargetKind));
   }

   [Fact]
   public void SenderValidatesBeforeQueueing() {
      var options = new PushServerOptions();
      var queue = new PushQueue(options);
      IPushNotificationSender sender = new PushNotificationSender(queue, new PushRuntime(options, NullLogger<PushRuntime>.Instance),
         NullLogger<PushNotificationSender>.Instance);
      var bad = Notification();
      bad.Data["em.nav"] = "x";
      Assert.Throws<ArgumentException>(() => sender.TrySendToUser("01JUSER", bad));
      Assert.Throws<ArgumentException>(() => sender.TrySendToUser(" ", Notification()));
      Assert.Empty(queue.Snapshot().Waiting);
   }

   [Fact]
   public void QueueEntryKeepsTheNotificationAndBuildsTheHistoryNavigation() {
      var notification = Notification();
      notification.Navigation = "orders.editor";
      notification.NavigationArgument = "42";
      notification.Source = " Orders ";
      notification.Data["k"] = "v";
      var entry = PushQueueEntry.ForUser("01JUSER", notification);
      Assert.Equal("Orders", entry.Source);
      Assert.Equal("orders.editor 42", entry.HistoryNavigation());
      var back = entry.ToNotification();
      Assert.Equal("v", back.Data["k"]);
      Assert.Equal("42", back.NavigationArgument);
      Assert.Null(PushQueueEntry.ForUser("u", Notification()).HistoryNavigation());
   }

   [Fact]
   public void OnlyOneBroadcastCanBeReserved() {
      var queue = new PushQueue(new PushServerOptions());
      Assert.True(queue.TryReserveBroadcast("one"));
      Assert.False(queue.TryReserveBroadcast("two"));
      queue.ReleaseBroadcast("two");
      Assert.False(queue.TryReserveBroadcast("two"));
      queue.ReleaseBroadcast("one");
      Assert.True(queue.TryReserveBroadcast("two"));
   }

   [Theory]
   [InlineData(3, 3, PushMessageState.Sent)]
   [InlineData(3, 1, PushMessageState.PartlySent)]
   [InlineData(3, 0, PushMessageState.Failed)]
   [InlineData(0, 0, PushMessageState.Failed)]
   public void HistoryStateFollowsTheDeviceCounts(int devices, int sent, PushMessageState state) =>
      Assert.Equal(state, PushHistoryWriter.StateOf(devices, sent));

   [Theory]
   [InlineData(0, 10_000, 3, 30)]
   [InlineData(60, 0, 3, 30)]
   [InlineData(60, 10_000, -1, 30)]
   [InlineData(60, 10_000, 3, 0)]
   public void InvalidServerOptionsAreRefused(int days, int capacity, int retries, int history) {
      var builder = new EmAppBuilder { Services = new ServiceCollection() };
      Assert.ThrowsAny<Exception>(() => builder.AddPushNotifications(o => {
         o.InactiveDeviceDays = days; o.QueueCapacity = capacity; o.RetryCount = retries; o.HistoryDays = history;
      }));
   }

   [Fact]
   public async Task TransportRefusesAKeyOlderThanTheLastReset() {
      // A send that still holds the removed or replaced key must not create its Firebase app again.
      using var transport = new FirebasePushTransport(NullLogger<FirebasePushTransport>.Instance);
      transport.Reset(5);
      var message = new PushTransportMessage(new Dictionary<string, string> { ["title"] = "T" }, null, TimeSpan.FromMinutes(1));
      var results = await transport.SendAsync(new PushCredentialMaterial(4, "{}", "demo-project"), message, ["a", "b"],
         TestContext.Current.CancellationToken);
      Assert.Equal(2, results.Count);
      Assert.All(results, r => Assert.Equal(new PushTokenResult(PushTokenOutcome.Failed, FirebasePushTransport.ReplacedCredentialError), r));
   }

   #endregion

   #region Key file and envelope

   [Fact]
   public void KeyEnvelopeEncryptsAndDecryptsBack() {
      var key = RandomNumberGenerator.GetBytes(32);
      const string secret = "{\"type\":\"service_account\",\"private_key\":\"-----BEGIN PRIVATE KEY-----\"}";
      var box = EmSecretBox.Encrypt(key, secret);
      Assert.Equal(1, box[0]);
      Assert.DoesNotContain("service_account", System.Text.Encoding.UTF8.GetString(box));
      Assert.Equal(secret, EmSecretBox.Decrypt(key, box, "push"));
      Assert.NotEqual(box, EmSecretBox.Encrypt(key, secret));

      Assert.ThrowsAny<CryptographicException>(() => EmSecretBox.Decrypt(RandomNumberGenerator.GetBytes(32), box, "push"));
      var tampered = (byte[])box.Clone();
      tampered[^1] ^= 1;
      Assert.ThrowsAny<CryptographicException>(() => EmSecretBox.Decrypt(key, tampered, "push"));
      Assert.ThrowsAny<CryptographicException>(() => EmSecretBox.Decrypt(key, [2, 0, 0], "push"));
   }

   private const string ValidKey = """
      {"type":"service_account","project_id":"demo-project","client_email":"push@demo-project.example","private_key_id":"abc123","private_key":"-----BEGIN PRIVATE KEY-----\nX\n-----END PRIVATE KEY-----\n"}
      """;

   [Fact]
   public void ValidKeyFileIsRead() {
      var account = PushServiceAccount.Parse(ValidKey);
      Assert.Equal("demo-project", account.ProjectId);
      Assert.Equal("push@demo-project.example", account.ClientEmail);
      Assert.Equal("abc123", account.PrivateKeyId);
   }

   [Theory]
   [InlineData(null)]
   [InlineData("")]
   [InlineData("{ not json")]
   [InlineData("[1,2]")]
   [InlineData("{\"project_id\":\"p\",\"client_email\":\"e\",\"private_key\":\"k\"}")]
   [InlineData("{\"type\":\"authorized_user\",\"project_id\":\"p\",\"client_email\":\"e\",\"private_key\":\"k\"}")]
   [InlineData("{\"type\":\"service_account\",\"client_email\":\"e\",\"private_key\":\"k\"}")]
   [InlineData("{\"type\":\"service_account\",\"project_id\":\"p\",\"private_key\":\"k\"}")]
   [InlineData("{\"type\":\"service_account\",\"project_id\":\"p\",\"client_email\":\"e\"}")]
   [InlineData("{\"type\":\"service_account\",\"project_id\":\" \",\"client_email\":\"e\",\"private_key\":\"k\"}")]
   public void BrokenKeyFilesAreRefusedWith400(string? json) {
      var error = Assert.Throws<ActionException>(() => PushServiceAccount.Parse(json));
      Assert.Equal(400, error.StatusCode);
   }

   [Fact]
   public void OversizedKeyFileIsRefused() {
      var json = "{\"type\":\"service_account\",\"pad\":\"" + new string('x', PushServiceAccount.MaxJsonLength) + "\"}";
      Assert.Equal(400, Assert.Throws<ActionException>(() => PushServiceAccount.Parse(json)).StatusCode);
   }

   #endregion

   #region Session client and device list

   [Fact]
   public void SessionClientIsReadFromTheHeaderAndTheConnection() {
      var http = new DefaultHttpContext();
      http.Request.Headers[Defaults.ClientHeader] = ClientHeaderProtocol.Create(InstallA, "Android", "14", "Pixel 8", "app.id", "1.0.0");
      http.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:10.1.2.3");
      var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
      var client = SessionClientInfo.FromRequest(http, now);
      Assert.True(client.HasHeader);
      Assert.Equal(InstallA, client.Header.InstallId);
      Assert.Equal("android", client.Header.Platform);
      Assert.Equal("10.1.2.3", client.Ip);

      var stored = SessionClientInfo.Read(SessionClientInfo.ForNewSession(client));
      Assert.Equal(InstallA, stored.InstallId);
      Assert.Equal("Pixel 8", stored.DeviceName);
      Assert.Equal("10.1.2.3", stored.Ip);
      Assert.Equal(now, stored.SeenAt);
      Assert.Equal(now, stored.SignedInAt);
   }

   [Fact]
   public void SessionWithoutHeaderStillRecordsTheAddressAndTime() {
      var now = DateTime.UtcNow;
      var client = SessionClientInfo.FromRequest(new DefaultHttpContext(), now);
      Assert.False(client.HasHeader);
      var stored = SessionClientInfo.Read(SessionClientInfo.ForNewSession(client));
      Assert.False(stored.HasDetails);
      Assert.NotNull(stored.SignedInAt);
      Assert.False(SessionClientInfo.FromRequest(null, now).HasHeader);
   }

   [Fact]
   public void RotationKeepsOtherContentAndTheOldHeaderWhenTheRequestHasNone() {
      var signedIn = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
      var first = new SessionClient(ClientHeaderProtocol.Read(ClientHeaderProtocol.Create(InstallA, "android", "14", "Pixel", "app", "1.0")), "10.0.0.1", signedIn);
      var json = JsonNode.Parse(SessionClientInfo.ForNewSession(first))!.AsObject();
      json["custom"] = "kept";
      var renewedAt = signedIn.AddDays(1);

      var rotated = SessionClientInfo.ForRotation(json.ToJsonString(), new SessionClient(ClientHeaderValues.Empty, "10.0.0.9", renewedAt), signedIn);
      Assert.Equal("kept", JsonNode.Parse(rotated)!["custom"]!.GetValue<string>());
      var stored = SessionClientInfo.Read(rotated);
      Assert.Equal(InstallA, stored.InstallId);
      Assert.Equal("Pixel", stored.DeviceName);
      Assert.Equal("10.0.0.9", stored.Ip);
      Assert.Equal(renewedAt, stored.SeenAt);
      Assert.Equal(signedIn, stored.SignedInAt);

      var newer = new SessionClient(ClientHeaderProtocol.Read(ClientHeaderProtocol.Create(InstallA, "android", "15", "Pixel", "app", "1.1")), "10.0.0.9", renewedAt);
      var updated = SessionClientInfo.Read(SessionClientInfo.ForRotation(rotated, newer, signedIn));
      Assert.Equal("15", updated.OsVersion);
      Assert.Equal("1.1", updated.AppVersion);
   }

   [Fact]
   public void RotationOfARowWithoutClientInfoStartsFromThePreviousStart() {
      var started = new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc);
      foreach (var previous in new string?[] { null, "", "{broken", "{\"other\":1}" }) {
         var json = SessionClientInfo.ForRotation(previous, new SessionClient(ClientHeaderValues.Empty, "", started.AddHours(1)), started);
         Assert.Equal(started, SessionClientInfo.Read(json).SignedInAt);
      }
      Assert.Equal(StoredSessionClient.None, SessionClientInfo.Read("{broken"));
   }

   private static string SessionJson(string installId, string device, DateTime seen, DateTime signedIn) =>
      SessionClientInfo.ForRotation(SessionClientInfo.ForNewSession(new SessionClient(
         ClientHeaderProtocol.Read(ClientHeaderProtocol.Create(installId, "android", "14", device, "app", "1.0")), "10.0.0.1", signedIn)),
         new SessionClient(ClientHeaderValues.Empty, "10.0.0.2", seen), signedIn);

   [Fact]
   public void MergeJoinsSessionsAndPushRowsPerInstallation() {
      var t0 = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
      UserSessionSnapshot[] sessions = [
         new("S1", t0.AddHours(1), t0.AddDays(30), SessionJson(InstallA, "Phone", t0.AddHours(1), t0)),
         new("S2", t0.AddHours(5), t0.AddDays(30), SessionJson(InstallA, "Phone renamed", t0.AddHours(5), t0.AddHours(5))),
         new("S3", t0.AddHours(2), t0.AddDays(30), null)
      ];
      UserPushDevice[] push = [
         new("P1", InstallA.ToLowerInvariant(), "android", "app", "Phone", "tailA001", t0.AddHours(9)),
         new("P2", InstallB, "android", "app", "Tablet", "tailB001", t0.AddHours(3)),
         new("P3", "", "android", "app", "Old", "tailC001", t0)
      ];

      var rows = UserDevices.Merge(sessions, push);
      Assert.Equal(4, rows.Length);

      var a = rows[0];
      Assert.Equal(InstallA, a.InstallId);
      Assert.Equal("Phone renamed", a.DeviceName);
      Assert.Equal(["S2", "S1"], a.Sessions.Select(s => s.SessionId));
      Assert.Equal("P1", a.Push!.Id);
      Assert.Equal(t0.AddHours(9), a.LastActive);
      Assert.Equal(t0.AddHours(1), a.Sessions.Single(s => s.SessionId == "S1").LastRotatedAt);
      Assert.Null(a.Sessions.Single(s => s.SessionId == "S2").LastRotatedAt);

      var b = rows.Single(r => r.InstallId == InstallB);
      Assert.Empty(b.Sessions);
      Assert.Equal("Tablet", b.DeviceName);
      Assert.Equal("P2", b.Push!.Id);

      var unknown = rows.Single(r => r.Sessions.Any(s => s.SessionId == "S3"));
      Assert.Equal("", unknown.InstallId);
      Assert.Null(unknown.Push);

      Assert.Contains(rows, r => r.Push?.Id == "P3" && r.InstallId == "" && r.Sessions.Length == 0);
   }

   [Fact]
   public void MergeKeepsTheNewestPushRowWhenAnInstallationHasTwo() {
      var t0 = DateTime.UtcNow;
      var rows = UserDevices.Merge(
         [new UserSessionSnapshot("S1", t0, t0.AddDays(1), SessionJson(InstallA, "Phone", t0, t0))],
         [new UserPushDevice("Old", InstallA, "android", "app", "Phone", "old00000", t0.AddMinutes(-5)),
          new UserPushDevice("New", InstallA, "android", "app", "Phone", "new00000", t0.AddMinutes(5))]);
      Assert.Equal("New", Assert.Single(rows).Push!.Id);
   }

   #endregion

   #region Action metadata and the claim gate

   private static readonly MethodInfo HasRequiredClaim =
      typeof(EmApp).GetMethod("HasRequiredClaim", BindingFlags.NonPublic | BindingFlags.Static)!;

   private static bool Allowed(ActionRequest request, ActionDefinition action) => (bool)HasRequiredClaim.Invoke(null, [request, action])!;

   private static ActionDefinition[] PushActions() {
      var builder = new EmAppBuilder { Services = new ServiceCollection() };
      builder.AddPushNotifications();
      return [.. builder.ActionDefinitions.Where(a => a.MethodInfo.DeclaringType == typeof(PushNotificationServices))];
   }

   [Fact]
   public void ManagerActionsNeedTheManagerClaimAndRegistrationNeedsNone() {
      var actions = PushActions();
      Assert.Equal(13, actions.Length);
      var open = new[] { nameof(IPushNotificationServices.PostMeta_PushDeviceRegister), nameof(IPushNotificationServices.PostMeta_PushDeviceUnregister) };
      foreach (var action in actions) {
         Assert.Equal(Defaults.AdministrativeToolsModuleName, action.Module);
         Assert.Equal(open.Contains(action.ActionName) ? null : IPushNotificationServices.ManagerClaim, action.RequiredClaim);
         Assert.False(action.IsPublicAction);
      }
   }

   [Fact]
   public void ManagerActionsAreRefusedWithoutTheClaimAndAllowedWithIt() {
      var actions = PushActions();
      var manager = actions.Where(a => a.RequiredClaim is not null).ToArray();
      Assert.NotEmpty(manager);
      var plain = new ActionRequest { cUserId = "01JUSER", Source = CallerSource.AccessToken };
      var otherClaim = plain with { Claims = [new ClaimAction { ModuleName = Defaults.AdministrativeToolsModuleName, Name = "User Manager Access" }] };
      var holder = plain with { Claims = [new ClaimAction { ModuleName = Defaults.AdministrativeToolsModuleName, Name = IPushNotificationServices.ManagerClaim }] };
      foreach (var action in manager) {
         Assert.False(Allowed(plain, action));
         Assert.False(Allowed(otherClaim, action));
         Assert.True(Allowed(holder, action));
         Assert.True(Allowed(plain with { IsAdmin = true }, action));
      }
      foreach (var action in actions.Where(a => a.RequiredClaim is null)) Assert.True(Allowed(plain, action));
   }

   [Fact]
   public void HostWithoutPushRegistersNoPushPieces() {
      var builder = new EmAppBuilder { Services = new ServiceCollection() };
      Assert.DoesNotContain(builder.ActionDefinitions, a => a.MethodInfo.DeclaringType == typeof(PushNotificationServices));
      Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(IUserDeviceSource));
      Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(IHostedService) &&
         (d.ImplementationType == typeof(PushMaintenance) || d.ImplementationType == typeof(PushSendWorker)));

      builder.AddPushNotifications();
      Assert.Contains(builder.Services, d => d.ServiceType == typeof(IUserDeviceSource));
      Assert.Contains(builder.Services, d => d.ImplementationType == typeof(PushMaintenance));
      Assert.Throws<InvalidOperationException>(() => builder.AddPushNotifications());
   }

   #endregion
}
