using Em.Api.Core.Models;

namespace Em.Api.Core.Push;

/// <summary>
/// Sends push notifications from host code, in process: to one user, several users, one device, or every device.
/// Get it from DI (for example <c>GetRequiredService&lt;IPushNotification&gt;()</c> in a service or a hosted service);
/// it exists only when the host calls <c>builder.AddPushNotifications()</c>. It names no claim: the code that calls it
/// decides who may trigger a message.
/// </summary>
/// <remarks>
/// <para>
/// Every method validates the message, copies it into the in-memory queue and returns at once; the background
/// worker sends it, writes the history and handles retries and expired tokens. Nothing waits for Firebase. While the
/// service is switched off or no key is stored, queued messages are written to the history as skipped. The queue is
/// lost when the API restarts. A user without a registered device is not reached (the history shows the message as
/// failed with no device).
/// </para>
/// <para>
/// Defaults: a missing or blank title is replaced by <see cref="DefaultTitle"/>, the host application name; a missing
/// or blank <see cref="PushNotification.Source"/> becomes <see cref="DefaultSource"/>. The caller's
/// <see cref="PushNotification"/> object is never changed.
/// </para>
/// <para>
/// Results: the synchronous methods return <c>false</c> when the message was not queued because the queue is full
/// (or, for <see cref="Broadcast(PushNotification)"/>, because another broadcast is queued or running). The
/// <c>Async</c> methods throw <see cref="InvalidOperationException"/> in those cases instead. Both throw
/// <see cref="ArgumentException"/> for invalid input (see <see cref="PushNotification.Validate"/>) and
/// <see cref="KeyNotFoundException"/> for a device id that is not registered.
/// </para>
/// </remarks>
public interface IPushNotification
{
   /// <summary>Source written to the history when the message names none.</summary>
   public const string DefaultSource = "Host";

   /// <summary>
   /// Title used when a call gives none or a blank one: the host application name (<c>builder.ApplicationName</c>,
   /// by default the entry assembly name), cut to <see cref="PushNotification.MaxTitleLength"/> characters, or
   /// <c>Notification</c> when that name is blank.
   /// </summary>
   string DefaultTitle { get; }

   #region One or several users

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when the queue is full and the message was dropped.</returns>
   /// <exception cref="ArgumentException">The user id or the message is empty, or the message is too large.</exception>
   bool SendMessage(string userId, string message);

   /// <summary>Queues a message with its own title for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when the queue is full and the message was dropped.</returns>
   /// <exception cref="ArgumentException">The user id or the message is empty, or the title or message is too long.</exception>
   bool SendMessage(string userId, string title, string message);

   /// <summary>Queues <paramref name="notification"/> (with its tap navigation, tag, data and source) for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <returns><c>false</c> when the queue is full and the message was dropped.</returns>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The user id is empty or <paramref name="notification"/> is invalid.</exception>
   bool SendMessage(string userId, PushNotification notification);

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for every device of each user; one message per user.</summary>
   /// <param name="userIds">The users to reach; empty and duplicate ids are ignored, an empty list queues nothing.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when the queue was full for at least one user, whose message was dropped.</returns>
   /// <exception cref="ArgumentNullException"><paramref name="userIds"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The message is empty or too large.</exception>
   bool SendMessage(string[] userIds, string message);

   /// <summary>Queues a message with its own title for every device of each user; one message per user.</summary>
   /// <param name="userIds">The users to reach; empty and duplicate ids are ignored, an empty list queues nothing.</param>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when the queue was full for at least one user, whose message was dropped.</returns>
   /// <exception cref="ArgumentNullException"><paramref name="userIds"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The message is empty, or the title or message is too long.</exception>
   bool SendMessage(string[] userIds, string title, string message);

   /// <summary>Queues <paramref name="notification"/> for every device of each user; one message per user.</summary>
   /// <param name="userIds">The users to reach; empty and duplicate ids are ignored, an empty list queues nothing.</param>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <returns><c>false</c> when the queue was full for at least one user, whose message was dropped.</returns>
   /// <exception cref="ArgumentNullException"><paramref name="userIds"/> or <paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException"><paramref name="notification"/> is invalid.</exception>
   bool SendMessage(string[] userIds, PushNotification notification);

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentException">The user id or the message is empty, or the message is too large.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the message was dropped.</exception>
   Task SendMessageAsync(string userId, string message, CancellationToken ct = default);

   /// <summary>Queues a message with its own title for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentException">The user id or the message is empty, or the title or message is too long.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the message was dropped.</exception>
   Task SendMessageAsync(string userId, string title, string message, CancellationToken ct = default);

   /// <summary>Queues <paramref name="notification"/> for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The user id is empty or <paramref name="notification"/> is invalid.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the message was dropped.</exception>
   Task SendMessageAsync(string userId, PushNotification notification, CancellationToken ct = default);

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for every device of each user; one message per user.</summary>
   /// <param name="userIds">The users to reach; empty and duplicate ids are ignored, an empty list queues nothing.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentNullException"><paramref name="userIds"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The message is empty or too large.</exception>
   /// <exception cref="InvalidOperationException">The queue was full for at least one user; the others were queued.</exception>
   Task SendMessageAsync(string[] userIds, string message, CancellationToken ct = default);

   /// <summary>Queues a message with its own title for every device of each user; one message per user.</summary>
   /// <param name="userIds">The users to reach; empty and duplicate ids are ignored, an empty list queues nothing.</param>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentNullException"><paramref name="userIds"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The message is empty, or the title or message is too long.</exception>
   /// <exception cref="InvalidOperationException">The queue was full for at least one user; the others were queued.</exception>
   Task SendMessageAsync(string[] userIds, string title, string message, CancellationToken ct = default);

   /// <summary>Queues <paramref name="notification"/> for every device of each user; one message per user.</summary>
   /// <param name="userIds">The users to reach; empty and duplicate ids are ignored, an empty list queues nothing.</param>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentNullException"><paramref name="userIds"/> or <paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException"><paramref name="notification"/> is invalid.</exception>
   /// <exception cref="InvalidOperationException">The queue was full for at least one user; the others were queued.</exception>
   Task SendMessageAsync(string[] userIds, PushNotification notification, CancellationToken ct = default);

   #endregion

   #region One device

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for one registered device.</summary>
   /// <param name="deviceId">Id of the device as listed in Push Notification Manager.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when the queue is full and the message was dropped.</returns>
   /// <exception cref="ArgumentException">The device id or the message is empty, or the message is too large.</exception>
   /// <exception cref="KeyNotFoundException">No device with <paramref name="deviceId"/> is registered.</exception>
   /// <remarks>The device and its owner are read from the database when called. A device removed, or registered by
   /// another user, before the message is sent is not reached; the history shows the message as failed.</remarks>
   bool SendDeviceMessage(string deviceId, string message);

   /// <summary>Queues a message with its own title for one registered device.</summary>
   /// <param name="deviceId">Id of the device as listed in Push Notification Manager.</param>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when the queue is full and the message was dropped.</returns>
   /// <exception cref="ArgumentException">The device id or the message is empty, or the title or message is too long.</exception>
   /// <exception cref="KeyNotFoundException">No device with <paramref name="deviceId"/> is registered.</exception>
   bool SendDeviceMessage(string deviceId, string title, string message);

   /// <summary>Queues <paramref name="notification"/> for one registered device.</summary>
   /// <param name="deviceId">Id of the device as listed in Push Notification Manager.</param>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <returns><c>false</c> when the queue is full and the message was dropped.</returns>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The device id is empty or <paramref name="notification"/> is invalid.</exception>
   /// <exception cref="KeyNotFoundException">No device with <paramref name="deviceId"/> is registered.</exception>
   bool SendDeviceMessage(string deviceId, PushNotification notification);

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for one registered device.</summary>
   /// <param name="deviceId">Id of the device as listed in Push Notification Manager.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation of the device lookup; checked before queuing.</param>
   /// <exception cref="ArgumentException">The device id or the message is empty, or the message is too large.</exception>
   /// <exception cref="KeyNotFoundException">No device with <paramref name="deviceId"/> is registered.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the message was dropped.</exception>
   Task SendDeviceMessageAsync(string deviceId, string message, CancellationToken ct = default);

   /// <summary>Queues a message with its own title for one registered device.</summary>
   /// <param name="deviceId">Id of the device as listed in Push Notification Manager.</param>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation of the device lookup; checked before queuing.</param>
   /// <exception cref="ArgumentException">The device id or the message is empty, or the title or message is too long.</exception>
   /// <exception cref="KeyNotFoundException">No device with <paramref name="deviceId"/> is registered.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the message was dropped.</exception>
   Task SendDeviceMessageAsync(string deviceId, string title, string message, CancellationToken ct = default);

   /// <summary>Queues <paramref name="notification"/> for one registered device.</summary>
   /// <param name="deviceId">Id of the device as listed in Push Notification Manager.</param>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <param name="ct">Cancellation of the device lookup; checked before queuing.</param>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException">The device id is empty or <paramref name="notification"/> is invalid.</exception>
   /// <exception cref="KeyNotFoundException">No device with <paramref name="deviceId"/> is registered.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the message was dropped.</exception>
   Task SendDeviceMessageAsync(string deviceId, PushNotification notification, CancellationToken ct = default);

   #endregion

   #region Every device

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for every registered device.</summary>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when another broadcast (from host code or from Push Notification Manager) is queued or
   /// being sent, or when the queue is full.</returns>
   /// <exception cref="ArgumentException">The message is empty or too large.</exception>
   /// <remarks>Only one broadcast exists at a time. It is sent page by page, user by user, to the devices registered
   /// when it runs, and appears in Push Notification Manager like a broadcast started there. The devices are counted
   /// from the database when called.</remarks>
   bool Broadcast(string message);

   /// <summary>Queues a message with its own title for every registered device.</summary>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <returns><c>false</c> when another broadcast is queued or being sent, or when the queue is full.</returns>
   /// <exception cref="ArgumentException">The message is empty, or the title or message is too long.</exception>
   bool Broadcast(string title, string message);

   /// <summary>Queues <paramref name="notification"/> for every registered device.</summary>
   /// <param name="notification">The message; copied, never changed. <see cref="PushNotification.Source"/> is also
   /// shown as the account that started the broadcast.</param>
   /// <returns><c>false</c> when another broadcast is queued or being sent, or when the queue is full.</returns>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException"><paramref name="notification"/> is invalid.</exception>
   bool Broadcast(PushNotification notification);

   /// <summary>Queues <paramref name="message"/> with the <see cref="DefaultTitle"/> for every registered device.</summary>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation of the device count; checked before queuing.</param>
   /// <exception cref="ArgumentException">The message is empty or too large.</exception>
   /// <exception cref="InvalidOperationException">Another broadcast is queued or being sent, or the queue is full.</exception>
   Task BroadcastAsync(string message, CancellationToken ct = default);

   /// <summary>Queues a message with its own title for every registered device.</summary>
   /// <param name="title">Visible title; <see cref="DefaultTitle"/> when <c>null</c> or blank.</param>
   /// <param name="message">Visible body.</param>
   /// <param name="ct">Cancellation of the device count; checked before queuing.</param>
   /// <exception cref="ArgumentException">The message is empty, or the title or message is too long.</exception>
   /// <exception cref="InvalidOperationException">Another broadcast is queued or being sent, or the queue is full.</exception>
   Task BroadcastAsync(string title, string message, CancellationToken ct = default);

   /// <summary>Queues <paramref name="notification"/> for every registered device.</summary>
   /// <param name="notification">The message; copied, never changed.</param>
   /// <param name="ct">Cancellation of the device count; checked before queuing.</param>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="ArgumentException"><paramref name="notification"/> is invalid.</exception>
   /// <exception cref="InvalidOperationException">Another broadcast is queued or being sent, or the queue is full.</exception>
   Task BroadcastAsync(PushNotification notification, CancellationToken ct = default);

   #endregion
}

/// <summary>
/// <see cref="IPushNotification"/> over the existing pipeline: user messages through <see cref="PushNotificationSender"/>,
/// device messages as queued device entries, broadcasts through the shared <see cref="PushBroadcaster"/> slot.
/// </summary>
internal sealed class PushNotifier(PushNotificationSender sender, IPushDeviceDirectory devices, PushBroadcaster broadcaster, string? applicationName)
   : IPushNotification
{
   /// <summary>Title used when the host application name is blank.</summary>
   internal const string FallbackTitle = "Notification";

   private const string QueueFull = "The push notification queue is full; the notification was dropped.";

   public string DefaultTitle { get; } = TitleFrom(applicationName);

   /// <summary>The default title made from a host application name.</summary>
   internal static string TitleFrom(string? applicationName) {
      var title = (applicationName ?? "").Trim();
      if (title.Length == 0) return FallbackTitle;
      return title.Length <= PushNotification.MaxTitleLength ? title : title[..PushNotification.MaxTitleLength].TrimEnd();
   }

   #region Users

   public bool SendMessage(string userId, string message) => SendMessage(userId, Text(null, message));
   public bool SendMessage(string userId, string title, string message) => SendMessage(userId, Text(title, message));
   public bool SendMessage(string userId, PushNotification notification) => sender.TrySendToUser(userId, Prepare(notification));

   public bool SendMessage(string[] userIds, string message) => SendMessage(userIds, Text(null, message));
   public bool SendMessage(string[] userIds, string title, string message) => SendMessage(userIds, Text(title, message));

   public bool SendMessage(string[] userIds, PushNotification notification) {
      ArgumentNullException.ThrowIfNull(userIds);
      return sender.TrySendToUsers(userIds, Prepare(notification));
   }

   public Task SendMessageAsync(string userId, string message, CancellationToken ct = default) => SendMessageAsync(userId, Text(null, message), ct);
   public Task SendMessageAsync(string userId, string title, string message, CancellationToken ct = default) => SendMessageAsync(userId, Text(title, message), ct);

   public Task SendMessageAsync(string userId, PushNotification notification, CancellationToken ct = default) {
      ct.ThrowIfCancellationRequested();
      return SendMessage(userId, notification) ? Task.CompletedTask : throw new InvalidOperationException(QueueFull);
   }

   public Task SendMessageAsync(string[] userIds, string message, CancellationToken ct = default) => SendMessageAsync(userIds, Text(null, message), ct);
   public Task SendMessageAsync(string[] userIds, string title, string message, CancellationToken ct = default) => SendMessageAsync(userIds, Text(title, message), ct);

   public Task SendMessageAsync(string[] userIds, PushNotification notification, CancellationToken ct = default) {
      ct.ThrowIfCancellationRequested();
      return SendMessage(userIds, notification)
         ? Task.CompletedTask
         : throw new InvalidOperationException("The push notification queue is full; the notification was dropped for at least one user.");
   }

   #endregion

   #region Device

   public bool SendDeviceMessage(string deviceId, string message) => SendDeviceMessage(deviceId, Text(null, message));
   public bool SendDeviceMessage(string deviceId, string title, string message) => SendDeviceMessage(deviceId, Text(title, message));

   public bool SendDeviceMessage(string deviceId, PushNotification notification) {
      var prepared = Prepare(notification);
      var id = DeviceId(deviceId);
      var device = devices.Find(id) ?? throw NotFound(id);
      return sender.Enqueue(PushQueueEntry.From(prepared, PushTargetKind.Device, device.UserId, device.DeviceId));
   }

   public Task SendDeviceMessageAsync(string deviceId, string message, CancellationToken ct = default) =>
      SendDeviceMessageAsync(deviceId, Text(null, message), ct);

   public Task SendDeviceMessageAsync(string deviceId, string title, string message, CancellationToken ct = default) =>
      SendDeviceMessageAsync(deviceId, Text(title, message), ct);

   public async Task SendDeviceMessageAsync(string deviceId, PushNotification notification, CancellationToken ct = default) {
      ct.ThrowIfCancellationRequested();
      var prepared = Prepare(notification);
      var id = DeviceId(deviceId);
      var device = await devices.FindAsync(id, ct) ?? throw NotFound(id);
      ct.ThrowIfCancellationRequested();
      if (!sender.Enqueue(PushQueueEntry.From(prepared, PushTargetKind.Device, device.UserId, device.DeviceId)))
         throw new InvalidOperationException(QueueFull);
   }

   private static string DeviceId(string deviceId) =>
      string.IsNullOrWhiteSpace(deviceId) ? throw new ArgumentException("The device id is required.", nameof(deviceId)) : deviceId.Trim();

   private static KeyNotFoundException NotFound(string deviceId) => new($"The push device '{deviceId}' is not registered.");

   #endregion

   #region Broadcast

   public bool Broadcast(string message) => Broadcast(Text(null, message));
   public bool Broadcast(string title, string message) => Broadcast(Text(title, message));

   public bool Broadcast(PushNotification notification) =>
      broadcaster.TryQueue(BroadcastEntry(Prepare(notification))).Status == PushBroadcastStatus.Queued;

   public Task BroadcastAsync(string message, CancellationToken ct = default) => BroadcastAsync(Text(null, message), ct);
   public Task BroadcastAsync(string title, string message, CancellationToken ct = default) => BroadcastAsync(Text(title, message), ct);

   public async Task BroadcastAsync(PushNotification notification, CancellationToken ct = default) {
      ct.ThrowIfCancellationRequested();
      var result = await broadcaster.TryQueueAsync(BroadcastEntry(Prepare(notification)), ct);
      switch (result.Status) {
         case PushBroadcastStatus.Busy: throw new InvalidOperationException(PushBroadcaster.BusyMessage);
         case PushBroadcastStatus.QueueFull: throw new InvalidOperationException("The push notification queue is full; the broadcast was dropped.");
      }
   }

   private static PushQueueEntry BroadcastEntry(PushNotification prepared) =>
      PushQueueEntry.From(prepared, PushTargetKind.AllDevices, null, startedBy: prepared.Source);

   #endregion

   /// <summary>A plain message: the title (or the default) and the body.</summary>
   private PushNotification Text(string? title, string? message) => new() { Title = title ?? "", Body = message ?? "" };

   /// <summary>A validated copy with the default title and source filled in; the caller's object is not changed.</summary>
   private PushNotification Prepare(PushNotification notification) {
      ArgumentNullException.ThrowIfNull(notification);
      var copy = new PushNotification {
         Title = string.IsNullOrWhiteSpace(notification.Title) ? DefaultTitle : notification.Title,
         Body = notification.Body ?? "",
         Data = new Dictionary<string, string>(notification.Data ?? new Dictionary<string, string>(), StringComparer.Ordinal),
         Navigation = notification.Navigation, NavigationArgument = notification.NavigationArgument, Tag = notification.Tag,
         Source = string.IsNullOrWhiteSpace(notification.Source) ? IPushNotification.DefaultSource : notification.Source.Trim()
      };
      copy.Validate();
      return copy;
   }
}
