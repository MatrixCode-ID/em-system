# Push notifications (MAUI Android)

`Em.Ui.Maui.Core` receives Firebase Cloud Messaging (FCM) push notifications for Android hosts. The engine owns
everything on the device: the Firebase messaging service, the notification channel, the notification permission,
the device token, showing notifications and reporting taps. A host only turns it on and supplies its Firebase
project file.

Sending from the API is turned on with `builder.AddPushNotifications()`; host code sends through `IPushNotification`
(see [Sending from host code](#sending-from-host-code)).

## Requirements

- Android 7.0 (API level 24) or later. The current Firebase and AndroidX libraries require it, so
  `Em.Ui.Maui.Core` and every host using it declare `SupportedOSPlatformVersion` 24.
- Google Play services on the device. Devices without them (for example without Google Mobile Services) receive
  nothing.
- A Firebase project with an Android app registered under the host's `ApplicationId`.

## Enable it in a host

1. In the Firebase console, register the Android app with the host's `ApplicationId` and download
   `google-services.json`.
2. Put the file next to the host project and add it as a `GoogleServicesJson` item:

   ```xml
   <ItemGroup>
      <GoogleServicesJson Include="google-services.json" />
   </ItemGroup>
   ```

   The build action comes from the Firebase packages that `Em.Ui.Maui.Core` references; the host needs no
   package of its own.
3. Turn the feature on in the `EmApp.BuildApp` callback:

   ```csharp
   builder.UsePushNotifications(opt => {
      opt.ChannelName = "My app";
      opt.ChannelDescription = "Tasks and updates";
      opt.AccentColor = Color.FromArgb("#0F6CBD");
   });
   ```

Without `UsePushNotifications` the messaging service stays in the manifest but ignores every message, and no
permission is requested. Without `google-services.json` Firebase does not start and no token is issued.

## Options

`PushNotificationOptions`, every property optional:

| Property | Default | Meaning |
| --- | --- | --- |
| `ChannelName` | `Notifications` | Channel name in the Android notification settings of the app. |
| `ChannelDescription` | empty | Channel description in the same settings. |
| `SmallIconName` | `em_notification` | Drawable for the status bar icon: a white glyph on transparent. The library carries a bell under this name; a host may supply its own drawable under another name, or under the same name to replace it. |
| `AccentColor` | primary colour of the light branding theme | Accent colour of notifications the app builds. |
| `RequestPermissionOnStart` | `true` | Ask for the notification permission (Android 13 and later) when the main activity is created. |
| `ShowWhenForeground` | `true` | Show a notification for a message that arrives while the app is open. When `false`, the message only raises `MessageReceived`. |

The channel id is fixed: `em_default` (`PushNotificationCenter.ChannelId`).

## Using it from the application

`EmApp.PushNotifications` is a `PushNotificationCenter`, or `null` when the host did not turn the feature on.
Every event is raised on the UI thread.

| Member | Use |
| --- | --- |
| `Token` | Last Firebase token known on the device (kept in preferences), or `null`. |
| `TokenChanged` | A new token was issued. Send it to the server so the server can address this device. |
| `MessageReceived` | A message arrived while the app process is running (`PushMessage`: title, body, data). |
| `Tapped` | The user opened the app from a notification; receives the message's data fields. A tap that started the app is held and delivered to the first subscriber. |
| `RequestPermission()` | Ask for the notification permission at a moment the app chooses. |
| `RefreshToken()` | Ask Firebase for the current token; `TokenChanged` follows when it differs. |

## Sending from host code

On the API, `builder.AddPushNotifications()` also registers `IPushNotification` (namespace `Em.Api.Core.Push`), an
in-process service for host code: an approval hook, a scheduled job, a module action. It names no claim; the code
that calls it decides who may trigger a message. Get it from DI:

```csharp
var push = services.GetRequiredService<IPushNotification>();
```

Every method validates the message, copies it into the in-memory send queue and returns at once. The background
worker sends it, retries temporary failures, removes tokens Firebase no longer knows and writes the history shown in
Push Notification Manager. Nothing waits for Firebase, and the queue is lost when the API restarts.

```csharp
// One user, or several users (one message per user; empty and duplicate ids are ignored).
push.SendMessage(userId, "Your order 42 is ready.");
push.SendMessage(new[] { managerId, assistantId }, "Approval needed", "Order 42 waits for your signature.");

// One registered device (the id listed in Push Notification Manager).
push.SendDeviceMessage(deviceId, "Test", "Hello from the server.");

// Every registered device.
push.Broadcast("Maintenance", "The system restarts at 22:00.");

// With tap navigation, a tag and the source shown in the history.
await push.SendMessageAsync(userId, new PushNotification {
   Title = "Approval needed",
   Body = "Order 42 waits for your signature.",
   Navigation = "orders.editor",   // navigation name the app opens on tap
   NavigationArgument = "42",      // interpreted by that navigation
   Tag = "order-42",               // a newer message with the same tag replaces this one on the device
   Source = "Orders"               // shown in the history; at most 100 characters
}, ct);
```

Each of `SendMessage` (one user id or a `string[]`), `SendDeviceMessage` and `Broadcast` has three shapes:
the message only, a title and the message, or a `PushNotification`; each has an `Async` twin taking a
`CancellationToken`.

| Case | Synchronous methods | `Async` methods |
| --- | --- | --- |
| Queued | `true` | completes |
| Queue full (`QueueCapacity`) | `false`; the message is dropped and counted | `InvalidOperationException` |
| Another broadcast is queued or being sent (started from host code or from the manager) | `Broadcast` returns `false` | `BroadcastAsync` throws `InvalidOperationException` |
| Device id not registered | `KeyNotFoundException` | `KeyNotFoundException` |
| Empty id or message, too long title, reserved data key, payload over 4 KB | `ArgumentException` | `ArgumentException` |

For several users, `false` (or the exception) means at least one user's message was dropped; the others were queued.

Defaults:

- **Title.** A missing or blank title becomes `IPushNotification.DefaultTitle`: the host application name
  (`builder.ApplicationName`, by default the entry assembly name), cut to 255 characters, or `Notification` when that
  name is blank. Set `builder.ApplicationName` in `Program.cs` to the name users know; it is read when the service is
  first used, so it may be set before or after `AddPushNotifications()`.
- **Source.** A missing or blank `Source` becomes `Host` (`IPushNotification.DefaultSource`). For a broadcast, the
  source is also shown as the account that started it.
- The caller's `PushNotification` object is never changed.

Behaviour worth knowing:

- A user without a registered device is not reached; the history shows the message as failed with no device.
- A device message is read against the database when called (unknown id: `KeyNotFoundException`). When the device is
  removed, or registered by another user, before the worker sends it, it is not sent; the history shows it as failed.
- Only one broadcast exists at a time, shared with Push Notification Manager. It is sent page by page to the devices
  registered when it runs.
- While the service is switched off or no service account key is stored, queued messages are written to the
  history as skipped.
- Host sends are not written to the audit log (manager sends are); audit them in the calling code when needed.
- Keep confidential content out of the message: send an id and let the app load the details through the API, with
  the signed-in user's rights, after the tap.

`IPushNotificationSender` (`TrySendToUser`, `TrySendToUsers`, `SendToUserAsync`) stays available for modules and
uses the same queue; it does not fill a default title or source.

## Message format

Send **data messages** with `title` and `body` among the data fields. Firebase then always hands them to the app,
so the app builds the notification with the options above, in the foreground and the background alike, and the
other data fields reach `Tapped` when the user taps it.

A message with a `notification` part is shown by Android itself while the app is in the background, with the
channel `em_default` and the `em_notification` icon (both declared in the manifest by this library) but without the
accent colour. Its data fields still reach `Tapped`.

Keep confidential content out of the payload: it passes through Google's servers and may appear on the lock
screen. Send an id and let the app load the details through the API after the tap.

## Maintainer notes

- The Firebase binding marks `FirebaseMessaging.GetToken()` and `FirebaseMessagingService.OnNewToken` obsolete,
  although they are Firebase's current API; the warnings are suppressed at those two places only.
- `Xamarin.Firebase.Messaging` pulls newer AndroidX packages than the MAUI version in use. The AndroidX `Ktx`,
  LiveData and Lifecycle.Process packages are referenced explicitly in `Em.Ui.Maui.Core.csproj` at matching
  versions; without them the build fails with duplicate classes. Update them together with Firebase.
- Code: `Shared/PushNotificationOptions.cs`, `Shared/EmAppBuilder.PushNotifications.cs`,
  `Core/EmApp.PushNotifications.cs`, `Push/`, and the drawable
  `Platforms/Android/Resources/drawable/em_notification.xml`.
