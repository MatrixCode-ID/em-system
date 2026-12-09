using Em.Api.Core.Models;
using ImageMagick;

namespace Em.Api.Core.ImageStorage;

/// <summary>Result of an image conversion.</summary>
/// <param name="Width">Width of the written image in pixels.</param>
/// <param name="Height">Height of the written image in pixels.</param>
/// <param name="Mime">Media type of the written image.</param>
internal sealed record ImageProcessResult(int Width, int Height, string Mime);

/// <summary>
/// The only place that uses the image library. Reads an original, applies a variant specification in the fixed
/// order (orientation, crop, rotate and flip, resize, strip, encode) and writes the result. Only the first frame
/// or the flattened composite of a multi-frame file is used.
/// </summary>
internal static class ImageProcessor
{
   // Conversions made inside a request (previews, PNG downloads) are limited so that they cannot exhaust the
   // server next to the variant worker, which runs one variant at a time on its own.
   private static readonly SemaphoreSlim RequestGate = new(2, 2);

   /// <summary>Whether an exception comes from decoding or encoding an image.</summary>
   public static bool IsImageError(Exception exception) => exception is MagickException;

   /// <summary>Applies the resource limits of the settings to the image library.</summary>
   public static void ApplyLimits(ImageSettings settings) {
      ResourceLimits.Memory = (ulong)settings.MemoryLimitMb * 1024 * 1024;
      ResourceLimits.Area = (ulong)settings.AreaLimitMegapixels * 1000 * 1000;
      ResourceLimits.Disk = (ulong)settings.DiskLimitMb * 1024 * 1024;
   }

   /// <summary>Reads the size of a raster image without decoding its pixels, with the orientation applied.</summary>
   public static (int Width, int Height) ReadSize(Stream content, ImageFormat format) {
      var info = new MagickImageInfo(content, new MagickReadSettings { Format = Map(format) });
      var (width, height) = ((int)info.Width, (int)info.Height);
      return info.Orientation is Orientation.LeftTop or Orientation.RightTop or Orientation.RightBottom or Orientation.LeftBottom
         ? (height, width)
         : (width, height);
   }

   /// <summary>Makes a variant.</summary>
   /// <param name="source">Content of the original.</param>
   /// <param name="format">Format of the original.</param>
   /// <param name="spec">Specification of the variant.</param>
   /// <param name="focusX">Horizontal focus point of the image, 0 to 1.</param>
   /// <param name="focusY">Vertical focus point of the image, 0 to 1.</param>
   /// <param name="output">Seekable stream the result is written to.</param>
   public static ImageProcessResult Generate(Stream source, ImageFormat format, ImageVariantSpec spec, double focusX, double focusY, Stream output) {
      using var image = Read(source, format);
      image.AutoOrient();
      var (fx, fy) = (Math.Clamp(focusX, 0, 1), Math.Clamp(focusY, 0, 1));

      if (spec.Crop is { } crop) {
         var x = (int)Math.Round(crop.X * image.Width);
         var y = (int)Math.Round(crop.Y * image.Height);
         var w = (uint)Math.Clamp((int)Math.Round(crop.Width * image.Width), 1, (int)image.Width - Math.Min(x, (int)image.Width - 1));
         var h = (uint)Math.Clamp((int)Math.Round(crop.Height * image.Height), 1, (int)image.Height - Math.Min(y, (int)image.Height - 1));
         image.Crop(new MagickGeometry(Math.Min(x, (int)image.Width - 1), Math.Min(y, (int)image.Height - 1), w, h));
         image.ResetPage();
         fx = Math.Clamp((fx - crop.X) / crop.Width, 0, 1);
         fy = Math.Clamp((fy - crop.Y) / crop.Height, 0, 1);
      }

      if (spec.Rotate != 0) {
         image.Rotate(spec.Rotate);
         image.ResetPage();
         (fx, fy) = spec.Rotate switch { 90 => (1 - fy, fx), 180 => (1 - fx, 1 - fy), 270 => (fy, 1 - fx), _ => (fx, fy) };
      }
      if (spec.FlipHorizontal) { image.Flop(); fx = 1 - fx; }
      if (spec.FlipVertical) { image.Flip(); fy = 1 - fy; }

      Resize(image, spec, fx, fy);

      if (spec.StripMetadata) {
         var colour = image.GetColorProfile();
         image.Strip();
         if (colour is not null) image.SetProfile(colour);
      }

      switch (spec.Format) {
         case ImageOutputFormat.Png:
            image.Format = MagickFormat.Png;
            break;
         case ImageOutputFormat.WebP:
            image.Format = MagickFormat.WebP;
            image.Quality = (uint)spec.Quality;
            break;
         default:
            // JPEG has no transparency: put the picture on white instead of the library's black.
            if (image.HasAlpha) {
               image.BackgroundColor = MagickColors.White;
               image.Alpha(AlphaAction.Remove);
            }
            image.Format = MagickFormat.Jpeg;
            image.Quality = (uint)spec.Quality;
            break;
      }
      image.Write(output);
      return new ImageProcessResult((int)image.Width, (int)image.Height, ImageNames.MimeOf(spec.Format));
   }

   /// <summary>Converts an image to PNG, optionally reduced so that its longest side is at most <paramref name="maxSide"/>.</summary>
   public static async Task<ImageProcessResult> ToPngAsync(Stream source, ImageFormat format, int? maxSide, Stream output, CancellationToken ct) {
      await RequestGate.WaitAsync(ct);
      try {
         return await Task.Run(() => {
            using var image = Read(source, format);
            image.AutoOrient();
            if (maxSide is { } side && (image.Width > side || image.Height > side))
               image.Resize(new MagickGeometry((uint)side, (uint)side));
            image.Strip();
            image.Format = MagickFormat.Png;
            image.Write(output);
            return new ImageProcessResult((int)image.Width, (int)image.Height, "image/png");
         }, ct);
      }
      finally { RequestGate.Release(); }
   }

   /// <summary>Converts a stored variant (JPEG, PNG or WebP) to PNG.</summary>
   public static Task<ImageProcessResult> VariantToPngAsync(Stream source, string? mime, Stream output, CancellationToken ct) =>
      ToPngAsync(source, mime switch { "image/png" => ImageFormat.Png, "image/webp" => ImageFormat.WebP, _ => ImageFormat.Jpeg }, null, output, ct);

   private static MagickImage Read(Stream source, ImageFormat format) {
      var settings = new MagickReadSettings { Format = Map(format), FrameIndex = 0, FrameCount = 1 };
      if (format == ImageFormat.Svg) settings.BackgroundColor = MagickColors.None;
      return new MagickImage(source, settings);
   }

   private static void Resize(MagickImage image, ImageVariantSpec spec, double fx, double fy) {
      if (spec.Width is null && spec.Height is null) return;
      double w = image.Width, h = image.Height;
      switch (spec.Fit) {
         case ImageFit.Exact:
            image.Resize(new MagickGeometry((uint)spec.Width!.Value, (uint)spec.Height!.Value) { IgnoreAspectRatio = true });
            break;
         case ImageFit.Cover: {
            double boxW = spec.Width!.Value, boxH = spec.Height!.Value;
            var scale = Math.Max(boxW / w, boxH / h);
            var scaledW = (uint)Math.Max(boxW, Math.Ceiling(w * scale - 0.0001));
            var scaledH = (uint)Math.Max(boxH, Math.Ceiling(h * scale - 0.0001));
            image.Resize(new MagickGeometry(scaledW, scaledH) { IgnoreAspectRatio = true });
            var x = (int)Math.Clamp(Math.Round(fx * scaledW - boxW / 2), 0, scaledW - boxW);
            var y = (int)Math.Clamp(Math.Round(fy * scaledH - boxH / 2), 0, scaledH - boxH);
            image.Crop(new MagickGeometry(x, y, (uint)boxW, (uint)boxH));
            image.ResetPage();
            break;
         }
         default: {
            var scale = Math.Min(1d, Math.Min(spec.Width is { } bw ? bw / w : double.MaxValue, spec.Height is { } bh ? bh / h : double.MaxValue));
            if (scale >= 1d) return;
            var targetW = (uint)Math.Max(1, Math.Round(w * scale));
            var targetH = (uint)Math.Max(1, Math.Round(h * scale));
            image.Resize(new MagickGeometry(targetW, targetH) { IgnoreAspectRatio = true });
            break;
         }
      }
   }

   private static MagickFormat Map(ImageFormat format) => format switch {
      ImageFormat.Jpeg => MagickFormat.Jpeg,
      ImageFormat.Png => MagickFormat.Png,
      ImageFormat.WebP => MagickFormat.WebP,
      ImageFormat.Tiff => MagickFormat.Tiff,
      ImageFormat.Bmp => MagickFormat.Bmp,
      ImageFormat.Gif => MagickFormat.Gif,
      ImageFormat.Heic => MagickFormat.Heic,
      ImageFormat.Psd => MagickFormat.Psd,
      ImageFormat.Svg => MagickFormat.Svg,
      _ => MagickFormat.Unknown
   };
}
