using System.Windows;
using Em.Ui.Wpf.Windows;

namespace Em.Ui.Wpf.Controls
{
   /// <summary>
   /// Asks whether to queue a message for every registered device, naming the number of devices and previewing the
   /// message. Closes with <c>true</c> when the user confirms.
   /// </summary>
   public partial class PushBroadcastDialog : EmWindow
   {
      /// <summary>Creates the dialog.</summary>
      /// <param name="message">Who receives the message.</param>
      /// <param name="title">Title of the message.</param>
      /// <param name="body">Body of the message.</param>
      /// <param name="confirmCaption">Caption of the confirm button, with the number of devices.</param>
      public PushBroadcastDialog(string message, string title, string body, string confirmCaption) {
         InitializeComponent();
         Vm.Message = message;
         Vm.PreviewTitle = title;
         Vm.PreviewBody = body;
         Vm.ConfirmCaption = confirmCaption;
         Vm.RequestClose += result => DialogResult = result;
      }

      /// <summary>The view model of the dialog.</summary>
      public PushConfirmDialogVm Vm => (PushConfirmDialogVm)DataContext;
   }
}
