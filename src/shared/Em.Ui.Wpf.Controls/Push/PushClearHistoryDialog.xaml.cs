using System.Windows;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Windows;

namespace Em.Ui.Wpf.Controls
{
   /// <summary>
   /// Asks whether to delete the whole push history, naming how many messages go. Closes with <c>true</c> when the user
   /// confirms.
   /// </summary>
   public partial class PushClearHistoryDialog : EmWindow
   {
      /// <summary>Creates the dialog.</summary>
      /// <param name="message">What is deleted, with the number of messages.</param>
      public PushClearHistoryDialog(string message) {
         InitializeComponent();
         Vm.Message = message;
         Vm.RequestClose += result => DialogResult = result;
      }

      /// <summary>The view model of the dialog.</summary>
      public PushConfirmDialogVm Vm => (PushConfirmDialogVm)DataContext;
   }


   /// <summary>View model shared by the confirmation dialogs of the Push Notification Manager.</summary>
   public sealed class PushConfirmDialogVm : MvvmModelBase
   {
      /// <summary>Creates the view model.</summary>
      public PushConfirmDialogVm() {
         RegisterCommand(nameof(ConfirmCommand), ConfirmCommand, ConfirmCommandAllowed);
      }

      /// <summary>Raised to close the dialog with its result.</summary>
      public event Action<bool>? RequestClose;

      /// <summary>What the confirmation does.</summary>
      public string Message { get => Get<string>() ?? ""; set => Set(value); }

      /// <summary>Title of the previewed message.</summary>
      public string PreviewTitle { get => Get<string>() ?? ""; set => Set(value); }

      /// <summary>Body of the previewed message.</summary>
      public string PreviewBody { get => Get<string>() ?? ""; set => Set(value); }

      /// <summary>Caption of the confirm button.</summary>
      public string ConfirmCaption { get => Get<string>() ?? "Confirm"; set => Set(value); }

      /// <summary>Closes the dialog with the result <c>true</c>.</summary>
      public void ConfirmCommand() => RequestClose?.Invoke(true);

      /// <summary>The confirmation is always available.</summary>
      public bool ConfirmCommandAllowed() => true;
   }
}
