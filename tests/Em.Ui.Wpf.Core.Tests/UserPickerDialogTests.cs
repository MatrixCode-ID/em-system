using Em.Api.Core.Models;
using Em.Ui.Wpf.Dialogs;

namespace Em.Ui.Wpf.Core.Tests;

public class UserPickerDialogTests
{
   private static vi_User NewUser(string id, string account) =>
      new() { cUserId = id, cUserAccount = account, cContactFullName = account + " name" };

   [Fact]
   public async Task SearchPagesOnServerKeepsAppliedSearchAndReturnsOnlyAllowedSelection() {
      var requests = new List<(string? Search, int Page, int PageSize)>();
      var vm = new UserPickerDialogVm {
         Search = "an",
         SelectionBlockReason = user => user.cUserId == "member" ? "Already a member" : null,
         Loader = query => {
            requests.Add((query.Filter.Search, query.Page, query.PageSize));
            return Task.FromResult(new UserListPage {
               TotalRecords = UserPickerDialogVm.PageSize + 1,
               Rows = [NewUser("a", "anna"), NewUser("member", "andi"), NewUser("c", "anton")]
            });
         }
      };

      await vm.SearchCommand();
      Assert.Equal(("an", 1, UserPickerDialogVm.PageSize), requests[^1]);
      Assert.True(vm.NextPageCommandAllowed()); Assert.False(vm.PreviousPageCommandAllowed());
      Assert.False(vm.ChooseCommandAllowed()); Assert.Equal("Add users", vm.ChooseCaption);
      Assert.False(vm.Rows[1].CanChoose); Assert.Equal("Already a member", vm.Rows[1].BlockReason);

      // A blocked row never reaches the caller, even when the list reports it as selected.
      vm.Rows[1].IsSelected = true;
      Assert.False(vm.ChooseCommandAllowed());

      vm.Rows[0].IsSelected = true; vm.Rows[2].IsSelected = true;
      Assert.Equal(["a", "c"], vm.SelectedUsers.Select(u => u.cUserId));
      Assert.Equal("Add 2 users", vm.ChooseCaption);

      var accepted = false; vm.RequestClose += result => accepted = result;
      vm.ChooseCommand(); Assert.True(accepted);

      // Paging keeps the search that was applied, not the text typed afterwards.
      vm.Search = "unsent"; await vm.NextPageCommand();
      Assert.Equal(("an", 2, UserPickerDialogVm.PageSize), requests[^1]);
      Assert.False(vm.NextPageCommandAllowed()); Assert.True(vm.PreviousPageCommandAllowed());
      Assert.Empty(vm.SelectedUsers);
      Assert.Equal("Page 2 of 2 · 51 users", vm.PageCaption);
   }

   [Fact]
   public async Task FailedSearchShowsStatusAndKeepsDialogUsable() {
      var fail = true;
      var vm = new UserPickerDialogVm {
         Loader = _ => fail ? Task.FromException<UserListPage>(new InvalidOperationException("boom")) : Task.FromResult(new UserListPage())
      };

      await vm.SearchCommand();
      Assert.Equal("Could not search users. Try again.", vm.Status); Assert.False(vm.IsLoaded);
      Assert.True(vm.SearchCommandAllowed());

      fail = false; await vm.SearchCommand();
      Assert.Equal("", vm.Status); Assert.True(vm.IsEmpty);
   }

   [Fact]
   public async Task IgnoresLateResultAfterClosing() {
      var pending = new TaskCompletionSource<UserListPage>();
      var vm = new UserPickerDialogVm { Loader = _ => pending.Task };
      var load = vm.SearchCommand(); Assert.False(vm.SearchCommandAllowed()); vm.Release();
      pending.SetResult(new() { TotalRecords = 1, Rows = [NewUser("late", "late")] }); await load;
      Assert.Empty(vm.Rows); Assert.False(vm.ChooseCommandAllowed());
   }

   [WpfFact]
   public void DialogXamlLoadsWithoutRendering() {
      var dialog = new UserPickerDialog();
      var list = Assert.IsType<System.Windows.Controls.ListBox>(dialog.FindName("userResults"));
      Assert.Equal(System.Windows.Controls.SelectionMode.Extended, list.SelectionMode);
      Assert.NotNull(list.ItemTemplate.LoadContent());
      Assert.False(dialog.Vm.ChooseCommandAllowed());
   }
}
