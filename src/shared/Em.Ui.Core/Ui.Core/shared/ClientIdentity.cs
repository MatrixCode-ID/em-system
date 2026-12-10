namespace Em.Ui.Core.Shared;

/// <summary>
/// Keeps the installation id of the client application. Each platform stores it where it keeps its other local
/// settings, so it survives restarts and updates of the application and is lost only when the application is
/// uninstalled or its data is cleared.
/// </summary>
public interface IInstallIdStore
{
   /// <summary>Reads the stored installation id; <c>null</c> when none was stored yet.</summary>
   string? Load();

   /// <summary>Stores <paramref name="installId"/>, replacing a previous value.</summary>
   void Save(string installId);
}

/// <summary>
/// Who this client is: one installation of one application on one device. Shared by the session information sent to
/// the server and by the push notification registration, so both can be joined per installation.
/// </summary>
/// <remarks>
/// The values are reported by the client and only shown to administrators; the server never trusts them for access.
/// The device values are read once, when first asked for; a value that cannot be read is empty.
/// </remarks>
public sealed class ClientIdentity
{
   /// <summary>Platform name of the desktop client.</summary>
   public const string WindowsPlatform = "windows";

   /// <summary>Platform name of the Android client.</summary>
   public const string AndroidPlatform = "android";

   private readonly IInstallIdStore _store;
   private readonly Lazy<string> _osVersion;
   private readonly Lazy<string> _deviceName;
   private readonly object _gate = new();
   private string? _installId;

   /// <summary>Creates the identity of the running client.</summary>
   /// <param name="store">Where the installation id is kept.</param>
   /// <param name="platform">Platform name, <see cref="WindowsPlatform"/> or <see cref="AndroidPlatform"/>.</param>
   /// <param name="osVersion">Reads the operating system version; called once, when first needed.</param>
   /// <param name="deviceName">Reads the device or machine name for display; called once, when first needed.</param>
   /// <param name="appId">Application id of the host; empty when the host declares none.</param>
   /// <param name="appVersion">Version shown for the application; <c>null</c> uses <see cref="Em.Shared.AppVersion.Display"/>.</param>
   public ClientIdentity(IInstallIdStore store, string platform, Func<string?> osVersion, Func<string?> deviceName,
      string appId, string? appVersion = null) {
      ArgumentNullException.ThrowIfNull(store);
      ArgumentNullException.ThrowIfNull(osVersion);
      ArgumentNullException.ThrowIfNull(deviceName);
      _store = store;
      Platform = platform ?? "";
      AppId = appId ?? "";
      AppVersion = appVersion ?? Em.Shared.AppVersion.Display;
      _osVersion = new Lazy<string>(() => ReadSafely(osVersion));
      _deviceName = new Lazy<string>(() => ReadSafely(deviceName));
   }

   /// <summary>
   /// Installation id: a ULID created the first time it is asked for and stored through the <see cref="IInstallIdStore"/>.
   /// A stored value that is not a valid ULID is replaced by a new one.
   /// </summary>
   public string InstallId {
      get {
         lock (_gate) {
            if (_installId is not null) return _installId;
            if (TryNormalize(_store.Load(), out var stored)) return _installId = stored;
            var created = Ulid.NewUlid().ToString();
            _store.Save(created);
            return _installId = created;
         }
      }
   }

   /// <summary>Platform name, for example <c>windows</c> or <c>android</c>.</summary>
   public string Platform { get; }

   /// <summary>Operating system version.</summary>
   public string OsVersion => _osVersion.Value;

   /// <summary>Device or machine name for display.</summary>
   public string DeviceName => _deviceName.Value;

   /// <summary>Application id of the host.</summary>
   public string AppId { get; }

   /// <summary>Version of the application as shown to the user, for example <c>v1.3.0-alpha.1</c> or <c>dev</c>.</summary>
   public string AppVersion { get; }

   /// <summary>
   /// Whether <paramref name="value"/> is a ULID in its canonical upper-case form; <paramref name="normalized"/> receives
   /// that form.
   /// </summary>
   /// <param name="value">The text to check.</param>
   /// <param name="normalized">The canonical ULID, or an empty string when <paramref name="value"/> is not one.</param>
   public static bool TryNormalize(string? value, out string normalized) {
      normalized = "";
      value = (value ?? "").Trim();
      if (value.Length != 26 || !Ulid.TryParse(value, out var parsed)) return false;
      var text = parsed.ToString();
      if (!string.Equals(text, value, StringComparison.OrdinalIgnoreCase)) return false;
      normalized = text;
      return true;
   }

   private static string ReadSafely(Func<string?> read) {
      try {
         return (read() ?? "").Trim();
      }
      catch (Exception) {
         // Device information is for display only; failing to read it must never break the caller.
         return "";
      }
   }
}
