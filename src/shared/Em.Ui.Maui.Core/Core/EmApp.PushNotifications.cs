using Em.Api.Core.Models;
using Em.Ui.Core.Push;
using Em.Ui.Core.Shared;
using Em.Ui.Maui.Push;
using Em.Ui.Maui.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Devices;

namespace Em.Ui.Maui.Core;

public partial class EmApp {
   /// <summary>
   /// Push notifications of this app, or <c>null</c> when the host did not call
   /// <see cref="EmAppBuilder.UsePushNotifications"/>.
   /// </summary>
   public PushNotificationCenter? PushNotifications { get; private set; }

   /// <summary>
   /// Identity of this installation: installation id, platform, operating system, device name, application id and
   /// version. The installation id is kept in the app preferences and shared with the push registration.
   /// </summary>
   public ClientIdentity ClientIdentity { get; private set; } = null!;

   private PushRegistrationCoordinator? _pushRegistration;
   private ILogger? _pushLogger;
   // A tap that arrived before a session of a stored user started; opened once one has, when its user matches.
   private IReadOnlyDictionary<string, string>? _pendingPushTap;

   // Also handed to every API client, which sends it in the client header so sessions are told apart per installation.
   private static void InitClientIdentity(EmApp app) {
      app.ClientIdentity = new ClientIdentity(new PreferencesInstallIdStore(), ClientIdentity.AndroidPlatform,
         () => DeviceInfo.Current.VersionString, ReadDeviceName, app.AppId);
      ApiClient.DefaultClientIdentity = app.ClientIdentity;
   }

   // Manufacturer and model, followed by the name the user gave the device when there is one.
   private static string ReadDeviceName() {
      var info = DeviceInfo.Current;
      var manufacturer = (info.Manufacturer ?? "").Trim();
      var model = (info.Model ?? "").Trim();
      var device = model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase)
         ? model
         : $"{manufacturer} {model}".Trim();
      var name = (info.Name ?? "").Trim();
      return name.Length == 0 || string.Equals(name, device, StringComparison.OrdinalIgnoreCase) || string.Equals(name, model, StringComparison.OrdinalIgnoreCase)
         ? device
         : device.Length == 0 ? name : $"{device} ({name})";
   }

   private static void InitPushNotifications(EmApp app, EmAppBuilder pars) {
      if (pars.PushNotifications is not { } options) return;
      var primary = app.Branding.LightTheme.Primary;
      var accent = options.AccentColor is { } color
         ? color.ToInt()
         : (primary.A << 24) | (primary.R << 16) | (primary.G << 8) | primary.B;
      app.PushNotifications = new PushNotificationCenter(options, accent, app.ClientIdentity);
      PushNotificationCenter.Current = app.PushNotifications;
   }

   // Runs after the client log engine exists, so the coordinator can log its failures.
   private static void InitPushRegistration(EmApp app) {
      if (app.PushNotifications is not { } center) return;
      app._pushLogger = app.LoggerFactory.CreateLogger("Em.Ui.Push");
      app._pushRegistration = new PushRegistrationCoordinator(
         new Em.Ui.Core.PushNotificationClientService(app, app.GetActiveApiClient), app.ClientIdentity, center,
         new PreferencesClientSettingsStore(), app._pushLogger);
      center.TokenChanged += token => app.RunPushStep(c => c.OnTokenChangedAsync(token), "token changed");
      center.Resumed += () => app.RunPushStep(c => c.OnResumedAsync(), "resumed");
      // Subscribed from the start, so a tap that started the app is delivered here and not lost.
      center.Tapped += app.OnPushTapped;
   }

   private void ConfigurePushNotifications(MauiAppBuilder mauiBuilder) {
#if ANDROID
      if (PushNotifications is { } center) AndroidPushNotifications.Configure(mauiBuilder, center);
#endif
   }

   // A session opened: registers the device in the background, never holding the sign in back.
   private void OnPushSessionStarted(string userId) => RunPushStep(c => c.OnSessionStartedAsync(userId), "session started");

   // The session is still alive and about to end: removes the registration on the server (bounded by the coordinator).
   private async Task OnPushSessionEndingAsync() {
      if (_pushRegistration is not { } coordinator) return;
      try {
         await coordinator.OnSessionEndingAsync();
      }
      catch (Exception ex) {
         _pushLogger?.LogWarning(ex, "Push registration step '{Step}' failed: {Message}", "session ending", ex.Message);
      }
   }

   // The session is gone on every path: forgets the registered user and deletes the token in the background.
   private void OnPushSessionEnded() => RunPushStep(c => c.OnSessionEndedAsync(), "session ended");

   private void RunPushStep(Func<PushRegistrationCoordinator, Task> step, string name) {
      if (_pushRegistration is not { } coordinator) return;
      _ = RunAsync();

      async Task RunAsync() {
         try {
            await step(coordinator);
         }
         catch (Exception ex) {
            _pushLogger?.LogWarning(ex, "Push registration step '{Step}' failed: {Message}", name, ex.Message);
         }
      }
   }

   private void OnPushTapped(IReadOnlyDictionary<string, string> data) {
      var sessionUser = _pushRegistration?.SessionUserId;
      var tap = PushTapRouter.Decide(data, sessionUser);
      if (tap.Action == PushTapAction.KeepForLater) {
         _pendingPushTap = data;
         return;
      }
      _pendingPushTap = null;
      _ = OpenPushTapAsync(tap);
   }

   /// <summary>
   /// Opens a notification tap that arrived before anyone was signed in, once home is shown for a new session. Kept
   /// while there is still no session of a stored user. A tap meant for another user leaves the app on home.
   /// </summary>
   internal Task RunPendingPushTapAsync() {
      if (_pendingPushTap is not { } data) return Task.CompletedTask;
      var tap = PushTapRouter.Decide(data, _pushRegistration?.SessionUserId);
      if (tap.Action == PushTapAction.KeepForLater) return Task.CompletedTask;
      _pendingPushTap = null;
      return OpenPushTapAsync(tap);
   }

   // Only the navigation name and its argument reach the target screen; it loads its data with the user's own rights.
   // Every tap that does not open its screen opens home instead: no navigation, a navigation that is not registered or
   // that the user may not open, a refused move, and a tap meant for another user.
   private async Task OpenPushTapAsync(PushTap tap) {
      var name = tap.Navigation;
      try {
         switch (tap.Action) {
            case PushTapAction.OpenApp:
               await OpenHomeFromPushTapAsync();
               return;
            case PushTapAction.OtherUser:
               _pushLogger?.LogInformation("A notification tap for another user opened home instead.");
               await OpenHomeFromPushTapAsync();
               return;
            case PushTapAction.Navigate:
               break;
            default:
               return;
         }
         if (Navigations.FirstOrDefault(n => n.Name == name) is not { } navigation) {
            _pushLogger?.LogInformation("A notification tap named the navigation '{Navigation}', which is not registered; home was opened.", name);
            await OpenHomeFromPushTapAsync();
            return;
         }
         if (!CanOpen(navigation)) {
            _pushLogger?.LogInformation("A notification tap named the navigation '{Navigation}', which the user cannot open; home was opened.", name);
            await OpenHomeFromPushTapAsync();
            return;
         }
         if (!await NavigateTo(navigation, tap.Argument)) {
            _pushLogger?.LogInformation("Opening the navigation '{Navigation}' from a notification tap was refused; home was opened.", name);
            await OpenHomeFromPushTapAsync();
         }
      }
      catch (Exception ex) {
         _pushLogger?.LogWarning(ex, "Opening the navigation '{Navigation}' from a notification tap failed: {Message}", name, ex.Message);
      }
   }

   // Home only exists for someone signed in: before a session the login screen stays, and home follows the sign in as
   // usual. A home that is already shown is left as it is.
   private async Task OpenHomeFromPushTapAsync() {
      // Nothing is shown yet while the app starts; its first screen decides between login and home.
      if (ActiveUser is null || MainStack.Home is not { } home || MainStack.Current is null) return;
      if (MainStack.Current == home) return;
      await MainStack.NavigateHome();
   }
}
