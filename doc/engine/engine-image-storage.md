# Image Storage

Image Storage keeps pictures for the whole installation: the original file exactly as it was uploaded, and
**variants** generated from it (another size, format, crop or rotation). Modules store and read images through
one service, administrators manage them in **Image Storage Manager**, and a variant or original can be published
under a readable public address below `/image-store`.

- The original is never changed. Every size, format or crop is a variant made from it by a background worker.
- Files live in one managed bucket of [Object Storage](engine-object-storage.md), so volumes, replicas and quotas
  are decided there.
- Accepted originals: TIFF, JPEG, PNG, WebP, BMP, GIF, HEIC/HEIF, PSD and SVG. The format is detected from the file
  content, not from the file name.
- Variants are written as JPEG, PNG or WebP.

## Concepts

| Term | Meaning |
| --- | --- |
| Image | One record with a name, alternative text, focus point, owner, optional folder and tags |
| Original | The uploaded file, stored unchanged |
| Variant | A file generated from the original by a specification; named per image (`web`, `icon`, …) |
| Profile | A named set of variants applied to every image stored with it |
| Owner | The application or module an image belongs to; a module only works with its own owner |
| Folder, tag | Organisation inside the manager; they do not affect public addresses |
| Public link | A chosen public address for one variant or original |

## Enabling it in a host

```csharp
builder.AddObjectStorage();          // required for storing and reading files
builder.AddImageStorage();           // or: builder.AddImageStorage(o => o.BucketName = "my-images");
```

| Requirement | Detail |
| --- | --- |
| SQL scripts | `doc/sqlscript/mssql/tables/130-image.sql`, then `views/vi_Image.sql` and `views/vi_ImageVariant.sql`. MySQL versions have the same names under `doc/sqlscript/mysql/`. Startup fails without them. |
| Object Storage | `AddObjectStorage()` and its schema. Without it the feature starts, but storing and reading images answers 503. |
| Native library | Image decoding uses Magick.NET (`Magick.NET-Q8-AnyCPU`), which ships native binaries for Windows, Linux (glibc and musl) and macOS inside the package. Its license notice is in `licenses/Magick.NET-NOTICE.txt`. |
| Instances | One API instance per database, like Object Storage. |

`ImageStorageOptions.BucketName` (default `image-storage`) names the managed bucket. Choose it before the first
image is stored: files are not moved when the name changes. The bucket is private, keeps no old versions and is
read-only in Object Storage Manager; manage images in Image Storage Manager.

The sample host `Em.Api` turns the feature on by default. Turn it off with `"modules": { "imageStorage": false }`
in `emapi-config.json` or `EM_MODULE_IMAGESTORAGE=false`.

The public path follows the Object Storage service switch: while that service is off, `/image-store` answers 404.

## Profiles

A profile is a named set of variants made for every image stored with that profile. A module declares the
profiles it needs; the declaration is only the starting value:

```csharp
builder.AddImageProfile("product-photo", "Product photos of the Catalogue module: a web size and a square icon.", p => p
   .Variant("web",  v => { v.Format = ImageOutputFormat.Jpeg; v.Width = 1600; v.Fit = ImageFit.Inside; })
   .Variant("icon", v => { v.Format = ImageOutputFormat.Png;  v.Width = 128; v.Height = 128; v.Fit = ImageFit.Cover; }));
```

- The profile is created at startup when no profile of that name exists. It is never changed afterwards, so what an
  administrator edits in Image Storage Manager stays.
- Names: profile 1–100, variant 1–50 lowercase letters, digits and hyphens.
- Saving a changed profile marks the affected variants of existing images for regeneration. A variant an
  administrator edited by hand on one image becomes a manual variant and no longer follows the profile.

`ImageVariantSpec`:

| Property | Default | Meaning |
| --- | --- | --- |
| `Format` | `Jpeg` | `Jpeg`, `Png` or `WebP` |
| `Quality` | 85 | Quality for lossy formats |
| `Width`, `Height` | none | Target box in pixels; empty keeps the original size |
| `Fit` | `Inside` | `Inside` fits within the box, `Cover` fills it and crops around the image focus point, `Exact` stretches to it |
| `Crop` | none | Region of the original taken before resizing |
| `Rotate`, `FlipHorizontal`, `FlipVertical` | 0 / off | Orientation changes |
| `StripMetadata` | on | Removes EXIF and other metadata from the result |

## Using it from a module (server)

Get `IImageStore` (`Em.Api.Core.ImageStorage`) from the service scope. The service does **not** check claims: the calling action
decides who may do what, and passes its own `Owner` so a module only sees its own images.

```csharp
private IImageStore Images => GetService<IImageStore>()
   ?? throw new ActionException("Image Storage is not turned on in this application.", 404);

[PostAction(claim: "Edit Photos")]
public Task<ImageInfo> PostGetMeta_PhotoUpload(ImageUploadRequest request, Stream content) {
   request.Owner = "Catalogue";             // never trust the owner sent by the client
   request.Profile = "product-photo";
   return Images.CreateAsync(request, content, AbortToken);
}

[GetAction(claim: "View Photos")]
public async Task<Stream> GetMeta_PhotoDownload(string imageId, string? variant, bool asPng) {
   var image = await Images.FindAsync(imageId, AbortToken);
   // An image of another owner answers like a missing one, so ids cannot be probed.
   if (image is not { Owner: "Catalogue" }) throw new ActionException("The image was not found.", 404);
   return (await Images.OpenAsync(imageId, variant, asPng, AbortToken)).Content;
}
```

| Group | Members |
| --- | --- |
| Images | `CreateAsync`, `FindAsync`, `GetAsync`, `ListAsync(ImageQuery)`, `SaveAsync`, `MoveAsync`, `TagAsync`, `DeleteAsync`, `RestoreAsync`, `PurgeAsync` |
| Content | `OpenAsync(imageId, variant, asPng)`, `OpenThumbnailAsync` |
| Folders and tags | `TreeAsync`, `SaveFolderAsync`, `DeleteFolderAsync`, `TagsAsync` |
| Variants | `SaveVariantAsync`, `RegenerateVariantAsync`, `DeleteVariantAsync` |
| Public links | `SaveLinkAsync`, `RemoveLinksAsync`, `LinkFoldersAsync`, `LinksAsync`, `MoveLinkFolderAsync`, `RemoveLinkFolderAsync` |
| Profiles and settings | `ProfilesAsync`, `ProfileImpactAsync`, `SaveProfileAsync`, `DeleteProfileAsync`, `SettingsAsync`, `SaveSettingsAsync`, `StatusAsync` |

Behaviour worth knowing:

- `asPng: true` converts an original that a client cannot draw (TIFF, PSD, HEIC, SVG, …) to PNG for display.
- A variant is `Pending` → `Processing` → `Ready` or `Failed`. A variant whose specification changed is `Outdated`
  and keeps serving its previous result until the new one is ready.
- `DeleteAsync` moves images to Deleted (their public links stop being served); `RestoreAsync` brings them back;
  `PurgeAsync` removes the records and files for good.
- Batch calls accept at most 500 ids. Tags are stored in lowercase.
- Names are unique per owner and folder; conflicts answer 409. Changing the output format of a variant that has a
  public link answers 409, because the address ends with the file extension.
- An upload that is not an accepted image answers 415. An SVG with scripts, external references or a document type
  declaration is stored with a warning shown in the manager.

Audit kinds written by the engine: `image.created`, `image.deleted`, `image.restored`, `image.purged` and
`image.link.changed`.

## Public links

A public link gives one variant (or the original) an address chosen by the administrator:
`/image-store/<folder>/<file name>`. Paths are stored in lowercase and the extension follows the file format.

- Files are served without any identity: `Content-Type` of the file, `Content-Disposition: inline`,
  `Cache-Control: public, max-age=…, s-maxage=…`, `ETag`, `Last-Modified`, `X-Content-Type-Options: nosniff`, a
  sandboxing `Content-Security-Policy`, range requests and `304` for conditional requests. No cookie is set.
- The address returned to the manager carries `?v=<version>`, so a regenerated file gets a new address for caches.
- A folder address shows an explorer page with the files it contains; `/image-store/sitemap.xml` lists every
  public file. A folder address without the trailing slash redirects.
- Anything that is not a served public link answers a plain `404` with `Cache-Control: no-store`. Storage keys are
  never reachable.
- `builder.UseImageStoreSkin<TSkin>()` replaces the built-in explorer pages (`IEmImageStoreSkin`).

## Settings

Stored in the meta table under `Em.ImageStorage.Settings`; when the key is missing the defaults below apply, so a
new database needs no seed.

| Setting | Default | Meaning |
| --- | --- | --- |
| `MemoryLimitMb` | 1024 | Memory the image library may use for one picture |
| `AreaLimitMegapixels` | 256 | Largest picture area that is decoded |
| `DiskLimitMb` | 8192 | Temporary disk space for very large pictures |
| `MaxAttempts` | 3 | Tries before a variant is marked Failed |
| `MaxAgeSeconds` | 3600 | Browser cache time of public files |
| `SharedMaxAgeSeconds` | 86400 | Shared (CDN, proxy) cache time of public files |
| `PublicBaseUrl` | empty | Address used in public URLs, for example a CDN that uses this server as its origin; empty uses the address of this server |
| `AllowSearchIndexing` | on | Off adds `X-Robots-Tag: noindex` to public responses |

Settings are saved with a revision check; a stale save answers 409.

## Access

| Who | What |
| --- | --- |
| Administrators | Every action of `IImageStorageServices`. The actions require an administrator. |
| Claim `Image Storage Manager Access` | Declares the feature to clients, so the menu entry is hidden when the server does not have the feature. It grants nothing by itself. |
| Modules | Their own actions with their own claims, calling `IImageStore` in process. |
| Everyone | Files and folder pages below `/image-store` that have a public link. |

## Client (WPF and MAUI)

`IImageClient` (`Em.Ui.Core.Images`) is what the controls talk to. `AdminImageClient.Default` calls the
administrator actions; a module writes its own client over its own actions and sets `Owner` and the `Can…` flags
(`CanUpload`, `CanEdit`, `CanEditVariants`, `CanEditLinks`, `CanDelete`) to what its users may do.

`ImageLoader` downloads and caches image bytes per client, image, variant and version.

### `ImageView`

WPF (namespace `Em.Ui.Wpf.Controls`, package `EmSys.Ui.Wpf.Core`) and MAUI (namespace `Em.Ui.Maui.Controls`,
package `EmSys.Ui.Maui.Core`) have a control with the
same name and properties:

| Property | Meaning |
| --- | --- |
| `ImageId` | Image to show |
| `Variant` | Variant name; empty shows the original (converted to PNG when needed) |
| `Client` | `IImageClient`; empty uses the administrator client |
| `IsThumbnail` | Shows the small thumbnail instead |
| `Version` | Change it to reload after the image changed |
| `Stretch` | How the picture fills the control |
| `State` | Load state: `Empty`, `Ready`, `Pending` or `Failed` |

A variant that is still being generated shows a placeholder and is tried again automatically.

```xml
<controls:ImageView ImageId="{Binding PhotoId}" Variant="web" Client="{Binding Images}" />
```

### Image picker (WPF)

```csharp
var imageId = await ImagePicker.PickAsync(owner, client, new ImagePickerOptions { Tag = "banner", UploadProfile = "product-photo" });
```

`ImagePickerOptions`: `Title`, `Owner`, `Tag`, `AllowUpload` and `UploadProfile`. The result is the chosen image
id, or `null` when the dialog was cancelled.

### Image Storage Manager and Image Editor (WPF)

- **Image Storage Manager** (`EmApp.ImageStorageNavigationName`, `admin.imagestorage`): folders, tags, the image
  list with upload, move, tag, delete, restore and purge; public links by folder; profiles; settings.
- **Image Editor** (`EmApp.ImageEditorNavigationName`, `admin.imagestorage.image`): one image with its details,
  focus point, variants (specification, crop drawn on the preview, regenerate) and public links. It has no claim of
  its own: what it allows comes from the `IImageClient` it is opened with.

```csharp
await entry.NavigateTo(EmApp.ImageEditorNavigationName, ImageNavigationPayload.Open(imageId, client, name));
```

MAUI has the `ImageView` control only; there is no manager screen.

## Sample

The Em.Test module shows the module path end to end: claim `Use Test Images`, owner `Em Test`, profile
`emtest-artwork` (`web`, `icon`), actions `…_TestImage…` over `IImageStore`, and the **Test Images** screen that
uploads, shows and deletes pictures through its own `IImageClient`. See [Em.Test test module](engine-test-module.md).

## Limits

- SQL Server and MySQL. One API instance per database.
- A multi-frame file (animated GIF, multi-page TIFF, layered PSD): only the first frame or the flattened composite
  is used for variants.
- There is no automatic purge of deleted images; purge them in the manager.
- Image Storage has no size or count limit of its own; quotas and the largest object come from the policy of its
  bucket in Object Storage.

## Maintainer notes

- Tests: `ImageNamesTests` (`Em.Libs.Tests`), `ImageProcessingTests` (`Em.Api.Core.Tests`), `ImageStoreTests` and
  `MySqlImageStoreTests` (`Em.Api.Core.IntegrationTests`; the MySQL class needs `EM_TEST_MYSQL`), `ImageLoaderTests`
  (`Em.Ui.Core.Tests`) and `ImageStorageTests` (`Em.Ui.Wpf.Core.Tests`).
- Live HTTP smoke: `..\.artefacts\em-system\scripts\image-storage-smoke` starts the Debug build of `Em.Api` against
  a local SQL Server database with the complete engine schema and checks upload, variants, downloads, the public
  path, the module path, delete, restore and purge.
- The screens have not been checked visually yet.
