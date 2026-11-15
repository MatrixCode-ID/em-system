using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>Formats a fragment for the Source view: top-level blocks start on their own lines. Whitespace between blocks
/// is not content, so the formatting does not change the fragment when it is parsed back.</summary>
internal static class HtmlSourceFormatter
{
    public static string Format(string html)
    {
        var doc = HtmlParser.Parse(html);
        var sb = new StringBuilder();
        foreach (var node in doc.Root.Children)
        {
            if (sb.Length > 0 && node is HtmlElement e && HtmlTags.IsBlock(e.Name)) sb.Append('\n');
            sb.Append(Em.Controls.Html.IO.HtmlSerializer.Serialize(node));
        }
        return sb.ToString();
    }
}

/// <summary>The Source view: a monospace text box whose text is drawn transparent over a coloured copy with line
/// numbers, so the colouring needs no rich text control and no new dependency.</summary>
internal sealed class HtmlSourceView : System.Windows.Controls.Grid
{
    private static readonly Regex Tokens = new(@"(<!--.*?-->)|(</?[A-Za-z][A-Za-z0-9:-]*)|(\s[A-Za-z_:][A-Za-z0-9_:.-]*)(?=\s*=)|(""[^""]*""|'[^']*')|(/?>)|(&[#A-Za-z0-9]+;)",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private readonly HtmlEditor _owner;
    private readonly TextBox _box;
    private readonly ColoredText _colors;
    public const double Gutter = 52;

    public HtmlSourceView(HtmlEditor owner)
    {
        _owner = owner;
        _colors = new ColoredText(this) { IsHitTestVisible = false };
        _box = new TextBox
        {
            AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"),
            FontSize = 13, Foreground = Brushes.Transparent, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(Gutter + 8, 12, 12, 12), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, MinHeight = 0,
            Height = double.NaN, MaxHeight = double.PositiveInfinity, Margin = new Thickness(0),
        };
        // A themed TextBox template could center or pad the text; the overlay needs a plain, top-aligned box.
        _box.Template = PlainTemplate();
        _box.SetResourceReference(TextBox.CaretBrushProperty, "MatrixGrid.Brush.OnSurface");
        _box.SetResourceReference(TextBox.SelectionBrushProperty, "MatrixGrid.Brush.Primary");
        System.Windows.Automation.AutomationProperties.SetName(_box, "HTML source");
        _box.TextChanged += (_, _) => _colors.InvalidateVisual();
        _box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => _colors.InvalidateVisual()));
        Material.Paint(this, BackgroundProperty, "SurfaceContainerLowest");
        Children.Add(_colors);
        Children.Add(_box);
    }

    private static ControlTemplate PlainTemplate()
    {
        var template = new ControlTemplate(typeof(TextBox));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(ScrollViewer.FocusableProperty, false);
        host.SetValue(MarginProperty, new Thickness(0));
        template.VisualTree = host;
        return template;
    }

    public string Text { get => _box.Text; set => _box.Text = value; }
    public bool IsReadOnly { get => _box.IsReadOnly; set => _box.IsReadOnly = value; }
    internal TextBox Box => _box;

    public void FocusEditor() => Dispatcher.BeginInvoke(() => _box.Focus());
    public void Undo() => _box.Undo();
    public void Redo() => _box.Redo();
    public void Copy() => _box.Copy();
    public void SelectAll() => _box.SelectAll();

    public void Find(string query, bool backwards)
    {
        if (query.Length == 0) return;
        int from = backwards ? _box.SelectionStart - 1 : _box.SelectionStart + _box.SelectionLength;
        int at = backwards ? (from < 0 ? -1 : _box.Text.LastIndexOf(query, Math.Max(0, from), StringComparison.OrdinalIgnoreCase))
            : _box.Text.IndexOf(query, Math.Min(from, _box.Text.Length), StringComparison.OrdinalIgnoreCase);
        if (at < 0) at = backwards ? _box.Text.LastIndexOf(query, StringComparison.OrdinalIgnoreCase) : _box.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return;
        _box.Select(at, query.Length);
        _box.Focus();
    }

    /// <summary>Splits source text into coloured token kinds: 0 text, 1 comment, 2 tag, 3 attribute, 4 value, 5 bracket, 6 entity.</summary>
    internal static IEnumerable<(int Start, int Length, int Kind)> Tokenize(string text)
    {
        foreach (Match m in Tokens.Matches(text))
            for (int g = 1; g <= 6; g++)
                if (m.Groups[g].Success)
                {
                    yield return (m.Groups[g].Index, m.Groups[g].Length, g);
                    break;
                }
    }

    private sealed class ColoredText(HtmlSourceView view) : FrameworkElement
    {
        private int _retries;

        /// <summary>Finds where the first character of the text would be drawn. The text box only lays out the lines in
        /// view, so the position is measured on the first visible line and moved up by the lines scrolled out of view.</summary>
        private static bool TryGetOrigin(TextBox box, out Point topLeft, out double lineHeight)
        {
            topLeft = default;
            lineHeight = box.FontFamily.LineSpacing * box.FontSize;
            try
            {
                int line = box.GetFirstVisibleLineIndex();
                if (line < 0) return false;
                int index = box.GetCharacterIndexFromLineIndex(line);
                if (index < 0) return false;
                var rect = box.GetRectFromCharacterIndex(index);
                if (rect.IsEmpty) return false;
                topLeft = new Point(rect.X, rect.Y - line * lineHeight);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            var box = view._box;
            Brush R(string role) => TryFindResource("MatrixGrid.Brush." + role) as Brush ?? Brushes.Gray;
            dc.DrawRectangle(R("SurfaceContainerLow"), null, new Rect(0, 0, Gutter, ActualHeight));
            var text = box.Text;
            if (text.Length == 0) return;
            if (!TryGetOrigin(box, out var first, out double lineHeight))
            {
                // The text box has no layout yet (for example while the text is changing): draw again once it has one.
                if (_retries++ < 5) Dispatcher.InvokeAsync(InvalidateVisual, System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }
            _retries = 0;
            var origin = box.TranslatePoint(first, this);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var typeface = new Typeface(box.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, box.FontSize, R("OnSurface"), dpi);
            string[] roles = ["OnSurface", "OnSurfaceVariant", "Primary", "OnTertiaryContainer", "Success", "Primary", "Error"];
            foreach (var (start, length, kind) in Tokenize(text))
                formatted.SetForegroundBrush(R(roles[kind]), start, length);
            dc.PushClip(new RectangleGeometry(new Rect(Gutter, 0, Math.Max(0, ActualWidth - Gutter), ActualHeight)));
            dc.DrawText(formatted, origin);
            dc.Pop();
            int lines = text.Count(c => c == '\n') + 1;
            var numberBrush = R("OnSurfaceVariant");
            for (int i = 0; i < lines; i++)
            {
                double y = origin.Y + i * lineHeight;
                if (y < -lineHeight || y > ActualHeight) continue;
                var n = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, numberBrush, dpi);
                dc.DrawText(n, new Point(Gutter - 8 - n.Width, y + (lineHeight - n.Height) / 2));
            }
        }
    }
}
