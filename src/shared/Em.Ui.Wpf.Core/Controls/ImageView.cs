using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Em.Ui.Core.Images;
using FontAwesome6;
using FontAwesome6.Fonts;

namespace Em.Ui.Wpf.Controls;

/// <summary>
/// Shows an image of Image Storage: the original, one of its variants, or its small preview. The file is fetched
/// and decoded away from the UI thread and kept in memory per image, variant and version. While a variant is still
/// being generated a placeholder is shown and the control asks again; a missing or failed image shows a failure icon.
/// </summary>
public class ImageView : ContentControl
{
   private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);
   private readonly Image _image = new() { SnapsToDevicePixels = true };
   private readonly FontAwesome _icon = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.45, FontSize = 18 };
   private CancellationTokenSource? _loading;
   private DispatcherTimer? _retry;

   /// <summary>Identifies <see cref="ImageId"/>.</summary>
   public static readonly DependencyProperty ImageIdProperty =
      DependencyProperty.Register(nameof(ImageId), typeof(string), typeof(ImageView), new PropertyMetadata(null, OnSourceChanged));

   /// <summary>Identifies <see cref="Variant"/>.</summary>
   public static readonly DependencyProperty VariantProperty =
      DependencyProperty.Register(nameof(Variant), typeof(string), typeof(ImageView), new PropertyMetadata(null, OnSourceChanged));

   /// <summary>Identifies <see cref="Client"/>.</summary>
   public static readonly DependencyProperty ClientProperty =
      DependencyProperty.Register(nameof(Client), typeof(IImageClient), typeof(ImageView), new PropertyMetadata(null, OnSourceChanged));

   /// <summary>Identifies <see cref="Stretch"/>.</summary>
   public static readonly DependencyProperty StretchProperty =
      DependencyProperty.Register(nameof(Stretch), typeof(Stretch), typeof(ImageView), new PropertyMetadata(Stretch.Uniform, (d, e) => ((ImageView)d)._image.Stretch = (Stretch)e.NewValue));

   /// <summary>Identifies <see cref="IsThumbnail"/>.</summary>
   public static readonly DependencyProperty IsThumbnailProperty =
      DependencyProperty.Register(nameof(IsThumbnail), typeof(bool), typeof(ImageView), new PropertyMetadata(false, OnSourceChanged));

   /// <summary>Identifies <see cref="Version"/>.</summary>
   public static readonly DependencyProperty VersionProperty =
      DependencyProperty.Register(nameof(Version), typeof(int), typeof(ImageView), new PropertyMetadata(0, OnSourceChanged));

   /// <summary>Identifies <see cref="State"/>.</summary>
   public static readonly DependencyProperty StateProperty =
      DependencyProperty.Register(nameof(State), typeof(ImageLoadState), typeof(ImageView), new PropertyMetadata(ImageLoadState.Empty));

   /// <summary>Creates the control.</summary>
   public ImageView() {
      IsTabStop = false;
      Focusable = false;
      var grid = new Grid();
      grid.Children.Add(_image);
      grid.Children.Add(_icon);
      Content = grid;
      _icon.Visibility = Visibility.Collapsed;
      Loaded += (_, _) => { if (State is ImageLoadState.Empty or ImageLoadState.Pending) Reload(); };
      Unloaded += (_, _) => Cancel();
   }

   /// <summary>Id of the image to show; empty shows nothing.</summary>
   public string? ImageId { get => (string?)GetValue(ImageIdProperty); set => SetValue(ImageIdProperty, value); }

   /// <summary>Variant name; empty shows the original.</summary>
   public string? Variant { get => (string?)GetValue(VariantProperty); set => SetValue(VariantProperty, value); }

   /// <summary>Client that reaches the server; empty uses the administrator client (<see cref="AdminImageClient.Default"/>).</summary>
   public IImageClient? Client { get => (IImageClient?)GetValue(ClientProperty); set => SetValue(ClientProperty, value); }

   /// <summary>How the image fills the control.</summary>
   public Stretch Stretch { get => (Stretch)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

   /// <summary>Shows the small preview of the original instead of a file, for lists; <see cref="Variant"/> is ignored.</summary>
   public bool IsThumbnail { get => (bool)GetValue(IsThumbnailProperty); set => SetValue(IsThumbnailProperty, value); }

   /// <summary>Version of the original, used with <see cref="IsThumbnail"/> so that a replaced original is fetched again.</summary>
   public int Version { get => (int)GetValue(VersionProperty); set => SetValue(VersionProperty, value); }

   /// <summary>What the control currently shows.</summary>
   public ImageLoadState State { get => (ImageLoadState)GetValue(StateProperty); private set => SetValue(StateProperty, value); }

   /// <summary>Whether WPF decodes a media type itself; other types are asked from the server as PNG.</summary>
   public static bool CanDecode(string mime) => mime is "image/jpeg" or "image/png" or "image/gif" or "image/bmp";

   private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ImageView)d).Reload();

   /// <summary>Loads the image again, for example after its variant was regenerated.</summary>
   public async void Reload() {
      Cancel();
      var client = Client ?? AdminImageClient.Default;
      var id = ImageId;
      if (client is null || string.IsNullOrWhiteSpace(id)) {
         Show(new ImageLoadResult(ImageLoadState.Empty, null, null), null);
         return;
      }
      var cancel = _loading = new CancellationTokenSource();
      var thumbnail = IsThumbnail;
      var variant = Variant;
      var version = Version;
      try {
         // Fetching and decoding run on the thread pool; only the frozen bitmap comes back to this thread.
         var (result, bitmap) = await Task.Run(async () => {
            var loaded = thumbnail
               ? await ImageLoader.LoadThumbnailAsync(client, id, version, cancel.Token).ConfigureAwait(false)
               : await ImageLoader.LoadAsync(client, id, variant, CanDecode, cancel.Token).ConfigureAwait(false);
            if (loaded.State != ImageLoadState.Ready || loaded.Content is null) return (loaded, (BitmapSource?)null);
            try { return (loaded, Decode(loaded.Content)); }
            catch (Exception ex) { return (new ImageLoadResult(ImageLoadState.Failed, null, "The image could not be decoded: " + ex.Message), null); }
         }, cancel.Token);
         if (cancel.IsCancellationRequested || !ReferenceEquals(_loading, cancel)) return;
         if (!Dispatcher.CheckAccess()) await Dispatcher.InvokeAsync(() => Show(result, bitmap));
         else Show(result, bitmap);
      }
      catch (OperationCanceledException) { /* replaced by a newer load */ }
   }

   internal static BitmapSource Decode(byte[] content) {
      var bitmap = new BitmapImage();
      using var stream = new MemoryStream(content, writable: false);
      bitmap.BeginInit();
      bitmap.CacheOption = BitmapCacheOption.OnLoad;
      bitmap.StreamSource = stream;
      bitmap.EndInit();
      bitmap.Freeze();
      return bitmap;
   }

   private void Show(ImageLoadResult result, BitmapSource? bitmap) {
      State = result.State;
      _image.Source = bitmap;
      _image.Visibility = bitmap is null ? Visibility.Collapsed : Visibility.Visible;
      _icon.Visibility = result.State is ImageLoadState.Pending or ImageLoadState.Failed ? Visibility.Visible : Visibility.Collapsed;
      _icon.Icon = result.State == ImageLoadState.Pending ? EFontAwesomeIcon.Regular_Hourglass : EFontAwesomeIcon.Regular_Image;
      ToolTip = result.State switch {
         ImageLoadState.Pending => "The image is still being prepared.",
         ImageLoadState.Failed => result.Message ?? "The image is not available.",
         _ => null
      };
      _retry?.Stop();
      if (result.State == ImageLoadState.Pending && IsLoaded) {
         _retry ??= new DispatcherTimer { Interval = RetryDelay };
         _retry.Tick -= OnRetry;
         _retry.Tick += OnRetry;
         _retry.Start();
      }
   }

   private void OnRetry(object? sender, EventArgs e) {
      _retry?.Stop();
      if (IsLoaded) Reload();
   }

   private void Cancel() {
      _retry?.Stop();
      _loading?.Cancel();
      _loading = null;
   }
}
