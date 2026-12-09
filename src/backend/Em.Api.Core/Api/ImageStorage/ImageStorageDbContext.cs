using Em.Api.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.ImageStorage;

/// <summary>Database context of the Image Storage tables (<c>tables/130-image.sql</c>) and views.</summary>
public sealed class ImageStorageDbContext(DbContextOptions<ImageStorageDbContext> options) : EmDbContext(options)
{
   /// <summary>Profiles.</summary>
   public DbSet<ta_ImageProfile> Profiles => Set<ta_ImageProfile>();

   /// <summary>Variants of each profile.</summary>
   public DbSet<ta_ImageProfileVariant> ProfileVariants => Set<ta_ImageProfileVariant>();

   /// <summary>Management folders.</summary>
   public DbSet<ta_ImageFolder> Folders => Set<ta_ImageFolder>();

   /// <summary>Images.</summary>
   public DbSet<ta_Image> Images => Set<ta_Image>();

   /// <summary>Variants.</summary>
   public DbSet<ta_ImageVariant> Variants => Set<ta_ImageVariant>();

   /// <summary>Tags.</summary>
   public DbSet<ta_ImageTag> Tags => Set<ta_ImageTag>();

   /// <summary>Tags attached to images.</summary>
   public DbSet<ta_ImageTagLink> TagLinks => Set<ta_ImageTagLink>();

   /// <summary>Public links.</summary>
   public DbSet<ta_ImageLink> Links => Set<ta_ImageLink>();

   /// <summary>Images with display values and counters.</summary>
   public DbSet<vi_Image> ImageViews => Set<vi_Image>();

   /// <summary>Variants with values of their image.</summary>
   public DbSet<vi_ImageVariant> VariantViews => Set<vi_ImageVariant>();

   /// <summary>Server metadata (the settings document).</summary>
   public DbSet<ta_Meta> Meta => Set<ta_Meta>();

   /// <summary>Configures keys and column types to match the SQL schema.</summary>
   protected override void OnModelCreating(ModelBuilder b) {
      base.OnModelCreating(b);
      foreach (var type in new[] { typeof(ta_ImageProfile), typeof(ta_ImageProfileVariant), typeof(ta_ImageFolder), typeof(ta_Image),
                  typeof(ta_ImageVariant), typeof(ta_ImageTag), typeof(ta_ImageTagLink), typeof(ta_ImageLink), typeof(vi_Image), typeof(vi_ImageVariant) }) {
         foreach (var property in type.GetProperties().Where(p => p.PropertyType == typeof(string) && p.Name.EndsWith("Id")))
            b.Entity(type).Property(property.Name).IsUnicode(false).HasMaxLength(26).IsFixedLength();
      }

      b.Entity<ta_ImageProfile>(e => e.Property(p => p.cImageProfileName).IsUnicode(false).HasMaxLength(100));
      b.Entity<ta_ImageProfileVariant>(e => e.Property(p => p.cImageProfileVariantName).IsUnicode(false).HasMaxLength(50));
      foreach (var type in new[] { typeof(ta_Image), typeof(vi_Image) })
         b.Entity(type).Property(nameof(ta_Image.cImageMime)).IsUnicode(false).HasMaxLength(100);
      foreach (var type in new[] { typeof(ta_ImageVariant), typeof(vi_ImageVariant) }) {
         b.Entity(type).Property(nameof(ta_ImageVariant.cImageVariantName)).IsUnicode(false).HasMaxLength(50);
         b.Entity(type).Property(nameof(ta_ImageVariant.cImageVariantMime)).IsUnicode(false).HasMaxLength(100);
      }
      b.Entity<vi_ImageVariant>(e => e.Property(p => p.cvImageLinkPath).IsUnicode(false).HasMaxLength(400));
      b.Entity<ta_ImageTagLink>(e => e.HasKey(p => new { p.cImageId, p.cImageTagId }));
      b.Entity<ta_ImageLink>(e => {
         e.Property(p => p.cImageLinkFolder).IsUnicode(false).HasMaxLength(400);
         e.Property(p => p.cImageLinkFileName).IsUnicode(false).HasMaxLength(100);
         e.Property(p => p.cImageLinkPath).IsUnicode(false).HasMaxLength(400);
      });
   }
}
