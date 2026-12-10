namespace Em.Api.Core.Models;

/// <summary>
/// One installation of an application a user signs in with: its active sessions and, when push notifications are
/// on, its push registration. Installations are told apart by the installation id the client reports; a session
/// that was opened before clients reported one is listed on its own with an empty <see cref="InstallId"/>.
/// </summary>
/// <remarks>Every device value is reported by the client and is display text only.</remarks>
public sealed class UserDeviceInfo
{
   /// <summary>Installation id (ULID); empty for a session without device details.</summary>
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

   /// <summary>Address the server last saw the installation at, or <c>null</c> when not recorded.</summary>
   public string? IpAddress { get; set; }

   /// <summary>Last time the installation was seen (UTC): the latest session sign in or renewal, or push registration.</summary>
   public DateTime? LastActive { get; set; }

   /// <summary>Active sessions that have not expired, newest first.</summary>
   public UserDeviceSession[] Sessions { get; set; } = [];

   /// <summary>Push registration of the installation, or <c>null</c> when it has none.</summary>
   public UserDevicePush? Push { get; set; }
}

/// <summary>One active session of an installation; never carries the refresh token or its hash.</summary>
public sealed class UserDeviceSession
{
   /// <summary>Id of the session.</summary>
   public string SessionId { get; set; } = "";

   /// <summary>When the user signed in (UTC). Renewals keep this time.</summary>
   public DateTime CreatedAt { get; set; }

   /// <summary>When the session ends unless the user signs in again (UTC).</summary>
   public DateTime ExpiresAt { get; set; }

   /// <summary>When the refresh token was last renewed (UTC), or <c>null</c> when it never was.</summary>
   public DateTime? LastRotatedAt { get; set; }
}

/// <summary>Push registration of one installation; the address is never sent, only its last characters.</summary>
public sealed class UserDevicePush
{
   /// <summary>Id of the registration row.</summary>
   public string Id { get; set; } = "";

   /// <summary>The last characters of the registration token, enough to tell devices apart.</summary>
   public string TokenTail { get; set; } = "";

   /// <summary>Last time the device registered (UTC).</summary>
   public DateTime LastSeen { get; set; }
}

/// <summary>
/// Which installation to remove from a user: every active session of it is revoked and its push registration is
/// deleted. Name the installation by <see cref="InstallId"/>, or a single session by <see cref="SessionId"/> for a
/// row that has no installation id.
/// </summary>
public sealed class UserDeviceRevoke
{
   /// <summary>The user the installation belongs to.</summary>
   public string UserId { get; set; } = "";

   /// <summary>Installation id; takes precedence over <see cref="SessionId"/>.</summary>
   public string? InstallId { get; set; }

   /// <summary>Session id, for a session that was opened without device details.</summary>
   public string? SessionId { get; set; }
}
