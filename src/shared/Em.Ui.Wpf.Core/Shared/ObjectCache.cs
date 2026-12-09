using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Em.Ui.Wpf.Core;

namespace Em.Ui.Wpf.Shared;

/// <summary>
/// Disk cache for downloaded content that never changes once it has an id, such as an object storage ULID or a
/// content id plus a pinned version. A later load with the same key is served from disk instead of the server.
/// </summary>
/// <remarks>
/// Only cache content whose key is immutable: a key must never point at different bytes later. Files are stored
/// as they are, unencrypted, under one folder per server scope. When the total size passes
/// <see cref="LimitBytes"/>, the files used least recently are removed first. A file larger than the limit is
/// handed to the caller but not kept. See <c>doc/engine/engine-object-cache.md</c>.
/// </remarks>
public sealed class ObjectCache
{
   /// <summary>Default size limit of a cache folder: 1 GiB.</summary>
   public const long DefaultLimitBytes = 1L << 30;

   /// <summary>Name of the cache folder below the application's local data folder.</summary>
   public const string FolderName = ".cache";

   private const string PartialSuffix = ".partial";
   private static readonly TimeSpan StalePartialAge = TimeSpan.FromDays(1);
   private static readonly ConcurrentDictionary<string, ObjectCache> ByRoot = new(StringComparer.OrdinalIgnoreCase);
   private readonly SemaphoreSlim _trimGate = new(1, 1);

   /// <summary>Creates a cache that keeps its files below <paramref name="root"/>.</summary>
   /// <param name="root">Absolute folder that holds every scope of this cache. It is created on first write.</param>
   /// <param name="limitBytes">Total size the folder may reach before old files are removed.</param>
   public ObjectCache(string root, long limitBytes = DefaultLimitBytes) {
      if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
         throw new ArgumentException("The cache folder must be an absolute path.", nameof(root));
      ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitBytes);
      Root = Path.GetFullPath(root);
      LimitBytes = limitBytes;
   }

   /// <summary>Absolute folder that holds every scope of this cache.</summary>
   public string Root { get; }

   /// <summary>Total size the cache may reach before the least recently used files are removed.</summary>
   public long LimitBytes { get; }

   /// <summary>
   /// The cache of a running application: <c>%LOCALAPPDATA%\&lt;app_id&gt;\.cache</c>, falling back to the
   /// application name for hosts without an app_id. One instance is shared per folder.
   /// </summary>
   /// <param name="app">Running application.</param>
   public static ObjectCache For(EmApp app) {
      ArgumentNullException.ThrowIfNull(app);
      var owner = SafeSegment(string.IsNullOrWhiteSpace(app.AppId) ? app.ApplicationName : app.AppId!);
      var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), owner, FolderName);
      return ByRoot.GetOrAdd(Path.GetFullPath(root), r => new ObjectCache(r));
   }

   /// <summary>
   /// Opens the content stored under <paramref name="key"/>, downloading it once through
   /// <paramref name="download"/> when the cache does not hold it yet. The caller disposes the returned stream.
   /// </summary>
   /// <param name="scope">Separates servers, so the same key from two servers never shares a file.</param>
   /// <param name="key">Immutable id of the content, e.g. a ULID or <c>contentId/version</c>.</param>
   /// <param name="download">Fetches the content from the server on a miss. Its stream is disposed here.</param>
   /// <param name="ct">Cancellation.</param>
   public async Task<Stream> OpenAsync(string scope, string key, Func<CancellationToken, Task<Stream>> download,
      CancellationToken ct = default) {
      ArgumentException.ThrowIfNullOrWhiteSpace(scope);
      ArgumentException.ThrowIfNullOrWhiteSpace(key);
      ArgumentNullException.ThrowIfNull(download);
      string folder, target;
      try {
         folder = Path.Combine(Root, SafeSegment(scope));
         target = Path.Combine(folder, FileName(key));
         if (TryOpen(target) is { } hit) return hit;
         Directory.CreateDirectory(folder);
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
         // A cache that cannot be read or written must never block the load itself.
         return await download(ct);
      }

      var temporary = target + "." + Guid.NewGuid().ToString("N") + PartialSuffix;
      var keepTemporary = false;
      try {
         await using (var source = await download(ct))
         await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                         FileOptions.Asynchronous)) {
            await source.CopyToAsync(output, ct);
         }

         if (new FileInfo(temporary).Length > LimitBytes) {
            // Too large to keep: hand it over and let the file go when the caller closes it.
            keepTemporary = true;
            return new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920,
               FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
         }

         try { File.Move(temporary, target); }
         catch (IOException) when (File.Exists(target)) {
            // Another load stored the same key first; its bytes are identical.
         }

         await TrimAsync(target);
         return TryOpen(target) ?? throw new IOException("The cached file disappeared right after it was stored.");
      }
      finally {
         if (!keepTemporary) TryDelete(temporary);
      }
   }

   /// <summary>Total size of the files currently held by the cache, in bytes.</summary>
   public long SizeBytes() => Files().Sum(f => f.Length);

   /// <summary>Removes every cached file. Files still open by a reader are removed when that reader closes.</summary>
   public void Clear() {
      foreach (var file in Files()) TryDelete(file.FullName);
   }

   private static Stream? TryOpen(string path) {
      try {
         var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
         try { File.SetLastAccessTimeUtc(path, DateTime.UtcNow); }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The use time only steers trimming; a failed update keeps the content usable.
         }
         return stream;
      }
      catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
         return null;
      }
   }

   private async Task TrimAsync(string keep) {
      await _trimGate.WaitAsync();
      try {
         var now = DateTime.UtcNow;
         var files = new List<FileInfo>();
         foreach (var file in Files()) {
            if (file.Name.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase)) {
               // Left behind by a load that never finished (crash, power loss).
               if (now - file.LastWriteTimeUtc > StalePartialAge) TryDelete(file.FullName);
               continue;
            }
            files.Add(file);
         }

         var total = files.Sum(f => f.Length);
         foreach (var file in files.OrderBy(f => f.LastAccessTimeUtc)) {
            if (total <= LimitBytes) break;
            if (string.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase)) continue;
            if (TryDelete(file.FullName)) total -= file.Length;
         }
      }
      finally {
         _trimGate.Release();
      }
   }

   private IEnumerable<FileInfo> Files() {
      var root = new DirectoryInfo(Root);
      if (!root.Exists) return [];
      try { return root.EnumerateFiles("*", SearchOption.AllDirectories).ToList(); }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
   }

   private static bool TryDelete(string path) {
      try {
         File.Delete(path);
         return true;
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
         return false;
      }
   }

   // The key is hashed so any text (slashes, colons, long ids) becomes one safe, fixed-length file name.
   private static string FileName(string key) =>
      Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

   private static string SafeSegment(string value) {
      var invalid = Path.GetInvalidFileNameChars();
      var builder = new StringBuilder(value.Length);
      foreach (var c in value.Trim()) builder.Append(invalid.Contains(c) || c is ':' or '/' or '\\' ? '_' : c);
      var text = builder.ToString().Trim('.', ' ');
      if (text.Length == 0) text = "_";
      return text.Length > 80 ? text[..80] : text;
   }
}

/// <summary>Loads immutable server content through the application's <see cref="ObjectCache"/>.</summary>
public static class ObjectCacheExtensions
{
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
      return ObjectCache.For(app).OpenAsync(host, key, download, ct);
   }
}
