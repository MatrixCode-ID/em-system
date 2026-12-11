namespace Em.Ui.Maui.Shared;

public partial class EmAppBuilder {
   /// <summary>The permission settings set through <see cref="RequirePermissions"/>, or <c>null</c> when nothing is required.</summary>
   internal RequiredPermissionOptions? RequiredPermissions { get; private set; }

   /// <summary>
   /// Holds the app on a permission screen, before the login screen, until every permission added here is granted.
   /// The screen offers <c>Allow</c> while the system dialog can still be shown, and <c>Open settings</c> otherwise. The
   /// permissions are checked again every time the app returns to the foreground, so one that is revoked later holds the
   /// app again. The SYSTEM DEBUGGER account of a debug build is never held. Call it once during the application's
   /// initial configuration (not a module).
   /// </summary>
   /// <param name="options">Adds the required permissions and may change the texts of the screen.</param>
   /// <example>
   /// <code>
   /// builder.RequirePermissions(opt => opt
   ///    .Add(AppPermission.Notifications)
   ///    .Add(AppPermission.InstallPackages));
   /// </code>
   /// </example>
   public void RequirePermissions(Action<RequiredPermissionOptions> options) {
      ArgumentNullException.ThrowIfNull(options);
      var settings = new RequiredPermissionOptions();
      options(settings);
      RequiredPermissions = settings;
   }
}
