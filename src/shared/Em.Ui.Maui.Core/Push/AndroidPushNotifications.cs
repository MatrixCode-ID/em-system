#if ANDROID
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Gms.Tasks;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Firebase.Messaging;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.LifecycleEvents;
using Application = Android.App.Application;
using Task = Android.Gms.Tasks.Task;

[assembly: UsesPermission("android.permission.POST_NOTIFICATIONS")]
[assembly: MetaData("com.google.firebase.messaging.default_notification_channel_id", Value = Em.Ui.Maui.Push.PushNotificationCenter.ChannelId)]
[assembly: MetaData("com.google.firebase.messaging.default_notification_icon", Resource = "@drawable/em_notification")]

namespace Em.Ui.Maui.Push;

/// <summary>Android side of push notifications: channel, permission, token, display and taps.</summary>
internal static class AndroidPushNotifications {
   private const string LogTag = "EmPush";
   private const string FromNotificationExtra = "em_push_notification";
   private const int PermissionRequestCode = 0x5E51;
   private static int _nextNotificationId = System.Environment.TickCount & 0xFFFF;

   /// <summary>Hooks the main activity so the channel, permission, token and taps are handled.</summary>
   public static void Configure(MauiAppBuilder builder, PushNotificationCenter center) =>
      builder.ConfigureLifecycleEvents(events => events.AddAndroid(android => android
         .OnCreate((activity, _) => {
            EnsureChannel(activity, center);
            if (center.Options.RequestPermissionOnStart) RequestPermission(center, activity);
            RefreshToken(center);
            HandleIntent(center, activity.Intent);
         })
         .OnNewIntent((_, intent) => HandleIntent(center, intent))));

   public static void RequestPermission(PushNotificationCenter center, Activity? activity = null) {
      if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
      activity ??= Platform.CurrentActivity;
      if (activity is null) return;
      if (ContextCompat.CheckSelfPermission(activity, Manifest.Permission.PostNotifications) == Permission.Granted) return;
      ActivityCompat.RequestPermissions(activity, [Manifest.Permission.PostNotifications], PermissionRequestCode);
   }

   public static void RefreshToken(PushNotificationCenter center) {
      try {
         // The binding marks GetToken obsolete although it is Firebase's current token API.
#pragma warning disable CS0618
         FirebaseMessaging.Instance.GetToken().AddOnCompleteListener(new TokenListener(center));
#pragma warning restore CS0618
      } catch (Exception ex) {
         Android.Util.Log.Warn(LogTag, $"Cannot read the Firebase token: {ex.Message}");
      }
   }

   /// <summary>Handles a message from the Firebase service; runs on a background thread.</summary>
   public static void OnMessage(PushNotificationCenter center, RemoteMessage message) {
      var data = new Dictionary<string, string>(message.Data ?? new Dictionary<string, string>());
      var remote = message.GetNotification();
      var title = remote?.Title ?? data.GetValueOrDefault("title");
      var body = remote?.Body ?? data.GetValueOrDefault("body");
      var push = new PushMessage(title, body, data);

      center.RaiseMessageReceived(push);
      if ((title is not null || body is not null) && (center.Options.ShowWhenForeground || !IsAppInForeground()))
         Show(center, push);
   }

   private static bool IsAppInForeground() {
      var info = new ActivityManager.RunningAppProcessInfo();
      ActivityManager.GetMyMemoryState(info);
      return info.Importance == Importance.Foreground;
   }

   private static void EnsureChannel(Context context, PushNotificationCenter center) {
      if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
      if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
      var channel = new NotificationChannel(PushNotificationCenter.ChannelId, center.Options.ChannelName, NotificationImportance.High);
      if (center.Options.ChannelDescription.Length > 0) channel.Description = center.Options.ChannelDescription;
      manager.CreateNotificationChannel(channel);
   }

   private static void Show(PushNotificationCenter center, PushMessage message) {
      var context = Application.Context;
      EnsureChannel(context, center);

      var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
      if (launch is null) return;
      launch.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
      launch.PutExtra(FromNotificationExtra, true);
      foreach (var (key, value) in message.Data) launch.PutExtra(key, value);

      var id = Interlocked.Increment(ref _nextNotificationId);
      var tap = PendingIntent.GetActivity(context, id, launch, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

      var icon = context.Resources?.GetIdentifier(center.Options.SmallIconName, "drawable", context.PackageName) ?? 0;
      if (icon == 0) icon = context.ApplicationInfo?.Icon ?? 0;

      var builder = new NotificationCompat.Builder(context, PushNotificationCenter.ChannelId);
      builder.SetSmallIcon(icon);
      builder.SetColor(center.AccentColor);
      builder.SetContentTitle(message.Title);
      builder.SetContentText(message.Body);
      builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(message.Body));
      builder.SetPriority(NotificationCompat.PriorityHigh);
      builder.SetAutoCancel(true);
      builder.SetContentIntent(tap);
      var notification = builder.Build();

      if (OperatingSystem.IsAndroidVersionAtLeast(33)
          && ContextCompat.CheckSelfPermission(context, Manifest.Permission.PostNotifications) != Permission.Granted) return;
      NotificationManagerCompat.From(context)?.Notify(id, notification!);
   }

   private static void HandleIntent(PushNotificationCenter center, Intent? intent) {
      var extras = intent?.Extras;
      if (extras is null) return;
      if (!extras.GetBoolean(FromNotificationExtra) && !extras.ContainsKey("google.message_id")) return;

      var data = new Dictionary<string, string>();
      foreach (var key in extras.KeySet() ?? []) {
         if (key.StartsWith("google.", StringComparison.Ordinal) || key.StartsWith("gcm.", StringComparison.Ordinal)
             || key is "from" or "collapse_key" or FromNotificationExtra) continue;
         if (extras.Get(key)?.ToString() is { } value) data[key] = value;
      }
      // Cleared so a configuration change or a later OnCreate does not report the same tap again.
      intent!.RemoveExtra(FromNotificationExtra);
      intent.RemoveExtra("google.message_id");
      center.RaiseTapped(data);
   }

   private sealed class TokenListener(PushNotificationCenter center) : Java.Lang.Object, IOnCompleteListener {
      public void OnComplete(Task task) {
         if (task.IsSuccessful && task.Result?.ToString() is { } token) center.SetToken(token);
         else Android.Util.Log.Warn(LogTag, $"Firebase token request failed: {task.Exception?.Message}");
      }
   }
}

/// <summary>
/// Receives Firebase messages and new tokens for the app. Does nothing when the host did not turn push
/// notifications on.
/// </summary>
[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class EmFirebaseMessagingService : FirebaseMessagingService {
   // The binding marks OnNewToken obsolete although it is Firebase's current token callback.
#pragma warning disable CS0618, CS0672
   /// <inheritdoc />
   public override void OnNewToken(string token) {
      base.OnNewToken(token);
      PushNotificationCenter.Current?.SetToken(token);
   }
#pragma warning restore CS0618, CS0672

   /// <inheritdoc />
   public override void OnMessageReceived(RemoteMessage message) {
      base.OnMessageReceived(message);
      if (PushNotificationCenter.Current is { } center) AndroidPushNotifications.OnMessage(center, message);
   }
}
#endif
