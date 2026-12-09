using Em.Api.Core.Models;

namespace Em.Libs.Tests;

/// <summary>Variant specifications and the naming rules of Image Storage: variant names, public folders and file names.</summary>
public sealed class ImageNamesTests
{
   [Fact]
   public void Spec_DefaultIsValid_AndSurvivesJson() {
      var spec = new ImageVariantSpec { Format = ImageOutputFormat.WebP, Width = 800, Fit = ImageFit.Inside, Rotate = 90, FlipHorizontal = true,
         Crop = new ImageCrop { X = 0.1, Y = 0.2, Width = 0.5, Height = 0.6 } };
      Assert.Null(new ImageVariantSpec().Validate());
      Assert.Null(spec.Validate());
      var copy = ImageVariantSpec.FromJson(spec.ToJson());
      Assert.Equal(spec.ToJson(), copy.ToJson());
      Assert.Equal(0.5, copy.Crop!.Width);
      Assert.Equal(ImageOutputFormat.WebP, copy.Format);
   }

   [Fact]
   public void Spec_FromJson_FallsBackToDefaultOnGarbage() {
      Assert.Equal(new ImageVariantSpec().ToJson(), ImageVariantSpec.FromJson("{ not json").ToJson());
      Assert.Equal(new ImageVariantSpec().ToJson(), ImageVariantSpec.FromJson(null).ToJson());
   }

   [Theory]
   [InlineData(0, 100, "quality")]
   [InlineData(101, 100, "quality")]
   [InlineData(85, 0, "width")]
   [InlineData(85, 32001, "width")]
   public void Spec_RejectsOutOfRangeNumbers(int quality, int width, string word) {
      var error = new ImageVariantSpec { Quality = quality, Width = width }.Validate();
      Assert.NotNull(error);
      Assert.Contains(word, error);
   }

   [Fact]
   public void Spec_CoverAndExactNeedBothSides() {
      Assert.NotNull(new ImageVariantSpec { Fit = ImageFit.Cover, Width = 100 }.Validate());
      Assert.NotNull(new ImageVariantSpec { Fit = ImageFit.Exact, Height = 100 }.Validate());
      Assert.Null(new ImageVariantSpec { Fit = ImageFit.Cover, Width = 100, Height = 100 }.Validate());
   }

   [Fact]
   public void Spec_RejectsBadRotationAndCrop() {
      Assert.NotNull(new ImageVariantSpec { Rotate = 45 }.Validate());
      Assert.NotNull(new ImageVariantSpec { Crop = new ImageCrop { X = 0.6, Width = 0.6 } }.Validate());
      Assert.NotNull(new ImageVariantSpec { Crop = new ImageCrop { Width = 0 } }.Validate());
      Assert.NotNull(new ImageVariantSpec { Crop = new ImageCrop { X = double.NaN } }.Validate());
      Assert.NotNull(new ImageVariantSpec { Format = (ImageOutputFormat)99 }.Validate());
   }

   [Fact]
   public void Spec_Describe_NamesWhatMatters() {
      Assert.Equal("JPEG original size, q85", new ImageVariantSpec().Describe());
      Assert.Equal("PNG 128 × 128, cover", new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 128, Height = 128, Fit = ImageFit.Cover }.Describe());
   }

   [Theory]
   [InlineData("web", true)]
   [InlineData("icon-128", true)]
   [InlineData("", false)]
   [InlineData("Web", false)]
   [InlineData("a b", false)]
   [InlineData("original", false)]
   public void VariantName_Rules(string name, bool valid) => Assert.Equal(valid, ImageNames.ValidateVariantName(name) is null);

   [Fact]
   public void VariantName_HasAtMost50Characters() {
      Assert.Null(ImageNames.ValidateVariantName(new string('a', 50)));
      Assert.NotNull(ImageNames.ValidateVariantName(new string('a', 51)));
      Assert.Null(ImageNames.ValidateProfileName(new string('a', 100)));
      Assert.NotNull(ImageNames.ValidateProfileName(new string('a', 101)));
      Assert.NotNull(ImageNames.ValidateProfileName("Product Photo"));
   }

   [Theory]
   [InlineData(null, "")]
   [InlineData("  ", "")]
   [InlineData("/Paintings//Afandi/", "paintings/afandi")]
   [InlineData(@"a\B", "a/b")]
   public void Folder_IsNormalized(string? input, string expected) => Assert.Equal(expected, ImageNames.NormalizeFolder(input));

   [Fact]
   public void FileName_IsLowercasedAndTrimmed() => Assert.Equal("sunset.jpg", ImageNames.NormalizeFileName("  Sunset.JPG "));

   [Theory]
   [InlineData("paintings/afandi", true)]
   [InlineData("", true)]
   [InlineData("a b", false)]
   [InlineData(".hidden", false)]
   [InlineData("trailing.", false)]
   [InlineData("UPPER", false)]
   public void Folder_Rules(string folder, bool valid) => Assert.Equal(valid, ImageNames.ValidateFolder(folder) is null);

   [Fact]
   public void Folder_SegmentAndPathLengthAreLimited() {
      Assert.Null(ImageNames.ValidateFolder(new string('a', ImageNames.MaxSegmentLength)));
      Assert.NotNull(ImageNames.ValidateFolder(new string('a', ImageNames.MaxSegmentLength + 1)));
      var deep = string.Join('/', Enumerable.Repeat(new string('a', 90), ImageNames.MaxPathLength / 90 + 1));
      Assert.NotNull(ImageNames.ValidateFolder(deep));
   }

   [Theory]
   [InlineData("", "sunset.jpg", "image/jpeg", true)]
   [InlineData("a", "sunset.jpeg", "image/jpeg", true)]
   [InlineData("a", "sunset.png", "image/jpeg", false)]
   [InlineData("a", "sunset", "image/jpeg", false)]
   [InlineData("a", "logo.svg", "image/svg+xml", true)]
   [InlineData("a", "scan.tif", "image/tiff", true)]
   [InlineData("a", "file.bin", "application/octet-stream", false)]
   [InlineData("", "sitemap.xml", "image/jpeg", false)]
   public void Link_ExtensionMustMatchTheFormat(string folder, string fileName, string mime, bool valid) =>
      Assert.Equal(valid, ImageNames.ValidateLink(folder, fileName, mime) is null);

   [Theory]
   [InlineData("sitemap.xml", true)]
   [InlineData("robots.txt", true)]
   [InlineData("sitemap-3.xml", true)]
   [InlineData("sitemap.jpg", false)]
   public void ReservedRootNames(string fileName, bool reserved) => Assert.Equal(reserved, ImageNames.IsReservedRootName(fileName));

   [Theory]
   [InlineData("Sunset over Rice Field.TIF", "sunset-over-rice-field")]
   [InlineData("Café  — Été", "cafe-ete")]
   [InlineData("***", "image")]
   public void Slug_IsAsciiLowercaseWithHyphens(string name, string expected) => Assert.Equal(expected, ImageNames.Slug(name));

   [Fact]
   public void SuggestFileName_AddsVariantAndExtension() {
      Assert.Equal("sunset-web.jpg", ImageNames.SuggestFileName("Sunset.tif", "web", "image/jpeg"));
      Assert.Equal("sunset.tif", ImageNames.SuggestFileName("Sunset", null, "image/tiff"));
      Assert.Null(ImageNames.ValidateLink("", ImageNames.SuggestFileName("Sunset", "icon", "image/png"), "image/png"));
   }

   [Fact]
   public void Tag_IsLowercasedWithSingleSpaces() => Assert.Equal("blue sky", ImageNames.NormalizeTag("  Blue   SKY "));

   [Fact]
   public void Settings_Validate_ChecksRangesAndBaseUrl() {
      Assert.Null(new ImageSettings().Validate());
      Assert.NotNull(new ImageSettings { MemoryLimitMb = 1 }.Validate());
      Assert.NotNull(new ImageSettings { MaxAttempts = 0 }.Validate());
      Assert.Null(new ImageSettings { PublicBaseUrl = "https://images.example.com" }.Validate());
      Assert.NotNull(new ImageSettings { PublicBaseUrl = "ftp://images.example.com" }.Validate());
      Assert.NotNull(new ImageSettings { PublicBaseUrl = "https://images.example.com/?a=1" }.Validate());
   }
}
