using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Shared;
using FontAwesome6;
using Microsoft.Extensions.DependencyInjection;

namespace Em.Ui.Wpf.Navigations;

/// <summary>One row of the User Manager's Sessions tab: one active session of a stored user.</summary>
public sealed class UserSessionRow(UserSessionInfo info)
{
   private const string DateFormat = "dd-MMM-yy, HH:mm";

   /// <summary>The session as the server reported it.</summary>
   public UserSessionInfo Info { get; } = info;

   /// <summary>Account name of the user.</summary>
   public string Account => Info.UserAccount;

   /// <summary>Full name of the user, or the account name when the contact has none.</summary>
   public string FullName => string.IsNullOrWhiteSpace(Info.FullName) ? Info.UserAccount : Info.FullName;

   /// <summary>Whether the client reported no device details (a session opened before details were recorded).</summary>
   public bool IsUnknown => Info.DeviceName.Length == 0 && Info.Platform.Length == 0 && Info.OsVersion.Length == 0 && Info.AppId.Length == 0;

   private bool IsAndroid => string.Equals(Info.Platform, ClientIdentity.AndroidPlatform, StringComparison.OrdinalIgnoreCase);

   private bool IsWindows => string.Equals(Info.Platform, ClientIdentity.WindowsPlatform, StringComparison.OrdinalIgnoreCase);

   private string? PlatformName => IsAndroid ? "Android" : IsWindows ? "Windows" : Info.Platform.Length > 0 ? Info.Platform : null;

   /// <summary>Icon of the platform: a phone, a desktop, or a question mark when unknown.</summary>
   public EFontAwesomeIcon Icon => IsAndroid ? EFontAwesomeIcon.Solid_MobileScreenButton
      : IsWindows ? EFontAwesomeIcon.Solid_Desktop
      : EFontAwesomeIcon.Solid_CircleQuestion;

   /// <summary>Name shown for the device.</summary>
   public string Device => Info.DeviceName.Length > 0 ? Info.DeviceName : IsUnknown ? "Unknown device" : PlatformName ?? "Unknown device";

   /// <summary>Operating system and application, for example <c>Android 15 · app 1.2.0</c>.</summary>
   public string DeviceDetail {
      get {
         if (IsUnknown) return "No device details recorded";
         var os = Info.OsVersion.Trim();
         if (PlatformName is { } platform)
            os = os.Length == 0 ? platform : os.StartsWith(platform, StringComparison.OrdinalIgnoreCase) ? os : $"{platform} {os}";
         var app = string.Join(" ", new[] { Info.AppId, Info.AppVersion }.Where(s => !string.IsNullOrWhiteSpace(s)));
         return string.Join(" · ", new[] { os, app }.Where(s => s.Length > 0));
      }
   }

   /// <summary>The address the server saw, or a dash.</summary>
   public string IpAddress => string.IsNullOrWhiteSpace(Info.IpAddress) ? "—" : Info.IpAddress;

   /// <summary>When the user signed in, local time.</summary>
   public string SignedIn => Format(Info.SignedInAt);

   /// <summary>When the session was last opened or renewed, local time.</summary>
   public string LastActive => Format(Info.LastActive);

   /// <summary>When the session ends, local time.</summary>
   public string Expires => Format(Info.ExpiresAt);

   /// <summary>Whether this is the caller's own session, which cannot be deleted here.</summary>
   public bool IsCurrent => Info.IsCurrent;

   /// <summary>Text the search box is matched against.</summary>
   internal bool Matches(string search) =>
      search.Length == 0 || new[] { Info.UserAccount, Info.FullName, Device, DeviceDetail, Info.IpAddress ?? "" }
         .Any(s => s.Contains(search, StringComparison.CurrentCultureIgnoreCase));

   private static string Format(DateTime utc) =>
      DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
}

/// <summary>
/// The Sessions tab of the User Manager: every active session of a stored user, with Delete session (one session)
/// and Delete all sessions (every session of the user). A deleted session cannot be renewed and its access token is
/// refused at the next request, so the device has to sign in again.
/// </summary>
public sealed class UserSessionsVm : MvvmModelBase
{
   private readonly ICredentialServices? _service;
   private UserSessionRow[] _all = [];
   private bool _loaded;

   /// <summary>Creates the view model; the service comes from <see cref="MvvmModelBase.EmApp"/>.</summary>
   public UserSessionsVm() {
      RegisterCommand(nameof(RefreshCommand), RefreshCommand, RefreshCommandAllowed);
      RegisterCommand(nameof(ClearSearchCommand), ClearSearchCommand, ClearSearchCommandAllowed);
      RegisterCommand<UserSessionRow>(nameof(DeleteSessionCommand), DeleteSessionCommand, DeleteSessionCommandAllowed);
      RegisterCommand<UserSessionRow>(nameof(DeleteUserSessionsCommand), DeleteUserSessionsCommand, DeleteUserSessionsCommandAllowed);
   }

   /// <summary>Creates the view model with an explicit service, for tests.</summary>
   /// <param name="service">The credential service to call.</param>
   public UserSessionsVm(ICredentialServices service) : this() => _service = service;

   private ICredentialServices Service => _service ?? EmApp!.ServiceProvider.GetRequiredService<ICredentialServices>();

   /// <summary>
   /// Asks whether to go ahead with a deletion; receives the question and returns <c>true</c> to delete. <c>null</c>
   /// shows a confirmation message box. Set by tests.
   /// </summary>
   public Func<string, bool>? Confirm { get; set; }

   /// <summary>Sessions that match the search, most recently active first.</summary>
   public ObservableCollection<UserSessionRow> Items { get; } = [];

   /// <summary>The selected session.</summary>
   public UserSessionRow? SelectedItem {
      get => Get<UserSessionRow?>();
      set => Set(value, _ => RaiseCommandsChanged());
   }

   /// <summary>Filters the list by account, name, device or address, as typed.</summary>
   public string SearchText {
      get => Get<string>() ?? "";
      set => Set(value, _ => { ApplySearch(); RaiseCommandsChanged(); });
   }

   /// <summary>Caption of the count chip, for example <c>12 sessions · 5 users</c>.</summary>
   public string TotalCaption {
      get {
         var users = _all.Select(r => r.Info.UserId).Distinct().Count();
         var sessions = _all.Length == 1 ? "1 session" : $"{_all.Length} sessions";
         return users == 1 ? $"{sessions} · 1 user" : $"{sessions} · {users} users";
      }
   }

   /// <summary>Nothing to show after loading.</summary>
   public bool IsEmpty => _loaded && Items.Count == 0 && Message is null;

   /// <summary>What to say when the list is empty.</summary>
   public string EmptyText => _all.Length == 0 ? "No user is signed in right now." : "No session matches the search.";

   /// <summary>Why the list could not be loaded, or why a session could not be deleted.</summary>
   public string? Message { get => Get<string>(); private set => Set(value, _ => NotifyChanged(nameof(HasMessage))); }

   /// <summary>A message is shown.</summary>
   public bool HasMessage => !string.IsNullOrEmpty(Message);

   /// <summary>Reads the sessions again.</summary>
   public Task ReloadAsync() => LoadAsync();

   /// <summary>Reads the sessions again.</summary>
   public Task RefreshCommand() => LoadAsync();

   /// <summary>Refresh is available when nothing is running.</summary>
   public bool RefreshCommandAllowed() => IsNotBusy;

   /// <summary>Empties the search box.</summary>
   public void ClearSearchCommand() => SearchText = "";

   /// <summary>The search box can be emptied when it holds text.</summary>
   public bool ClearSearchCommandAllowed() => SearchText.Length > 0;

   /// <summary>Asks for confirmation, then deletes one session.</summary>
   /// <param name="row">The session; the selected one when <c>null</c>.</param>
   public Task DeleteSessionCommand(UserSessionRow? row) {
      row ??= SelectedItem;
      if (row is null || row.IsCurrent) return Task.CompletedTask;
      var question = $"Delete the session of {row.FullName} ({row.Account}) on {row.Device}?{Environment.NewLine}{Environment.NewLine}" +
                     "That device is signed out at its next request and has to sign in again.";
      return DeleteAsync(question, new UserSessionDelete { SessionIds = [row.Info.SessionId] });
   }

   /// <summary>A session can be deleted when nothing is running and it is not the caller's own.</summary>
   /// <param name="row">The session; the selected one when <c>null</c>.</param>
   public bool DeleteSessionCommandAllowed(UserSessionRow? row) => IsNotBusy && (row ?? SelectedItem) is { IsCurrent: false };

   /// <summary>Asks for confirmation, then deletes every session of the row's user (except the caller's own).</summary>
   /// <param name="row">Any session of the user; the selected one when <c>null</c>.</param>
   public Task DeleteUserSessionsCommand(UserSessionRow? row) {
      row ??= SelectedItem;
      if (row is null) return Task.CompletedTask;
      var count = _all.Count(r => r.Info.UserId == row.Info.UserId && !r.IsCurrent);
      var sessions = count == 1 ? "1 session" : $"{count} sessions";
      var question = $"Delete all {sessions} of {row.FullName} ({row.Account})?{Environment.NewLine}{Environment.NewLine}" +
                     "Every device of this user is signed out at its next request and has to sign in again.";
      return DeleteAsync(question, new UserSessionDelete { UserId = row.Info.UserId });
   }

   /// <summary>Every session of a user can be deleted when the user has one that is not the caller's own.</summary>
   /// <param name="row">Any session of the user; the selected one when <c>null</c>.</param>
   public bool DeleteUserSessionsCommandAllowed(UserSessionRow? row) =>
      IsNotBusy && (row ?? SelectedItem) is { } r && _all.Any(s => s.Info.UserId == r.Info.UserId && !s.IsCurrent);

   private async Task DeleteAsync(string question, UserSessionDelete request) {
      if (!(Confirm ?? ShowConfirmation)(question)) return;
      try {
         IsBusy = true;
         RaiseCommandsChanged();
         await Service.PostGetMeta_UserSessionDelete(request);
         Message = null;
      }
      catch (ActionException ex) when (ex.StatusCode == 404) {
         // Already gone (signed out or deleted elsewhere): the reload below shows the current state.
         Message = null;
      }
      catch (ActionException ex) {
         Message = $"The session could not be deleted: {ServerMessage(ex)}";
      }
      catch (Exception ex) {
         Message = $"The session could not be deleted: {ex.Message}";
      }
      finally {
         IsBusy = false;
         RaiseCommandsChanged();
      }

      if (Message is null) await LoadAsync();
   }

   private bool ShowConfirmation(string question) {
      var owner = DialogOwner ?? EmApp?.MainWindow;
      return owner is not null && owner.ShowMboxDecideWarning(question, "Delete session") == MessageBoxResult.Yes;
   }

   private async Task LoadAsync() {
      if (IsBusy || (_service is null && EmApp is null)) return;
      var selected = SelectedItem?.Info.SessionId;
      try {
         IsBusy = true;
         RaiseCommandsChanged();
         var sessions = await Service.GetMeta_UserSessions();
         _all = [.. sessions.Select(s => new UserSessionRow(s))];
         Message = null;
      }
      catch (ActionException ex) {
         _all = [];
         Message = ex.StatusCode switch {
            403 => "You may not see the sessions of users.",
            404 => "The session list is not available on this server.",
            _ => ServerMessage(ex)
         };
      }
      catch (Exception ex) {
         _all = [];
         Message = $"The sessions could not be loaded: {ex.Message}";
      }
      finally {
         _loaded = true;
         IsBusy = false;
         ApplySearch();
         SelectedItem = Items.FirstOrDefault(r => r.Info.SessionId == selected);
         NotifyChanged(nameof(TotalCaption));
         RaiseCommandsChanged();
      }
   }

   private void ApplySearch() {
      var search = SearchText.Trim();
      var selected = SelectedItem;
      Items.Clear();
      foreach (var row in _all.Where(r => r.Matches(search))) Items.Add(row);
      if (selected is not null && !Items.Contains(selected)) SelectedItem = null;
      NotifyChanged(nameof(IsEmpty));
      NotifyChanged(nameof(EmptyText));
   }

   // The client prefixes server messages; the tab shows the server's own words.
   private static string ServerMessage(ActionException ex) => ex.Message.Replace("Server Error: ", "");

   private void RaiseCommandsChanged() {
      NotifyChanged(nameof(IsEmpty));
      foreach (var command in Commands) command.RaiseCanExecuteChanged();
   }
}
