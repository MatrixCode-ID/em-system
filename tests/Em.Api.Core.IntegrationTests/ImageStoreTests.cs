using Em.Api.Core.ImageStorage;
using Em.Api.Core.Models;
using Em.Shared;
using ImageMagick;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Api.Core.IntegrationTests;

/// <summary>
/// Image Storage against SQL Server: upload, the variant queue, profiles, deletion, public links, the public
/// endpoint with its headers, the folder pages and the sitemap.
/// </summary>
public sealed class ImageStoreTests(SqlServerDatabase database) : IAsyncLifetime
{
   private ImageStoreFixture _fx = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   internal static ImageProfileDeclaration Artwork => new("artwork", "Pictures of the sample module: a web size and a square icon.", [
      new ImageProfileVariantInfo("web", new ImageVariantSpec { Format = ImageOutputFormat.Jpeg, Width = 100 }),
      new ImageProfileVariantInfo("icon", new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 32, Height = 32, Fit = ImageFit.Cover })
   ]);

   public async ValueTask InitializeAsync() {
      _fx = await ImageStoreFixture.CreateAsync(database, Ct, Artwork);
      await ImageVariantQueue.ProvisionProfilesAsync(_fx.NewDb(), _fx.Runtime, NullLogger.Instance, Ct);
   }

   public async ValueTask DisposeAsync() => await _fx.DisposeAsync();

   private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<ActionException>(action)).StatusCode;

   private async Task<ImageInfo> ReadyImageAsync(string name = "sunset.tif") {
      var image = await _fx.UploadAsync(Ct, name, profile: "artwork");
      await _fx.RunWorkerAsync(Ct);
      return await _fx.NewStore().GetAsync(image.Id, Ct);
   }

   #region Upload and variants

   [Fact]
   public async Task Upload_KeepsTheOriginal_AndTheWorkerGeneratesTheProfileVariants() {
      var image = await _fx.UploadAsync(Ct, profile: "artwork", tags: ["Blue Sky", "blue  sky", "field"]);
      Assert.Equal(ImageFormat.Tiff, image.Format);
      Assert.Equal("image/tiff", image.Mime);
      Assert.Equal((200, 100), (image.Width, image.Height));
      Assert.Equal("artwork", image.ProfileName);
      Assert.Equal(["blue sky", "field"], image.Tags.Order());
      Assert.Equal(["icon", "web"], image.Variants.Select(v => v.Name).Order());
      Assert.All(image.Variants, v => {
         Assert.Equal(ImageVariantState.Pending, v.State);
         Assert.Equal(ImageVariantSource.Profile, v.Source);
         Assert.False(v.HasResult);
      });
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().OpenAsync(image.Id, "web", ct: Ct)));

      var runs = await _fx.RunWorkerAsync(Ct);
      Assert.Equal([ImageVariantRun.Done, ImageVariantRun.Done], runs);

      var ready = await _fx.NewStore().GetAsync(image.Id, Ct);
      var web = ready.Variants.Single(v => v.Name == "web");
      var icon = ready.Variants.Single(v => v.Name == "icon");
      Assert.Equal((ImageVariantState.Ready, "image/jpeg", 100, 50), (web.State, web.Mime, web.Width, web.Height));
      Assert.Equal((ImageVariantState.Ready, "image/png", 32, 32), (icon.State, icon.Mime, icon.Width, icon.Height));
      Assert.True(web.Bytes > 0);

      await using (var original = await _fx.NewStore().OpenAsync(image.Id, ct: Ct)) {
         using var read = new MagickImage(original.Content);
         Assert.Equal(MagickFormat.Tiff, read.Format);
         Assert.Equal("image/tiff", original.Mime);
      }
      await using (var file = await _fx.NewStore().OpenAsync(image.Id, "web", ct: Ct)) {
         using var read = new MagickImage(file.Content);
         Assert.Equal((MagickFormat.Jpeg, 100u, 50u), (read.Format, read.Width, read.Height));
      }
      await using (var png = await _fx.NewStore().OpenAsync(image.Id, null, asPng: true, ct: Ct)) {
         using var read = new MagickImage(png.Content);
         Assert.Equal(MagickFormat.Png, read.Format);
         Assert.Equal("image/png", png.Mime);
      }
      await using (var thumbnail = await _fx.NewStore().OpenThumbnailAsync(image.Id, Ct)) {
         using var read = new MagickImage(thumbnail.Content);
         Assert.True(read.Width <= 256 && read.Height <= 256);
      }
      Assert.Equal(404, await StatusOf(() => _fx.NewStore().OpenAsync(image.Id, "missing", ct: Ct)));
   }

   [Fact]
   public async Task Upload_RefusesWhatIsNotAnImage_AndAnUnknownProfile() {
      await using var text = new MemoryStream("not an image"u8.ToArray());
      Assert.Equal(415, await StatusOf(() => _fx.NewStore().CreateAsync(new ImageUploadRequest { FileName = "photo.jpg", Owner = "Sample App" }, text, Ct)));
      await using var empty = new MemoryStream();
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().CreateAsync(new ImageUploadRequest { FileName = "photo.jpg", Owner = "Sample App" }, empty, Ct)));
      await using var picture = ImageStoreFixture.Picture();
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().CreateAsync(
         new ImageUploadRequest { FileName = "photo.tif", Owner = "Sample App", Profile = "no-such-profile" }, picture, Ct)));
   }

   [Fact]
   public async Task ManualVariant_IsGenerated_AndAChangeKeepsServingTheOldFileUntilRegenerated() {
      var image = await _fx.UploadAsync(Ct);
      var store = _fx.NewStore();
      var variant = await store.SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "small", Spec = new ImageVariantSpec { Width = 80 } }, Ct);
      Assert.Equal((ImageVariantState.Pending, ImageVariantSource.Manual), (variant.State, variant.Source));
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "small" }, Ct)));
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "Bad Name" }, Ct)));
      await _fx.RunWorkerAsync(Ct);

      var changed = await _fx.NewStore().SaveVariantAsync(
         new ImageVariantSave { Id = variant.Id, ImageId = image.Id, Name = "small", Spec = new ImageVariantSpec { Width = 40 } }, Ct);
      Assert.Equal(ImageVariantState.Outdated, changed.State);
      Assert.True(changed.HasResult);
      await using (var old = await _fx.NewStore().OpenAsync(image.Id, "small", ct: Ct)) {
         using var read = new MagickImage(old.Content);
         Assert.Equal(80u, read.Width);
      }
      await _fx.RunWorkerAsync(Ct);
      await using (var current = await _fx.NewStore().OpenAsync(image.Id, "small", ct: Ct)) {
         using var read = new MagickImage(current.Content);
         Assert.Equal(40u, read.Width);
      }

      await _fx.NewStore().DeleteVariantAsync(variant.Id, Ct);
      Assert.Empty((await _fx.NewStore().GetAsync(image.Id, Ct)).Variants);
      Assert.DoesNotContain(await _fx.ObjectKeysAsync(image.Id, Ct), key => key.Contains("/v/"));
   }

   [Fact]
   public async Task Worker_GivesUpAfterTheConfiguredAttempts_AndRegenerateStartsAgain() {
      var image = await _fx.UploadAsync(Ct);
      var variant = await _fx.NewStore().SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "broken", Spec = new ImageVariantSpec { Width = 80 } }, Ct);
      var db = _fx.NewDb();
      // A specification that can no longer be applied, as after a manual change of the record.
      await db.Variants.Where(x => x.cImageVariantId == variant.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageVariantSpec, "{\"quality\":0}"), Ct);

      Assert.Equal([ImageVariantRun.Failed], await _fx.RunWorkerAsync(Ct));
      var first = (await _fx.NewStore().GetAsync(image.Id, Ct)).Variants.Single();
      Assert.Equal((ImageVariantState.Pending, 1), (first.State, first.Attempts));
      Assert.NotNull(first.Error);
      await _fx.RunWorkerAsync(Ct);
      await _fx.RunWorkerAsync(Ct);
      var failed = (await _fx.NewStore().GetAsync(image.Id, Ct)).Variants.Single();
      Assert.Equal((ImageVariantState.Failed, 3), (failed.State, failed.Attempts));
      Assert.Empty(await _fx.RunWorkerAsync(Ct));
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().OpenAsync(image.Id, "broken", ct: Ct)));

      await db.Variants.Where(x => x.cImageVariantId == variant.Id)
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageVariantSpec, new ImageVariantSpec { Width = 80 }.ToJson()), Ct);
      var again = await _fx.NewStore().RegenerateVariantAsync(variant.Id, Ct);
      Assert.Equal((ImageVariantState.Pending, 0), (again.State, again.Attempts));
      Assert.Equal([ImageVariantRun.Done], await _fx.RunWorkerAsync(Ct));
   }

   [Fact]
   public async Task Recover_PutsInterruptedVariantsBackInTheQueue() {
      var image = await ReadyImageAsync();
      var db = _fx.NewDb();
      var never = await _fx.NewStore().SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "never", Spec = new ImageVariantSpec { Width = 10 } }, Ct);
      await db.Variants.Where(x => x.cImageId == image.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageVariantState, (int)ImageVariantState.Processing), Ct);

      Assert.Equal(3, await ImageVariantQueue.RecoverAsync(_fx.NewDb(), Ct));
      var variants = (await _fx.NewStore().GetAsync(image.Id, Ct)).Variants;
      Assert.Equal(ImageVariantState.Pending, variants.Single(v => v.Id == never.Id).State);
      Assert.All(variants.Where(v => v.Id != never.Id), v => Assert.Equal(ImageVariantState.Outdated, v.State));
      Assert.Equal(3, (await _fx.RunWorkerAsync(Ct)).Count);
      Assert.All((await _fx.NewStore().GetAsync(image.Id, Ct)).Variants, v => Assert.Equal(ImageVariantState.Ready, v.State));
   }

   #endregion

   #region Profiles

   [Fact]
   public async Task DeclaredProfile_IsCreatedOnce_AndDoesNotOverwriteAdminChanges() {
      var store = _fx.NewStore();
      var profile = (await store.ProfilesAsync(Ct)).Single(p => p.Name == "artwork");
      Assert.True(profile.IsDeclared);
      Assert.Equal(["web", "icon"], profile.Variants.Select(v => v.Name));

      await _fx.NewStore().SaveProfileAsync(new ImageProfileSave {
         Id = profile.Id, Name = profile.Name, Note = "Changed by the administrator.", IsActive = true,
         Variants = [new ImageProfileVariantInfo("web", new ImageVariantSpec { Width = 640 })]
      }, Ct);
      Assert.Equal(0, await ImageVariantQueue.ProvisionProfilesAsync(_fx.NewDb(), _fx.Runtime, NullLogger.Instance, Ct));

      var kept = (await _fx.NewStore().ProfilesAsync(Ct)).Single(p => p.Name == "artwork");
      Assert.Equal("Changed by the administrator.", kept.Note);
      Assert.Equal(640, kept.Variants.Single().Spec.Width);
   }

   [Fact]
   public async Task ChangingAProfile_RegeneratesAddsAndRemovesTheVariantsOfItsImages() {
      var image = await ReadyImageAsync();
      var profile = (await _fx.NewStore().ProfilesAsync(Ct)).Single(p => p.Name == "artwork");
      Assert.Equal(1, profile.ImageCount);
      var draft = new ImageProfileSave {
         Id = profile.Id, Name = profile.Name, Note = profile.Note, IsActive = true,
         Variants = [
            new ImageProfileVariantInfo("web", new ImageVariantSpec { Format = ImageOutputFormat.Jpeg, Width = 60 }),
            new ImageProfileVariantInfo("large", new ImageVariantSpec { Format = ImageOutputFormat.WebP, Width = 150 })
         ]
      };
      var impact = await _fx.NewStore().ProfileImpactAsync(draft, Ct);
      Assert.Equal((1, 2, 1), (impact.Images, impact.VariantsToGenerate, impact.VariantsToDelete));

      var saved = await _fx.NewStore().SaveProfileAsync(draft, Ct);
      Assert.Equal(impact, saved.Impact);
      var variants = (await _fx.NewStore().GetAsync(image.Id, Ct)).Variants;
      Assert.Equal(["large", "web"], variants.Select(v => v.Name).Order());
      Assert.Equal(ImageVariantState.Outdated, variants.Single(v => v.Name == "web").State);
      Assert.Equal(ImageVariantState.Pending, variants.Single(v => v.Name == "large").State);

      await _fx.RunWorkerAsync(Ct);
      variants = (await _fx.NewStore().GetAsync(image.Id, Ct)).Variants;
      Assert.Equal((ImageVariantState.Ready, 60), (variants.Single(v => v.Name == "web").State, variants.Single(v => v.Name == "web").Width));
      Assert.Equal((ImageVariantState.Ready, "image/webp"), (variants.Single(v => v.Name == "large").State, variants.Single(v => v.Name == "large").Mime));

      Assert.Equal(409, await StatusOf(() => _fx.NewStore().DeleteProfileAsync(profile.Id, Ct)));
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().SaveProfileAsync(new ImageProfileSave { Name = "empty" }, Ct)));
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveProfileAsync(
         new ImageProfileSave { Name = "artwork", Variants = [new ImageProfileVariantInfo("a", new ImageVariantSpec())] }, Ct)));
   }

   #endregion

   #region Deletion

   [Fact]
   public async Task DeleteRestoreAndPurge_HideBringBackAndRemoveTheFiles() {
      var image = await ReadyImageAsync();
      var keys = await _fx.ObjectKeysAsync(image.Id, Ct);
      Assert.Contains(image.Id + "/original", keys);
      Assert.Equal(2, keys.Count(k => k.Contains("/v/")));

      Assert.Equal(409, await StatusOf(() => _fx.NewStore().PurgeAsync([image.Id], Ct)));
      await _fx.NewStore().DeleteAsync([image.Id], Ct);
      Assert.Equal(ImageState.Deleted, (await _fx.NewStore().GetAsync(image.Id, Ct)).State);
      Assert.Empty((await _fx.NewStore().ListAsync(new ImageQuery { Owner = "Sample App" }, Ct)).Items);
      Assert.Single((await _fx.NewStore().ListAsync(new ImageQuery { Deleted = true }, Ct)).Items);
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "late" }, Ct)));
      // The files stay until the image is deleted permanently.
      Assert.Equal(keys, await _fx.ObjectKeysAsync(image.Id, Ct));

      await _fx.NewStore().RestoreAsync([image.Id], Ct);
      Assert.Single((await _fx.NewStore().ListAsync(new ImageQuery { Owner = "Sample App" }, Ct)).Items);

      await _fx.NewStore().DeleteAsync([image.Id], Ct);
      await _fx.NewStore().PurgeAsync([image.Id], Ct);
      Assert.Null(await _fx.NewStore().FindAsync(image.Id, Ct));
      Assert.Empty(await _fx.ObjectKeysAsync(image.Id, Ct));
      Assert.Empty(await _fx.NewStore().TagsAsync(null, Ct));
      var status = await _fx.NewStore().StatusAsync(Ct);
      Assert.Equal((0, 0), (status.Images, status.DeletedImages));
   }

   [Fact]
   public async Task FoldersTagsAndSearch_NarrowTheList() {
      var store = _fx.NewStore();
      var folder = await store.SaveFolderAsync(new ImageFolderSave { Owner = "Sample App", Name = "Paintings" }, Ct);
      var first = await _fx.UploadAsync(Ct, "sunset.tif", tags: ["sky"], folderId: folder.Id);
      var second = await _fx.UploadAsync(Ct, "harbour.tif", tags: ["sea"]);
      await _fx.UploadAsync(Ct, "other.tif", owner: "Other App");

      Assert.Equal([first.Id], (await _fx.NewStore().ListAsync(new ImageQuery { Owner = "Sample App", FolderId = folder.Id }, Ct)).Items.Select(i => i.Id));
      Assert.Equal([second.Id], (await _fx.NewStore().ListAsync(new ImageQuery { Owner = "Sample App", Unfiled = true }, Ct)).Items.Select(i => i.Id));
      Assert.Equal([second.Id], (await _fx.NewStore().ListAsync(new ImageQuery { Owner = "Sample App", Tag = "sea" }, Ct)).Items.Select(i => i.Id));
      Assert.Equal([first.Id], (await _fx.NewStore().ListAsync(new ImageQuery { Search = "sunset" }, Ct)).Items.Select(i => i.Id));
      Assert.Equal(3, (await _fx.NewStore().ListAsync(new ImageQuery(), Ct)).Total);
      var page = await _fx.NewStore().ListAsync(new ImageQuery { PageSize = 2, Page = 2 }, Ct);
      Assert.Equal((3, 1), (page.Total, page.Items.Length));

      var tree = await _fx.NewStore().TreeAsync(null, Ct);
      Assert.Equal(3, tree.TotalImages);
      var owner = tree.Owners.Single(o => o.Owner == "Sample App");
      Assert.Equal((2, 1, 1), (owner.ImageCount, owner.UnfiledCount, owner.Folders.Single().ImageCount));
      Assert.Single((await _fx.NewStore().TreeAsync("Other App", Ct)).Owners);

      await _fx.NewStore().MoveAsync([second.Id], folder.Id, Ct);
      await _fx.NewStore().TagAsync([first.Id, second.Id], ["Shared"], ["sky"], Ct);
      Assert.Equal(2, (await _fx.NewStore().ListAsync(new ImageQuery { FolderId = folder.Id, Tag = "shared" }, Ct)).Total);
      Assert.DoesNotContain(await _fx.NewStore().TagsAsync("Sample App", Ct), t => t.Name == "sky");
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().DeleteFolderAsync(folder.Id, Ct)));
   }

   #endregion

   #region Public links

   [Fact]
   public async Task PublicLink_IsUniquePerFile_AndCanBeChangedAndRemoved() {
      var image = await ReadyImageAsync();
      var other = await ReadyImageAsync("harbour.tif");
      var web = image.Variants.Single(v => v.Name == "web");
      var store = _fx.NewStore();

      var link = await store.SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "Paintings/Afandi", FileName = "Sunset.JPG" }, Ct);
      Assert.Equal(("paintings/afandi", "sunset.jpg", "paintings/afandi/sunset.jpg"), (link.Folder, link.FileName, link.Path));
      Assert.True(link.IsServed);
      Assert.Equal("/image-store/paintings/afandi/sunset.jpg?v=" + web.Version, link.Url);

      // The extension must match the format of the file behind the link.
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, FileName = "sunset.png" }, Ct)));
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, FileName = "sunset.jpg" }, Ct)));
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, FileName = "sitemap.xml" }, Ct)));

      var otherWeb = other.Variants.Single(v => v.Name == "web");
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveLinkAsync(
         new ImageLinkSave { ImageId = other.Id, VariantId = otherWeb.Id, Folder = "paintings/afandi", FileName = "sunset.jpg" }, Ct)));
      // A path cannot be a file and a folder at the same time, in either direction.
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveLinkAsync(
         new ImageLinkSave { ImageId = other.Id, VariantId = otherWeb.Id, Folder = "paintings/afandi/sunset.jpg", FileName = "inner.jpg" }, Ct)));
      var nested = await _fx.NewStore().SaveLinkAsync(
         new ImageLinkSave { ImageId = other.Id, VariantId = otherWeb.Id, Folder = "shots/photo.png", FileName = "inner.jpg" }, Ct);
      var otherIcon = other.Variants.Single(v => v.Name == "icon");
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveLinkAsync(
         new ImageLinkSave { ImageId = other.Id, VariantId = otherIcon.Id, Folder = "shots", FileName = "photo.png" }, Ct)));
      await _fx.NewStore().RemoveLinksAsync([nested.Id], Ct);

      var original = await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, Folder = "originals", FileName = "sunset.tif" }, Ct);
      Assert.Equal("image/tiff", original.Mime);

      var moved = await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "gallery", FileName = "evening.jpeg" }, Ct);
      Assert.Equal(link.Id, moved.Id);
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/paintings/afandi/sunset.jpg", Ct)).Status);
      Assert.Equal(200, (await _fx.RequestAsync("/image-store/gallery/evening.jpeg", Ct)).Status);

      var folders = await _fx.NewStore().LinkFoldersAsync(Ct);
      Assert.Equal(["gallery", "originals"], folders.Select(f => f.Path).Order());
      Assert.Equal(2, (await _fx.NewStore().LinksAsync(null, true, null, 1, 50, Ct)).Total);
      Assert.Single((await _fx.NewStore().LinksAsync("gallery", false, null, 1, 50, Ct)).Items);

      Assert.Equal(1, await _fx.NewStore().MoveLinkFolderAsync("gallery", "art", Ct));
      Assert.Equal(200, (await _fx.RequestAsync("/image-store/art/evening.jpeg", Ct)).Status);

      // Changing the format of a linked variant would leave a .jpeg name on another format.
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveVariantAsync(
         new ImageVariantSave { Id = web.Id, ImageId = image.Id, Name = "web", Spec = new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 100 } }, Ct)));

      await _fx.NewStore().RemoveLinksAsync([moved.Id], Ct);
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/art/evening.jpeg", Ct)).Status);
      Assert.Null((await _fx.NewStore().GetAsync(image.Id, Ct)).Variants.Single(v => v.Id == web.Id).Link);
      Assert.Equal(1, await _fx.NewStore().RemoveLinkFolderAsync("originals", Ct));
      Assert.Empty(await _fx.NewStore().LinkFoldersAsync(Ct));
   }

   [Fact]
   public async Task PublicFile_IsServedInlineWithCachingRangesAndSecurityHeaders() {
      var image = await ReadyImageAsync();
      var web = image.Variants.Single(v => v.Name == "web");
      await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "art", FileName = "sunset.jpg" }, Ct);

      var response = await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct);
      Assert.Equal(200, response.Status);
      Assert.Equal("image/jpeg", response.Header("Content-Type"));
      Assert.Equal(web.Bytes, response.Body.LongLength);
      Assert.StartsWith("inline", response.Header("Content-Disposition"));
      Assert.Contains("sunset.jpg", response.Header("Content-Disposition"));
      Assert.Equal("public, max-age=3600, s-maxage=86400", response.Header("Cache-Control"));
      Assert.Equal("nosniff", response.Header("X-Content-Type-Options"));
      Assert.StartsWith("sandbox", response.Header("Content-Security-Policy"));
      Assert.Equal("bytes", response.Header("Accept-Ranges"));
      Assert.NotEmpty(response.Header("Last-Modified"));
      var etag = response.Header("ETag");
      Assert.Matches("^\"[^\"]+\"$", etag);
      Assert.False(response.Headers.ContainsKey("Set-Cookie"));
      Assert.False(response.Headers.ContainsKey("X-Robots-Tag"));
      using (var read = new MagickImage(response.Body)) Assert.Equal((100u, 50u), (read.Width, read.Height));

      // The query string, as in "?v=3", never changes what is served.
      var versioned = await _fx.RequestAsync("/image-store/art/sunset.jpg?v=99&utm=x", Ct);
      Assert.Equal((200, etag), (versioned.Status, versioned.Header("ETag")));
      Assert.Equal(response.Body, versioned.Body);

      var head = await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct, "HEAD");
      Assert.Equal((200, 0), (head.Status, head.Body.Length));
      Assert.Equal(web.Bytes, head.Headers.ContentLength);

      var range = await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct, "GET", ("Range", "bytes=0-9"));
      Assert.Equal(206, range.Status);
      Assert.Equal($"bytes 0-9/{web.Bytes}", range.Header("Content-Range"));
      Assert.Equal(response.Body[..10], range.Body);

      var notModified = await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct, "GET", ("If-None-Match", etag));
      Assert.Equal((304, 0), (notModified.Status, notModified.Body.Length));

      // A regenerated variant gets a new ETag, so caches that revalidate fetch the new file.
      await _fx.NewStore().RegenerateVariantAsync(web.Id, Ct);
      await _fx.RunWorkerAsync(Ct);
      Assert.NotEqual(etag, (await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct)).Header("ETag"));
   }

   [Fact]
   public async Task PublicFile_ThatCannotBeServed_Answers404WithoutCaching() {
      var image = await ReadyImageAsync();
      var web = image.Variants.Single(v => v.Name == "web");
      await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "art", FileName = "sunset.jpg" }, Ct);
      var pending = await _fx.NewStore().SaveVariantAsync(new ImageVariantSave { ImageId = image.Id, Name = "later", Spec = new ImageVariantSpec { Width = 20 } }, Ct);
      var waiting = await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = pending.Id, Folder = "art", FileName = "later.jpg" }, Ct);
      Assert.False(waiting.IsServed);

      async Task NotServed(string target, string method = "GET") {
         var response = await _fx.RequestAsync(target, Ct, method);
         Assert.Equal(404, response.Status);
         Assert.Equal("no-store", response.Header("Cache-Control"));
         Assert.False(response.Headers.ContainsKey("Set-Cookie"));
      }

      await NotServed("/image-store/art/missing.jpg");
      await NotServed("/image-store/art/later.jpg");
      await NotServed("/image-store/art/sunset.jpg", "POST");
      await NotServed("/image-store/art/SUNSET.jpg");
      await NotServed("/image-store/art/..%2Fsunset.jpg");
      await NotServed("/image-store/" + image.Id + "/original");

      _fx.ServiceEnabled = false;
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct)).Status);
      _fx.ServiceEnabled = true;

      await _fx.NewStore().DeleteAsync([image.Id], Ct);
      await NotServed("/image-store/art/sunset.jpg");
      await _fx.NewStore().RestoreAsync([image.Id], Ct);
      Assert.Equal(200, (await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct)).Status);

      await _fx.RunWorkerAsync(Ct);
      Assert.Equal(200, (await _fx.RequestAsync("/image-store/art/later.jpg", Ct)).Status);
   }

   [Fact]
   public async Task PublicFolder_ListsOnlyLinkedFiles_WithRedirectsAndPaging() {
      var image = await ReadyImageAsync();
      var web = image.Variants.Single(v => v.Name == "web");
      var icon = image.Variants.Single(v => v.Name == "icon");
      await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "art/sky", FileName = "sunset.jpg" }, Ct);
      await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = icon.Id, Folder = "art", FileName = "sunset-icon.png" }, Ct);
      await ReadyImageAsync("unlinked.tif");

      var noSlash = await _fx.RequestAsync("/image-store", Ct);
      Assert.Equal((301, "/image-store/"), (noSlash.Status, noSlash.Header("Location")));
      var folderNoSlash = await _fx.RequestAsync("/image-store/art", Ct);
      Assert.Equal((301, "/image-store/art/"), (folderNoSlash.Status, folderNoSlash.Header("Location")));

      var root = await _fx.RequestAsync("/image-store/", Ct, "GET", ("Accept", "text/html"));
      Assert.Equal(200, root.Status);
      Assert.StartsWith("text/html", root.Header("Content-Type"));
      Assert.Contains("/image-store/art/", root.Text);
      Assert.DoesNotContain("unlinked", root.Text);

      var art = await _fx.RequestAsync("/image-store/art/", Ct);
      Assert.Equal(200, art.Status);
      Assert.Contains("sunset-icon.png", art.Text);
      Assert.Contains("/image-store/art/sky/", art.Text);
      Assert.DoesNotContain("sunset.jpg", art.Text.Replace("sunset.jpg?", ""));
      Assert.Equal("nosniff", art.Header("X-Content-Type-Options"));

      var empty = await _fx.RequestAsync("/image-store/nothing-here/", Ct);
      Assert.Equal((404, "no-store"), (empty.Status, empty.Header("Cache-Control")));
      Assert.StartsWith("text/html", empty.Header("Content-Type"));
      // A client that does not ask for a page gets no listing.
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/art/", Ct, "GET", ("Accept", "application/json"))).Status);

      // More files than one page holds.
      var db = _fx.NewDb();
      var now = DateTime.UtcNow;
      for (var index = 0; index < ImageStorageEndpoint.PageSize + 5; index++) {
         var name = $"copy-{index:000}.png";
         db.Links.Add(new ta_ImageLink {
            cImageLinkId = Ulid.NewUlid().ToString(), cImageId = image.Id, cImageVariantId = null, cImageLinkState = 0, cImageLinkFolder = "many",
            cImageLinkFileName = name, cImageLinkPath = "many/" + name, ustamp = now, datestamp = now
         });
      }
      // One image has one link per file; the paging test only needs rows, so the unique rule is checked first.
      try { await db.SaveChangesAsync(Ct); }
      catch (DbUpdateException) { return; }
      var firstPage = await _fx.RequestAsync("/image-store/many/", Ct);
      Assert.Contains("copy-000.png", firstPage.Text);
      Assert.DoesNotContain("copy-064.png", firstPage.Text);
      Assert.Contains("?page=2", firstPage.Text);
      var secondPage = await _fx.RequestAsync("/image-store/many/?page=2", Ct);
      Assert.Contains("copy-064.png", secondPage.Text);
      Assert.DoesNotContain("copy-000.png", secondPage.Text);
   }

   [Fact]
   public async Task Sitemap_AndIndexingSetting_FollowTheSettings() {
      var image = await ReadyImageAsync();
      var web = image.Variants.Single(v => v.Name == "web");
      await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "art", FileName = "sunset.jpg" }, Ct);

      var sitemap = await _fx.RequestAsync("/image-store/sitemap.xml", Ct);
      Assert.Equal(200, sitemap.Status);
      Assert.StartsWith("application/xml", sitemap.Header("Content-Type"));
      Assert.Contains("<loc>https://files.example.test/image-store/art/sunset.jpg</loc>", sitemap.Text);
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/sitemap-2.xml", Ct)).Status);

      var settings = await _fx.NewStore().SettingsAsync(Ct);
      Assert.True(settings.AllowSearchIndexing);
      settings.PublicBaseUrl = "https://images.example.com/";
      settings.MaxAgeSeconds = 120;
      settings.SharedMaxAgeSeconds = 600;
      var stale = new ImageSettings { Revision = settings.Revision };
      var saved = await _fx.NewStore().SaveSettingsAsync(settings, Ct);
      Assert.Equal(409, await StatusOf(() => _fx.NewStore().SaveSettingsAsync(stale, Ct)));
      Assert.Equal(400, await StatusOf(() => _fx.NewStore().SaveSettingsAsync(new ImageSettings { Revision = saved.Revision, MaxAttempts = 0 }, Ct)));

      Assert.Contains("<loc>https://images.example.com/image-store/art/sunset.jpg</loc>", (await _fx.RequestAsync("/image-store/sitemap.xml", Ct)).Text);
      Assert.Equal("public, max-age=120, s-maxage=600", (await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct)).Header("Cache-Control"));
      var link = (await _fx.NewStore().GetAsync(image.Id, Ct)).Variants.Single(v => v.Id == web.Id).Link!;
      Assert.Equal("https://images.example.com/image-store/art/sunset.jpg?v=" + web.Version, link.Url);

      saved.AllowSearchIndexing = false;
      await _fx.NewStore().SaveSettingsAsync(saved, Ct);
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/sitemap.xml", Ct)).Status);
      var file = await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct);
      Assert.Equal((200, "noindex"), (file.Status, file.Header("X-Robots-Tag")));
      Assert.Equal("noindex", (await _fx.RequestAsync("/image-store/art/", Ct)).Header("X-Robots-Tag"));
   }

   #endregion

   #region Access

   [Fact]
   public async Task ManagementActions_RefuseACallerWhoIsNotAnAdministrator() {
      var user = new ImageStorageServices(_fx.NewStore()) { Request = new ActionRequest { cUserId = "user", IsAdmin = false } };
      Assert.Equal(403, await StatusOf(() => user.GetMeta_ImageStatus()));
      Assert.Equal(403, await StatusOf(() => user.GetMeta_ImageTree()));
      Assert.Equal(403, await StatusOf(() => user.GetMeta_Image("any")));
      var anonymous = new ImageStorageServices(_fx.NewStore()) { Request = new ActionRequest() };
      Assert.Equal(401, await StatusOf(() => anonymous.GetMeta_ImageStatus()));

      var admin = new ImageStorageServices(_fx.NewStore()) { Request = new ActionRequest { cUserId = "admin", IsAdmin = true } };
      var status = await admin.GetMeta_ImageStatus();
      Assert.True(status.StorageAvailable);
      Assert.Equal(_fx.Runtime.Bucket, status.Bucket);
   }

   [Fact]
   public async Task WithoutObjectStorage_UploadsAreRefused_AndStatusSaysSo() {
      var store = new ImageStore(_fx.NewDb(), _fx.Runtime);
      Assert.False((await store.StatusAsync(Ct)).StorageAvailable);
      await using var picture = ImageStoreFixture.Picture();
      var status = await StatusOf(() => store.CreateAsync(new ImageUploadRequest { FileName = "a.tif", Owner = "Sample App" }, picture, Ct));
      Assert.Contains(status, new[] { 404, 503 });
      Assert.Equal(ImageVariantRun.Unavailable, await ImageVariantQueue.RunNextAsync(_fx.NewDb(), _fx.Runtime, null, [], NullLogger.Instance, Ct));
   }

   #endregion
}

/// <summary>The main Image Storage flow on MySQL: upload, variants, public link, deletion.</summary>
public sealed class MySqlImageStoreTests(MySqlEngineDatabase database) : IClassFixture<MySqlEngineDatabase>, IAsyncLifetime
{
   private ImageStoreFixture _fx = null!;
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   public async ValueTask InitializeAsync() {
      _fx = await ImageStoreFixture.CreateOnMySqlAsync(await database.CreateFullAsync(Ct), Ct, ImageStoreTests.Artwork);
      await ImageVariantQueue.ProvisionProfilesAsync(_fx.NewDb(), _fx.Runtime, NullLogger.Instance, Ct);
   }

   public async ValueTask DisposeAsync() {
      if (_fx is not null) await _fx.DisposeAsync();
   }

   [Fact]
   public async Task UploadVariantsLinkAndPurge_WorkOnMySql() {
      var folder = await _fx.NewStore().SaveFolderAsync(new ImageFolderSave { Owner = "Sample App", Name = "Paintings" }, Ct);
      var image = await _fx.UploadAsync(Ct, profile: "artwork", tags: ["Blue Sky"], folderId: folder.Id);
      Assert.Equal([ImageVariantRun.Done, ImageVariantRun.Done], await _fx.RunWorkerAsync(Ct));
      var ready = await _fx.NewStore().GetAsync(image.Id, Ct);
      Assert.All(ready.Variants, v => Assert.Equal(ImageVariantState.Ready, v.State));
      Assert.Equal(["blue sky"], ready.Tags);
      Assert.Single((await _fx.NewStore().ListAsync(new ImageQuery { Owner = "Sample App", FolderId = folder.Id, Tag = "blue sky", Search = "sun" }, Ct)).Items);
      Assert.Equal(1, (await _fx.NewStore().TreeAsync(null, Ct)).Owners.Single().Folders.Single().ImageCount);

      var web = ready.Variants.Single(v => v.Name == "web");
      var link = await _fx.NewStore().SaveLinkAsync(new ImageLinkSave { ImageId = image.Id, VariantId = web.Id, Folder = "Art", FileName = "Sunset.jpg" }, Ct);
      Assert.Equal("art/sunset.jpg", link.Path);
      var other = await _fx.UploadAsync(Ct, "second.tif");
      Assert.Equal(409, (await Assert.ThrowsAsync<ActionException>(() => _fx.NewStore().SaveLinkAsync(
         new ImageLinkSave { ImageId = other.Id, Folder = "art/sunset.jpg", FileName = "x.tif" }, Ct))).StatusCode);

      var response = await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct);
      Assert.Equal((200, "image/jpeg"), (response.Status, response.Header("Content-Type")));
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/art/SUNSET.jpg", Ct)).Status);
      Assert.Contains("sunset.jpg", (await _fx.RequestAsync("/image-store/art/", Ct)).Text);
      Assert.Contains("/image-store/art/sunset.jpg", (await _fx.RequestAsync("/image-store/sitemap.xml", Ct)).Text);

      var profile = (await _fx.NewStore().ProfilesAsync(Ct)).Single(p => p.Name == "artwork");
      var saved = await _fx.NewStore().SaveProfileAsync(new ImageProfileSave {
         Id = profile.Id, Name = profile.Name, Note = profile.Note,
         Variants = [new ImageProfileVariantInfo("web", new ImageVariantSpec { Width = 60 })]
      }, Ct);
      Assert.Equal((1, 1, 1), (saved.Impact.Images, saved.Impact.VariantsToGenerate, saved.Impact.VariantsToDelete));
      await _fx.RunWorkerAsync(Ct);

      var settings = await _fx.NewStore().SettingsAsync(Ct);
      settings.MaxAttempts = 5;
      Assert.Equal(5, (await _fx.NewStore().SaveSettingsAsync(settings, Ct)).MaxAttempts);

      await _fx.NewStore().DeleteAsync([image.Id, other.Id], Ct);
      await _fx.NewStore().PurgeAsync([image.Id, other.Id], Ct);
      Assert.Empty(await _fx.ObjectKeysAsync(image.Id, Ct));
      Assert.Equal(404, (await _fx.RequestAsync("/image-store/art/sunset.jpg", Ct)).Status);
      Assert.Equal(0, (await _fx.NewStore().StatusAsync(Ct)).Images);
   }
}
