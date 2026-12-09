using UserControl = System.Windows.Controls.UserControl;

namespace Em.Ui.Wpf.Controls;

/// <summary>
/// Fields of a variant specification: name, format, quality, size, fit, rotation, flips, metadata and crop. Its
/// <c>DataContext</c> is an <see cref="Navigations.ImageVariantDraft"/>. Used by Image Editor and by the profile
/// editor of Image Storage Manager.
/// </summary>
public partial class ImageVariantSpecEditor : UserControl
{
   /// <summary>Creates the control.</summary>
   public ImageVariantSpecEditor() => InitializeComponent();
}
