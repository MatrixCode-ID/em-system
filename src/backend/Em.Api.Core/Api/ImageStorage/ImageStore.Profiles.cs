using System.Data;
using System.Text.Json;
using Em.Api.Core.Models;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.ImageStorage;

internal sealed partial class ImageStore
{
   internal const string SettingsKey = "Em.ImageStorage.Settings";
   private const int ProfileSource = (int)ImageVariantSource.Profile;

   #region Profiles
   public async Task<ImageProfileInfo[]> ProfilesAsync(CancellationToken ct = default) {
      var profiles = await db.Profiles.OrderBy(x => x.cImageProfileName).ToArrayAsync(ct);
      var variants = await db.ProfileVariants.OrderBy(x => x.cImageProfileVariantOrder).ThenBy(x => x.cImageProfileVariantName).ToArrayAsync(ct);
      var counts = await db.Images.Where(x => x.cImageProfileId != null).GroupBy(x => x.cImageProfileId)
         .Select(g => new { Id = g.Key, Count = g.Count() }).ToArrayAsync(ct);
      return profiles.Select(p => MapProfile(p, variants.Where(v => v.cImageProfileId == p.cImageProfileId),
         counts.FirstOrDefault(c => c.Id == p.cImageProfileId)?.Count ?? 0)).ToArray();
   }

   public async Task<ImageProfileImpact> ProfileImpactAsync(ImageProfileSave draft, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(draft);
      if (string.IsNullOrWhiteSpace(draft.Id)) return new ImageProfileImpact(0, 0, 0);
      var plan = await PlanAsync(draft.Id, Normalize(draft), ct);
      return plan.Impact;
   }

   public async Task<ImageProfileSaveResult> SaveProfileAsync(ImageProfileSave request, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(request);
      var wanted = Normalize(request);
      var note = (request.Note ?? "").Trim();
      if (note.Length > 500) throw new ActionException("The profile description has at most 500 characters.", 400);
      var now = DateTime.UtcNow;
      ta_ImageProfile row;
      ProfilePlan plan;
      List<(string ImageId, string VariantId)> removedFiles = [];
      await using (var tx = await db.Database.BeginTransactionAsync(ct)) {
         if (string.IsNullOrWhiteSpace(request.Id)) {
            var name = (request.Name ?? "").Trim().ToLowerInvariant();
            if (ImageNames.ValidateProfileName(name) is { } nameError) throw new ActionException(nameError, 400);
            if (await db.Profiles.AnyAsync(x => x.cImageProfileName == name, ct)) throw new ActionException($"A profile named '{name}' already exists.", 409);
            row = new ta_ImageProfile { cImageProfileId = Ulid.NewUlid().ToString(), cImageProfileName = name, datestamp = now };
            db.Profiles.Add(row);
            plan = new ProfilePlan(new ImageProfileImpact(0, 0, 0), [], [], [], []);
         }
         else {
            row = await db.Profiles.AsTracking().SingleOrDefaultAsync(x => x.cImageProfileId == request.Id, ct)
                  ?? throw new ActionException("The profile was not found.", 404);
            plan = await PlanAsync(row.cImageProfileId, wanted, ct);
         }
         row.cImageProfileNote = note.Length == 0 ? null : note;
         row.cImageProfileState = (int)(request.IsActive ? ImageProfileState.Active : ImageProfileState.Inactive);
         row.ustamp = now;

         var stored = await db.ProfileVariants.AsTracking().Where(x => x.cImageProfileId == row.cImageProfileId).ToListAsync(ct);
         for (var index = 0; index < wanted.Length; index++) {
            var (name, spec) = (wanted[index].Name, wanted[index].Spec.ToJson());
            var current = stored.FirstOrDefault(x => x.cImageProfileVariantName == name);
            if (current is null) {
               db.ProfileVariants.Add(new ta_ImageProfileVariant {
                  cImageProfileVariantId = Ulid.NewUlid().ToString(), cImageProfileId = row.cImageProfileId, cImageProfileVariantName = name,
                  cImageProfileVariantOrder = index + 1, cImageProfileVariantSpec = spec, ustamp = now, datestamp = now
               });
            }
            else {
               current.cImageProfileVariantOrder = index + 1;
               current.cImageProfileVariantSpec = spec;
               current.ustamp = now;
            }
         }
         foreach (var gone in stored.Where(x => wanted.All(w => w.Name != x.cImageProfileVariantName))) db.ProfileVariants.Remove(gone);

         // Variants that came from the profile follow it.
         if (plan.Changed.Count > 0) {
            var changedIds = plan.Changed.Select(x => x.VariantId).ToArray();
            foreach (var chunk in changedIds.Chunk(400)) {
               if (plan.FormatChanged.Count > 0) {
                  var formatIds = chunk.Where(plan.FormatChanged.Contains).ToArray();
                  var linked = formatIds.Length == 0 ? null : await db.Links.Where(x => x.cImageVariantId != null && formatIds.Contains(x.cImageVariantId))
                     .Select(x => x.cImageLinkPath).FirstOrDefaultAsync(ct);
                  if (linked is not null)
                     throw new ActionException($"The public link '{linked}' serves a variant whose format would change. Remove the public links of that variant first.", 409);
               }
               foreach (var variant in await db.Variants.AsTracking().Where(x => chunk.Contains(x.cImageVariantId)).ToArrayAsync(ct)) {
                  variant.cImageVariantSpec = wanted.First(w => w.Name == variant.cImageVariantName).Spec.ToJson();
                  Queue(variant);
               }
            }
         }
         foreach (var chunk in plan.Removed.Chunk(400)) {
            var ids = chunk.Select(x => x.VariantId).ToArray();
            await db.Links.Where(x => x.cImageVariantId != null && ids.Contains(x.cImageVariantId)).ExecuteDeleteAsync(ct);
            await db.Variants.Where(x => ids.Contains(x.cImageVariantId)).ExecuteDeleteAsync(ct);
            removedFiles.AddRange(chunk);
         }
         foreach (var (imageId, name) in plan.Added) {
            db.Variants.Add(new ta_ImageVariant {
               cImageVariantId = Ulid.NewUlid().ToString(), cImageId = imageId, cImageVariantName = name,
               cImageVariantState = (int)ImageVariantState.Pending, cImageVariantSource = ProfileSource,
               cImageVariantSpec = wanted.First(w => w.Name == name).Spec.ToJson(), ustamp = now, datestamp = now
            });
         }
         await db.SaveChangesAsync(ct);
         await tx.CommitAsync(ct);
      }
      foreach (var (imageId, variantId) in removedFiles) await PurgeObjectAsync(VariantKey(imageId, variantId), ct);
      runtime.Signal();
      runtime.LinksChanged();
      await AuditAsync(row.cImageProfileId, "profile.changed", $"Saved image profile '{row.cImageProfileName}'",
         new { variants = wanted.Select(x => x.Name).ToArray(), plan.Impact.VariantsToGenerate, plan.Impact.VariantsToDelete }, "profile");
      var info = (await ProfilesAsync(ct)).Single(x => x.Id == row.cImageProfileId);
      return new ImageProfileSaveResult(info, plan.Impact);
   }

   public async Task DeleteProfileAsync(string profileId, CancellationToken ct = default) {
      var row = await db.Profiles.SingleOrDefaultAsync(x => x.cImageProfileId == profileId, ct) ?? throw new ActionException("The profile was not found.", 404);
      if (await db.Images.AnyAsync(x => x.cImageProfileId == profileId, ct))
         throw new ActionException("Images use this profile. Make it inactive instead, or delete those images permanently first.", 409);
      await using (var tx = await db.Database.BeginTransactionAsync(ct)) {
         await db.ProfileVariants.Where(x => x.cImageProfileId == profileId).ExecuteDeleteAsync(ct);
         await db.Profiles.Where(x => x.cImageProfileId == profileId).ExecuteDeleteAsync(ct);
         await tx.CommitAsync(ct);
      }
      await AuditAsync(profileId, "profile.changed", $"Deleted image profile '{row.cImageProfileName}'", null, "profile");
   }

   private sealed record ProfilePlan(ImageProfileImpact Impact, List<(string ImageId, string VariantId)> Changed, HashSet<string> FormatChanged,
      List<(string ImageId, string VariantId)> Removed, List<(string ImageId, string Name)> Added);

   private static ImageProfileVariantInfo[] Normalize(ImageProfileSave request) {
      var variants = request.Variants ?? [];
      if (variants.Length == 0) throw new ActionException("A profile needs at least one variant.", 400);
      if (variants.Length > 50) throw new ActionException("A profile has at most 50 variants.", 400);
      var result = new List<ImageProfileVariantInfo>(variants.Length);
      foreach (var variant in variants) {
         var name = (variant?.Name ?? "").Trim();
         if (ImageNames.ValidateVariantName(name) is { } nameError) throw new ActionException(nameError, 400);
         if (result.Any(x => x.Name == name)) throw new ActionException($"The variant '{name}' is listed twice.", 400);
         var spec = variant!.Spec ?? new ImageVariantSpec();
         if (spec.Validate() is { } specError) throw new ActionException($"Variant '{name}': {specError}", 400);
         result.Add(new ImageProfileVariantInfo(name, spec));
      }
      return [.. result];
   }

   private async Task<ProfilePlan> PlanAsync(string profileId, ImageProfileVariantInfo[] wanted, CancellationToken ct) {
      var stored = await db.ProfileVariants.Where(x => x.cImageProfileId == profileId).ToArrayAsync(ct);
      var changedNames = new HashSet<string>(StringComparer.Ordinal);
      var formatNames = new HashSet<string>(StringComparer.Ordinal);
      foreach (var want in wanted) {
         if (stored.FirstOrDefault(x => x.cImageProfileVariantName == want.Name) is not { } current) continue;
         var old = ImageVariantSpec.FromJson(current.cImageProfileVariantSpec);
         if (old.ToJson() == want.Spec.ToJson()) continue;
         changedNames.Add(want.Name);
         if (old.Format != want.Spec.Format) formatNames.Add(want.Name);
      }
      var removedNames = stored.Select(x => x.cImageProfileVariantName).Where(n => wanted.All(w => w.Name != n)).ToHashSet(StringComparer.Ordinal);
      var addedNames = wanted.Select(x => x.Name).Where(n => stored.All(s => s.cImageProfileVariantName != n)).ToArray();

      var imageIds = await db.Images.Where(x => x.cImageProfileId == profileId).Select(x => x.cImageId).ToArrayAsync(ct);
      var existing = await (from variant in db.Variants
                            join image in db.Images on variant.cImageId equals image.cImageId
                            where image.cImageProfileId == profileId
                            select new { variant.cImageId, variant.cImageVariantId, variant.cImageVariantName, variant.cImageVariantSource }).ToArrayAsync(ct);
      var changed = new List<(string, string)>();
      var formatChanged = new HashSet<string>(StringComparer.Ordinal);
      var removed = new List<(string, string)>();
      foreach (var variant in existing.Where(x => x.cImageVariantSource == ProfileSource)) {
         if (changedNames.Contains(variant.cImageVariantName)) {
            changed.Add((variant.cImageId, variant.cImageVariantId));
            if (formatNames.Contains(variant.cImageVariantName)) formatChanged.Add(variant.cImageVariantId);
         }
         else if (removedNames.Contains(variant.cImageVariantName)) removed.Add((variant.cImageId, variant.cImageVariantId));
      }
      var added = new List<(string, string)>();
      if (addedNames.Length > 0) {
         // An image that already has a variant of that name (made by hand) keeps it.
         var taken = existing.Select(x => (x.cImageId, x.cImageVariantName)).ToHashSet();
         foreach (var imageId in imageIds)
            foreach (var name in addedNames)
               if (!taken.Contains((imageId, name))) added.Add((imageId, name));
      }
      return new ProfilePlan(new ImageProfileImpact(imageIds.Length, changed.Count + added.Count, removed.Count), changed, formatChanged, removed, added);
   }

   private static ImageProfileInfo MapProfile(ta_ImageProfile profile, IEnumerable<ta_ImageProfileVariant> variants, int images) => new(
      profile.cImageProfileId, profile.cImageProfileName, profile.cImageProfileNote, profile.cImageProfileState >= 0, profile.cImageProfileDeclared, images,
      variants.Select(v => new ImageProfileVariantInfo(v.cImageProfileVariantName, ImageVariantSpec.FromJson(v.cImageProfileVariantSpec))).ToArray(),
      profile.ustamp);
   #endregion

   #region Settings
   public Task<ImageSettings> SettingsAsync(CancellationToken ct = default) => ReadSettingsAsync(db, runtime, ct);

   /// <summary>Reads the settings; a missing or unreadable document gives the defaults written in code.</summary>
   internal static async Task<ImageSettings> ReadSettingsAsync(ImageStorageDbContext db, ImageStorageRuntime runtime, CancellationToken ct) {
      if (runtime.CachedSettings is { } cached) return Copy(cached);
      var value = await db.Meta.Where(x => x.cMetaKey == SettingsKey).Select(x => x.cMetaValue).SingleOrDefaultAsync(ct);
      var settings = Parse(value);
      runtime.CacheSettings(settings);
      return Copy(settings);
   }

   public async Task<ImageSettings> SaveSettingsAsync(ImageSettings settings, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(settings);
      settings.PublicBaseUrl = (settings.PublicBaseUrl ?? "").Trim().TrimEnd('/');
      if (settings.Validate() is { } error) throw new ActionException(error, 400);
      await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)) {
         var query = EmSqlDialects.TryFor(db) is null
            ? db.Meta.Where(x => x.cMetaKey == SettingsKey)
            : db.Meta.LockRows(EmRowLock.Range, (nameof(ta_Meta.cMetaKey), SettingsKey));
         var row = await query.AsTracking().SingleOrDefaultAsync(ct);
         var current = Parse(row?.cMetaValue);
         if (current.Revision != settings.Revision) throw new ActionException("The settings changed. Reload before saving.", 409);
         settings.Revision = current.Revision + 1;
         var json = JsonSerializer.Serialize(settings);
         if (row is null) {
            db.Meta.Add(new ta_Meta {
               cMetaKey = SettingsKey, cMetaValue = json, cMetaDescription = "Image Storage settings (JSON). Edit them in Image Storage Manager.",
               ustamp = DateTime.UtcNow
            });
         }
         else {
            row.cMetaValue = json;
            row.ustamp = DateTime.UtcNow;
         }
         await db.SaveChangesAsync(ct);
         await tx.CommitAsync(ct);
      }
      runtime.CacheSettings(Copy(settings));
      await AuditAsync(SettingsKey, "settings.changed", "Changed Image Storage settings", null, "settings");
      return settings;
   }

   private static ImageSettings Parse(string? json) {
      if (string.IsNullOrWhiteSpace(json)) return new ImageSettings();
      try {
         var settings = JsonSerializer.Deserialize<ImageSettings>(json) ?? new ImageSettings();
         settings.PublicBaseUrl ??= "";
         // A stored value outside its range falls back to all defaults except the revision, so a bad edit cannot stop the feature.
         return settings.Validate() is null ? settings : new ImageSettings { Revision = settings.Revision };
      }
      catch (JsonException) { return new ImageSettings(); }
   }

   private static ImageSettings Copy(ImageSettings s) => new() {
      Revision = s.Revision, MemoryLimitMb = s.MemoryLimitMb, AreaLimitMegapixels = s.AreaLimitMegapixels, DiskLimitMb = s.DiskLimitMb,
      MaxAttempts = s.MaxAttempts, MaxAgeSeconds = s.MaxAgeSeconds, SharedMaxAgeSeconds = s.SharedMaxAgeSeconds,
      PublicBaseUrl = s.PublicBaseUrl, AllowSearchIndexing = s.AllowSearchIndexing
   };
   #endregion
}
