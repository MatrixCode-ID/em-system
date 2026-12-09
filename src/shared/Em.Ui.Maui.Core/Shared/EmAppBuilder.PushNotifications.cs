namespace Em.Ui.Maui.Shared;

public partial class EmAppBuilder {
   /// <summary>
   /// The push notification settings set through <see cref="UsePushNotifications"/>, or <c>null</c> when
   /// the application does not use push notifications.
   /// </summary>
   internal PushNotificationOptions? PushNotifications { get; private set; }

   /// <summary>
   /// Turns on Firebase Cloud Messaging push notifications: the app keeps the device token, asks for the
   /// notification permission, shows received messages in its own notification channel and reports taps.
   /// Call it once during the application's initial configuration (not a module). The host must also add its
   /// <c>google-services.json</c> as a <c>GoogleServicesJson</c> item.
   /// </summary>
   /// <param name="options">An optional callback that changes the defaults of <see cref="PushNotificationOptions"/>.</param>
   /// <example>
   /// <code>
   /// builder.UsePushNotifications(opt => {
   ///    opt.ChannelName = "Tasks";
   ///    opt.AccentColor = Color.FromArgb("#ED101B");
   /// });
   /// </code>
   /// </example>
   public void UsePushNotifications(Action<PushNotificationOptions>? options = null) {
      var settings = new PushNotificationOptions();
      options?.Invoke(settings);
      PushNotifications = settings;
   }
}
