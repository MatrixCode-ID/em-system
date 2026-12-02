using Em.Ui.Core.Release.Format;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Em.Ui.Wpf.Core.Release
{
   /// <summary>
   /// Thrown by Sync when the state that was compared is no longer valid: the target's <c>release.json</c>
   /// changed (someone else synced first), or the local publish folder changed. The way out is always the
   /// same: compare again.
   /// </summary>
   public sealed class ReleaseConflictException(string message) : Exception(message);

   /// <summary>
   /// Publishes the local publish folder to the target, one way and without a lock, in the order listed in
   /// <c>doc/release-format.md</c> section 7: folders, upload new/changed files, <c>release.json.sig</c>,
   /// <c>release.json</c>, then delete what is not listed.
   /// </summary>
   public static class ReleaseSync
   {
      /// <summary>
      /// Runs Sync on top of the comparison result <paramref name="comparison"/>.
      /// </summary>
      /// <param name="target">The same target as the one used when comparing.</param>
      /// <param name="comparison">The last Compare result.</param>
      /// <param name="signingKey">The ECDSA P-256 private key used to sign <c>release.json</c>.</param>
      /// <param name="progress">Receives progress; may be <c>null</c>.</param>
      /// <param name="token">
      /// Cancels Sync. One that is cancelled before <c>release.json.sig</c> is written does not write a new
      /// <c>release.json</c>; the same Sync can simply be repeated.
      /// </param>
      /// <param name="launcher">Signed metadata of the prepared product launcher.</param>
      /// <param name="profile">Optional profile for release note checks and the application version or Android metadata included in the manifest.</param>
      /// <returns>The manifest that was published.</returns>
      /// <exception cref="ReleaseConflictException">The target or the local publish folder changed since the comparison.</exception>
      public static async Task<ReleaseManifest> SyncAsync(ReleaseTarget target, ReleaseComparison comparison,
         ECDsa signingKey, IProgress<ReleaseProgress>? progress, CancellationToken token, ReleaseLauncherMetadata? launcher = null, ReleaseProfile? profile = null) {
         if (profile is not null) await Em.Ui.Wpf.Core.ReleaseNotes.ReleaseNoteGuard.RequireAsync(profile, target, token, syncing: true);
         var local = comparison.Local;
         var uploads = comparison.Items.Where(ReleaseComparison.IsUpload).ToArray();

         progress?.Report(new ReleaseProgress("Checking", 0, 0, null, 0, 0));
         if (await Task.Run(local.FindChange, token).ConfigureAwait(false) is { } changed) {
            throw new ReleaseConflictException(
               $"The local publish folder has changed since it was compared ('{changed}'). Compare again.");
         }

         if (await target.GetMaxFileSizeAsync(token).ConfigureAwait(false) is { } maxSize &&
             uploads.Where(r => r.LocalSize > maxSize).ToArray() is { Length: > 0 } tooLarge) {
            throw new InvalidOperationException(
               $"These files are larger than the {maxSize:N0} bytes the target accepts per file:\n" +
               string.Join("\n", tooLarge.Take(15).Select(r => r.Path)));
         }

         // The guard that stands in for a lock: whoever synced since the compare wins, and this Sync stops
         // before touching anything.
         var current = await target.ReadFileAsync(ReleaseLayout.ManifestFileName, token).ConfigureAwait(false);
         if (!SameBytes(current, comparison.RemoteManifestBytes)) {
            throw new ReleaseConflictException(
               "The release at the target has changed since it was compared (someone else may have synced). Compare again.");
         }

         // Signed before the first upload, so a key that cannot sign fails with nothing touched.
         ReleaseAndroidMetadata? android = null;
         if (profile?.Platform == ReleasePlatform.Android) {
            android = AndroidReleaseBuilder.Metadata(profile, local.Files);
            if (current is not null) {
               var previous = ReleaseManifestSerializer.Deserialize(current);
               if (previous.Android is not { } old || old.ApplicationId != android.ApplicationId)
                  throw new ReleaseConflictException("The destination is not this Android application.");
               if (old.VersionCode > android.VersionCode || old.VersionCode == android.VersionCode &&
                   (old != android || previous.Files[0].Sha256 != local.Files[0].Sha256))
                  throw new ReleaseConflictException("The destination version changed. Prepare again.");
            }
            launcher = null;
         }
         var version = profile is null ? null : ReleaseArtifact.ManifestVersion(ReleaseArtifact.ReadVersion(local, profile));
         if (profile?.ReleaseNoteLock == true && (version is null || version != ReleaseArtifact.ManifestVersion(ReleaseNotes.ReleaseNoteGuard.Version(profile))))
            throw new ReleaseConflictException("The prepared application version does not match the profile. Prepare again before Sync.");
         var manifest = new ReleaseManifest {
            Version = version,
            PublishedAtUtc = TruncateToSeconds(DateTime.UtcNow),
            Files = local.Files,
            Launcher = launcher,
            Android = android
         };
         var manifestBytes = ReleaseManifestSerializer.Serialize(manifest);
         var signatureBytes = ReleaseManifestSerializer.SerializeSignature(ReleaseSignature.Sign(manifestBytes, signingKey));

         await target.PreflightAsync(local.Files.Select(f => new Em.Api.Core.Models.CdnSyncFile { Path = ReleaseTarget.BinaryPath(f.Path), Size = f.Size })
            .Concat(new[] { new Em.Api.Core.Models.CdnSyncFile { Path = ReleaseLayout.ManifestFileName, Size = manifestBytes.Length },
               new Em.Api.Core.Models.CdnSyncFile { Path = ReleaseLayout.SignatureFileName, Size = signatureBytes.Length } }).ToArray(), token).ConfigureAwait(false);

         // 1. Folders, parents first.
         var folders = uploads.Select(r => ReleaseTarget.ParentOf(r.Path))
            .OfType<string>()
            .SelectMany(Ancestry)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(r => r.Count(c => c == '/'))
            .ThenBy(r => r, StringComparer.Ordinal)
            .ToArray();
         progress?.Report(new ReleaseProgress("Creating folders", 0, folders.Length + 1, null, 0, 0));
         await target.EnsureFolderAsync(ReleaseLayout.BinariesFolder, token).ConfigureAwait(false);
         for (var index = 0; index < folders.Length; index++) {
            progress?.Report(new ReleaseProgress("Creating folders", index + 2, folders.Length + 1, folders[index], 0, 0));
            await target.EnsureFolderAsync(ReleaseTarget.BinaryPath(folders[index]), token).ConfigureAwait(false);
         }

         // 2. New and changed files.
         var total = uploads.Sum(r => r.LocalSize ?? 0);
         var done = 0L;
         var sinceReport = Stopwatch.StartNew();
         for (var index = 0; index < uploads.Length; index++) {
            token.ThrowIfCancellationRequested();
            var item = uploads[index];
            var before = done;
            var position = index + 1;
            progress?.Report(new ReleaseProgress("Uploading", position, uploads.Length, item.Path, before, total));
            var fileProgress = new InlineProgress<long>(sent => {
               if (sinceReport.ElapsedMilliseconds < 100) return;
               sinceReport.Restart();
               progress?.Report(new ReleaseProgress("Uploading", position, uploads.Length, item.Path, before + sent, total));
            });

            await using var file = new FileStream(local.FullPathOf(item.Path), FileMode.Open, FileAccess.Read,
               FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await target.WriteFileAsync(ReleaseTarget.BinaryPath(item.Path), file, fileProgress, token)
               .ConfigureAwait(false);
            done += item.LocalSize ?? 0;
         }

         // 3 and 4. Signature first, then the manifest it signs. Past this point Cancel no longer stops the
         // pair: a new signature beside the old manifest would leave the release unreadable until the next
         // Sync.
         token.ThrowIfCancellationRequested();
         progress?.Report(new ReleaseProgress("Writing release.json", 0, 0, null, total, total));
         await WriteBytesAsync(target, ReleaseLayout.SignatureFileName, signatureBytes, CancellationToken.None)
            .ConfigureAwait(false);
         await WriteBytesAsync(target, ReleaseLayout.ManifestFileName, manifestBytes, CancellationToken.None)
            .ConfigureAwait(false);

         // 5. Whatever the new release no longer lists. Files inside a folder that goes as a whole are left
         // to that folder's delete.
         var deletes = comparison.Items
            .Where(r => r.Status == ReleaseDiffStatus.Removed && !comparison.FoldersToDelete.Any(f =>
               r.Path.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)))
            .Select(r => (r.Path, IsFolder: false))
            .Concat(comparison.FoldersToDelete.Select(r => (Path: r, IsFolder: true)))
            .ToArray();
         for (var index = 0; index < deletes.Length; index++) {
            progress?.Report(new ReleaseProgress("Deleting", index + 1, deletes.Length, deletes[index].Path, 0, 0));
            await target.DeleteAsync(ReleaseTarget.BinaryPath(deletes[index].Path), deletes[index].IsFolder, token)
               .ConfigureAwait(false);
         }

         // 6. Whatever the target applies to the final tree (the CDN hides its release folders from listings).
         await target.CompleteSyncAsync(token).ConfigureAwait(false);

         return manifest;
      }

      /// <summary><c>true</c> when both file contents are exactly the same, including both being absent.</summary>
      public static bool SameBytes(byte[]? left, byte[]? right) =>
         left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);

      private static async Task WriteBytesAsync(ReleaseTarget target, string path, byte[] bytes, CancellationToken token) {
         await using var stream = new MemoryStream(bytes, writable: false);
         await target.WriteFileAsync(path, stream, null, token).ConfigureAwait(false);
      }

      private static IEnumerable<string> Ancestry(string folder) {
         for (var current = folder; current is not null; current = ReleaseTarget.ParentOf(current))
            yield return current;
      }

      private static DateTime TruncateToSeconds(DateTime value) =>
         new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
   }
}
