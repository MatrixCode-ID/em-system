using System.Reflection;
using System.Runtime.CompilerServices;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Wpf.Core;

namespace Em.Ui.Wpf.Controls.Tests;

/// <summary>
/// Stand-in for the push service of the manager screen. Every call is recorded; the answers are plain properties the
/// test sets, and a call can be held open with <see cref="Gate"/> to look at the busy state.
/// </summary>
public class PushManagerServiceProxy : DispatchProxy
{
   public List<(string Name, object?[] Args)> Calls { get; } = [];
   public PushStatusInfo Status { get; set; } = new() { StartedAtUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc) };
   public List<vi_PushDevice> DeviceRows { get; set; } = [];
   public PushSendReport SendReport { get; set; } = new() { MessageId = "M1" };
   public PushBroadcastQueued Queued { get; set; } = new() { MessageId = "B1", Users = 2, Devices = 3 };
   public PushHistoryPage History { get; set; } = new();
   public Exception? Fail { get; set; }
   public TaskCompletionSource? Gate { get; set; }

   public static (IPushNotificationServices Service, PushManagerServiceProxy Proxy) Create() {
      var service = Create<IPushNotificationServices, PushManagerServiceProxy>();
      return (service, (PushManagerServiceProxy)(object)service);
   }

   public int Count(string name) => Calls.Count(c => c.Name == name);

   public T Last<T>(string name) => (T)Calls.Last(c => c.Name == name).Args[0]!;

   protected override object? Invoke(MethodInfo? method, object?[]? args) {
      Calls.Add((method!.Name, args ?? []));
      return method.Name switch {
         nameof(IPushNotificationServices.GetMeta_PushStatus) => Answer(() => Status),
         nameof(IPushNotificationServices.PostGetMeta_PushCredentialSave) => Answer(() => Status),
         nameof(IPushNotificationServices.PostGetMeta_PushCredentialDelete) => Answer(() => Status),
         nameof(IPushNotificationServices.GetMeta_PushDevices) => Answer(() => new PushDevicePage { Items = DeviceRows, Total = DeviceRows.Count, AllDevices = DeviceRows.Count }),
         nameof(IPushNotificationServices.PostMeta_PushDeviceDelete) => Answer(),
         nameof(IPushNotificationServices.PostGetMeta_PushManagerSend) => Answer(() => SendReport),
         nameof(IPushNotificationServices.PostGetMeta_PushBroadcast) => Answer(() => Queued),
         nameof(IPushNotificationServices.GetMeta_PushQueue) => Answer(() => new PushQueueInfo { Capacity = 10000 }),
         nameof(IPushNotificationServices.GetMeta_PushHistory) => Answer(() => History),
         nameof(IPushNotificationServices.GetMeta_PushHistoryMessage) => Answer(() => new PushHistoryMessage()),
         nameof(IPushNotificationServices.PostGetMeta_PushHistoryClear) => Answer(() => 4),
         _ => throw new NotSupportedException(method.Name)
      };
   }

   private async Task<T> Answer<T>(Func<T> value) {
      if (Gate is { } gate) await gate.Task;
      if (Fail is { } fail) throw fail;
      return value();
   }

   private async Task Answer() {
      if (Gate is { } gate) await gate.Task;
      if (Fail is { } fail) throw fail;
   }
}

public sealed class PushNotificationManagerTests
{
   private static vi_PushDevice Device(string id, string account = "alice", string userId = "U1") => new() {
      cPushDeviceId = id, cUserId = userId, cvUserAccount = account, cvUserName = "Name of " + account, cPushDeviceName = "Pixel " + id,
      cPushDevicePlatform = "android", cPushDeviceAppId = "app", cvPushDeviceAddressTail = "abcd1234",
      cPushDeviceLastSeen = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), datestamp = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc)
   };

   private static async Task<(PushNotificationManagerVm Vm, PushManagerServiceProxy Proxy)> Loaded(bool configured = true, int devices = 2) {
      var (service, proxy) = PushManagerServiceProxy.Create();
      proxy.Status.Configured = configured;
      proxy.Status.ServiceEnabled = true;
      proxy.Status.ProjectId = configured ? "demo-project" : null;
      proxy.Status.Revision = configured ? 3 : 0;
      proxy.DeviceRows = [.. Enumerable.Range(1, devices).Select(i => Device("D" + i))];
      var vm = new PushNotificationManagerVm(service);
      await vm.ReloadAsync();
      return (vm, proxy);
   }

   [Fact]
   public async Task ReloadShowsTheStatusAndTheDevices() {
      var (vm, proxy) = await Loaded();
      Assert.True(vm.IsLoaded);
      Assert.True(vm.IsConfigured);
      Assert.Equal("CONFIGURED", vm.KeyChip.Text);
      Assert.Equal("SERVICE ON", vm.ServiceChip.Text);
      Assert.Equal("demo-project", vm.ProjectId);
      Assert.Equal(2, vm.Devices.Count);
      Assert.Equal(2, vm.AllDevices);
      Assert.Equal("abcd1234", vm.Devices[0].Device.cvPushDeviceAddressTail);
      Assert.Equal(1, proxy.Count(nameof(IPushNotificationServices.GetMeta_PushStatus)));
      Assert.Equal(1, proxy.Count(nameof(IPushNotificationServices.GetMeta_PushQueue)));
      Assert.Equal(1, proxy.Count(nameof(IPushNotificationServices.GetMeta_PushHistory)));

      var (empty, _) = await Loaded(configured: false, devices: 0);
      Assert.False(empty.IsConfigured);
      Assert.Equal("NOT CONFIGURED", empty.KeyChip.Text);
      Assert.Equal("No key stored: messages are skipped. Devices still register when users sign in.", empty.StatusLine);
      Assert.False(empty.RemoveKeyCommandAllowed());
   }

   [Fact]
   public async Task ErrorsFromTheServerAreShownOnTheStatusLine() {
      var (vm, proxy) = await Loaded();
      proxy.Fail = new ActionException("Server Error: The key was rejected by Google.", 400);
      vm.PickKeyFile = () => "{}";
      await vm.UploadKeyCommand();
      Assert.Equal("The key was rejected by Google.", vm.StatusLine);
      Assert.False(vm.IsBusy);
   }

   [Fact]
   public async Task KeyUploadAndRemovalSendTheRevisionAndApplyTheAnswer() {
      var (vm, proxy) = await Loaded(configured: false);
      vm.PickKeyFile = () => null;
      await vm.UploadKeyCommand();
      Assert.Equal(0, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushCredentialSave)));

      vm.PickKeyFile = () => "{\"type\":\"service_account\"}";
      proxy.Status = new PushStatusInfo { Configured = true, ProjectId = "demo-project", Revision = 1 };
      await vm.UploadKeyCommand();
      var upload = proxy.Last<PushCredentialUpload>(nameof(IPushNotificationServices.PostGetMeta_PushCredentialSave));
      Assert.Equal("{\"type\":\"service_account\"}", upload.Json);
      Assert.Equal(0, upload.ExpectedRevision);
      Assert.True(vm.IsConfigured);
      Assert.Equal("The key of project demo-project is stored and used at once.", vm.StatusLine);

      vm.ConfirmRemoveKey = () => false;
      await vm.RemoveKeyCommand();
      Assert.Equal(0, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushCredentialDelete)));
      vm.ConfirmRemoveKey = () => true;
      proxy.Status = new PushStatusInfo { Configured = false, Revision = 2 };
      await vm.RemoveKeyCommand();
      Assert.Equal(1L, proxy.Last<long>(nameof(IPushNotificationServices.PostGetMeta_PushCredentialDelete)));
      Assert.False(vm.IsConfigured);
   }

   [Fact]
   public async Task DeletingADeviceAsksFirstAndReloadsTheList() {
      var (vm, proxy) = await Loaded();
      Assert.False(vm.DeleteDeviceCommandAllowed(null));
      vm.SelectedDevice = vm.Devices[1];
      vm.ConfirmDeleteDevice = _ => false;
      await vm.DeleteDeviceCommand(null);
      Assert.Equal(0, proxy.Count(nameof(IPushNotificationServices.PostMeta_PushDeviceDelete)));

      PushDeviceRow? asked = null;
      vm.ConfirmDeleteDevice = row => {
         asked = row;
         return true;
      };
      await vm.DeleteDeviceCommand(vm.Devices[0]);
      Assert.Equal("D1", proxy.Last<string>(nameof(IPushNotificationServices.PostMeta_PushDeviceDelete)));
      Assert.Equal("D1", asked!.Id);
      Assert.Equal(2, proxy.Count(nameof(IPushNotificationServices.GetMeta_PushDevices)));
   }

   [Fact]
   public async Task SendToTheSelectedDevice() {
      var (vm, proxy) = await Loaded();
      Assert.False(vm.SendCommandAllowed());
      vm.SendTitle = " Hello ";
      vm.SendBody = " World ";
      Assert.False(vm.SendCommandAllowed());
      vm.SelectedDevice = vm.Devices[1];
      Assert.True(vm.SendCommandAllowed());
      proxy.SendReport = new PushSendReport {
         MessageId = "M1",
         Devices = [new PushSendDeviceResult { PushDeviceId = "D2", DeviceName = "Pixel D2", Account = "alice", TokenTail = "abcd1234", Result = PushDeviceResult.Sent }]
      };

      await vm.SendCommand();
      var request = proxy.Last<PushManagerSendRequest>(nameof(IPushNotificationServices.PostGetMeta_PushManagerSend));
      Assert.Equal(PushTargetKind.Device, request.Target);
      Assert.Equal("D2", request.PushDeviceId);
      Assert.Null(request.UserId);
      Assert.Equal("Hello", request.Title);
      Assert.Equal("World", request.Body);
      Assert.NotNull(vm.SendResultChip);
   }

   [Fact]
   public async Task SendToAUserReportsTheResultOfEveryDevice() {
      var (vm, proxy) = await Loaded();
      vm.SendTarget = PushSendTarget.User;
      Assert.True(vm.IsUserTarget);
      vm.SendTitle = "T";
      vm.SendBody = "B";
      Assert.False(vm.SendCommandAllowed());
      vm.SelectedUser = new PushUserOption("U9", "bob", "Bob");
      Assert.True(vm.SendCommandAllowed());
      proxy.SendReport = new PushSendReport {
         MessageId = "M2",
         Devices = [
            new PushSendDeviceResult { PushDeviceId = "A", DeviceName = "A", Account = "bob", TokenTail = "11111111", Result = PushDeviceResult.Sent },
            new PushSendDeviceResult { PushDeviceId = "B", DeviceName = "B", Account = "bob", TokenTail = "22222222", Result = PushDeviceResult.TokenRemoved }
         ]
      };

      await vm.SendCommand();
      var request = proxy.Last<PushManagerSendRequest>(nameof(IPushNotificationServices.PostGetMeta_PushManagerSend));
      Assert.Equal(PushTargetKind.User, request.Target);
      Assert.Equal("U9", request.UserId);
      Assert.Null(request.PushDeviceId);
      Assert.Equal("PARTLY SENT", vm.SendResultChip!.Text);
      Assert.Equal(2, vm.SendResults.Count);
      Assert.True(vm.HasSendResults);
      // A removed token reloads the device list.
      Assert.Equal(2, proxy.Count(nameof(IPushNotificationServices.GetMeta_PushDevices)));

      proxy.SendReport = new PushSendReport { MessageId = "M3", Note = "The user has no registered device." };
      await vm.SendCommand();
      Assert.Equal("NO DEVICES", vm.SendResultChip!.Text);
      Assert.StartsWith("The user has no registered device.", vm.SendNote);

      proxy.SendReport = new PushSendReport { MessageId = "M4", Skipped = true, Note = "Not sent: the push notification service is switched off." };
      await vm.SendCommand();
      Assert.Equal("SKIPPED", vm.SendResultChip!.Text);
   }

   [Fact]
   public async Task BroadcastAsksForConfirmationWithTheDeviceCountFirst() {
      var (vm, proxy) = await Loaded(devices: 3);
      vm.SendTarget = PushSendTarget.AllDevices;
      vm.SendTitle = "Everyone";
      vm.SendBody = "Hello all";
      Assert.True(vm.SendCommandAllowed());

      (int Devices, string Title, string Body)? asked = null;
      vm.ConfirmBroadcast = (devices, title, body) => {
         asked = (devices, title, body);
         return false;
      };
      await vm.SendCommand();
      Assert.Equal((3, "Everyone", "Hello all"), asked);
      Assert.Equal(0, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushBroadcast)));

      vm.ConfirmBroadcast = (_, _, _) => true;
      await vm.SendCommand();
      var request = proxy.Last<PushBroadcastRequest>(nameof(IPushNotificationServices.PostGetMeta_PushBroadcast));
      Assert.Equal("Everyone", request.Title);
      Assert.Equal("Hello all", request.Body);
      Assert.Equal("QUEUED", vm.SendResultChip!.Text);
      Assert.StartsWith("3 devices of 2 users queued", vm.SendNote);
      Assert.Equal(0, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushManagerSend)));

      var (none, _) = await Loaded(devices: 0);
      none.SendTarget = PushSendTarget.AllDevices;
      none.SendTitle = "T";
      none.SendBody = "B";
      Assert.False(none.SendCommandAllowed());
      Assert.Equal("No device is registered.", none.SendHelp);
   }

   [Fact]
   public async Task SendingIsOffWithoutAKey() {
      var (vm, _) = await Loaded(configured: false);
      vm.SelectedDevice = vm.Devices[0];
      vm.SendTitle = "T";
      vm.SendBody = "B";
      Assert.False(vm.SendCommandAllowed());
      Assert.Equal("Sending is off until a key is uploaded.", vm.SendHelp);
   }

   [Fact]
   public async Task ARunningCallMakesTheScreenBusyAndBlocksOtherCommands() {
      var (vm, proxy) = await Loaded();
      vm.SelectedDevice = vm.Devices[0];
      vm.SendTitle = "T";
      vm.SendBody = "B";
      proxy.Gate = new TaskCompletionSource();
      var sending = vm.SendCommand();
      Assert.True(vm.IsBusy);
      Assert.True(vm.InWaiting);
      Assert.Equal("Sending the message...", vm.WaiterText);
      Assert.False(vm.SendCommandAllowed());
      Assert.False(vm.RefreshCommandAllowed());
      Assert.False(vm.UploadKeyCommandAllowed());

      // A second call while busy does nothing.
      await vm.RefreshStatusCommand();
      Assert.Equal(1, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushManagerSend)));

      proxy.Gate.SetResult();
      await sending;
      Assert.False(vm.IsBusy);
      Assert.False(vm.InWaiting);
      Assert.True(vm.RefreshCommandAllowed());
   }

   [Fact]
   public async Task ClearHistoryAsksFirstAndReportsTheCount() {
      var (service, proxy) = PushManagerServiceProxy.Create();
      proxy.History = new PushHistoryPage {
         Total = 2, AllMessages = 2,
         Items = [new ta_PushMessage { cPushMessageId = "H1", cPushMessageTitle = "One", cPushMessageQueuedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc) }]
      };
      var vm = new PushNotificationManagerVm(service);
      await vm.ReloadAsync();
      Assert.True(vm.ClearHistoryCommandAllowed());

      string? message = null;
      vm.ConfirmClearHistory = text => {
         message = text;
         return false;
      };
      await vm.ClearHistoryCommand();
      Assert.StartsWith("Deletes all 2 messages recorded since", message);
      Assert.Equal(0, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushHistoryClear)));

      vm.ConfirmClearHistory = _ => true;
      await vm.ClearHistoryCommand();
      Assert.Equal(1, proxy.Count(nameof(IPushNotificationServices.PostGetMeta_PushHistoryClear)));
      Assert.Equal("Removed 4 messages from the history.", vm.StatusLine);
   }

   // Load XAML resources only: no window is shown, rendered or captured.
   [WpfFact]
   public void ManagerXamlLoadsWithoutRendering() {
      var app = (EmApp)RuntimeHelpers.GetUninitializedObject(typeof(EmApp));
      var view = new PushNotificationManager(app);
      Assert.IsType<PushNotificationManagerVm>(view.Vm);
      Assert.NotNull(view.Vm.ConfirmBroadcast);
      Assert.NotNull(view.Vm.ConfirmClearHistory);
      Assert.NotNull(view.Vm.PickKeyFile);
   }

   [WpfFact]
   public void BroadcastDialogXamlLoadsWithoutRendering() {
      var dialog = new PushBroadcastDialog("Goes to every device.", "Title", "Body", "Send to 3 devices");
      try {
         Assert.NotNull(dialog.Content);
      }
      finally {
         dialog.Close();
      }
   }

   [WpfFact]
   public void ClearHistoryDialogXamlLoadsWithoutRendering() {
      var dialog = new PushClearHistoryDialog("Deletes all 2 messages.");
      try {
         Assert.NotNull(dialog.Content);
      }
      finally {
         dialog.Close();
      }
   }
}
