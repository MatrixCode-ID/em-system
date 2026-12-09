using Em.Api.Core;
using Em.Shared;
using Em.Api.Core.ImageStorage;
using Em.Api.Core.Models;
using Em.Api.Core.ObjectStorage;
using Microsoft.Extensions.DependencyInjection;

namespace Em.Api.Shared;

public partial class EmAppBuilder
{
   private bool _imageStorageAdded;
   private bool _imageStoreSkinRegistered;
   private readonly List<ImageProfileDeclaration> _imageProfiles = [];

   /// <summary>
   /// Turns on Image Storage: the <see cref="IImageStore"/> service for modules, the administrator actions of
   /// <see cref="IImageStorageServices"/>, the background worker that generates variants, and the public
   /// <c>/image-store</c> path for files that have a public link. Every file is kept in one managed bucket
   /// (<see cref="ImageStorageOptions.BucketName"/>).
   /// </summary>
   /// <remarks>
   /// Requires <c>tables/130-image.sql</c>, <c>views/vi_Image.sql</c> and <c>views/vi_ImageVariant.sql</c> on the
   /// core database (SQL Server or MySQL); startup fails without them. Files need object storage: without
   /// <see cref="AddObjectStorage()"/> the feature starts, but storing and reading images answers 503. Assumes one
   /// API instance per database. Guide: <c>doc/engine/engine-image-storage.md</c>.
   /// </remarks>
   /// <param name="configure">Sets the host options.</param>
   /// <exception cref="InvalidOperationException">The method was already called.</exception>
   /// <exception cref="ArgumentException">The bucket name is invalid.</exception>
   public void AddImageStorage(Action<ImageStorageOptions>? configure = null) {
      if (_imageStorageAdded) throw new InvalidOperationException("AddImageStorage may only be called once.");
      var options = new ImageStorageOptions();
      configure?.Invoke(options);
      options.BucketName = (options.BucketName ?? "").Trim();
      if (options.BucketName.Length == 0) options.BucketName = ImageStorageOptions.DefaultBucketName;
      _imageStorageAdded = true;
      AddManagedBucket(options.BucketName, "Image Storage",
         "Originals and generated variants of Image Storage. Filled by the engine's Image Storage feature; manage the images in Image Storage " +
         "Manager, not here. Volumes, replicas and quotas of this bucket decide where every image is kept and how many can be stored.",
         bucket => {
            bucket.Access = StoreAccess.Private;
            bucket.KeepVersions = 0;
         });
      AddDbContext<ImageStorageDbContext>();
      Services.AddSingleton(options);
      Services.AddSingleton(_ => new ImageStorageRuntime { Options = options, DeclaredProfiles = [.. _imageProfiles], ApplicationName = ApplicationName });
      Services.AddScoped<IImageStore, ImageStore>();
      AddService<IImageStorageServices, ImageStorageServices>();
      // Declares the feature to clients; the actions themselves require an administrator.
      AddClaims(ClaimAction.Create<ImageStorageServices>(IImageStorageServices.ManagerClaim));
      Services.AddHostedService<ImageVariantWorker>();
      // The prefix is reserved for the engine, so it is added directly instead of through AddPublicEndpoint.
      PublicEndpoints.Add((ImageStorageEndpoint.PublicRequestPath, ImageStorageEndpoint.HandleAsync));
   }

   /// <summary>
   /// Declares an image profile: a named set of variants made for every image stored with that profile. The
   /// declaration is the <b>starting value</b>: the profile is created at startup when no profile of that name
   /// exists, and is never changed afterwards, so what an administrator edits in Image Storage Manager stays.
   /// </summary>
   /// <remarks>
   /// May be called before or after <see cref="AddImageStorage"/>; ignored when Image Storage is not turned on.
   /// </remarks>
   /// <param name="name">Profile name: 1 to 100 lowercase letters, digits and hyphens.</param>
   /// <param name="description">Written for administrators (at most 500 characters): which module uses the profile and for what.</param>
   /// <param name="configure">Adds the variants; at least one.</param>
   /// <exception cref="ArgumentException">The name, the description or a variant is invalid.</exception>
   /// <exception cref="InvalidOperationException">The profile name is already declared.</exception>
   public void AddImageProfile(string name, string description, Action<ImageProfileBuilder> configure) {
      ArgumentNullException.ThrowIfNull(configure);
      if (ImageNames.ValidateProfileName(name) is { } error) throw new ArgumentException(error, nameof(name));
      description = (description ?? "").Trim();
      if (description.Length > 500) throw new ArgumentException("The profile description has at most 500 characters.", nameof(description));
      if (_imageProfiles.Any(x => x.Name == name)) throw new InvalidOperationException($"The image profile '{name}' is already declared.");
      var builder = new ImageProfileBuilder();
      configure(builder);
      if (builder.Variants.Count == 0) throw new ArgumentException("An image profile needs at least one variant.", nameof(configure));
      _imageProfiles.Add(new ImageProfileDeclaration(name, description, [.. builder.Variants]));
   }

   /// <summary>Replaces the built-in explorer pages below <c>/image-store</c> with the host's own.</summary>
   /// <typeparam name="TSkin">Skin type; created once as a singleton.</typeparam>
   /// <exception cref="InvalidOperationException">A skin is already registered.</exception>
   public void UseImageStoreSkin<TSkin>() where TSkin : class, IEmImageStoreSkin {
      if (_imageStoreSkinRegistered) throw new InvalidOperationException("The image store skin is already registered.");
      Services.AddSingleton<IEmImageStoreSkin, TSkin>();
      _imageStoreSkinRegistered = true;
   }
}
