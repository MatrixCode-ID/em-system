using System.Text;

namespace Em.Api.Core.Models;

/// <summary>Kind of address a device is reached at.</summary>
public enum PushAddressKind
{
   /// <summary>Firebase Cloud Messaging registration token.</summary>
   RegistrationToken = 1,
   /// <summary>Firebase installation id; reserved, not accepted yet.</summary>
   InstallationId = 2
}

/// <summary>Who a push message is addressed to.</summary>
public enum PushTargetKind
{
   /// <summary>One device.</summary>
   Device = 1,
   /// <summary>Every device of one user.</summary>
   User = 2,
   /// <summary>Every registered device.</summary>
   AllDevices = 3
}

/// <summary>Outcome of a push message in the history.</summary>
public enum PushMessageState
{
   /// <summary>Every device received the message.</summary>
   Sent = 1,
   /// <summary>Some devices received the message.</summary>
   PartlySent = 2,
   /// <summary>No device received the message.</summary>
   Failed = 3,
   /// <summary>Not sent because the service is off or no key is configured.</summary>
   Skipped = 4,
   /// <summary>A broadcast still in progress.</summary>
   Sending = 5
}

/// <summary>Outcome of a push message on one device.</summary>
public enum PushDeviceResult
{
   /// <summary>Firebase accepted the message for the device.</summary>
   Sent = 1,
   /// <summary>Firebase no longer knows the token; the device row was removed.</summary>
   TokenRemoved = 2,
   /// <summary>The message failed for another reason.</summary>
   Failed = 3
}

/// <summary>What the background sender is doing with queued messages.</summary>
public enum PushWorkerState
{
   /// <summary>Messages are sent.</summary>
   Running = 1,
   /// <summary>Messages are skipped because the service switch is off.</summary>
   SkippingServiceOff = 2,
   /// <summary>Messages are skipped because no valid service account key is stored.</summary>
   SkippingNoKey = 3
}

/// <summary>Keys of notification data owned by the engine, shared by the server and the mobile client.</summary>
public static class PushDataKeys
{
   /// <summary>Prefix reserved for engine keys; callers cannot use it in their own data.</summary>
   public const string EnginePrefix = "em.";
   /// <summary>Navigation name opened when the notification is tapped.</summary>
   public const string Navigation = "em.nav";
   /// <summary>Optional text argument of the navigation.</summary>
   public const string Argument = "em.arg";
   /// <summary>Id of the user the message is for; a device shows it only while that user is registered there.</summary>
   public const string User = "em.user";
   /// <summary>Tag: a newer notification with the same tag replaces the older one.</summary>
   public const string Tag = "em.tag";
   /// <summary>Notification title.</summary>
   public const string Title = "title";
   /// <summary>Notification body.</summary>
   public const string Body = "body";
}

/// <summary>A notification sent by a module through the in-process push sender.</summary>
/// <remarks>
/// The message is sent as data only; the mobile client builds the visible notification from <see cref="Title"/> and
/// <see cref="Body"/>. Data holds where to go, not secret content: it is shown to whoever holds the device.
/// </remarks>
public sealed class PushNotification
{
   /// <summary>Largest payload Firebase accepts for a data message, in bytes.</summary>
   public const int MaxPayloadBytes = 4096;
   /// <summary>Longest title kept in the history.</summary>
   public const int MaxTitleLength = 255;
   /// <summary>Longest source name.</summary>
   public const int MaxSourceLength = 100;

   /// <summary>Visible title; required.</summary>
   public string Title { get; set; } = "";
   /// <summary>Visible body; required.</summary>
   public string Body { get; set; } = "";
   /// <summary>Additional data for the client. Keys cannot be Firebase reserved keys or start with <c>em.</c>.</summary>
   public Dictionary<string, string> Data { get; set; } = new(StringComparer.Ordinal);
   /// <summary>Navigation name opened on tap; <c>null</c> only opens the application.</summary>
   public string? Navigation { get; set; }
   /// <summary>Text argument the navigation interprets itself.</summary>
   public string? NavigationArgument { get; set; }
   /// <summary>Tag: a newer notification with the same tag replaces this one on the device.</summary>
   public string? Tag { get; set; }
   /// <summary>Name of the sending module, shown in the history; at most 100 characters.</summary>
   public string? Source { get; set; }

   /// <summary>Data keys Firebase reserves for itself.</summary>
   public static bool IsReservedKey(string key) =>
      key is "from" or "message_type" or "collapse_key" or "notification" ||
      key.StartsWith("google.", StringComparison.Ordinal) || key.StartsWith("gcm.", StringComparison.Ordinal);

   /// <summary>Builds the data sent to Firebase for one user: title, body, the engine keys, then the caller's data.</summary>
   /// <param name="userId">User the message is for, written to <c>em.user</c>.</param>
   public Dictionary<string, string> ToPayload(string userId) {
      var data = new Dictionary<string, string>(StringComparer.Ordinal) {
         [PushDataKeys.Title] = Title,
         [PushDataKeys.Body] = Body,
         [PushDataKeys.User] = userId
      };
      if (!string.IsNullOrWhiteSpace(Navigation)) data[PushDataKeys.Navigation] = Navigation;
      if (!string.IsNullOrWhiteSpace(NavigationArgument)) data[PushDataKeys.Argument] = NavigationArgument;
      if (!string.IsNullOrWhiteSpace(Tag)) data[PushDataKeys.Tag] = Tag;
      foreach (var (key, value) in Data) data[key] = value ?? "";
      return data;
   }

   /// <summary>Size of the payload in bytes, counting a 26-character user id.</summary>
   public int PayloadBytes() => ToPayload(new string('0', 26)).Sum(p => Encoding.UTF8.GetByteCount(p.Key) + Encoding.UTF8.GetByteCount(p.Value));

   /// <summary>Checks the notification before it is queued.</summary>
   /// <exception cref="ArgumentException">The title or body is empty, a data key is reserved or uses the engine prefix,
   /// the source is too long, or the payload is larger than <see cref="MaxPayloadBytes"/>.</exception>
   public void Validate() {
      if (string.IsNullOrWhiteSpace(Title)) throw new ArgumentException("The notification title is required.", nameof(Title));
      if (Title.Length > MaxTitleLength) throw new ArgumentException($"The notification title is longer than {MaxTitleLength} characters.", nameof(Title));
      if (string.IsNullOrWhiteSpace(Body)) throw new ArgumentException("The notification body is required.", nameof(Body));
      if (Source is { Length: > MaxSourceLength }) throw new ArgumentException($"The source is longer than {MaxSourceLength} characters.", nameof(Source));
      foreach (var key in Data.Keys) {
         if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A data key is empty.", nameof(Data));
         if (key is PushDataKeys.Title or PushDataKeys.Body || IsReservedKey(key))
            throw new ArgumentException($"The data key '{key}' is reserved.", nameof(Data));
         if (key.StartsWith(PushDataKeys.EnginePrefix, StringComparison.Ordinal))
            throw new ArgumentException($"The data key '{key}' uses the engine prefix '{PushDataKeys.EnginePrefix}'.", nameof(Data));
      }
      var size = PayloadBytes();
      if (size > MaxPayloadBytes) throw new ArgumentException($"The notification payload is {size} bytes; the limit is {MaxPayloadBytes}.");
   }
}

/// <summary>Registers the device of the calling user, sent by the mobile client after sign in.</summary>
public sealed class PushDeviceRegistration
{
   /// <summary>Installation ULID of the application.</summary>
   public string InstallId { get; set; } = "";
   /// <summary>Kind of address; only <see cref="PushAddressKind.RegistrationToken"/> is accepted.</summary>
   public PushAddressKind AddressKind { get; set; } = PushAddressKind.RegistrationToken;
   /// <summary>Registration token, at most 4096 characters.</summary>
   public string Address { get; set; } = "";
   /// <summary>Platform, for example <c>android</c>.</summary>
   public string Platform { get; set; } = "";
   /// <summary>Application id of the host.</summary>
   public string AppId { get; set; } = "";
   /// <summary>Device model for display.</summary>
   public string DeviceName { get; set; } = "";
}

/// <summary>Removes the device of the calling user, sent by the mobile client before sign out.</summary>
public sealed class PushDeviceUnregistration
{
   /// <summary>Installation ULID of the application.</summary>
   public string InstallId { get; set; } = "";
   /// <summary>Registration token; a row matching either the installation or the token is removed when it is the caller's.</summary>
   public string Address { get; set; } = "";
}

/// <summary>Uploaded service account key.</summary>
public sealed class PushCredentialUpload
{
   /// <summary>Content of the service account JSON file.</summary>
   public string Json { get; set; } = "";
   /// <summary>Revision the manager last read; a different stored revision answers 409.</summary>
   public long ExpectedRevision { get; set; }
}

/// <summary>Summary of the last broadcast since startup.</summary>
public sealed class PushBroadcastSummary
{
   /// <summary>History id of the broadcast.</summary>
   public string MessageId { get; set; } = "";
   /// <summary>Account that started it.</summary>
   public string StartedBy { get; set; } = "";
   /// <summary>When it was queued.</summary>
   public DateTime QueuedAtUtc { get; set; }
   /// <summary>When it finished; <c>null</c> while it runs.</summary>
   public DateTime? FinishedAtUtc { get; set; }
   /// <summary>Users addressed.</summary>
   public int Users { get; set; }
   /// <summary>Devices addressed.</summary>
   public int Devices { get; set; }
   /// <summary>Devices that received the message.</summary>
   public int Sent { get; set; }
   /// <summary>Tokens removed.</summary>
   public int Removed { get; set; }
   /// <summary>Devices that failed.</summary>
   public int Failed { get; set; }
   /// <summary>Whether the broadcast still runs.</summary>
   public bool Running => FinishedAtUtc is null;
}

/// <summary>Configuration and counters of the push service, for the manager. Never contains the key itself.</summary>
public sealed class PushStatusInfo
{
   /// <summary>Whether a valid service account key is stored.</summary>
   public bool Configured { get; set; }
   /// <summary>Whether the service switch is on.</summary>
   public bool ServiceEnabled { get; set; }
   /// <summary>Firebase project of the key.</summary>
   public string? ProjectId { get; set; }
   /// <summary>Service account email of the key.</summary>
   public string? ClientEmail { get; set; }
   /// <summary>Id of the private key.</summary>
   public string? PrivateKeyId { get; set; }
   /// <summary>Settings revision, sent back when the key is saved or removed.</summary>
   public long Revision { get; set; }
   /// <summary>Account that last changed the key.</summary>
   public string? UpdatedBy { get; set; }
   /// <summary>When the key was last changed.</summary>
   public DateTime? UpdatedAtUtc { get; set; }
   /// <summary>When the counters started.</summary>
   public DateTime StartedAtUtc { get; set; }
   /// <summary>Messages queued since startup.</summary>
   public long Enqueued { get; set; }
   /// <summary>Device deliveries accepted by Firebase since startup.</summary>
   public long Sent { get; set; }
   /// <summary>Device deliveries that failed since startup.</summary>
   public long Failed { get; set; }
   /// <summary>Tokens removed since startup because Firebase no longer knows them.</summary>
   public long Removed { get; set; }
   /// <summary>Messages skipped since startup because the service was off or not configured.</summary>
   public long Skipped { get; set; }
   /// <summary>Messages dropped since startup because the queue was full.</summary>
   public long Dropped { get; set; }
   /// <summary>Last send error, without any key material.</summary>
   public string? LastError { get; set; }
   /// <summary>When the last error happened.</summary>
   public DateTime? LastErrorAtUtc { get; set; }
   /// <summary>The last broadcast since startup, if any.</summary>
   public PushBroadcastSummary? LastBroadcast { get; set; }
}

/// <summary>One page of push devices.</summary>
public sealed class PushDevicePage
{
   /// <summary>Devices of the page.</summary>
   public List<vi_PushDevice> Items { get; set; } = [];
   /// <summary>Devices matching the search.</summary>
   public int Total { get; set; }
   /// <summary>Devices registered in total, without the search.</summary>
   public int AllDevices { get; set; }
}

/// <summary>A message sent from the manager to one device or one user.</summary>
public sealed class PushManagerSendRequest
{
   /// <summary><see cref="PushTargetKind.Device"/> or <see cref="PushTargetKind.User"/>.</summary>
   public PushTargetKind Target { get; set; } = PushTargetKind.Device;
   /// <summary>Device row for a device target.</summary>
   public string? PushDeviceId { get; set; }
   /// <summary>User for a user target.</summary>
   public string? UserId { get; set; }
   /// <summary>Title.</summary>
   public string Title { get; set; } = "";
   /// <summary>Body.</summary>
   public string Body { get; set; } = "";
}

/// <summary>Result of a message on one device.</summary>
public sealed class PushSendDeviceResult
{
   /// <summary>Device row.</summary>
   public string PushDeviceId { get; set; } = "";
   /// <summary>Device name.</summary>
   public string DeviceName { get; set; } = "";
   /// <summary>Account of the owning user.</summary>
   public string Account { get; set; } = "";
   /// <summary>Last 8 characters of the address.</summary>
   public string TokenTail { get; set; } = "";
   /// <summary>Outcome.</summary>
   public PushDeviceResult Result { get; set; }
   /// <summary>Firebase error code when not sent.</summary>
   public string? Error { get; set; }
}

/// <summary>Result of a message sent from the manager to one device or one user.</summary>
public sealed class PushSendReport
{
   /// <summary>History id of the message.</summary>
   public string MessageId { get; set; } = "";
   /// <summary>Whether sending was skipped because the service is off or not configured.</summary>
   public bool Skipped { get; set; }
   /// <summary>Why the message was skipped, or a note when there was no device.</summary>
   public string? Note { get; set; }
   /// <summary>Result per device.</summary>
   public List<PushSendDeviceResult> Devices { get; set; } = [];
}

/// <summary>A message sent from the manager to every registered device.</summary>
public sealed class PushBroadcastRequest
{
   /// <summary>Title.</summary>
   public string Title { get; set; } = "";
   /// <summary>Body.</summary>
   public string Body { get; set; } = "";
}

/// <summary>A broadcast placed in the background queue.</summary>
public sealed class PushBroadcastQueued
{
   /// <summary>History id of the broadcast.</summary>
   public string MessageId { get; set; } = "";
   /// <summary>Users addressed.</summary>
   public int Users { get; set; }
   /// <summary>Devices addressed.</summary>
   public int Devices { get; set; }
}

/// <summary>A message in the queue or being sent.</summary>
public sealed class PushQueueItem
{
   /// <summary>History id the message will be written under.</summary>
   public string MessageId { get; set; } = "";
   /// <summary>When it was queued.</summary>
   public DateTime QueuedAtUtc { get; set; }
   /// <summary>Sending module or manager account.</summary>
   public string Source { get; set; } = "";
   /// <summary>Kind of target.</summary>
   public PushTargetKind TargetKind { get; set; }
   /// <summary>Target text for display.</summary>
   public string Target { get; set; } = "";
   /// <summary>Title.</summary>
   public string Title { get; set; } = "";
   /// <summary>Whether this message is being sent now rather than waiting.</summary>
   public bool Sending { get; set; }
}

/// <summary>The job the worker is sending now.</summary>
public sealed class PushQueueJob
{
   /// <summary>History id.</summary>
   public string MessageId { get; set; } = "";
   /// <summary>Title.</summary>
   public string Title { get; set; } = "";
   /// <summary>Kind of target.</summary>
   public PushTargetKind TargetKind { get; set; }
   /// <summary>Devices processed so far.</summary>
   public int Processed { get; set; }
   /// <summary>Devices to process; zero while not yet known.</summary>
   public int Total { get; set; }
   /// <summary>Devices that failed so far.</summary>
   public int Failed { get; set; }
}

/// <summary>The background queue as the manager sees it.</summary>
public sealed class PushQueueInfo
{
   /// <summary>Messages waiting.</summary>
   public int Count { get; set; }
   /// <summary>Messages the queue holds at most.</summary>
   public int Capacity { get; set; }
   /// <summary>What the worker does with messages.</summary>
   public PushWorkerState WorkerState { get; set; }
   /// <summary>The job being sent now, if any.</summary>
   public PushQueueJob? Current { get; set; }
   /// <summary>The message being sent first, then the waiting messages in queue order.</summary>
   public List<PushQueueItem> Items { get; set; } = [];
}

/// <summary>One page of the message history, newest first.</summary>
public sealed class PushHistoryPage
{
   /// <summary>Messages of the page.</summary>
   public List<ta_PushMessage> Items { get; set; } = [];
   /// <summary>Messages matching the filter.</summary>
   public int Total { get; set; }
   /// <summary>Messages stored in total, without the filter.</summary>
   public int AllMessages { get; set; }
}

/// <summary>One message of the history with its result per device.</summary>
public sealed class PushHistoryMessage
{
   /// <summary>The message.</summary>
   public ta_PushMessage Message { get; set; } = new();
   /// <summary>Result per device.</summary>
   public List<ta_PushMessageDevice> Devices { get; set; } = [];
}
