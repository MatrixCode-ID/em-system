using System.Collections.ObjectModel;
using System.Globalization;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace Em.Ui.Wpf.Dialogs;

/// <summary>Reusable paged user search that returns one or more user accounts to the caller.</summary>
public partial class UserPickerDialog : EmWindow
{
   /// <summary>Creates the dialog without loading records, for XAML and tests.</summary>
   public UserPickerDialog() {
      InitializeComponent();
      Vm.MainWindow = this;
      Vm.RequestClose += result => DialogResult = result;
      Closed += (_, _) => Vm.Release();
   }

   /// <summary>Creates a user picker with an optional caller-owned selection rule.</summary>
   /// <param name="app">The application whose connection and account run the search.</param>
   /// <param name="selectionBlockReason">
   /// Returns the reason a user cannot be chosen, or <c>null</c> to allow it. The reason is shown beside the user.
   /// </param>
   public UserPickerDialog(EmApp app, Func<vi_User, string?>? selectionBlockReason = null) : this() {
      Vm.EmApp = app;
      Vm.SelectionBlockReason = selectionBlockReason;
      Vm.Loader = app.ServiceProvider.GetRequiredService<ICredentialServices>().PostGetMeta_UserListPage;
      // The initial request belongs to the dialog lifecycle, before any user command runs.
      _ = Vm.SearchCommand();
   }

   /// <summary>Search state and the chosen users.</summary>
   public UserPickerDialogVm Vm => (UserPickerDialogVm)DataContext;
}

/// <summary>Applies server searches and loads only one page of users at a time.</summary>
public sealed class UserPickerDialogVm : MvvmModelBase
{
   /// <summary>Number of users requested per page.</summary>
   public const int PageSize = 50;

   private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

   private bool _released;
   private string _appliedSearch = "";

   /// <summary>Creates the search, paging and selection commands.</summary>
   public UserPickerDialogVm() {
      RegisterCommand(nameof(SearchCommand), SearchCommand, SearchCommandAllowed);
      RegisterCommand(nameof(PreviousPageCommand), PreviousPageCommand, PreviousPageCommandAllowed);
      RegisterCommand(nameof(NextPageCommand), NextPageCommand, NextPageCommandAllowed);
      RegisterCommand(nameof(ChooseCommand), ChooseCommand, ChooseCommandAllowed);
   }

   /// <summary>Reads one page of users from the server.</summary>
   public Func<UserListQuery, Task<UserListPage>>? Loader { get; set; }

   /// <summary>Optional caller-owned reason why a user cannot be chosen; null allows selection.</summary>
   public Func<vi_User, string?>? SelectionBlockReason { get; set; }

   /// <summary>Asks the dialog to close with the selected users.</summary>
   public event Action<bool>? RequestClose;

   /// <summary>Fragment of the account, full name or email to search.</summary>
   public string Search { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Current server page.</summary>
   public ObservableCollection<UserPickerRow> Rows { get; } = [];

   /// <summary>The users returned to the caller: the selected rows of the current page that may be chosen.</summary>
   public vi_User[] SelectedUsers => [.. Rows.Where(r => r.IsSelected && r.CanChoose).Select(r => r.User)];

   /// <summary>One-based number of the successfully loaded page.</summary>
   public int Page { get => Get<int>(1); private set => Set(value); }

   /// <summary>Number of users that match the applied search across every page.</summary>
   public int TotalRecords { get => Get<int>(); private set => Set(value); }

   /// <summary>Whether a search has completed successfully.</summary>
   public bool IsLoaded { get => Get<bool>(); private set => Set(value); }

   /// <summary>Whether more matching users exist after the current page.</summary>
   public bool HasMore => Page * PageSize < TotalRecords;

   /// <summary>Page position and the number of matching users.</summary>
   public string PageCaption {
      get {
         var pages = Math.Max(1, (TotalRecords + PageSize - 1) / PageSize);
         var users = TotalRecords == 1 ? "1 user" : TotalRecords.ToString("N0", Culture) + " users";
         return "Page " + Page.ToString(Culture) + " of " + pages.ToString(Culture) + " · " + users;
      }
   }

   /// <summary>Caption of the accept button, with the number of users it will return.</summary>
   public string ChooseCaption {
      get {
         var count = SelectedUsers.Length;
         return count switch { 0 => "Add users", 1 => "Add 1 user", _ => "Add " + count.ToString(Culture) + " users" };
      }
   }

   /// <summary>Whether an empty-results message should be shown.</summary>
   public bool IsEmpty => IsLoaded && Rows.Count == 0;

   /// <summary>Error displayed under the search toolbar.</summary>
   public string Status { get => Get<string>() ?? ""; private set => Set(value); }

   /// <summary>Whether a new search may start.</summary>
   public bool SearchCommandAllowed() => !_released && IsNotBusy && Loader is not null;

   /// <summary>Starts at page one with the text currently entered.</summary>
   public Task SearchCommand() => LoadPage(1, Search);

   /// <summary>Whether the preceding page can be loaded.</summary>
   public bool PreviousPageCommandAllowed() => SearchCommandAllowed() && IsLoaded && Page > 1;

   /// <summary>Loads the previous page of the applied search.</summary>
   public Task PreviousPageCommand() => PreviousPageCommandAllowed() ? LoadPage(Page - 1, _appliedSearch) : Task.CompletedTask;

   /// <summary>Whether another page is available.</summary>
   public bool NextPageCommandAllowed() => SearchCommandAllowed() && IsLoaded && HasMore;

   /// <summary>Loads the next page of the applied search.</summary>
   public Task NextPageCommand() => NextPageCommandAllowed() ? LoadPage(Page + 1, _appliedSearch) : Task.CompletedTask;

   /// <summary>Whether at least one selected user is allowed by the caller.</summary>
   public bool ChooseCommandAllowed() => SearchCommandAllowed() && SelectedUsers.Length > 0;

   /// <summary>Accepts the selected users.</summary>
   public void ChooseCommand() { if (ChooseCommandAllowed()) RequestClose?.Invoke(true); }

   /// <summary>Ignores any pending response after the dialog has closed.</summary>
   public void Release() { _released = true; UpdateState(); }

   private async Task LoadPage(int page, string search) {
      if (!SearchCommandAllowed() || Loader is not { } loader) return;
      try {
         IsBusy = InWaiting = true; WaiterText = "Searching users..."; Status = ""; UpdateState();
         var result = await loader(new UserListQuery {
            Page = page,
            PageSize = PageSize,
            Filter = new UserListFilter { Search = search },
            SortField = UserListSortField.Account
         });
         if (_released) return;

         Rows.Clear();
         foreach (var user in result.Rows) Rows.Add(new UserPickerRow(user, SelectionBlockReason?.Invoke(user), UpdateState));
         Page = page; TotalRecords = result.TotalRecords; _appliedSearch = search; IsLoaded = true;
      }
      catch (Exception ex) {
         if (!_released) Status = ex is ActionException ? ex.Message.Replace("Server Error: ", "") : "Could not search users. Try again.";
      }
      finally { if (!_released) { IsBusy = InWaiting = false; UpdateState(); } }
   }

   private void UpdateState() {
      NotifyChanged(nameof(SelectedUsers)); NotifyChanged(nameof(ChooseCaption)); NotifyChanged(nameof(HasMore));
      NotifyChanged(nameof(PageCaption)); NotifyChanged(nameof(IsEmpty));
      foreach (var command in Commands) command.RaiseCanExecuteChanged();
   }
}

/// <summary>A user row annotated with the caller's selection rule and whether it is selected.</summary>
public sealed class UserPickerRow : NotifyPropertyBase
{
   private readonly Action _onSelectionChanged;

   internal UserPickerRow(vi_User user, string? blockReason, Action onSelectionChanged) {
      User = user;
      BlockReason = blockReason;
      _onSelectionChanged = onSelectionChanged;
   }

   /// <summary>The user as read from the server.</summary>
   public vi_User User { get; }

   /// <summary>Null allows selection; otherwise the reason is shown beside the user.</summary>
   public string? BlockReason { get; }

   /// <summary>Whether the caller allows this user to be chosen.</summary>
   public bool CanChoose => BlockReason is null;

   /// <summary>Whether the row is selected in the list.</summary>
   public bool IsSelected {
      get => Get<bool>();
      set => Set(value, _ => _onSelectionChanged());
   }
}
