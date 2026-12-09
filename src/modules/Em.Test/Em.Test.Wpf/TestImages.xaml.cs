using System.IO;
using System.Windows;
using Em.Api.Core.Models;
using Em.Test.Models;
using Em.Ui.Core.Images;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;
using UserControl = System.Windows.Controls.UserControl;

namespace Em.Test.Wpf
{
   /// <summary>
   /// Image client of the test module: it reaches Image Storage through the module's own actions, which are gated by
   /// the module's claim and limited to the module's images. Users of the module therefore need no administrator
   /// right. What the module does not offer (editing, variants, public links) is reported as not available, so the
   /// shared controls hide those actions.
   /// </summary>
   public sealed class TestImageClient(ITestServices service) : IImageClient
   {
      /// <inheritdoc />
      public string? Owner => ITestServices.ImageOwner;

      /// <inheritdoc />
      public bool CanUpload => true;

      /// <inheritdoc />
      public bool CanEdit => false;

      /// <inheritdoc />
      public bool CanEditVariants => false;

      /// <inheritdoc />
      public bool CanEditLinks => false;

      /// <inheritdoc />
      public bool CanDelete => true;

      /// <inheritdoc />
      public Task<ImageTree> TreeAsync(CancellationToken ct = default) => service.GetMeta_TestImageTree();

      /// <inheritdoc />
      public Task<ImagePage> ListAsync(ImageListQuery query, CancellationToken ct = default) =>
         service.GetMeta_TestImages(query.FolderId, query.Unfiled, query.Search, query.Tag, query.Page, query.PageSize);

      /// <inheritdoc />
      public Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default) => service.GetMeta_TestImage(imageId);

      /// <inheritdoc />
      public Task<ImageTagInfo[]> TagsAsync(CancellationToken ct = default) => service.GetMeta_TestImageTags();

      /// <inheritdoc />
      public Task<string[]> ProfileNamesAsync(CancellationToken ct = default) => Task.FromResult<string[]>([ITestServices.ArtworkProfile]);

      /// <inheritdoc />
      public Task<string[]> LinkFoldersAsync(CancellationToken ct = default) => Task.FromResult<string[]>([]);

      /// <inheritdoc />
      public Task<Stream> DownloadAsync(string imageId, string? variant, bool asPng, CancellationToken ct = default) =>
         service.GetMeta_TestImageDownload(imageId, variant, asPng);

      /// <inheritdoc />
      public Task<Stream> ThumbnailAsync(string imageId, CancellationToken ct = default) => service.GetMeta_TestImageThumbnail(imageId);

      /// <inheritdoc />
      public Task<ImageInfo> UploadAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default) =>
         service.PostGetMeta_TestImageUpload(request, content);

      /// <inheritdoc />
      public Task DeleteAsync(string[] imageIds, CancellationToken ct = default) => Task.WhenAll(imageIds.Select(service.PostMeta_TestImageDelete));

      /// <inheritdoc />
      public Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default) => throw NotOffered();

      /// <inheritdoc />
      public Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default) => throw NotOffered();

      /// <inheritdoc />
      public Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default) => throw NotOffered();

      /// <inheritdoc />
      public Task DeleteVariantAsync(string variantId, CancellationToken ct = default) => throw NotOffered();

      /// <inheritdoc />
      public Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default) => throw NotOffered();

      /// <inheritdoc />
      public Task RemoveLinkAsync(string linkId, CancellationToken ct = default) => throw NotOffered();

      private static NotSupportedException NotOffered() => new("The test module does not offer this image action.");
   }

   /// <summary>
   /// Image sample: picks or uploads an image with the shared picker, shows its variants with <c>ImageView</c> and
   /// opens it in Image Editor, all through the module's own client.
   /// </summary>
   public partial class TestImages : UserControl, INavigationBody
   {
      /// <summary>Creates the screen.</summary>
      /// <param name="app">The application.</param>
      public TestImages(EmApp app) {
         InitializeComponent();
         Vm.PickImage = (client, options) => ImagePicker.PickAsync(Window.GetWindow(this) ?? app.MainWindow, client, options);
      }

      /// <summary>View model of the screen.</summary>
      public TestImagesVm Vm => (TestImagesVm)DataContext;

      /// <inheritdoc />
      public Task OnNavigatingIn(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;

      /// <inheritdoc />
      public Task OnNavigatingAway(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;

      /// <inheritdoc />
      public Task OnReloadRequested(INavigation sender, NavigationEventArgs args) => Task.CompletedTask;

      /// <inheritdoc />
      public Task OnRelease(INavigation sender) => Task.CompletedTask;
   }

   /// <summary>View model of the image sample.</summary>
   public class TestImagesVm : TestVmBase
   {
      private TestImageClient? _client;

      /// <summary>Creates the view model.</summary>
      public TestImagesVm() {
         RegisterCommand(nameof(PickCommand), PickCommand);
         RegisterCommand(nameof(OpenCommand), OpenCommand, () => !string.IsNullOrEmpty(ImageId));
         RegisterCommand(nameof(DeleteCommand), DeleteCommand, () => !string.IsNullOrEmpty(ImageId));
      }

      /// <summary>Shows the image picker: client, options.</summary>
      public Func<IImageClient, ImagePickerOptions, Task<string?>>? PickImage { get; set; }

      /// <summary>Client of the module, created on first use.</summary>
      public IImageClient Client => _client ??= new TestImageClient(Service);

      /// <summary>Id of the picked image.</summary>
      public string? ImageId {
         get => Get<string>();
         set => Set(value, changed => { foreach (var command in Commands) command.RaiseCanExecuteChanged(); });
      }

      /// <summary>Picks an existing image of the module or uploads a new one.</summary>
      public async Task PickCommand() {
         if (PickImage is null) return;
         try {
            var id = await PickImage(Client, new ImagePickerOptions { Title = "Pick a test image", AllowUpload = true, UploadProfile = ITestServices.ArtworkProfile });
            if (id is null) { Log("Pick image", "Cancelled"); return; }
            ImageId = id;
            NotifyChanged(nameof(Client));
            await RunAsync("Picked image", async () => {
               var image = await Client.GetAsync(id);
               return $"{image.Name} · {image.Width}×{image.Height} · variants: {string.Join(", ", image.Variants.Select(x => $"{x.Name}={x.State}"))}";
            });
         }
         catch (Exception x) {
            Log("Pick image", Describe(x), true);
         }
      }

      /// <summary>Opens the picked image in Image Editor through the module's client.</summary>
      public async Task OpenCommand() {
         if (ImageId is { } id && NavigationEntry is { } entry)
            await entry.NavigateTo(Em.Ui.Wpf.Core.EmApp.ImageEditorNavigationName, ImageNavigationPayload.Open(id, Client));
      }

      /// <summary>Deletes the picked image.</summary>
      public async Task DeleteCommand() {
         if (ImageId is not { } id) return;
         await RunAsync("Delete image", () => Client.DeleteAsync([id]));
         ImageId = null;
      }
   }
}
