using System.Windows;
using System.Windows.Media;
using Em.Controls.Html.Css;
using Em.Controls.Html.Layout;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>
/// A light, read-only view of an HTML fragment, for showing many fragments at once (report designer canvases, cards,
/// previews). It uses the parser, CSS cascade, layout and painter of <see cref="HtmlEditor"/>, so a fragment looks the
/// same in both, but it has no caret, selection, toolbar, undo, timers or keyboard focus. The content is laid out at the
/// arranged width divided by <see cref="Zoom"/>, drawn as vector glyphs (so any render transform keeps it sharp) and
/// clipped to the control bounds. <see cref="ContentHeight"/> reports the height the whole content needs.
/// </summary>
public sealed class HtmlView : FrameworkElement
{
    private static readonly HtmlLayoutEngine Engine = new(WpfFontProvider.Instance);

    /// <summary>Identifies <see cref="HtmlSource"/>.</summary>
    public static readonly DependencyProperty HtmlSourceProperty = DependencyProperty.Register(nameof(HtmlSource), typeof(string),
        typeof(HtmlView), new PropertyMetadata(null, (d, _) => ((HtmlView)d).SourceChanged()));
    /// <summary>Identifies <see cref="Css"/>.</summary>
    public static readonly DependencyProperty CssProperty = DependencyProperty.Register(nameof(Css), typeof(string),
        typeof(HtmlView), new PropertyMetadata(null, (d, _) => ((HtmlView)d).StylesChanged()));
    /// <summary>Identifies <see cref="LightBaseCss"/>.</summary>
    public static readonly DependencyProperty LightBaseCssProperty = DependencyProperty.Register(nameof(LightBaseCss), typeof(string),
        typeof(HtmlView), new PropertyMetadata(HtmlBaseCss.Light, (d, _) => ((HtmlView)d).StylesChanged()));
    /// <summary>Identifies <see cref="DarkBaseCss"/>.</summary>
    public static readonly DependencyProperty DarkBaseCssProperty = DependencyProperty.Register(nameof(DarkBaseCss), typeof(string),
        typeof(HtmlView), new PropertyMetadata(HtmlBaseCss.Dark, (d, _) => ((HtmlView)d).StylesChanged()));
    /// <summary>Identifies <see cref="PaperView"/>.</summary>
    public static readonly DependencyProperty PaperViewProperty = DependencyProperty.Register(nameof(PaperView), typeof(bool),
        typeof(HtmlView), new PropertyMetadata(false, (d, _) => ((HtmlView)d).StylesChanged()));
    /// <summary>Identifies <see cref="Zoom"/>.</summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(nameof(Zoom), typeof(double),
        typeof(HtmlView), new PropertyMetadata(1.0, (d, _) => ((HtmlView)d).Relayout()), v => v is double z && double.IsFinite(z) && z > 0);
    private static readonly DependencyPropertyKey ContentHeightKey = DependencyProperty.RegisterReadOnly(nameof(ContentHeight), typeof(double),
        typeof(HtmlView), new PropertyMetadata(0.0));
    /// <summary>Identifies the read-only <see cref="ContentHeight"/>.</summary>
    public static readonly DependencyProperty ContentHeightProperty = ContentHeightKey.DependencyProperty;
    private static readonly DependencyProperty PaletteSurfaceProperty = DependencyProperty.Register("PaletteSurface",
        typeof(Brush), typeof(HtmlView), new PropertyMetadata(null, (d, _) => ((HtmlView)d).StylesChanged()));

    private HtmlDocument? _document;
    private HtmlStyleResolver? _styles;
    private HtmlLayout? _layout;
    private double _layoutWidth = -1;

    /// <summary>Creates the view. It is not focusable and keeps no timers.</summary>
    public HtmlView()
    {
        Focusable = false;
        SnapsToDevicePixels = false;
        // Follows the palette of the parent, like the editor: a palette change restyles the view.
        SetResourceReference(PaletteSurfaceProperty, GridTheme.SurfaceKey);
    }

    /// <summary>Gets or sets the HTML fragment to show. It is sanitized like the editor content; null is empty.</summary>
    public string? HtmlSource { get => (string?)GetValue(HtmlSourceProperty); set => SetValue(HtmlSourceProperty, value); }
    /// <summary>Gets or sets the consumer stylesheet, applied after the base CSS and before inline styles.</summary>
    public string? Css { get => (string?)GetValue(CssProperty); set => SetValue(CssProperty, value); }
    /// <summary>Gets or sets the base CSS used in the light theme and the paper view.</summary>
    public string? LightBaseCss { get => (string?)GetValue(LightBaseCssProperty); set => SetValue(LightBaseCssProperty, value); }
    /// <summary>Gets or sets the base CSS used in the dark theme.</summary>
    public string? DarkBaseCss { get => (string?)GetValue(DarkBaseCssProperty); set => SetValue(DarkBaseCssProperty, value); }
    /// <summary>Gets or sets whether the content is shown as it prints: always with <see cref="LightBaseCss"/> and no
    /// contrast correction, whatever the theme. Use it when the view sits on white paper.</summary>
    public bool PaperView { get => (bool)GetValue(PaperViewProperty); set => SetValue(PaperViewProperty, value); }
    /// <summary>Gets or sets how many control units one CSS pixel takes. The content is laid out at the control width
    /// divided by the zoom and drawn scaled by it, so a host whose units are not DIPs (for example millimetres on a
    /// report page) shows the content at its physical size. Must be finite and greater than zero; the default is 1.</summary>
    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    /// <summary>Gets the height the whole content needs at the current width, in control units (CSS pixels times
    /// <see cref="Zoom"/>). It can exceed the control height; the view clips the rest.</summary>
    public double ContentHeight { get => (double)GetValue(ContentHeightProperty); private set => SetValue(ContentHeightKey, value); }

    /// <summary>Gets the current layout, for tests; null before the first measure.</summary>
    internal HtmlLayout? Layout => _layout;

    /// <summary>Lays out an HTML fragment without a control and returns the height it needs at a width, in CSS pixels,
    /// with the light base CSS. Useful for measuring content that is not on screen.</summary>
    /// <param name="html">The fragment.</param>
    /// <param name="width">The available width in CSS pixels.</param>
    /// <param name="css">An optional consumer stylesheet.</param>
    /// <returns>The content height in CSS pixels.</returns>
    public static double MeasureHeight(string? html, double width, string? css = null)
    {
        var styles = new HtmlStyleResolver(HtmlBaseCss.Light, css, CssColorScheme.Light);
        return Engine.Layout(HtmlParser.Parse(html), styles, Math.Max(1, width)).Height;
    }

    private bool Dark => !PaperView && GridTheme.IsDark(this);

    private void SourceChanged()
    {
        _document = null;
        Relayout();
    }

    private void StylesChanged()
    {
        _styles = null;
        Relayout();
    }

    private void Relayout()
    {
        _layout = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == GridTheme.ModeProperty) StylesChanged();
    }

    private HtmlLayout EnsureLayout(double width)
    {
        double layoutWidth = Math.Max(1, width / Zoom);
        if (_layout is not null && Math.Abs(_layoutWidth - layoutWidth) <= 0.01)
            return _layout;
        _document ??= HtmlParser.Parse(HtmlSource);
        _styles ??= new HtmlStyleResolver(Dark ? DarkBaseCss : LightBaseCss, Css, Dark ? CssColorScheme.Dark : CssColorScheme.Light);
        _layout = Engine.Layout(_document, _styles, layoutWidth, new HtmlLayoutOptions { ContrastCorrection = Dark });
        _layoutWidth = layoutWidth;
        ContentHeight = _layout.Height * Zoom;
        return _layout;
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : IntrinsicWidth();
        var layout = EnsureLayout(width);
        double height = layout.Height * Zoom;
        return new Size(width, double.IsFinite(availableSize.Height) ? Math.Min(height, availableSize.Height) : height);
    }

    private double IntrinsicWidth()
    {
        _document ??= HtmlParser.Parse(HtmlSource);
        _styles ??= new HtmlStyleResolver(Dark ? DarkBaseCss : LightBaseCss, Css, Dark ? CssColorScheme.Dark : CssColorScheme.Light);
        return Math.Ceiling(Engine.MeasureIntrinsic(_document, _styles).Max + 1) * Zoom;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        EnsureLayout(finalSize.Width);
        return finalSize;
    }

    private Brush Role(string role) => TryFindResource("MatrixGrid.Brush." + role) as Brush ?? Brushes.Gray;

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        var layout = EnsureLayout(RenderSize.Width);
        drawingContext.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        drawingContext.PushTransform(new ScaleTransform(Zoom, Zoom));
        new HtmlPainter(Role).DrawBox(drawingContext, layout.Root);
        drawingContext.Pop();
        drawingContext.Pop();
    }
}
