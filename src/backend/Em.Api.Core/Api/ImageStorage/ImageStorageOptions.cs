using Em.Api.Core.Models;

namespace Em.Api.Core.ImageStorage;

/// <summary>Host options of Image Storage.</summary>
public sealed class ImageStorageOptions
{
   /// <summary>Bucket name used when the host does not choose one.</summary>
   public const string DefaultBucketName = "image-storage";

   /// <summary>
   /// Name of the managed bucket that holds every original and variant (3–63 lowercase letters, digits, <c>-</c>
   /// and <c>.</c>). Choose it before the first image is stored: files are not moved when the name changes.
   /// </summary>
   public string BucketName { get; set; } = DefaultBucketName;
}

/// <summary>Collects the variants of a profile declared in application code.</summary>
public sealed class ImageProfileBuilder
{
   internal List<ImageProfileVariantInfo> Variants { get; } = [];

   /// <summary>Adds a variant to the profile.</summary>
   /// <param name="name">Variant name: 1 to 50 lowercase letters, digits and hyphens.</param>
   /// <param name="configure">Sets the specification; the default is a JPEG of the original size at quality 85.</param>
   /// <exception cref="ArgumentException">The name or the specification is invalid, or the name is used twice.</exception>
   public ImageProfileBuilder Variant(string name, Action<ImageVariantSpec>? configure = null) {
      if (ImageNames.ValidateVariantName(name) is { } nameError) throw new ArgumentException(nameError, nameof(name));
      if (Variants.Any(v => v.Name == name)) throw new ArgumentException($"The variant '{name}' is declared twice.", nameof(name));
      var spec = new ImageVariantSpec();
      configure?.Invoke(spec);
      if (spec.Validate() is { } specError) throw new ArgumentException($"Variant '{name}': {specError}", nameof(configure));
      Variants.Add(new ImageProfileVariantInfo(name, spec));
      return this;
   }
}

/// <summary>A profile declared in application code; it becomes the starting value of the stored profile.</summary>
internal sealed record ImageProfileDeclaration(string Name, string Description, ImageProfileVariantInfo[] Variants);

/// <summary>Process-wide state of Image Storage: host options, declared profiles and the signal that wakes the variant worker.</summary>
internal sealed class ImageStorageRuntime
{
   private readonly SemaphoreSlim _signal = new(0, 1);
   private ImageSettings? _settings;
   private long _settingsReadAt;
   private int _linkGeneration;

   /// <summary>Host options.</summary>
   public ImageStorageOptions Options { get; init; } = new();

   /// <summary>Profiles declared with <c>AddImageProfile</c>.</summary>
   public List<ImageProfileDeclaration> DeclaredProfiles { get; init; } = [];

   /// <summary>Host application name, shown on the public explorer pages.</summary>
   public string ApplicationName { get; init; } = "API";

   /// <summary>Bucket that holds the files.</summary>
   public string Bucket => Options.BucketName;

   /// <summary>Changes whenever a public link, or the file behind one, changes; cached listings compare it.</summary>
   public int LinkGeneration => Volatile.Read(ref _linkGeneration);

   /// <summary>Wakes the variant worker.</summary>
   public void Signal() {
      try { _signal.Release(); }
      catch (SemaphoreFullException) { /* already signalled */ }
   }

   /// <summary>Waits for a signal or for <paramref name="timeout"/>.</summary>
   public Task<bool> WaitSignalAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);

   /// <summary>Marks the public links as changed.</summary>
   public void LinksChanged() => Interlocked.Increment(ref _linkGeneration);

   /// <summary>Settings read less than 15 seconds ago, or <c>null</c>.</summary>
   public ImageSettings? CachedSettings =>
      _settings is { } value && Environment.TickCount64 - Volatile.Read(ref _settingsReadAt) < 15000 ? value : null;

   /// <summary>Remembers the settings just read or saved.</summary>
   public void CacheSettings(ImageSettings settings) {
      Volatile.Write(ref _settingsReadAt, Environment.TickCount64);
      _settings = settings;
      LinksChanged();
   }
}
