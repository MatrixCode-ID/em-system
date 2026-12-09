using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Em.Api.Core.Models;
using Em.Ui.Core.Images;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;
using Microsoft.Win32;
using UserControl = System.Windows.Controls.UserControl;

namespace Em.Ui.Wpf.Navigations;

/// <summary>
/// Image Editor: one image with its preview, focus point, attributes, variants and public links. Opened with
/// <see cref="ImageNavigationPayload"/>; without a client in the payload it uses the administrator client and is
/// limited to administrators.
/// </summary>
public partial class ImageEditor : UserControl, INavigationBody
{
   private readonly EmApp _app;
   private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(3) };
   private ImageNavigationPayload? _payload;
   private Point? _dragStart;

   /// <summary>Creates the screen.</summary>
   /// <param name="app">The application.</param>
   public ImageEditor(EmApp app) {
      InitializeComponent();
      _app = app;
      Vm.EmApp = app;
      AttachDialogs(Vm, this, app);
      Vm.OverlayChanged += UpdateOverlay;
      Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ImageEditorVm.NeedsPolling)) UpdatePolling(); };
      _poll.Tick += async (_, _) => await Vm.PollAsync();
      Unloaded += (_, _) => _poll.Stop();
      Loaded += (_, _) => UpdatePolling();
   }

   internal static void AttachDialogs(ImageEditorVm vm, FrameworkElement view, EmApp app) {
      Window Owner() => Window.GetWindow(view) ?? app.MainWindow;
      vm.Confirm = (message, title) => Owner().ShowMboxDecideWarning(message, title) == MessageBoxResult.Yes;
      vm.PickSavePath = name => {
         var dialog = new SaveFileDialog { Title = "Save image", FileName = name, Filter = "All files|*.*" };
         return dialog.ShowDialog(Owner()) == true ? dialog.FileName : null;
      };
      vm.EditLink = (subject, mime, current, suggested, folders) => {
         var dialog = new ImageLinkDialog(subject, mime, current, suggested, folders) { Owner = Owner() };
         return dialog.ShowDialog() == true ? new ImageLinkChoice(dialog.RemoveRequested, dialog.Folder, dialog.FileName) : null;
      };
   }

   /// <summary>View model of the screen.</summary>
   public ImageEditorVm Vm => (ImageEditorVm)DataContext;

   private void UpdatePolling() {
      if (Vm.NeedsPolling && IsLoaded) _poll.Start(); else _poll.Stop();
   }

   #region Preview: focus point and crop

   // The area the uniformly stretched image covers inside the preview host.
   private Rect ImageRect() {
      if (Vm.Image is not { Width: > 0, Height: > 0 } image || previewHost.ActualWidth <= 0 || previewHost.ActualHeight <= 0) return Rect.Empty;
      var scale = Math.Min(previewHost.ActualWidth / image.Width, previewHost.ActualHeight / image.Height);
      var width = image.Width * scale;
      var height = image.Height * scale;
      return new Rect((previewHost.ActualWidth - width) / 2, (previewHost.ActualHeight - height) / 2, width, height);
   }

   private void UpdateOverlay() {
      var rect = ImageRect();
      if (rect.IsEmpty) {
         focusMarker.Visibility = cropFrame.Visibility = Visibility.Collapsed;
         return;
      }
      var cropping = Vm.IsVariantEditorOpen;
      focusMarker.Visibility = cropping ? Visibility.Collapsed : Visibility.Visible;
      Canvas.SetLeft(focusMarker, rect.X + Vm.FocusX * rect.Width - focusMarker.Width / 2);
      Canvas.SetTop(focusMarker, rect.Y + Vm.FocusY * rect.Height - focusMarker.Height / 2);
      var draft = Vm.Draft;
      cropFrame.Visibility = cropping && draft.HasCrop ? Visibility.Visible : Visibility.Collapsed;
      Canvas.SetLeft(cropFrame, rect.X + draft.CropX * rect.Width);
      Canvas.SetTop(cropFrame, rect.Y + draft.CropY * rect.Height);
      cropFrame.Width = Math.Max(0, draft.CropWidth * rect.Width);
      cropFrame.Height = Math.Max(0, draft.CropHeight * rect.Height);
   }

   private void OnPreviewSizeChanged(object sender, SizeChangedEventArgs args) => UpdateOverlay();

   private void OnPreviewMouseDown(object sender, MouseButtonEventArgs args) {
      var rect = ImageRect();
      if (rect.IsEmpty || Vm.IsBusy) return;
      var point = args.GetPosition(previewHost);
      _dragStart = point;
      previewHost.CaptureMouse();
      if (!Vm.IsVariantEditorOpen) Vm.SetFocus((point.X - rect.X) / rect.Width, (point.Y - rect.Y) / rect.Height);
      args.Handled = true;
   }

   private void OnPreviewMouseMove(object sender, MouseEventArgs args) {
      if (_dragStart is not { } start || args.LeftButton != MouseButtonState.Pressed) return;
      var rect = ImageRect();
      if (rect.IsEmpty) return;
      var point = args.GetPosition(previewHost);
      if (!Vm.IsVariantEditorOpen) {
         Vm.SetFocus((point.X - rect.X) / rect.Width, (point.Y - rect.Y) / rect.Height);
         return;
      }
      var left = Math.Clamp((Math.Min(start.X, point.X) - rect.X) / rect.Width, 0, 1);
      var top = Math.Clamp((Math.Min(start.Y, point.Y) - rect.Y) / rect.Height, 0, 1);
      var right = Math.Clamp((Math.Max(start.X, point.X) - rect.X) / rect.Width, 0, 1);
      var bottom = Math.Clamp((Math.Max(start.Y, point.Y) - rect.Y) / rect.Height, 0, 1);
      if (right - left >= 0.01 && bottom - top >= 0.01) Vm.Draft.SetCrop(left, top, right - left, bottom - top);
   }

   private void OnPreviewMouseUp(object sender, MouseButtonEventArgs args) {
      _dragStart = null;
      previewHost.ReleaseMouseCapture();
   }

   #endregion

   private void OnVariantDoubleClick(object sender, MouseButtonEventArgs args) {
      if (args.ChangedButton != MouseButton.Left || !Vm.CanBrowse || !Vm.CanEditVariants || sender is not ListBoxItem { DataContext: ImageVariantInfo variant }) return;
      args.Handled = true;
      Vm.SelectedVariant = variant;
      Vm.EditVariantCommand();
   }

   private void OnCopyOriginalLink(object sender, RoutedEventArgs args) {
      if (Vm.Image?.OriginalLink is not { } link) return;
      try { Clipboard.SetText(link.Url); }
      catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ }
   }

   private void OnPreviewKeyDown(object sender, KeyEventArgs args) {
      if (args.Key == Key.Escape && Vm.IsVariantEditorOpen && Vm.IsNotBusy) {
         Vm.CloseEditorCommand();
         args.Handled = true;
      }
   }

   /// <inheritdoc />
   // Only the payload is taken here: back and forward also raise OnNavigatingIn and must not reload the page.
   public Task OnNavigatingIn(INavigation sender, NavigatingEventArgs args) {
      if (args.Data is not ImageNavigationPayload payload) {
         args.Cancel = true;
         args.Message = "The image editor can only be opened with an image payload.";
         return Task.CompletedTask;
      }
      // The administrator client is refused by the server for anyone else; say so before the screen opens.
      if (payload.Client is null && !_app.IsDebugBypass && _app.ActiveUser?.cUserIsAdmin != true) {
         args.Cancel = true;
         args.Message = "Only an administrator can open this image here.";
         return Task.CompletedTask;
      }
      _payload = payload;
      return Task.CompletedTask;
   }

   /// <inheritdoc />
   public Task OnNavigatingAway(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;

   /// <inheritdoc />
   public Task OnReloadRequested(INavigation sender, NavigationEventArgs args) {
      if (args.Data is ImageNavigationPayload payload && !ReferenceEquals(payload, _payload)) _payload = payload;
      if (!Vm.IsLoaded && _payload is { } first) {
         var client = first.Client ?? AdminImageClient.Default;
         return client is null ? Task.CompletedTask : Vm.LoadAsync(client, first.ImageId);
      }
      return Vm.ReloadAsync();
   }

   /// <inheritdoc />
   public Task OnRelease(INavigation sender) {
      _poll.Stop();
      Vm.CloseEditorCommand();
      return Task.CompletedTask;
   }

   #region Converters

   /// <summary>Size, format and bytes of a variant as one line.</summary>
   public static IValueConverter VariantFactsConverter { get; } = new FuncConverter(v => v is ImageVariantInfo variant
      ? variant.HasResult
         ? $"{variant.Width:N0} × {variant.Height:N0} px · {variant.Mime} · {CdnManagerVm.FormatSize(variant.Bytes ?? 0)} · {variant.Spec.Describe()}"
         : variant.Spec.Describe()
      : "");

   /// <summary>Visible for a value that is not null or empty.</summary>
   public static IValueConverter NotNullVisibilityConverter { get; } = new FuncConverter(v => v is null or "" ? Visibility.Collapsed : Visibility.Visible);

   /// <summary>Chip style of a variant state.</summary>
   public static IValueConverter StateChipConverter { get; } = new FuncConverter(v => Application.Current?.TryFindResource(v switch {
      ImageVariantState.Ready => "chipSuccessStyle",
      ImageVariantState.Failed => "chipDangerStyle",
      ImageVariantState.Outdated => "chipWarningStyle",
      _ => "chipInfoStyle"
   }) ?? DependencyProperty.UnsetValue);

   /// <summary>UTC time shown as local time.</summary>
   public static IValueConverter LocalTimeConverter { get; } = new FuncConverter(v => v is DateTime t ? DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime().ToString("g") : "");

   /// <summary>Bytes shown as a size.</summary>
   public static IValueConverter SizeConverter { get; } = new FuncConverter(v => v is long b ? CdnManagerVm.FormatSize(b) : "");

   internal sealed class FuncConverter(Func<object?, object> convert) : IValueConverter
   {
      public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => convert(value);
      public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
   }

   #endregion
}
