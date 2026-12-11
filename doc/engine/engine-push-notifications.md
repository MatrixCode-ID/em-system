# Push notifications

Push notifications reach a user's Android devices through Firebase Cloud Messaging (FCM), even while the app is
closed. The engine covers both ends:

- **API** (`Em.Api.Core`): device registration per user, a background sender over the FCM HTTP v1 API (through
  FirebaseAdmin), the service account key stored encrypted in the database, a send history, cleanup of inactive
  devices, and two in-process services for sending: `IPushNotification` for host code and `IPushNotificationSender`
  for modules.
- **Desktop** (`Em.Ui.Wpf.Controls`): the **Push Notification Manager** (key, service switch, devices, queue,
  history, sending a message), and the **Devices** tab of the User Editor (`Em.Ui.Wpf.Core`).
- **Mobile** (`Em.Ui.Maui.Core`): receiving and showing notifications on Android, registering the device for the
  signed-in user and removing it at sign out, and opening a screen when a notification is tapped.

There are no built-in triggers: the engine sends nothing by itself. Host or module code decides when to send and
what to say, for example from an approval hook (see [Sending from host code](#sending-from-host-code)).

## Enable it on the API

```csharp
var app = EmApp.BuildApp(args, builder => {
   builder.ApplicationName = "Sample App";   // default title of host messages
   builder.AddPushNotifications(o => {
      o.InactiveDeviceDays = 60;
      o.HistoryDays = 30;
   });
});
```

`AddPushNotifications` may be called once. It registers the push actions (`IPushNotificationServices`), the claim of
the manager, the service switch, `IPushNotification`, `IPushNotificationSender`, the background sender and the daily
cleanup, and joins push registrations into the User Editor's device list. Without the call none of this exists:
clients get 404 from the push actions and treat the feature as off, and the Devices tab shows sessions only.

The example host `Em.Api` calls it by default; turn it off with `"modules": { "pushNotifications": false }` in
`emapi-config.json` or `EM_MODULE_PUSHNOTIFICATIONS=false`.

`PushServerOptions`:

| Option | Default | Range | Meaning |
| --- | --- | --- | --- |
| `InactiveDeviceDays` | 60 | 1-3650 | A device that has not registered again for this many days is removed. The mobile client registers at sign in and at least once a day while it is used, so only abandoned installations expire. |
| `QueueCapacity` | 10 000 | 1-1 000 000 | Messages the in-memory send queue holds. A send that finds it full is dropped and counted. |
| `TimeToLive` | 24 hours | 0-28 days | How long Firebase keeps a message for a device that is offline. |
| `RetryCount` | 3 | 0-10 | Retries, with a growing pause, when Firebase answers unavailable, internal error or quota exceeded. |
| `HistoryDays` | 30 | 1-3650 | Days a processed message stays in the history. |

A value outside its range throws `ArgumentOutOfRangeException` from `AddPushNotifications`.

`Em.Api.Core` depends on the `FirebaseAdmin` package (3.7.1, Apache-2.0) for sending; its notice is in
`THIRD-PARTY-NOTICES.md`.

### Database

Run on the core database, after `tables/010-core.sql`:

1. `doc/sqlscript/mssql/tables/140-push.sql`: `ta_PushDevice` (one row per app installation bound to one user, with
   its registration token), `ta_PushMessage` and `ta_PushMessageDevice` (the send history and its result per
   device).
2. `doc/sqlscript/mssql/views/vi_PushDevice.sql`: the device list without the token itself; only its last 8
   characters are shown.

MySQL: the same names under `doc/sqlscript/mysql/`. Both scripts are idempotent. At startup the host checks that
the tables and the view exist and stops with a message naming the scripts when they do not. A host that does not
call `AddPushNotifications()` needs neither script, and the Devices tab works without them.

The MySQL scripts were written alongside the SQL Server ones; push notifications have been run against SQL Server
only.

### Stored settings

Settings live in `ta_Meta`. None has to exist: a missing key means the default below.

| Key | Content | Default when missing |
| --- | --- | --- |
| `Em.Push.Settings` | JSON: `revision`, the encrypted service account key (`credential`), `projectId`, `clientEmail`, `privateKeyId`, `updatedBy`, `updatedAt`. | Not configured, revision 0. |
| `Em.Push.Key` | AES-GCM key (32 bytes, base64) that encrypts the service account key. | Created when the first key is saved. Back it up with the settings; without it a stored key cannot be read. |
| `Em.Push.ServiceEnabled` | Service switch. | `true` (on). |

### Service account key

Sending needs the JSON key of a Firebase service account (Firebase console, Project settings, Service accounts). It
is uploaded in Push Notification Manager (**Upload key**), never read from a file or the host configuration.

When a key is saved, the server:

- checks the file: at most 65 536 characters, `type` is `service_account`, and `project_id`, `client_email` and
  `private_key` are present;
- asks Google once for an access token with it, waiting at most 30 seconds, to prove the key works;
- encrypts it with AES-GCM and stores it with a new revision, comparing the revision the manager last read under a
  row lock.

| Answer | When | Stored |
| --- | --- | --- |
| 400 | The file is not a service account key, the private key cannot be read, or Google refuses the key (for example disabled or deleted). The message names the problem. | No |
| 502 | Google cannot be reached or does not answer within 30 seconds. Try again when the server has internet access. | No |
| 409 | The settings changed since the manager read them (another administrator saved or removed a key). Reload first. | No |

The key is never returned to a client: the manager only sees the project id, client email, private key id and who
changed it when. **Remove key** deletes it; messages are skipped afterwards. Saving or removing a key takes effect at
once, without a restart, and is audited without the key itself.

### Service switch and skipped messages

The switch **Push service** in the manager (the shared service switch, `IFeatureServiceServices`
`GetMeta_PushServiceState` / `PostMeta_PushServiceState`, administrators only) turns sending on or off at once.

Without a key, or while the switch is off, the API keeps running and devices still register, but every queued
message is written to the history as **skipped** and counted; a warning is logged once each time the state changes,
not per message. A broadcast that is running stops before its next page when the key is removed, replaced or the
service is switched off: devices not reached yet are left out and the message ends as partly sent, or skipped when
nothing was sent.

## Claims and access

| Who | May |
| --- | --- |
| `Administrative Tools:Push Notification Manager Access` (`IPushNotificationServices.ManagerClaim`) | Every manager action: status, key, devices, sending, queue, history, clear history. |
| A session of a stored, active user (no claim) | Register and unregister the caller's own device. |
| `Administrative Tools:User Manager Access` | The Devices tab of the User Editor and Remove device (see [Devices of a user](#devices-of-a-user)). |

The built-in system accounts (SYSTEM DEBUGGER and SYSTEM ADMIN, which have no user row) cannot register a device:
the server answers 400 and the mobile client does not try. A simulated sign in of a stored user registers like a
normal sign in.

## Push Notification Manager (WPF)

![Push Notification Manager, Devices tab](images/push-manager-devices.png)

The manager is in **Tools** (navigation `admin.push`, `EmApp.PushNotificationNavigationName`) for holders of the
manager claim. Its tables are `MatrixGrid` controls, so it lives in `Em.Ui.Wpf.Controls` and is registered by
**`builder.UseDocuments()`**: a WPF host that does not call `UseDocuments()` has no Push Notification Manager. The
menu entry is also hidden while the server does not declare push notifications.

- **Toolbar**: Refresh, Upload key (a `.json` file), Remove key (with confirmation), and the **Push service**
  switch.
- **Status** card: configured or not, service on or off, project id, client email, private key id, last change;
  counters since the API started (Enqueued: messages put in the queue; Sent, Failed and Removed: per device;
  Skipped and Dropped: per message); the last broadcast and the last error.
- **Send a message**: target **Selected device** (the row selected in the Devices tab), **User** (an account,
  chosen from active users that have at least one registered device; a selected device fills in its account) or **All devices**; title and body only, so a
  tap opens the app. One device or one user is sent at once, bypassing the queue, and the result per device is
  shown below; a user without a registered device gets the note *The user has no registered device.* **All
  devices** asks for confirmation with the number of registered devices, then queues one broadcast; only one
  broadcast runs at a time, and a second one answers 409 (503 when the queue is full). Manager sends are audited.
- **Devices** tab: every registered device (account, name, device, platform, app id, token tail, last seen,
  registered), with search and pages of 50. **Delete device** (toolbar or context menu) removes the row after
  confirmation; the app registers again at its next sign in.
- **Queue** tab: the queue against its capacity, the job being sent (for example a broadcast with 212 of 412
  devices), the worker state (running, or skipping because the service is off or no key is stored), and the history:
  messages still queued or being sent first, then the stored history, filtered by date, status and text. Selecting a
  message shows its title, body, source, target, times, where a tap goes and its result per device (sent, token
  removed, failed with the Firebase error code). The tab refreshes the queue every 5 seconds while it is visible.
- **Clear history** removes the whole stored history after a confirmation that names the number of messages; queued
  messages and a message being sent are kept. It is audited with the account and the count.

![Push Notification Manager, Queue tab](images/push-manager-queue.png)

### History

Every processed message is written to the history after it was sent (or skipped): source, target, title, body,
where a tap goes (`em.nav` and `em.arg`), state (sent, partly sent, failed, skipped, sending) and counts, with one
result row per device. Other data fields of the message are not stored. Messages from the manager have the source
`Manager · <account>`, host messages the source passed by the caller (default `Host`). History older than
`HistoryDays` is removed daily. A broadcast that a previous run left as sending (the API stopped) is finished at
startup from the counts written so far.

The history is not an outbox: messages still in the queue are lost when the API restarts.

## Sending from module code

`IPushNotificationSender` (namespace `Em.Api.Core.Push`) is the in-process sender for module services:

```csharp
var sender = GetService<IPushNotificationSender>();   // null when the host did not call AddPushNotifications()
sender?.TrySendToUser(userId, new PushNotification {
   Title = "Approval needed",
   Body = "Order 42 waits for your signature.",
   Source = "Orders"
});
```

| Member | Full queue |
| --- | --- |
| `bool TrySendToUser(string userId, PushNotification notification)` | Returns `false`; the message is dropped and counted. |
| `bool TrySendToUsers(IEnumerable<string> userIds, PushNotification notification)` | Returns `false` when at least one user's message was dropped. Empty and duplicate ids are ignored. |
| `Task SendToUserAsync(string userId, PushNotification notification, CancellationToken ct = default)` | Throws `InvalidOperationException`. |

All of them validate the notification (`ArgumentException`), copy it into the queue and return at once; none waits
for Firebase. Unlike `IPushNotification`, the sender fills no default title or source.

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

## Data keys and limits

Messages are sent as **data messages**: the visible title and body travel as the data fields `title` and `body`,
next to the engine's keys (`PushDataKeys`):

| Key | Content |
| --- | --- |
| `em.nav` | Navigation name the app opens on tap (`PushNotification.Navigation`). |
| `em.arg` | Text argument of that navigation (`PushNotification.NavigationArgument`), interpreted by the navigation itself. |
| `em.user` | Id of the user the message is for; always set by the sender. |
| `em.tag` | Tag (`PushNotification.Tag`): a newer notification with the same tag replaces the older one on the device. |

`PushNotification.Validate()` rejects with `ArgumentException`: an empty title or body, a title over 255 characters,
a source over 100 characters, a data key that Firebase reserves (`from`, `message_type`, `collapse_key`,
`notification`, keys starting with `google.` or `gcm.`), `title` or `body` as a data key, a data key starting with
the engine prefix `em.`, and a payload over 4 KB (`MaxPayloadBytes` = 4096 bytes, counted with the user id).

Data says where to go, not what is confidential: it passes through Google's servers and is shown to whoever holds
the device.

## Mobile client (MAUI Android)

`Em.Ui.Maui.Core` owns everything on the device: the Firebase messaging service, the notification channel, the
notification permission, the device token, showing notifications, registering the device for the signed-in user and
reporting taps. A host only turns it on and supplies its Firebase project file.

### Requirements

- Android 7.0 (API level 24) or later. The current Firebase and AndroidX libraries require it, so
  `Em.Ui.Maui.Core` and every host using it declare `SupportedOSPlatformVersion` 24.
- Google Play services on the device. Devices without them (for example without Google Mobile Services) receive
  nothing.
- A Firebase project with an Android app registered under the host's `ApplicationId`.

### Enable it in a MAUI host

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

### Options

`PushNotificationOptions`, every property optional:

| Property | Default | Meaning |
| --- | --- | --- |
| `ChannelName` | `Notifications` | Channel name in the Android notification settings of the app. |
| `ChannelDescription` | empty | Channel description in the same settings. |
| `SmallIconName` | `em_notification` | Drawable for the status bar icon: a white glyph on transparent. The library carries a bell under this name; a host may supply its own drawable under another name, or under the same name to replace it. |
| `AccentColor` | primary colour of the light branding theme | Accent colour of notifications the app builds. |
| `RequestPermissionOnStart` | `true` | Ask for the notification permission (Android 13 and later) when the main activity is created. Ignored when the host requires `AppPermission.Notifications` through `RequirePermissions`: the [permission screen](engine-maui-experience.md#required-permissions) asks instead. |
| `ShowWhenForeground` | `true` | Show a notification for a message that arrives while the app is open. When `false`, the message only raises `MessageReceived`. |

The channel id is fixed: `em_default` (`PushNotificationCenter.ChannelId`).

### Using it from the application

`EmApp.PushNotifications` is a `PushNotificationCenter`, or `null` when the host did not turn the feature on.
Every event is raised on the UI thread.

| Member | Use |
| --- | --- |
| `Token` | Last Firebase token known on the device (kept in preferences), or `null`. |
| `TokenChanged` | A new token was issued. The app registers it on the server by itself (see [Registration and the session](#registration-and-the-session)). |
| `MessageReceived` | A message arrived while the app process is running (`PushMessage`: title, body, data). |
| `Tapped` | The user opened the app from a notification; receives the message's data fields. A tap that started the app is held and delivered to the first subscriber. The engine itself subscribes to open the navigation of the tap (see [Opening a screen from a tap](#opening-a-screen-from-a-tap)). |
| `RequestPermission()` | Ask for the notification permission at a moment the app chooses. |
| `RefreshToken()` | Ask Firebase for the current token; `TokenChanged` follows when it differs. |
| `InstallId` | Installation id of the app, shared with the session information and the push registration. |
| `DeleteTokenAsync()` | Delete the Firebase token and forget it locally; the engine calls it when a session ends. |

### Registration and the session

When the API has push notifications and the host called `UsePushNotifications`, the app keeps the device's
registration in step with the session by itself (`PushRegistrationCoordinator` in `Em.Ui.Core`); there is nothing
to call:

- **Sign in** (also a restored session and a simulated sign in of a stored user): the token is registered for the
  user (`PostMeta_PushDeviceRegister`), or Firebase is asked for one when the device has none yet. It never holds the
  sign in back, and a failure is only logged. The built-in system accounts are skipped. A server without push
  notifications answers 404; the app then stops trying until the next session.
- **New token**: registered while a session is active, ignored otherwise (it is registered at the next sign in).
- **Back to the foreground**: registered again when the last successful registration is older than 24 hours, so
  the server keeps a device that is used (`InactiveDeviceDays`).
- **Sign out**: while the session is still alive, the registration is removed on the server
  (`PostMeta_PushDeviceUnregister`, at most 5 seconds, a failure is ignored); then, on every path including an
  expired session, the app forgets the registered user and deletes its Firebase token, so messages for that user no
  longer arrive. A server that could not be told drops the row when Firebase reports the token as unregistered, or by
  retention.
- Steps are serialized: a sign in right after a sign out waits for the token deletion and registers a fresh token.

The registration carries the installation id (a ULID kept in the app preferences, shared with the session
information below), platform, application id and device name. On the server a token belongs to one user only: a
token or installation already registered for another user moves to the user registering it. Registration by a
built-in system account, an inactive or unknown user, an installation id that is not a ULID, an empty address, an
address over 4096 characters or an address kind other than a registration token answers 400.

A message whose `em.user` differs from the user registered on the device is not shown, in the foreground or the
background (it may have been sent before that user signed out there); a message without `em.user` is shown.

MAUI has no Switch User. If one is added, it must end the session through the same path as signing out
(`EndSessionCoreAsync`), so the old user's registration and token are removed.

### Opening a screen from a tap

A tap is decided by `PushTapRouter.Decide` (`Em.Ui.Core`), the same rule on every client:

- Without `em.nav` the tap opens home when someone is signed in; before sign in the login screen stays and home
  follows the sign in as usual.
- Without a session of a stored user (nobody signed in yet, or a built-in system account) the tap is kept and
  decided again once home is shown after the next sign in.
- When `em.user` names another user than the signed-in one, the notification's screen is not opened; home is opened
  instead. A kept tap that turns out to be for another user after sign in leaves the app on home.
- A notification without `em.user` is taken as meant for the signed-in user.
- Otherwise the app opens the navigation `em.nav` with `em.arg` (`NavigateTo`), if it is registered and the user may
  open it (`CanOpen`); if the navigation is not registered, the user may not open it, or the move is refused, home
  is opened instead and the reason is logged.

**Only the navigation name and its text argument reach the target screen. The screen loads its data through the
API with the rights of the signed-in user, and never takes data from the notification content.** The app does not
verify what a notification says, and a notification may be outdated by the time it is tapped; a tap without
`em.user` is accepted only because of this rule. Design every screen a notification may open so it shows nothing the
signed-in user may not see.

## Message format

The engine's sender always sends **data messages** with `title` and `body` among the data fields; send the same
shape when a message comes from elsewhere (for example a test from the Firebase console). Firebase then always hands them to the app,
so the app builds the notification with the options above, in the foreground and the background alike, and the
other data fields reach `Tapped` when the user taps it.

A message with a `notification` part is shown by Android itself while the app is in the background, with the
channel `em_default` and the `em_notification` icon (both declared in the manifest by this library) but without the
accent colour. Its data fields still reach `Tapped`.

Keep confidential content out of the payload: it passes through Google's servers and may appear on the lock
screen. Send an id and let the app load the details through the API after the tap.

## Devices of a user

Every session records which installation of which app opened it, so administrators can see and remove a user's
devices.

### Session device information (`X-Em-Client`)

WPF and MAUI clients send the header `X-Em-Client` (`Defaults.ClientHeader`) with every request: one line of
`key=value` pairs separated by `;`, each value escaped (`ClientHeaderProtocol`), for example
`installId=01K5Z0X9P7QW3M8V2ND6TJHFAB;platform=windows;os=10.0.26100;device=WS-07;appId=em.sample;appVersion=v1.0.0`.

| Key | WPF | MAUI |
| --- | --- | --- |
| `installId` | ULID created once per installation, kept under the host's `BaseRegKey` (subkey `Client`, value `InstallId`) | ULID kept in the app preferences, shared with the push registration |
| `platform` | `windows` | `android` |
| `os`, `device` | Windows version, machine name | Android version, manufacturer and model |
| `appId`, `appVersion` | Host app id and displayed version | Same |

The identity is `EmApp.ClientIdentity` on both clients (`ClientIdentity` in `Em.Ui.Core`); `ApiClient` sends it
through `ApiClient.DefaultClientIdentity`, set when the host is built.

The server reads the header only when a session is created (sign in, debug sign in) and when its refresh token is
rotated. It cuts every value to 255 characters, removes control characters, ignores unknown keys and drops an
installation id that is not a valid ULID. With the address the server saw (after the forwarded headers of the
proxy configuration) and the time, it stores the values in the session row's `json_object`, keeping anything else
already there; a rotation without the header keeps the device values and updates only the address and the time. No
table changes. The values are for display only and never decide access.

### Devices tab

![User Editor, Devices tab](images/user-editor-devices.png)

The User Editor has a **Devices** tab after Activity, for stored users other than the built-in system accounts,
shown to holders of **User Manager Access** (administrators and the debugger with the debug bypass always). It is
loaded when it is first opened. Each row is one installation: its active, unexpired sessions joined with its push
registration by installation id. A session opened before device details were recorded is its own *Unknown device*
row.

A row shows the platform icon, device name, operating system, application and version, the last IP address, when it
was last active, and two chips: **PUSH** (a token is registered), **NO PUSH** (Android without a token: permission
denied, or not signed in again since push was turned on) or **PUSH NOT SUPPORTED** (Windows desktop); and the number
of sessions, or **NO SESSION** for a device that is signed out but still holds a push token. Without
`AddPushNotifications()` on the host the tab lists sessions only.

**Remove device** asks for confirmation, then revokes every active session of that installation (it has to sign in
again) and deletes its push registration, in one transaction; it is audited as `System.Auth` `device.removed`
without tokens or hashes. When nothing of the installation is left, the server answers 404 and the tab reloads.

Actions: `ICredentialServices.GetMeta_UserDevices(string cUserId)` and
`ICredentialServices.PostMeta_UserDeviceRevoke(UserDeviceRevoke)` (`UserId`, and `InstallId`, or `SessionId` for an
unknown device). Both need User Manager Access; a built-in system account answers 400. On a debug token request,
only the SYSTEM DEBUGGER account itself bypasses the check; under Switch User the rights of the active account
apply, read from its roles.

## Audit

With the log server on, these are written to the audit log (never the key, never a full token, only its last 8
characters):

| Group | Kinds |
| --- | --- |
| `System.Push` | `key.saved`, `key.removed`, `device.deleted`, `sent` (from the manager), `broadcast.queued`, `history.cleared` |
| `System.Auth` | `device.removed` (Remove device in the Devices tab) |
| `System.Settings` | `service.changed` (the service switch) |

Messages sent through `IPushNotification` or `IPushNotificationSender` are not audited.

## Limitations

- **One API instance per database.** The send queue, the counters and the single broadcast slot live in the
  memory of one process.
- **The queue is in memory.** Messages not yet sent are lost when the API restarts; there is no outbox. The history
  only holds processed messages.
- **Registration tokens only.** Firebase installation ids (FID) are reserved in the schema but not accepted.
- **Android only.** No iOS, no desktop delivery; FCM topics are not used.
- **No built-in triggers.** Approval and other engine features do not send notifications; host or module code does.
- **Not tested in the engine:** delivery through a real Firebase project (the tests use a fake transport), the
  mobile client on a device or emulator, and push notifications on MySQL.

## Maintainer notes

- Server code: `src/backend/Em.Api.Core/Api/Push/` (actions, queue, worker, transport, settings, maintenance),
  `Api/Shared/EmAppBuilder.Push.cs`, `Api/Shared/EmSecretBox.cs` (AES-GCM envelope shared with SMTP, format unchanged),
  and for the Devices tab `Api/Core/SessionClientInfo.cs` and `Api/Core/UserDevices.cs`. Contracts:
  `Em.Libs/Api.Core.Models/IPushNotificationServices.cs`, `PushModels.cs`, `PushEntities.cs`, `UserDeviceModels.cs`,
  `Em.Libs/Shared/ClientHeaderProtocol.cs`.
- Clients: `Em.Ui.Core/Ui.Core/Push/` (`PushRegistrationCoordinator`, `PushTapRouter`),
  `Em.Ui.Core/Ui.Core/shared/ClientIdentity.cs`, `Em.Ui.Wpf.Controls/Push/` (manager, registered as `owned` in
  `scripts/sync-matrixgrid/map.json`), `Em.Ui.Wpf.Core/Navigations/UserDevicesVm.cs` and
  `Dialogs/RemoveDeviceDialog.xaml`.
- `MulticastMessage.Tokens` is marked obsolete by FirebaseAdmin although it is the current API; CS0618 is suppressed
  on that line only. `FirebasePushTransport` uses a named `FirebaseApp` per key revision, never the default
  instance, and refuses to go back to an older revision.
- Tests: `tests/Em.Libs.Tests/Push`, `tests/Em.Api.Core.Tests/Push` (fake transport),
  `tests/Em.Api.Core.IntegrationTests/Push` (SQL Server, including a host without push and a database without the
  push schema), `tests/Em.Ui.Core.Tests/PushRegistrationTests.cs`, `tests/Em.Ui.Wpf.Core.Tests/UserDevicesTests.cs`
  and `PushNotificationManagerTests.cs`.
- Local harnesses outside this repository: HTTP smoke against `Em.Api` on a temporary database
  (`..\.artefacts\em-system\scripts\push-notification-smoke`) and the render harness of the manager, dialogs and
  Devices tab (`..\.artefacts\em-system\scripts\push-render`), which produced the screenshots above.
- The Firebase binding marks `FirebaseMessaging.GetToken()` and `FirebaseMessagingService.OnNewToken` obsolete,
  although they are Firebase's current API; the warnings are suppressed at those two places only.
- `Xamarin.Firebase.Messaging` pulls newer AndroidX packages than the MAUI version in use. The AndroidX `Ktx`,
  LiveData and Lifecycle.Process packages are referenced explicitly in `Em.Ui.Maui.Core.csproj` at matching
  versions; without them the build fails with duplicate classes. Update them together with Firebase.
- Code: `Shared/PushNotificationOptions.cs`, `Shared/EmAppBuilder.PushNotifications.cs`,
  `Core/EmApp.PushNotifications.cs`, `Push/`, and the drawable
  `Platforms/Android/Resources/drawable/em_notification.xml`.
