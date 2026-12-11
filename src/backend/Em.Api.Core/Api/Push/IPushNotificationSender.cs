using Em.Api.Core.Models;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>
/// Sends push notifications from module code, in process. Get it from DI (for example
/// <c>GetService&lt;IPushNotificationSender&gt;()</c> in a service); it exists only when the host calls
/// <c>builder.AddPushNotifications()</c>.
/// </summary>
/// <remarks>
/// Every method validates the notification, copies it into the in-memory queue and returns at once; a background
/// worker sends it to every registered device of the user. Nothing waits for Firebase. While the service is switched
/// off or no key is stored, queued messages are skipped and counted. The queue is lost when the API restarts.
/// Users without a registered device are simply not reached.
/// </remarks>
public interface IPushNotificationSender
{
   /// <summary>Queues <paramref name="notification"/> for every device of one user.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="notification">Title, body and optional navigation; copied when queued.</param>
   /// <returns><c>false</c> when the queue is full and the notification was dropped.</returns>
   /// <exception cref="ArgumentException">The user id is empty or <paramref name="notification"/> is invalid (see <see cref="PushNotification.Validate"/>).</exception>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   bool TrySendToUser(string userId, PushNotification notification);

   /// <summary>Queues <paramref name="notification"/> for every device of each user; one queued message per user.</summary>
   /// <param name="userIds">The users to reach; duplicates and empty ids are ignored.</param>
   /// <param name="notification">Title, body and optional navigation; copied when queued.</param>
   /// <returns><c>false</c> when the queue was full for at least one user, whose message was dropped.</returns>
   /// <exception cref="ArgumentException"><paramref name="notification"/> is invalid.</exception>
   /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
   bool TrySendToUsers(IEnumerable<string> userIds, PushNotification notification);

   /// <summary>Queues <paramref name="notification"/> for every device of one user; completes as soon as it is queued.</summary>
   /// <param name="userId">The user to reach.</param>
   /// <param name="notification">Title, body and optional navigation; copied when queued.</param>
   /// <param name="ct">Cancellation; only checked before queuing.</param>
   /// <exception cref="ArgumentException">The user id is empty or <paramref name="notification"/> is invalid.</exception>
   /// <exception cref="ArgumentNullException"><paramref name="notification"/> is <c>null</c>.</exception>
   /// <exception cref="InvalidOperationException">The queue is full and the notification was dropped; use <see cref="TrySendToUser"/> to get <c>false</c> instead.</exception>
   Task SendToUserAsync(string userId, PushNotification notification, CancellationToken ct = default);
}

/// <summary><see cref="IPushNotificationSender"/> over the in-memory <see cref="PushQueue"/>.</summary>
internal sealed class PushNotificationSender(PushQueue queue, PushRuntime runtime, ILogger<PushNotificationSender> logger) : IPushNotificationSender
{
   private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);
   private long _lastWarningTicks;

   public bool TrySendToUser(string userId, PushNotification notification) {
      ArgumentNullException.ThrowIfNull(notification);
      if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("The user id is required.", nameof(userId));
      notification.Validate();
      return Enqueue(userId.Trim(), notification);
   }

   public bool TrySendToUsers(IEnumerable<string> userIds, PushNotification notification) {
      ArgumentNullException.ThrowIfNull(userIds);
      ArgumentNullException.ThrowIfNull(notification);
      notification.Validate();
      var all = true;
      foreach (var userId in userIds.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal))
         all &= Enqueue(userId, notification);
      return all;
   }

   public Task SendToUserAsync(string userId, PushNotification notification, CancellationToken ct = default) {
      ct.ThrowIfCancellationRequested();
      if (!TrySendToUser(userId, notification)) throw new InvalidOperationException("The push notification queue is full; the notification was dropped.");
      return Task.CompletedTask;
   }

   private bool Enqueue(string userId, PushNotification notification) => Enqueue(PushQueueEntry.ForUser(userId, notification));

   /// <summary>Queues a prepared entry; counts it, or counts it as dropped and warns at most once a minute when the queue is full.</summary>
   internal bool Enqueue(PushQueueEntry entry) {
      if (queue.TryEnqueue(entry)) {
         runtime.CountEnqueued();
         return true;
      }
      var dropped = runtime.CountDropped();
      var now = DateTime.UtcNow.Ticks;
      var last = Interlocked.Read(ref _lastWarningTicks);
      if (now - last >= WarningInterval.Ticks && Interlocked.CompareExchange(ref _lastWarningTicks, now, last) == last)
         logger.LogWarning("The push notification queue is full ({Capacity} messages): notifications are dropped ({Dropped} since startup).",
            queue.Capacity, dropped);
      return false;
   }
}
