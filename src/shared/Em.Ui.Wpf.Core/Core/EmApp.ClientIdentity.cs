using Em.Ui.Core.Shared;
using Microsoft.Win32;

namespace Em.Ui.Wpf.Core;

public partial class EmApp
{
   /// <summary>
   /// Identity of this installation: installation id, platform, operating system, machine name, application id and
   /// version. The installation id is kept under <see cref="BaseRegKey"/> (subkey <c>Client</c>, value
   /// <c>InstallId</c>) and sent to the server with every request, so sessions can be told apart per installation.
   /// </summary>
   public ClientIdentity ClientIdentity { get; private set; } = null!;

   // After the builder callback: the application id and the Registry root are known only then.
   private static void InitClientIdentity(EmApp app) {
      app.ClientIdentity = new ClientIdentity(new RegistryInstallIdStore(() => app.BaseRegKey), ClientIdentity.WindowsPlatform,
         ReadOsVersion, () => Environment.MachineName, app.AppId ?? "");
      ApiClient.DefaultClientIdentity = app.ClientIdentity;
   }

   // "Windows 11 (10.0.26100)": Windows 11 still reports major version 10, so the build number tells them apart.
   private static string ReadOsVersion() {
      var version = Environment.OSVersion.Version;
      var number = $"{version.Major}.{version.Minor}.{version.Build}";
      if (version.Major != 10) return $"Windows ({number})";
      return version.Build >= 22000 ? $"Windows 11 ({number})" : $"Windows 10 ({number})";
   }
}

/// <summary>
/// Keeps the installation id in the Registry under the host application's base key: subkey <c>Client</c>, value
/// <c>InstallId</c>.
/// </summary>
/// <param name="baseKey">Opens the host application's base key; the key is disposed after each use.</param>
internal sealed class RegistryInstallIdStore(Func<RegistryKey> baseKey) : IInstallIdStore
{
   internal const string SubKey = "Client";
   internal const string ValueName = "InstallId";

   public string? Load() {
      using var root = baseKey();
      using var key = root.OpenSubKey(SubKey);
      return key?.GetValue(ValueName) as string;
   }

   public void Save(string installId) {
      using var root = baseKey();
      using var key = root.CreateSubKey(SubKey);
      key.SetValue(ValueName, installId, RegistryValueKind.String);
   }
}
