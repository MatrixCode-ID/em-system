using UserControl = System.Windows.Controls.UserControl;

namespace Em.Ui.Wpf.Navigations;

/// <summary>
/// The Sessions tab of the User Manager: every active session of a stored user, with Delete session and
/// Delete all sessions of user.
/// </summary>
public partial class UserSessionManager : UserControl
{
   /// <summary>Creates a new instance of <see cref="UserSessionManager"/>.</summary>
   public UserSessionManager() { InitializeComponent(); }

   /// <summary>The view model.</summary>
   public UserSessionsVm Vm => (UserSessionsVm)DataContext;
}
