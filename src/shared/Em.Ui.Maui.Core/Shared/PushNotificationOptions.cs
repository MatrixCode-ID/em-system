namespace Em.Ui.Maui.Shared;

/// <summary>
/// Host settings for Firebase Cloud Messaging push notifications, set through
/// <see cref="EmAppBuilder.UsePushNotifications"/>. Every property has a usable default, so the
/// callback only states what differs.
/// </summary>
/// <remarks>
/// The Firebase project itself is chosen by the host: it adds the <c>google-services.json</c> of its
/// Firebase Android app as a <c>GoogleServicesJson</c> item. Without that file Firebase does not start,
/// no token is issued and nothing is received.
/// </remarks>
public sealed class PushNotificationOptions {
   /// <summary>
   /// Channel name shown in the Android notification settings of the app. Default <c>Notifications</c>.
   /// </summary>
   public string ChannelName { get; set; } = "Notifications";

   /// <summary>Channel description shown in the Android notification settings; empty for none.</summary>
   public string ChannelDescription { get; set; } = "";

   /// <summary>
   /// Name of the drawable used as the small status bar icon. It must be a white glyph on a transparent
   /// background. Default <c>em_notification</c>, a bell carried by this library; a host may supply its own
   /// drawable under another name, or under the same name to replace it everywhere.
   /// </summary>
   public string SmallIconName { get; set; } = "em_notification";

   /// <summary>
   /// Accent colour of notifications built by the app; <c>null</c> uses the primary colour of the light
   /// theme in the host's branding.
   /// </summary>
   public Color? AccentColor { get; set; }

   /// <summary>
   /// Asks for the notification permission (Android 13 and later) when the app starts. Default
   /// <c>true</c>. Turn it off to ask at a better moment through
   /// <see cref="Em.Ui.Maui.Push.PushNotificationCenter.RequestPermission"/>. Ignored when the host requires
   /// <see cref="AppPermission.Notifications"/> through <see cref="EmAppBuilder.RequirePermissions"/>: the permission
   /// screen asks for it instead.
   /// </summary>
   public bool RequestPermissionOnStart { get; set; } = true;

   /// <summary>
   /// Shows a notification for a message that arrives while the app is open. Default <c>true</c>. When
   /// <c>false</c> such a message only raises <see cref="Em.Ui.Maui.Push.PushNotificationCenter.MessageReceived"/>.
   /// </summary>
   public bool ShowWhenForeground { get; set; } = true;
}
