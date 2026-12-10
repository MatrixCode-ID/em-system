using Em.Api.Core.Log.Audit;
using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core
{
   /// <summary>One push registration of a user, as the device list needs it; never the address itself.</summary>
   /// <param name="Id">Id of the registration row.</param>
   /// <param name="InstallId">Installation id of the device.</param>
   /// <param name="Platform">Platform name reported at registration.</param>
   /// <param name="AppId">Application id reported at registration.</param>
   /// <param name="DeviceName">Device name reported at registration.</param>
   /// <param name="TokenTail">The last characters of the address.</param>
   /// <param name="LastSeen">Last registration (UTC).</param>
   internal sealed record UserPushDevice(string Id, string InstallId, string Platform, string AppId, string DeviceName,
      string TokenTail, DateTime LastSeen);

   /// <summary>
   /// Push registrations shown and removed with a user's devices. Registered by the push notification feature; without
   /// it the device list holds sessions only.
   /// </summary>
   internal interface IUserDeviceSource
   {
      /// <summary>Every push registration of <paramref name="userId"/>.</summary>
      Task<UserPushDevice[]> ListAsync(ApiCoreContext db, string userId, CancellationToken ct);

      /// <summary>
      /// Deletes the push registrations of one installation of <paramref name="userId"/>, inside the caller's
      /// transaction on <paramref name="db"/>; returns how many rows were removed.
      /// </summary>
      Task<int> RemoveAsync(ApiCoreContext db, string userId, string installId, CancellationToken ct);
   }

   /// <summary>One stored session row, reduced to what the device list needs.</summary>
   /// <param name="SessionId">Id of the session.</param>
   /// <param name="StartedAt">Creation time of the row (UTC): sign in or the last renewal.</param>
   /// <param name="Expiry">End of the session (UTC).</param>
   /// <param name="JsonObject">The row's <c>json_object</c>.</param>
   internal sealed record UserSessionSnapshot(string SessionId, DateTime StartedAt, DateTime Expiry, string? JsonObject);

   /// <summary>Lists and removes the installations a user signs in with (the User Editor's Devices tab).</summary>
   internal static class UserDevices
   {
      /// <summary>Audit kind written when an installation is removed.</summary>
      public const string RemovedKind = "device.removed";

      /// <summary>
      /// Joins active sessions and push registrations per installation id; a session without an installation id is
      /// its own row. Newest activity first.
      /// </summary>
      public static UserDeviceInfo[] Merge(IEnumerable<UserSessionSnapshot> sessions, IEnumerable<UserPushDevice> pushDevices) {
         var rows = new List<UserDeviceInfo>();
         var byInstall = new Dictionary<string, (UserDeviceInfo Info, DateTime Seen)>(StringComparer.OrdinalIgnoreCase);

         foreach (var session in sessions.OrderByDescending(s => s.StartedAt)) {
            var client = SessionClientInfo.Read(session.JsonObject);
            var seen = client.SeenAt ?? session.StartedAt;
            var item = ToSession(session, client);
            if (client.InstallId.Length == 0) {
               var info = NewInfo(client, seen);
               info.Sessions = [item];
               rows.Add(info);
               continue;
            }

            if (byInstall.TryGetValue(client.InstallId, out var known)) {
               known.Info.Sessions = [.. known.Info.Sessions, item];
               if (seen > known.Seen) {
                  // The details of the most recent sign in or renewal describe the installation as it is now.
                  Fill(known.Info, client);
                  known.Info.LastActive = seen;
                  byInstall[client.InstallId] = (known.Info, seen);
               }
               continue;
            }

            var created = NewInfo(client, seen);
            created.Sessions = [item];
            byInstall[client.InstallId] = (created, seen);
            rows.Add(created);
         }

         foreach (var push in pushDevices) {
            var installId = ClientHeaderProtocol.NormalizeInstallId(push.InstallId);
            var detail = new UserDevicePush { Id = push.Id, TokenTail = push.TokenTail, LastSeen = push.LastSeen };
            if (installId.Length > 0 && byInstall.TryGetValue(installId, out var known)) {
               // One registration per installation is the rule; should two exist, the newest one is shown.
               if (known.Info.Push is null || known.Info.Push.LastSeen < push.LastSeen) known.Info.Push = detail;
               if (known.Info.LastActive is null || known.Info.LastActive < push.LastSeen) known.Info.LastActive = push.LastSeen;
               if (known.Info.DeviceName.Length == 0) known.Info.DeviceName = push.DeviceName;
               if (known.Info.Platform.Length == 0) known.Info.Platform = push.Platform;
               if (known.Info.AppId.Length == 0) known.Info.AppId = push.AppId;
               continue;
            }

            // A device that is registered for push but has no active session (it signed out while offline, or its
            // session expired) is still listed: it keeps receiving notifications until it is removed.
            var info = new UserDeviceInfo {
               InstallId = installId, DeviceName = push.DeviceName, Platform = push.Platform, AppId = push.AppId,
               LastActive = push.LastSeen, Push = detail
            };
            if (installId.Length > 0) byInstall[installId] = (info, push.LastSeen);
            rows.Add(info);
         }

         return [.. rows.OrderByDescending(r => r.LastActive ?? DateTime.MinValue)];
      }

      /// <summary>The devices of <paramref name="userId"/>: active sessions that have not expired, joined with push registrations.</summary>
      public static async Task<UserDeviceInfo[]> ListAsync(ApiCoreContext db, string userId, IUserDeviceSource? source, DateTime now,
         CancellationToken ct) {
         var sessions = await db.ta_UserSessions.AsNoTracking()
            .Where(r => r.cUserId == userId && r.cUserSessionState == SessionState.Active && r.cUserSessionExpiry > now)
            .Select(r => new UserSessionSnapshot(r.cUserSessionId, r.datestamp, r.cUserSessionExpiry, r.json_object))
            .ToArrayAsync(ct);
         var push = source is null ? [] : await source.ListAsync(db, userId, ct);
         return Merge(sessions, push);
      }

      /// <summary>
      /// Revokes every active session of one installation (or one session without an installation id) and deletes the
      /// installation's push registrations, in one transaction, with one audit entry that carries no token or hash.
      /// </summary>
      /// <returns>How many sessions were revoked and how many push registrations were deleted.</returns>
      /// <exception cref="ActionException">400 when neither an installation id nor a session id is given, or the
      /// installation id is not a ULID; 404 when nothing of that installation is left to remove.</exception>
      public static async Task<(int Sessions, int PushDevices)> RevokeAsync(ApiCoreContext db, string userId, UserDeviceRevoke revoke,
         IUserDeviceSource? source, IAuditWriter audit, DateTime now, CancellationToken ct) {
         var installId = "";
         if (!string.IsNullOrWhiteSpace(revoke.InstallId)) {
            installId = ClientHeaderProtocol.NormalizeInstallId(revoke.InstallId);
            if (installId.Length == 0) throw new ActionException("The installation id must be a ULID.", 400);
         }
         else if (string.IsNullOrWhiteSpace(revoke.SessionId)) {
            throw new ActionException("Name the installation or the session to remove.", 400);
         }

         await using var tx = await db.Database.BeginTransactionAsync(ct);
         var active = await db.ta_UserSessions.AsTracking()
            .Where(r => r.cUserId == userId && r.cUserSessionState == SessionState.Active)
            .ToListAsync(ct);
         var targets = installId.Length > 0
            ? active.Where(r => string.Equals(SessionClientInfo.Read(r.json_object).InstallId, installId, StringComparison.OrdinalIgnoreCase)).ToList()
            : active.Where(r => r.cUserSessionId == revoke.SessionId!.Trim()).ToList();
         var device = targets.Select(r => SessionClientInfo.Read(r.json_object).DeviceName).FirstOrDefault(n => n.Length > 0) ?? "";

         foreach (var row in targets) {
            row.cUserSessionState = SessionState.Revoked;
            row.ustamp = now;
         }

         var pushRemoved = installId.Length > 0 && source is not null ? await source.RemoveAsync(db, userId, installId, ct) : 0;
         if (targets.Count == 0 && pushRemoved == 0) throw new ActionException("The device is no longer signed in.", 404);

         var name = device.Length > 0 ? device : installId.Length > 0 ? "a device" : "an unknown device";
         audit.Use(db).AddEntry(new AuditEntryDraft {
            Group = SystemAuditCatalog.Auth, Key = userId, Kind = RemovedKind, TargetType = "user",
            Summary = $"Removed {name} ({targets.Count} session(s) revoked, {pushRemoved} push registration(s) deleted)",
            Detail = new { installId, sessionId = installId.Length == 0 ? revoke.SessionId?.Trim() : null, device, sessions = targets.Count, pushDevices = pushRemoved }
         });
         await db.SaveChangesAsync(ct);
         await tx.CommitAsync(ct);
         return (targets.Count, pushRemoved);
      }

      private static UserDeviceInfo NewInfo(StoredSessionClient client, DateTime seen) {
         var info = new UserDeviceInfo { InstallId = client.InstallId, LastActive = seen };
         Fill(info, client);
         return info;
      }

      private static void Fill(UserDeviceInfo info, StoredSessionClient client) {
         info.DeviceName = client.DeviceName;
         info.Platform = client.Platform;
         info.OsVersion = client.OsVersion;
         info.AppId = client.AppId;
         info.AppVersion = client.AppVersion;
         info.IpAddress = client.Ip.Length > 0 ? client.Ip : null;
      }

      private static UserDeviceSession ToSession(UserSessionSnapshot session, StoredSessionClient client) {
         var created = client.SignedInAt ?? session.StartedAt;
         // A renewal writes a new row, so a row younger than the sign in marks the last renewal.
         var rotated = session.StartedAt - created > TimeSpan.FromSeconds(1) ? session.StartedAt : (DateTime?)null;
         return new UserDeviceSession { SessionId = session.SessionId, CreatedAt = created, ExpiresAt = session.Expiry, LastRotatedAt = rotated };
      }
   }
}
