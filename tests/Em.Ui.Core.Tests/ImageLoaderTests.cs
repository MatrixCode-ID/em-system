using Em.Api.Core.Models;
using Em.Ui.Core.Images;

namespace Em.Ui.Core.Tests;

/// <summary><see cref="ImageLoader"/> with a client that records what it was asked and on which thread.</summary>
public sealed class ImageLoaderTests
{
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   private static ImageVariantInfo Variant(string name, ImageVariantState state, int? version, string? mime = "image/jpeg", string? error = null) =>
      new("v-" + name, "img", name, state, ImageVariantSource.Manual, new ImageVariantSpec(), error, 0, mime, 10, 10, 100, version, null, DateTime.UtcNow);

   private static ImageInfo Image(string mime = "image/tiff", int version = 1, params ImageVariantInfo[] variants) =>
      new("img", "Sunset", ImageState.Active, "Sample App", null, null, null, null, null, 0.5, 0.5, "sunset.tif", mime, ImageFormat.Tiff, 200, 100, 1000,
         version, null, [], variants, null, DateTime.UtcNow, DateTime.UtcNow);

   private sealed class Client(ImageInfo image) : IImageClient
   {
      public ImageInfo Image { get; set; } = image;
      public List<(string? Variant, bool AsPng)> Downloads { get; } = [];
      public int Thumbnails { get; private set; }
      public HashSet<int> Threads { get; } = [];
      public Exception? Failure { get; set; }

      public string? Owner => null;
      public bool CanUpload => false;
      public bool CanEdit => false;
      public bool CanEditVariants => false;
      public bool CanEditLinks => false;
      public bool CanDelete => false;

      private void Note() { lock (Threads) Threads.Add(Environment.CurrentManagedThreadId); }

      public Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default) {
         Note();
         return Failure is null ? Task.FromResult(Image) : Task.FromException<ImageInfo>(Failure);
      }

      public Task<Stream> DownloadAsync(string imageId, string? variant, bool asPng, CancellationToken ct = default) {
         Note();
         lock (Downloads) Downloads.Add((variant, asPng));
         return Task.FromResult<Stream>(new MemoryStream([1, 2, 3, (byte)Downloads.Count]));
      }

      public Task<Stream> ThumbnailAsync(string imageId, CancellationToken ct = default) {
         Note();
         Thumbnails++;
         return Task.FromResult<Stream>(new MemoryStream([9, 9]));
      }

      public Task<ImageTree> TreeAsync(CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImagePage> ListAsync(ImageListQuery query, CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImageTagInfo[]> TagsAsync(CancellationToken ct = default) => throw new NotSupportedException();
      public Task<string[]> ProfileNamesAsync(CancellationToken ct = default) => throw new NotSupportedException();
      public Task<string[]> LinkFoldersAsync(CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImageInfo> UploadAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default) => throw new NotSupportedException();
      public Task DeleteAsync(string[] imageIds, CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default) => throw new NotSupportedException();
      public Task DeleteVariantAsync(string variantId, CancellationToken ct = default) => throw new NotSupportedException();
      public Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default) => throw new NotSupportedException();
      public Task RemoveLinkAsync(string linkId, CancellationToken ct = default) => throw new NotSupportedException();
   }

   [Fact]
   public async Task Load_FetchesAwayFromTheCallingThread_AndCachesPerVersion() {
      var client = new Client(Image(variants: Variant("web", ImageVariantState.Ready, 1)));
      // The caller is a dedicated thread that blocks on the load, like a UI thread waits for it. A thread pool
      // thread would not do: after an await the pool may hand the same thread to the loader's own work.
      var caller = 0;
      ImageLoadResult? loaded = null;
      var callerThread = new Thread(() => {
         caller = Environment.CurrentManagedThreadId;
         loaded = ImageLoader.LoadAsync(client, "img", "web", _ => true, Ct).GetAwaiter().GetResult();
      });
      callerThread.Start();
      callerThread.Join();
      var first = Assert.IsType<ImageLoadResult>(loaded);
      Assert.Equal(ImageLoadState.Ready, first.State);
      Assert.Equal([1, 2, 3, 1], first.Content);
      var second = await ImageLoader.LoadAsync(client, "img", "web", _ => true, Ct);
      Assert.Same(first.Content, second.Content);
      Assert.Equal([("web", false)], client.Downloads);
      Assert.DoesNotContain(caller, client.Threads);

      // A regenerated variant has a new version, so it is fetched again.
      client.Image = Image(variants: Variant("web", ImageVariantState.Ready, 2));
      var third = await ImageLoader.LoadAsync(client, "img", "web", _ => true, Ct);
      Assert.Equal([1, 2, 3, 2], third.Content);
   }

   [Fact]
   public async Task Load_AsksForPng_WhenThePlatformCannotDecodeTheFormat() {
      var client = new Client(Image("image/tiff"));
      var result = await ImageLoader.LoadAsync(client, "img", null, mime => mime != "image/tiff", Ct);
      Assert.Equal(ImageLoadState.Ready, result.State);
      Assert.Equal([(null, true)], client.Downloads);
      await ImageLoader.LoadAsync(client, "img", "original", _ => true, Ct);
      Assert.Equal((null, false), client.Downloads[^1]);
   }

   [Fact]
   public async Task Load_ReportsPendingFailedAndMissingVariants_WithoutDownloading() {
      var client = new Client(Image(variants: [
         Variant("soon", ImageVariantState.Pending, null, null), Variant("bad", ImageVariantState.Failed, null, null, "Out of memory."),
         Variant("old", ImageVariantState.Outdated, 3)
      ]));
      Assert.Equal(ImageLoadState.Pending, (await ImageLoader.LoadAsync(client, "img", "soon", _ => true, Ct)).State);
      var failed = await ImageLoader.LoadAsync(client, "img", "bad", _ => true, Ct);
      Assert.Equal((ImageLoadState.Failed, "Out of memory."), (failed.State, failed.Message));
      Assert.Equal(ImageLoadState.Failed, (await ImageLoader.LoadAsync(client, "img", "none", _ => true, Ct)).State);
      Assert.Empty(client.Downloads);
      // An outdated variant still has its previous file.
      Assert.Equal(ImageLoadState.Ready, (await ImageLoader.LoadAsync(client, "img", "old", _ => true, Ct)).State);
      Assert.Equal(ImageLoadState.Empty, (await ImageLoader.LoadAsync(client, " ", "old", _ => true, Ct)).State);
   }

   [Fact]
   public async Task Load_TurnsAnErrorOfTheClientIntoAFailedResult() {
      var client = new Client(Image()) { Failure = new InvalidOperationException("The image was not found.") };
      var result = await ImageLoader.LoadAsync(client, "img", null, _ => true, Ct);
      Assert.Equal((ImageLoadState.Failed, "The image was not found."), (result.State, result.Message));
   }

   [Fact]
   public async Task Thumbnail_IsCachedPerVersion() {
      var client = new Client(Image());
      var first = await ImageLoader.LoadThumbnailAsync(client, "img", 1, Ct);
      await ImageLoader.LoadThumbnailAsync(client, "img", 1, Ct);
      Assert.Equal((ImageLoadState.Ready, 1), (first.State, client.Thumbnails));
      await ImageLoader.LoadThumbnailAsync(client, "img", 2, Ct);
      Assert.Equal(2, client.Thumbnails);
      Assert.True(ImageLoader.CachedBytes > 0);
   }
}
