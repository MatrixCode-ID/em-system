using Em.Api.Core.Log.Audit;
using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core
{
   /// <summary>Lists and deletes the active sessions of every stored user (the User Manager's Sessions tab).</summary>
   internal static class UserSessions
   {
      /// <summary>Audit kind written when an administrator deletes sessions of a user.</summary>
      public const string DeletedKind = "session.deleted";

      /// <summary>Most sessions one request may name; more are refused with 400.</summary>
      public const int MaxSessionsPerRequest = 500;

      /// <summary>
      /// Every active, unexpired session of a stored user, joined with the account and the client details stored on
      /// the session; newest activity first. <paramref name="currentSessionId"/> marks the caller's own session.
      /// </summary>
      public static async Task<UserSessionInfo[]> ListAsync(ApiCoreContext db, string? currentSessionId, DateTime now, CancellationToken ct) {
         var rows = await (
               from s in db.ta_UserSessions.AsNoTracking()
               // Users and contacts directly, not the user view: that one needs a default comm, and a user without
               // one is still signed in and must still be listed.
               join u in db.ta_Users.AsNoTracking() on s.cUserId equals u.cUserId
               join c in db.ta_Contacts.AsNoTracking() on u.cContactId equals c.cContactId into contacts
               from c in contacts.DefaultIfEmpty()
               where s.cUserSessionState == SessionState.Active && s.cUserSessionExpiry > now
               select new {
                  s.cUserSessionId, s.cUserId, u.cUserAccount, cContactFullName = c == null ? null : c.cContactFullName, s.datestamp,
                  s.cUserSessionExpiry, s.json_object
               })
            .ToArrayAsync(ct);

         return [.. rows.Select(r => {
            var client = SessionClientInfo.Read(r.json_object);
            return new UserSessionInfo {
               SessionId = r.cUserSessionId,
               UserId = r.cUserId,
               UserAccount = r.cUserAccount,
               FullName = r.cContactFullName ?? "",
               InstallId = client.InstallId,
               DeviceName = client.DeviceName,
               Platform = client.Platform,
               OsVersion = client.OsVersion,
               AppId = client.AppId,
               AppVersion = client.AppVersion,
               IpAddress = client.Ip.Length > 0 ? client.Ip : null,
               SignedInAt = client.SignedInAt ?? r.datestamp,
               LastActive = client.SeenAt ?? r.datestamp,
               ExpiresAt = r.cUserSessionExpiry,
               IsCurrent = currentSessionId is not null && r.cUserSessionId == currentSessionId
            };
         }).OrderByDescending(s => s.LastActive)];
      }

      /// <summary>
      /// Revokes the named sessions, or every active session of one user, in one transaction, with one audit entry per
      /// user that carries no token or hash. The caller's own session (<paramref name="currentSessionId"/>) is never
      /// revoked here.
      /// </summary>
      /// <returns>How many sessions were deleted.</returns>
      /// <exception cref="ActionException">400 when the request names nothing, too many sessions, a built-in system
      /// account or the caller's own session; 404 when none of the sessions is active any more.</exception>
      public static async Task<int> DeleteAsync(ApiCoreContext db, UserSessionDelete request, string? currentSessionId,
         IAuditWriter audit, DateTime now, CancellationToken ct) {
         var ids = (request.SessionIds ?? [])
            .Select(s => (s ?? "").Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
         var userId = (request.UserId ?? "").Trim();

         if (ids.Length == 0 && userId.Length == 0) throw new ActionException("Name the sessions or the user whose sessions are deleted.", 400);
         if (ids.Length > MaxSessionsPerRequest) throw new ActionException($"At most {MaxSessionsPerRequest} sessions can be deleted at once.", 400);
         if (ids.Length == 0 && userId is Defaults.AdminUserId or Defaults.DebuggerUserId)
            throw new ActionException("The sessions of a built-in system account are not managed here.", 400);
         if (currentSessionId is not null && ids.Contains(currentSessionId, StringComparer.Ordinal))
            throw new ActionException("Your own session cannot be deleted here; use Sign Out instead.", 400);

         await using var tx = await db.Database.BeginTransactionAsync(ct);
         var query = db.ta_UserSessions.AsTracking().Where(r => r.cUserSessionState == SessionState.Active);
         query = ids.Length > 0 ? query.Where(r => ids.Contains(r.cUserSessionId)) : query.Where(r => r.cUserId == userId);
         var targets = await query.ToListAsync(ct);
         if (currentSessionId is not null) targets.RemoveAll(r => r.cUserSessionId == currentSessionId);
         if (targets.Count == 0) throw new ActionException("The session is no longer active.", 404);

         foreach (var row in targets) {
            row.cUserSessionState = SessionState.Revoked;
            row.ustamp = now;
         }

         foreach (var group in targets.GroupBy(r => r.cUserId)) {
            var sessions = group.Select(r => new {
               sessionId = r.cUserSessionId,
               device = SessionClientInfo.Read(r.json_object).DeviceName
            }).ToArray();
            var count = sessions.Length;
            audit.Use(db).AddEntry(new AuditEntryDraft {
               Group = SystemAuditCatalog.Auth, Key = group.Key, Kind = DeletedKind, TargetType = "user",
               Summary = count == 1 ? "1 session deleted by an administrator" : $"{count} sessions deleted by an administrator",
               Detail = new { all = ids.Length == 0, sessions }
            });
         }

         await db.SaveChangesAsync(ct);
         await tx.CommitAsync(ct);
         return targets.Count;
      }
   }
}
