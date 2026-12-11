using System.Text.Json.Nodes;
using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.IntegrationTests.Push;

/// <summary>
/// The User Editor's Devices tab (<c>GetMeta_UserDevices</c>, <c>PostMeta_UserDeviceRevoke</c>) and the client details
/// that sign in and renewal record on the session, on a database with the push tables.
/// </summary>
public sealed class UserDeviceIntegrationTests(SqlServerDatabase database) : IAsyncLifetime
{
   private PushTestDb _db = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   public async ValueTask InitializeAsync() => _db = await PushTestDb.CreateAsync(database, withPush: true, Ct);

   public ValueTask DisposeAsync() => ValueTask.CompletedTask;

   private static readonly ClaimAction UserManager = new() { ModuleName = Defaults.AdministrativeToolsModuleName, Name = IRobotServices.RobotClaim };

   internal static ActionRequest ClaimHolder() =>
      new() { cUserId = Ulid.NewUlid().ToString(), Source = CallerSource.AccessToken, Claims = [UserManager] };

   internal static ActionRequest Debugger() =>
      new() { cUserId = Defaults.DebuggerUserId, cUserAccount = Defaults.DebuggerUserAccount, Source = CallerSource.DebugToken, IsAdmin = true };

   private CredentialServices Credentials(ActionRequest request, bool pushDevices = true) =>
      new(_db.Context()) { App = TestEmApp.ForCore(_db, pushDevices: pushDevices), Request = request };

   private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<ActionException>(action)).StatusCode;

   internal static string ClientJson(string installId, string device, DateTime seen) =>
      SessionClientInfo.ForNewSession(new SessionClient(
         ClientHeaderProtocol.Read(ClientHeaderProtocol.Create(installId, "android", "14", device, "app.test", "1.0.0")), "10.0.0.5", seen));

   [Fact]
   public async Task DeviceListMergesSessionsAndPushRowsAndLeavesOutEndedSessions() {
      var user = await _db.AddUserAsync("devices");
      var phone = Ulid.NewUlid().ToString();
      var tablet = Ulid.NewUlid().ToString();
      var now = DateTime.UtcNow;
      var live = await _db.AddSessionAsync(user, ClientJson(phone, "Pixel", now));
      await _db.AddSessionAsync(user, ClientJson(phone, "Pixel", now), SessionState.Revoked);
      await _db.AddSessionAsync(user, ClientJson(tablet, "Tab", now), expiry: now.AddMinutes(-1));
      var legacy = await _db.AddSessionAsync(user, null);
      var pushId = await _db.AddDeviceAsync(user, "token-phone-12345678", phone, "Pixel");
      await _db.AddDeviceAsync(user, "token-tablet-87654321", tablet, "Tab");

      var devices = await Credentials(ClaimHolder()).GetMeta_UserDevices(user);

      Assert.Equal(3, devices.Length);
      var pixel = devices.Single(d => d.InstallId == phone);
      Assert.Equal([live], pixel.Sessions.Select(s => s.SessionId));
      Assert.Equal(pushId, pixel.Push!.Id);
      Assert.Equal("12345678", pixel.Push.TokenTail);
      Assert.Equal("10.0.0.5", pixel.IpAddress);
      var tab = devices.Single(d => d.InstallId == tablet);
      Assert.Empty(tab.Sessions);
      Assert.NotNull(tab.Push);
      var unknown = devices.Single(d => d.InstallId.Length == 0);
      Assert.Equal([legacy], unknown.Sessions.Select(s => s.SessionId));

      // Without the push feature the same list comes from the sessions alone.
      var sessionsOnly = await Credentials(ClaimHolder(), pushDevices: false).GetMeta_UserDevices(user);
      Assert.Equal(2, sessionsOnly.Length);
      Assert.All(sessionsOnly, d => Assert.Null(d.Push));
   }

   [Fact]
   public async Task RevokeEndsEverySessionOfTheInstallationAndDeletesItsToken() {
      var user = await _db.AddUserAsync("revoke");
      var phone = Ulid.NewUlid().ToString();
      var other = Ulid.NewUlid().ToString();
      var now = DateTime.UtcNow;
      var s1 = await _db.AddSessionAsync(user, ClientJson(phone, "Pixel", now));
      var s2 = await _db.AddSessionAsync(user, ClientJson(phone.ToLowerInvariant(), "Pixel", now));
      var keep = await _db.AddSessionAsync(user, ClientJson(other, "Other", now));
      await _db.AddDeviceAsync(user, "token-phone-aaaaaaaa", phone);
      var otherPush = await _db.AddDeviceAsync(user, "token-other-bbbbbbbb", other);

      await Credentials(ClaimHolder()).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user, InstallId = phone });

      await using (var db = _db.Context()) {
         var states = await db.ta_UserSessions.AsNoTracking().ToDictionaryAsync(s => s.cUserSessionId, s => s.cUserSessionState, Ct);
         Assert.Equal(SessionState.Revoked, states[s1]);
         Assert.Equal(SessionState.Revoked, states[s2]);
         Assert.Equal(SessionState.Active, states[keep]);
         Assert.Equal([otherPush], await db.ta_PushDevices.Select(d => d.cPushDeviceId).ToListAsync(Ct));
      }

      // Nothing left for that installation: 404. A session without an installation id is removed by its session id.
      Assert.Equal(404, await StatusOf(() => Credentials(ClaimHolder()).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user, InstallId = phone })));
      var legacy = await _db.AddSessionAsync(user, null);
      await Credentials(ClaimHolder()).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user, SessionId = legacy });
      await using (var db = _db.Context())
         Assert.Equal(SessionState.Revoked, (await db.ta_UserSessions.SingleAsync(s => s.cUserSessionId == legacy, Ct)).cUserSessionState);

      Assert.Equal(400, await StatusOf(() => Credentials(ClaimHolder()).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user, InstallId = "bad" })));
      Assert.Equal(400, await StatusOf(() => Credentials(ClaimHolder()).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user })));
   }

   [Fact]
   public async Task DeviceActionsNeedUserManagerAccessAndTheDebugBypassIsOnlyTheDebugger() {
      var user = await _db.AddUserAsync("target");
      var plain = await _db.AddUserAsync("plain");
      var revoke = new UserDeviceRevoke { UserId = user, InstallId = Ulid.NewUlid().ToString() };

      // A signed-in user without the claim, and a debug token acting as that user (Switch User), are both refused.
      var noClaim = new ActionRequest { cUserId = plain, Source = CallerSource.AccessToken };
      var impersonating = new ActionRequest { cUserId = plain, cUserAccount = "plain", Source = CallerSource.DebugToken, IsImpersonating = true };
      foreach (var request in new[] { noClaim, impersonating, noClaim with { Claims = [new ClaimAction { ModuleName = "Other", Name = IRobotServices.RobotClaim }] } }) {
         Assert.Equal(403, await StatusOf(() => Credentials(request).GetMeta_UserDevices(user)));
         Assert.Equal(403, await StatusOf(() => Credentials(request).PostMeta_UserDeviceRevoke(revoke)));
      }
      Assert.Equal(401, await StatusOf(() => Credentials(ActionRequest.None).GetMeta_UserDevices(user)));

      // The claim holder, an administrator (also through Switch User) and the debugger itself may.
      var allowed = new[] {
         ClaimHolder(), new ActionRequest { cUserId = plain, Source = CallerSource.AccessToken, IsAdmin = true },
         impersonating with { IsAdmin = true }, Debugger()
      };
      foreach (var request in allowed) Assert.Empty(await Credentials(request).GetMeta_UserDevices(user));

      Assert.Equal(400, await StatusOf(() => Credentials(Debugger()).GetMeta_UserDevices(Defaults.AdminUserId)));
      Assert.Equal(400, await StatusOf(() => Credentials(Debugger()).GetMeta_UserDevices(Defaults.DebuggerUserId)));
      Assert.Equal(400, await StatusOf(() => Credentials(Debugger()).GetMeta_UserDevices(" ")));
      Assert.Equal(404, await StatusOf(() => Credentials(Debugger()).GetMeta_UserDevices(Ulid.NewUlid().ToString())));
   }

   [Fact]
   public async Task SwitchUserFollowsTheRightsOfTheActiveAccount() {
      // A debug token request carries no loaded rights; the check reads those of the account being acted as.
      var user = await _db.AddUserAsync("switchtarget");
      var holder = await _db.AddUserAsync("switchholder");
      var expired = await _db.AddUserAsync("switchexpired");
      var plain = await _db.AddUserAsync("switchplain");
      var now = DateTime.Now;
      await using (var db = _db.Context()) {
         db.ta_UserClaims.Add(new ta_UserClaim {
            cUserClaimId = Ulid.NewUlid().ToString(), cUserId = holder, cUserClaimName = UserManager.Key,
            cUserClaimStart = now.AddDays(-1), cUserClaimExpiry = now.AddDays(1), datestamp = now
         });
         db.ta_UserClaims.Add(new ta_UserClaim {
            cUserClaimId = Ulid.NewUlid().ToString(), cUserId = expired, cUserClaimName = UserManager.Key,
            cUserClaimStart = now.AddDays(-10), cUserClaimExpiry = now.AddDays(-1), datestamp = now
         });
         await db.SaveChangesAsync(Ct);
      }
      ActionRequest ActingAs(string id) => new() { cUserId = id, Source = CallerSource.DebugToken, IsImpersonating = true };

      Assert.Empty(await Credentials(ActingAs(holder)).GetMeta_UserDevices(user));
      Assert.Equal(404, await StatusOf(() => Credentials(ActingAs(holder)).PostMeta_UserDeviceRevoke(
         new UserDeviceRevoke { UserId = user, InstallId = Ulid.NewUlid().ToString() })));
      foreach (var id in new[] { plain, expired }) {
         Assert.Equal(403, await StatusOf(() => Credentials(ActingAs(id)).GetMeta_UserDevices(user)));
         Assert.Equal(403, await StatusOf(() => Credentials(ActingAs(id)).PostMeta_UserDeviceRevoke(
            new UserDeviceRevoke { UserId = user, InstallId = Ulid.NewUlid().ToString() })));
      }
      // An access token request is never re-read: its rights were loaded by the gate.
      Assert.Equal(403, await StatusOf(() => Credentials(new ActionRequest { cUserId = holder, Source = CallerSource.AccessToken }).GetMeta_UserDevices(user)));
   }

   [Fact]
   public async Task SignInAndRenewalRecordTheClientAndRenewalKeepsOtherContent() {
      var user = await _db.AddUserAsync("signin");
      var install = Ulid.NewUlid().ToString();
      var accessor = new TestHttpContextAccessor();
      var tokens = new TokenServices(TestEmApp.ForCore(_db, accessor), _db.Context(), accessor);

      var http = new DefaultHttpContext();
      http.Request.Headers[Defaults.ClientHeader] = ClientHeaderProtocol.Create(install, "android", "14", "Pixel 8", "app.test", "1.0.0");
      http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.9.8.7");
      accessor.HttpContext = http;
      var issued = await tokens.IssueAsync(user);

      ta_UserSession first;
      await using (var db = _db.Context()) first = await db.ta_UserSessions.AsNoTracking().SingleAsync(Ct);
      var stored = SessionClientInfo.Read(first.json_object);
      Assert.Equal(install, stored.InstallId);
      Assert.Equal("Pixel 8", stored.DeviceName);
      Assert.Equal("10.9.8.7", stored.Ip);
      Assert.NotNull(stored.SignedInAt);

      // Something else keeps its own data in the same json_object.
      await using (var db = _db.Context()) {
         var row = await db.ta_UserSessions.AsTracking().SingleAsync(Ct);
         var json = JsonNode.Parse(row.json_object!)!.AsObject();
         json["other"] = "kept";
         row.json_object = json.ToJsonString();
         await db.SaveChangesAsync(Ct);
      }

      // The renewal comes without the header (an older client): the stored details stay, the address and time move on.
      var renewal = new DefaultHttpContext();
      renewal.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.9.8.8");
      accessor.HttpContext = renewal;
      await new TokenServices(TestEmApp.ForCore(_db, accessor), _db.Context(), accessor).RefreshAsync(issued.RefreshToken);

      await using (var db = _db.Context()) {
         var active = await db.ta_UserSessions.AsNoTracking().SingleAsync(s => s.cUserSessionState == SessionState.Active, Ct);
         Assert.NotEqual(first.cUserSessionId, active.cUserSessionId);
         Assert.Equal("kept", JsonNode.Parse(active.json_object!)!["other"]!.GetValue<string>());
         var renewed = SessionClientInfo.Read(active.json_object);
         Assert.Equal(install, renewed.InstallId);
         Assert.Equal("Pixel 8", renewed.DeviceName);
         Assert.Equal("10.9.8.8", renewed.Ip);
         Assert.Equal(stored.SignedInAt, renewed.SignedInAt);
      }

      var devices = await Credentials(ClaimHolder()).GetMeta_UserDevices(user);
      var device = Assert.Single(devices);
      Assert.Equal(install, device.InstallId);
      Assert.Single(device.Sessions);
   }
}
