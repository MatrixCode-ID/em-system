using Em.Ui.Core.Release.Format;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using FontAwesome6;
using Microsoft.Win32;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Core.Release;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;
using UserControl = System.Windows.Controls.UserControl;

namespace Em.Ui.Wpf.Navigations
{
   /// <summary>
   /// The Release Manager screen: prepares the publish result of the desktop client on this machine
   /// (Prepare), compares it with the release at the target - the server CDN or a chosen folder - then
   /// publishes it one way (Sync) and checks the result (Verify). The release format that is written is
   /// governed by <c>doc/release-format.md</c>; its logic lives in the <see cref="Em.Ui.Wpf.Core.Release"/>
   /// namespace.
   /// </summary>
   public partial class ReleaseManager : UserControl, INavigationBody
   {
      /// <summary>Creates the Release Manager screen for application <paramref name="app"/>.</summary>
      public ReleaseManager(EmApp app) : this() {
         Vm.EmApp = app;
         Vm.Initialize();
      }

      /// <summary>A view path without production Registry access, for the harness.</summary>
      public ReleaseManager() {
         InitializeComponent();
         Vm.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(ReleaseManagerVm.HasNoteLock) && !Vm.HasNoteLock) releaseNotesToggle.IsChecked = false;
         };
         // Keeping the newest line in view is a view concern with no bindable equivalent.
         logBox.TextChanged += (_, _) => logBox.ScrollToEnd();
      }

      private async void OpenReleaseNotes(object sender, RoutedEventArgs e) {
         if (releaseNotesToggle.IsChecked == true) closeReleaseNotes.Focus();
         await Vm.RefreshReleaseNotesCommand();
      }

      private void NotesPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e) {
         if (e.Key != System.Windows.Input.Key.Escape || releaseNotesToggle.IsChecked != true) return;
         releaseNotesToggle.IsChecked = false; releaseNotesToggle.Focus(); e.Handled = true;
      }

      private void ProfileMenuClick(object sender, RoutedEventArgs args) {
         var button = (Button)sender;
         button.ContextMenu.DataContext = Vm;
         button.ContextMenu.PlacementTarget = button;
         button.ContextMenu.IsOpen = true;
      }

      /// <summary>The view model of this screen.</summary>
      public ReleaseManagerVm Vm => (ReleaseManagerVm)DataContext;

      /// <inheritdoc />
      public Task OnNavigatingIn(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;

      /// <inheritdoc />
      public Task OnNavigatingAway(INavigation sender, NavigatingEventArgs args) {
         if (Vm.ConfirmLeave(args.NavigationItem == args.Entry.Navigation)) return Task.CompletedTask;

         args.Cancel = true;
         args.Message = "A Sync is still running.";
         return Task.CompletedTask;
      }

      /// <inheritdoc />
      public Task OnReloadRequested(INavigation sender, NavigationEventArgs args) => Vm.ReloadAsync();

      /// <inheritdoc />
      public Task OnRelease(INavigation sender) {
         Vm.CancelRunning();
         return Task.CompletedTask;
      }
   }

   /// <summary>A profile choice item; an invalid entry cannot be chosen.</summary>
   public sealed class ReleaseProfileItem(ReleaseProfileEntry entry)
   {
      /// <summary>The entry.</summary>
      public ReleaseProfileEntry Entry { get; } = entry;
      /// <summary>The id.</summary>
      public string Id => Entry.Profile?.Id ?? Path.GetFileName(Entry.Directory);
      /// <summary>The name.</summary>
      public string Name => Entry.Profile?.Name ?? Path.GetFileName(Entry.Directory);
      /// <summary>The error.</summary>
      public string? Error => Entry.Error;
      /// <summary>Indicates valid.</summary>
      public bool IsValid => Entry.Profile is not null;
      /// <summary>The caption.</summary>
      public string Caption => IsValid ? Name : $"{Name} (invalid: {Error})";
      /// <inheritdoc />
      public override string ToString() => Caption;
   }

   /// <summary>One row of the comparison list in <see cref="ReleaseManager"/>.</summary>
   public class ReleaseManagerRow
   {
      internal ReleaseManagerRow(ReleaseDiffItem item) => Item = item;

      /// <summary>The comparison result that this row represents.</summary>
      public ReleaseDiffItem Item { get; }

      /// <summary>File path relative to <c>binaries/</c>.</summary>
      public string Path => Item.Path;

      /// <summary>The status of this file.</summary>
      public ReleaseDiffStatus Status => Item.Status;

      /// <summary>Tulisan chip status.</summary>
      public string StatusCaption => Item.Status switch {
         ReleaseDiffStatus.New => "New",
         ReleaseDiffStatus.Changed => "Changed",
         ReleaseDiffStatus.Removed => "Removed",
         _ => "Same"
      };

      /// <summary>Local size → size at the target, e.g. <c>"12 KB → 11 KB"</c>.</summary>
      public string SizeCaption => Item.Status switch {
         ReleaseDiffStatus.Removed => $"– → {ReleaseManagerVm.FormatSize(Item.RemoteSize ?? 0)}",
         ReleaseDiffStatus.New when Item.RemoteSize is null => $"{ReleaseManagerVm.FormatSize(Item.LocalSize ?? 0)} → –",
         _ => $"{ReleaseManagerVm.FormatSize(Item.LocalSize ?? 0)} → {(Item.RemoteSize is { } remote ? ReleaseManagerVm.FormatSize(remote) : "–")}"
      };

      /// <summary>Exact size in bytes, for the tooltip.</summary>
      public string SizeTooltip =>
         $"Local: {(Item.LocalSize is { } local ? $"{local:N0} bytes" : "none")} · Target: {(Item.RemoteSize is { } remote ? $"{remote:N0} bytes" : "none")}";
   }

   /// <summary>One group of the comparison list (main modules, extra libraries, .NET runtime).</summary>
   public class ReleaseManagerGroup : NotifyPropertyBase
   {
      internal ReleaseManagerGroup(ReleaseGroup group, string title, bool isExpanded) {
         Group = group;
         Title = title;
         IsExpanded = isExpanded;
      }

      /// <summary>The group that is represented.</summary>
      public ReleaseGroup Group { get; }

      /// <summary>The group title.</summary>
      public string Title { get; }

      /// <summary>The rows that are shown, according to the "Hide unchanged" filter.</summary>
      public ObservableCollection<ReleaseManagerRow> Rows { get; } = [];

      /// <summary><c>true</c> when the content of the group is open.</summary>
      public bool IsExpanded {
         get => Get<bool>();
         set => Set(value);
      }

      /// <summary>Count per status in the group header, e.g. <c>"3 new · 1 changed · 40 same"</c>.</summary>
      public string CountsCaption {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary><c>true</c> when no row is shown.</summary>
      public bool IsEmpty {
         get => Get<bool>();
         private set => Set(value);
      }

      internal void Fill(IReadOnlyList<ReleaseDiffItem> items, bool hideUnchanged) {
         Rows.Clear();
         foreach (var item in items.Where(r => !hideUnchanged || r.Status != ReleaseDiffStatus.Same))
            Rows.Add(new ReleaseManagerRow(item));

         CountsCaption = ReleaseManagerVm.CountsText(items);
         IsEmpty = Rows.Count == 0;
      }
   }

   /// <summary>
   /// View model for <see cref="ReleaseManager"/>. Only one operation (Prepare, Compare, Sync, Verify) may
   /// run at a time, and every operation can be cancelled. The settings come from the active profile.
   /// </summary>
   public class ReleaseManagerVm : MvvmModelBase
   {
      private const int MaxLogLines = 3000;
      private const string CdnNavigationName = "admin.cdn";

      private ReleaseManagerPreferences? _preferences;
      private ReleaseProfileStore? _store;
      private DateTime _profileLastWriteUtc;
      private string? _loadedServerKey;
      private bool _reloadingProfiles;
      private CancellationTokenSource? _cancel;
      private ReleaseTarget? _comparedTarget;
      private readonly List<string> _log = [];
      private int _noteRefresh;
      /// <summary>The latest note-folder and target evaluation.</summary>
      public Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteState? NoteState { get => Get<Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteState?>(); private set => Set(value); }
      /// <summary>The current application version for note selection.</summary>
      public string NoteVersion => Profile is { } profile ? Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteGuard.Version(profile) : "";
      /// <summary>The note released next: the highest note the target does not hold yet.</summary>
      public Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteEntry? ActiveNote => NoteState is { } state ? Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteFolder.Active(state.Entries) : null;
      /// <summary>Read-only filename and status of <see cref="ActiveNote"/>.</summary>
      public string ActiveNoteDisplay => ActiveNote?.FileDisplay ?? (NoteState is null ? "" : "No unreleased release note");

      /// <summary>Opens the configured note folder without creating a replacement.</summary>
      public void OpenReleaseNotesFolderCommand() {
         try {
            var folder = Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteFolder.Resolve(Profile?.ReleaseNotesFolder ?? "");
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Update Release notes folder in profile settings: " + folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
         }
         catch (Exception ex) { AlertError(ex); }
      }
      /// <summary>Whether the selected profile enables the note section.</summary>
      public bool HasNoteLock => Profile?.ReleaseNoteLock == true;
      /// <summary>Read-only machine-local notes folder and current lock status.</summary>
      public string NoteCaption => Profile?.ReleaseNoteLock == true ? Profile.ReleaseNotesFolder + " · " + (NoteState?.Message ?? "Reading release notes and target…") : "";
      /// <summary>
      /// Reloads notes and target versions. Creates the next empty note when every note is released, and moves the
      /// profile to the highest unreleased note.
      /// </summary>
      public async Task RefreshReleaseNotesCommand() {
         var generation = ++_noteRefresh; var profile = Profile;
         NotifyChanged(nameof(NoteCaption)); NotifyChanged(nameof(NoteVersion)); NotifyChanged(nameof(HasNoteLock));
         if (profile?.ReleaseNoteLock != true || _store is null) return;
         Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteState state;
         try {
            var target = CreateTarget();
            if (target is null) state = new(false, "Blocked: " + TargetBlockedReason, null, "", []);
            else {
               state = await Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteGuard.ReadAsync(profile, target, CancellationToken.None);
               if (generation != _noteRefresh || Profile != profile) return;
               if (Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteFolder.EnsureNext(profile.ReleaseNotesFolder, state) is { } created) {
                  Log($"Release note {Path.GetFileName(created)} created for the next release. Write its Summary before Sync.");
                  state = await Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteGuard.ReadAsync(profile, target, CancellationToken.None);
               }
               if (generation != _noteRefresh || Profile != profile) return;
               if (!IsRunning && Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteFolder.Active(state.Entries) is { } active && active.Version != profile.ReleaseNoteVersion) {
                  if (File.GetLastWriteTimeUtc(_store.FileOf(profile.Id)) != _profileLastWriteUtc)
                     throw new IOException("The profile changed outside this screen. Refresh the profile to select the next release note.");
                  profile.ReleaseNoteVersion = active.Version;
                  _profileLastWriteUtc = _store.Save(profile).LastWriteUtc;
                  Log($"Release note {Path.GetFileName(active.File)} selected.");
                  state = await Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteGuard.ReadAsync(profile, target, CancellationToken.None);
               }
            }
         }
         catch (Exception ex) { state = new(false, "Blocked: " + ex.Message, null, "", []); }
         if (generation != _noteRefresh || Profile != profile) return;
         NoteState = state; NotifyChanged(nameof(ActiveNote)); NotifyChanged(nameof(ActiveNoteDisplay)); NotifyChanged(nameof(NoteCaption)); NotifyChanged(nameof(NoteVersion));
      }

      /// <summary>Creates a new view model and registers all commands of the screen.</summary>
      public ReleaseManagerVm() {
         RegisterCommand(nameof(NewProfileCommand), NewProfileCommand, () => !IsRunning);
         RegisterCommand(nameof(DuplicateProfileCommand), DuplicateProfileCommand, SettingsCommandAllowed);
         RegisterCommand(nameof(RenameProfileCommand), RenameProfileCommand, SettingsCommandAllowed);
         RegisterCommand(nameof(DeleteProfileCommand), DeleteProfileCommand, SettingsCommandAllowed);
         RegisterCommand(nameof(ImportProfileCommand), ImportProfileCommand, () => !IsRunning);
         RegisterCommand(nameof(ExportProfileCommand), ExportProfileCommand, SettingsCommandAllowed);
         RegisterCommand(nameof(OpenProfilesFolderCommand), OpenProfilesFolderCommand, () => !IsRunning);
         RegisterCommand(nameof(OpenLauncherFolderCommand), OpenLauncherFolderCommand, OpenLauncherFolderCommandAllowed);
         RegisterCommand(nameof(BuildLauncherCommand), BuildLauncherCommand, BuildLauncherCommandAllowed);
         RegisterCommand(nameof(CopyInstallLinkCommand), CopyInstallLinkCommand, CopyInstallLinkCommandAllowed);
         RegisterCommand(nameof(ProfilesFolderCommand), ProfilesFolderCommand, () => !IsRunning);
         RegisterCommand(nameof(RefreshSummaryCommand), RefreshSummaryCommand, () => !IsRunning);
         RegisterCommand(nameof(RefreshReleaseNotesCommand), RefreshReleaseNotesCommand, () => !IsRunning);
         RegisterCommand(nameof(OpenReleaseNotesFolderCommand), OpenReleaseNotesFolderCommand, () => !IsRunning && HasNoteLock);
         RegisterCommand(nameof(SettingsCommand), SettingsCommand, SettingsCommandAllowed);
         RegisterCommand(nameof(PrepareCommand), PrepareCommand, PrepareCommandAllowed);
         RegisterCommand(nameof(CompareCommand), CompareCommand, CompareCommandAllowed);
         RegisterCommand(nameof(SyncCommand), SyncCommand, SyncCommandAllowed);
         RegisterCommand(nameof(VerifyCommand), VerifyCommand, VerifyCommandAllowed);
         RegisterCommand(nameof(CancelCommand), CancelCommand, CancelCommandAllowed);
         RegisterCommand(nameof(ClearLogCommand), ClearLogCommand);

         Groups.Add(new ReleaseManagerGroup(ReleaseGroup.MainModules, "Main modules", true));
         Groups.Add(new ReleaseManagerGroup(ReleaseGroup.ExtraLibraries, "Extra libraries", true));
         Groups.Add(new ReleaseManagerGroup(ReleaseGroup.DotNetRuntime, ".NET runtime", false));
      }

      /// <summary>The list of valid profiles and corrupt files, which are still shown.</summary>
      public ObservableCollection<ReleaseProfileItem> Profiles { get; } = [];
      /// <summary>The selected profile.</summary>
      public ReleaseProfileItem? SelectedProfile {
         get => Get<ReleaseProfileItem?>();
         set {
            if (!_reloadingProfiles && (IsRunning || value is { IsValid: false })) return;
            Set(value, selected => { if (!_reloadingProfiles && value is not null) _ = SelectProfileAsync(value); });
         }
      }
      /// <summary>The profile.</summary>
      public ReleaseProfile? Profile {
         get => Get<ReleaseProfile?>();
         private set => Set(value);
      }
      /// <summary>Indicates there is profile.</summary>
      public bool HasProfile => Profile is not null;
      /// <summary>Whether the selected profile releases a Windows application with a launcher.</summary>
      public bool IsWindowsProfile => Profile is { Platform: ReleasePlatform.Windows };
      /// <summary>Whether Prepare also builds the launcher; saved to the selected profile.</summary>
      public bool BuildLauncher {
         get => Profile?.Launcher.BuildOnPrepare ?? true;
         set {
            if (Profile is not { } profile || IsRunning || profile.Launcher.BuildOnPrepare == value) return;
            profile.Launcher.BuildOnPrepare = value;
            try {
               if (_store is not null) {
                  if (File.GetLastWriteTimeUtc(_store.FileOf(profile.Id)) != _profileLastWriteUtc)
                     throw new IOException("The profile changed outside this screen. Refresh the profile, then choose Build launcher again.");
                  _profileLastWriteUtc = _store.Save(profile).LastWriteUtc;
               }
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException) {
               profile.Launcher.BuildOnPrepare = !value;
               Log(x.Message);
            }
            RefreshState();
         }
      }
      /// <summary>Indicates empty state.</summary>
      public bool IsEmptyState => !HasProfile && !Profiles.Any(item => item.IsValid);
      /// <summary>Indicates it can change profile.</summary>
      public bool CanChangeProfile => !IsRunning;
      /// <summary>The profiles folder.</summary>
      public string ProfilesFolder => _store?.Root ?? "";
      /// <summary>The signing note.</summary>
      public string SigningNote => HasProfile ? "Unencrypted P-256 PEM in the product JSON" : "";

      private string CurrentServerKey => ReleaseManagerPreferences.ServerKey(EmApp?.ActiveConnection);
      private IReadOnlyList<ReleaseProfile> OtherProfiles => _store?.List().Where(entry => entry.Profile is not null).Select(entry => entry.Profile!).ToArray() ?? [];

      #region Settings

      /// <summary>Path of the <c>.slnx</c> file, from the settings.</summary>
      public string SolutionPath {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>The host project that Prepare publishes, from the settings.</summary>
      public string HostProject {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>The local publish folder, from the settings.</summary>
      public string PublishFolder {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>The kind of target, from the settings.</summary>
      public ReleaseTargetKind TargetKind {
         get => Get<ReleaseTargetKind>();
         private set => Set(value);
      }

      /// <summary>The target folder for a folder target, from the settings.</summary>
      public string TargetFolder {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>The name of the release folder inside the target, from the settings.</summary>
      public string ReleaseFolder {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>The signing key used by Sync, or <c>null</c> when none is chosen yet.</summary>
      public ReleaseSigningKey? SigningKey {
         get => Get<ReleaseSigningKey?>();
         private set => Set(value);
      }

      /// <summary>The .NET SDK 10.x version that was found, or <c>null</c>.</summary>
      public string? SdkVersion {
         get => Get<string?>();
         private set => Set(value, _ => RefreshState());
      }

      /// <summary><c>true</c> after the SDK check has finished.</summary>
      public bool IsSdkChecked {
         get => Get<bool>();
         private set => Set(value, _ => RefreshState());
      }

      /// <summary>
      /// <c>true</c> when the user may use the server CDN as a target: the CDN actions require the CDN
      /// manager right, which is separate from the Release Manager right.
      /// </summary>
      public bool CanUseCdn {
         get => Get<bool>();
         private set => Set(value, _ => RefreshState());
      }

      /// <summary><c>true</c> when the local publish folder holds a publish result.</summary>
      public bool HasPublishContent {
         get => Get<bool>();
         private set => Set(value, _ => RaiseCommandsChanged());
      }

      /// <summary>Why Prepare cannot run, or <c>null</c> when it can.</summary>
      public string? PrepareBlockedReason =>
         !IsSdkChecked ? "Checking the .NET SDK..."
         : SdkVersion is null ? ".NET SDK 10.x was not found on this PC, so Prepare is not available. Compare, Sync and Verify still work on an existing publish folder."
         : SolutionPath.Length == 0 || !File.Exists(SolutionPath) ? "Set the .slnx file in Settings to enable Prepare."
         : HostProject.Length == 0 || !File.Exists(HostProjectPath) ? "Set the host project in Settings to enable Prepare."
         : PublishFolder.Length == 0 ? "Set the local publish folder in Settings."
         : Profile is { Platform: ReleasePlatform.Android } ? null
         : Profile is { Launcher.BuildOnPrepare: true } profile ? LauncherBuild.BlockedReason(LauncherSource, LauncherOutput, profile, DefaultReleaseSource) : null;

      /// <summary>The content of the Source summary: the local publish folder, or a note when it is not filled in.</summary>
      public string SourceCaption => !HasProfile ? "No profile" : PublishFolder.Length > 0 ? PublishFolder : "No local publish folder";

      /// <summary>The second line of the Source summary: readiness of Prepare.</summary>
      public string SdkCaption => !HasProfile ? "" : PrepareBlockedReason ?? $".NET SDK {SdkVersion} found · ready to prepare";

      /// <summary><c>true</c> when <see cref="SdkCaption"/> is a warning.</summary>
      public bool IsPrepareBlocked => HasProfile && PrepareBlockedReason is not null;

      /// <summary>The content of the Target summary: the address of the release folder, or why the target cannot be used yet.</summary>
      public string TargetCaption => !HasProfile ? "No profile" : TargetBlockedReason ?? CreateTarget()?.Description ?? "";

      /// <summary>The kind of target for the Target summary.</summary>
      public string TargetKindCaption => !HasProfile ? "" : TargetKind == ReleaseTargetKind.Cdn ? "Server CDN" : "Folder";

      /// <summary><c>true</c> when <see cref="TargetCaption"/> is a warning.</summary>
      public bool IsTargetBlocked => HasProfile && TargetBlockedReason is not null;

      /// <summary>The content of the Signing key summary.</summary>
      public string SigningCaption => !HasProfile ? "No profile" : SigningKey is { } key ? key.KeyId : "Create or import a product PEM key in Settings.";

      /// <summary><c>true</c> when a signing key is chosen.</summary>
      public bool HasSigningKey => SigningKey is not null;

      private string HostProjectPath =>
         Path.GetFullPath(Path.Combine(Path.GetDirectoryName(SolutionPath) ?? "", HostProject));

      private string? TargetBlockedReason =>
         TargetKind == ReleaseTargetKind.Cdn
            ? !CanUseCdn ? "You need Release Manager access to publish to the server CDN. Choose Folder in Settings."
            : EmApp?.ActiveConnection is null ? "No server connection."
            : null
            : TargetFolder.Length == 0 ? "Set the target folder in Settings."
            : !Directory.Exists(TargetFolder) ? "The target folder does not exist."
            : null;

      #endregion

      #region Operation

      /// <summary>The operation that is running (<c>"Prepare"</c>, <c>"Compare"</c>, ...), or an empty string.</summary>
      public string RunningOperation {
         get => Get<string>() ?? "";
         private set => Set(value, _ => {
            NotifyChanged(nameof(IsRunning));
            NotifyChanged(nameof(CanChangeProfile));
            NotifyChanged(nameof(IsSyncRunning));
            RaiseCommandsChanged();
         });
      }

      /// <summary><c>true</c> while an operation is running.</summary>
      public bool IsRunning => RunningOperation.Length > 0;

      /// <summary><c>true</c> while Sync is running.</summary>
      public bool IsSyncRunning => RunningOperation == "Sync";

      /// <summary>Caption of the progress of the running operation.</summary>
      public string ProgressCaption {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>Progress of the operation, 0 to 100.</summary>
      public double ProgressPercent {
         get => Get<double>();
         private set => Set(value);
      }

      /// <summary><c>true</c> when the progress cannot be computed.</summary>
      public bool IsProgressIndeterminate {
         get => Get<bool>();
         private set => Set(value);
      }

      /// <summary>The content of the log panel.</summary>
      public string LogText {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>Summary of the last Verify; an empty string when there has never been one.</summary>
      public string VerifyCaption {
         get => Get<string>() ?? "";
         private set => Set(value);
      }

      /// <summary>The result of the last Verify; <c>null</c> when there has never been one.</summary>
      public bool? VerifySucceeded {
         get => Get<bool?>();
         private set => Set(value);
      }

      #endregion

      #region Comparison

      /// <summary>The result of the last Compare, or <c>null</c>.</summary>
      public ReleaseComparison? Comparison {
         get => Get<ReleaseComparison?>();
         private set => Set(value, _ => {
            NotifyChanged(nameof(HasComparison));
            NotifyChanged(nameof(SummaryCaption));
            NotifyChanged(nameof(UploadCaption));
            FillGroups();
            RaiseCommandsChanged();
         });
      }

      /// <summary><c>true</c> when there is a Compare result.</summary>
      public bool HasComparison => Comparison is not null;

      /// <summary>The three groups of the comparison list.</summary>
      public ObservableCollection<ReleaseManagerGroup> Groups { get; } = [];

      /// <summary>Hides files that are the same; on by default.</summary>
      public bool HideUnchanged {
         get => Get<bool>();
         set => Set(value, _ => FillGroups());
      }

      /// <summary>Count per status over all files.</summary>
      public string SummaryCaption => Comparison is null ? "" : CountsText(Comparison.Items);

      /// <summary>The total that will be uploaded and deleted.</summary>
      public string UploadCaption => Comparison is null
         ? ""
         : $"Upload {FormatSize(Comparison.UploadBytes)} · delete {Comparison.CountOf(ReleaseDiffStatus.Removed):N0}";

      /// <summary>The published server release, loaded independently of local preparation and comparison.</summary>
      public string TargetReleaseCaption {
         get => Get<string>() ?? "Server release: not loaded";
         private set => Set(value);
      }

      private int _serverReleaseRefresh;
      private CancellationTokenSource? _serverReleaseCancel;

      private void ShowServerRelease(ReleaseManifest? manifest, string? error = null) {
         ++_serverReleaseRefresh;
         _serverReleaseCancel?.Cancel();
         if (error is not null) { TargetReleaseCaption = "Server release: " + error; return; }
         if (manifest is null) { TargetReleaseCaption = "No release published at the target yet"; return; }
         // The application numbers the release; the launcher version is its own and only shown beside it.
         var release = manifest.Android is { } android ? $"{android.VersionName} (code {android.VersionCode})" : manifest.Version ?? "Version not recorded";
         var launcher = manifest.Launcher is { } built ? $" · launcher {built.Version}" : "";
         TargetReleaseCaption = $"Server release: {release}{launcher} · published {manifest.PublishedAtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC";
      }

      private async Task RefreshServerReleaseAsync() {
         var generation = ++_serverReleaseRefresh;
         _serverReleaseCancel?.Cancel();
         using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30));
         _serverReleaseCancel = cancel;
         var profile = Profile;
         TargetReleaseCaption = "Server release: reading the target…";
         try {
            if (profile is null) { TargetReleaseCaption = "Server release: no profile"; return; }
            var target = CreateTarget();
            if (target is null) { ShowServerRelease(null, TargetBlockedReason ?? "Target unavailable"); return; }
            var bytes = await target.ReadFileAsync(ReleaseLayout.ManifestFileName, cancel.Token);
            var manifest = bytes is null ? null : ReleaseManifestSerializer.Deserialize(bytes);
            if (generation == _serverReleaseRefresh && Profile == profile) ShowServerRelease(manifest);
         }
         catch (Exception ex) {
            if (generation == _serverReleaseRefresh && Profile == profile)
               ShowServerRelease(null, ex is OperationCanceledException ? "Reading the target timed out. Refresh to retry." : ex.Message);
         }
         finally { if (ReferenceEquals(_serverReleaseCancel, cancel)) _serverReleaseCancel = null; }
      }

      #endregion

      #region Commands - settings

      /// <summary>
      /// Opens the settings dialog (source, target, signing key). After it is saved, the settings are read
      /// again; if the source or the target changed, the old Compare result is discarded and then compared
      /// again.
      /// </summary>
      public async Task SettingsCommand() {
         if (EmApp is not { } app || Profile is null || _store is null) return;

         var dialog = new ReleaseSettingsDialog(app, _store, Profile, _profileLastWriteUtc, OtherProfiles, SdkVersion, IsSdkChecked, CanUseCdn) { Owner = DialogOwner };
         var saved = dialog.ShowDialog() == true;
         if (!saved) {
            // A key imported or created in the dialog stays installed even when the dialog is canceled, but
            // the selection does not change; the key in use is read again only in case it has gone.
            LoadSigningKey();
            return;
         }

         var before = (PublishFolder, TargetKind, TargetFolder, ReleaseFolder);
         LoadProfiles(Profile.Id);
         if (before != (PublishFolder, TargetKind, TargetFolder, ReleaseFolder)) {
            ResetComparison();
            ResetVerify();
         }

         if (!HasComparison && CompareCommandAllowed()) await CompareCommand();
      }

      /// <summary>Only when no operation is running.</summary>
      public bool SettingsCommandAllowed() => !IsRunning && HasProfile;

      #endregion

      #region Commands - operations

      /// <summary>
      /// Empties the local publish folder (with confirmation), runs <c>dotnet publish</c> into it, then
      /// immediately compares it with the target.
      /// </summary>
      public async Task PrepareCommand() {
         if (DialogOwner is not { } owner) return;

         // Building asks nothing; a shared folder is only reported here and confirmed at Sync.
         foreach (var conflict in ReleaseProfileConflicts.Find(Profile!, OtherProfiles, false, true)) Log("Warning: " + conflict);
         var folder = PublishFolder;
         var count = await Task.Run(() => ReleaseBuilder.CountItems(folder));
         if (count > 0) {
            if (ReleaseBuilder.CheckPublishFolder(folder, SolutionPath) is { } reason) {
               owner.ShowMboxWarning($"'{folder}' cannot be used as the publish folder: {reason}.", "Prepare");
               return;
            }

            // Only files that are not an earlier result of this product are worth a question.
            if (!ReleaseBuilder.IsPublishResult(folder, Profile!) && owner.ShowMboxDecideWarning(
                   $"'{folder}' holds {count:N0} item(s) that are not a publish result of this product.\n\nDelete everything inside it and publish there?",
                   "Prepare") != MessageBoxResult.Yes)
               return;
         }

         await RunAsync("Prepare", async token => {
            if (Profile!.Platform == ReleasePlatform.Windows) {
               var identity = await ReleaseProduct.ReadAsync(HostProjectPath, token);
               Profile.Product.Version = Profile.ReleaseNoteLock && Profile.ReleaseNoteVersion.Length > 0 ? Profile.ReleaseNoteVersion : identity.Version;
            }
            if (Profile!.Platform == ReleasePlatform.Windows && Profile.ReleaseNoteLock)
               await Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteGuard.RequireAsync(Profile, CreateTarget() ?? throw new InvalidOperationException(TargetBlockedReason), token, requireSummary: false);
            ResetComparison();
            if (Profile!.Platform == ReleasePlatform.Android) {
               var androidTarget = CreateTarget() ?? throw new InvalidOperationException(TargetBlockedReason);
               if (androidTarget is CdnReleaseTarget cdnTarget && await androidTarget.ReadFileAsync(ReleaseLayout.ManifestFileName, token) is null && await cdnTarget.HasManifestOnServerAsync(token))
                  throw new InvalidOperationException("The public CDN address cannot read the existing release. Fix it before Prepare.");
               await FillAndroidToolPathsAsync();
               await AndroidReleaseBuilder.PrepareAsync(Profile, androidTarget, DefaultReleaseSource, _preferences!.AndroidSdkDirectory, _preferences.JavaSdkDirectory, new Progress<string>(Log), token);
               _profileLastWriteUtc = _store!.Save(Profile).LastWriteUtc;
               RefreshPublishContent();
               await CompareCoreAsync(token);
               return;
            }
            Directory.CreateDirectory(folder);
            ShowProgress(new ReleaseProgress("Emptying the publish folder", 0, 0, null, 0, 0));
            await ReleaseBuilder.ClearFolderAsync(folder, token);

            ShowProgress(new ReleaseProgress("Publishing", 0, 0, null, 0, 0));
            var exitCode = await ReleaseBuilder.PublishAsync(SolutionPath, HostProject, folder,
               new Progress<string>(Log), token, Profile);
            RefreshPublishContent();
            if (exitCode != 0)
               throw new InvalidOperationException($"dotnet publish failed with exit code {exitCode}. See the log for details.");

            var target = CreateTarget();
            var remote = target is null ? null : LauncherBuild.Remote(await target.ReadFileAsync(ReleaseLayout.ManifestFileName, token));
            string prepared;
            if (Profile!.Launcher.BuildOnPrepare) {
               await LauncherBuild.PrepareAsync(LauncherSource, LauncherOutput, Profile, DefaultReleaseSource, remote, new Progress<string>(Log), token);
               prepared = $"Application and launcher {Profile.Launcher.Version} prepared.";
            }
            else prepared = await Task.Run(() => LauncherBuild.Reuse(LauncherOutput, Profile, DefaultReleaseSource), token) is { } reason
               ? $"Application prepared without a launcher: {reason} Sync needs one; turn on Build launcher and Prepare again."
               : $"Application prepared with the existing launcher {Profile.Launcher.Version}.";
            _profileLastWriteUtc = _store!.Save(Profile!).LastWriteUtc;
            RefreshPublishContent();
            Log(prepared);
            if (TargetBlockedReason is null) {
               RunningOperation = "Compare";
               await CompareCoreAsync(token);
            }
         });
      }

      // Tool paths belong to this PC, so an imported profile arrives without them.
      private async Task FillAndroidToolPathsAsync() {
         var product = Profile!.Product;
         if (string.IsNullOrWhiteSpace(_preferences!.AndroidSdkDirectory) &&
             await Task.Run(() => AndroidEnvironment.DefaultSdk(AndroidEnvironment.SdkCandidates(""))) is { Length: > 0 } sdk) {
            _preferences.AndroidSdkDirectory = sdk; Log("Android SDK path was blank; using " + sdk);
         }
         if (string.IsNullOrWhiteSpace(_preferences.JavaSdkDirectory) &&
             await Task.Run(() => AndroidEnvironment.DefaultJava(AndroidEnvironment.JavaCandidates(""), product)) is { Length: > 0 } java) {
            _preferences.JavaSdkDirectory = java; Log("Java SDK path was blank; using " + java);
         }
      }

      /// <summary>
      /// Builds the launcher of the selected profile again, even when its inputs did not change. When the publish
      /// folder already holds a publish result, the new launcher replaces the one in it and the last Compare is
      /// dropped, so Sync never uploads a result compared before the rebuild.
      /// </summary>
      public Task BuildLauncherCommand() => RunAsync("Build launcher", async token => {
         var target = CreateTarget();
         var remote = target is null ? null : LauncherBuild.Remote(await target.ReadFileAsync(ReleaseLayout.ManifestFileName, token));
         await LauncherBuild.BuildAsync(LauncherSource, LauncherOutput, Profile!, DefaultReleaseSource, remote, new Progress<string>(Log), token, force: true);
         _profileLastWriteUtc = _store!.Save(Profile!).LastWriteUtc;
         if (HasPublishContent) {
            File.Copy(Path.Combine(LauncherOutput, Profile!.Launcher.FileName), Path.Combine(PublishFolder, Profile.Launcher.FileName), true);
            ResetComparison();
            RefreshPublishContent();
         }
         Log($"Launcher {Profile!.Launcher.Version} built into {LauncherOutput}.");
      });

      /// <summary>Only with a profile, and a launcher source folder chosen in Settings.</summary>
      public bool BuildLauncherCommandAllowed() =>
         !IsRunning && Profile is { Platform: ReleasePlatform.Windows } && !string.IsNullOrWhiteSpace(LauncherSource);

      /// <summary>Only when the SDK, the <c>.slnx</c>, the host project, and the folder are ready.</summary>
      public bool PrepareCommandAllowed() => !IsRunning && HasProfile && PrepareBlockedReason is null;

      /// <summary>Recomputes the local publish folder and compares it with the target.</summary>
      public Task CompareCommand() => RunAsync("Compare", CompareCoreAsync);

      /// <summary>Only when the local publish folder holds a publish result and the target is ready.</summary>
      public bool CompareCommandAllowed() => !IsRunning && HasProfile && HasPublishContent && TargetBlockedReason is null;

      /// <summary>
      /// Publishes the last Compare result to the target after confirmation, then compares again.
      /// </summary>
      public async Task SyncCommand() {
         if (Comparison is not { } comparison || _comparedTarget is not { } target || SigningKey is not { } key ||
             DialogOwner is not { } owner)
            return;

         if (Profile is { Platform: ReleasePlatform.Windows } && LauncherBuild.MissingReason(Profile, comparison.Local) is { } missing) {
            Log("Sync blocked: " + missing);
            owner.ShowMboxError(missing);
            return;
         }

         if (!ConfirmConflicts(checkTarget: true)) return;
         var uploads = comparison.CountOf(ReleaseDiffStatus.New) + comparison.CountOf(ReleaseDiffStatus.Changed);
         var removed = comparison.CountOf(ReleaseDiffStatus.Removed);
         var what = comparison.HasChanges
            ? $"Upload {uploads:N0} file(s), {FormatSize(comparison.UploadBytes)}\nDelete {removed:N0} file(s)"
            : "Nothing has changed; release.json is written and signed again.";
         if (owner.ShowMboxDecideWarning(
                $"Profile: {Profile?.Name}\nPublish the release to\n{target.Description}\n\n{what}\n\nSigned with key {key.KeyId}.",
                "Sync") != MessageBoxResult.Yes)
            return;

         using var signingKey = ReleasePemKey.Open(Profile!.PrivateKeyPem);
         {
            await RunAsync("Sync", async token => {
               try {
                  if (Profile!.Platform == ReleasePlatform.Android) {
                     var androidManifest = await ReleaseSync.SyncAsync(target, comparison, signingKey, new Progress<ReleaseProgress>(ShowProgress), token, profile: Profile);
                     Log($"Sync finished: {androidManifest.Files.Count} APK published.");
                     ResetVerify();
                     await CompareCoreAsync(token);
                     return;
                  }
                  var recorded = LauncherBuild.Remote(await target.ReadFileAsync(ReleaseLayout.ManifestFileName, token));
                  LauncherBuild.RequireForSync(Profile, comparison.Local, recorded);
                  var manifest = await ReleaseSync.SyncAsync(target, comparison, signingKey, new Progress<ReleaseProgress>(ShowProgress), token, new ReleaseLauncherMetadata { FileName = Profile!.Launcher.FileName, Version = Profile.Launcher.Version, InputHash = Profile.Launcher.InputHash }, Profile);
                  Log($"Sync finished: {manifest.Files.Count:N0} files published to {target.Description}.");
                  ResetVerify();
               }
               catch (ReleaseConflictException x) {
                  ResetComparison();
                  Log(x.Message);
                  owner.ShowMboxWarning(x.Message, "Sync");
                  return;
               }

               RunningOperation = "Compare";
               await CompareCoreAsync(token);
            });
         }
      }

      /// <summary>
      /// Only with a Compare result, a ready target, and a chosen signing key - without a key nothing can be
      /// published.
      /// </summary>
      public bool SyncCommandAllowed() =>
         !IsRunning && HasProfile && Comparison is not null && _comparedTarget is not null && SigningKey is not null &&
         TargetBlockedReason is null && Profile!.PrivateKeyPem.Length > 0 && (Profile.Platform != ReleasePlatform.Android || Profile.Android.PreparedVersionCode > 0);

      /// <summary>
      /// Checks the release at the target: the signature (with the public key of the chosen signing key),
      /// then the size and SHA-256 of every file.
      /// </summary>
      public Task VerifyCommand() => RunAsync("Verify", async token => {
         var target = CreateTarget()!;
         IReadOnlyList<ReadOnlyMemory<byte>> keys = [];
         if (Profile?.PrivateKeyPem.Length > 0) { using var key = ReleasePemKey.Open(Profile.PrivateKeyPem); keys = [key.ExportSubjectPublicKeyInfo()]; }

         Log($"Verifying {target.Description}...");
         var result = await ReleaseVerifier.VerifyAsync(target, keys, new Progress<ReleaseProgress>(ShowProgress), token, Profile);
         foreach (var issue in result.Issues.Take(100))
            Log($"  {issue.Kind}: {issue.Path} - {issue.Detail}");
         if (result.Issues.Count > 100) Log($"  ... and {result.Issues.Count - 100:N0} more");
         if (result.FormatError is not null) Log($"  {result.FormatError}");
         Log(result.Summary);

         VerifyCaption = result.Summary;
         VerifySucceeded = result.IsSuccess;
      });

      /// <summary>Only when the target is ready.</summary>
      public bool VerifyCommandAllowed() => !IsRunning && HasProfile && TargetBlockedReason is null;

      /// <summary>Cancels the operation that is running.</summary>
      public void CancelCommand() {
         _cancel?.Cancel();
         Log($"Canceling {RunningOperation}...");
         RaiseCommandsChanged();
      }

      /// <summary>Only while an operation is running and has not yet been asked to stop.</summary>
      public bool CancelCommandAllowed() => IsRunning && _cancel is { IsCancellationRequested: false };

      /// <summary>Mengosongkan panel log.</summary>
      public void ClearLogCommand() {
         _log.Clear();
         LogText = "";
      }

      #endregion

      #region Methods

      /// <summary>Loads the stored settings; called once after <see cref="MvvmModelBase.EmApp"/> is set.</summary>
      public void Initialize() {
         if (EmApp is null) return;

         var preferences = new ReleaseManagerPreferences(EmApp);
         Initialize(preferences, new ReleaseProfileStore(preferences.ProfilesFolder));
         _ = CheckSdkAsync();
      }

      /// <summary>
      /// Called by the host every time the screen is opened and from the Reload button: reads the settings,
      /// the CDN right, the signing keys, and the content of the local publish folder again, then compares
      /// automatically when everything is ready.
      /// </summary>
      public async Task ReloadAsync() {
         if (IsRunning) return;

         // The CDN actions ask for the CDN Manager claim, so the same rule that guards that screen decides
         // whether the CDN can be a target here.
         CanUseCdn = EmApp is { } app && app.Navigations.FirstOrDefault(r => r.Name == "admin.release") is { } release &&
            app.CanOpen(release);
         LoadProfiles(CurrentServerKey == _loadedServerKey ? SelectedProfile?.Id : null);
         if (CompareCommandAllowed()) await CompareCommand();
      }

      /// <summary>
      /// Whether the screen may be left. While Sync is running, closing the screen - or moving to another
      /// screen in the single-page layout, which may release this screen - is refused, with an offer to stop
      /// the Sync. In the multi-tab layout, switching tabs stops nothing, so it is allowed.
      /// </summary>
      /// <param name="closing"><c>true</c> when the entry of this screen itself is about to be closed.</param>
      public bool ConfirmLeave(bool closing) {
         if (!IsSyncRunning) return true;
         if (!closing && EmApp?.ApplicationLayout == ApplicationLayout.MultiTab) return true;

         if (DialogOwner?.ShowMboxDecideWarning("A Sync is still running. Stop it?\n\n" +
                                                "The screen stays open until the Sync has stopped.", "Sync") ==
             MessageBoxResult.Yes)
            CancelCommand();
         return false;
      }

      /// <summary>Cancels the running operation, without asking.</summary>
      public void CancelRunning() {
         _cancel?.Cancel();
         ++_serverReleaseRefresh;
         _serverReleaseCancel?.Cancel();
      }

      internal static string CountsText(IReadOnlyCollection<ReleaseDiffItem> items) {
         var parts = new List<string>();
         Add(ReleaseDiffStatus.New, "new");
         Add(ReleaseDiffStatus.Changed, "changed");
         Add(ReleaseDiffStatus.Removed, "removed");
         Add(ReleaseDiffStatus.Same, "same");
         return parts.Count == 0 ? "no files" : string.Join(" · ", parts);

         void Add(ReleaseDiffStatus status, string caption) {
            var count = items.Count(r => r.Status == status);
            if (count > 0) parts.Add($"{count:N0} {caption}");
         }
      }

      internal static string FormatSize(long bytes) => CdnManagerVm.FormatSize(bytes);

      private async Task CompareCoreAsync(CancellationToken token) {
         var target = CreateTarget() ?? throw new InvalidOperationException(TargetBlockedReason);
         ResetComparison();
         Log($"Comparing {PublishFolder} with {target.Description}...");

         // Asked first for the CDN, so a server with the CDN switched off is reported as such rather than
         // as an empty release.
         await target.GetMaxFileSizeAsync(token);
         var local = await LocalPublish.ScanAsync(PublishFolder, new Progress<ReleaseProgress>(ShowProgress), token);
         ShowProgress(new ReleaseProgress("Reading the target", 0, 0, null, 0, 0));
         var comparison = await ReleaseComparer.CompareAsync(target, local, token);
         ShowServerRelease(comparison.RemoteManifest, comparison.RemoteManifestError is null ? null : "release.json is invalid");

         // Compare reads through the public address while Sync writes through the server. When the two
         // disagree, every Compare finds no release and every Sync uploads everything again - and the
         // launcher would be built with an address that has no release either.
         if (comparison.RemoteManifestBytes is null && target is CdnReleaseTarget cdn && await cdn.HasManifestOnServerAsync(token))
            throw new InvalidOperationException(
               $"The CDN folder '{ReleaseFolder}' has a release.json, but {target.Description}{ReleaseLayout.ManifestFileName} was not found. " +
               $"The CDN address is the CDN base only (e.g. https://host/cdn/), the release folder '{ReleaseFolder}' is added to it; or leave it empty. " +
               "Fix it in Settings, then Prepare again so the launcher gets the right address.");

         _comparedTarget = target;
         Comparison = comparison;
         if (comparison.RemoteManifestError is not null) Log($"The target release.json is not valid: {comparison.RemoteManifestError}");
         Log($"Compared {local.Files.Count:N0} files ({FormatSize(local.TotalSize)}): {CountsText(comparison.Items)}.");
         if (local.Grouping.DepsFile is null) Log("No deps.json found: every file is listed under Extra libraries.");
      }

      private string LauncherSource => LauncherBuild.SourceFolder(_preferences?.LauncherSourceFolder, Profile);
      private string LauncherOutput => string.IsNullOrWhiteSpace(_preferences?.LauncherOutputFolder) ? LauncherBuild.DefaultOutput(Profile?.Product.AppId ?? "") : _preferences.LauncherOutputFolder;
      private string DefaultReleaseSource => ReleaseTarget.ReleaseAddress(Profile?.CdnAddress, ReleaseFolder) is { } address ? address : TargetKind == ReleaseTargetKind.Cdn ? $"{EmApp?.ActiveConnection?.Host.TrimEnd('/')}/cdn/{ReleaseFolder}/" : Path.Combine(TargetFolder, ReleaseFolder);

      private ReleaseTarget? CreateTarget() {
         if (TargetBlockedReason is not null || EmApp is not { } app) return null;

         return TargetKind == ReleaseTargetKind.Cdn
            ? new CdnReleaseTarget(app.ServiceProvider.GetRequiredService<ICdnReleaseServices>(), app.ActiveConnection!, ReleaseFolder, Profile!.Product.AppId, Profile.CdnAddress)
            : new FolderReleaseTarget(TargetFolder, ReleaseFolder);
      }

      // One operation at a time; every error ends up in the log and in a message box, a cancel only in
      // the log.
      private async Task RunAsync(string operation, Func<CancellationToken, Task> work) {
         if (IsRunning) return;

         using var cancel = new CancellationTokenSource();
         _cancel = cancel;
         RunningOperation = operation;
         if (operation == "Verify") ResetVerify();
         try {
            await work(cancel.Token);
         }
         catch (Exception) when (cancel.IsCancellationRequested) {
            Log($"{RunningOperation} canceled.");
         }
         catch (Exception x) {
            Log($"{RunningOperation} failed: {x.Message}");
            AlertError(x);
         }
         finally {
            _cancel = null;
            RunningOperation = "";
            ProgressCaption = "";
            ProgressPercent = 0;
            IsProgressIndeterminate = false;
            await RefreshReleaseNotesCommand();
         }
      }

      private void ShowProgress(ReleaseProgress progress) {
         var parts = new List<string> { progress.Stage };
         if (progress.FileCount > 0) parts.Add($"{progress.FileIndex:N0} of {progress.FileCount:N0}");
         if (progress.BytesTotal > 0) parts.Add($"{FormatSize(progress.BytesDone)} of {FormatSize(progress.BytesTotal)}");
         if (progress.CurrentPath is not null) parts.Add(progress.CurrentPath);
         ProgressCaption = string.Join(" · ", parts);

         IsProgressIndeterminate = progress.BytesTotal == 0 && progress.FileCount == 0;
         ProgressPercent = progress.BytesTotal > 0 ? progress.BytesDone * 100d / progress.BytesTotal
            : progress.FileCount > 0 ? progress.FileIndex * 100d / progress.FileCount
            : 0;
      }

      private void Log(string line) {
         _log.Add($"{DateTime.Now:HH:mm:ss}  {line}");
         if (_log.Count > MaxLogLines) _log.RemoveRange(0, _log.Count - MaxLogLines);
         LogText = string.Join(Environment.NewLine, _log);
      }

      private void ApplySettings() {
         ++_noteRefresh;
         NoteState = null;
         NotifyChanged(nameof(ActiveNote)); NotifyChanged(nameof(ActiveNoteDisplay));
         SolutionPath = Profile?.SolutionPath ?? "";
         HostProject = Profile?.HostProject ?? "";
         PublishFolder = Profile?.PublishFolder ?? "";
         TargetKind = Profile?.TargetKind ?? ReleaseTargetKind.Cdn;
         TargetFolder = Profile?.TargetFolder ?? "";
         ReleaseFolder = Profile?.ReleaseFolder ?? ReleaseLayout.DefaultReleaseFolder;
         LoadSigningKey();
         RefreshPublishContent();
         RefreshState();
         _ = RefreshServerReleaseAsync();
         _ = RefreshReleaseNotesCommand();
      }

      private void LoadSigningKey() {
         SigningKey = null;
         if (Profile?.PrivateKeyPem.Length > 0) {
            try { using var key = ReleasePemKey.Open(Profile.PrivateKeyPem);
               SigningKey = new ReleaseSigningKey { KeyId = ReleaseSignature.KeyIdOf(key.ExportSubjectPublicKeyInfo()) };
            } catch (Exception ex) { Log(ex.Message); }
         }
         RefreshState();
      }

      /// <summary>Isolated initialization for the harness without reading the production Registry.</summary>
      public void Initialize(ReleaseManagerPreferences preferences, ReleaseProfileStore store) {
         _preferences = preferences;
         _store = store;
         HideUnchanged = true;
         LoadProfiles();
      }

      /// <summary>Loads the list of profiles, optionally selecting one.</summary>
      public void LoadProfiles(string? selectId = null) {
         if (_store is null || _preferences is null) return;
         try {
            var entries = _store.List();
            _reloadingProfiles = true;
            try {
               Profiles.Clear();
               foreach (var entry in entries) Profiles.Add(new ReleaseProfileItem(entry));
               var remembered = _preferences.GetLastProfile(CurrentServerKey);
               SelectedProfile = Profiles.FirstOrDefault(item => item.IsValid && item.Id == selectId)
                  ?? Profiles.FirstOrDefault(item => item.IsValid && item.Id == remembered)
                  ?? Profiles.FirstOrDefault(item => item.IsValid);
            }
            finally { _reloadingProfiles = false; }
            ResetComparison();
            ResetVerify();
            Profile = SelectedProfile is { } selected ? _store.Load(selected.Id) : null;
            _profileLastWriteUtc = SelectedProfile?.Entry.LastWriteUtc ?? DateTime.MinValue;
            _loadedServerKey = CurrentServerKey;
            if (Profile is not null) _preferences.SetLastProfile(CurrentServerKey, Profile.Id);
            ApplySettings();
         }
         catch (Exception x) {
            Profile = null;
            ResetComparison();
            ResetVerify();
            ApplySettings();
            Log($"Could not load release profiles: {x.Message}");
            DialogOwner?.ShowMboxError(x.Message);
         }
         NotifyChanged(nameof(HasProfile));
         NotifyChanged(nameof(IsEmptyState));
         NotifyChanged(nameof(ProfilesFolder));
         RaiseCommandsChanged();
      }

      private async Task SelectProfileAsync(ReleaseProfileItem item) {
         if (IsRunning || !item.IsValid || _store is null || _preferences is null) return;
         try {
            Profile = _store.Load(item.Id);
            _profileLastWriteUtc = File.GetLastWriteTimeUtc(_store.FileOf(item.Id));
            _preferences.SetLastProfile(CurrentServerKey, item.Id);
            _loadedServerKey = CurrentServerKey;
            ResetComparison();
            ResetVerify();
            ApplySettings();
            NotifyChanged(nameof(HasProfile));
            NotifyChanged(nameof(IsEmptyState));
            if (CompareCommandAllowed()) await CompareCommand();
         }
         catch (Exception x) {
            DialogOwner?.ShowMboxError(x.Message);
            LoadProfiles();
         }
      }

      private bool ConfirmConflicts(bool checkTarget) {
         if (Profile is null) return false;
         var conflicts = ReleaseProfileConflicts.Find(Profile, OtherProfiles, checkTarget, true);
         return conflicts.Count == 0 || DialogOwner?.ShowMboxDecideWarning(string.Join("\n", conflicts) + "\n\nContinue?") == MessageBoxResult.Yes;
      }

      /// <summary>Runs the new profile command.</summary>
      public async Task NewProfileCommand() {
         if (_store is null) return;
         while (true) {
            var dialog = new TextInputDialog("New Release Profile", "Name of the new profile.", okCaption: "Create", icon: EFontAwesomeIcon.Solid_Plus) { Owner = DialogOwner };
            if (dialog.ShowDialog() != true) return;
            try {
               var profile = _store.Create(dialog.Vm.Result);
               LoadProfiles(profile.Id);
               await SettingsCommand();
               return;
            }
            catch (InvalidOperationException x) { DialogOwner?.ShowMboxWarning(x.Message); }
            catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); return; }
         }
      }

      /// <summary>Runs the duplicate profile command.</summary>
      public void DuplicateProfileCommand() {
         if (_store is null || Profile is null) return;
         try {
            var copy = _store.Duplicate(Profile.Id);
            LoadProfiles(copy.Id);
            Log($"Profile '{copy.Name}' duplicated.");
         }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Runs the rename profile command.</summary>
      public void RenameProfileCommand() {
         if (_store is null || Profile is null) return;
         var dialog = new TextInputDialog("Rename Release Profile", "Name of this profile.", okCaption: "Rename", initialText: Profile.Name) { Owner = DialogOwner };
         if (dialog.ShowDialog() != true) return;
         try { _store.Rename(Profile.Id, dialog.Vm.Result); LoadProfiles(Profile.Id); }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Runs the delete profile command.</summary>
      public void DeleteProfileCommand() {
         if (_store is null || Profile is null) return;
         if (DialogOwner?.ShowMboxDecideWarning($"Delete profile '{Profile.Name}'?\n\nOnly the product profile JSON, including its signing PEM, is deleted.") != MessageBoxResult.Yes) return;
         try {
            var name = Profile.Name;
            _store.Delete(Profile.Id);
            LoadProfiles();
            Log($"Profile '{name}' deleted.");
         }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Runs the import profile command.</summary>
      public void ImportProfileCommand() {
         if (_store is null) return;
         var picker = new OpenFileDialog { Filter = "Release profile (*.json)|*.json" };
         if (picker.ShowDialog(DialogOwner) != true) return;
         try {
            ReleaseProfile imported;
            try { imported = _store.Import(picker.FileName, false); }
            catch (ReleaseProfileConflictException) {
               if (DialogOwner?.ShowMboxDecideWarning("A profile with the same id already exists. Import it as a new profile?") != MessageBoxResult.Yes) return;
               imported = _store.Import(picker.FileName, true);
            }
            LoadProfiles(imported.Id);
            Log($"Profile '{imported.Name}' imported.");
         }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Runs the export profile command.</summary>
      public void ExportProfileCommand() {
         if (_store is null || Profile is null || DialogOwner is not { } owner) return;
         var name = string.Concat(Profile.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
         var picker = new SaveFileDialog { Filter = "Release profile (*.json)|*.json", FileName = name + ".json" };
         if (picker.ShowDialog(owner) != true) return;
         try { _store.Export(Profile.Id, picker.FileName); Log($"Profile '{Profile.Name}' exported."); }
         catch (Exception x) { owner.ShowMboxError(x.Message); }
      }

      /// <summary>Runs the open profiles folder command.</summary>
      public void OpenProfilesFolderCommand() {
         if (_store is null) return;
         try {
            Directory.CreateDirectory(_store.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_store.Root}\"") { UseShellExecute = true });
         }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Opens the folder the launcher of the selected profile is built into.</summary>
      public void OpenLauncherFolderCommand() {
         if (Profile is null) return;
         try {
            var folder = LauncherOutput;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
         }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Whether the launcher folder can be opened.</summary>
      public bool OpenLauncherFolderCommandAllowed() => Profile is { Platform: ReleasePlatform.Windows } && !IsRunning;

      /// <summary>Copies the direct Android APK installation URL to the clipboard.</summary>
      public void CopyInstallLinkCommand() => Clipboard.SetText(DefaultReleaseSource.TrimEnd('/') + "/binaries/" + Profile!.AndroidApkFileName);
      /// <summary>Returns true when an Android profile is selected, the manager is idle, and an absolute HTTP or HTTPS release address is available.</summary>
      public bool CopyInstallLinkCommandAllowed() => Profile is { Platform: ReleasePlatform.Android } && !IsRunning &&
         Uri.TryCreate(DefaultReleaseSource, UriKind.Absolute, out var address) && address.Scheme is "http" or "https";

      /// <summary>Runs the profiles folder command.</summary>
      public async Task ProfilesFolderCommand() {
         if (_preferences is null || _store is null) return;
         var dialog = new ReleaseProfilesFolderDialog(_store.Root) { Owner = DialogOwner };
         if (dialog.ShowDialog() != true || string.Equals(_store.Root, dialog.SelectedFolder, StringComparison.OrdinalIgnoreCase)) return;
         try {
            _preferences.ProfilesFolder = dialog.SelectedFolder;
            _store = new ReleaseProfileStore(dialog.SelectedFolder);
            LoadProfiles();
            if (CompareCommandAllowed()) await CompareCommand();
         }
         catch (Exception x) { DialogOwner?.ShowMboxError(x.Message); }
      }

      /// <summary>Runs the refresh summary command.</summary>
      public void RefreshSummaryCommand() {
         if (!IsRunning) LoadProfiles(SelectedProfile?.Id);
      }

      private async Task CheckSdkAsync() {
         SdkVersion = await ReleaseBuilder.FindSdkAsync(CancellationToken.None);
         IsSdkChecked = true;
      }

      private void FillGroups() {
         var items = Comparison?.Items ?? [];
         foreach (var group in Groups)
            group.Fill(items.Where(r => r.Group == group.Group).ToArray(), HideUnchanged);
      }

      private void ResetComparison() {
         if (Comparison is null && _comparedTarget is null) return;
         _comparedTarget = null;
         Comparison = null;
      }

      // A Verify result describes one release at one target; a new target or a new release makes it stale.
      private void ResetVerify() {
         VerifyCaption = "";
         VerifySucceeded = null;
      }

      private void RefreshPublishContent() => HasPublishContent = LocalPublish.HasContent(PublishFolder);

      private void RefreshState() {
         NotifyChanged(nameof(IsWindowsProfile));
         NotifyChanged(nameof(BuildLauncher));
         NotifyChanged(nameof(PrepareBlockedReason));
         NotifyChanged(nameof(SourceCaption));
         NotifyChanged(nameof(SdkCaption));
         NotifyChanged(nameof(IsPrepareBlocked));
         NotifyChanged(nameof(TargetCaption));
         NotifyChanged(nameof(TargetKindCaption));
         NotifyChanged(nameof(IsTargetBlocked));
         NotifyChanged(nameof(SigningCaption));
         NotifyChanged(nameof(HasSigningKey));
         NotifyChanged(nameof(SigningNote));
         RaiseCommandsChanged();
      }

      private void RaiseCommandsChanged() {
         foreach (var command in Commands)
            command.RaiseCanExecuteChanged();
      }

      #endregion
   }
}
