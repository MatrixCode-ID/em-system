using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Windows;

namespace Em.Ui.Wpf.Dialogs
{
   /// <summary>
   /// The dialog in which the signed-in account changes its own password: the current password, the new
   /// one and its repetition. The current password is always asked for, so an unlocked screen left behind
   /// cannot be turned into a takeover of the account. <c>ShowDialog()</c> returns <c>true</c> once the
   /// server accepted the change; the usual way to show it is
   /// <see cref="EmApp.ShowChangePasswordDialogAsync"/>, which also ends the session afterwards.
   /// </summary>
   public partial class ChangePasswordDialog : EmWindow
   {
      /// <summary>Creates the dialog for the account signed in to <paramref name="app"/>.</summary>
      /// <param name="app">The application whose signed-in account changes its password.</param>
      public ChangePasswordDialog(EmApp app) {
         InitializeComponent();
         Vm.MainWindow = this;
         Vm.EmApp = app;

         var user = app.ActiveUser;
         var services = app.ServiceProvider.GetRequiredService<ICredentialServices>();
         // The built-in administrator has no user record, so its password lives behind its own action.
         Vm.Configure(
            app.PasswordPolicy,
            user?.cUserId == Defaults.AdminUserId
               ? services.PostMeta_ChangeAdminPassword
               : services.PostMeta_ChangeMyPassword,
            user is null ? string.Empty : $"Signed in as {user.cUserAccount}");
         Vm.RequestClose += result => DialogResult = result;
      }

      /// <summary>The view model of this dialog.</summary>
      public ChangePasswordDialogVm Vm => (ChangePasswordDialogVm)DataContext;

      // A PasswordBox keeps its value out of the property system, so there is nothing to bind; each
      // handler only hands the typed value to the view model.
      private void CurrentPasswordBox_PasswordChanged(object sender, RoutedEventArgs e) =>
         Vm.CurrentPassword = ((PasswordBox)sender).Password;

      private void NewPasswordBox_PasswordChanged(object sender, RoutedEventArgs e) =>
         Vm.NewPassword = ((PasswordBox)sender).Password;

      private void RepeatPasswordBox_PasswordChanged(object sender, RoutedEventArgs e) =>
         Vm.RepeatPassword = ((PasswordBox)sender).Password;
   }

   /// <summary>One password rule as the dialog lists it: its sentence, and whether it is met.</summary>
   public sealed class ChangePasswordRuleVm : NotifyPropertyBase
   {
      private readonly Func<string, bool> _isMetBy;

      internal ChangePasswordRuleVm(string caption, Func<string, bool> isMetBy) {
         Caption = caption;
         _isMetBy = isMetBy;
      }

      /// <summary>The sentence of the rule, e.g. "At least 8 characters".</summary>
      public string Caption { get; }

      /// <summary>Whether the password being typed already meets this rule.</summary>
      public bool IsMet {
         get => Get<bool>();
         private set => Set(value);
      }

      internal void Check(string password) => IsMet = _isMetBy(password);
   }

   /// <summary>View model of <see cref="ChangePasswordDialog"/>.</summary>
   public class ChangePasswordDialogVm : MvvmModelBase
   {
      private PasswordPolicy _policy = new();
      private Func<string, string, Task>? _change;

      /// <summary>Creates the view model and registers its commands.</summary>
      public ChangePasswordDialogVm() {
         RegisterCommand(nameof(ChangeCommand), ChangeCommand, ChangeCommandAllowed);
         RegisterCommand(nameof(ForgotPasswordCommand), ForgotPasswordCommand, ForgotPasswordCommandAllowed);
      }

      /// <summary>Raised when the dialog is about to close; <c>true</c> when the password was changed.</summary>
      public event Action<bool>? RequestClose;

      /// <summary>
      /// Hands the view model what it works with: the rules a new password has to meet, and the call that
      /// sends the change.
      /// </summary>
      /// <param name="policy">The password rules in force.</param>
      /// <param name="change">Sends the current and the new password to the server; throws when refused.</param>
      /// <param name="accountCaption">The line under the title naming the account.</param>
      public void Configure(PasswordPolicy policy, Func<string, string, Task> change, string accountCaption) {
         _policy = policy;
         _change = change;
         AccountCaption = accountCaption;

         Rules.Clear();
         if (policy.IsMinLengthShown)
            Rules.Add(new ChangePasswordRuleVm($"At least {policy.MinLength} characters", policy.HasMinLength));
         if (policy.IsMixedCaseShown)
            Rules.Add(new ChangePasswordRuleVm("Upper and lower case letters", PasswordPolicy.HasMixedCase));
         if (policy.IsDigitShown)
            Rules.Add(new ChangePasswordRuleVm("At least one number", PasswordPolicy.HasDigit));
         if (policy.IsSymbolShown)
            Rules.Add(new ChangePasswordRuleVm("At least one symbol", PasswordPolicy.HasSymbol));

         Refresh();
      }

      /// <summary>The rules in force, each showing whether the new password meets it.</summary>
      public ObservableCollection<ChangePasswordRuleVm> Rules { get; } = [];

      /// <summary>The line under the title naming the account whose password is changed.</summary>
      public string AccountCaption {
         get => Get(string.Empty);
         private set => Set(value);
      }

      /// <summary>The password that applies now.</summary>
      public string CurrentPassword {
         get => Get(string.Empty);
         set => Set(value, _ => Refresh());
      }

      /// <summary>The new password.</summary>
      public string NewPassword {
         get => Get(string.Empty);
         set => Set(value, _ => Refresh());
      }

      /// <summary>The repetition of the new password.</summary>
      public string RepeatPassword {
         get => Get(string.Empty);
         set => Set(value, _ => Refresh());
      }

      /// <summary>
      /// What is wrong, or empty: a repetition that differs, a new password equal to the current one, or the
      /// server's refusal of the last attempt.
      /// </summary>
      public string Error {
         get => Get(string.Empty);
         private set => Set(value, _ => NotifyChanged(nameof(HasError)));
      }

      /// <summary>Whether <see cref="Error"/> has something to say.</summary>
      public bool HasError => Error.Length > 0;

      /// <summary>Caption of the confirm button.</summary>
      public string ChangeCaption => IsBusy ? "Changing..." : "Change Password";

      /// <summary>
      /// Sends the change. Closes the dialog with <c>true</c> when the server accepts it; a refusal - a wrong
      /// current password above all - stays in the dialog as <see cref="Error"/>. Never throws.
      /// </summary>
      public async Task ChangeCommand() {
         if (_change is null) return;

         try {
            IsBusy = true;
            RaiseChanged();
            await _change(CurrentPassword, NewPassword);
         }
         catch (Exception x) {
            Error = x.Message;
            return;
         }
         finally {
            IsBusy = false;
            RaiseChanged();
         }

         RequestClose?.Invoke(true);
      }

      /// <summary>
      /// May run when all three boxes are filled in, the repetition matches, the new password differs from
      /// the current one and meets every required rule.
      /// </summary>
      public bool ChangeCommandAllowed() =>
         IsNotBusy
         && _change is not null
         && CurrentPassword.Length > 0
         && NewPassword.Length > 0
         && NewPassword == RepeatPassword
         && NewPassword != CurrentPassword
         && _policy.IsSatisfiedBy(NewPassword);

      /// <summary>Starts password recovery. Recovery does not exist yet, so this does nothing.</summary>
      public void ForgotPasswordCommand() {
      }

      /// <summary>
      /// Always closed for now: there is no password recovery to start. The button stays in the dialog so its
      /// place is settled when recovery follows.
      /// </summary>
      public bool ForgotPasswordCommandAllowed() => false;

      // Typing takes back the server's last refusal: it was about a value that is no longer on screen.
      private void Refresh() {
         foreach (var rule in Rules) rule.Check(NewPassword);

         Error = RepeatPassword.Length > 0 && RepeatPassword != NewPassword
            ? "The passwords do not match."
            : NewPassword.Length > 0 && NewPassword == CurrentPassword
               ? "The new password has to differ from the current one."
               : string.Empty;

         RaiseChanged();
      }

      private void RaiseChanged() {
         NotifyChanged(nameof(ChangeCaption));
         Commands[nameof(ChangeCommand)]?.RaiseCanExecuteChanged();
      }
   }
}
