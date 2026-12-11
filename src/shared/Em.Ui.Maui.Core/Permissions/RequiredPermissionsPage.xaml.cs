using System.Collections.ObjectModel;
using Em.Ui.Maui.Controls;
using Em.Ui.Maui.Shared;
using Application = Microsoft.Maui.Controls.Application;

namespace Em.Ui.Maui.Permissions;

/// <summary>The permission screen. Back is refused: the only ways out are granting everything or Exit.</summary>
internal partial class RequiredPermissionsPage : ContentPage {
   public RequiredPermissionsPage(RequiredPermissionsPageVm vm) {
      InitializeComponent();
      BindingContext = vm;
      vm.HostPage = this;
   }

   public RequiredPermissionsPageVm Vm => (RequiredPermissionsPageVm)BindingContext;

   protected override void OnAppearing() {
      base.OnAppearing();
      Vm.Refresh();
   }

   protected override bool OnBackButtonPressed() => true;
}

/// <summary>
/// The state of the permission screen. <see cref="Completion"/> becomes <c>true</c> once every permission is granted
/// and <c>false</c> when the user exits or the screen is abandoned.
/// </summary>
internal sealed class RequiredPermissionsPageVm : MvvmModelBase {
   public RequiredPermissionsPageVm(string title, string message, IEnumerable<RequiredPermission> permissions) {
      Title = title;
      Message = message;
      Items = [.. permissions.Select(p => new RequiredPermissionItemVm(p))];
      RegisterCommand(nameof(ExitCommand), ExitCommand);
   }

   public string Title { get; }

   public string Message { get; }

   public ObservableCollection<RequiredPermissionItemVm> Items { get; }

   /// <summary>Whether a permission can only be granted in Settings, so the screen explains how to come back.</summary>
   public bool NeedsSettings => Items.Any(i => i.State == RequiredPermissionState.OpenSettings);

   public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

   /// <summary>Checks every permission again; completes the screen when none is missing.</summary>
   public void Refresh() {
      foreach (var item in Items) item.Refresh();
      NotifyChanged(nameof(NeedsSettings));
      if (Items.All(i => i.State == RequiredPermissionState.Granted)) Completion.TrySetResult(true);
   }

   /// <summary>Gives up on the screen, e.g. because Android recreated the activity and a new screen takes over.</summary>
   public void Abandon() => Completion.TrySetResult(false);

   public void ExitCommand() {
      Completion.TrySetResult(false);
      Application.Current?.Quit();
   }
}

/// <summary>One required permission on the permission screen.</summary>
internal sealed class RequiredPermissionItemVm : MvvmModelBase {
   public RequiredPermissionItemVm(RequiredPermission permission) {
      Kind = permission.Kind;
      Title = permission.Title;
      Reason = permission.Reason;
      Glyph = permission.Kind switch {
         AppPermission.Notifications => FontIcons.Bell,
         AppPermission.InstallPackages => FontIcons.Download,
         AppPermission.PreciseLocation => FontIcons.LocationDot,
         AppPermission.Camera => FontIcons.Camera,
         AppPermission.AllFiles => FontIcons.FolderOpen,
         _ => FontIcons.ShieldHalved
      };
      RegisterCommand(nameof(ActionCommand), ActionCommand, ActionCommandAllowed);
   }

   public AppPermission Kind { get; }

   public string Title { get; }

   public string Reason { get; }

   public string Glyph { get; }

   public RequiredPermissionState State {
      get => Get(RequiredPermissionState.OpenSettings);
      private set => Set(value, _ => {
         NotifyChanged(nameof(IsGranted));
         NotifyChanged(nameof(IsMissing));
         NotifyChanged(nameof(IsRequestAction));
         NotifyChanged(nameof(IsSettingsAction));
         NotifyChanged(nameof(ActionText));
         NotifyChanged(nameof(StatusText));
         Commands[nameof(ActionCommand)]?.RaiseCanExecuteChanged();
      });
   }

   public bool IsGranted => State == RequiredPermissionState.Granted;

   public bool IsMissing => !IsGranted;

   public bool IsRequestAction => State == RequiredPermissionState.Request;

   public bool IsSettingsAction => State == RequiredPermissionState.OpenSettings;

   public string ActionText => IsRequestAction ? "Allow" : "Open settings";

   public string StatusText => State switch {
      RequiredPermissionState.Granted => "Allowed",
      RequiredPermissionState.Request => "Not allowed yet",
      _ => "Not allowed. Turn it on in Settings."
   };

   public void Refresh() => State = RequiredPermissionsPlatform.Check(Kind);

   public bool ActionCommandAllowed() => !IsGranted;

   public void ActionCommand() {
      if (IsRequestAction) RequiredPermissionsPlatform.Request(Kind);
      else RequiredPermissionsPlatform.OpenSettings(Kind);
   }
}
