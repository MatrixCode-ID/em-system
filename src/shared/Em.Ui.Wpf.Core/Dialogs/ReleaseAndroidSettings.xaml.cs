using System.IO;
using System.Windows;
using Em.Shared;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Core.Release;
using Microsoft.Win32;

namespace Em.Ui.Wpf.Dialogs;

/// <summary>Displays the selected section of the Android release settings.</summary>
public partial class ReleaseAndroidSettings : System.Windows.Controls.UserControl {
   /// <summary>Initializes the Android release settings control and its bindings.</summary>
   public ReleaseAndroidSettings() => InitializeComponent();
   /// <summary>View model shared with the release settings dialog.</summary>
   public ReleaseAndroidSettingsVm Vm => (ReleaseAndroidSettingsVm)DataContext;
   /// <summary>Identifies the dependency property that selects the visible settings section.</summary>
   public static readonly DependencyProperty SectionProperty = DependencyProperty.Register(nameof(Section), typeof(ReleaseAndroidSection), typeof(ReleaseAndroidSettings), new PropertyMetadata(ReleaseAndroidSection.Identity));
   /// <summary>Section of the Android release settings displayed by this instance.</summary>
   public ReleaseAndroidSection Section { get => (ReleaseAndroidSection)GetValue(SectionProperty); set => SetValue(SectionProperty, value); }
}

/// <summary>Selects the content shown by the shared release settings control.</summary>
public enum ReleaseAndroidSection
{
   /// <summary>Release platform and Android application identity.</summary>
   Identity,
   /// <summary>Android SDK, JDK, and environment preparation.</summary>
   Environment,
   /// <summary>Permanent Android signing key and its credentials.</summary>
   Signing
}

/// <summary>Manages platform selection, Android build tools, and signing credentials in the release settings dialog.</summary>
public sealed class ReleaseAndroidSettingsVm : MvvmModelBase {
   /// <summary>Registers the commands for Android settings and environment operations.</summary>
   public ReleaseAndroidSettingsVm() {
      RegisterCommand(nameof(ChangePlatformCommand), ChangePlatformCommand, ChangePlatformCommandAllowed);
      RegisterCommand(nameof(CheckCommand), CheckCommand, CheckCommandAllowed);
      RegisterCommand(nameof(PrepareEnvironmentCommand), PrepareEnvironmentCommand, PrepareEnvironmentCommandAllowed);
      RegisterCommand(nameof(CreateKeystoreCommand), CreateKeystoreCommand, CreateKeystoreCommandAllowed);
      RegisterCommand(nameof(ImportKeystoreCommand), ImportKeystoreCommand, ImportKeystoreCommandAllowed);
      RegisterCommand(nameof(BrowseSdkCommand), BrowseSdkCommand, BrowseSdkCommandAllowed);
      RegisterCommand(nameof(BrowseJavaCommand), BrowseJavaCommand, BrowseJavaCommandAllowed);
      RegisterCommand(nameof(RefreshEnvironmentCommand), RefreshEnvironmentCommand, RefreshEnvironmentCommandAllowed);
      RegisterCommand(nameof(CopyStorePasswordCommand), CopyStorePasswordCommand, CopyStorePasswordCommandAllowed);
      RegisterCommand(nameof(CopyKeyPasswordCommand), CopyKeyPasswordCommand, CopyKeyPasswordCommandAllowed);
   }
   /// <summary>Release profile draft whose Android settings are being edited.</summary>
   public ReleaseProfile Profile { get; set; } = new();
   /// <summary>Window that owns file pickers and confirmation dialogs.</summary>
   public Window? Owner { get; set; }
   /// <summary>Callback invoked after the draft switches release platform.</summary>
   public Func<Task>? PlatformChanged { get; set; }
   /// <summary>Android identity and signing settings from the active draft.</summary>
   public ReleaseAndroid Android => Profile.Android;
   /// <summary>Release platforms available in the platform picker.</summary>
   public ReleasePlatform[] Platforms => Enum.GetValues<ReleasePlatform>();
   /// <summary>Platform selected in the picker, pending confirmation and application to the draft.</summary>
   public ReleasePlatform SelectedPlatform { get => Get<ReleasePlatform>(); set => Set(value); }
   /// <summary>Whether the draft is configured to release an Android APK.</summary>
   public bool IsAndroid => Profile.Platform == ReleasePlatform.Android;
   /// <summary>Android SDK directory selected for environment checks and publishing.</summary>
   public string Sdk { get => Get<string>() ?? ""; set => Set(value); }
   /// <summary>Java development kit directory selected for tooling and signing.</summary>
   public string Java { get => Get<string>() ?? ""; set => Set(value); }
   /// <summary>Results of the last environment operation or its error message.</summary>
   public string Status { get => Get<string>() ?? ""; set => Set(value); }
   /// <summary>Whether an operation in the Android settings is running.</summary>
   public bool Busy { get => Get<bool>(); private set { Set(value); RaiseCommands(); } }
   /// <summary>Whether the containing release settings dialog is running an operation.</summary>
   public bool ParentBusy { get => Get<bool>(); set { Set(value); RaiseCommands(); } }
   /// <summary>Progress text displayed while an Android settings operation runs.</summary>
   public string BusyText { get => Get<string>() ?? ""; private set => Set(value); }
   /// <summary>Whether preparation should save ANDROID_HOME and JAVA_HOME for the current user.</summary>
   public bool SetUserEnvironment { get => Get<bool>(); set => Set(value); }
   /// <summary>Existing Android SDK directories offered by the environment picker.</summary>
   public IReadOnlyList<string> SdkCandidates { get => Get<IReadOnlyList<string>>() ?? []; private set => Set(value); }
   /// <summary>Existing JDK directories offered by the environment picker.</summary>
   public IReadOnlyList<string> JavaCandidates { get => Get<IReadOnlyList<string>>() ?? []; private set => Set(value); }
   /// <summary>Returns true when both the Android settings and the containing dialog are idle.</summary>
   public bool IdleAllowed() => !Busy && !ParentBusy;
   /// <summary>Returns true when platform selection can be applied without interrupting another operation.</summary>
   public bool ChangePlatformCommandAllowed() => IdleAllowed();
   /// <summary>Returns true when the Android profile is selected and neither settings view is busy.</summary>
   public bool CheckCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when the Android profile can prepare missing tools while both settings views are idle.</summary>
   public bool PrepareEnvironmentCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when the Android profile can generate a key while both settings views are idle.</summary>
   public bool CreateKeystoreCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when the Android profile can import a key while both settings views are idle.</summary>
   public bool ImportKeystoreCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when the Android SDK picker can open while both settings views are idle.</summary>
   public bool BrowseSdkCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when the JDK picker can open while both settings views are idle.</summary>
   public bool BrowseJavaCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when an idle Android profile can rescan installed SDKs.</summary>
   public bool RefreshEnvironmentCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when an idle Android profile can copy the keystore password.</summary>
   public bool CopyStorePasswordCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when an idle Android profile can copy the signing key password.</summary>
   public bool CopyKeyPasswordCommandAllowed() => AndroidAllowed();
   /// <summary>Returns true when the draft targets Android and both settings views are idle.</summary>
   public bool AndroidAllowed() => IdleAllowed() && IsAndroid;
   /// <summary>Updates the progress caption shown by the Android settings.</summary>
   public void UpdateBusyText(string text) => BusyText = text;
   private void RaiseCommands() { foreach (var command in Commands) command.RaiseCanExecuteChanged(); }
   /// <summary>Notifies bindings after the draft's Android settings or platform changes and refreshes command availability.</summary>
   public void Refresh() { NotifyChanged(nameof(Android)); NotifyChanged(nameof(IsAndroid)); RaiseCommands(); }
   /// <summary>Scans for installed Android SDKs and JDKs using the current selections as preferred candidates.</summary>
   /// <remarks>Blank selections are filled with the first suitable installation; entered paths are never replaced.</remarks>
   public async Task RefreshCandidatesAsync() {
      var sdk = Sdk; var java = Java; var product = Profile.Product;
      var found = await Task.Run(() => {
         var sdks = AndroidEnvironment.SdkCandidates(sdk); var javas = AndroidEnvironment.JavaCandidates(java);
         return (Sdks: sdks, Javas: javas, Sdk: AndroidEnvironment.DefaultSdk(sdks), Java: AndroidEnvironment.DefaultJava(javas, product));
      });
      SdkCandidates = found.Sdks; JavaCandidates = found.Javas;
      if (string.IsNullOrWhiteSpace(Sdk)) Sdk = found.Sdk;
      if (string.IsNullOrWhiteSpace(Java)) Java = found.Java;
   }
   /// <summary>Rescans installed Android SDKs and JDKs and updates the pickers.</summary>
   public Task RefreshEnvironmentCommand() => Run("Finding installed Android and Java SDKs…", RefreshCandidatesAsync);
   /// <summary>Applies a confirmed platform change, rotates the manifest key, and refreshes the application source.</summary>
   public Task ChangePlatformCommand() => Run("Applying platform and reading application source…", async () => {
      if (SelectedPlatform == Profile.Platform) return;
      if (Owner?.ShowMboxDecideWarning("Change platform and create a new manifest signing key? Existing installations will reject this new key. Export a backup first.", "Release platform") != MessageBoxResult.Yes) { SelectedPlatform = Profile.Platform; return; }
      Profile.ChangePlatform(SelectedPlatform); Refresh();
      if (PlatformChanged is not null) await PlatformChanged();
      if (IsAndroid) await RefreshCandidatesAsync();
   });
   private async Task Run(string caption, Func<Task> action) {
      if (!IdleAllowed()) return;
      BusyText = caption; Status = ""; Busy = true;
      try { await action(); } catch (Exception ex) { Status = ex.Message; } finally { Busy = false; }
   }
   /// <summary>Reports whether the selected SDK and JDK satisfy the Android host's build requirements.</summary>
   public Task CheckCommand() => Run("Checking Android build environment…", async () => Status = string.Join("\n", await AndroidEnvironment.CheckAsync(Sdk, Java, Profile.Product, CancellationToken.None)));
   /// <summary>Creates a permanent Android signing keystore, asking before replacing an existing one.</summary>
   public Task CreateKeystoreCommand() => Run("Creating Android signing keystore…", async () => {
      if (Android.KeystoreBase64.Length > 0 && Owner?.ShowMboxDecideWarning("Replace the permanent Android signing key? Existing installations cannot accept updates signed by the replacement.", "Keystore") != MessageBoxResult.Yes) return;
      var key = await AndroidKeystore.CreateAsync(Java, Profile.Product.Publisher, CancellationToken.None); ApplyKey(key);
   });
   private void ApplyKey(ReleaseAndroid key) {
      Android.KeystoreBase64 = key.KeystoreBase64; Android.KeystoreAlias = key.KeystoreAlias;
      Android.KeystorePassword = key.KeystorePassword; Android.KeyPassword = key.KeyPassword; Android.CertificateSha256 = key.CertificateSha256;
      Android.PreparedVersionCode = 0; Android.PreparedApkSha256 = Android.PreparedVersionName = ""; Refresh();
   }
   /// <summary>Selects and validates a keystore and applies it to the draft after any replacement is confirmed.</summary>
   public Task ImportKeystoreCommand() => Run("Importing Android signing keystore…", async () => {
      var picker = new OpenFileDialog { Filter = "Android keystore|*.jks;*.keystore;*.p12;*.pfx" };
      if (picker.ShowDialog(Owner) != true) return;
      if (Android.KeystoreBase64.Length > 0 && Owner?.ShowMboxDecideWarning("Replace this profile's permanent keystore? Export a backup first.", "Import keystore") != MessageBoxResult.Yes) return;
      ApplyKey(await AndroidKeystore.ImportAsync(Java, picker.FileName, Android.KeystoreAlias, Android.KeystorePassword, Android.KeyPassword, CancellationToken.None));
   });
   /// <summary>Opens a folder picker for the Android SDK directory.</summary>
   public void BrowseSdkCommand() { var picker = new OpenFolderDialog(); if (picker.ShowDialog(Owner) == true) Sdk = picker.FolderName; }
   /// <summary>Opens a folder picker for the Java development kit directory.</summary>
   public void BrowseJavaCommand() { var picker = new OpenFolderDialog(); if (picker.ShowDialog(Owner) == true) Java = picker.FolderName; }
   /// <summary>Copies the current keystore password to the clipboard.</summary>
   public void CopyStorePasswordCommand() => Clipboard.SetText(Android.KeystorePassword);
   /// <summary>Copies the current signing key password to the clipboard.</summary>
   public void CopyKeyPasswordCommand() => Clipboard.SetText(Android.KeyPassword);
   /// <summary>Checks the selected host's build requirements and installs missing components after confirmation.</summary>
   public Task PrepareEnvironmentCommand() => Run("Preparing Android build environment…", async () => {
      if (string.IsNullOrWhiteSpace(Profile.HostProject) || string.IsNullOrWhiteSpace(Profile.SolutionPath) || string.IsNullOrWhiteSpace(Profile.Product.AndroidTargetFramework))
         throw new InvalidOperationException("Check the solution and select an Android host before preparing the environment.");
      if (Sdk.Length == 0) Sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
      var project = Path.GetFullPath(Profile.HostProject, Path.GetDirectoryName(Path.GetFullPath(Profile.SolutionPath))!);
      var checks = await AndroidEnvironment.CheckAsync(Sdk, Java, Profile.Product, CancellationToken.None);
      var commands = AndroidEnvironment.PreparationCommands(checks, project, Profile.Product.AndroidTargetFramework, Sdk, Java, Profile.Product.LatestSupportedJavaVersion);
      if (commands.Count == 0) { Status = "Environment is ready."; return; }
      if (Owner?.ShowMboxDecideWarning(string.Join("\n", commands) + "\n\nInstall these missing components? SDK licenses will be accepted.", "Prepare Environment") != MessageBoxResult.Yes) return;
      var log = new Progress<string>(line => Status += "\n" + line);
      Status = "Preparing Android environment…";
      foreach (var command in commands) {
         if (command.Executable == "winget" && !((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(path => File.Exists(Path.Combine(path, "winget.exe")))))
            throw new InvalidOperationException("winget is unavailable. Install App Installer or choose an installed JDK manually.");
         if (command.Elevated) {
            await AndroidEnvironment.RunElevatedAsync(command, log, CancellationToken.None);
         } else await AndroidProcess.CaptureAsync(command.Executable, command.Arguments.Select(arg => arg.StartsWith("-p:JavaSdkDirectory=") ? "-p:JavaSdkDirectory=" + Java : arg), null, CancellationToken.None, log);
         if (command.Executable == "winget") { await RefreshCandidatesAsync(); Java = JavaCandidates.LastOrDefault() ?? Java; }
      }
      if (SetUserEnvironment) { Environment.SetEnvironmentVariable("ANDROID_HOME", Sdk, EnvironmentVariableTarget.User); Environment.SetEnvironmentVariable("JAVA_HOME", Java, EnvironmentVariableTarget.User); }
      Status += "\n" + string.Join("\n", await AndroidEnvironment.CheckAsync(Sdk, Java, Profile.Product, CancellationToken.None)); await RefreshCandidatesAsync(); Refresh();
   });
}
