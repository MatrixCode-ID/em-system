using Em.Api.Core.Models;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Navigations;

/// <summary>A choice of an image form.</summary>
/// <typeparam name="T">Type of the value.</typeparam>
/// <param name="Value">Value of the choice.</param>
/// <param name="Caption">Text shown.</param>
public sealed record ImageOption<T>(T Value, string Caption);

/// <summary>
/// The fields of a variant while it is edited, in Image Editor and in the profile editor: name plus everything an
/// <see cref="ImageVariantSpec"/> holds, with the crop kept as fractions of the source so that it can be drawn
/// over a preview.
/// </summary>
public sealed class ImageVariantDraft : MvvmModelBase
{
   /// <summary>Output formats.</summary>
   public static ImageOption<ImageOutputFormat>[] Formats { get; } = [
      new(ImageOutputFormat.Jpeg, "JPEG"), new(ImageOutputFormat.Png, "PNG"), new(ImageOutputFormat.WebP, "WebP")
   ];

   /// <summary>Ways the image fits the requested size.</summary>
   public static ImageOption<ImageFit>[] Fits { get; } = [
      new(ImageFit.Inside, "Inside (keep ratio)"), new(ImageFit.Cover, "Cover (fill and cut)"), new(ImageFit.Exact, "Exact (stretch)")
   ];

   /// <summary>Rotations in degrees clockwise.</summary>
   public static ImageOption<int>[] Rotations { get; } = [new(0, "None"), new(90, "90°"), new(180, "180°"), new(270, "270°")];

   /// <summary>Crop ratios; 0 is free.</summary>
   public static ImageOption<double>[] Ratios { get; } = [
      new(0, "Free"), new(1, "1:1"), new(4d / 3, "4:3"), new(16d / 9, "16:9"), new(3d / 2, "3:2")
   ];

   /// <summary>Variant name.</summary>
   public string Name { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Whether the name can be typed: not for an existing variant.</summary>
   public bool CanRename { get => Get(true); set => Set(value); }

   /// <summary>Output format.</summary>
   public ImageOutputFormat Format { get => Get(ImageOutputFormat.Jpeg); set => Set(value, _ => NotifyChanged(nameof(HasQuality))); }

   /// <summary>Whether the format has a quality.</summary>
   public bool HasQuality => Format != ImageOutputFormat.Png;

   /// <summary>Quality, 1 to 100.</summary>
   public int Quality { get => Get(85); set => Set(value); }

   /// <summary>Width in pixels; 0 follows the height or the source.</summary>
   public int Width { get => Get<int>(); set => Set(value); }

   /// <summary>Height in pixels; 0 follows the width or the source.</summary>
   public int Height { get => Get<int>(); set => Set(value); }

   /// <summary>How the image fits the size.</summary>
   public ImageFit Fit { get => Get(ImageFit.Inside); set => Set(value); }

   /// <summary>Rotation in degrees clockwise.</summary>
   public int Rotate { get => Get<int>(); set => Set(value); }

   /// <summary>Mirrors the image left to right.</summary>
   public bool FlipHorizontal { get => Get<bool>(); set => Set(value); }

   /// <summary>Mirrors the image top to bottom.</summary>
   public bool FlipVertical { get => Get<bool>(); set => Set(value); }

   /// <summary>Removes EXIF and other metadata from the result.</summary>
   public bool StripMetadata { get => Get(true); set => Set(value); }

   /// <summary>Whether a part of the source is cut out first.</summary>
   public bool HasCrop { get => Get<bool>(); set => Set(value, _ => NotifyCrop()); }

   /// <summary>Ratio the crop keeps while it is drawn; 0 is free.</summary>
   public double Ratio { get => Get<double>(); set => Set(value, _ => { if (HasCrop) SetCrop(CropX, CropY, CropWidth, CropHeight); }); }

   /// <summary>Left edge of the crop as a fraction of the source width.</summary>
   public double CropX { get => Get<double>(); private set => Set(value); }

   /// <summary>Top edge of the crop as a fraction of the source height.</summary>
   public double CropY { get => Get<double>(); private set => Set(value); }

   /// <summary>Width of the crop as a fraction of the source width.</summary>
   public double CropWidth { get => Get(1d); private set => Set(value); }

   /// <summary>Height of the crop as a fraction of the source height.</summary>
   public double CropHeight { get => Get(1d); private set => Set(value); }

   /// <summary>Width of the source in pixels, used to keep a ratio; 0 when unknown.</summary>
   public int SourceWidth { get; set; }

   /// <summary>Height of the source in pixels, used to keep a ratio; 0 when unknown.</summary>
   public int SourceHeight { get; set; }

   /// <summary>Crop as text.</summary>
   public string CropCaption => !HasCrop ? "The whole image is used."
      : SourceWidth > 0 && SourceHeight > 0
         ? $"{Math.Round(CropWidth * SourceWidth)} × {Math.Round(CropHeight * SourceHeight)} px at {Math.Round(CropX * SourceWidth)}, {Math.Round(CropY * SourceHeight)}"
         : $"{CropWidth:P0} × {CropHeight:P0} at {CropX:P0}, {CropY:P0}";

   /// <summary>Raised when the crop changes, so that a preview can redraw it.</summary>
   public event Action? CropChanged;

   /// <summary>Fills the draft.</summary>
   /// <param name="name">Variant name.</param>
   /// <param name="spec">Specification to edit.</param>
   /// <param name="sourceWidth">Width of the source in pixels, or 0.</param>
   /// <param name="sourceHeight">Height of the source in pixels, or 0.</param>
   /// <param name="canRename">Whether the name can be typed.</param>
   public void Load(string name, ImageVariantSpec spec, int sourceWidth, int sourceHeight, bool canRename) {
      SourceWidth = sourceWidth;
      SourceHeight = sourceHeight;
      Name = name;
      CanRename = canRename;
      Format = spec.Format;
      Quality = spec.Quality;
      Width = spec.Width ?? 0;
      Height = spec.Height ?? 0;
      Fit = spec.Fit;
      Rotate = spec.Rotate;
      FlipHorizontal = spec.FlipHorizontal;
      FlipVertical = spec.FlipVertical;
      StripMetadata = spec.StripMetadata;
      Ratio = 0;
      CropX = spec.Crop?.X ?? 0;
      CropY = spec.Crop?.Y ?? 0;
      CropWidth = spec.Crop?.Width ?? 1;
      CropHeight = spec.Crop?.Height ?? 1;
      HasCrop = spec.Crop is not null;
      NotifyCrop();
   }

   /// <summary>Builds the specification from the fields.</summary>
   public ImageVariantSpec ToSpec() => new() {
      Format = Format, Quality = HasQuality ? Quality : 85, Width = Width > 0 ? Width : null, Height = Height > 0 ? Height : null, Fit = Fit,
      Rotate = Rotate, FlipHorizontal = FlipHorizontal, FlipVertical = FlipVertical, StripMetadata = StripMetadata,
      Crop = HasCrop ? new ImageCrop { X = CropX, Y = CropY, Width = CropWidth, Height = CropHeight } : null
   };

   /// <summary>Sets the crop from fractions of the source, kept inside the image and, when a ratio is chosen, at that ratio.</summary>
   public void SetCrop(double x, double y, double width, double height) {
      x = Math.Clamp(x, 0, 0.99);
      y = Math.Clamp(y, 0, 0.99);
      width = Math.Clamp(width, 0.01, 1 - x);
      height = Math.Clamp(height, 0.01, 1 - y);
      if (Ratio > 0 && SourceWidth > 0 && SourceHeight > 0) {
         // The ratio is in pixels; the crop is in fractions of a source that is rarely square.
         var pixelWidth = width * SourceWidth;
         var pixelHeight = pixelWidth / Ratio;
         if (pixelHeight > (1 - y) * SourceHeight) {
            pixelHeight = (1 - y) * SourceHeight;
            pixelWidth = pixelHeight * Ratio;
         }
         width = Math.Clamp(pixelWidth / SourceWidth, 0.01, 1 - x);
         height = Math.Clamp(pixelHeight / SourceHeight, 0.01, 1 - y);
      }
      CropX = x;
      CropY = y;
      CropWidth = width;
      CropHeight = height;
      if (!HasCrop) HasCrop = true; else NotifyCrop();
   }

   private void NotifyCrop() {
      NotifyChanged(nameof(CropCaption));
      CropChanged?.Invoke();
   }
}
