using Em.Api.Core.Models;

namespace Em.Ui.Core.Images;

/// <summary>What an image view shows for a load.</summary>
public enum ImageLoadState
{
   /// <summary>No image is asked for.</summary>
   Empty,

   /// <summary>The file was loaded; <see cref="ImageLoadResult.Content"/> holds it.</summary>
   Ready,

   /// <summary>The variant is still being generated: show a placeholder and ask again later.</summary>
   Pending,

   /// <summary>The image or variant does not exist, failed to generate, or could not be loaded.</summary>
   Failed
}

/// <summary>Result of <see cref="ImageLoader.LoadAsync"/>.</summary>
/// <param name="State">What to show.</param>
/// <param name="Content">Encoded image file when <paramref name="State"/> is <see cref="ImageLoadState.Ready"/>.</param>
/// <param name="Message">Reason of a failure, for a tooltip.</param>
public sealed record ImageLoadResult(ImageLoadState State, byte[]? Content, string? Message);

/// <summary>
/// Loads image files for image views, away from the UI thread, and keeps them in memory per client, image,
/// variant and version, so a regenerated variant or a replaced original is fetched again while an unchanged one
/// is not. Shared by the WPF and the MAUI image view.
/// </summary>
public static class ImageLoader
{
   private const long CacheLimit = 96L * 1024 * 1024;
   private const int SingleLimit = 16 * 1024 * 1024;
   private static readonly object Gate = new();
   private static readonly Dictionary<(IImageClient Client, string Id, string Variant, int Version, bool Png), LinkedListNode<Entry>> Cache = [];
   private static readonly LinkedList<Entry> Order = new();
   private static long _cached;

   private sealed record Entry((IImageClient, string, string, int, bool) Key, byte[] Content);

   /// <summary>Bytes currently held by the cache.</summary>
   public static long CachedBytes { get { lock (Gate) return _cached; } }

   /// <summary>Forgets every cached file.</summary>
   public static void Clear() {
      lock (Gate) {
         Cache.Clear();
         Order.Clear();
         _cached = 0;
      }
   }

   /// <summary>Loads the original or a variant of an image. Never throws; a failure is reported in the result.</summary>
   /// <param name="client">Client that reaches the server.</param>
   /// <param name="imageId">Image id; empty gives <see cref="ImageLoadState.Empty"/>.</param>
   /// <param name="variant">Variant name; empty or <c>original</c> loads the original.</param>
   /// <param name="canDecode">Tells whether the caller can decode a media type; when it cannot, the server converts the file to PNG.</param>
   /// <param name="ct">Cancellation.</param>
   public static async Task<ImageLoadResult> LoadAsync(IImageClient client, string? imageId, string? variant, Func<string, bool> canDecode,
      CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(client);
      ArgumentNullException.ThrowIfNull(canDecode);
      if (string.IsNullOrWhiteSpace(imageId)) return new ImageLoadResult(ImageLoadState.Empty, null, null);
      try {
         // Everything below runs on the thread pool: the caller's UI thread only awaits the result.
         return await Task.Run(async () => {
            var info = await client.GetAsync(imageId, ct).ConfigureAwait(false);
            var name = string.IsNullOrWhiteSpace(variant) || variant == ImageNames.Original ? null : variant.Trim();
            string mime;
            int version;
            if (name is null) {
               mime = info.Mime;
               version = info.Version;
            }
            else {
               var found = info.Variants.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
               if (found is null) return new ImageLoadResult(ImageLoadState.Failed, null, $"The image has no variant named '{name}'.");
               if (!found.HasResult) {
                  return found.State == ImageVariantState.Failed
                     ? new ImageLoadResult(ImageLoadState.Failed, null, found.Error ?? "The variant could not be generated.")
                     : new ImageLoadResult(ImageLoadState.Pending, null, null);
               }
               mime = found.Mime ?? "";
               version = found.Version ?? 0;
            }
            var asPng = !canDecode(mime);
            var key = (client, info.Id, name ?? "", version, asPng);
            lock (Gate) {
               if (Cache.TryGetValue(key, out var node)) {
                  Order.Remove(node);
                  Order.AddFirst(node);
                  return new ImageLoadResult(ImageLoadState.Ready, node.Value.Content, null);
               }
            }
            byte[] content;
            await using (var stream = await client.DownloadAsync(info.Id, name, asPng, ct).ConfigureAwait(false)) {
               using var buffer = new MemoryStream();
               await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
               content = buffer.ToArray();
            }
            if (content.Length == 0) return new ImageLoadResult(ImageLoadState.Failed, null, "The image file is empty.");
            if (content.Length <= SingleLimit) Remember(key, content);
            return new ImageLoadResult(ImageLoadState.Ready, content, null);
         }, ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException) {
         return new ImageLoadResult(ImageLoadState.Empty, null, null);
      }
      catch (Exception ex) {
         return new ImageLoadResult(ImageLoadState.Failed, null, ex.Message);
      }
   }

   /// <summary>Loads the small preview of an image. Never throws; a failure is reported in the result.</summary>
   /// <param name="client">Client that reaches the server.</param>
   /// <param name="imageId">Image id; empty gives <see cref="ImageLoadState.Empty"/>.</param>
   /// <param name="version">Version of the original the caller already knows, used as the cache key.</param>
   /// <param name="ct">Cancellation.</param>
   public static async Task<ImageLoadResult> LoadThumbnailAsync(IImageClient client, string? imageId, int version, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(client);
      if (string.IsNullOrWhiteSpace(imageId)) return new ImageLoadResult(ImageLoadState.Empty, null, null);
      var key = (client, imageId, "\0thumb", version, true);
      lock (Gate) {
         if (Cache.TryGetValue(key, out var node)) {
            Order.Remove(node);
            Order.AddFirst(node);
            return new ImageLoadResult(ImageLoadState.Ready, node.Value.Content, null);
         }
      }
      try {
         return await Task.Run(async () => {
            byte[] content;
            await using (var stream = await client.ThumbnailAsync(imageId, ct).ConfigureAwait(false)) {
               using var buffer = new MemoryStream();
               await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
               content = buffer.ToArray();
            }
            if (content.Length == 0) return new ImageLoadResult(ImageLoadState.Failed, null, "The preview is empty.");
            Remember(key, content);
            return new ImageLoadResult(ImageLoadState.Ready, content, null);
         }, ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException) {
         return new ImageLoadResult(ImageLoadState.Empty, null, null);
      }
      catch (Exception ex) {
         return new ImageLoadResult(ImageLoadState.Failed, null, ex.Message);
      }
   }

   private static void Remember((IImageClient, string, string, int, bool) key, byte[] content) {
      lock (Gate) {
         if (Cache.ContainsKey(key)) return;
         Cache[key] = Order.AddFirst(new Entry(key, content));
         _cached += content.Length;
         while (_cached > CacheLimit && Order.Last is { } last) {
            Order.RemoveLast();
            Cache.Remove(last.Value.Key);
            _cached -= last.Value.Content.Length;
         }
      }
   }
}
