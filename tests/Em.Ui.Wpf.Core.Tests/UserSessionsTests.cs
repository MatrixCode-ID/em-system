using System.Reflection;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Navigations;

namespace Em.Ui.Wpf.Core.Tests;

/// <summary>Stand-in for the credential service: only the two session actions answer, every call is recorded.</summary>
public class SessionCredentialProxy : DispatchProxy
{
   public int Lists { get; private set; }
   public List<UserSessionDelete> Deletes { get; } = [];
   public Func<Task<UserSessionInfo[]>> List { get; set; } = () => Task.FromResult(Array.Empty<UserSessionInfo>());
   public Func<UserSessionDelete, Task<int>> Delete { get; set; } = _ => Task.FromResult(1);

   public static (ICredentialServices Service, SessionCredentialProxy Proxy) Create() {
      var service = Create<ICredentialServices, SessionCredentialProxy>();
      return (service, (SessionCredentialProxy)(object)service);
   }

   protected override object? Invoke(MethodInfo? method, object?[]? args) {
      switch (method!.Name) {
         case nameof(ICredentialServices.GetMeta_UserSessions):
            Lists++;
            return List();
         case nameof(ICredentialServices.PostGetMeta_UserSessionDelete):
            Deletes.Add((UserSessionDelete)args![0]!);
            return Delete((UserSessionDelete)args[0]!);
         default:
            throw new NotSupportedException(method.Name);
      }
   }
}

public sealed class UserSessionsTests
{
   private static UserSessionInfo Session(string id, string userId, string account, string device = "", bool current = false) => new() {
      SessionId = id, UserId = userId, UserAccount = account, FullName = "Name " + account, DeviceName = device,
      Platform = device.Length > 0 ? ClientIdentity.AndroidPlatform : "", IpAddress = "10.0.0.5",
      SignedInAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), LastActive = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
      ExpiresAt = new DateTime(2026, 12, 31, 8, 0, 0, DateTimeKind.Utc), IsCurrent = current
   };

   private static (UserSessionsVm Vm, SessionCredentialProxy Proxy, List<string> Questions) NewVm(params UserSessionInfo[] sessions) {
      var (service, proxy) = SessionCredentialProxy.Create();
      proxy.List = () => Task.FromResult(sessions);
      var questions = new List<string>();
      return (new UserSessionsVm(service) { Confirm = q => { questions.Add(q); return true; } }, proxy, questions);
   }

   [Fact]
   public async Task LoadFillsTheListAndSearchFilters() {
      var (vm, _, _) = NewVm(Session("S1", "U1", "alice", "Pixel"), Session("S2", "U2", "bob"), Session("S3", "U1", "alice", "Tab"));
      await vm.ReloadAsync();

      Assert.Equal(3, vm.Items.Count);
      Assert.Equal("3 sessions · 2 users", vm.TotalCaption);
      Assert.Equal("Unknown device", vm.Items.Single(r => r.Info.SessionId == "S2").Device);

      vm.SearchText = "pixel";
      Assert.Equal(["S1"], vm.Items.Select(r => r.Info.SessionId));
      vm.SearchText = "nobody";
      Assert.True(vm.IsEmpty);
      Assert.Equal("No session matches the search.", vm.EmptyText);
   }

   [Fact]
   public async Task DeleteSessionAsksThenDeletesAndReloads() {
      var (vm, proxy, questions) = NewVm(Session("S1", "U1", "alice", "Pixel"));
      await vm.ReloadAsync();
      var row = vm.Items.Single();

      Assert.True(vm.Commands[nameof(UserSessionsVm.DeleteSessionCommand)]!.CanExecute(row));
      await vm.DeleteSessionCommand(row);

      Assert.Single(questions);
      Assert.Equal(["S1"], proxy.Deletes.Single().SessionIds!);
      Assert.Equal(2, proxy.Lists);
   }

   [Fact]
   public async Task DeleteAllSessionsNamesTheUserAndTheOwnSessionCannotBeDeleted() {
      var (vm, proxy, _) = NewVm(Session("S1", "U1", "alice", "Pixel"), Session("S2", "U1", "alice", current: true));
      await vm.ReloadAsync();
      var own = vm.Items.Single(r => r.IsCurrent);

      Assert.False(vm.DeleteSessionCommandAllowed(own));
      await vm.DeleteSessionCommand(own);
      Assert.Empty(proxy.Deletes);

      Assert.True(vm.DeleteUserSessionsCommandAllowed(own));
      await vm.DeleteUserSessionsCommand(own);
      Assert.Equal("U1", proxy.Deletes.Single().UserId);
   }

   [Fact]
   public async Task DeclinedConfirmationDeletesNothingAndServerErrorsAreShown() {
      var (vm, proxy, _) = NewVm(Session("S1", "U1", "alice"));
      await vm.ReloadAsync();
      vm.Confirm = _ => false;
      await vm.DeleteSessionCommand(vm.Items.Single());
      Assert.Empty(proxy.Deletes);

      vm.Confirm = _ => true;
      proxy.Delete = _ => throw new ActionException("Server Error: Your own session cannot be deleted here.", 400);
      await vm.DeleteSessionCommand(vm.Items.Single());
      Assert.Equal("The session could not be deleted: Your own session cannot be deleted here.", vm.Message);

      proxy.List = () => throw new ActionException("Forbidden", 403);
      await vm.ReloadAsync();
      Assert.Equal("You may not see the sessions of users.", vm.Message);
      Assert.Empty(vm.Items);
   }
}
