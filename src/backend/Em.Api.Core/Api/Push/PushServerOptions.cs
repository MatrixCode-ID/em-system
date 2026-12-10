namespace Em.Api.Core.Push;

/// <summary>Host options of push notifications, set through <c>builder.AddPushNotifications(o =&gt; ...)</c>.</summary>
public sealed class PushServerOptions
{
   /// <summary>
   /// Days a device may go without registering again before its row is removed (default 60). The mobile client
   /// registers again at sign in and at least once a day while it is used, so only abandoned installations expire.
   /// </summary>
   public int InactiveDeviceDays { get; set; } = 60;

   /// <summary>
   /// Messages the in-memory send queue holds at most (default 10 000). A module send that finds the queue full is
   /// dropped and counted; the queue is lost when the API restarts.
   /// </summary>
   public int QueueCapacity { get; set; } = 10_000;

   /// <summary>How long Firebase keeps a message for a device that is offline (default 24 hours, at most 28 days).</summary>
   public TimeSpan TimeToLive { get; set; } = TimeSpan.FromHours(24);

   /// <summary>
   /// Retries of a delivery that Firebase answered as temporarily unavailable, internal error or quota exceeded
   /// (default 3), with a growing pause between attempts.
   /// </summary>
   public int RetryCount { get; set; } = 3;

   /// <summary>Days a processed message stays in the history before the daily cleanup removes it (default 30).</summary>
   public int HistoryDays { get; set; } = 30;

   /// <summary>Checks the values; called once by <c>AddPushNotifications</c>.</summary>
   /// <exception cref="ArgumentOutOfRangeException">A value is outside its range.</exception>
   internal void Validate() {
      if (InactiveDeviceDays is < 1 or > 3650) throw new ArgumentOutOfRangeException(nameof(InactiveDeviceDays), "Use 1 to 3650 days.");
      if (QueueCapacity is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(QueueCapacity), "Use 1 to 1 000 000 messages.");
      if (TimeToLive < TimeSpan.Zero || TimeToLive > TimeSpan.FromDays(28))
         throw new ArgumentOutOfRangeException(nameof(TimeToLive), "Use zero to 28 days.");
      if (RetryCount is < 0 or > 10) throw new ArgumentOutOfRangeException(nameof(RetryCount), "Use 0 to 10 retries.");
      if (HistoryDays is < 1 or > 3650) throw new ArgumentOutOfRangeException(nameof(HistoryDays), "Use 1 to 3650 days.");
   }
}
