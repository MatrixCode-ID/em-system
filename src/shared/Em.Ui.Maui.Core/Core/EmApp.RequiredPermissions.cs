using Em.Ui.Maui.Permissions;
using Em.Ui.Maui.Shared;
using Microsoft.Extensions.Logging;
#if ANDROID
using Microsoft.Maui.LifecycleEvents;
#endif

namespace Em.Ui.Maui.Core;

public partial class EmApp {
   /// <summary>
   /// The permissions the app requires before it can be used, as set through
   /// <see cref="EmAppBuilder.RequirePermissions"/>; empty when the host requires none.
   /// </summary>
   public IReadOnlyList<RequiredPermission> RequiredPermissions { get; private set; } = [];

   private RequiredPermissionOptions? _requiredPermissionOptions;
   // The permission screen that is shown, or null; one at a time.
   private RequiredPermissionsPageVm? _permissionGate;
   // Set once the startup check has run, so a resume before that (or during the update check) does not show the screen.
   private bool _permissionGateArmed;

   /// <summary>
   /// Whether a required permission is missing right now. Always <c>false</c> for the SYSTEM DEBUGGER account of a
   /// debug build, which is never held.
   /// </summary>
   public bool HasMissingRequiredPermissions =>
      !IsExemptFromRequiredPermissions &&
      RequiredPermissions.Any(p => RequiredPermissionsPlatform.Check(p.Kind) != RequiredPermissionState.Granted);

   private bool IsExemptFromRequiredPermissions => IsDebugBypass;

   private static void InitRequiredPermissions(EmApp app, EmAppBuilder pars) {
      if (pars.RequiredPermissions is not { } options) return;
      app._requiredPermissionOptions = options;
      app.RequiredPermissions = [.. options.Permissions];
      // The permission screen asks for the notification permission itself, so the dialog is not shown twice at start.
      // Runs after debug mode is set up: the debugger is never held, so push keeps asking at start for it.
      if (app.PushNotifications is { } center && !app.IsDebugBypass &&
          options.Permissions.Any(p => p.Kind == AppPermission.Notifications))
         center.PermissionHandledByRequiredPermissions = true;
   }

   private void ConfigureRequiredPermissions(MauiAppBuilder mauiBuilder) {
#if ANDROID
      if (RequiredPermissions.Count == 0) return;
      // The permission dialog and the Settings pages pause the activity, so a resume is when a choice has been made.
      mauiBuilder.ConfigureLifecycleEvents(events => events.AddAndroid(android => android
         .OnResume(_ => Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(OnRequiredPermissionsResumed))));
#endif
   }

   /// <summary>
   /// Holds the app on the permission screen until every required permission is granted. Runs before the login screen.
   /// </summary>
   /// <returns><c>false</c> when the user left the screen without granting everything.</returns>
   /// <exception cref="InvalidOperationException">When the app's manifest does not declare a required permission.</exception>
   private Task<bool> EnsureRequiredPermissionsAsync() {
      _permissionGateArmed = true;
      if (RequiredPermissions.Count == 0 || IsExemptFromRequiredPermissions) return Task.FromResult(true);
      var undeclared = RequiredPermissions
         .SelectMany(p => RequiredPermissionsPlatform.MissingDeclarations(p.Kind))
         .Distinct()
         .ToList();
      if (undeclared.Count > 0)
         throw new InvalidOperationException(
            $"This app requires permissions its manifest does not declare: {string.Join(", ", undeclared)}. " +
            "Add them to the AndroidManifest.xml of the app.");
      return HasMissingRequiredPermissions ? ShowRequiredPermissionsAsync() : Task.FromResult(true);
   }

   private async Task<bool> ShowRequiredPermissionsAsync() {
      if (_permissionGate is { } shown) return await shown.Completion.Task;
      if (RootPage is not { } root) return true;

      var options = _requiredPermissionOptions!;
      var message = options.Message.Length > 0
         ? options.Message
         : $"{ApplicationName} cannot be used until every permission below is allowed.";
      var vm = new RequiredPermissionsPageVm(options.Title, message, RequiredPermissions) { EmApp = this };
      var page = new RequiredPermissionsPage(vm);
      _permissionGate = vm;
      try {
         await root.Navigation.PushModalAsync(page, animated: false);
         var granted = await vm.Completion.Task;
         if (granted && root.Navigation.ModalStack.Contains(page)) await root.Navigation.PopModalAsync(animated: false);
         return granted;
      }
      finally {
         if (_permissionGate == vm) _permissionGate = null;
      }
   }

   // Every return to the foreground: a screen that is shown checks again; otherwise a permission revoked while the app
   // was away holds the app again, whoever is signed in.
   private void OnRequiredPermissionsResumed() {
      if (!_permissionGateArmed || RequiredPermissions.Count == 0) return;
      if (_permissionGate is { } shown) {
         shown.Refresh();
         return;
      }
      if (!HasMissingRequiredPermissions) return;
      _ = ShowAgainAsync();

      async Task ShowAgainAsync() {
         try {
            await ShowRequiredPermissionsAsync();
         }
         catch (Exception ex) {
            LoggerFactory.CreateLogger("Em.Ui.Permissions").LogWarning(ex, "Showing the permission screen failed: {Message}", ex.Message);
         }
      }
   }

   // Android recreated the activity: the screen on the old root page is gone, and the first screen of the new root page
   // checks the permissions again.
   private void AbandonRequiredPermissionsScreen() {
      _permissionGateArmed = false;
      _permissionGate?.Abandon();
      _permissionGate = null;
   }
}
