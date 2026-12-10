namespace Em.Shared;

/// <summary>
/// What a client says about itself in the <see cref="Defaults.ClientHeader"/> header, after it was read and cleaned.
/// Every value is display text only: the server never trusts it for access.
/// </summary>
/// <param name="InstallId">Installation id (a ULID in canonical form), or empty when none or not a valid ULID.</param>
/// <param name="Platform">Platform name in lower case, for example <c>windows</c> or <c>android</c>.</param>
/// <param name="OsVersion">Operating system version.</param>
/// <param name="DeviceName">Device or machine name.</param>
/// <param name="AppId">Application id of the host.</param>
/// <param name="AppVersion">Version of the application as shown to the user.</param>
public sealed record ClientHeaderValues(
   string InstallId,
   string Platform,
   string OsVersion,
   string DeviceName,
   string AppId,
   string AppVersion)
{
   /// <summary>A header that said nothing.</summary>
   public static ClientHeaderValues Empty { get; } = new("", "", "", "", "", "");

   /// <summary>Whether no value at all is set.</summary>
   public bool IsEmpty => InstallId.Length == 0 && Platform.Length == 0 && OsVersion.Length == 0 && DeviceName.Length == 0 &&
                          AppId.Length == 0 && AppVersion.Length == 0;
}

/// <summary>
/// Rules for the content of the <see cref="Defaults.ClientHeader"/> header, used by the client that builds it and the
/// server that reads it.
/// </summary>
/// <remarks>
/// The content is one line of <c>key=value</c> pairs separated by <c>;</c>, every value escaped with
/// <see cref="Uri.EscapeDataString(string)"/>, for example
/// <c>installId=01K5Z0X9P7QW3M8V2ND6TJHFAB;platform=windows;os=10.0.26100;device=WS-07;appId=em.sample;appVersion=v1.0.0</c>.
/// Escaping keeps the value ASCII and free of <c>;</c> and <c>=</c>, so it is always a valid header value. Unknown
/// keys are ignored, so a newer client can add keys without breaking an older server. Reading cuts every value to
/// <see cref="MaxFieldLength"/> characters, removes control characters, and drops an installation id that is not a
/// valid ULID.
/// </remarks>
public static class ClientHeaderProtocol
{
   /// <summary>Longest value kept per field.</summary>
   public const int MaxFieldLength = 255;

   /// <summary>Longest header that is read at all; anything longer is ignored.</summary>
   public const int MaxHeaderLength = 4096;

   /// <summary>Key of the installation id.</summary>
   public const string InstallIdKey = "installId";

   /// <summary>Key of the platform name.</summary>
   public const string PlatformKey = "platform";

   /// <summary>Key of the operating system version.</summary>
   public const string OsKey = "os";

   /// <summary>Key of the device or machine name.</summary>
   public const string DeviceKey = "device";

   /// <summary>Key of the application id.</summary>
   public const string AppIdKey = "appId";

   /// <summary>Key of the application version.</summary>
   public const string AppVersionKey = "appVersion";

   /// <summary>Builds the header content; empty values are left out, and an empty string means nothing to send.</summary>
   /// <param name="installId">Installation id.</param>
   /// <param name="platform">Platform name.</param>
   /// <param name="osVersion">Operating system version.</param>
   /// <param name="deviceName">Device or machine name.</param>
   /// <param name="appId">Application id.</param>
   /// <param name="appVersion">Application version.</param>
   public static string Create(string? installId, string? platform, string? osVersion, string? deviceName, string? appId,
      string? appVersion) {
      var pairs = new List<string>(6);
      Add(pairs, InstallIdKey, installId);
      Add(pairs, PlatformKey, platform);
      Add(pairs, OsKey, osVersion);
      Add(pairs, DeviceKey, deviceName);
      Add(pairs, AppIdKey, appId);
      Add(pairs, AppVersionKey, appVersion);
      return string.Join(";", pairs);
   }

   /// <summary>
   /// Reads and cleans the header content. A missing, too long or unreadable header gives
   /// <see cref="ClientHeaderValues.Empty"/>; it never throws.
   /// </summary>
   /// <param name="header">The header content as received.</param>
   public static ClientHeaderValues Read(string? header) {
      if (string.IsNullOrWhiteSpace(header) || header.Length > MaxHeaderLength) return ClientHeaderValues.Empty;
      var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (var pair in header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
         var at = pair.IndexOf('=');
         if (at <= 0) continue;
         var key = pair[..at].Trim();
         if (values.ContainsKey(key)) continue;
         values[key] = Clean(Unescape(pair[(at + 1)..]));
      }

      return new ClientHeaderValues(
         NormalizeInstallId(values.GetValueOrDefault(InstallIdKey)),
         values.GetValueOrDefault(PlatformKey, "").ToLowerInvariant(),
         values.GetValueOrDefault(OsKey, ""),
         values.GetValueOrDefault(DeviceKey, ""),
         values.GetValueOrDefault(AppIdKey, ""),
         values.GetValueOrDefault(AppVersionKey, ""));
   }

   /// <summary>Removes control characters, trims, and cuts <paramref name="value"/> to <see cref="MaxFieldLength"/>.</summary>
   /// <param name="value">The text to clean; <c>null</c> gives an empty string.</param>
   public static string Clean(string? value) {
      if (string.IsNullOrEmpty(value)) return "";
      var text = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
      return text.Length <= MaxFieldLength ? text : text[..MaxFieldLength].TrimEnd();
   }

   private static void Add(List<string> pairs, string key, string? value) {
      var text = Clean(value);
      if (text.Length > 0) pairs.Add($"{key}={Uri.EscapeDataString(text)}");
   }

   private static string Unescape(string value) {
      try {
         return Uri.UnescapeDataString(value);
      }
      catch (UriFormatException) {
         // Untrusted display text: a value that cannot be unescaped is dropped rather than failing the request.
         return "";
      }
   }

   /// <summary>The installation id in canonical ULID form, or an empty string when <paramref name="value"/> is not a ULID.</summary>
   /// <param name="value">The text to check.</param>
   public static string NormalizeInstallId(string? value) {
      value = (value ?? "").Trim();
      if (value.Length != 26 || !Ulid.TryParse(value, out var parsed)) return "";
      var text = parsed.ToString();
      return string.Equals(text, value, StringComparison.OrdinalIgnoreCase) ? text : "";
   }
}
