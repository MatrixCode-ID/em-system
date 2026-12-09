using System.IO;
using Em.Ui.Core.Shared;
using CacheStore = Em.Ui.Core.Shared.ObjectCache;
using Em.Ui.Wpf.Core;

namespace Em.Ui.Wpf.Shared;

/// <summary>Loads immutable server content through the desktop application's <see cref="CacheStore"/>.</summary>
public static class ObjectCacheExtensions
{
   /// <summary>
   /// The cache of a running desktop application: <c>%LOCALAPPDATA%\&lt;app_id&gt;\.cache</c>, falling back to the
   /// application name for hosts without an app_id.
   /// </summary>
   /// <param name="app">Running application.</param>
   public static CacheStore ObjectCache(this EmApp app) {
      ArgumentNullException.ThrowIfNull(app);
      var owner = CacheStore.FolderSegment(string.IsNullOrWhiteSpace(app.AppId) ? app.ApplicationName : app.AppId!);
      return CacheStore.At(Path.Combine(
         Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), owner, CacheStore.FolderName));
   }

   /// <summary>
   /// Opens the content stored under <paramref name="key"/> for the active server, downloading it once through
   /// <paramref name="download"/>. Without an active connection the content is downloaded without caching.
   /// </summary>
   /// <param name="app">Running application; its app_id picks the cache folder.</param>
   /// <param name="key">Immutable id of the content, e.g. a ULID or <c>contentId/version</c>.</param>
   /// <param name="download">Fetches the content from the server on a miss.</param>
   /// <param name="ct">Cancellation.</param>
   public static Task<Stream> OpenCachedAsync(this EmApp app, string key, Func<CancellationToken, Task<Stream>> download,
      CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(app);
      ArgumentNullException.ThrowIfNull(download);
      var host = app.ActiveConnection?.Host;
      if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(key)) return download(ct);
      return app.ObjectCache().OpenAsync(host, key, download, ct);
   }
}
