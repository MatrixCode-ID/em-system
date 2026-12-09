using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Em.Api.Core.Models;
using Em.Ui.Wpf.Windows;
using FontAwesome6;
using FontAwesome6.Fonts;

namespace Em.Ui.Wpf.Dialogs;

/// <summary>Shared building blocks of the small Image Storage dialogs.</summary>
internal static class ImageDialogParts
{
   public static void Prepare(EmWindow window, string title, double width) {
      window.Title = title;
      window.Width = width;
      window.SizeToContent = SizeToContent.Height;
      window.ResizeMode = ResizeMode.NoResize;
      window.ShowMinimizeButton = false;
      window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Em.Ui.Wpf.Core;component/Styles/MaterialDesign.xaml", UriKind.Relative) });
   }

   public static T Field<T>(Panel panel, string label, T input, string help, string style) where T : FrameworkElement {
      var group = new StackPanel { Background = System.Windows.Media.Brushes.Transparent, Margin = new Thickness(0, 0, 0, 12) };
      ToolTipService.SetShowOnDisabled(group, true);
      ToolTipService.SetShowDuration(group, 60000);
      group.ToolTip = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, MaxWidth = 340 };
      var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
      caption.SetResourceReference(FrameworkElement.StyleProperty, "fieldLabelStyle");
      group.Children.Add(caption);
      input.SetResourceReference(FrameworkElement.StyleProperty, style);
      AutomationProperties.SetName(input, label);
      group.Children.Add(input);
      panel.Children.Add(group);
      return input;
   }

   /// <summary>Item template that shows one property as text; the shared combo template does not forward DisplayMemberPath.</summary>
   public static DataTemplate TextTemplate(string path) {
      var text = new FrameworkElementFactory(typeof(TextBlock));
      text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(path));
      text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
      return new DataTemplate { VisualTree = text };
   }

   public static TextBlock Help(Panel panel, string text) {
      var help = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
      help.SetResourceReference(FrameworkElement.StyleProperty, "fieldHelpStyle");
      panel.Children.Add(help);
      return help;
   }

   public static Button Button(string text, string style, bool isDefault = false, bool isCancel = false) {
      var button = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, Margin = new Thickness(8, 0, 0, 0) };
      button.SetResourceReference(FrameworkElement.StyleProperty, style);
      return button;
   }
}

/// <summary>
/// Sets, changes or removes the public link of an original or a variant: the public folder and the file name that
/// together form the address below <c>/image-store</c>.
/// </summary>
public sealed class ImageLinkDialog : EmWindow
{
   private readonly ComboBox _folder = new() { IsEditable = true };
   private readonly TextBox _fileName = new();
   private readonly TextBlock _url = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
   private readonly TextBlock _error;
   private readonly Button _save;
   private readonly string _mime;
   private readonly string _baseUrl;

   /// <summary>Creates the dialog.</summary>
   /// <param name="subject">What the link is for, for example <c>sunset · web</c>.</param>
   /// <param name="mime">Media type of the file; decides which extensions the file name may end with.</param>
   /// <param name="current">The current link, or <c>null</c> when there is none.</param>
   /// <param name="suggestedFileName">File name proposed for a new link.</param>
   /// <param name="folders">Public folders that already hold a link.</param>
   public ImageLinkDialog(string subject, string mime, ImageLinkInfo? current, string suggestedFileName, IEnumerable<string> folders) {
      ImageDialogParts.Prepare(this, current is null ? "Set public link" : "Edit public link", 560);
      _mime = mime;
      // The server builds addresses; what precedes the path is taken from a link it already returned.
      _baseUrl = current is not null && current.Url.Contains(current.Path, StringComparison.Ordinal)
         ? current.Url[..current.Url.IndexOf(current.Path, StringComparison.Ordinal)] : "/image-store/";
      var panel = new StackPanel { Margin = new Thickness(22) };
      Content = panel;
      ImageDialogParts.Help(panel, $"Public link of {subject}. Anyone who knows the address can open the file, and search engines may index it.");
      foreach (var folder in folders.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)) _folder.Items.Add(folder);
      _folder.Text = current?.Folder ?? "";
      ImageDialogParts.Field(panel, "Public folder", _folder,
         "Folder in the address, for example 'paintings/afandi'. Segments are separated by '/', each 1 to 100 lowercase letters, digits, '-', '_' and '.'. " +
         "Empty puts the file directly below /image-store. Folders appear as pages that visitors and search engines can browse.", "fieldEditableComboStyle");
      _fileName.Text = current?.FileName ?? suggestedFileName;
      _fileName.MaxLength = ImageNames.MaxSegmentLength;
      ImageDialogParts.Field(panel, "File name", _fileName,
         "Name in the address, lowercase letters, digits, '-', '_' and '.', ending with an extension of the file's format (" +
         string.Join(", ", ImageNames.ExtensionsOf(mime)) + "). Search engines read this name: describe the picture, for example 'sunset-over-rice-field.jpg'.", "fieldBoxStyle");

      var address = new Grid { Margin = new Thickness(0, 0, 0, 6) };
      address.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
      address.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
      address.Children.Add(_url);
      var copy = new Button { Content = new FontAwesome { Icon = EFontAwesomeIcon.Regular_Copy }, ToolTip = "Copy address", Margin = new Thickness(6, 0, 0, 0) };
      copy.SetResourceReference(StyleProperty, "rowActionButtonStyle");
      AutomationProperties.SetName(copy, "Copy address");
      copy.Click += (_, _) => { try { Clipboard.SetText(_url.Text); } catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ } };
      Grid.SetColumn(copy, 1);
      address.Children.Add(copy);
      panel.Children.Add(address);
      _error = ImageDialogParts.Help(panel, "");

      var buttons = new Grid { Margin = new Thickness(0, 4, 0, 0) };
      buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
      buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
      panel.Children.Add(buttons);
      if (current is not null) {
         var remove = ImageDialogParts.Button("Remove link", "dangerOutlinedButtonStyle");
         remove.Margin = new Thickness(0);
         remove.HorizontalAlignment = HorizontalAlignment.Left;
         remove.ToolTip = "Removes the public address. The image and the variant stay. The address answers 404 at once; a copy in a CDN lasts until its cache expires.";
         remove.Click += (_, _) => { RemoveRequested = true; DialogResult = true; };
         buttons.Children.Add(remove);
      }
      var right = new StackPanel { Orientation = Orientation.Horizontal };
      Grid.SetColumn(right, 1);
      buttons.Children.Add(right);
      right.Children.Add(ImageDialogParts.Button("Cancel", "outlinedButtonStyle", isCancel: true));
      _save = ImageDialogParts.Button(current is null ? "Set link" : "Save", "filledButtonStyle", isDefault: true);
      _save.Click += (_, _) => DialogResult = true;
      right.Children.Add(_save);

      _fileName.TextChanged += (_, _) => Update();
      _folder.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Update()));
      _folder.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(Update);
      Loaded += (_, _) => { Update(); _fileName.Focus(); _fileName.SelectAll(); };
   }

   /// <summary>Public folder as typed, normalized.</summary>
   public string Folder => ImageNames.NormalizeFolder(_folder.Text);

   /// <summary>File name as typed, normalized.</summary>
   public string FileName => ImageNames.NormalizeFileName(_fileName.Text);

   /// <summary>Whether Remove link was chosen instead of saving.</summary>
   public bool RemoveRequested { get; private set; }

   private void Update() {
      var error = ImageNames.ValidateLink(Folder, FileName, _mime);
      _url.Text = _baseUrl + ImageNames.CombinePath(Folder, FileName);
      _error.Text = error ?? "The old address stops working as soon as a link is changed; a copy in a CDN lasts until its cache expires.";
      _save.IsEnabled = error is null;
   }
}

/// <summary>Asks where new images go: application, folder, profile and tags.</summary>
public sealed class ImageUploadDialog : EmWindow
{
   private readonly ComboBox _owner = new() { IsEditable = true };
   private readonly ComboBox _folder = new();
   private readonly ComboBox _profile = new();
   private readonly TextBox _tags = new();
   private readonly ImageTree _tree;
   private readonly Button _upload;

   /// <summary>Creates the dialog.</summary>
   /// <param name="fileCount">Number of files about to be stored.</param>
   /// <param name="tree">Applications and their folders.</param>
   /// <param name="profiles">Names of the active profiles.</param>
   /// <param name="owner">Application selected first.</param>
   /// <param name="folderId">Folder selected first.</param>
   /// <param name="fixedOwner">Whether the application cannot be changed.</param>
   public ImageUploadDialog(int fileCount, ImageTree tree, IEnumerable<string> profiles, string? owner, string? folderId, bool fixedOwner = false) {
      ImageDialogParts.Prepare(this, fileCount == 1 ? "Upload image" : $"Upload {fileCount:N0} images", 480);
      _tree = tree;
      var panel = new StackPanel { Margin = new Thickness(22) };
      Content = panel;
      foreach (var node in tree.Owners) _owner.Items.Add(node.Owner);
      _owner.Text = owner ?? "";
      _owner.IsEnabled = !fixedOwner;
      ImageDialogParts.Field(panel, "Application", _owner,
         "The application or module the images belong to, for example 'Product'. 1 to 100 characters. An application groups one collection of images; choose an existing one or type a new one.",
         "fieldEditableComboStyle");
      _folder.ItemTemplate = ImageDialogParts.TextTemplate(nameof(FolderChoice.Caption));
      ImageDialogParts.Field(panel, "Folder", _folder, "Management folder of the application the images are filed in. Folders only organise the images here; they are not part of a public address.", "fieldComboStyle");
      _profile.Items.Add("(no profile)");
      foreach (var profile in profiles) _profile.Items.Add(profile);
      _profile.SelectedIndex = 0;
      ImageDialogParts.Field(panel, "Profile", _profile, "A profile is a set of variants generated for every image stored with it, for example a web size and an icon. Without a profile only the original is kept; variants can be added later.", "fieldComboStyle");
      ImageDialogParts.Field(panel, "Tags", _tags, "Optional tags separated by commas, used to filter images. Tags are stored in lowercase.", "fieldBoxStyle");
      ImageDialogParts.Help(panel, "JPEG, PNG, WebP, TIFF, BMP, GIF, HEIC, PSD and SVG are accepted. The original is kept unchanged.");
      var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
      panel.Children.Add(buttons);
      buttons.Children.Add(ImageDialogParts.Button("Cancel", "outlinedButtonStyle", isCancel: true));
      _upload = ImageDialogParts.Button("Upload", "filledButtonStyle", isDefault: true);
      _upload.Click += (_, _) => DialogResult = true;
      buttons.Children.Add(_upload);
      _owner.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => FillFolders(null)));
      _owner.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(() => FillFolders(null));
      FillFolders(folderId);
   }

   private sealed record FolderChoice(string? Id, string Caption);

   /// <summary>Application typed or chosen.</summary>
   public string OwnerName => (_owner.Text ?? "").Trim();

   /// <summary>Chosen folder, or <c>null</c> for none.</summary>
   public string? FolderId => (_folder.SelectedItem as FolderChoice)?.Id;

   /// <summary>Chosen profile, or <c>null</c> for none.</summary>
   public string? Profile => _profile.SelectedIndex > 0 ? (string)_profile.SelectedItem : null;

   /// <summary>Tags typed.</summary>
   public string[] Tags => [.. _tags.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

   private void FillFolders(string? select) {
      _folder.Items.Clear();
      _folder.Items.Add(new FolderChoice(null, "(not in a folder)"));
      if (_tree.Owners.FirstOrDefault(x => string.Equals(x.Owner, OwnerName, StringComparison.OrdinalIgnoreCase)) is { } node)
         foreach (var (folder, path) in ImagePickerVm.Flatten(node.Folders, null, "")) _folder.Items.Add(new FolderChoice(folder.Id, path));
      _folder.SelectedItem = _folder.Items.OfType<FolderChoice>().FirstOrDefault(x => x.Id == select) ?? _folder.Items[0];
      _upload.IsEnabled = OwnerName.Length is > 0 and <= 100;
   }
}

/// <summary>Asks for one choice out of a list, for example the folder images move to.</summary>
public sealed class ImageChoiceDialog : EmWindow
{
   private readonly ComboBox _choice = new() { ItemTemplate = ImageDialogParts.TextTemplate(nameof(ImagePickerChoice.Caption)) };

   /// <summary>Creates the dialog.</summary>
   /// <param name="title">Title of the dialog.</param>
   /// <param name="label">Label of the list.</param>
   /// <param name="help">Explanation shown above the list and as its tooltip.</param>
   /// <param name="choices">Choices.</param>
   /// <param name="okCaption">Text of the confirm button.</param>
   public ImageChoiceDialog(string title, string label, string help, IEnumerable<ImagePickerChoice> choices, string okCaption = "OK") {
      ImageDialogParts.Prepare(this, title, 440);
      var panel = new StackPanel { Margin = new Thickness(22) };
      Content = panel;
      ImageDialogParts.Help(panel, help);
      foreach (var choice in choices) _choice.Items.Add(choice);
      _choice.SelectedIndex = 0;
      ImageDialogParts.Field(panel, label, _choice, help, "fieldComboStyle");
      var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
      panel.Children.Add(buttons);
      buttons.Children.Add(ImageDialogParts.Button("Cancel", "outlinedButtonStyle", isCancel: true));
      var ok = ImageDialogParts.Button(okCaption, "filledButtonStyle", isDefault: true);
      ok.Click += (_, _) => DialogResult = true;
      buttons.Children.Add(ok);
   }

   /// <summary>The chosen item.</summary>
   public ImagePickerChoice? Choice => _choice.SelectedItem as ImagePickerChoice;
}
