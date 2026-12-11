namespace Em.Ui.Maui.Shared;

/// <summary>
/// A device permission the app can hold its users to through <see cref="EmAppBuilder.RequirePermissions"/>. Each one is
/// checked the way Android grants it, so a permission that was granted only in part does not count.
/// </summary>
public enum AppPermission {
   /// <summary>
   /// Notifications are allowed for the app: the runtime permission on Android 13 and later, and the app's notification
   /// switch in Settings on every version. Turned off in Settings, it is missing again.
   /// </summary>
   Notifications,

   /// <summary>
   /// The app may install packages, which Android lists as "Install unknown apps". There is no dialog for it: the user
   /// turns it on in Settings. Needed by a self-distributed app to install its own updates.
   /// </summary>
   InstallPackages,

   /// <summary>
   /// Precise location while the app is used. Approximate location alone does not count. Location in the background is
   /// not part of it. The host's manifest must declare <c>ACCESS_FINE_LOCATION</c> and <c>ACCESS_COARSE_LOCATION</c>.
   /// </summary>
   PreciseLocation,

   /// <summary>The camera. The host's manifest must declare <c>CAMERA</c>.</summary>
   Camera,

   /// <summary>
   /// Access to all files on shared storage. On Android 11 and later this is "All files access", turned on in Settings
   /// only, and the manifest must declare <c>MANAGE_EXTERNAL_STORAGE</c>; below that it is the storage runtime permission,
   /// and the manifest must declare <c>READ_EXTERNAL_STORAGE</c> and <c>WRITE_EXTERNAL_STORAGE</c>. Google Play refuses
   /// "All files access" for most apps; it suits apps distributed by other means.
   /// </summary>
   AllFiles
}

/// <summary>One required permission as the host set it up: what it is and how the permission screen explains it.</summary>
public sealed class RequiredPermission {
   internal RequiredPermission(AppPermission kind, string title, string reason) {
      Kind = kind;
      Title = title;
      Reason = reason;
   }

   /// <summary>The permission.</summary>
   public AppPermission Kind { get; }

   /// <summary>Its name on the permission screen.</summary>
   public string Title { get; }

   /// <summary>Why the app needs it, shown under <see cref="Title"/>.</summary>
   public string Reason { get; }
}

/// <summary>
/// The permissions the app requires before it can be used, set through <see cref="EmAppBuilder.RequirePermissions"/>.
/// Only what is added here is required; texts left out fall back to the English defaults of each permission.
/// </summary>
public sealed class RequiredPermissionOptions {
   private readonly List<RequiredPermission> _permissions = [];

   /// <summary>Heading of the permission screen. Default <c>Permissions required</c>.</summary>
   public string Title { get; set; } = "Permissions required";

   /// <summary>
   /// Sentence under the heading; empty uses the default, which names the application and says that it cannot be used
   /// until every permission below is allowed.
   /// </summary>
   public string Message { get; set; } = "";

   /// <summary>The permissions added so far, in the order they were added.</summary>
   public IReadOnlyList<RequiredPermission> Permissions => _permissions;

   /// <summary>
   /// Requires <paramref name="permission"/>. Adding the same permission twice is refused, so a typo in the setup does
   /// not go unnoticed.
   /// </summary>
   /// <param name="permission">The permission to require.</param>
   /// <param name="title">Its name on the permission screen; <c>null</c> or empty uses the default.</param>
   /// <param name="reason">Why the app needs it; <c>null</c> or empty uses the default.</param>
   /// <returns>These options, so calls can be chained.</returns>
   /// <exception cref="InvalidOperationException">When <paramref name="permission"/> was already added.</exception>
   public RequiredPermissionOptions Add(AppPermission permission, string? title = null, string? reason = null) {
      if (!Enum.IsDefined(permission)) throw new ArgumentOutOfRangeException(nameof(permission), permission, "Unknown permission.");
      if (_permissions.Any(p => p.Kind == permission))
         throw new InvalidOperationException($"The permission '{permission}' is already required.");
      _permissions.Add(new RequiredPermission(permission,
         string.IsNullOrWhiteSpace(title) ? DefaultTitle(permission) : title.Trim(),
         string.IsNullOrWhiteSpace(reason) ? DefaultReason(permission) : reason.Trim()));
      return this;
   }

   /// <summary>The default name of <paramref name="permission"/> on the permission screen.</summary>
   /// <param name="permission">The permission.</param>
   /// <returns>Its English name.</returns>
   public static string DefaultTitle(AppPermission permission) => permission switch {
      AppPermission.Notifications => "Notifications",
      AppPermission.InstallPackages => "Install app updates",
      AppPermission.PreciseLocation => "Precise location",
      AppPermission.Camera => "Camera",
      AppPermission.AllFiles => "All files access",
      _ => permission.ToString()
   };

   /// <summary>The default reason shown for <paramref name="permission"/>.</summary>
   /// <param name="permission">The permission.</param>
   /// <returns>An English sentence.</returns>
   public static string DefaultReason(AppPermission permission) => permission switch {
      AppPermission.Notifications => "Lets the app tell you about new tasks and updates.",
      AppPermission.InstallPackages => "Lets the app install its own updates. Android lists it as \"Install unknown apps\".",
      AppPermission.PreciseLocation => "Lets the app use your precise location while you use it. Approximate location is not enough.",
      AppPermission.Camera => "Lets the app take photos and scan codes.",
      AppPermission.AllFiles => "Lets the app read and save files anywhere on this device.",
      _ => ""
   };
}

/// <summary>What the permission screen offers for one required permission.</summary>
public enum RequiredPermissionState {
   /// <summary>The permission is granted; nothing to do.</summary>
   Granted,

   /// <summary>The system permission dialog can still be shown: the screen offers <c>Allow</c>.</summary>
   Request,

   /// <summary>
   /// Only Settings can grant it: the permission has no dialog, or Android no longer shows its dialog after the user
   /// refused. The screen offers <c>Open settings</c>.
   /// </summary>
   OpenSettings
}

/// <summary>
/// Decides what the permission screen offers for a permission, from what Android reports. Platform-neutral, so the rule
/// can be tested without a device.
/// </summary>
public static class RequiredPermissionRule {
   /// <summary>
   /// Decides the state of one permission. A permission that has a dialog is offered as <see cref="RequiredPermissionState.Request"/>
   /// until the app has asked once and Android stopped suggesting a rationale: after the user refused twice (or chose
   /// "Don't ask again") Android no longer shows the dialog, so Settings is the only way left.
   /// </summary>
   /// <param name="granted">Whether the permission is granted.</param>
   /// <param name="hasDialog">Whether Android has a runtime dialog for it in the current state.</param>
   /// <param name="requestedBefore">Whether the app has already shown the dialog for it on this installation.</param>
   /// <param name="showRationale">What Android answers to "should show request permission rationale".</param>
   /// <returns>What the permission screen offers.</returns>
   public static RequiredPermissionState Decide(bool granted, bool hasDialog, bool requestedBefore, bool showRationale) {
      if (granted) return RequiredPermissionState.Granted;
      if (!hasDialog) return RequiredPermissionState.OpenSettings;
      return !requestedBefore || showRationale ? RequiredPermissionState.Request : RequiredPermissionState.OpenSettings;
   }
}
