using Em.Ui.Maui.Push;
using Em.Ui.Maui.Shared;

namespace Em.Ui.Maui.Core;

public partial class EmApp {
   /// <summary>
   /// Push notifications of this app, or <c>null</c> when the host did not call
   /// <see cref="EmAppBuilder.UsePushNotifications"/>.
   /// </summary>
   public PushNotificationCenter? PushNotifications { get; private set; }

   private static void InitPushNotifications(EmApp app, EmAppBuilder pars) {
      if (pars.PushNotifications is not { } options) return;
      var primary = app.Branding.LightTheme.Primary;
      var accent = options.AccentColor is { } color
         ? color.ToInt()
         : (primary.A << 24) | (primary.R << 16) | (primary.G << 8) | primary.B;
      app.PushNotifications = new PushNotificationCenter(options, accent);
      PushNotificationCenter.Current = app.PushNotifications;
   }

   private void ConfigurePushNotifications(MauiAppBuilder mauiBuilder) {
#if ANDROID
      if (PushNotifications is { } center) AndroidPushNotifications.Configure(mauiBuilder, center);
#endif
   }
}
