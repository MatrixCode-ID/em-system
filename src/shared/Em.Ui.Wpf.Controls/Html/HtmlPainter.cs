using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Em.Documents.Layout;
using Em.Controls.Html.Css;
using Em.Controls.Html.Layout;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>Draws laid-out HTML boxes, runs, borders and pictures; shared by the editor surface and read-only HTML
/// cells of the grid.</summary>
/// <param name="role">Resolves a MatrixGrid palette role, such as Outline or ErrorContainer, to a brush.</param>
internal sealed class HtmlPainter(Func<string, Brush> role)
{
    private static readonly ConditionalWeakTable<byte[], BitmapSource?> Bitmaps = new();

    private Brush Role(string name) => role(name);

    internal static SolidColorBrush ColorBrush(CssColor c)
    {
        var b = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public void DrawBox(DrawingContext dc, HtmlBlockBox box)
    {
        var b = box.Bounds;
        if (!box.Style.BackgroundColor.IsTransparent && box.Element?.Name != "body")
        {
            var rect = new Rect(b.X, b.Y, b.Width, b.Height);
            double r = box.Style.BorderRadius;
            if (r > 0) dc.DrawRoundedRectangle(ColorBrush(box.Style.BackgroundColor), null, rect, r, r);
            else dc.DrawRectangle(ColorBrush(box.Style.BackgroundColor), null, rect);
        }
        DrawBorders(dc, box);
        if (box.PageBreakBefore)
            dc.DrawLine(new Pen(Role("Outline"), 1) { DashStyle = DashStyles.Dash }, new Point(b.X, b.Y - 2), new Point(b.Right, b.Y - 2));
        if (box.PageBreakAfter)
            dc.DrawLine(new Pen(Role("Outline"), 1) { DashStyle = DashStyles.Dash }, new Point(b.X, b.Bottom + 2), new Point(b.Right, b.Bottom + 2));
        if (box.Marker is not null && !box.MarkerGlyphs.IsDefaultOrEmpty)
            DrawGlyphs(dc, box.Style, box.MarkerGlyphs, box.MarkerX, box.MarkerBaseline, TextColor(box.Style.Color, box.Style.ColorFromContent), 0);
        foreach (var line in box.Lines)
            foreach (var run in line.Runs)
                DrawRun(dc, run);
        foreach (var child in box.Children)
            DrawBox(dc, child);
    }

    private CssColor TextColor(CssColor color, bool fromContent) => color;

    private void DrawBorders(DrawingContext dc, HtmlBlockBox box)
    {
        var b = box.Bounds;
        var s = box.Border;
        if (box.Style.BorderRadius > 0 && s.Top.IsVisible && s.Top == s.Left && s.Top == s.Right && s.Top == s.Bottom)
        {
            double w = s.Top.Width;
            dc.DrawRoundedRectangle(null, Pen(s.Top), new Rect(b.X + w / 2, b.Y + w / 2, b.Width - w, b.Height - w), box.Style.BorderRadius, box.Style.BorderRadius);
            return;
        }
        void Side(CssBorderSide side, Point a, Point c)
        {
            if (!side.IsVisible) return;
            dc.DrawLine(Pen(side), a, c);
        }
        Side(s.Top, new(b.X, b.Y + s.Top.Width / 2), new(b.Right, b.Y + s.Top.Width / 2));
        Side(s.Bottom, new(b.X, b.Bottom - s.Bottom.Width / 2), new(b.Right, b.Bottom - s.Bottom.Width / 2));
        Side(s.Left, new(b.X + s.Left.Width / 2, b.Y), new(b.X + s.Left.Width / 2, b.Bottom));
        Side(s.Right, new(b.Right - s.Right.Width / 2, b.Y), new(b.Right - s.Right.Width / 2, b.Bottom));
    }

    private static Pen Pen(CssBorderSide side)
    {
        var pen = new Pen(ColorBrush(side.Color), side.Width);
        if (side.Style == CssBorderStyle.Dashed) pen.DashStyle = DashStyles.Dash;
        else if (side.Style == CssBorderStyle.Dotted) pen.DashStyle = DashStyles.Dot;
        pen.Freeze();
        return pen;
    }

    private void DrawRun(DrawingContext dc, HtmlRun run)
    {
        if (!run.Background.IsTransparent && run is HtmlTextRun)
            dc.DrawRectangle(ColorBrush(run.Background), null, new Rect(run.X, run.Top, run.Width, run.Height));
        switch (run)
        {
            case HtmlTextRun t:
            {
                DrawGlyphs(dc, t.Style, t.Glyphs, t.X, t.Baseline, t.Color, t.SpaceStretch, t.Text);
                var deco = t.Style.EffectiveDecoration;
                if (deco != CssTextDecoration.None)
                {
                    var pen = new Pen(ColorBrush(t.Color), Math.Max(1, t.FontSize / 14));
                    double width = t.Width;
                    int trimmed = t.Text.TrimEnd().Length;
                    if (trimmed < t.Text.Length) width = t.CaretOffsets[trimmed];
                    if (deco.HasFlag(CssTextDecoration.Underline))
                        dc.DrawLine(pen, new Point(t.X, t.Baseline + t.FontSize * 0.12), new Point(t.X + width, t.Baseline + t.FontSize * 0.12));
                    if (deco.HasFlag(CssTextDecoration.LineThrough))
                        dc.DrawLine(pen, new Point(t.X, t.Baseline - t.FontSize * 0.3), new Point(t.X + width, t.Baseline - t.FontSize * 0.3));
                    if (deco.HasFlag(CssTextDecoration.Overline))
                        dc.DrawLine(pen, new Point(t.X, t.Top), new Point(t.X + width, t.Top));
                }
                break;
            }
            case HtmlAtomRun a when a.Element.Name == "img":
            {
                var rect = new Rect(a.X, a.Top, a.Width, a.Height);
                if (a.ImageData is { } data && Bitmap(data) is { } bitmap)
                    dc.DrawImage(bitmap, rect);
                else
                {
                    dc.DrawRectangle(Role("TertiaryContainer"), null, rect);
                    var icon = Material.Icon("Image");
                    _ = icon;
                    dc.DrawRectangle(null, new Pen(Role("Outline"), 1) { DashStyle = DashStyles.Dash }, rect);
                }
                break;
            }
            case HtmlAtomRun a when a.Caption is not null:
            {
                var rect = new Rect(a.X, a.Top, a.Width, a.Height);
                double radius = Math.Max(2, a.Style.BorderRadius);
                if (a.IsInvalidField)
                    dc.DrawRoundedRectangle(Role("ErrorContainer"), new Pen(Role("Error"), 1) { DashStyle = DashStyles.Dash }, rect, radius, radius);
                else if (!a.Background.IsTransparent)
                    dc.DrawRoundedRectangle(ColorBrush(a.Background), null, rect, radius, radius);
                var color = a.IsInvalidField ? ResourceColor("OnErrorContainer", a.Color) : a.Color;
                DrawGlyphs(dc, a.Style, a.CaptionGlyphs, a.X + a.PaddingLeft, a.Baseline, color, 0);
                break;
            }
        }
    }

    private CssColor ResourceColor(string role, CssColor fallback) =>
        Role(role) is SolidColorBrush b ? new CssColor(b.Color.R, b.Color.G, b.Color.B, b.Color.A) : fallback;

    private static void DrawGlyphs(DrawingContext dc, ComputedStyle style, System.Collections.Immutable.ImmutableArray<PositionedGlyph> glyphs,
        double x, double baseline, CssColor color, double stretch, string? text = null)
    {
        if (glyphs.IsDefaultOrEmpty) return;
        var measurer = WpfFontProvider.Instance.Resolve(style.FontFamilies.Count > 0 ? style.FontFamilies[0] : null, style.Bold, style.Italic);
        GlyphTypeface face;
        if (measurer is TrueTypeMeasurer tt) face = WpfFontProvider.GlyphFace(tt.Face == Em.Documents.Fonts.TrueTypeFace.Default ? null : tt.Face, tt.SyntheticBold, tt.SyntheticItalic);
        else face = WpfFontProvider.GlyphFace(null, style.Bold, style.Italic);
        var ids = new ushort[glyphs.Length];
        var advances = new double[glyphs.Length];
        for (int i = 0; i < glyphs.Length; i++)
        {
            ids[i] = glyphs[i].Id;
            advances[i] = glyphs[i].Advance + (stretch > 0 && glyphs[i].Unicode == ' ' ? stretch : 0);
        }
        // Trailing hanging spaces of a justified line keep their natural width.
        if (stretch > 0 && text is not null)
            for (int i = glyphs.Length - 1; i >= 0 && glyphs[i].Unicode == ' '; i--)
                advances[i] = glyphs[i].Advance;
        try
        {
            var run = new GlyphRun(face, 0, false, style.FontSize, 1, ids, new Point(x, baseline), advances, null, null, null, null, null, null);
            dc.DrawGlyphRun(ColorBrush(color), run);
        }
        catch (ArgumentException) { }
    }

    private static BitmapSource? Bitmap(byte[] data)
    {
        return Bitmaps.GetValue(data, bytes =>
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or InvalidOperationException or FileFormatException)
            {
                return null;
            }
        });
    }
}
