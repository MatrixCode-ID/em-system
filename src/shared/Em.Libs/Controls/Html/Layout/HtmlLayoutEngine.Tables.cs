using Em.Controls.Html.Css;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Layout;

public sealed partial class HtmlLayoutEngine
{
    private sealed partial class Pass
    {
        private sealed class Cell
        {
            public HtmlElement Element = null!;
            public ComputedStyle Style = null!;
            public int Row, Col, RowSpan = 1, ColSpan = 1;
            public double Min, Max;
            public HtmlBlockBox? Box;
        }

        private sealed class Grid
        {
            public readonly List<HtmlElement> Captions = [];
            public readonly List<HtmlElement> Rows = [];
            public readonly List<Cell> Cells = [];
            public int Columns;
        }

        private Grid BuildGrid(HtmlElement table)
        {
            var grid = new Grid();
            var head = new List<HtmlElement>();
            var body = new List<HtmlElement>();
            var foot = new List<HtmlElement>();
            foreach (var child in table.Children.OfType<HtmlElement>())
            {
                if (styles.Resolve(child).Display == CssDisplay.None) continue;
                switch (child.Name)
                {
                    case "caption": grid.Captions.Add(child); break;
                    case "tr": body.Add(child); break;
                    case "thead": head.AddRange(child.Children.OfType<HtmlElement>().Where(r => r.Name == "tr")); break;
                    case "tfoot": foot.AddRange(child.Children.OfType<HtmlElement>().Where(r => r.Name == "tr")); break;
                    case "tbody": body.AddRange(child.Children.OfType<HtmlElement>().Where(r => r.Name == "tr")); break;
                }
            }
            grid.Rows.AddRange(head);
            grid.Rows.AddRange(body);
            grid.Rows.AddRange(foot);
            var occupied = new List<bool[]>();
            bool Occupied(int r, int c) => r < occupied.Count && c < occupied[r].Length && occupied[r][c];
            void Mark(int r, int c)
            {
                while (occupied.Count <= r) occupied.Add(new bool[Math.Max(8, grid.Columns + 8)]);
                if (c >= occupied[r].Length)
                {
                    var bigger = new bool[c + 8];
                    occupied[r].CopyTo(bigger, 0);
                    occupied[r] = bigger;
                }
                occupied[r][c] = true;
            }
            for (int r = 0; r < grid.Rows.Count; r++)
            {
                int c = 0;
                foreach (var cellEl in grid.Rows[r].Children.OfType<HtmlElement>().Where(e => e.Name is "td" or "th"))
                {
                    var s = styles.Resolve(cellEl);
                    if (s.Display == CssDisplay.None) continue;
                    while (Occupied(r, c)) c++;
                    int colSpan = Math.Clamp(int.TryParse(cellEl.GetAttribute("colspan"), out int cs) ? cs : 1, 1, 1000);
                    int rowSpan = Math.Clamp(int.TryParse(cellEl.GetAttribute("rowspan"), out int rs) ? rs : 1, 1, grid.Rows.Count - r);
                    var cell = new Cell { Element = cellEl, Style = s, Row = r, Col = c, ColSpan = colSpan, RowSpan = rowSpan };
                    grid.Cells.Add(cell);
                    for (int dr = 0; dr < rowSpan; dr++)
                        for (int dc = 0; dc < colSpan; dc++)
                            Mark(r + dr, c + dc);
                    c += colSpan;
                    grid.Columns = Math.Max(grid.Columns, c);
                }
            }
            return grid;
        }

        private double[] ColumnWidths(Grid grid, ComputedStyle style, double available, bool fixedWidth, out double tableContent)
        {
            int n = Math.Max(1, grid.Columns);
            double spacing = style.BorderCollapse ? 0 : style.BorderSpacing;
            double extras = spacing * (n + 1);
            var min = new double[n];
            var max = new double[n];
            var pct = new double[n];
            foreach (var cell in grid.Cells)
            {
                (cell.Min, cell.Max) = Intrinsic(cell.Element, cell.Style);
                if (cell.Style.Width.Kind == CssLengthKind.Pixels)
                {
                    double w = cell.Style.Width.Value + cell.Style.Padding.Left.Resolve(0) + cell.Style.Padding.Right.Resolve(0) +
                               cell.Style.Border.Left.UsedWidth + cell.Style.Border.Right.UsedWidth;
                    cell.Max = Math.Max(cell.Min, w);
                    cell.Min = Math.Max(cell.Min, Math.Min(w, cell.Max));
                }
            }
            foreach (var cell in grid.Cells.Where(c => c.ColSpan == 1))
            {
                min[cell.Col] = Math.Max(min[cell.Col], cell.Min);
                max[cell.Col] = Math.Max(max[cell.Col], cell.Max);
                if (cell.Style.Width.Kind == CssLengthKind.Percent) pct[cell.Col] = Math.Max(pct[cell.Col], cell.Style.Width.Value);
            }
            foreach (var cell in grid.Cells.Where(c => c.ColSpan > 1))
            {
                int end = Math.Min(n, cell.Col + cell.ColSpan);
                double inner = spacing * (cell.ColSpan - 1);
                double sMin = Enumerable.Range(cell.Col, end - cell.Col).Sum(i => min[i]) + inner;
                double sMax = Enumerable.Range(cell.Col, end - cell.Col).Sum(i => max[i]) + inner;
                if (cell.Min > sMin) for (int i = cell.Col; i < end; i++) min[i] += (cell.Min - sMin) / (end - cell.Col);
                if (cell.Max > sMax) for (int i = cell.Col; i < end; i++) max[i] += (cell.Max - sMax) / (end - cell.Col);
            }
            for (int i = 0; i < n; i++) max[i] = Math.Max(max[i], min[i]);

            double target;
            if (fixedWidth) target = Math.Max(available - extras, 0);
            else target = Math.Min(available - extras, max.Sum());
            target = Math.Max(target, min.Sum());

            var widths = new double[n];
            if (style.FixedTableLayout && fixedWidth)
            {
                var firstRow = grid.Cells.Where(c => c.Row == 0).ToList();
                double used = 0;
                var set = new bool[n];
                foreach (var c in firstRow.Where(c => c.ColSpan == 1 && !c.Style.Width.IsAuto))
                {
                    widths[c.Col] = c.Style.Width.Resolve(target) + c.Style.Padding.Left.Resolve(0) + c.Style.Padding.Right.Resolve(0) +
                                    c.Style.Border.Left.UsedWidth + c.Style.Border.Right.UsedWidth;
                    set[c.Col] = true;
                    used += widths[c.Col];
                }
                int rest = set.Count(x => !x);
                for (int i = 0; i < n; i++)
                    if (!set[i]) widths[i] = rest > 0 ? Math.Max(0, (target - used) / rest) : 0;
                tableContent = widths.Sum() + extras;
                return widths;
            }

            double remaining = target;
            var flexible = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (pct[i] > 0)
                {
                    widths[i] = Math.Max(min[i], target * pct[i] / 100);
                    remaining -= widths[i];
                }
                else flexible.Add(i);
            }
            remaining = Math.Max(0, remaining);
            double fMin = flexible.Sum(i => min[i]), fMax = flexible.Sum(i => max[i]);
            foreach (int i in flexible)
            {
                if (remaining >= fMax)
                    widths[i] = fMax > 0 ? max[i] + (remaining - fMax) * max[i] / fMax : remaining / flexible.Count;
                else if (remaining >= fMin && fMax > fMin)
                    widths[i] = min[i] + (max[i] - min[i]) * (remaining - fMin) / (fMax - fMin);
                else
                    widths[i] = min[i];
            }
            tableContent = widths.Sum() + extras;
            return widths;
        }

        private HtmlBlockBox BuildTable(HtmlElement table, ComputedStyle style, double x, double y, double available, CssColor background)
        {
            var grid = BuildGrid(table);
            var box = new HtmlBlockBox(table, style, HtmlBoxKind.Table) { Border = style.Border, PageBreakBefore = style.BreakBefore, PageBreakAfter = style.BreakAfter };
            var bg = style.BackgroundColor.IsTransparent ? background : style.BackgroundColor.Over(background);
            double bl = style.Border.Left.UsedWidth, br = style.Border.Right.UsedWidth, bt = style.Border.Top.UsedWidth, bb = style.Border.Bottom.UsedWidth;
            double pl = style.BorderCollapse ? 0 : style.Padding.Left.Resolve(available), pr = style.BorderCollapse ? 0 : style.Padding.Right.Resolve(available);
            double pt = style.BorderCollapse ? 0 : style.Padding.Top.Resolve(available), pb = style.BorderCollapse ? 0 : style.Padding.Bottom.Resolve(available);
            double frame = bl + br + pl + pr;
            bool fixedWidth = !style.Width.IsAuto;
            double outer = fixedWidth ? Math.Max(frame, style.Width.Resolve(available) + (style.Width.Kind == CssLengthKind.Percent ? 0 : 0)) : available;
            var widths = ColumnWidths(grid, style, outer - frame, fixedWidth, out double contentWidth);
            double spacing = style.BorderCollapse ? 0 : style.BorderSpacing;
            double tableWidth = contentWidth + frame;
            if (fixedWidth) tableWidth = Math.Max(tableWidth, outer);
            double cx = x + bl + pl, cy = y + bt + pt;

            // Captions above the grid.
            foreach (var cap in grid.Captions)
            {
                var cs = styles.Resolve(cap);
                var capBox = BuildBlock(cap, cs, HtmlBoxKind.Block, cx, cy, Math.Max(1, tableWidth - frame), bg);
                box.Children.Add(capBox);
                cy = capBox.Bounds.Bottom;
            }

            int rows = grid.Rows.Count;
            var rowHeights = new double[rows];
            var colX = new double[widths.Length + 1];
            colX[0] = cx + spacing;
            for (int i = 0; i < widths.Length; i++) colX[i + 1] = colX[i] + widths[i] + spacing;

            // First pass: lay out cells at a provisional y to measure heights.
            foreach (var cell in grid.Cells)
            {
                int end = Math.Min(widths.Length, cell.Col + cell.ColSpan);
                double left = colX[cell.Col];
                double width = colX[end] - spacing - left;
                if (style.BorderCollapse && cell.Col > 0)
                {
                    double overlap = cell.Style.Border.Left.UsedWidth;
                    left -= overlap;
                    width += overlap;
                }
                var rowBg = styles.Resolve(grid.Rows[cell.Row]).BackgroundColor;
                var cellBg = rowBg.IsTransparent ? bg : rowBg.Over(bg);
                cell.Box = BuildBlock(cell.Element, cell.Style, HtmlBoxKind.TableCell, left, 0, Math.Max(1, width), cellBg);
                if (cell.RowSpan == 1)
                    rowHeights[cell.Row] = Math.Max(rowHeights[cell.Row], cell.Box.Bounds.Height);
            }
            for (int r = 0; r < rows; r++)
            {
                var rs = styles.Resolve(grid.Rows[r]);
                if (rs.Height.Kind == CssLengthKind.Pixels) rowHeights[r] = Math.Max(rowHeights[r], rs.Height.Value);
            }
            foreach (var cell in grid.Cells.Where(c => c.RowSpan > 1))
            {
                int last = cell.Row + cell.RowSpan - 1;
                double span = Enumerable.Range(cell.Row, cell.RowSpan).Sum(i => rowHeights[i]) + spacing * (cell.RowSpan - 1);
                if (cell.Box!.Bounds.Height > span) rowHeights[last] += cell.Box.Bounds.Height - span;
            }
            var rowY = new double[rows + 1];
            rowY[0] = cy + spacing;
            for (int r = 0; r < rows; r++) rowY[r + 1] = rowY[r] + rowHeights[r] + spacing;

            // Second pass: move cells into place, stretch them to the row height and apply vertical alignment.
            foreach (var cell in grid.Cells)
            {
                var b = cell.Box!;
                double top = rowY[cell.Row];
                int lastRow = cell.Row + cell.RowSpan;
                double height = rowY[lastRow] - spacing - top;
                if (style.BorderCollapse && cell.Row > 0)
                {
                    double overlap = cell.Style.Border.Top.UsedWidth;
                    top -= overlap;
                    height += overlap;
                }
                double used = b.Bounds.Height;
                b.Offset(0, top - b.Bounds.Y);
                double free = Math.Max(0, height - used);
                double shift = cell.Style.VerticalAlign switch
                {
                    CssVerticalAlign.Middle => free / 2,
                    CssVerticalAlign.Bottom => free,
                    _ => 0
                };
                if (shift > 0)
                {
                    foreach (var l in b.Lines) l.Offset(0, shift);
                    foreach (var c in b.Children) c.Offset(0, shift);
                    b.Content = b.Content.Offset(0, shift);
                }
                b.Bounds = new HtmlRect(b.Bounds.X, top, b.Bounds.Width, height);
                box.Children.Add(b);
            }
            double gridBottom = rows > 0 ? rowY[rows] : cy + spacing;
            double contentHeight = gridBottom - (y + bt + pt);
            if (style.Height.Kind == CssLengthKind.Pixels) contentHeight = Math.Max(contentHeight, style.Height.Value);
            box.Content = new HtmlRect(x + bl + pl, y + bt + pt, tableWidth - frame, contentHeight);
            box.Bounds = new HtmlRect(x, y, tableWidth, bt + pt + contentHeight + pb + bb);
            // Lines of cells were appended in row-major order; keep the global list in visual order.
            return box;
        }

        private (double Min, double Max) TableIntrinsic(HtmlElement table, ComputedStyle style)
        {
            var grid = BuildGrid(table);
            var widths = ColumnWidths(grid, style, double.MaxValue / 4, false, out _);
            int n = Math.Max(1, grid.Columns);
            double spacing = style.BorderCollapse ? 0 : style.BorderSpacing * (n + 1);
            double frame = style.Border.Left.UsedWidth + style.Border.Right.UsedWidth +
                           (style.BorderCollapse ? 0 : style.Padding.Left.Resolve(0) + style.Padding.Right.Resolve(0));
            double min = grid.Cells.Count == 0 ? 0 : MinSum(grid, style) + spacing + frame;
            double max = widths.Sum() + spacing + frame;
            if (style.Width.Kind == CssLengthKind.Pixels)
            {
                min = Math.Max(min, style.Width.Value);
                max = Math.Max(min, style.Width.Value);
            }
            return (min, Math.Max(min, max));
        }

        private double MinSum(Grid grid, ComputedStyle style)
        {
            int n = Math.Max(1, grid.Columns);
            var min = new double[n];
            foreach (var cell in grid.Cells.Where(c => c.ColSpan == 1))
                min[cell.Col] = Math.Max(min[cell.Col], Intrinsic(cell.Element, cell.Style).Min);
            return min.Sum();
        }
    }
}
