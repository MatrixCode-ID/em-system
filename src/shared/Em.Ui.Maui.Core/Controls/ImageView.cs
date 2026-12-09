using Em.Ui.Core.Images;

namespace Em.Ui.Maui.Controls
{
   /// <summary>
   /// Shows an image of Image Storage: the original, one of its variants, or its small preview. The file is fetched
   /// away from the UI thread and kept in memory per image, variant and version. While a variant is still being
   /// generated a placeholder is shown and the control asks again; a missing or failed image shows a failure icon.
   /// </summary>
   /// <remarks>
   /// <code>
   /// &lt;controls:ImageView ImageId="{Binding PhotoId}" Variant="web" Client="{Binding Images}" /&gt;
   /// </code>
   /// </remarks>
   public sealed class ImageView : ContentView
   {
      private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);
      // Font Awesome solid glyphs: hourglass and image.
      private const string PendingGlyph = "";
      private const string FailedGlyph = "";

      /// <summary>Id of the image to show; empty shows nothing.</summary>
      public static readonly BindableProperty ImageIdProperty = BindableProperty.Create(nameof(ImageId), typeof(string), typeof(ImageView), null, propertyChanged: Changed);
      /// <summary>Variant name; empty shows the original.</summary>
      public static readonly BindableProperty VariantProperty = BindableProperty.Create(nameof(Variant), typeof(string), typeof(ImageView), null, propertyChanged: Changed);
      /// <summary>Client that reaches the server; empty uses the administrator client (<see cref="AdminImageClient.Default"/>).</summary>
      public static readonly BindableProperty ClientProperty = BindableProperty.Create(nameof(Client), typeof(IImageClient), typeof(ImageView), null, propertyChanged: Changed);
      /// <summary>How the image fills the control. Default <see cref="Aspect.AspectFit"/>.</summary>
      public static readonly BindableProperty StretchProperty = BindableProperty.Create(nameof(Stretch), typeof(Aspect), typeof(ImageView), Aspect.AspectFit,
         propertyChanged: (b, _, n) => ((ImageView)b)._image.Aspect = (Aspect)n);
      /// <summary>Shows the small preview of the original instead of a file, for lists; <see cref="Variant"/> is ignored.</summary>
      public static readonly BindableProperty IsThumbnailProperty = BindableProperty.Create(nameof(IsThumbnail), typeof(bool), typeof(ImageView), false, propertyChanged: Changed);
      /// <summary>Version of the original, used with <see cref="IsThumbnail"/> so that a replaced original is fetched again.</summary>
      public static readonly BindableProperty VersionProperty = BindableProperty.Create(nameof(Version), typeof(int), typeof(ImageView), 0, propertyChanged: Changed);
      /// <summary>What the control currently shows.</summary>
      public static readonly BindableProperty StateProperty = BindableProperty.Create(nameof(State), typeof(ImageLoadState), typeof(ImageView), ImageLoadState.Empty);

      private readonly Image _image = new() { Aspect = Aspect.AspectFit };
      private readonly FontIcon _icon = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Opacity = 0.45, IsVisible = false };
      private CancellationTokenSource? _loading;
      private bool _attached;

      /// <summary>Creates the control.</summary>
      public ImageView() {
         var grid = new Grid();
         grid.Children.Add(_image);
         grid.Children.Add(_icon);
         Content = grid;
         Loaded += (_, _) => { _attached = true; if (State is ImageLoadState.Empty or ImageLoadState.Pending) Reload(); };
         Unloaded += (_, _) => { _attached = false; Cancel(); };
      }

      /// <summary>Id of the image to show; empty shows nothing.</summary>
      public string? ImageId { get => (string?)GetValue(ImageIdProperty); set => SetValue(ImageIdProperty, value); }

      /// <summary>Variant name; empty shows the original.</summary>
      public string? Variant { get => (string?)GetValue(VariantProperty); set => SetValue(VariantProperty, value); }

      /// <summary>Client that reaches the server; empty uses the administrator client.</summary>
      public IImageClient? Client { get => (IImageClient?)GetValue(ClientProperty); set => SetValue(ClientProperty, value); }

      /// <summary>How the image fills the control.</summary>
      public Aspect Stretch { get => (Aspect)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

      /// <summary>Shows the small preview of the original instead of a file.</summary>
      public bool IsThumbnail { get => (bool)GetValue(IsThumbnailProperty); set => SetValue(IsThumbnailProperty, value); }

      /// <summary>Version of the original, used with <see cref="IsThumbnail"/>.</summary>
      public int Version { get => (int)GetValue(VersionProperty); set => SetValue(VersionProperty, value); }

      /// <summary>What the control currently shows.</summary>
      public ImageLoadState State { get => (ImageLoadState)GetValue(StateProperty); private set => SetValue(StateProperty, value); }

      /// <summary>Whether the platform decodes a media type itself; other types are asked from the server as PNG.</summary>
      /// <param name="mime">Media type of the file.</param>
      public static bool CanDecode(string mime) => mime is "image/jpeg" or "image/png" or "image/gif" or "image/bmp" or "image/webp";

      private static void Changed(BindableObject bindable, object oldValue, object newValue) => ((ImageView)bindable).Reload();

      /// <summary>Loads the image again, for example after its variant was regenerated.</summary>
      public async void Reload() {
         Cancel();
         var client = Client ?? AdminImageClient.Default;
         var id = ImageId;
         if (client is null || string.IsNullOrWhiteSpace(id)) {
            Show(new ImageLoadResult(ImageLoadState.Empty, null, null));
            return;
         }
         var cancel = _loading = new CancellationTokenSource();
         var thumbnail = IsThumbnail;
         var variant = Variant;
         var version = Version;
         ImageLoadResult result;
         try {
            // Fetching runs on the thread pool; only the bytes come back to the UI thread.
            result = await Task.Run(() => thumbnail
               ? ImageLoader.LoadThumbnailAsync(client, id, version, cancel.Token)
               : ImageLoader.LoadAsync(client, id, variant, CanDecode, cancel.Token), cancel.Token);
         }
         catch (OperationCanceledException) { return; }
         catch (Exception ex) { result = new ImageLoadResult(ImageLoadState.Failed, null, ex.Message); }
         if (cancel.IsCancellationRequested || !ReferenceEquals(_loading, cancel)) return;
         if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(() => Show(result));
         else Show(result);
      }

      private void Show(ImageLoadResult result) {
         State = result.State;
         var content = result.State == ImageLoadState.Ready ? result.Content : null;
         _image.Source = content is null ? null : ImageSource.FromStream(() => new MemoryStream(content, writable: false));
         _image.IsVisible = content is not null;
         _icon.IsVisible = result.State is ImageLoadState.Pending or ImageLoadState.Failed;
         _icon.Glyph = result.State == ImageLoadState.Pending ? PendingGlyph : FailedGlyph;
         SemanticProperties.SetDescription(this, result.State switch {
            ImageLoadState.Pending => "The image is still being prepared.",
            ImageLoadState.Failed => result.Message ?? "The image is not available.",
            _ => null
         });
         if (result.State == ImageLoadState.Pending && _attached) {
            var waiting = _loading;
            Dispatcher.DispatchDelayed(RetryDelay, () => { if (_attached && ReferenceEquals(_loading, waiting)) Reload(); });
         }
      }

      private void Cancel() {
         _loading?.Cancel();
         _loading = null;
      }
   }
}
