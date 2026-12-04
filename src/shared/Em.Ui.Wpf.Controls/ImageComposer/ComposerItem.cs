using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Controls;

/// <summary>The fixed printing ink colors available for annotations.</summary>
public enum ComposerArrowColor
{
   /// <summary>Red ink (#D32F2F).</summary>
   Red,
   /// <summary>Black ink (#000000).</summary>
   Black,
   /// <summary>Blue ink (#1565C0).</summary>
   Blue,
   /// <summary>Yellow ink (#F9A825).</summary>
   Yellow
}

/// <summary>The active canvas interaction.</summary>
public enum ComposerTool
{
   /// <summary>Select and arrange an item.</summary>
   Select,
   /// <summary>Draw an arrow by dragging.</summary>
   Arrow,
   /// <summary>Edit a permanent image crop.</summary>
   Crop,
   /// <summary>Place a new text item by clicking the canvas.</summary>
   Text
}

/// <summary>An item measured in millimeters from the canvas origin.</summary>
public abstract class ComposerItem : MvvmModelBase
{
   /// <summary>Left position before rotation, in millimeters.</summary>
   public double XMm { get => Get(0d); set => Set(ComposerGeometry.Finite(value)); }
   /// <summary>Top position before rotation, in millimeters.</summary>
   public double YMm { get => Get(0d); set => Set(ComposerGeometry.Finite(value)); }
   /// <summary>Width in millimeters, at least one.</summary>
   public double WidthMm { get => Get(1d); set => Set(Math.Max(1, ComposerGeometry.Finite(value, 1))); }
   /// <summary>Height in millimeters, at least one.</summary>
   public double HeightMm { get => Get(1d); set => Set(Math.Max(1, ComposerGeometry.Finite(value, 1))); }
   /// <summary>Clockwise rotation about the bounding box center, in degrees.</summary>
   public double AngleDeg { get => Get(0d); set => Set(ComposerGeometry.Finite(value) % 360); }
}

/// <summary>A fully decoded, frozen image with physical layout and effective resolution.</summary>
public sealed class ComposerImageItem : ComposerItem
{
   /// <summary>Creates an item with a private frozen snapshot of the image.</summary>
   public ComposerImageItem(BitmapSource source) {
      Source = Freeze(source);
      PropertyChanged += (_, e) => {
         if (e.PropertyName is nameof(WidthMm) or nameof(HeightMm) or nameof(Source)) {
            OnPropertyChanged(nameof(PixelWidth)); OnPropertyChanged(nameof(PixelHeight));
            OnPropertyChanged(nameof(EffectiveDpi)); OnPropertyChanged(nameof(IsLowResolution));
            OnPropertyChanged(nameof(ResolutionWarning));
         }
      };
   }
   /// <summary>The frozen image pixels; cropping replaces this snapshot.</summary>
   public BitmapSource Source { get => Get<BitmapSource>(); internal set => Set(Freeze(value)); }
   /// <summary>Source width in pixels.</summary>
   public int PixelWidth => Source.PixelWidth;
   /// <summary>Source height in pixels.</summary>
   public int PixelHeight => Source.PixelHeight;
   /// <summary>The lower of the horizontal and vertical printing resolutions.</summary>
   public double EffectiveDpi => Math.Min(PixelWidth / (WidthMm / 25.4), PixelHeight / (HeightMm / 25.4));
   /// <summary>Whether the effective resolution is below 150 dpi.</summary>
   public bool IsLowResolution => EffectiveDpi < 150;
   /// <summary>The resolution warning shown by the preview.</summary>
   public string ResolutionWarning => $"Effective resolution {EffectiveDpi:0} dpi; the printed image may look blurry.";
   private static BitmapSource Freeze(BitmapSource source) {
      ArgumentNullException.ThrowIfNull(source);
      if (source.IsFrozen) return source;
      var copy = source.Clone(); copy.Freeze(); return copy;
   }
}

/// <summary>An arrow with independently movable endpoints in millimeters.</summary>
public sealed class ComposerArrowItem : ComposerItem
{
   /// <summary>The horizontal start coordinate.</summary>
   public double StartXMm { get => Get(0d); set => Set(ComposerGeometry.Finite(value)); }
   /// <summary>The vertical start coordinate.</summary>
   public double StartYMm { get => Get(0d); set => Set(ComposerGeometry.Finite(value)); }
   /// <summary>The horizontal end coordinate.</summary>
   public double EndXMm { get => Get(0d); set => Set(ComposerGeometry.Finite(value)); }
   /// <summary>The vertical end coordinate.</summary>
   public double EndYMm { get => Get(0d); set => Set(ComposerGeometry.Finite(value)); }
   /// <summary>The printing ink color.</summary>
   public ComposerArrowColor Color { get => Get(ComposerArrowColor.Red); set => Set(value); }
   /// <summary>The shaft thickness: 0.5, 1 or 2 millimeters.</summary>
   public double ThicknessMm { get => Get(1d); set => Set(value <= .75 ? .5 : value < 1.5 ? 1d : 2d); }
}

/// <summary>Editable text whose glyphs stretch with the item box, like an image; there is no font size setting.</summary>
public sealed class ComposerTextItem : ComposerItem
{
   /// <summary>The em size, in device-independent pixels, used to measure text before it is scaled to the box.</summary>
   internal const double BaseEmDip = 16;
   /// <summary>The font family used when none is chosen.</summary>
   public const string DefaultFontFamily = "Arial";

   /// <summary>Creates text at 100% scale (12 pt glyphs) with its box sized to the text.</summary>
   public ComposerTextItem(string text = "") {
      Set(text ?? "", propertyName: nameof(Text));
      var natural = NaturalDip();
      WidthMm = ComposerGeometry.Millimeters(natural.Width, 96);
      HeightMm = ComposerGeometry.Millimeters(natural.Height, 96);
   }
   /// <summary>The text; lines are separated by line breaks. Changing it keeps the current horizontal and vertical scale.</summary>
   public string Text { get => Get(""); set => Restyle(() => Set(value ?? "", propertyName: nameof(Text))); }
   /// <summary>The font family name. Blank restores <see cref="DefaultFontFamily"/>; changing it keeps the current scale.</summary>
   public string FontFamilyName {
      get => Get(DefaultFontFamily);
      set => Restyle(() => Set(string.IsNullOrWhiteSpace(value) ? DefaultFontFamily : value.Trim(), propertyName: nameof(FontFamilyName)));
   }
   /// <summary>Whether the text is bold; changing it keeps the current scale.</summary>
   public bool IsBold { get => Get(false); set => Restyle(() => Set(value, propertyName: nameof(IsBold))); }
   /// <summary>Whether the text is italic; changing it keeps the current scale.</summary>
   public bool IsItalic { get => Get(false); set => Restyle(() => Set(value, propertyName: nameof(IsItalic))); }
   /// <summary>Whether the text is underlined.</summary>
   public bool IsUnderline { get => Get(false); set => Set(value); }
   /// <summary>The printing ink color.</summary>
   public ComposerArrowColor Color { get => Get(ComposerArrowColor.Red); set => Set(value); }
   /// <summary>Whether the text is being typed in the canvas editor; the preview hides the item meanwhile.</summary>
   public bool IsEditing { get => Get(false); internal set => Set(value); }

   internal Typeface Typeface => new(new FontFamily(FontFamilyName), IsItalic ? FontStyles.Italic : FontStyles.Normal,
      IsBold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
   internal FormattedText Format(Brush brush) {
      // A trailing line break or empty text still occupies one measurable line.
      var text = Text;
      var shown = text.Length == 0 || text.EndsWith('\n') ? text + " " : text;
      var formatted = new FormattedText(shown, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface, BaseEmDip, brush, 1.0);
      if (IsUnderline) formatted.SetTextDecorations(TextDecorations.Underline);
      return formatted;
   }
   internal Size NaturalDip() {
      var formatted = Format(Brushes.Black);
      return new Size(Math.Max(formatted.WidthIncludingTrailingWhitespace, BaseEmDip / 2), Math.Max(formatted.Height, BaseEmDip));
   }
   // Applies a change that alters the natural text size while keeping the current horizontal and vertical scale.
   private void Restyle(Func<bool> change) {
      var before = NaturalDip();
      if (!change()) return;
      var after = NaturalDip();
      WidthMm = after.Width * WidthMm / before.Width; HeightMm = after.Height * HeightMm / before.Height;
   }
}
