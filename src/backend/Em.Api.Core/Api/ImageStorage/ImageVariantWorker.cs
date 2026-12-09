using Em.Api.Core.Models;
using Em.Api.Core.ObjectStorage;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.ImageStorage;

/// <summary>What one run of the variant queue did.</summary>
internal enum ImageVariantRun
{
   /// <summary>Nothing is waiting.</summary>
   Idle,

   /// <summary>A variant was generated.</summary>
   Done,

   /// <summary>A variant failed; it is retried later or marked as failed.</summary>
   Failed,

   /// <summary>Storage is not available right now; nothing was changed.</summary>
   Unavailable
}

/// <summary>The steps of the variant queue, separate from the hosted service so that they can be run directly.</summary>
internal static class ImageVariantQueue
{
   private static readonly int[] Waiting = [(int)ImageVariantState.Pending, (int)ImageVariantState.Outdated];

   /// <summary>Puts variants that were being generated when the server stopped back into the queue.</summary>
   public static async Task<int> RecoverAsync(ImageStorageDbContext db, CancellationToken ct) {
      var now = DateTime.UtcNow;
      var again = await db.Variants.Where(x => x.cImageVariantState == (int)ImageVariantState.Processing && x.cImageVariantVersion != null)
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageVariantState, (int)ImageVariantState.Outdated).SetProperty(x => x.ustamp, now), ct);
      var first = await db.Variants.Where(x => x.cImageVariantState == (int)ImageVariantState.Processing)
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageVariantState, (int)ImageVariantState.Pending).SetProperty(x => x.ustamp, now), ct);
      return again + first;
   }

   /// <summary>Creates the profiles declared in code that do not exist yet. An existing profile is never changed.</summary>
   public static async Task<int> ProvisionProfilesAsync(ImageStorageDbContext db, ImageStorageRuntime runtime, ILogger logger, CancellationToken ct) {
      var created = 0;
      foreach (var declaration in runtime.DeclaredProfiles) {
         if (await db.Profiles.AnyAsync(x => x.cImageProfileName == declaration.Name, ct)) continue;
         var now = DateTime.UtcNow;
         var id = Ulid.NewUlid().ToString();
         db.Profiles.Add(new ta_ImageProfile {
            cImageProfileId = id, cImageProfileName = declaration.Name, cImageProfileState = (int)ImageProfileState.Active,
            cImageProfileNote = declaration.Description, cImageProfileDeclared = true, ustamp = now, datestamp = now
         });
         for (var index = 0; index < declaration.Variants.Length; index++) {
            db.ProfileVariants.Add(new ta_ImageProfileVariant {
               cImageProfileVariantId = Ulid.NewUlid().ToString(), cImageProfileId = id, cImageProfileVariantName = declaration.Variants[index].Name,
               cImageProfileVariantOrder = index + 1, cImageProfileVariantSpec = declaration.Variants[index].Spec.ToJson(), ustamp = now, datestamp = now
            });
         }
         await db.SaveChangesAsync(ct);
         db.ChangeTracker.Clear();
         logger.LogInformation("Image Storage created the declared profile {Profile}.", declaration.Name);
         created++;
      }
      return created;
   }

   /// <summary>Generates the oldest waiting variant that is not listed in <paramref name="skip"/>.</summary>
   /// <param name="db">Database context of the run.</param>
   /// <param name="runtime">Runtime of the feature.</param>
   /// <param name="store">Object storage, or <c>null</c> when it is not turned on.</param>
   /// <param name="skip">Variants already tried in this sweep; a failed variant is added so that it is retried in a later sweep.</param>
   /// <param name="logger">Logger.</param>
   /// <param name="ct">Cancellation.</param>
   public static async Task<ImageVariantRun> RunNextAsync(ImageStorageDbContext db, ImageStorageRuntime runtime, IObjectStore? store,
      HashSet<string> skip, ILogger logger, CancellationToken ct) {
      if (store is null) return ImageVariantRun.Unavailable;
      db.ChangeTracker.Clear();
      var candidates = db.Variants.Where(x => Waiting.Contains(x.cImageVariantState) && db.Images.Any(i => i.cImageId == x.cImageId && i.cImageState >= 0));
      if (skip.Count > 0) candidates = candidates.Where(x => !skip.Contains(x.cImageVariantId));
      var next = await candidates.OrderBy(x => x.ustamp).ThenBy(x => x.cImageVariantId).Select(x => x.cImageVariantId).FirstOrDefaultAsync(ct);
      if (next is null) return ImageVariantRun.Idle;
      skip.Add(next);
      var settings = await ImageStore.ReadSettingsAsync(db, runtime, ct);
      var variant = await db.Variants.AsTracking().SingleAsync(x => x.cImageVariantId == next, ct);
      var image = await db.Images.SingleAsync(x => x.cImageId == variant.cImageId, ct);
      var specJson = variant.cImageVariantSpec;
      var spec = ImageVariantSpec.FromJson(specJson);
      variant.cImageVariantState = (int)ImageVariantState.Processing;
      variant.cImageVariantAttempts++;
      variant.ustamp = DateTime.UtcNow;
      await db.SaveChangesAsync(ct);

      string? error = null;
      ImageProcessResult? result = null;
      StoreObjectInfo? stored = null;
      try {
         if (spec.Validate() is { } invalid) throw new InvalidOperationException(invalid);
         ImageProcessor.ApplyLimits(settings);
         await using var original = await store.OpenAsync(runtime.Bucket, ImageStore.OriginalKey(image.cImageId), null, ct);
         await using var output = ImageStore.TempFile();
         result = await Task.Run(() => ImageProcessor.Generate(original.Content, (ImageFormat)image.cImageFormat, spec, image.cImageFocusX, image.cImageFocusY, output), ct);
         output.Position = 0;
         stored = await store.PutAsync(runtime.Bucket, ImageStore.VariantKey(image.cImageId, variant.cImageVariantId), output, result.Mime, null, ct);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested) {
         throw;
      }
      catch (ActionException ex) when (ex.StatusCode == 503) {
         // Object storage is switched off: put the variant back untouched and wait.
         variant.cImageVariantState = (int)(variant.cImageVariantVersion is null ? ImageVariantState.Pending : ImageVariantState.Outdated);
         variant.cImageVariantAttempts = Math.Max(0, variant.cImageVariantAttempts - 1);
         await db.SaveChangesAsync(ct);
         return ImageVariantRun.Unavailable;
      }
      catch (Exception ex) {
         error = ex.Message;
         logger.LogWarning(ex, "Image Storage could not generate variant {Variant} of image {Image} (attempt {Attempt}).",
            variant.cImageVariantName, image.cImageId, variant.cImageVariantAttempts);
      }

      // The variant may have been changed or deleted while it was generated: what was written then belongs to an older specification.
      db.ChangeTracker.Clear();
      var current = await db.Variants.AsTracking().SingleOrDefaultAsync(x => x.cImageVariantId == next, ct);
      if (current is null) {
         if (stored is not null) await PurgeAsync(store, runtime.Bucket, ImageStore.VariantKey(image.cImageId, next), ct);
         return ImageVariantRun.Done;
      }
      if (current.cImageVariantState != (int)ImageVariantState.Processing || current.cImageVariantSpec != specJson) {
         if (stored is not null) current.cImageVariantVersion ??= stored.Version;
         await db.SaveChangesAsync(ct);
         skip.Remove(next);
         runtime.Signal();
         return ImageVariantRun.Done;
      }
      current.ustamp = DateTime.UtcNow;
      if (error is null && result is not null && stored is not null) {
         current.cImageVariantState = (int)ImageVariantState.Ready;
         current.cImageVariantError = null;
         current.cImageVariantMime = result.Mime;
         current.cImageVariantWidth = result.Width;
         current.cImageVariantHeight = result.Height;
         current.cImageVariantBytes = stored.Size;
         current.cImageVariantVersion = stored.Version;
         await db.SaveChangesAsync(ct);
         runtime.LinksChanged();
         return ImageVariantRun.Done;
      }
      current.cImageVariantError = error is { Length: > 1000 } ? error[..1000] : error;
      current.cImageVariantState = current.cImageVariantAttempts >= settings.MaxAttempts
         ? (int)ImageVariantState.Failed
         : (int)(current.cImageVariantVersion is null ? ImageVariantState.Pending : ImageVariantState.Outdated);
      await db.SaveChangesAsync(ct);
      return ImageVariantRun.Failed;
   }

   private static async Task PurgeAsync(IObjectStore store, string bucket, string key, CancellationToken ct) {
      try {
         foreach (var version in await store.VersionsAsync(bucket, key, ct)) await store.PurgeVersionAsync(bucket, key, version.Version, ct);
      }
      catch (ActionException) { /* nothing to remove */ }
   }
}

/// <summary>
/// Startup checks and the background queue of Image Storage. At startup: verifies the schema, creates declared
/// profiles and puts interrupted variants back into the queue. Afterwards it generates waiting variants one at a
/// time, woken by a signal when work arrives and by a 30 second fallback poll. Assumes one API instance per database.
/// </summary>
internal sealed class ImageVariantWorker(IServiceProvider services, ImageStorageRuntime runtime, ILogger<ImageVariantWorker> logger) : BackgroundService
{
   private static readonly TimeSpan Poll = TimeSpan.FromSeconds(30);

   public override async Task StartAsync(CancellationToken ct) {
      using (var scope = services.CreateScope()) {
         var db = scope.ServiceProvider.GetRequiredService<ImageStorageDbContext>();
         try {
            await EmSqlDialects.For(db).VerifySchemaAsync(db, new EmSchemaRequirement {
               Tables = ["ta_ImageProfile", "ta_ImageProfileVariant", "ta_ImageFolder", "ta_Image", "ta_ImageVariant", "ta_ImageTag", "ta_ImageTagLink", "ta_ImageLink"],
               Views = ["vi_Image", "vi_ImageVariant"]
            }, "Image Storage tables are missing.", ct);
            await db.ImageViews.OrderBy(x => x.cImageId).FirstOrDefaultAsync(ct);
            await db.VariantViews.OrderBy(x => x.cImageVariantId).FirstOrDefaultAsync(ct);
            await db.Links.OrderBy(x => x.cImageLinkId).FirstOrDefaultAsync(ct);
         }
         catch (Exception ex) {
            throw new InvalidOperationException($"Image Storage schema is unavailable. Run {EmSqlDialects.TryFor(db)?.ScriptFolder}/tables/130-image.sql, " +
               "views/vi_Image.sql and views/vi_ImageVariant.sql on the core database, or remove AddImageStorage() from the host.", ex);
         }
         if (scope.ServiceProvider.GetService<IObjectStore>() is null)
            logger.LogWarning("Image Storage is turned on without object storage: images cannot be stored until the host calls AddObjectStorage().");
         await ImageVariantQueue.ProvisionProfilesAsync(db, runtime, logger, ct);
         var recovered = await ImageVariantQueue.RecoverAsync(db, ct);
         if (recovered > 0) logger.LogInformation("Image Storage put {Count} interrupted variants back into the queue.", recovered);
      }
      await base.StartAsync(ct);
   }

   protected override async Task ExecuteAsync(CancellationToken ct) {
      // Let the rest of the host (managed bucket provisioning included) finish starting first.
      try { await Task.Delay(TimeSpan.FromSeconds(2), ct); }
      catch (OperationCanceledException) { return; }
      while (!ct.IsCancellationRequested) {
         try {
            var skip = new HashSet<string>(StringComparer.Ordinal);
            while (!ct.IsCancellationRequested) {
               using var scope = services.CreateScope();
               var run = await ImageVariantQueue.RunNextAsync(scope.ServiceProvider.GetRequiredService<ImageStorageDbContext>(), runtime,
                  scope.ServiceProvider.GetService<IObjectStore>(), skip, logger, ct);
               if (run is ImageVariantRun.Idle or ImageVariantRun.Unavailable) break;
            }
            await runtime.WaitSignalAsync(Poll, ct);
         }
         catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return;
         }
         catch (Exception ex) {
            logger.LogError(ex, "Image Storage variant queue failed; it continues after a pause.");
            try { await Task.Delay(Poll, ct); }
            catch (OperationCanceledException) { return; }
         }
      }
   }
}
