# User picker

The WPF `Em.Ui.Wpf.Dialogs.UserPickerDialog` searches user accounts on the server and returns one or
more of them to the caller. Role Manager uses it for **Assign user** on the Members tab.

## Service

The dialog reads `ICredentialServices.PostGetMeta_UserListPage`, the same action the User Manager list
uses. It needs authentication only, and no extra setup or schema migration. Deleted accounts are not
listed. The dialog only returns the chosen users: the caller's own save operation still enforces its
permissions and rules.

## WPF usage

```csharp
var dialog = new UserPickerDialog(app, user => taken.Contains(user.cUserId) ? "Already a member" : null) {
   Owner = owner,
   Title = "Assign users"
};
if (dialog.ShowDialog() == true) {
   foreach (var user in dialog.Vm.SelectedUsers) {
      // Use user.cUserId in the caller's operation.
   }
}
```

The constructor starts the first search. Search or Enter applies the entered text (account, full name or
email) and returns to page one; Previous/Next keep the applied text. A page holds up to 50 users, sorted
by account, and the footer shows the page position and the number of matching users.

Several users can be selected with Ctrl or Shift. The accept button shows how many users it returns;
double-click accepts the current selection. The selection covers the current page only: changing the page
or searching again clears it. Cancel leaves the caller unchanged. The view model ignores responses that
arrive after the dialog closes.

`selectionBlockReason` is optional. Return null to allow a user, or an English reason to show beside the
user and prevent its selection. The callback runs on the current page and does not filter server results.

MAUI has the same service proxy but no picker screen.

## Role Manager

**Assign user** on the Members tab opens the picker for a saved role. Accounts that are already members
are shown as unavailable. Chosen accounts are added to the member list as pending changes, without a
start or end date, and are written by **Save changes** together with the other changes of the role.
**Discard** removes them again. A member that was removed and is picked again before saving keeps its
stored period.
