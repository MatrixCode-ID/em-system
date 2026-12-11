using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Navigations;

namespace Em.Ui.Wpf.Core.Tests;

/// <summary>Stand-in for the credential service: only the two device actions answer, every call is recorded.</summary>
public class DeviceCredentialProxy : DispatchProxy
{
   public List<string> Lists { get; } = [];
   public List<UserDeviceRevoke> Revokes { get; } = [];
   public Func<string, Task<UserDeviceInfo[]>> List { get; set; } = _ => Task.FromResult(Array.Empty<UserDeviceInfo>());
   public Func<UserDeviceRevoke, Task> Revoke { get; set; } = _ => Task.CompletedTask;

   public static (ICredentialServices Service, DeviceCredentialProxy Proxy) Create() {
      var service = Create<ICredentialServices, DeviceCredentialProxy>();
      return (service, (DeviceCredentialProxy)(object)service);
   }

   protected override object? Invoke(MethodInfo? method, object?[]? args) {
      switch (method!.Name) {
         case nameof(ICredentialServices.GetMeta_UserDevices):
            Lists.Add((string)args![0]!);
            return List((string)args[0]!);
         case nameof(ICredentialServices.PostMeta_UserDeviceRevoke):
            Revokes.Add((UserDeviceRevoke)args![0]!);
            return Revoke((UserDeviceRevoke)args[0]!);
         default:
            throw new NotSupportedException(method.Name);
      }
   }
}

public sealed class UserDevicesTests
{
   private const string UserId = "01JUSER0000000000000000000";

   private static UserDeviceInfo Phone(string install = "01JPHONE000000000000000000") => new() {
      InstallId = install, DeviceName = "Pixel 8", Platform = ClientIdentity.AndroidPlatform, OsVersion = "14", AppId = "app.test",
      AppVersion = "1.0.0", IpAddress = "10.0.0.5", LastActive = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
      Sessions = [new UserDeviceSession { SessionId = "S1", CreatedAt = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc), ExpiresAt = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc) }],
      Push = new UserDevicePush { Id = "P1", TokenTail = "abcd1234", LastSeen = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc) }
   };

   private static UserDeviceInfo Legacy() => new() {
      Sessions = [new UserDeviceSession { SessionId = "S-OLD", CreatedAt = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc), ExpiresAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc) }]
   };

   private static (UserDevicesVm Vm, DeviceCredentialProxy Proxy) NewVm() {
      var (service, proxy) = DeviceCredentialProxy.Create();
      return (new UserDevicesVm(service) { ConfirmRemove = (_, _) => true }, proxy);
   }

   [Fact]
   public async Task DevicesLoadWhenTheTabIsShownAndOnlyForAUser() {
      var (vm, proxy) = NewVm();
      proxy.List = _ => Task.FromResult(new[] { Phone(), Legacy() });
      vm.IsActive = true;
      Assert.Empty(proxy.Lists);
      Assert.False(vm.Commands[nameof(UserDevicesVm.RefreshCommand)]!.CanExecute(null));

      vm.Reset(UserId, "Alice");
      await vm.RefreshCommand();
      Assert.Equal(UserId, proxy.Lists[0]);
      Assert.Equal(2, vm.Items.Count);
      Assert.False(vm.IsEmpty);
      Assert.Null(vm.Message);

      var phone = vm.Items[0];
      Assert.Equal("Pixel 8", phone.Title);
      Assert.Equal("Android 14", phone.OsText);
      Assert.True(phone.HasPush);
      Assert.Equal("PUSH", phone.PushCaption);
      Assert.Equal("1 SESSION", phone.SessionCaption);
      Assert.Equal("Pixel 8 · Android 14", phone.ConfirmTitle);
      Assert.Equal("1 active session · push token ...abcd1234", phone.ConfirmDetail);
      var legacy = vm.Items[1];
      Assert.True(legacy.IsUnknown);
      Assert.Equal("Unknown device", legacy.Title);
      Assert.Equal("NO PUSH", legacy.PushCaption);

      var windows = new UserDeviceRow(new UserDeviceInfo { Platform = ClientIdentity.WindowsPlatform, DeviceName = "PC" });
      Assert.Equal(UserDevicePushState.NotSupported, windows.PushState);
      Assert.Equal("NO SESSION", windows.SessionCaption);
   }

   [Fact]
   public async Task AnEmptyListShowsTheEmptyState() {
      var (vm, _) = NewVm();
      vm.Reset(UserId, "Alice");
      Assert.False(vm.IsEmpty);
      await vm.RefreshCommand();
      Assert.True(vm.IsEmpty);
      Assert.Empty(vm.Items);
   }

   [Theory]
   [InlineData(403, "You may not see the devices of this account.")]
   [InlineData(404, "The device list is not available on this server.")]
   public async Task RefusedOrMissingListShowsAMessage(int status, string message) {
      var (vm, proxy) = NewVm();
      proxy.List = _ => Task.FromException<UserDeviceInfo[]>(new ActionException("refused", status));
      vm.Reset(UserId, "Alice");
      await vm.RefreshCommand();
      Assert.Equal(message, vm.Message);
      Assert.True(vm.HasMessage);
      Assert.False(vm.IsEmpty);
      Assert.False(vm.IsBusy);
   }

   [Fact]
   public async Task RemovingADeviceRevokesItsInstallationOrItsSessionAndReloads() {
      var (vm, proxy) = NewVm();
      proxy.List = _ => Task.FromResult(new[] { Phone(), Legacy() });
      vm.Reset(UserId, "Alice");
      await vm.RefreshCommand();
      UserDeviceRow? confirmed = null;
      string? confirmedUser = null;
      vm.ConfirmRemove = (row, user) => {
         confirmed = row;
         confirmedUser = user;
         return true;
      };

      await vm.RemoveDeviceCommand(vm.Items[0]);
      var byInstall = Assert.Single(proxy.Revokes);
      Assert.Equal(UserId, byInstall.UserId);
      Assert.Equal("01JPHONE000000000000000000", byInstall.InstallId);
      Assert.Null(byInstall.SessionId);
      Assert.Equal("Alice", confirmedUser);
      Assert.Equal("Pixel 8", confirmed!.Title);
      Assert.Equal(2, proxy.Lists.Count);

      await vm.RemoveDeviceCommand(vm.Items[1]);
      var bySession = proxy.Revokes[1];
      Assert.Null(bySession.InstallId);
      Assert.Equal("S-OLD", bySession.SessionId);
      Assert.Equal(3, proxy.Lists.Count);
   }

   [Fact]
   public async Task RemovalCanBeCancelledAndAnAlreadyRemovedDeviceIsNotAnError() {
      var (vm, proxy) = NewVm();
      proxy.List = _ => Task.FromResult(new[] { Phone() });
      vm.Reset(UserId, null);
      await vm.RefreshCommand();
      vm.ConfirmRemove = (_, user) => {
         Assert.Equal("This user", user);
         return false;
      };
      await vm.RemoveDeviceCommand(vm.Items[0]);
      Assert.Empty(proxy.Revokes);

      vm.ConfirmRemove = (_, _) => true;
      proxy.Revoke = _ => Task.FromException(new ActionException("gone", 404));
      await vm.RemoveDeviceCommand(vm.Items[0]);
      Assert.Null(vm.Message);
      Assert.Equal(2, proxy.Lists.Count);

      proxy.Revoke = _ => Task.FromException(new ActionException("Server is down", 500));
      await vm.RemoveDeviceCommand(vm.Items[0]);
      Assert.StartsWith("The device could not be removed:", vm.Message);
      Assert.Equal(2, proxy.Lists.Count);
      Assert.False(vm.IsBusy);
   }

   [Fact]
   public async Task ResetClearsTheListOfThePreviousUser() {
      var (vm, proxy) = NewVm();
      proxy.List = _ => Task.FromResult(new[] { Phone() });
      vm.Reset(UserId, "Alice");
      await vm.RefreshCommand();
      vm.Reset(null, null);
      Assert.Empty(vm.Items);
      Assert.False(vm.Commands[nameof(UserDevicesVm.RefreshCommand)]!.CanExecute(null));
      await vm.RemoveDeviceCommand(new UserDeviceRow(Phone()));
      Assert.Empty(proxy.Revokes);
   }

   // Loads XAML resources only: no window is shown, rendered or captured.
   [WpfFact]
   public void RemoveDeviceDialogXamlLoadsWithoutRendering() {
      var dialog = new RemoveDeviceDialog(new UserDeviceRow(Phone()), "Alice");
      try {
         Assert.NotNull(dialog.Content);
      }
      finally {
         dialog.Close();
      }
   }

   // Loads XAML resources only: no window is shown, rendered or captured.
   [WpfFact]
   public void UserEditorDevicesTabXamlLoadsWithoutRendering() {
      var app = (EmApp)RuntimeHelpers.GetUninitializedObject(typeof(EmApp));
      var view = new UserEditor(app);
      var tab = FindTab(view, "Devices");
      Assert.NotNull(tab);
      Assert.NotNull(tab.Content);
   }

   private static TabItem? FindTab(DependencyObject root, string header) {
      foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) {
         if (child is TabItem { Header: string text } tab && text == header) return tab;
         if (FindTab(child, header) is { } found) return found;
      }
      return null;
   }
}
