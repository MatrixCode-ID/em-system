using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;
using FontAwesome6;
using Microsoft.Extensions.DependencyInjection;

namespace Em.Ui.Wpf.Navigations;

/// <summary>Whether and how an installation receives push notifications, as the Devices tab shows it.</summary>
public enum UserDevicePushState
{
   /// <summary>A push token is registered.</summary>
   Registered,
   /// <summary>No token: notification permission was denied, the app has not signed in again since, or details are unknown.</summary>
   None,
   /// <summary>The platform does not receive push notifications (the desktop application).</summary>
   NotSupported
}

/// <summary>One row of the Devices tab: one installation of an application the user signs in with.</summary>
public sealed class UserDeviceRow(UserDeviceInfo info)
{
   private const string DateFormat = "dd-MMM-yy, HH:mm";

   /// <summary>The installation as the server reported it.</summary>
   public UserDeviceInfo Info { get; } = info;

   /// <summary>Whether the client reported no device details (a session opened before details were recorded).</summary>
   public bool IsUnknown => Info.DeviceName.Length == 0 && Info.Platform.Length == 0 && Info.OsVersion.Length == 0 && Info.AppId.Length == 0;

   /// <summary>Whether the installation is the Android application.</summary>
   public bool IsAndroid => string.Equals(Info.Platform, ClientIdentity.AndroidPlatform, StringComparison.OrdinalIgnoreCase);

   /// <summary>Whether the installation is the desktop application.</summary>
   public bool IsWindows => string.Equals(Info.Platform, ClientIdentity.WindowsPlatform, StringComparison.OrdinalIgnoreCase);

   /// <summary>Icon of the platform: a phone, a desktop, or a question mark when unknown.</summary>
   public EFontAwesomeIcon Icon => IsAndroid ? EFontAwesomeIcon.Solid_MobileScreenButton
      : IsWindows ? EFontAwesomeIcon.Solid_Desktop
      : EFontAwesomeIcon.Solid_CircleQuestion;

   /// <summary>Name shown for the device.</summary>
   public string Title => Info.DeviceName.Length > 0 ? Info.DeviceName : IsUnknown ? "Unknown device" : PlatformName ?? "Unknown device";

   /// <summary>Operating system with the platform name, for example <c>Android 15</c>; empty when unknown.</summary>
   public string OsText {
      get {
         var os = Info.OsVersion.Trim();
         if (PlatformName is not { } platform) return os;
         if (os.Length == 0) return platform;
         return os.StartsWith(platform, StringComparison.OrdinalIgnoreCase) ? os : $"{platform} {os}";
      }
   }

   /// <summary>First detail line: operating system and application with its version.</summary>
   public string DetailLine {
      get {
         if (IsUnknown) return "Signed in before device details were recorded";
         var app = string.Join(" ", new[] { Info.AppId, Info.AppVersion }.Where(s => !string.IsNullOrWhiteSpace(s)));
         return string.Join(" · ", new[] { OsText, app }.Where(s => s.Length > 0));
      }
   }

   /// <summary>Second detail line: the address and when the installation was last active (or when its session started).</summary>
   public string ActivityLine {
      get {
         var ip = string.IsNullOrWhiteSpace(Info.IpAddress) ? "IP not recorded" : $"IP {Info.IpAddress}";
         if (IsUnknown && Info.Sessions.Length > 0)
            return $"{ip} · session started {Format(Info.Sessions.Min(s => s.CreatedAt))}";
         return Info.LastActive is { } last ? $"{ip} · last active {Format(last)}" : ip;
      }
   }

   /// <summary>Push state of the installation.</summary>
   public UserDevicePushState PushState =>
      Info.Push is not null ? UserDevicePushState.Registered : IsWindows ? UserDevicePushState.NotSupported : UserDevicePushState.None;

   /// <summary>Whether a push token is registered.</summary>
   public bool HasPush => PushState == UserDevicePushState.Registered;

   /// <summary>Caption of the push chip.</summary>
   public string PushCaption => PushState switch {
      UserDevicePushState.Registered => "PUSH",
      UserDevicePushState.NotSupported => "PUSH NOT SUPPORTED",
      _ => "NO PUSH"
   };

   /// <summary>Explanation of the push chip.</summary>
   public string PushToolTip => PushState switch {
      UserDevicePushState.Registered => $"A push notification token is registered (...{Info.Push!.TokenTail}), last seen {Format(Info.Push.LastSeen)}.",
      UserDevicePushState.NotSupported => "The desktop application does not receive push notifications yet.",
      _ => "No push notification token: notification permission was denied on the device, or the app has not signed in again since push notifications were turned on."
   };

   /// <summary>Caption of the session chip, for example <c>1 SESSION</c>.</summary>
   public string SessionCaption => Info.Sessions.Length switch {
      0 => "NO SESSION",
      1 => "1 SESSION",
      var n => $"{n} SESSIONS"
   };

   /// <summary>Explanation of the session chip.</summary>
   public string SessionToolTip => Info.Sessions.Length == 0
      ? "No active session: the device is signed out but still holds a push notification token."
      : string.Join(Environment.NewLine, Info.Sessions.Select(s =>
         $"Signed in {Format(s.CreatedAt)}, expires {Format(s.ExpiresAt)}" + (s.LastRotatedAt is { } r ? $", renewed {Format(r)}" : "")));

   /// <summary>Summary shown in the remove confirmation: name and operating system.</summary>
   public string ConfirmTitle => IsUnknown || OsText.Length == 0 ? Title : $"{Title} · {OsText}";

   /// <summary>Second line of the remove confirmation: sessions and the push token tail.</summary>
   public string ConfirmDetail {
      get {
         var sessions = Info.Sessions.Length == 1 ? "1 active session" : $"{Info.Sessions.Length} active sessions";
         return Info.Push is { } push ? $"{sessions} · push token ...{push.TokenTail}" : $"{sessions} · no push token";
      }
   }

   private string? PlatformName => IsAndroid ? "Android" : IsWindows ? "Windows" : Info.Platform.Length > 0 ? Info.Platform : null;

   private static string Format(DateTime utc) =>
      DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
}

/// <summary>
/// The Devices tab of the User Editor: the installations a stored user signs in with, joined from active sessions and
/// push registrations, with Remove device. Loaded when the tab is first shown.
/// </summary>
public sealed class UserDevicesVm : MvvmModelBase
{
   private readonly ICredentialServices? _service;
   private string? _userId;
   private string _userName = "";
   private bool _loaded;

   /// <summary>Creates the view model; the service comes from <see cref="MvvmModelBase.EmApp"/>.</summary>
   public UserDevicesVm() {
      RegisterCommand(nameof(RefreshCommand), RefreshCommand, RefreshCommandAllowed);
      RegisterCommand<UserDeviceRow>(nameof(RemoveDeviceCommand), RemoveDeviceCommand, RemoveDeviceCommandAllowed);
   }

   /// <summary>Creates the view model with an explicit service, for tests.</summary>
   /// <param name="service">The credential service to call.</param>
   public UserDevicesVm(ICredentialServices service) : this() => _service = service;

   private ICredentialServices Service => _service ?? EmApp!.ServiceProvider.GetRequiredService<ICredentialServices>();

   /// <summary>
   /// Asks whether to remove a device; returns <c>true</c> to go ahead. <c>null</c> shows the confirmation dialog.
   /// Set by tests.
   /// </summary>
   public Func<UserDeviceRow, string, bool>? ConfirmRemove { get; set; }

   /// <summary>Installations, most recently active first.</summary>
   public ObservableCollection<UserDeviceRow> Items { get; } = [];

   /// <summary>Nothing to show.</summary>
   public bool IsEmpty => _loaded && Items.Count == 0 && Message is null;

   /// <summary>Why the list could not be loaded, or why a device could not be removed.</summary>
   public string? Message { get => Get<string>(); private set => Set(value, _ => NotifyChanged(nameof(HasMessage))); }

   /// <summary>A message is shown.</summary>
   public bool HasMessage => !string.IsNullOrEmpty(Message);

   /// <summary>The tab is selected; the first selection loads the list.</summary>
   public bool IsActive {
      get => Get<bool>();
      set => Set(value, active => { if (active && !_loaded && _userId is not null) _ = LoadAsync(); });
   }

   /// <summary>Points the tab at another account (or none); the list is loaded again on the next selection.</summary>
   /// <param name="userId">The stored user, or <c>null</c>.</param>
   /// <param name="userName">Name used in the remove confirmation.</param>
   public void Reset(string? userId, string? userName) {
      _userId = string.IsNullOrEmpty(userId) ? null : userId;
      _userName = string.IsNullOrWhiteSpace(userName) ? "This user" : userName.Trim();
      _loaded = false;
      Items.Clear();
      Message = null;
      Notify();
      if (IsActive && _userId is not null) _ = LoadAsync();
   }

   /// <summary>Loads the list again.</summary>
   public Task RefreshCommand() => LoadAsync();

   /// <summary>Refresh is available when an account is open and nothing is running.</summary>
   public bool RefreshCommandAllowed() => IsNotBusy && _userId is not null;

   /// <summary>Asks for confirmation, then signs the installation out and removes its push token.</summary>
   /// <param name="row">The installation to remove.</param>
   public async Task RemoveDeviceCommand(UserDeviceRow row) {
      if (row is null || _userId is not { } userId) return;
      if (!(ConfirmRemove ?? ShowConfirmation)(row, _userName)) return;
      try {
         IsBusy = true;
         Notify();
         await Service.PostMeta_UserDeviceRevoke(new UserDeviceRevoke {
            UserId = userId,
            InstallId = row.Info.InstallId.Length > 0 ? row.Info.InstallId : null,
            SessionId = row.Info.InstallId.Length == 0 ? row.Info.Sessions.FirstOrDefault()?.SessionId : null
         });
         Message = null;
      }
      catch (ActionException ex) when (ex.StatusCode == 404) {
         // Already gone (signed out or removed elsewhere): the reload below shows the current state.
         Message = null;
      }
      catch (Exception ex) {
         Message = $"The device could not be removed: {ex.Message}";
      }
      finally {
         IsBusy = false;
         Notify();
      }

      if (Message is null) await LoadAsync();
   }

   /// <summary>A device can be removed when nothing is running.</summary>
   /// <param name="row">The installation.</param>
   public bool RemoveDeviceCommandAllowed(UserDeviceRow row) => IsNotBusy && row is not null && _userId is not null;

   private bool ShowConfirmation(UserDeviceRow row, string userName) {
      var dialog = new RemoveDeviceDialog(row, userName) { Owner = DialogOwner ?? EmApp?.MainWindow };
      return dialog.ShowDialog() == true;
   }

   private async Task LoadAsync() {
      if (_userId is not { } userId || IsBusy || (_service is null && EmApp is null)) return;
      try {
         IsBusy = true;
         Notify();
         var devices = await Service.GetMeta_UserDevices(userId);
         if (userId != _userId) return;
         Items.Clear();
         foreach (var device in devices) Items.Add(new UserDeviceRow(device));
         Message = null;
         _loaded = true;
      }
      catch (ActionException ex) {
         Message = ex.StatusCode switch {
            403 => "You may not see the devices of this account.",
            404 => "The device list is not available on this server.",
            // The client prefixes server messages; the panel shows the server's own words.
            _ => ex.Message.Replace("Server Error: ", "")
         };
         _loaded = true;
      }
      catch (Exception ex) {
         Message = $"The devices could not be loaded: {ex.Message}";
      }
      finally {
         IsBusy = false;
         Notify();
      }
   }

   private void Notify() {
      NotifyChanged(nameof(IsEmpty));
      foreach (var command in Commands) command.RaiseCanExecuteChanged();
   }
}
