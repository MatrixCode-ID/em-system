using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Em.Documents.Layout;
using Em.Controls.Html.Css;
using Em.Controls.Html.Editing;
using Em.Controls.Html.Layout;
using Em.Controls.Html.Model;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>Draws the laid-out fragment and turns mouse and caret movement into selection changes.</summary>
internal sealed class HtmlSurface : FrameworkElement
{
    /// <summary>The padding around the content in the view (not part of the HTML).</summary>
    public const double Padding = 16;
    private const double PaperMaxWidth = 860;
    private static readonly HtmlLayoutEngine Engine = new(WpfFontProvider.Instance);
    private readonly HtmlEditor _owner;
    private HtmlLayout? _layout;
    private double _layoutWidth = -1;
    private Point _origin;
    private bool _dragging;
    private (HtmlElement Image, int Handle, Point Start, double W, double H)? _resize;
    private Rect? _resizePreview;

    public HtmlSurface(HtmlEditor owner)
    {
        _owner = owner;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.IBeam;
        SnapsToDevicePixels = true;
        ContextMenuOpening += (_, _) => HtmlContextMenu.Prepare(owner, this);
    }

    public ScrollViewer? Scroller
    {
        get;
        set
        {
            field = value;
            // The content width follows the viewport: re-measure when the viewport size becomes known or changes.
            value?.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
            {
                if (e.ViewportWidthChange != 0) InvalidateMeasure();
            }));
        }
    }

    public HtmlLayout Layout => EnsureLayout(ViewportWidth);

    public Point Origin => _origin;

    private bool Paper => _owner.PaperView;

    public void Relayout()
    {
        _layout = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private double ViewportWidth => Scroller is { ViewportWidth: > 0 } s ? s.ViewportWidth : Math.Max(ActualWidth, 200);

    private HtmlLayout EnsureLayout(double viewport)
    {
        double contentWidth = Paper ? Math.Min(PaperMaxWidth, viewport - 2 * Padding - 64) - 2 * 32 : viewport - 2 * Padding;
        contentWidth = Math.Max(40, contentWidth);
        if (_layout is null || Math.Abs(_layoutWidth - contentWidth) > 0.5)
        {
            var options = new HtmlLayoutOptions { ContrastCorrection = _owner.IsDark && !Paper, KnownFields = _owner.KnownFields };
            _layout = Engine.Layout(_owner.Session.Document, _owner.Styles, contentWidth, options);
            _layoutWidth = contentWidth;
        }
        _origin = Paper ? new Point(Math.Max(Padding, (viewport - (contentWidth + 64)) / 2) + 32, Padding + 24) : new Point(Padding, Padding);
        return _layout;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var layout = EnsureLayout(ViewportWidth);
        double extra = Paper ? 32 + 24 : 0;
        return new Size(Math.Max(ViewportWidth, layout.ExtentWidth + _origin.X + Padding + extra), layout.Height + _origin.Y + Padding + extra);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Math.Abs(EnsureLayoutWidthFor(ViewportWidth) - _layoutWidth) > 0.5) InvalidateMeasure();
        return finalSize;
    }

    private double EnsureLayoutWidthFor(double viewport)
    {
        double contentWidth = Paper ? Math.Min(PaperMaxWidth, viewport - 2 * Padding - 64) - 64 : viewport - 2 * Padding;
        return Math.Max(40, contentWidth);
    }

    // ------------------------------------------------------------------------------------------------ rendering

    private Brush Role(string role) => TryFindResource("MatrixGrid.Brush." + role) as Brush ?? Brushes.Gray;

    private static SolidColorBrush ColorBrush(CssColor c) => HtmlPainter.ColorBrush(c);

    protected override void OnRender(DrawingContext dc)
    {
        var layout = EnsureLayout(ViewportWidth);
        var canvas = Paper ? CssColor.White : _owner.Styles.Resolve(_owner.Session.Document.Root).BackgroundColor;
        dc.DrawRectangle(Paper ? Role("SurfaceContainerHigh") : canvas.IsTransparent ? Role("SurfaceContainerLowest") : ColorBrush(canvas), null, new Rect(RenderSize));
        if (Paper)
        {
            var sheet = new Rect(_origin.X - 32, _origin.Y - 28, layout.Width + 64, Math.Max(layout.Height + 56, RenderSize.Height - _origin.Y + 28));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), null, new Rect(sheet.X + 1, sheet.Y + 2, sheet.Width, sheet.Height));
            dc.DrawRectangle(Brushes.White, null, sheet);
        }
        dc.PushTransform(new TranslateTransform(_origin.X, _origin.Y));
        new HtmlPainter(Role).DrawBox(dc, layout.Root);
        var session = _owner.Session;
        var selection = session.Selection;
        if (!selection.IsCollapsed && _owner.SelectedImage is null)
        {
            var brush = Role("StateSelected");
            foreach (var r in layout.SelectionRects(selection.Start, selection.End))
                dc.DrawRectangle(brush, null, new Rect(r.X, r.Y, r.Width, r.Height));
        }
        if (_owner.SelectedImage is { } img && layout.FindAtom(img) is { } atom)
            DrawImageSelection(dc, atom);
        if (selection.IsCollapsed && !_owner.IsReadOnly && IsKeyboardFocused && _owner.CaretOn && layout.CaretRect(selection.Focus) is { } caret)
            dc.DrawRectangle(Paper ? Brushes.Black : Role("OnSurface"), null, new Rect(caret.X, caret.Y, 1.5, caret.Height));
        if (_resizePreview is { } preview)
            dc.DrawRectangle(null, new Pen(Role("Primary"), 1) { DashStyle = DashStyles.Dash }, preview);
        dc.Pop();
    }


    private void DrawImageSelection(DrawingContext dc, HtmlAtomRun atom)
    {
        var rect = new Rect(atom.X, atom.Top, atom.Width, atom.Height);
        dc.DrawRectangle(null, new Pen(Role("Primary"), 1), rect);
        foreach (var p in Handles(rect))
            dc.DrawRectangle(Role("Primary"), new Pen(Role("SurfaceContainerLowest"), 1), new Rect(p.X - 4, p.Y - 4, 8, 8));
        var label = new FormattedText($"{Math.Round(atom.Width)} × {Math.Round(atom.Height)}", System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Role("InverseOnSurface"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var badge = new Rect(rect.Right - label.Width - 16, rect.Bottom + 8, label.Width + 16, 24);
        dc.DrawRoundedRectangle(Role("InverseSurface"), null, badge, 4, 4);
        dc.DrawText(label, new Point(badge.X + 8, badge.Y + (24 - label.Height) / 2));
    }

    private static Point[] Handles(Rect r) =>
    [
        r.TopLeft, new(r.X + r.Width / 2, r.Y), r.TopRight, new(r.Right, r.Y + r.Height / 2),
        r.BottomRight, new(r.X + r.Width / 2, r.Bottom), r.BottomLeft, new(r.X, r.Y + r.Height / 2),
    ];

    // ------------------------------------------------------------------------------------------------ mouse

    private Point ToLayout(Point p) => new(p.X - _origin.X, p.Y - _origin.Y);

    internal HtmlPosition? PositionAt(Point view)
    {
        var p = ToLayout(view);
        return EnsureLayout(ViewportWidth).HitTest(p.X, p.Y);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var layout = EnsureLayout(ViewportWidth);
        var p = ToLayout(e.GetPosition(this));
        var session = _owner.Session;
        if (_owner.SelectedImage is { } selected && layout.FindAtom(selected) is { } sa && !_owner.IsReadOnly)
        {
            var handles = Handles(new Rect(sa.X, sa.Top, sa.Width, sa.Height));
            for (int i = 0; i < handles.Length; i++)
            {
                if (Math.Abs(handles[i].X - p.X) <= 6 && Math.Abs(handles[i].Y - p.Y) <= 6)
                {
                    _resize = (selected, i, p, sa.Width, sa.Height);
                    CaptureMouse();
                    e.Handled = true;
                    return;
                }
            }
        }
        var image = layout.Lines.SelectMany(l => l.Runs).OfType<HtmlAtomRun>()
            .FirstOrDefault(a => a.Element.Name == "img" && a.Bounds.Contains(p.X, p.Y));
        if (image is not null)
        {
            _owner.SelectedImage = image.Element;
            session.Selection = new HtmlSelection(HtmlPosition.Before(image.Element), HtmlPosition.After(image.Element));
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        _owner.SelectedImage = null;
        if (layout.HitTest(p.X, p.Y) is not { } pos) return;
        if (e.ClickCount == 1 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && TryLeaveTableByClick(layout, pos, p.Y))
        {
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2 && pos.Node is HtmlText t)
        {
            int a = pos.Offset, b = pos.Offset;
            while (a > 0 && char.IsLetterOrDigit(t.Text[a - 1])) a--;
            while (b < t.Text.Length && char.IsLetterOrDigit(t.Text[b])) b++;
            session.Selection = new HtmlSelection(new HtmlPosition(t, a), new HtmlPosition(t, b));
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            session.Selection = new HtmlSelection(session.Selection.Anchor, pos);
        else
            session.Selection = HtmlSelection.Caret(pos);
        _dragging = true;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = ToLayout(e.GetPosition(this));
        if (_resize is { } r)
        {
            double dx = p.X - r.Start.X, dy = p.Y - r.Start.Y;
            double w = r.W, h = r.H;
            bool corner = r.Handle % 2 == 0;
            bool left = r.Handle is 0 or 6 or 7, top = r.Handle is 0 or 1 or 2;
            if (r.Handle is not 1 and not 5) w = Math.Max(8, r.W + (left ? -dx : dx));
            if (r.Handle is not 3 and not 7) h = Math.Max(8, r.H + (top ? -dy : dy));
            if (corner) h = w * r.H / r.W;
            var atom = _layout?.FindAtom(r.Image);
            if (atom is not null) _resizePreview = new Rect(atom.X, atom.Top, w, h);
            InvalidateVisual();
            return;
        }
        if (_dragging && e.LeftButton == MouseButtonState.Pressed && EnsureLayout(ViewportWidth).HitTest(p.X, p.Y) is { } pos)
        {
            _owner.Session.Selection = new HtmlSelection(_owner.Session.Selection.Anchor, pos);
            return;
        }
        // Cursor feedback over resize handles and pictures.
        if (_owner.SelectedImage is { } img && _layout?.FindAtom(img) is { } a)
        {
            var hs = Handles(new Rect(a.X, a.Top, a.Width, a.Height));
            int hit = Array.FindIndex(hs, h => Math.Abs(h.X - p.X) <= 6 && Math.Abs(h.Y - p.Y) <= 6);
            Cursor = hit switch { 0 or 4 => Cursors.SizeNWSE, 2 or 6 => Cursors.SizeNESW, 1 or 5 => Cursors.SizeNS, 3 or 7 => Cursors.SizeWE, _ => Cursors.IBeam };
        }
        else Cursor = Cursors.IBeam;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_resize is { } r && _resizePreview is { } preview)
        {
            _owner.Session.SetImageSize(r.Image, preview.Width, preview.Height);
            _owner.SelectedImage = r.Image.Parent is null ? null : r.Image;
        }
        _resize = null;
        _resizePreview = null;
        _dragging = false;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragging = false;
        _resize = null;
        _resizePreview = null;
    }

    // ------------------------------------------------------------------------------------------------ caret movement

    private List<HtmlPosition> CaretStops(HtmlLayout layout)
    {
        var stops = new List<HtmlPosition>();
        void Add(HtmlPosition p)
        {
            if (stops.Count == 0 || HtmlPosition.Compare(stops[^1], p) != 0) stops.Add(p);
        }
        foreach (var line in layout.Lines)
        {
            if (line.Runs.Count == 0 && line.EmptyPosition is { } ep) { Add(ep); continue; }
            foreach (var run in line.Runs)
            {
                if (run is HtmlTextRun t)
                    foreach (var o in t.SourceOffsets) Add(new HtmlPosition(t.Node, o));
                else if (run is HtmlAtomRun a)
                {
                    Add(HtmlPosition.Before(a.Element));
                    if (a.Element.Name != "br") Add(HtmlPosition.After(a.Element));
                }
            }
        }
        return stops;
    }

    internal void MoveCaret(Key key, bool extend, bool word, ref double? desiredX)
    {
        var layout = EnsureLayout(ViewportWidth);
        var session = _owner.Session;
        var focus = session.Selection.Focus;
        HtmlPosition? target = null;
        if (!extend && !session.Selection.IsCollapsed && key is Key.Left or Key.Right)
        {
            target = key == Key.Left ? session.Selection.Start : session.Selection.End;
            session.Selection = HtmlSelection.Caret(target.Value);
            return;
        }
        var stops = CaretStops(layout);
        int index = stops.FindIndex(s => HtmlPosition.Compare(s, focus) >= 0);
        if (index < 0) index = stops.Count - 1;
        var rect = layout.CaretRect(focus);
        switch (key)
        {
            case Key.Left:
                if (stops.Count > 0)
                {
                    int i = HtmlPosition.Compare(stops[Math.Max(0, index)], focus) == 0 ? index - 1 : index - 1;
                    if (word)
                        while (i > 0 && !(IsWordStart(stops, i))) i--;
                    target = stops[Math.Max(0, i)];
                }
                desiredX = null;
                break;
            case Key.Right:
                if (stops.Count > 0)
                {
                    int i = HtmlPosition.Compare(stops[Math.Max(0, index)], focus) == 0 ? index + 1 : index;
                    if (word)
                        while (i < stops.Count - 1 && !IsWordStart(stops, i)) i++;
                    target = stops[Math.Min(stops.Count - 1, i)];
                }
                desiredX = null;
                break;
            case Key.Up or Key.Down when rect is { } r:
            {
                desiredX ??= r.X;
                // Step to the next line box rather than probing a few pixels away: paragraph margins and line heights
                // taller than the caret would otherwise keep the probe on the caret's own line.
                if (AdjacentLine(layout, r, key == Key.Down) is { } line)
                    target = layout.HitTest(desiredX.Value, line.Bounds.Y + line.Bounds.Height / 2);
                else
                    target = key == Key.Up ? stops.FirstOrDefault() : stops.LastOrDefault();
                break;
            }
            case Key.PageUp or Key.PageDown when rect is { } r:
            {
                desiredX ??= r.X;
                double page = Scroller?.ViewportHeight ?? 300;
                double y = key switch
                {
                    Key.Up => r.Y - 2,
                    Key.Down => r.Bottom + 2,
                    Key.PageUp => r.Y - page,
                    _ => r.Bottom + page
                };
                if (y < 0 && key is Key.Up or Key.PageUp) target = stops.FirstOrDefault();
                else target = layout.HitTest(desiredX.Value, y);
                break;
            }
            case Key.Home:
                target = word ? stops.FirstOrDefault() : rect is { } h ? layout.HitTest(-1e6, h.Y + h.Height / 2) : null;
                desiredX = null;
                break;
            case Key.End:
                target = word ? stops.LastOrDefault() : rect is { } en ? layout.HitTest(1e6, en.Y + en.Height / 2) : null;
                desiredX = null;
                break;
        }
        if (!extend && TryLeaveTable(layout, key, focus, rect, target)) return;
        if (target is not { Node: not null } t) return;
        session.Selection = extend ? new HtmlSelection(session.Selection.Anchor, t) : HtmlSelection.Caret(t);
    }

    /// <summary>Finds the line box directly above or below the caret: the caret's own line is the one its middle falls in
    /// (nearest horizontally when several do), and the adjacent line is the closest one entirely above or below it.</summary>
    private static HtmlLine? AdjacentLine(HtmlLayout layout, HtmlRect caret, bool down)
    {
        double cy = caret.Y + caret.Height / 2;
        static double Dx(HtmlRect b, double x) => x < b.X ? b.X - x : x > b.Right ? x - b.Right : 0;
        HtmlLine? current = null;
        foreach (var line in layout.Lines)
            if (cy >= line.Bounds.Y && cy < line.Bounds.Bottom && (current is null || Dx(line.Bounds, caret.X) < Dx(current.Bounds, caret.X)))
                current = line;
        double top = current?.Bounds.Y ?? caret.Y, bottom = current?.Bounds.Bottom ?? caret.Bottom;
        HtmlLine? best = null;
        double bestEdge = 0, bestDx = 0;
        foreach (var line in layout.Lines)
        {
            if (line == current) continue;
            var b = line.Bounds;
            if (down ? b.Y < bottom - 0.5 : b.Bottom > top + 0.5) continue;
            double edge = down ? b.Y : -b.Bottom, dx = Dx(b, caret.X);
            if (best is null || edge < bestEdge - 0.5 || Math.Abs(edge - bestEdge) <= 0.5 && dx < bestDx)
            {
                best = line;
                bestEdge = edge;
                bestDx = dx;
            }
        }
        return best;
    }

    /// <summary>Arrow keys that cannot move past the edge of a table or quote that is the first or last element (or touches
    /// another one) start a new paragraph beside it, so the caret can always leave it.</summary>
    private bool TryLeaveTable(HtmlLayout layout, Key key, HtmlPosition focus, HtmlRect? from, HtmlPosition? target)
    {
        if (key is not (Key.Up or Key.Down or Key.Left or Key.Right)) return false;
        if (HtmlTree.Ancestor(HtmlTree.Normalize(focus).Node, HtmlSession.IsLeavableBlock) is null) return false;
        bool after = key is Key.Down or Key.Right;
        bool stuck;
        if (target is not { Node: not null } t) stuck = true;
        else if (key is Key.Left or Key.Right)
            stuck = after ? HtmlPosition.Compare(t, focus) <= 0 : HtmlPosition.Compare(t, focus) >= 0;
        else
            stuck = from is not { } a || layout.CaretRect(t) is not { } b || (after ? b.Y <= a.Y + 0.5 : b.Y >= a.Y - 0.5);
        return stuck && _owner.Session.LeaveBlock(after).Accepted;
    }

    /// <summary>A plain click above or below a table or quote that is the first or last element starts a new paragraph
    /// there. With nested blocks, the outermost block the click is outside of is left.</summary>
    private bool TryLeaveTableByClick(HtmlLayout layout, HtmlPosition pos, double y)
    {
        var node = HtmlTree.Normalize(pos).Node;
        HtmlElement? container = null;
        bool after = false;
        foreach (var a in node.Ancestors().Where(HtmlSession.IsLeavableBlock))
        {
            var box = layout.Root.Descendants().FirstOrDefault(b => b.Element == a);
            if (box is null) continue;
            bool below = y > box.Bounds.Y + box.Bounds.Height, above = y < box.Bounds.Y;
            if (!below && !above) break;
            if (!HtmlSession.IsClosedSide(a, below)) continue;
            container = a;
            after = below;
        }
        if (container is null) return false;
        var session = _owner.Session;
        session.Selection = HtmlSelection.Caret(pos);
        return session.LeaveBlock(container, after).Accepted;
    }

    private static bool IsWordStart(List<HtmlPosition> stops, int i)
    {
        if (stops[i].Node is not HtmlText t || i == 0) return true;
        int o = stops[i].Offset;
        if (o == 0 || o >= t.Text.Length) return true;
        return !char.IsLetterOrDigit(t.Text[o - 1]) && char.IsLetterOrDigit(t.Text[o]);
    }

    internal void RevealCaret()
    {
        if (Scroller is null || _layout is null) return;
        if (_layout.CaretRect(_owner.Session.Selection.Focus) is not { } r) return;
        var rect = new Rect(r.X + _origin.X - 8, r.Y + _origin.Y - 4, 16, r.Height + 8);
        BringIntoView(rect);
    }
}
