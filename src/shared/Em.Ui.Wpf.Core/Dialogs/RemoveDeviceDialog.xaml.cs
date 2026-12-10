using Em.Ui.Wpf.Navigations;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Windows;
using FontAwesome6;

namespace Em.Ui.Wpf.Dialogs
{
   /// <summary>
   /// Asks whether to remove one device of a user: the user is signed out on it and its push notification token is
   /// removed. Closes with <c>true</c> when the user confirms.
   /// </summary>
   public partial class RemoveDeviceDialog : EmWindow
   {
      /// <summary>Creates the dialog for <paramref name="row"/>.</summary>
      /// <param name="row">The device to remove.</param>
      /// <param name="userName">Name of the user the device belongs to.</param>
      public RemoveDeviceDialog(UserDeviceRow row, string userName) {
         InitializeComponent();
         Vm.Load(row, userName);
         Vm.RequestClose += result => DialogResult = result;
      }

      /// <summary>The view model of the dialog.</summary>
      public RemoveDeviceDialogVm Vm => (RemoveDeviceDialogVm)DataContext;
   }

   /// <summary>View model of <see cref="RemoveDeviceDialog"/>.</summary>
   public sealed class RemoveDeviceDialogVm : MvvmModelBase
   {
      /// <summary>Creates the view model.</summary>
      public RemoveDeviceDialogVm() {
         RegisterCommand(nameof(ConfirmCommand), ConfirmCommand, ConfirmCommandAllowed);
      }

      /// <summary>Raised to close the dialog with its result.</summary>
      public event Action<bool>? RequestClose;

      /// <summary>The question, naming the device.</summary>
      public string Question { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>What removing the device does.</summary>
      public string Message { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Device name and operating system.</summary>
      public string DeviceTitle { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Active sessions and the push token tail.</summary>
      public string DeviceDetail { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Icon of the device's platform.</summary>
      public EFontAwesomeIcon Icon { get => Get(EFontAwesomeIcon.Solid_CircleQuestion); private set => Set(value); }

      /// <summary>Fills the texts from <paramref name="row"/>.</summary>
      /// <param name="row">The device to remove.</param>
      /// <param name="userName">Name of the user the device belongs to.</param>
      public void Load(UserDeviceRow row, string userName) {
         Question = $"Remove {row.Title}?";
         Message = row.HasPush
            ? $"{userName} is signed out on this device and has to sign in again. Its push notification token is removed, so it stops receiving notifications until the next sign in."
            : $"{userName} is signed out on this device and has to sign in again.";
         DeviceTitle = row.ConfirmTitle;
         DeviceDetail = row.ConfirmDetail;
         Icon = row.Icon;
      }

      /// <summary>Closes the dialog with the result <c>true</c>.</summary>
      public void ConfirmCommand() => RequestClose?.Invoke(true);

      /// <summary>The confirmation is always available.</summary>
      public bool ConfirmCommandAllowed() => true;
   }
}
