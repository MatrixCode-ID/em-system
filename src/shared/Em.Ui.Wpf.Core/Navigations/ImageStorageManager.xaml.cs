using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Em.Api.Core.Models;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Dialogs;
using FontAwesome6;
using Microsoft.Win32;
using UserControl = System.Windows.Controls.UserControl;

namespace Em.Ui.Wpf.Navigations;

/// <summary>
/// Image Storage Manager: images by application and folder, public links, profiles and settings. Administrators only.
/// </summary>
public partial class ImageStorageManager : UserControl, INavigationBody
{
   private const string ImagesFormat = "Em.ImageStorage.Images";
   private const string FolderFormat = "Em.ImageStorage.Folder";
   private Point? _listDragStart;
   private Point? _treeDragStart;
   private ImageTreeNode? _treeDragNode;
   private bool _loaded;

   /// <summary>Creates the screen.</summary>
   /// <param name="app">The application.</param>
   public ImageStorageManager(EmApp app) {
      InitializeComponent();
      Vm.EmApp = app;
      AttachDialogs(Vm, this, app);
   }

   internal static void AttachDialogs(ImageStorageManagerVm vm, FrameworkElement view, EmApp app) {
      Window Owner() => Window.GetWindow(view) ?? app.MainWindow;
      vm.Confirm = (message, title) => Owner().ShowMboxDecideWarning(message, title) == MessageBoxResult.Yes;
      vm.PickUploadFiles = () => {
         var dialog = new OpenFileDialog {
            Title = "Upload images", Multiselect = true, CheckFileExists = true,
            Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.tif;*.tiff;*.bmp;*.gif;*.heic;*.heif;*.psd;*.svg|All files|*.*"
         };
         return dialog.ShowDialog(Owner()) == true ? dialog.FileNames : null;
      };
      vm.AskText = (title, caption, initial) => {
         var dialog = new TextInputDialog(title, caption, "", "OK", EFontAwesomeIcon.Solid_Pen, initial) { Owner = Owner() };
         return dialog.ShowDialog() == true ? dialog.Vm.Result : null;
      };
      vm.AskUpload = (count, tree, profiles, owner, folderId) => {
         var dialog = new ImageUploadDialog(count, tree, profiles, owner, folderId) { Owner = Owner() };
         return dialog.ShowDialog() == true ? new ImageUploadChoice(dialog.OwnerName, dialog.FolderId, dialog.Profile, dialog.Tags) : null;
      };
      vm.AskChoice = (title, label, help, choices, ok) => {
         var dialog = new ImageChoiceDialog(title, label, help, choices, ok) { Owner = Owner() };
         return dialog.ShowDialog() == true ? dialog.Choice : null;
      };
      vm.EditLink = (subject, mime, current, suggested, folders) => {
         var dialog = new ImageLinkDialog(subject, mime, current, suggested, folders) { Owner = Owner() };
         return dialog.ShowDialog() == true ? new ImageLinkChoice(dialog.RemoveRequested, dialog.Folder, dialog.FileName) : null;
      };
      vm.CopyText = text => {
         try { Clipboard.SetText(text); }
         catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ }
      };
      vm.OpenUrl = url => {
         // Only web addresses are handed to the shell.
         if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return;
         try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
         catch (Exception) { /* no browser registered */ }
      };
   }

   /// <summary>View model of the screen.</summary>
   public ImageStorageManagerVm Vm => (ImageStorageManagerVm)DataContext;

   #region Selection

   private void OnImageTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> args) {
      if (args.NewValue is ImageTreeNode node) Vm.SelectedNode = node;
   }

   private void OnLinkTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> args) {
      if (args.NewValue is ImageLinkFolderNode node) Vm.SelectedLinkFolder = node;
   }

   private void OnImageSelectionChanged(object sender, SelectionChangedEventArgs args) => Vm.SetSelection(imageList.SelectedItems.OfType<ImageListItem>());

   private void OnLinkSelectionChanged(object sender, SelectionChangedEventArgs args) => Vm.SetLinkSelection(linkList.SelectedItems.OfType<ImageLinkInfo>());

   private async void OnImageDoubleClick(object sender, MouseButtonEventArgs args) {
      if (args.ChangedButton != MouseButton.Left || !Vm.CanBrowse || sender is not ListBoxItem { DataContext: ImageListItem image }) return;
      args.Handled = true;
      await Vm.OpenImageAsync(image.Id, image.Name);
   }

   private async void OnLinkDoubleClick(object sender, MouseButtonEventArgs args) {
      if (args.ChangedButton != MouseButton.Left || !Vm.CanBrowse || sender is not ListBoxItem { DataContext: ImageLinkInfo link }) return;
      args.Handled = true;
      Vm.SetLinkSelection([link]);
      await Vm.EditLinkCommand();
   }

   private void OnProfileDoubleClick(object sender, MouseButtonEventArgs args) {
      if (args.ChangedButton != MouseButton.Left || !Vm.CanBrowse || sender is not ListBoxItem { DataContext: ImageProfileInfo profile }) return;
      args.Handled = true;
      Vm.SelectedProfile = profile;
      Vm.EditProfileCommand();
   }

   private async void OnSearchKeyDown(object sender, KeyEventArgs args) {
      if (args.Key != Key.Enter || !Vm.CanBrowse) return;
      args.Handled = true;
      await Vm.SearchCommand();
   }

   private async void OnLinkSearchKeyDown(object sender, KeyEventArgs args) {
      if (args.Key != Key.Enter || !Vm.CanBrowse) return;
      args.Handled = true;
      await Vm.LinkSearchCommand();
   }

   private async void OnPreviewKeyDown(object sender, KeyEventArgs args) {
      if (args.Key == Key.Escape && Vm.IsProfileEditorOpen && Vm.IsNotBusy) {
         args.Handled = true;
         Vm.CloseProfileEditorCommand();
      }
      else if (args.Key == Key.F2 && Vm.IsImagesTab && Vm.CanBrowse && Vm.SelectedNode?.Folder is not null && imageTree.IsKeyboardFocusWithin) {
         args.Handled = true;
         await Vm.RenameFolderCommand();
      }
      else if (args.Key == Key.Delete && Vm.IsImagesTab && Vm.CanBrowse && imageList.IsKeyboardFocusWithin && Vm.SelectedImages.Count > 0) {
         args.Handled = true;
         if (Vm.IsDeletedView) await Vm.PurgeCommand(); else await Vm.DeleteCommand();
      }
   }

   private void OnScrimClick(object sender, MouseButtonEventArgs args) {
      if (Vm.IsNotBusy) Vm.CloseProfileEditorCommand();
   }

   #endregion

   #region Drag and drop

   private static bool PastThreshold(Point start, Point now) =>
      Math.Abs(now.X - start.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(now.Y - start.Y) >= SystemParameters.MinimumVerticalDragDistance;

   private static T? AncestorOf<T>(object? source) where T : DependencyObject {
      var current = source as DependencyObject;
      while (current is not null and not T) current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
      return current as T;
   }

   private void OnListMouseDown(object sender, MouseButtonEventArgs args) {
      // A drag starts only on a row that is already selected, so a click still changes the selection.
      _listDragStart = AncestorOf<ListBoxItem>(args.OriginalSource) is { IsSelected: true } ? args.GetPosition(imageList) : null;
   }

   private void OnListMouseMove(object sender, MouseEventArgs args) {
      if (_listDragStart is not { } start || args.LeftButton != MouseButtonState.Pressed) { _listDragStart = null; return; }
      if (!PastThreshold(start, args.GetPosition(imageList)) || !Vm.CanBrowse || Vm.IsDeletedView || Vm.SelectedImages.Count == 0) return;
      _listDragStart = null;
      DragDrop.DoDragDrop(imageList, new DataObject(ImagesFormat, true), DragDropEffects.Move);
   }

   private void OnTreeMouseDown(object sender, MouseButtonEventArgs args) {
      _treeDragNode = AncestorOf<TreeViewItem>(args.OriginalSource)?.DataContext as ImageTreeNode;
      _treeDragStart = _treeDragNode?.Folder is null ? null : args.GetPosition(imageTree);
   }

   private void OnTreeMouseMove(object sender, MouseEventArgs args) {
      if (_treeDragStart is not { } start || _treeDragNode is not { } node || args.LeftButton != MouseButtonState.Pressed) { _treeDragStart = null; return; }
      if (!PastThreshold(start, args.GetPosition(imageTree)) || !Vm.CanBrowse) return;
      _treeDragStart = null;
      DragDrop.DoDragDrop(imageTree, new DataObject(FolderFormat, node), DragDropEffects.Move);
   }

   private void OnTreeDragOver(object sender, DragEventArgs args) {
      var target = AncestorOf<TreeViewItem>(args.OriginalSource)?.DataContext as ImageTreeNode;
      var allowed = args.Data.GetDataPresent(ImagesFormat) ? Vm.CanDropImagesOn(target)
         : args.Data.GetData(FolderFormat) is ImageTreeNode folder && Vm.CanDropFolderOn(folder, target);
      args.Effects = allowed ? DragDropEffects.Move : DragDropEffects.None;
      args.Handled = true;
   }

   private async void OnTreeDrop(object sender, DragEventArgs args) {
      args.Handled = true;
      if (AncestorOf<TreeViewItem>(args.OriginalSource)?.DataContext is not ImageTreeNode target) return;
      if (args.Data.GetDataPresent(ImagesFormat)) await Vm.DropImagesOnAsync(target);
      else if (args.Data.GetData(FolderFormat) is ImageTreeNode folder) await Vm.DropFolderOnAsync(folder, target);
   }

   private void OnListDragOver(object sender, DragEventArgs args) {
      args.Effects = args.Data.GetDataPresent(DataFormats.FileDrop) && Vm.CanBrowse && !Vm.IsDeletedView ? DragDropEffects.Copy : DragDropEffects.None;
      args.Handled = true;
   }

   private async void OnListDrop(object sender, DragEventArgs args) {
      args.Handled = true;
      if (args.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
      var files = paths.Where(System.IO.File.Exists).ToArray();
      if (files.Length > 0) await Vm.UploadFilesAsync(files);
   }

   #endregion

   /// <inheritdoc />
   public Task OnNavigatingIn(INavigation sender, NavigatingEventArgs args) {
      if (_loaded) return Task.CompletedTask;
      _loaded = true;
      return Vm.LoadAsync();
   }

   /// <inheritdoc />
   public Task OnNavigatingAway(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;

   /// <inheritdoc />
   public Task OnReloadRequested(INavigation sender, NavigationEventArgs args) => Vm.RefreshCommand();

   /// <inheritdoc />
   public Task OnRelease(INavigation sender) {
      Vm.CloseProfileEditorCommand();
      return Task.CompletedTask;
   }

   #region Converters

   /// <summary>Icon of a node of the image tree.</summary>
   public static IValueConverter NodeIconConverter { get; } = new ImageEditor.FuncConverter(v => v switch {
      ImageTreeNodeKind.All => EFontAwesomeIcon.Solid_Images,
      ImageTreeNodeKind.Owner => EFontAwesomeIcon.Solid_CubesStacked,
      ImageTreeNodeKind.Unfiled => EFontAwesomeIcon.Solid_Inbox,
      ImageTreeNodeKind.Deleted => EFontAwesomeIcon.Solid_TrashCan,
      _ => EFontAwesomeIcon.Solid_Folder
   });

   /// <summary>Visible for a number above zero.</summary>
   public static IValueConverter PositiveVisibilityConverter { get; } = new ImageEditor.FuncConverter(v => v is int n and > 0 ? Visibility.Visible : Visibility.Collapsed);

   /// <summary>Visible for <c>false</c>.</summary>
   public static IValueConverter FalseVisibilityConverter { get; } = new ImageEditor.FuncConverter(v => v is false ? Visibility.Visible : Visibility.Collapsed);

   /// <summary>Status of an image in the list as text.</summary>
   public static IValueConverter ImageStatusConverter { get; } = new ImageEditor.FuncConverter(v => v is not ImageListItem image ? ""
      : image.State == ImageState.Deleted ? "Deleted"
      : image.VariantProblemCount > 0 ? "Failed"
      : image.VariantWaitingCount > 0 ? "Generating" : "Ready");

   /// <summary>Chip style of an image in the list.</summary>
   public static IValueConverter ImageChipConverter { get; } = new ImageEditor.FuncConverter(v => Application.Current?.TryFindResource(v is not ImageListItem image ? "chipMutedStyle"
      : image.State == ImageState.Deleted ? "chipMutedStyle"
      : image.VariantProblemCount > 0 ? "chipDangerStyle"
      : image.VariantWaitingCount > 0 ? "chipInfoStyle" : "chipSuccessStyle") ?? DependencyProperty.UnsetValue);

   /// <summary>Chip style of a public link: served or not.</summary>
   public static IValueConverter ServedChipConverter { get; } = new ImageEditor.FuncConverter(v =>
      Application.Current?.TryFindResource(v is true ? "chipSuccessStyle" : "chipWarningStyle") ?? DependencyProperty.UnsetValue);

   /// <summary>Variants of a profile as one line.</summary>
   public static IValueConverter ProfileVariantsConverter { get; } = new ImageEditor.FuncConverter(v => v is ImageProfileInfo profile
      ? string.Join("  ·  ", profile.Variants.Select(x => $"{x.Name}: {x.Spec.Describe()}")) : "");

   #endregion
}
