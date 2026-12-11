using Em.Ui.Maui.Shared;

namespace Em.Ui.Core.Tests;

public sealed class RequiredPermissionRuleTests
{
   [Fact]
   public void AGrantedPermissionNeedsNothing() {
      Assert.Equal(RequiredPermissionState.Granted, RequiredPermissionRule.Decide(true, true, false, false));
      Assert.Equal(RequiredPermissionState.Granted, RequiredPermissionRule.Decide(true, false, true, true));
   }

   [Fact]
   public void APermissionWithoutADialogGoesToSettings() =>
      Assert.Equal(RequiredPermissionState.OpenSettings, RequiredPermissionRule.Decide(false, false, false, false));

   [Fact]
   public void ThePermissionDialogIsOfferedUntilAndroidStopsShowingIt() {
      // Never asked: the dialog is shown.
      Assert.Equal(RequiredPermissionState.Request, RequiredPermissionRule.Decide(false, true, false, false));
      // Refused once: Android suggests a rationale and still shows the dialog.
      Assert.Equal(RequiredPermissionState.Request, RequiredPermissionRule.Decide(false, true, true, true));
      // Refused again or "Don't ask again": the dialog no longer appears, only Settings can grant it.
      Assert.Equal(RequiredPermissionState.OpenSettings, RequiredPermissionRule.Decide(false, true, true, false));
   }
}

public sealed class RequiredPermissionOptionsTests
{
   [Fact]
   public void PermissionsKeepTheirOrderAndFallBackToTheDefaultTexts() {
      var options = new RequiredPermissionOptions()
         .Add(AppPermission.InstallPackages)
         .Add(AppPermission.Notifications, "Pemberitahuan", " Untuk tugas baru. ");

      Assert.Equal([AppPermission.InstallPackages, AppPermission.Notifications], options.Permissions.Select(p => p.Kind));
      Assert.Equal(RequiredPermissionOptions.DefaultTitle(AppPermission.InstallPackages), options.Permissions[0].Title);
      Assert.Equal(RequiredPermissionOptions.DefaultReason(AppPermission.InstallPackages), options.Permissions[0].Reason);
      Assert.Equal("Pemberitahuan", options.Permissions[1].Title);
      Assert.Equal("Untuk tugas baru.", options.Permissions[1].Reason);
   }

   [Fact]
   public void EveryPermissionHasADefaultTitleAndReason() {
      foreach (var permission in Enum.GetValues<AppPermission>()) {
         Assert.False(string.IsNullOrWhiteSpace(RequiredPermissionOptions.DefaultTitle(permission)));
         Assert.False(string.IsNullOrWhiteSpace(RequiredPermissionOptions.DefaultReason(permission)));
      }
   }

   [Fact]
   public void APermissionCannotBeRequiredTwice() {
      var options = new RequiredPermissionOptions().Add(AppPermission.Camera);
      Assert.Throws<InvalidOperationException>(() => options.Add(AppPermission.Camera, "Camera again"));
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Add((AppPermission)99));
   }
}
