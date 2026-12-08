using System.Windows;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Core
{
   // What the account menu of both layouts does for the signed-in account itself: changing its own
   // password and opening its own profile. Kept here so the two layouts cannot drift apart.
   public partial class EmApp
   {
      /// <summary>
      /// The sentence the login screen shows after the signed-in account changed its own password and its
      /// session was ended for it.
      /// </summary>
      public const string PasswordChangedSignInMessage =
         "Your password has been changed. Sign in again with the new password.";

      /// <summary>
      /// Whether the signed-in account has a password it can change itself. The debugger account has none: it
      /// is vouched for by the debug token, not by a password.
      /// </summary>
      public bool CanChangeOwnPassword =>
         ActiveUser is { } user && user.cUserId != Defaults.DebuggerUserId;

      /// <summary>
      /// Whether the signed-in account has a stored profile to open. The debugger and the built-in
      /// administrator have no user record, so there is nothing to show for them.
      /// </summary>
      public bool CanOpenCurrentUserProfile =>
         ActiveUser is { } user && user.cUserId is not (Defaults.DebuggerUserId or Defaults.AdminUserId);

      /// <summary>
      /// Shows the change password dialog of the signed-in account. Changing a password ends every session
      /// of the account on the server, so after a change this session is ended as well and the login screen
      /// asks for the new password; a debug connection has no session and simply carries on.
      /// </summary>
      /// <param name="owner">The window the dialog is centered on; the main window when <c>null</c>.</param>
      /// <returns><c>true</c> when the password was changed.</returns>
      public async Task<bool> ShowChangePasswordDialogAsync(Window? owner = null) {
         if (!CanChangeOwnPassword) return false;

         var dialog = new ChangePasswordDialog(this) { Owner = owner ?? MainWindow };
         if (dialog.ShowDialog() != true) return false;

         if (!await EndSessionAfterOwnPasswordChangeAsync())
            (owner ?? MainWindow).ShowMboxInfo("Your password has been changed.", "Change Password");

         return true;
      }

      /// <summary>
      /// Ends this session after the signed-in account changed its own password, so the login screen asks
      /// for the new one. The server already ended the session together with every other session of the
      /// account, so it is not told again. A debug connection has no session and is left as it is.
      /// </summary>
      /// <returns><c>true</c> when a session was ended; <c>false</c> when there was none.</returns>
      internal async Task<bool> EndSessionAfterOwnPasswordChangeAsync() {
         if (_sessionClient is not { HasSession: true }) return false;

         await EndSessionAsync(notifyServer: false, PasswordChangedSignInMessage);
         return true;
      }

      /// <summary>
      /// Opens the profile of the signed-in account in the user editor, under the title
      /// "Current User Profile". The record is read again from the server rather than taken from
      /// <see cref="ActiveUser"/>, so an edit that is abandoned never leaks into the identity the client
      /// checks its permissions against.
      /// </summary>
      /// <returns><c>true</c> when the profile screen was opened.</returns>
      public async Task<bool> OpenCurrentUserProfileAsync() {
         if (!CanOpenCurrentUserProfile) return false;

         var user = await User.GetUser_ByIdAsync(this, ActiveUser!.cUserId);
         return await NavigateTo(CurrentUserProfileNavigationName, UserEditorNavigationPayload.CreateProfile(user));
      }
   }
}
