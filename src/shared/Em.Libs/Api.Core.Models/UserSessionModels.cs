namespace Em.Api.Core.Models;

/// <summary>
/// One active session of a stored user, as the User Manager's Sessions tab lists it: who is signed in, from which
/// device and since when. Never carries the refresh token or its hash.
/// </summary>
/// <remarks>Every device value is reported by the client and is display text only.</remarks>
public sealed class UserSessionInfo
{
   /// <summary>Id of the session.</summary>
   public string SessionId { get; set; } = "";

   /// <summary>The user the session belongs to.</summary>
   public string UserId { get; set; } = "";

   /// <summary>Account name of the user.</summary>
   public string UserAccount { get; set; } = "";

   /// <summary>Full name of the user's contact; empty when unknown.</summary>
   public string FullName { get; set; } = "";

   /// <summary>Installation id (ULID) the client reported; empty for a session without device details.</summary>
   public string InstallId { get; set; } = "";

   /// <summary>Device or machine name; empty when unknown.</summary>
   public string DeviceName { get; set; } = "";

   /// <summary>Platform name, for example <c>windows</c> or <c>android</c>; empty when unknown.</summary>
   public string Platform { get; set; } = "";

   /// <summary>Operating system version; empty when unknown.</summary>
   public string OsVersion { get; set; } = "";

   /// <summary>Application id of the client; empty when unknown.</summary>
   public string AppId { get; set; } = "";

   /// <summary>Version of the client application; empty when unknown.</summary>
   public string AppVersion { get; set; } = "";

   /// <summary>Address the server last saw the session at, or <c>null</c> when not recorded.</summary>
   public string? IpAddress { get; set; }

   /// <summary>When the user signed in (UTC). Renewals keep this time.</summary>
   public DateTime SignedInAt { get; set; }

   /// <summary>
   /// When the session was last opened or renewed (UTC). A client in use renews its session every few minutes, so
   /// this is close to the last time the session was used.
   /// </summary>
   public DateTime LastActive { get; set; }

   /// <summary>When the session ends unless the user signs in again (UTC).</summary>
   public DateTime ExpiresAt { get; set; }

   /// <summary>Whether this is the session of the caller; it cannot be deleted from the list.</summary>
   public bool IsCurrent { get; set; }
}

/// <summary>
/// Which sessions to delete: the sessions named in <see cref="SessionIds"/>, or every active session of
/// <see cref="UserId"/>. A deleted session cannot be renewed and its access token stops working at the next request,
/// so the device has to sign in again.
/// </summary>
public sealed class UserSessionDelete
{
   /// <summary>Sessions to delete; takes precedence over <see cref="UserId"/>.</summary>
   public string[]? SessionIds { get; set; }

   /// <summary>The user whose every active session is deleted, except the caller's own session.</summary>
   public string? UserId { get; set; }
}
