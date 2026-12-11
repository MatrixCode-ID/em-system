using Em.Ui.Maui.Shared;
using Microsoft.Maui.Storage;
#if ANDROID
using Android;
using Android.Content;
using Android.Content.PM;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Microsoft.Maui.ApplicationModel;
using AndroidSettings = Android.Provider.Settings;
using AndroidUri = Android.Net.Uri;
using Application = Android.App.Application;
#endif

namespace Em.Ui.Maui.Permissions;

/// <summary>
/// The platform side of required permissions: whether each one is granted, the system dialog and the Settings page
/// that grant it, and whether the app's manifest declares it. On platforms other than Android every permission counts
/// as granted.
/// </summary>
internal static class RequiredPermissionsPlatform {
   private const string RequestedKeyPrefix = "em.permissions.requested.";
   private const int RequestCode = 0x5E52;
   // Manifest.Permission.PostNotifications exists from Android 13; the string is the same on every version.
   private const string PostNotifications = "android.permission.POST_NOTIFICATIONS";

   /// <summary>What the permission screen offers for <paramref name="permission"/> right now.</summary>
   public static RequiredPermissionState Check(AppPermission permission) {
#if ANDROID
      var context = Application.Context;
      var activity = Platform.CurrentActivity;
      switch (permission) {
         case AppPermission.Notifications: {
            var enabled = NotificationManagerCompat.From(context)?.AreNotificationsEnabled() == true;
            // Below Android 13 there is no dialog; a permission granted with notifications switched off in Settings
            // has none either.
            var dialog = OperatingSystem.IsAndroidVersionAtLeast(33) && !IsGranted(context, PostNotifications);
            return Decide(permission, enabled, dialog, activity, PostNotifications);
         }
         case AppPermission.InstallPackages:
            return Decide(permission,
               !OperatingSystem.IsAndroidVersionAtLeast(26) || context.PackageManager!.CanRequestPackageInstalls(), false, activity);
         case AppPermission.PreciseLocation:
            return Decide(permission, IsGranted(context, Manifest.Permission.AccessFineLocation), true, activity,
               Manifest.Permission.AccessFineLocation);
         case AppPermission.Camera:
            return Decide(permission, IsGranted(context, Manifest.Permission.Camera), true, activity, Manifest.Permission.Camera);
         case AppPermission.AllFiles:
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
               return Decide(permission, Android.OS.Environment.IsExternalStorageManager, false, activity);
            return Decide(permission,
               IsGranted(context, Manifest.Permission.ReadExternalStorage) && IsGranted(context, Manifest.Permission.WriteExternalStorage),
               true, activity, Manifest.Permission.ReadExternalStorage);
      }
#endif
      return RequiredPermissionState.Granted;
   }

   /// <summary>Shows the system dialog of <paramref name="permission"/>; nothing when it has none.</summary>
   public static void Request(AppPermission permission) {
#if ANDROID
      if (Platform.CurrentActivity is not { } activity) return;
      string[] names = permission switch {
         AppPermission.Notifications when OperatingSystem.IsAndroidVersionAtLeast(33) => [PostNotifications],
         // Android 12 and later ignore a request for fine location without coarse location.
         AppPermission.PreciseLocation => [Manifest.Permission.AccessFineLocation, Manifest.Permission.AccessCoarseLocation],
         AppPermission.Camera => [Manifest.Permission.Camera],
         AppPermission.AllFiles when !OperatingSystem.IsAndroidVersionAtLeast(30) =>
            [Manifest.Permission.ReadExternalStorage, Manifest.Permission.WriteExternalStorage],
         _ => []
      };
      if (names.Length == 0) {
         OpenSettings(permission);
         return;
      }
      Preferences.Default.Set(RequestedKeyPrefix + permission, true);
      ActivityCompat.RequestPermissions(activity, names, RequestCode);
#endif
   }

   /// <summary>Opens the Settings page where <paramref name="permission"/> is turned on for this app.</summary>
   public static void OpenSettings(AppPermission permission) {
#if ANDROID
      var context = Application.Context;
      var package = context.PackageName!;
      var packageUri = AndroidUri.Parse("package:" + package);
      Intent intent;
      if (permission == AppPermission.Notifications && OperatingSystem.IsAndroidVersionAtLeast(26)) {
         intent = new Intent(AndroidSettings.ActionAppNotificationSettings);
         intent.PutExtra(AndroidSettings.ExtraAppPackage, package);
      }
      else if (permission == AppPermission.InstallPackages && OperatingSystem.IsAndroidVersionAtLeast(26))
         intent = new Intent(AndroidSettings.ActionManageUnknownAppSources, packageUri);
      else if (permission == AppPermission.AllFiles && OperatingSystem.IsAndroidVersionAtLeast(30))
         intent = new Intent(AndroidSettings.ActionManageAppAllFilesAccessPermission, packageUri);
      else
         intent = new Intent(AndroidSettings.ActionApplicationDetailsSettings, packageUri);
      intent.AddFlags(ActivityFlags.NewTask);
      try {
         context.StartActivity(intent);
      }
      catch (ActivityNotFoundException) {
         // Some devices lack the specific page; the app details page always exists.
         context.StartActivity(new Intent(AndroidSettings.ActionApplicationDetailsSettings, packageUri).AddFlags(ActivityFlags.NewTask));
      }
#endif
   }

   /// <summary>
   /// The manifest permissions <paramref name="permission"/> needs that the app does not declare. A permission the
   /// manifest lacks can never be granted, so the app is told at startup instead of holding its users forever.
   /// </summary>
   public static IReadOnlyList<string> MissingDeclarations(AppPermission permission) {
#if ANDROID
      string[] needed = permission switch {
         AppPermission.Notifications when OperatingSystem.IsAndroidVersionAtLeast(33) => [PostNotifications],
         AppPermission.InstallPackages when OperatingSystem.IsAndroidVersionAtLeast(26) => [Manifest.Permission.RequestInstallPackages],
         AppPermission.PreciseLocation => [Manifest.Permission.AccessFineLocation, Manifest.Permission.AccessCoarseLocation],
         AppPermission.Camera => [Manifest.Permission.Camera],
         AppPermission.AllFiles when OperatingSystem.IsAndroidVersionAtLeast(30) => [Manifest.Permission.ManageExternalStorage],
         AppPermission.AllFiles => [Manifest.Permission.ReadExternalStorage, Manifest.Permission.WriteExternalStorage],
         _ => []
      };
      if (needed.Length == 0) return [];
      var context = Application.Context;
#pragma warning disable CA1422 // The flags overload is the one available on every supported version.
      var declared = context.PackageManager!.GetPackageInfo(context.PackageName!, PackageInfoFlags.Permissions)?.RequestedPermissions;
#pragma warning restore CA1422
      return [.. needed.Where(n => declared is null || !declared.Contains(n))];
#else
      return [];
#endif
   }

#if ANDROID
   private static bool IsGranted(Context context, string name) =>
      ContextCompat.CheckSelfPermission(context, name) == Permission.Granted;

   private static RequiredPermissionState Decide(AppPermission permission, bool granted, bool hasDialog,
      Android.App.Activity? activity, string? rationaleFor = null) {
      var requested = Preferences.Default.Get(RequestedKeyPrefix + permission, false);
      var rationale = rationaleFor is not null && activity is not null &&
                      ActivityCompat.ShouldShowRequestPermissionRationale(activity, rationaleFor);
      return RequiredPermissionRule.Decide(granted, hasDialog, requested, rationale);
   }
#endif
}
