using System.Text;
using Em.Api.Core.ImageStorage;
using Em.Api.Core.Models;
using Em.Shared;
using ImageMagick;

namespace Em.Api.Core.Tests.ImageStorage;

/// <summary>
/// Content checks and image processing of Image Storage on small pictures made in the test: a 200 × 100 picture
/// whose left half is red and right half blue, so that crop, focus, rotation and flip can be told apart by colour.
/// </summary>
public sealed class ImageProcessingTests
{
   private static MemoryStream TwoHalves(MagickFormat format, uint width = 200, uint height = 100) {
      using var image = new MagickImage(MagickColors.Red, width, height);
      using var right = new MagickImage(MagickColors.Blue, width / 2, height);
      image.Composite(right, (int)(width / 2), 0, CompositeOperator.Over);
      var stream = new MemoryStream();
      image.Write(stream, format);
      stream.Position = 0;
      return stream;
   }

   private static MemoryStream Text(string text) => new(Encoding.UTF8.GetBytes(text));

   private static (MagickImage Image, ImageProcessResult Result) Generate(ImageVariantSpec spec, double focusX = 0.5, double focusY = 0.5,
      MagickFormat source = MagickFormat.Tiff, ImageFormat format = ImageFormat.Tiff) {
      using var input = TwoHalves(source);
      var output = new MemoryStream();
      var result = ImageProcessor.Generate(input, format, spec, focusX, focusY, output);
      output.Position = 0;
      return (new MagickImage(output), result);
   }

   private static bool IsRed(MagickImage image, int x, int y) {
      using var pixels = image.GetPixels();
      var colour = pixels.GetPixel(x, y).ToColor()!;
      return colour.R > colour.B;
   }

   #region Inspector

   [Theory]
   [InlineData(MagickFormat.Jpeg, ImageFormat.Jpeg, "image/jpeg")]
   [InlineData(MagickFormat.Png, ImageFormat.Png, "image/png")]
   [InlineData(MagickFormat.WebP, ImageFormat.WebP, "image/webp")]
   [InlineData(MagickFormat.Tiff, ImageFormat.Tiff, "image/tiff")]
   [InlineData(MagickFormat.Bmp, ImageFormat.Bmp, "image/bmp")]
   [InlineData(MagickFormat.Gif, ImageFormat.Gif, "image/gif")]
   [InlineData(MagickFormat.Psd, ImageFormat.Psd, "image/vnd.adobe.photoshop")]
   public void Inspect_RecognizesEachAcceptedFormatFromItsContent(MagickFormat written, ImageFormat expected, string mime) {
      using var stream = TwoHalves(written, 40, 20);
      var inspection = ImageInspector.Inspect(stream);
      Assert.Equal(expected, inspection.Format);
      Assert.Equal(mime, inspection.Mime);
      Assert.Equal((40, 20), (inspection.Width, inspection.Height));
      Assert.Null(inspection.Warning);
      Assert.Equal(0, stream.Position);
   }

   [Fact]
   public void Detect_RecognizesHeicBrands() {
      static byte[] Ftyp(string major, string compatible) => [0, 0, 0, 24, .. "ftyp"u8, .. Encoding.ASCII.GetBytes(major), 0, 0, 0, 0, .. Encoding.ASCII.GetBytes(compatible)];
      Assert.Equal(ImageFormat.Heic, ImageInspector.Detect(Ftyp("heic", "mif1")));
      Assert.Equal(ImageFormat.Heic, ImageInspector.Detect(Ftyp("mif1", "heic")));
      // A generic HEIF container whose pictures are not HEVC coded (AVIF) is not accepted.
      Assert.Null(ImageInspector.Detect(Ftyp("mif1", "avif")));
      Assert.Null(ImageInspector.Detect(Ftyp("isom", "mp41")));
   }

   [Fact]
   public void Inspect_RefusesContentThatIsNotAnImage() {
      using var text = Text("This is a text file that was renamed to photo.jpg.");
      Assert.Equal(415, Assert.Throws<ActionException>(() => ImageInspector.Inspect(text)).StatusCode);
      using var html = Text("<html><body><img src=x></body></html>");
      Assert.Equal(415, Assert.Throws<ActionException>(() => ImageInspector.Inspect(html)).StatusCode);
      using var pdf = Text("%PDF-1.7\n1 0 obj\n<< >>\nendobj\n");
      Assert.Equal(415, Assert.Throws<ActionException>(() => ImageInspector.Inspect(pdf)).StatusCode);
   }

   [Fact]
   public void Inspect_ReportsADamagedImageAs400() {
      using var stream = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
      Assert.Equal(400, Assert.Throws<ActionException>(() => ImageInspector.Inspect(stream)).StatusCode);
   }

   [Fact]
   public void Inspect_CleanSvg_HasSizeAndNoWarning() {
      using var stream = Text("""
         <?xml version="1.0"?>
         <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="120" height="60" viewBox="0 0 120 60">
           <defs><linearGradient id="g"><stop offset="0" stop-color="#f00"/></linearGradient></defs>
           <style>rect { fill: url(#g); }</style>
           <rect width="120" height="60"/><use xlink:href="#g"/>
           <image href="data:image/png;base64,AAAA" width="1" height="1"/>
         </svg>
         """);
      var inspection = ImageInspector.Inspect(stream);
      Assert.Equal(ImageFormat.Svg, inspection.Format);
      Assert.Equal("image/svg+xml", inspection.Mime);
      Assert.Equal((120, 60), (inspection.Width, inspection.Height));
      Assert.Null(inspection.Warning);
   }

   [Fact]
   public void Inspect_SvgSize_FallsBackToViewBox() {
      using var stream = Text("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 32"><rect width="64" height="32"/></svg>""");
      var inspection = ImageInspector.Inspect(stream);
      Assert.Equal((64, 32), (inspection.Width, inspection.Height));
   }

   [Theory]
   [InlineData("<script>alert(1)</script>", "a script element")]
   [InlineData("<foreignObject><div xmlns=\"http://www.w3.org/1999/xhtml\">x</div></foreignObject>", "a foreignObject element")]
   [InlineData("<rect width=\"1\" height=\"1\" onclick=\"go()\"/>", "event attributes")]
   [InlineData("<a href=\"https://example.com/\"><rect width=\"1\" height=\"1\"/></a>", "links to outside the file")]
   [InlineData("<rect width=\"1\" height=\"1\" fill=\"url(https://example.com/p.svg#a)\"/>", "references to outside the file")]
   [InlineData("<style>@import url('https://example.com/a.css');</style>", "references to outside the file")]
   public void Inspect_SvgWarning_NamesEachPattern(string body, string finding) {
      using var stream = Text($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\">{body}</svg>");
      var inspection = ImageInspector.Inspect(stream);
      Assert.Equal(ImageFormat.Svg, inspection.Format);
      Assert.NotNull(inspection.Warning);
      Assert.Contains(finding, inspection.Warning);
   }

   [Fact]
   public void Inspect_SvgWithDocumentTypeDeclarations_IsWarned() {
      using var stream = Text("""
         <?xml version="1.0"?>
         <!DOCTYPE svg [ <!ENTITY x "y"> ]>
         <svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="1" height="1"/></svg>
         """);
      Assert.Contains("document type", ImageInspector.Inspect(stream).Warning);
   }

   [Fact]
   public void Inspect_XmlThatIsNotSvg_IsRefused() {
      using var stream = Text("<?xml version=\"1.0\"?><note><svg/></note>");
      Assert.Equal(415, Assert.Throws<ActionException>(() => ImageInspector.Inspect(stream)).StatusCode);
   }

   #endregion

   #region Processor

   [Theory]
   [InlineData(ImageOutputFormat.Jpeg, MagickFormat.Jpeg, "image/jpeg")]
   [InlineData(ImageOutputFormat.Png, MagickFormat.Png, "image/png")]
   [InlineData(ImageOutputFormat.WebP, MagickFormat.WebP, "image/webp")]
   public void Generate_ConvertsTiffToEachOutputFormat(ImageOutputFormat format, MagickFormat expected, string mime) {
      var (image, result) = Generate(new ImageVariantSpec { Format = format });
      using (image) {
         Assert.Equal(expected, image.Format);
         Assert.Equal(mime, result.Mime);
         Assert.Equal((200, 100), (result.Width, result.Height));
         Assert.Equal((200u, 100u), (image.Width, image.Height));
      }
   }

   [Fact]
   public void Generate_Inside_ShrinksKeepingTheRatio_AndNeverEnlarges() {
      var (small, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 50 });
      using (small) Assert.Equal((50u, 25u), (small.Width, small.Height));
      var (byHeight, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 150, Height = 20 });
      using (byHeight) Assert.Equal((40u, 20u), (byHeight.Width, byHeight.Height));
      var (same, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 4000, Height = 4000 });
      using (same) Assert.Equal((200u, 100u), (same.Width, same.Height));
   }

   [Fact]
   public void Generate_Exact_StretchesToTheBox() {
      var (image, result) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 60, Height = 60, Fit = ImageFit.Exact });
      using (image) {
         Assert.Equal((60u, 60u), (image.Width, image.Height));
         Assert.Equal((60, 60), (result.Width, result.Height));
         Assert.True(IsRed(image, 5, 30));
         Assert.False(IsRed(image, 55, 30));
      }
   }

   [Fact]
   public void Generate_Cover_FillsTheBoxAroundTheFocusPoint() {
      var spec = new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 50, Height = 50, Fit = ImageFit.Cover };
      var (left, _) = Generate(spec, focusX: 0);
      using (left) {
         Assert.Equal((50u, 50u), (left.Width, left.Height));
         Assert.True(IsRed(left, 5, 25));
         Assert.True(IsRed(left, 45, 25));
      }
      var (right, _) = Generate(spec, focusX: 1);
      using (right) {
         Assert.False(IsRed(right, 5, 25));
         Assert.False(IsRed(right, 45, 25));
      }
      var (centre, _) = Generate(spec);
      using (centre) {
         Assert.True(IsRed(centre, 5, 25));
         Assert.False(IsRed(centre, 45, 25));
      }
   }

   [Fact]
   public void Generate_Crop_KeepsOnlyTheChosenPart() {
      var (image, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, Crop = new ImageCrop { X = 0.5, Y = 0, Width = 0.5, Height = 0.5 } });
      using (image) {
         Assert.Equal((100u, 50u), (image.Width, image.Height));
         Assert.False(IsRed(image, 2, 2));
         Assert.False(IsRed(image, 97, 47));
      }
   }

   [Fact]
   public void Generate_Rotate_TurnsThePictureClockwise() {
      var (image, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, Rotate = 90 });
      using (image) {
         Assert.Equal((100u, 200u), (image.Width, image.Height));
         // The left (red) half ends at the top.
         Assert.True(IsRed(image, 50, 10));
         Assert.False(IsRed(image, 50, 190));
      }
   }

   [Fact]
   public void Generate_Flip_MirrorsThePicture() {
      var (image, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, FlipHorizontal = true });
      using (image) {
         Assert.False(IsRed(image, 10, 50));
         Assert.True(IsRed(image, 190, 50));
      }
      var (vertical, _) = Generate(new ImageVariantSpec { Format = ImageOutputFormat.Png, FlipVertical = true });
      using (vertical) Assert.True(IsRed(vertical, 10, 50));
   }

   [Fact]
   public void Generate_FocusFollowsRotationAndFlip() {
      // Focus on the red half; after a horizontal flip red is on the right, and Cover must still show red.
      var spec = new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 50, Height = 50, Fit = ImageFit.Cover, FlipHorizontal = true };
      var (flipped, _) = Generate(spec, focusX: 0);
      using (flipped) Assert.True(IsRed(flipped, 25, 25));
      spec = new ImageVariantSpec { Format = ImageOutputFormat.Png, Width = 50, Height = 50, Fit = ImageFit.Cover, Rotate = 90 };
      var (rotated, _) = Generate(spec, focusX: 1);
      using (rotated) Assert.False(IsRed(rotated, 25, 25));
   }

   [Fact]
   public void Generate_StripMetadata_RemovesCommentsAndExif() {
      static MemoryStream Source() {
         using var image = new MagickImage(MagickColors.Red, 40, 20);
         var exif = new ExifProfile();
         exif.SetValue(ExifTag.Artist, "Someone Private");
         image.SetProfile(exif);
         var stream = new MemoryStream();
         image.Write(stream, MagickFormat.Jpeg);
         stream.Position = 0;
         return stream;
      }
      using (var input = Source()) {
         using var output = new MemoryStream();
         ImageProcessor.Generate(input, ImageFormat.Jpeg, new ImageVariantSpec { StripMetadata = true }, 0.5, 0.5, output);
         output.Position = 0;
         using var stripped = new MagickImage(output);
         Assert.Null(stripped.GetExifProfile()?.GetValue(ExifTag.Artist));
      }
      using (var input = Source()) {
         using var output = new MemoryStream();
         ImageProcessor.Generate(input, ImageFormat.Jpeg, new ImageVariantSpec { StripMetadata = false }, 0.5, 0.5, output);
         output.Position = 0;
         using var kept = new MagickImage(output);
         Assert.Equal("Someone Private", kept.GetExifProfile()?.GetValue(ExifTag.Artist)?.Value);
      }
   }

   [Fact]
   public void Generate_JpegFromTransparentPicture_UsesAWhiteBackground() {
      using var source = new MagickImage(MagickColors.Transparent, 20, 20);
      using var input = new MemoryStream();
      source.Write(input, MagickFormat.Png);
      input.Position = 0;
      using var output = new MemoryStream();
      ImageProcessor.Generate(input, ImageFormat.Png, new ImageVariantSpec { Format = ImageOutputFormat.Jpeg, Quality = 100 }, 0.5, 0.5, output);
      output.Position = 0;
      using var image = new MagickImage(output);
      using var pixels = image.GetPixels();
      var colour = pixels.GetPixel(10, 10).ToColor()!;
      Assert.True(colour.R > 240 && colour.G > 240 && colour.B > 240);
   }

   [Fact]
   public async Task ToPng_RendersSvg() {
      using var svg = Text("""<svg xmlns="http://www.w3.org/2000/svg" width="80" height="40"><rect width="80" height="40" fill="#ff0000"/></svg>""");
      using var output = new MemoryStream();
      var result = await ImageProcessor.ToPngAsync(svg, ImageFormat.Svg, null, output, TestContext.Current.CancellationToken);
      output.Position = 0;
      using var image = new MagickImage(output);
      Assert.Equal(MagickFormat.Png, image.Format);
      Assert.Equal("image/png", result.Mime);
      Assert.Equal((80u, 40u), (image.Width, image.Height));
      Assert.True(IsRed(image, 40, 20));
   }

   [Fact]
   public async Task ToPng_LimitsTheLongestSide() {
      using var input = TwoHalves(MagickFormat.Tiff);
      using var output = new MemoryStream();
      var result = await ImageProcessor.ToPngAsync(input, ImageFormat.Tiff, 64, output, TestContext.Current.CancellationToken);
      Assert.Equal((64, 32), (result.Width, result.Height));
   }

   [Fact]
   public void ReadSize_ReadsWithoutDecodingThePicture() {
      using var input = TwoHalves(MagickFormat.Tiff, 300, 150);
      Assert.Equal((300, 150), ImageProcessor.ReadSize(input, ImageFormat.Tiff));
   }

   #endregion

   #region Public URL

   [Fact]
   public void PublicUrl_UsesTheBaseUrlAndAddsTheVersion() {
      Assert.Equal("https://img.example.com/image-store/paintings/a.jpg?v=3", ImageStorageEndpoint.PublicUrl("https://img.example.com/", "paintings/a.jpg", 3));
      Assert.Equal("/image-store/a.jpg", ImageStorageEndpoint.PublicUrl(null, "a.jpg", null));
   }

   #endregion
}
