using Em.Api.Core;
using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Em.Api.Shared;

public partial class EmAppBuilder
{
   private bool _pushAdded;
   internal bool PushNotificationsAdded => _pushAdded;

   /// <summary>
   /// Turns on push notifications through Firebase Cloud Messaging: device registration for signed-in users,
   /// <see cref="IPushNotificationSender"/> for modules, <see cref="IPushNotification"/> for host code (users, one device or
   /// every device; the default title is <see cref="ApplicationName"/>), the Push Notification Manager actions of
   /// <see cref="IPushNotificationServices"/>, the runtime service switch, the background sender, and cleanup of
   /// inactive devices and old history.
   /// </summary>
   /// <remarks>
   /// Requires <c>tables/140-push.sql</c> and <c>views/vi_PushDevice.sql</c> on the core database (SQL Server or
   /// MySQL); startup fails without them. The service account key is uploaded in Push Notification Manager and kept
   /// encrypted in the database; without it the API runs and devices register, but messages are skipped. The send
   /// queue is in memory and one API instance per database is assumed. Guide: <c>doc/engine/engine-push-notifications.md</c>.
   /// </remarks>
   /// <param name="configure">Sets the host options.</param>
   /// <exception cref="InvalidOperationException">The method was already called.</exception>
   /// <exception cref="ArgumentOutOfRangeException">An option is outside its range.</exception>
   public void AddPushNotifications(Action<PushServerOptions>? configure = null) {
      if (_pushAdded) throw new InvalidOperationException("AddPushNotifications may only be called once.");
      var options = new PushServerOptions();
      configure?.Invoke(options);
      options.Validate();
      _pushAdded = true;
      Services.AddSingleton(options);
      Services.AddSingleton<PushRuntime>();
      Services.AddSingleton<PushQueue>();
      Services.AddSingleton<IPushJobTracker>(sp => sp.GetRequiredService<PushQueue>());
      Services.AddSingleton<PushSettingsStore>();
      Services.AddSingleton<IPushGate, PushGate>();
      Services.AddSingleton<IPushKeyValidator, GooglePushKeyValidator>();
      Services.AddSingleton<IPushTransport, FirebasePushTransport>();
      Services.AddSingleton<PushDelivery>();
      Services.AddSingleton<PushHistoryWriter>();
      Services.AddSingleton<IPushDeviceDirectory, PushDeviceDirectory>();
      Services.AddSingleton<PushBroadcaster>();
      Services.AddSingleton<PushDispatcher>();
      Services.AddSingleton<PushNotificationSender>();
      Services.AddSingleton<IPushNotificationSender>(sp => sp.GetRequiredService<PushNotificationSender>());
      // ApplicationName is read when the service is first resolved, so a host may set it after this call.
      Services.AddSingleton<IPushNotification>(sp => new PushNotifier(sp.GetRequiredService<PushNotificationSender>(),
         sp.GetRequiredService<IPushDeviceDirectory>(), sp.GetRequiredService<PushBroadcaster>(), ApplicationName));
      // Joins push registrations into the User Editor's device list and removes them with a device.
      Services.AddSingleton<IUserDeviceSource, PushUserDeviceSource>();
      // Registration needs no claim (a session of a stored user is enough); every manager action names its claim.
      AddService<IPushNotificationServices, PushNotificationServices>(enforceClaims: false);
      AddClaims(ClaimAction.Create<PushNotificationServices>(IPushNotificationServices.ManagerClaim));
      Services.AddHostedService<PushMaintenance>();
      Services.AddHostedService<PushSendWorker>();
   }
}
