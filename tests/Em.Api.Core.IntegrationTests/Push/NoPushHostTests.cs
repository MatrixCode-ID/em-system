using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Em.Api.Core.IntegrationTests.Push;

/// <summary>
/// A host that never calls <c>AddPushNotifications()</c>, on a database without the push tables and view (only
/// <c>sets/000-ulid.sql</c> and <c>tables/010-core.sql</c>): sign in, renewal and the Devices tab must work and no
/// command may name a push table.
/// </summary>
public sealed class NoPushHostTests(SqlServerDatabase database) : IAsyncLifetime
{
   private static readonly string[] PushObjects = ["ta_PushDevice", "vi_PushDevice", "ta_PushMessage"];

   private PushTestDb _db = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   public async ValueTask InitializeAsync() => _db = await PushTestDb.CreateAsync(database, withPush: false, Ct);

   public ValueTask DisposeAsync() => ValueTask.CompletedTask;

   [Fact]
   public async Task DatabaseHasNoPushObjects() {
      await using var connection = new SqlConnection(_db.Connection);
      await connection.OpenAsync(Ct);
      await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.objects WHERE name LIKE N'%Push%'", connection);
      Assert.Equal(0, (int)(await command.ExecuteScalarAsync(Ct))!);
   }

   [Fact]
   public void HostWithoutPushRegistersNoPushServiceSchemaCheckOrDeviceSource() {
      var builder = new EmAppBuilder { Services = new ServiceCollection() };
      Assert.False(builder.PushNotificationsAdded);
      Assert.DoesNotContain(builder.ActionDefinitions, a => a.MethodInfo.DeclaringType == typeof(PushNotificationServices));
      // PushMaintenance is what checks the push schema at startup; without it nothing asks for the push tables.
      Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(IHostedService) &&
         (d.ImplementationType == typeof(PushMaintenance) || d.ImplementationType == typeof(PushSendWorker)));
      Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(IUserDeviceSource) || d.ServiceType == typeof(IPushNotificationSender));
      Assert.DoesNotContain(builder.Services, d => d.ServiceType.Namespace == typeof(PushQueue).Namespace);
   }

   [Fact]
   public async Task SignInRenewalAndTheDeviceListWorkWithoutTouchingPushTables() {
      var user = await _db.AddUserAsync("corehost");
      var install = Ulid.NewUlid().ToString();
      var accessor = new TestHttpContextAccessor();
      TokenServices Tokens() => new(TestEmApp.ForCore(_db, accessor), _db.Context(), accessor);
      CredentialServices Credentials(ActionRequest request) =>
         new(_db.Context()) { App = TestEmApp.ForCore(_db, accessor, pushDevices: false), Request = request };
      _db.Commands.Clear();

      // A client with the header and one without it.
      var withHeader = new DefaultHttpContext();
      withHeader.Request.Headers[Defaults.ClientHeader] = ClientHeaderProtocol.Create(install, "android", "14", "Pixel", "app.test", "1.0.0");
      accessor.HttpContext = withHeader;
      var phone = await Tokens().IssueAsync(user);
      accessor.HttpContext = new DefaultHttpContext();
      var old = await Tokens().IssueAsync(user);
      accessor.HttpContext = null;
      var renewedPhone = await Tokens().RefreshAsync(phone.RefreshToken);
      accessor.HttpContext = new DefaultHttpContext();
      await Tokens().RefreshAsync(old.RefreshToken);

      await using (var db = _db.Context()) {
         var active = await db.ta_UserSessions.AsNoTracking().Where(s => s.cUserSessionState == SessionState.Active).ToListAsync(Ct);
         Assert.Equal(2, active.Count);
         Assert.All(active, s => Assert.False(string.IsNullOrEmpty(s.json_object)));
         var clients = active.Select(s => SessionClientInfo.Read(s.json_object)).ToList();
         Assert.Contains(clients, c => c.InstallId == install && c.DeviceName == "Pixel");
         Assert.Contains(clients, c => c.InstallId.Length == 0 && c.SignedInAt is not null);
      }

      var holder = UserDeviceIntegrationTests.ClaimHolder();
      var devices = await Credentials(holder).GetMeta_UserDevices(user);
      Assert.Equal(2, devices.Length);
      Assert.All(devices, d => Assert.Null(d.Push));
      var unknown = devices.Single(d => d.InstallId.Length == 0);

      await Credentials(holder).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user, InstallId = install });
      await Credentials(UserDeviceIntegrationTests.Debugger()).PostMeta_UserDeviceRevoke(new UserDeviceRevoke {
         UserId = user, SessionId = unknown.Sessions.Single().SessionId
      });
      Assert.Empty(await Credentials(holder).GetMeta_UserDevices(user));
      Assert.Equal(404, (await Assert.ThrowsAsync<ActionException>(() =>
         Credentials(holder).PostMeta_UserDeviceRevoke(new UserDeviceRevoke { UserId = user, InstallId = install }))).StatusCode);

      // The renewed phone session was revoked with its installation.
      Assert.False(await Tokens().IsSessionActiveAsync(SessionOf(renewedPhone.AccessToken)));

      Assert.NotEmpty(_db.Commands.Texts);
      foreach (var text in _db.Commands.Texts)
         foreach (var name in PushObjects)
            Assert.DoesNotContain(name, text, StringComparison.OrdinalIgnoreCase);
   }

   // The session id is the "sid" claim of the access token.
   private static string SessionOf(string accessToken) =>
      new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(accessToken).GetClaim("sid").Value;
}
