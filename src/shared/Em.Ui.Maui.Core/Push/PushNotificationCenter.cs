using Em.Ui.Core.Push;
using Em.Ui.Core.Shared;
using Em.Ui.Maui.Shared;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace Em.Ui.Maui.Push;

/// <summary>
/// Push notifications of the running app: the device token and events for tokens, received messages and
/// notification taps. Available as <c>EmApp.PushNotifications</c> when the host called
/// <see cref="EmAppBuilder.UsePushNotifications"/>. Every event is raised on the UI thread.
/// </summary>
public sealed class PushNotificationCenter : IPushTokenSource {
   private const string TokenPreferenceKey = "em.push.token";

   /// <summary>Id of the notification channel this library creates.</summary>
   public const string ChannelId = "em_default";

   private readonly object _tapGate = new();
   private Action<IReadOnlyDictionary<string, string>>? _tapped;
   private IReadOnlyDictionary<string, string>? _pendingTap;

   private readonly ClientIdentity _identity;

   internal PushNotificationCenter(PushNotificationOptions options, int accentColor, ClientIdentity identity) {
      Options = options;
      AccentColor = accentColor;
      _identity = identity;
   }

   /// <summary>The center of the running app, or <c>null</c> when push notifications are not used.</summary>
   internal static PushNotificationCenter? Current { get; set; }

   internal PushNotificationOptions Options { get; }

   internal int AccentColor { get; }

   /// <summary>
   /// Set when the host requires the notification permission through the permission screen, which then asks for it;
   /// the request at start is skipped so the dialog does not appear twice.
   /// </summary>
   internal bool PermissionHandledByRequiredPermissions { get; set; }

   /// <summary>Last Firebase token known on this device, or <c>null</c> before Firebase has issued one.</summary>
   public string? Token => Preferences.Default.Get<string?>(TokenPreferenceKey, null);

   /// <summary>Installation id of this app on this device, sent with the push registration.</summary>
   public string InstallId => _identity.InstallId;

   /// <summary>Raised when the app returns to the foreground; used to refresh the push registration.</summary>
   internal event Action? Resumed;

   /// <summary>
   /// Raised when Firebase issues a token that differs from <see cref="Token"/>. The application sends it
   /// to its server so that server can address this device.
   /// </summary>
   public event Action<string>? TokenChanged;

   /// <summary>Raised for every message received while the app process is running.</summary>
   public event Action<PushMessage>? MessageReceived;

   /// <summary>
   /// Raised when the user opens the app by tapping a notification, with the data fields of its message.
   /// A tap that arrives before anything subscribed (the app was started by the tap) is held and delivered
   /// to the first subscriber.
   /// </summary>
   public event Action<IReadOnlyDictionary<string, string>>? Tapped {
      add {
         IReadOnlyDictionary<string, string>? pending;
         lock (_tapGate) {
            _tapped += value;
            pending = _pendingTap;
            _pendingTap = null;
         }
         if (pending is not null && value is not null) MainThread.BeginInvokeOnMainThread(() => value(pending));
      }
      remove {
         lock (_tapGate) _tapped -= value;
      }
   }

   /// <summary>
   /// Asks the user for the notification permission when the platform requires one and it has not been
   /// granted yet. Does nothing below Android 13.
   /// </summary>
   public void RequestPermission() {
#if ANDROID
      AndroidPushNotifications.RequestPermission(this);
#endif
   }

   /// <summary>Asks Firebase for the current token; <see cref="TokenChanged"/> follows when it differs.</summary>
   public void RefreshToken() {
#if ANDROID
      AndroidPushNotifications.RefreshToken(this);
#endif
   }

   /// <summary>
   /// Deletes the Firebase token of this device, so messages sent to it are no longer delivered, then forgets it.
   /// Firebase may issue a new token afterwards; <see cref="TokenChanged"/> reports it as usual. The stored token is
   /// forgotten even when deleting fails (the failure is passed on to the caller), so it is never registered again
   /// without asking Firebase first.
   /// </summary>
   public async Task DeleteTokenAsync() {
      try {
#if ANDROID
         await AndroidPushNotifications.DeleteTokenAsync();
#else
         await Task.CompletedTask;
#endif
      }
      finally {
         Preferences.Default.Remove(TokenPreferenceKey);
      }
   }

   void IPushTokenSource.RequestToken() => RefreshToken();

   /// <summary>
   /// Whether a message with <paramref name="data"/> may be shown: a message for another user than the one this
   /// device is registered for is not.
   /// </summary>
   internal static bool IsForRegisteredUser(IReadOnlyDictionary<string, string> data) =>
      PushRegistrationCoordinator.IsForRegisteredUser(data,
         Preferences.Default.Get<string?>(PushRegistrationCoordinator.UserKey, null));

   internal void RaiseResumed() => MainThread.BeginInvokeOnMainThread(() => Resumed?.Invoke());

   internal void SetToken(string token) {
      if (string.IsNullOrWhiteSpace(token) || token == Token) return;
      Preferences.Default.Set(TokenPreferenceKey, token);
      MainThread.BeginInvokeOnMainThread(() => TokenChanged?.Invoke(token));
   }

   internal void RaiseMessageReceived(PushMessage message) =>
      MainThread.BeginInvokeOnMainThread(() => MessageReceived?.Invoke(message));

   internal void RaiseTapped(IReadOnlyDictionary<string, string> data) {
      Action<IReadOnlyDictionary<string, string>>? handlers;
      lock (_tapGate) {
         handlers = _tapped;
         if (handlers is null) {
            _pendingTap = data;
            return;
         }
      }
      MainThread.BeginInvokeOnMainThread(() => handlers(data));
   }
}
