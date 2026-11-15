using System.Globalization;

namespace Em.Controls.Html.Css;

/// <summary>The kind of a computed CSS length.</summary>
public enum CssLengthKind
{
    /// <summary>No value given (auto, or not set).</summary>
    Auto,
    /// <summary>An absolute length in CSS pixels (1 px = 1 WPF DIP = 1/96 inch).</summary>
    Pixels,
    /// <summary>A percentage of the containing block.</summary>
    Percent,
}

/// <summary>A computed length: pixels, a percentage resolved during layout, or auto.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Value">The pixels or the percentage.</param>
public readonly record struct CssLength(CssLengthKind Kind, double Value)
{
    /// <summary>Gets the auto length.</summary>
    public static CssLength Auto => new(CssLengthKind.Auto, 0);
    /// <summary>Gets a zero pixel length.</summary>
    public static CssLength Zero => new(CssLengthKind.Pixels, 0);
    /// <summary>Creates a pixel length.</summary>
    /// <param name="px">The pixels.</param>
    /// <returns>The length.</returns>
    public static CssLength Px(double px) => new(CssLengthKind.Pixels, px);
    /// <summary>Gets whether the length is auto.</summary>
    public bool IsAuto => Kind == CssLengthKind.Auto;

    /// <summary>Resolves the length against a containing size.</summary>
    /// <param name="basis">The size a percentage refers to.</param>
    /// <param name="auto">The value used for auto.</param>
    /// <returns>The pixels.</returns>
    public double Resolve(double basis, double auto = 0) => Kind switch
    {
        CssLengthKind.Pixels => Value,
        CssLengthKind.Percent => basis * Value / 100,
        _ => auto
    };

    /// <summary>Parses a CSS length. Relative units are resolved with the given font sizes.</summary>
    /// <param name="text">The text, such as "12px", "10pt", "1.5em", "50%" or "auto".</param>
    /// <param name="fontSize">The font size em refers to, in pixels.</param>
    /// <param name="length">The parsed length.</param>
    /// <param name="rootFontSize">The font size rem refers to.</param>
    /// <returns>True when the text is a length.</returns>
    public static bool TryParse(string? text, double fontSize, out CssLength length, double rootFontSize = 16)
    {
        length = Auto;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().ToLowerInvariant();
        if (s == "auto") return true;
        if (s.EndsWith('%'))
        {
            if (!double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return false;
            length = new(CssLengthKind.Percent, p);
            return true;
        }
        if (TryPixels(s, fontSize, rootFontSize, out double px))
        {
            length = Px(px);
            return true;
        }
        return false;
    }

    internal static bool TryPixels(string s, double fontSize, double rootFontSize, out double px)
    {
        px = 0;
        int i = s.Length;
        while (i > 0 && char.IsAsciiLetter(s[i - 1])) i--;
        string unit = s[i..];
        if (!double.TryParse(s[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return false;
        double? factor = unit switch
        {
            "px" => 1,
            "pt" => 96.0 / 72,
            "pc" => 16,
            "in" => 96,
            "cm" => 96 / 2.54,
            "mm" => 96 / 25.4,
            "q" => 96 / 101.6,
            "em" => fontSize,
            "rem" => rootFontSize,
            "ex" or "ch" => fontSize / 2,
            "" => v == 0 ? 1 : null,
            _ => null
        };
        if (factor is null) return false;
        px = v * factor.Value;
        return true;
    }
}

/// <summary>Text decoration lines.</summary>
[Flags]
public enum CssTextDecoration
{
    /// <summary>No decoration.</summary>
    None = 0,
    /// <summary>Underline.</summary>
    Underline = 1,
    /// <summary>A line through the text.</summary>
    LineThrough = 2,
    /// <summary>A line over the text.</summary>
    Overline = 4,
}

/// <summary>Horizontal alignment of inline content.</summary>
public enum CssTextAlign
{
    /// <summary>Start (left) aligned.</summary>
    Left,
    /// <summary>Right aligned.</summary>
    Right,
    /// <summary>Centered.</summary>
    Center,
    /// <summary>Justified: the spaces of every wrapped line except the last are stretched.</summary>
    Justify,
}

/// <summary>Vertical alignment of an inline box or of a table cell's content.</summary>
public enum CssVerticalAlign
{
    /// <summary>On the parent's baseline.</summary>
    Baseline,
    /// <summary>Lowered for subscript.</summary>
    Sub,
    /// <summary>Raised for superscript.</summary>
    Super,
    /// <summary>Top of the line or cell.</summary>
    Top,
    /// <summary>Middle of the line or cell.</summary>
    Middle,
    /// <summary>Bottom of the line or cell.</summary>
    Bottom,
    /// <summary>Top of the parent's text.</summary>
    TextTop,
    /// <summary>Bottom of the parent's text.</summary>
    TextBottom,
}

/// <summary>White space handling.</summary>
public enum CssWhiteSpace
{
    /// <summary>Collapse spaces and wrap.</summary>
    Normal,
    /// <summary>Keep spaces and line breaks; do not wrap.</summary>
    Pre,
    /// <summary>Collapse spaces; do not wrap.</summary>
    NoWrap,
    /// <summary>Keep spaces and line breaks; wrap.</summary>
    PreWrap,
    /// <summary>Collapse spaces but keep line breaks; wrap.</summary>
    PreLine,
}

/// <summary>Border line styles.</summary>
public enum CssBorderStyle
{
    /// <summary>No border.</summary>
    None,
    /// <summary>A solid line.</summary>
    Solid,
    /// <summary>A dashed line.</summary>
    Dashed,
    /// <summary>A dotted line.</summary>
    Dotted,
    /// <summary>Two lines.</summary>
    Double,
    /// <summary>A 3-D style (groove, ridge, inset or outset), drawn solid.</summary>
    Beveled,
    /// <summary>Hidden: no border, winning border conflicts in collapsed tables.</summary>
    Hidden,
}

/// <summary>The display type of an element.</summary>
public enum CssDisplay
{
    /// <summary>Not rendered.</summary>
    None,
    /// <summary>A block box.</summary>
    Block,
    /// <summary>An inline box.</summary>
    Inline,
    /// <summary>An atomic inline box.</summary>
    InlineBlock,
    /// <summary>A block with a list marker.</summary>
    ListItem,
    /// <summary>A table.</summary>
    Table,
    /// <summary>A table row group (thead, tbody, tfoot).</summary>
    TableRowGroup,
    /// <summary>A table row.</summary>
    TableRow,
    /// <summary>A table cell.</summary>
    TableCell,
    /// <summary>A table caption.</summary>
    TableCaption,
}

/// <summary>One side of a border.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Style">The line style.</param>
/// <param name="Color">The colour.</param>
public readonly record struct CssBorderSide(double Width, CssBorderStyle Style, CssColor Color)
{
    /// <summary>Gets whether the side draws anything.</summary>
    public bool IsVisible => Width > 0 && Style is not CssBorderStyle.None and not CssBorderStyle.Hidden && !Color.IsTransparent;

    /// <summary>Gets the width the side takes in layout.</summary>
    public double UsedWidth => Style is CssBorderStyle.None or CssBorderStyle.Hidden ? 0 : Width;
}

/// <summary>Four values for the sides of a box, in CSS order.</summary>
/// <typeparam name="T">The value type.</typeparam>
/// <param name="Top">The top side.</param>
/// <param name="Right">The right side.</param>
/// <param name="Bottom">The bottom side.</param>
/// <param name="Left">The left side.</param>
public readonly record struct CssSides<T>(T Top, T Right, T Bottom, T Left);

/// <summary>The computed style of one element after the cascade, inheritance and unit conversion.</summary>
public sealed class ComputedStyle
{
    /// <summary>Gets the font families in preference order.</summary>
    public IReadOnlyList<string> FontFamilies { get; internal set; } = ["Segoe UI"];
    /// <summary>Gets the font size in pixels.</summary>
    public double FontSize { get; internal set; } = 16;
    /// <summary>Gets the font weight (400 normal, 700 bold).</summary>
    public int FontWeight { get; internal set; } = 400;
    /// <summary>Gets whether the font is italic or oblique.</summary>
    public bool Italic { get; internal set; }
    /// <summary>Gets the text colour.</summary>
    public CssColor Color { get; internal set; } = CssColor.Black;
    /// <summary>Gets whether the text colour was set by the content itself (inline style or a legacy attribute), which
    /// makes it a candidate for the view's contrast correction.</summary>
    public bool ColorFromContent { get; internal set; }
    /// <summary>Gets the background colour, transparent when none.</summary>
    public CssColor BackgroundColor { get; internal set; } = CssColor.Transparent;
    /// <summary>Gets the decoration lines set on this element.</summary>
    public CssTextDecoration TextDecoration { get; internal set; }
    /// <summary>Gets the decoration lines drawn on this element's text: its own and its inline ancestors'.</summary>
    public CssTextDecoration EffectiveDecoration { get; internal set; }
    /// <summary>Gets the horizontal alignment.</summary>
    public CssTextAlign TextAlign { get; internal set; }
    /// <summary>Gets the first-line indent (negative for hanging indents).</summary>
    public CssLength TextIndent { get; internal set; } = CssLength.Zero;
    /// <summary>Gets the line height in pixels, or null for the font's normal line height.</summary>
    public double? LineHeight { get; internal set; }
    /// <summary>Gets the line height multiplier when it was given as a plain number, which descendants inherit.</summary>
    internal double? LineHeightFactor { get; set; }
    /// <summary>Gets the vertical alignment.</summary>
    public CssVerticalAlign VerticalAlign { get; internal set; }
    /// <summary>Gets the white space handling.</summary>
    public CssWhiteSpace WhiteSpace { get; internal set; }
    /// <summary>Gets the margins.</summary>
    public CssSides<CssLength> Margin { get; internal set; } = new(CssLength.Zero, CssLength.Zero, CssLength.Zero, CssLength.Zero);
    /// <summary>Gets the paddings.</summary>
    public CssSides<CssLength> Padding { get; internal set; } = new(CssLength.Zero, CssLength.Zero, CssLength.Zero, CssLength.Zero);
    /// <summary>Gets the borders.</summary>
    public CssSides<CssBorderSide> Border { get; internal set; }
    /// <summary>Gets the corner radius in pixels.</summary>
    public double BorderRadius { get; internal set; }
    /// <summary>Gets the width.</summary>
    public CssLength Width { get; internal set; } = CssLength.Auto;
    /// <summary>Gets the minimum width.</summary>
    public CssLength MinWidth { get; internal set; } = CssLength.Auto;
    /// <summary>Gets the maximum width.</summary>
    public CssLength MaxWidth { get; internal set; } = CssLength.Auto;
    /// <summary>Gets the height.</summary>
    public CssLength Height { get; internal set; } = CssLength.Auto;
    /// <summary>Gets whether table borders collapse.</summary>
    public bool BorderCollapse { get; internal set; }
    /// <summary>Gets the spacing between separated table cells, in pixels.</summary>
    public double BorderSpacing { get; internal set; }
    /// <summary>Gets whether the table uses the fixed layout algorithm.</summary>
    public bool FixedTableLayout { get; internal set; }
    /// <summary>Gets the list marker type (disc, circle, square, decimal, lower-alpha, upper-alpha, lower-roman,
    /// upper-roman or none).</summary>
    public string ListStyleType { get; internal set; } = "disc";
    /// <summary>Gets whether list markers are placed inside the content.</summary>
    public bool ListStyleInside { get; internal set; }
    /// <summary>Gets the display type.</summary>
    public CssDisplay Display { get; internal set; } = CssDisplay.Inline;
    /// <summary>Gets whether a page break is requested before the element.</summary>
    public bool BreakBefore { get; internal set; }
    /// <summary>Gets whether a page break is requested after the element.</summary>
    public bool BreakAfter { get; internal set; }
    /// <summary>Gets whether breaks inside the element should be avoided.</summary>
    public bool AvoidBreakInside { get; internal set; }

    /// <summary>Gets every declaration that won the cascade, including properties the renderer ignores.</summary>
    public IReadOnlyDictionary<string, string> Declared { get; internal set; } = new Dictionary<string, string>();

    /// <summary>Gets whether the font is bold (weight 600 or more).</summary>
    public bool Bold => FontWeight >= 600;

    /// <summary>Gets whether the element generates a block-level box.</summary>
    public bool IsBlockLevel => Display is CssDisplay.Block or CssDisplay.ListItem or CssDisplay.Table or CssDisplay.TableCaption
        or CssDisplay.TableRow or CssDisplay.TableRowGroup or CssDisplay.TableCell;

    internal ComputedStyle CloneForInheritance()
    {
        return new ComputedStyle
        {
            FontFamilies = FontFamilies,
            FontSize = FontSize,
            FontWeight = FontWeight,
            Italic = Italic,
            Color = Color,
            ColorFromContent = ColorFromContent,
            TextAlign = TextAlign,
            TextIndent = TextIndent,
            LineHeight = LineHeightFactor is { } f ? null : LineHeight,
            LineHeightFactor = LineHeightFactor,
            WhiteSpace = WhiteSpace,
            BorderCollapse = BorderCollapse,
            BorderSpacing = BorderSpacing,
            ListStyleType = ListStyleType,
            ListStyleInside = ListStyleInside,
        };
    }
}
