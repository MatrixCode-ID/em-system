using System.Globalization;
using System.Reflection;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Push;
using Em.Ui.Core.Shared;

namespace Em.Ui.Core.Tests;

/// <summary>
/// Stand-in for the push service: every call is recorded, and the answer of register and unregister is chosen by the
/// test. Built through <see cref="DispatchProxy"/> so the interface can grow without touching the test.
/// </summary>
public class PushServiceProxy : DispatchProxy
{
   public List<(string Name, object? Argument)> Calls { get; } = [];

   public Func<PushDeviceRegistration, Task> Register { get; set; } = _ => Task.CompletedTask;

   public Func<PushDeviceUnregistration, Task> Unregister { get; set; } = _ => Task.CompletedTask;

   public static (IPushNotificationServices Service, PushServiceProxy Proxy) Create() {
      var service = Create<IPushNotificationServices, PushServiceProxy>();
      return (service, (PushServiceProxy)(object)service);
   }

   protected override object? Invoke(MethodInfo? method, object?[]? args) {
      var argument = args is { Length: > 0 } ? args[0] : null;
      lock (Calls) Calls.Add((method!.Name, argument));
      return method.Name switch {
         nameof(IPushNotificationServices.PostMeta_PushDeviceRegister) => Register((PushDeviceRegistration)argument!),
         nameof(IPushNotificationServices.PostMeta_PushDeviceUnregister) => Unregister((PushDeviceUnregistration)argument!),
         _ => throw new NotSupportedException(method.Name)
      };
   }
}

internal sealed class MemorySettings : IClientSettingsStore
{
   public Dictionary<string, string> Values { get; } = [];
   public string? Get(string key) => Values.GetValueOrDefault(key);
   public void Set(string key, string value) => Values[key] = value;
   public void Remove(string key) => Values.Remove(key);
}

internal sealed class FakeTokens : IPushTokenSource
{
   public string? Token { get; set; }
   public int Requests { get; private set; }
   public int Deletes { get; private set; }
   public bool Fail { get; set; }

   public void RequestToken() {
      Requests++;
      if (Fail) throw new InvalidOperationException("No Google Play services.");
   }

   /// <summary>Runs inside the deletion, e.g. to hold it until the test lets it finish.</summary>
   public Func<Task>? DeleteHook { get; set; }

   /// <summary>Forgets <see cref="Token"/> when deleting, as the platform does.</summary>
   public bool ForgetOnDelete { get; set; }

   public async Task DeleteTokenAsync() {
      Deletes++;
      try {
         if (Fail) throw new InvalidOperationException("Offline.");
         if (DeleteHook is not null) await DeleteHook();
      }
      finally {
         if (ForgetOnDelete) Token = null;
      }
   }
}

internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
   public DateTimeOffset Now { get; set; } = now;
   public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class MemoryInstallIdStore(string? stored = null) : IInstallIdStore
{
   public string? Stored { get; private set; } = stored;
   public int Saves { get; private set; }
   public string? Load() => Stored;

   public void Save(string installId) {
      Saves++;
      Stored = installId;
   }
}

public sealed class PushRegistrationTests
{
   private const string Alice = "01JALICE000000000000000000";
   private const string Bob = "01JBOB00000000000000000000";

   private sealed class Rig
   {
      public Rig(string? token = "token-1") {
         (var service, Proxy) = PushServiceProxy.Create();
         Tokens.Token = token;
         Identity = new ClientIdentity(new MemoryInstallIdStore(), ClientIdentity.AndroidPlatform, () => "14", () => "Pixel 8", "app.test", "1.0.0");
         Coordinator = new PushRegistrationCoordinator(service, Identity, Tokens, Settings, time: Time);
      }

      public PushServiceProxy Proxy { get; }
      public FakeTokens Tokens { get; } = new();
      public MemorySettings Settings { get; } = new();
      public ManualTime Time { get; } = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
      public ClientIdentity Identity { get; }
      public PushRegistrationCoordinator Coordinator { get; }

      public PushDeviceRegistration[] Registrations => [.. Proxy.Calls.Where(c => c.Name == nameof(IPushNotificationServices.PostMeta_PushDeviceRegister))
         .Select(c => (PushDeviceRegistration)c.Argument!)];

      public PushDeviceUnregistration[] Unregistrations => [.. Proxy.Calls.Where(c => c.Name == nameof(IPushNotificationServices.PostMeta_PushDeviceUnregister))
         .Select(c => (PushDeviceUnregistration)c.Argument!)];
   }

   [Fact]
   public async Task SignInRegistersTheDeviceAndRemembersTheUser() {
      var rig = new Rig();
      await rig.Coordinator.OnSessionStartedAsync(Alice);

      var registration = Assert.Single(rig.Registrations);
      Assert.Equal(rig.Identity.InstallId, registration.InstallId);
      Assert.Equal("token-1", registration.Address);
      Assert.Equal(PushAddressKind.RegistrationToken, registration.AddressKind);
      Assert.Equal(ClientIdentity.AndroidPlatform, registration.Platform);
      Assert.Equal("app.test", registration.AppId);
      Assert.Equal("Pixel 8", registration.DeviceName);
      Assert.Equal(Alice, rig.Coordinator.SessionUserId);
      Assert.Equal(Alice, rig.Coordinator.RegisteredUserId);
      Assert.Equal(rig.Time.Now, DateTimeOffset.Parse(rig.Settings.Values[PushRegistrationCoordinator.RegisteredAtKey], CultureInfo.InvariantCulture));
   }

   [Fact]
   public async Task WithoutATokenSignInAsksForOneAndRegistersWhenItArrives() {
      var rig = new Rig(token: null);
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      Assert.Equal(1, rig.Tokens.Requests);
      Assert.Empty(rig.Registrations);

      await rig.Coordinator.OnTokenChangedAsync(" ");
      Assert.Empty(rig.Registrations);
      await rig.Coordinator.OnTokenChangedAsync("token-2");
      Assert.Equal("token-2", Assert.Single(rig.Registrations).Address);
   }

   [Theory]
   [InlineData(Defaults.DebuggerUserId)]
   [InlineData(Defaults.AdminUserId)]
   [InlineData(null)]
   [InlineData(" ")]
   public async Task SystemAccountsAreNotRegistered(string? userId) {
      var rig = new Rig();
      await rig.Coordinator.OnSessionStartedAsync(userId);
      await rig.Coordinator.OnTokenChangedAsync("token-2");
      await rig.Coordinator.OnResumedAsync();
      await rig.Coordinator.OnSessionEndingAsync();
      Assert.Empty(rig.Proxy.Calls);
      Assert.Equal(0, rig.Tokens.Requests);
      Assert.Null(rig.Coordinator.SessionUserId);
   }

   [Fact]
   public async Task TokenChangeWithoutASessionIsIgnored() {
      var rig = new Rig();
      await rig.Coordinator.OnTokenChangedAsync("token-2");
      await rig.Coordinator.OnResumedAsync();
      await rig.Coordinator.OnSessionEndingAsync();
      Assert.Empty(rig.Proxy.Calls);
   }

   [Fact]
   public async Task ResumingRegistersAgainOnlyAfterADayOrForAnotherUser() {
      var rig = new Rig();
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      rig.Time.Now += TimeSpan.FromHours(23);
      await rig.Coordinator.OnResumedAsync();
      Assert.Single(rig.Registrations);

      rig.Time.Now += TimeSpan.FromHours(2);
      await rig.Coordinator.OnResumedAsync();
      Assert.Equal(2, rig.Registrations.Length);
      await rig.Coordinator.OnResumedAsync();
      Assert.Equal(2, rig.Registrations.Length);

      // A marker of someone else (or a broken time) makes the resume register again.
      rig.Settings.Values[PushRegistrationCoordinator.UserKey] = Bob;
      await rig.Coordinator.OnResumedAsync();
      Assert.Equal(3, rig.Registrations.Length);
      rig.Settings.Values[PushRegistrationCoordinator.RegisteredAtKey] = "not a time";
      await rig.Coordinator.OnResumedAsync();
      Assert.Equal(4, rig.Registrations.Length);
      Assert.Equal(Alice, rig.Coordinator.RegisteredUserId);
   }

   [Fact]
   public async Task SignInOfAnotherUserClearsTheOldMarkerFirst() {
      var rig = new Rig(token: null);
      rig.Settings.Values[PushRegistrationCoordinator.UserKey] = Bob;
      rig.Settings.Values[PushRegistrationCoordinator.RegisteredAtKey] = rig.Time.Now.ToString("O", CultureInfo.InvariantCulture);
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      Assert.Empty(rig.Settings.Values);
   }

   [Fact]
   public async Task SessionEndUnregistersThenForgetsTheUserAndDeletesTheToken() {
      var rig = new Rig();
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      await rig.Coordinator.OnSessionEndingAsync();
      var unregistration = Assert.Single(rig.Unregistrations);
      Assert.Equal(rig.Identity.InstallId, unregistration.InstallId);
      Assert.Equal("token-1", unregistration.Address);
      Assert.Equal(0, rig.Tokens.Deletes);

      await rig.Coordinator.OnSessionEndedAsync();
      Assert.Null(rig.Coordinator.SessionUserId);
      Assert.Null(rig.Coordinator.RegisteredUserId);
      Assert.Empty(rig.Settings.Values);
      Assert.Equal(1, rig.Tokens.Deletes);

      await rig.Coordinator.OnTokenChangedAsync("token-3");
      Assert.Single(rig.Registrations);
   }

   [Fact]
   public async Task NotFoundMarksTheFeatureOffForThisSession() {
      var rig = new Rig();
      rig.Proxy.Register = _ => Task.FromException(new ActionException("Not found", 404));
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      Assert.True(rig.Coordinator.IsFeatureUnavailable);
      Assert.Null(rig.Coordinator.RegisteredUserId);

      await rig.Coordinator.OnTokenChangedAsync("token-2");
      await rig.Coordinator.OnResumedAsync();
      await rig.Coordinator.OnSessionEndingAsync();
      Assert.Single(rig.Proxy.Calls);

      // A new session tries again.
      rig.Proxy.Register = _ => Task.CompletedTask;
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      Assert.False(rig.Coordinator.IsFeatureUnavailable);
      Assert.Equal(2, rig.Registrations.Length);
      Assert.Equal(Alice, rig.Coordinator.RegisteredUserId);
   }

   [Fact]
   public async Task FailuresNeverReachTheCaller() {
      var rig = new Rig(token: null);
      rig.Tokens.Fail = true;
      rig.Proxy.Register = _ => throw new HttpRequestException("offline");
      rig.Proxy.Unregister = _ => throw new HttpRequestException("offline");

      await rig.Coordinator.OnSessionStartedAsync(Alice);
      Assert.Equal(1, rig.Tokens.Requests);
      await rig.Coordinator.OnTokenChangedAsync("token-2");
      Assert.Null(rig.Coordinator.RegisteredUserId);
      rig.Tokens.Token = "token-2";
      await rig.Coordinator.OnResumedAsync();
      await rig.Coordinator.OnSessionEndingAsync();
      rig.Proxy.Unregister = _ => Task.FromException(new ActionException("Server error", 500));
      await rig.Coordinator.OnSessionEndingAsync();
      await rig.Coordinator.OnSessionEndedAsync();
      Assert.Equal(1, rig.Tokens.Deletes);
      Assert.Equal(2, rig.Registrations.Length);
      Assert.False(rig.Coordinator.IsFeatureUnavailable);
   }

   [Fact]
   public async Task ARegistrationFinishingAfterSignOutLeavesNoMarker() {
      var rig = new Rig();
      var pending = new TaskCompletionSource();
      rig.Proxy.Register = _ => pending.Task;
      var start = rig.Coordinator.OnSessionStartedAsync(Alice);
      // The end forgets the session at once; deleting the token waits for the registration in progress.
      var end = rig.Coordinator.OnSessionEndedAsync();
      Assert.Null(rig.Coordinator.SessionUserId);
      Assert.Equal(0, rig.Tokens.Deletes);
      pending.SetResult();
      await start;
      await end;
      Assert.Equal(1, rig.Tokens.Deletes);
      Assert.Null(rig.Coordinator.RegisteredUserId);
      Assert.Null(rig.Coordinator.SessionUserId);
   }

   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public async Task SignInRightAfterSignOutWaitsForTheDeletionAndRegistersAFreshToken(bool platformForgetsTheToken) {
      var rig = new Rig();
      rig.Tokens.ForgetOnDelete = platformForgetsTheToken;
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      var deleting = new TaskCompletionSource();
      rig.Tokens.DeleteHook = () => deleting.Task;

      // Sign out (not awaited by the host), then Bob signs in before the old token is deleted.
      var end = rig.Coordinator.OnSessionEndedAsync();
      var start = rig.Coordinator.OnSessionStartedAsync(Bob);
      Assert.False(start.IsCompleted);
      Assert.Single(rig.Registrations);

      deleting.SetResult();
      await end;
      await start;
      // The deleted token is never registered for Bob; a fresh one is asked for instead.
      Assert.Single(rig.Registrations);
      Assert.Equal(1, rig.Tokens.Requests);
      Assert.Null(rig.Coordinator.RegisteredUserId);
      Assert.Equal(Bob, rig.Coordinator.SessionUserId);

      await rig.Coordinator.OnTokenChangedAsync("token-1");
      Assert.Single(rig.Registrations);
      await rig.Coordinator.OnTokenChangedAsync("token-2");
      Assert.Equal("token-2", rig.Registrations[^1].Address);
      Assert.Equal(Bob, rig.Coordinator.RegisteredUserId);
   }

   [Fact]
   public async Task ATokenThatFailedToBeDeletedMayBeRegisteredAgain() {
      var rig = new Rig();
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      rig.Tokens.Fail = true;
      await rig.Coordinator.OnSessionEndedAsync();
      rig.Tokens.Fail = false;
      await rig.Coordinator.OnSessionStartedAsync(Bob);
      Assert.Equal(["token-1", "token-1"], rig.Registrations.Select(r => r.Address));
      Assert.Equal(Bob, rig.Coordinator.RegisteredUserId);
   }

   [Fact]
   public async Task SessionEndingWaitsForARegistrationInProgress() {
      var rig = new Rig();
      var pending = new TaskCompletionSource();
      rig.Proxy.Register = _ => pending.Task;
      var start = rig.Coordinator.OnSessionStartedAsync(Alice);
      var ending = rig.Coordinator.OnSessionEndingAsync();
      Assert.Empty(rig.Unregistrations);

      pending.SetResult();
      await start;
      await ending;
      Assert.Equal([nameof(IPushNotificationServices.PostMeta_PushDeviceRegister), nameof(IPushNotificationServices.PostMeta_PushDeviceUnregister)],
         rig.Proxy.Calls.Select(c => c.Name));
   }

   [Fact]
   public async Task UnregisterGivesUpAfterTheTimeout() {
      var rig = new Rig();
      await rig.Coordinator.OnSessionStartedAsync(Alice);
      rig.Proxy.Unregister = _ => new TaskCompletionSource().Task;
      var watch = System.Diagnostics.Stopwatch.StartNew();
      await rig.Coordinator.OnSessionEndingAsync();
      Assert.InRange(watch.Elapsed, PushRegistrationCoordinator.UnregisterTimeout - TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30));
   }

   [Theory]
   [InlineData(null, Alice, true)]
   [InlineData("", Alice, true)]
   [InlineData(Alice, Alice, true)]
   [InlineData(Bob, Alice, false)]
   [InlineData(Alice, null, false)]
   public void TapDataIsForTheRegisteredUser(string? target, string? registered, bool expected) {
      var data = new Dictionary<string, string> { [PushDataKeys.Navigation] = "orders" };
      if (target is not null) data[PushDataKeys.User] = target;
      Assert.Equal(expected, PushRegistrationCoordinator.IsForRegisteredUser(data, registered));
   }
}

public sealed class ClientIdentityTests
{
   [Fact]
   public void InstallIdIsCreatedOnceAndSaved() {
      var store = new MemoryInstallIdStore();
      var identity = new ClientIdentity(store, ClientIdentity.WindowsPlatform, () => "11", () => "PC", "app");
      var id = identity.InstallId;
      Assert.True(Ulid.TryParse(id, out _));
      Assert.Equal(id, identity.InstallId);
      Assert.Equal(1, store.Saves);
      Assert.Equal(id, store.Stored);

      var again = new ClientIdentity(store, ClientIdentity.WindowsPlatform, () => "11", () => "PC", "app");
      Assert.Equal(id, again.InstallId);
      Assert.Equal(1, store.Saves);
   }

   [Theory]
   [InlineData("garbage")]
   [InlineData("")]
   [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FA")]
   public void AnInvalidStoredValueIsReplaced(string stored) {
      var store = new MemoryInstallIdStore(stored);
      var id = new ClientIdentity(store, ClientIdentity.AndroidPlatform, () => "", () => "", "app").InstallId;
      Assert.NotEqual(stored, id);
      Assert.True(ClientIdentity.TryNormalize(id, out _));
      Assert.Equal(id, store.Stored);
      Assert.Equal(1, store.Saves);
   }

   [Fact]
   public void AStoredValueInLowerCaseIsKeptInCanonicalForm() {
      var id = Ulid.NewUlid().ToString();
      var store = new MemoryInstallIdStore(id.ToLowerInvariant());
      Assert.Equal(id, new ClientIdentity(store, ClientIdentity.AndroidPlatform, () => "", () => "", "app").InstallId);
      Assert.Equal(0, store.Saves);
   }

   [Fact]
   public void DeviceDetailsThatCannotBeReadAreEmpty() {
      var identity = new ClientIdentity(new MemoryInstallIdStore(), ClientIdentity.AndroidPlatform,
         () => throw new InvalidOperationException("no permission"), () => null, "app", "2.0.0");
      Assert.Equal("", identity.OsVersion);
      Assert.Equal("", identity.DeviceName);
      Assert.Equal("2.0.0", identity.AppVersion);
   }
}

public sealed class PushTapRouterTests
{
   private const string Alice = "01JALICE000000000000000000";

   private static Dictionary<string, string> Data(params (string Key, string Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

   [Fact]
   public void ATapWithoutNavigationOnlyOpensTheApp() {
      Assert.Equal(PushTapAction.OpenApp, PushTapRouter.Decide(Data(), Alice).Action);
      Assert.Equal(PushTapAction.OpenApp, PushTapRouter.Decide(Data((PushDataKeys.Navigation, " ")), Alice).Action);
      Assert.Equal(PushTapAction.OpenApp, PushTapRouter.Decide(Data((PushDataKeys.User, Alice), ("title", "x")), null).Action);
   }

   [Fact]
   public void ATapBeforeSignInIsKeptForLater() {
      Assert.Equal(PushTapAction.KeepForLater, PushTapRouter.Decide(Data((PushDataKeys.Navigation, "orders")), null).Action);
      Assert.Equal(PushTapAction.KeepForLater, PushTapRouter.Decide(Data((PushDataKeys.Navigation, "orders")), "").Action);
   }

   [Fact]
   public void ATapForAnotherUserIsIgnored() {
      var tap = PushTapRouter.Decide(Data((PushDataKeys.Navigation, "orders"), (PushDataKeys.User, "01JSOMEONEELSE000000000000")), Alice);
      Assert.Equal(PushTapAction.OtherUser, tap.Action);
      Assert.Equal("", tap.Navigation);
      Assert.Null(tap.Argument);
   }

   [Fact]
   public void ATapOnlyCarriesTheNavigationNameAndItsArgument() {
      var data = Data((PushDataKeys.Navigation, "orders.editor"), (PushDataKeys.Argument, "42"), (PushDataKeys.User, Alice),
         (PushDataKeys.Title, "Order 42"), (PushDataKeys.Body, "secret body"), (PushDataKeys.Tag, "t"), ("amount", "1000"));
      Assert.Equal(new PushTap(PushTapAction.Navigate, "orders.editor", "42"), PushTapRouter.Decide(data, Alice));

      // Without em.user the tap is taken as meant for the signed-in user; an empty argument becomes null.
      Assert.Equal(new PushTap(PushTapAction.Navigate, "orders", null),
         PushTapRouter.Decide(Data((PushDataKeys.Navigation, "orders"), (PushDataKeys.Argument, "")), Alice));

      // The decision type has room for nothing but the action, the navigation and the argument.
      Assert.Equal(["Action", "Argument", "Navigation"], typeof(PushTap).GetProperties().Select(p => p.Name).Order());
   }

   [Fact]
   public void UserMatchIsExact() =>
      Assert.Equal(PushTapAction.OtherUser,
         PushTapRouter.Decide(Data((PushDataKeys.Navigation, "orders"), (PushDataKeys.User, Alice.ToLowerInvariant())), Alice).Action);
}
