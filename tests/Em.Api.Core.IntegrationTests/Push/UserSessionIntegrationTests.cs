using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.IntegrationTests.Push;

/// <summary>The User Manager's Sessions tab: <c>GetMeta_UserSessions</c> and <c>PostGetMeta_UserSessionDelete</c>.</summary>
public sealed class UserSessionIntegrationTests(SqlServerDatabase database) : IAsyncLifetime
{
   private PushTestDb _db = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   public async ValueTask InitializeAsync() => _db = await PushTestDb.CreateAsync(database, withPush: false, Ct);

   public ValueTask DisposeAsync() => ValueTask.CompletedTask;

   private CredentialServices Credentials(ActionRequest request) =>
      new(_db.Context()) { App = TestEmApp.ForCore(_db, pushDevices: false), Request = request };

   private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<ActionException>(action)).StatusCode;

   private async Task<SessionState> StateOf(string sessionId) {
      await using var db = _db.Context();
      return (await db.ta_UserSessions.AsNoTracking().SingleAsync(s => s.cUserSessionId == sessionId, Ct)).cUserSessionState;
   }

   [Fact]
   public async Task ListShowsActiveSessionsOfEveryUserWithAccountAndDevice() {
      var alice = await _db.AddUserAsync("sess-alice");
      var bob = await _db.AddUserAsync("sess-bob");
      var now = DateTime.UtcNow;
      var phone = Ulid.NewUlid().ToString();
      var a1 = await _db.AddSessionAsync(alice, UserDeviceIntegrationTests.ClientJson(phone, "Pixel", now));
      var b1 = await _db.AddSessionAsync(bob, null);
      var revoked = await _db.AddSessionAsync(bob, null, SessionState.Revoked);
      var expired = await _db.AddSessionAsync(bob, null, expiry: now.AddMinutes(-1));

      var holder = UserDeviceIntegrationTests.ClaimHolder() with { cUserSessionId = b1 };
      var sessions = await Credentials(holder).GetMeta_UserSessions();
      var ids = sessions.Select(s => s.SessionId).ToArray();

      Assert.Contains(a1, ids);
      Assert.Contains(b1, ids);
      Assert.DoesNotContain(revoked, ids);
      Assert.DoesNotContain(expired, ids);

      var a = sessions.Single(s => s.SessionId == a1);
      Assert.Equal("sess-alice", a.UserAccount);
      Assert.Equal("Name of sess-alice", a.FullName);
      Assert.Equal("Pixel", a.DeviceName);
      Assert.Equal(phone, a.InstallId);
      Assert.Equal("10.0.0.5", a.IpAddress);
      Assert.False(a.IsCurrent);
      Assert.True(sessions.Single(s => s.SessionId == b1).IsCurrent);
   }

   [Fact]
   public async Task DeleteRevokesNamedSessionsOrEverySessionOfAUserButNeverTheCallersOwn() {
      var user = await _db.AddUserAsync("sess-delete");
      var s1 = await _db.AddSessionAsync(user, null);
      var s2 = await _db.AddSessionAsync(user, null);
      var s3 = await _db.AddSessionAsync(user, null);
      var own = await _db.AddSessionAsync(user, null);

      Assert.Equal(1, await Credentials(UserDeviceIntegrationTests.ClaimHolder()).PostGetMeta_UserSessionDelete(new UserSessionDelete { SessionIds = [s1] }));
      Assert.Equal(SessionState.Revoked, await StateOf(s1));
      Assert.Equal(SessionState.Active, await StateOf(s2));

      // Already deleted: 404. Naming the caller's own session: 400.
      Assert.Equal(404, await StatusOf(() => Credentials(UserDeviceIntegrationTests.ClaimHolder()).PostGetMeta_UserSessionDelete(new UserSessionDelete { SessionIds = [s1] })));
      var self = new ActionRequest { cUserId = user, cUserSessionId = own, Source = CallerSource.AccessToken, IsAdmin = true };
      Assert.Equal(400, await StatusOf(() => Credentials(self).PostGetMeta_UserSessionDelete(new UserSessionDelete { SessionIds = [own] })));

      // Every session of the user, the caller's own excepted.
      Assert.Equal(2, await Credentials(self).PostGetMeta_UserSessionDelete(new UserSessionDelete { UserId = user }));
      Assert.Equal(SessionState.Revoked, await StateOf(s2));
      Assert.Equal(SessionState.Revoked, await StateOf(s3));
      Assert.Equal(SessionState.Active, await StateOf(own));

      Assert.Equal(400, await StatusOf(() => Credentials(UserDeviceIntegrationTests.ClaimHolder()).PostGetMeta_UserSessionDelete(new UserSessionDelete())));
      Assert.Equal(400, await StatusOf(() => Credentials(UserDeviceIntegrationTests.Debugger()).PostGetMeta_UserSessionDelete(new UserSessionDelete { UserId = Defaults.AdminUserId })));
   }

   [Fact]
   public async Task SessionActionsNeedUserManagerAccess() {
      var plain = await _db.AddUserAsync("sess-plain");
      var session = await _db.AddSessionAsync(plain, null);
      var noClaim = new ActionRequest { cUserId = plain, Source = CallerSource.AccessToken };

      Assert.Equal(403, await StatusOf(() => Credentials(noClaim).GetMeta_UserSessions()));
      Assert.Equal(403, await StatusOf(() => Credentials(noClaim).PostGetMeta_UserSessionDelete(new UserSessionDelete { SessionIds = [session] })));
      Assert.Equal(401, await StatusOf(() => Credentials(ActionRequest.None).GetMeta_UserSessions()));

      Assert.NotEmpty(await Credentials(UserDeviceIntegrationTests.Debugger()).GetMeta_UserSessions());
      Assert.Equal(1, await Credentials(UserDeviceIntegrationTests.Debugger()).PostGetMeta_UserSessionDelete(new UserSessionDelete { SessionIds = [session] }));
   }
}
