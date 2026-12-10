using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Controls.Grid.Menus;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Core;
using Microsoft.Win32;
using UserControl = System.Windows.Controls.UserControl;

namespace Em.Ui.Wpf.Controls
{
   /// <summary>
   /// The Push Notification Manager (<see cref="EmApp.PushNotificationNavigationName"/>): the service account key, the
   /// sender's counters, the registered devices, the send queue with its history, and sending a message to one device,
   /// one user or every device. It needs the <c>Push Notification Manager Access</c> claim and is registered by
   /// <c>UseDocuments()</c>.
   /// </summary>
   public partial class PushNotificationManager : UserControl, INavigationBody
   {
      private const long MaxKeyFileBytes = 64 * 1024;
      private readonly DispatcherTimer _poll;

      /// <summary>Creates the manager.</summary>
      /// <param name="app">The application whose services the manager calls.</param>
      public PushNotificationManager(EmApp app) {
         InitializeComponent();
         Vm.Attach(app);
         serviceToggle.Attach(app, "Push");
         serviceToggle.StateChanged += OnServiceStateChanged;

         Vm.PickKeyFile = PickKeyFile;
         Vm.ConfirmRemoveKey = () => DialogOwner().ShowMboxDecideWarning(
            "Remove the stored service account key? Devices still register, but every message is skipped until a key is uploaded again.",
            "Remove key") == MessageBoxResult.Yes;
         Vm.ConfirmDeleteDevice = row => DialogOwner().ShowMboxDecideWarning(
            $"Delete {row.Caption}? The device registers again the next time its user signs in on it.", "Delete device") == MessageBoxResult.Yes;
         Vm.ConfirmClearHistory = message => new PushClearHistoryDialog(message) { Owner = DialogOwner() }.ShowDialog() == true;
         Vm.ConfirmBroadcast = (devices, title, body) => new PushBroadcastDialog(
            $"The message goes to every registered device: {PushFormat.Plural(devices, "device", "devices")}. It is queued and sent in the background; the Status card shows the progress and the result.",
            title, body, $"Send to {PushFormat.Plural(devices, "device", "devices")}") { Owner = DialogOwner() }.ShowDialog() == true;

         // Times are sorted by a sortable key and shown in the screen's format.
         deviceGrid.CellPresentations.Add(new GridCellPresentation { ColumnKey = "LastSeen", DisplayText = cell => (cell.Item as PushDeviceRow)?.LastSeenText });
         deviceGrid.CellPresentations.Add(new GridCellPresentation { ColumnKey = "Registered", DisplayText = cell => (cell.Item as PushDeviceRow)?.RegisteredText });
         historyGrid.CellPresentations.Add(new GridCellPresentation { ColumnKey = "Queued", DisplayText = cell => (cell.Item as PushHistoryRow)?.QueuedText });
         historyGrid.CellPresentations.Add(new GridCellPresentation { ColumnKey = "Status", Foreground = cell => StatusBrush((cell.Item as PushHistoryRow)?.Chip.Tone) });

         // Menu entries are plain records, so their commands are set here.
         deviceGrid.MenuDefinitions.Add(new GridMenuDefinition {
            Region = MenuRegion.RowCell, Mode = GridMenuMode.Append,
            Items = { new GridCommandItem { Label = "Delete device", Icon = "Trash", Command = Vm.Commands[nameof(Vm.DeleteDeviceCommand)] } }
         });

         _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
         _poll.Tick += OnPollTick;
      }

      /// <summary>The view model of this screen.</summary>
      public PushNotificationManagerVm Vm => (PushNotificationManagerVm)DataContext;

      /// <inheritdoc />
      public async Task OnNavigatingIn(INavigation sender, NavigatingEventArgs args) {
         _poll.Start();
         if (!Vm.IsLoaded) await Vm.ReloadAsync();
      }

      /// <inheritdoc />
      public Task OnNavigatingAway(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;

      /// <inheritdoc />
      public Task OnReloadRequested(INavigation sender, NavigationEventArgs args) => Vm.ReloadAsync();

      /// <inheritdoc />
      public Task OnRelease(INavigation sender) {
         _poll.Stop();
         _poll.Tick -= OnPollTick;
         serviceToggle.StateChanged -= OnServiceStateChanged;
         Vm.Release();
         return Task.CompletedTask;
      }

      private Window DialogOwner() => Window.GetWindow(this) ?? Vm.DialogOwner ?? Application.Current.MainWindow!;

      private string? PickKeyFile() {
         var dialog = new OpenFileDialog {
            Title = "Upload the service account key",
            Filter = "Service account key (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true
         };
         if (dialog.ShowDialog(DialogOwner()) != true) return null;
         if (new FileInfo(dialog.FileName).Length > MaxKeyFileBytes) {
            DialogOwner().ShowMboxError("This file is too large to be a service account key.", "Upload key");
            return null;
         }
         return File.ReadAllText(dialog.FileName);
      }

      private Brush? StatusBrush(PushTone? tone) => tone switch {
         PushTone.Success => TryFindResource("successBrush") as Brush,
         PushTone.Info => TryFindResource("infoBrush") as Brush,
         PushTone.Warning => TryFindResource("warningBrush") as Brush,
         PushTone.Danger => TryFindResource("dangerBrush") as Brush,
         _ => null
      };

      private async void OnServiceStateChanged(object? sender, EventArgs args) => await Vm.RefreshSilentlyAsync(history: false);

      // The queue changes on its own; while the Queue tab is in view it is read again every few seconds.
      private async void OnPollTick(object? sender, EventArgs args) {
         if (IsVisible && Vm.IsQueueTab) await Vm.RefreshSilentlyAsync(history: true);
      }
   }
}
