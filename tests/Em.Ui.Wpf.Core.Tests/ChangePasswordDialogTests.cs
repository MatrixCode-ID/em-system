using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Core.Tests
{
   public sealed class ChangePasswordDialogTests
   {
      private const string Current = "Old-Passw0rd";
      private const string Fresh = "New-Passw0rd!";

      private static ChangePasswordDialogVm NewVm(Func<string, string, Task> change) {
         var vm = new ChangePasswordDialogVm();
         vm.Configure(new PasswordPolicy(), change, "Signed in as someone");
         return vm;
      }

      private static void Fill(ChangePasswordDialogVm vm, string current, string fresh, string repeat) {
         vm.CurrentPassword = current;
         vm.NewPassword = fresh;
         vm.RepeatPassword = repeat;
      }

      [Fact]
      public void ChangeNeedsCurrentPasswordAndMatchingRepeat() {
         var vm = NewVm((_, _) => Task.CompletedTask);

         Fill(vm, "", Fresh, Fresh);
         Assert.False(vm.ChangeCommandAllowed());

         Fill(vm, Current, Fresh, Fresh + "x");
         Assert.False(vm.ChangeCommandAllowed());
         Assert.True(vm.HasError);

         Fill(vm, Current, Fresh, Fresh);
         Assert.True(vm.ChangeCommandAllowed());
         Assert.False(vm.HasError);
      }

      [Fact]
      public void NewPasswordMustDifferFromCurrent() {
         var vm = NewVm((_, _) => Task.CompletedTask);

         Fill(vm, Fresh, Fresh, Fresh);

         Assert.False(vm.ChangeCommandAllowed());
         Assert.True(vm.HasError);
      }

      [Fact]
      public void ForgotPasswordIsNotAvailableYet() {
         var vm = NewVm((_, _) => Task.CompletedTask);

         Assert.False(vm.ForgotPasswordCommandAllowed());
         Assert.False(vm.Commands[nameof(ChangePasswordDialogVm.ForgotPasswordCommand)]!.CanExecute(null));
      }

      [Fact]
      public async Task AcceptedChangeClosesWithTrueAndSendsBothPasswords() {
         (string Old, string New)? sent = null;
         var vm = NewVm((oldPassword, newPassword) => {
            sent = (oldPassword, newPassword);
            return Task.CompletedTask;
         });
         bool? closed = null;
         vm.RequestClose += result => closed = result;
         Fill(vm, Current, Fresh, Fresh);

         await vm.ChangeCommand();

         Assert.Equal((Current, Fresh), sent);
         Assert.True(closed);
      }

      [Fact]
      public async Task RefusedChangeStaysOpenAndShowsTheReason() {
         var vm = NewVm((_, _) => throw new ActionException("The current password is not correct.", 400));
         bool? closed = null;
         vm.RequestClose += result => closed = result;
         Fill(vm, Current, Fresh, Fresh);

         await vm.ChangeCommand();

         Assert.Null(closed);
         Assert.Equal("The current password is not correct.", vm.Error);
         Assert.False(vm.IsBusy);

         // Typing again takes the refusal back.
         vm.CurrentPassword = Current + "1";
         Assert.False(vm.HasError);
      }

      [Fact]
      public void ProfilePayloadCarriesTheProfileTitle() {
         var user = User.Build(new StubApp(), new vi_User { cUserId = "U1", cUserAccount = "someone" });

         var profile = UserEditorNavigationPayload.CreateProfile(user);
         var edit = UserEditorNavigationPayload.Create(user);

         Assert.True(profile.IsCurrentUserProfile);
         Assert.Equal("Current User Profile", profile.Title);
         Assert.False(edit.IsCurrentUserProfile);
         Assert.Equal("Edit User: someone", edit.Title);
      }

      private sealed class StubApp : IEmApp, IServiceProvider
      {
         public IServiceProvider ServiceProvider => this;
         public object? GetService(Type serviceType) => null;
         public Task<DateTime> GetDateStampAsync() => Task.FromResult(new DateTime(2026, 12, 9));
      }
   }
}
