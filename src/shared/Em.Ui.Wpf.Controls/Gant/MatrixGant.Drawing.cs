using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Em.Controls.Gant;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixGant
{
    private const double BarHeight = 14;

    /// <summary>Draws the shared visible rows, dates, tasks and dependency links.</summary>
    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        context.DrawRectangle(Background, null, new Rect(RenderSize));
        if (BodyWidth < 80 || BodyHeight <= 0)
            return;

        var grid = new Pen(Role("OutlineVariant"), 1);
        double bottom = HeaderHeight + BodyHeight;
        double split = ListWidth;
        context.DrawRectangle(Role("SurfaceContainerLow"), null, new Rect(0, 0, BodyWidth, HeaderHeight));
        context.PushClip(new RectangleGeometry(new Rect(0, 0, split, HeaderHeight)));
        context.DrawText(Text(NameHeader ?? string.Empty, Math.Max(1, NameWidth - 20), bold: true), new Point(12, 11));
        double columnLeft = NameWidth;
        foreach (var column in ExtraColumns)
        {
            double width = ColumnWidth(column);
            if (column is not null && columnLeft < split)
                DrawCell(context, column.Header, column.Alignment, columnLeft, 0, width, HeaderHeight, bold: true);
            columnLeft += width;
        }
        context.Pop();
        context.DrawLine(grid, new Point(0, HeaderHeight), new Point(BodyWidth, HeaderHeight));
        var (first, end) = VisibleRange();
        var rowsClip = new Rect(0, HeaderHeight, BodyWidth, BodyHeight);
        context.PushClip(new RectangleGeometry(rowsClip));
        for (int row = first; row < end; row++)
        {
            double top = RowTop(row);
            if (rows[row].Task.Id == SelectedTaskId)
            {
                context.DrawRectangle(Role("SecondaryContainer"), null, new Rect(0, top, BodyWidth, RowHeight));
                context.DrawRectangle(Role("Primary"), null, new Rect(0, top, 4, RowHeight));
            }
            context.DrawLine(grid, new Point(0, top + RowHeight), new Point(BodyWidth, top + RowHeight));
        }
        context.Pop();

        context.PushClip(new RectangleGeometry(new Rect(split, 0, TimelineWidth, bottom)));
        DrawRuler(context, grid);
        context.Pop();

        context.PushClip(new RectangleGeometry(new Rect(split, HeaderHeight, TimelineWidth, BodyHeight)));
        DrawLinks(context, first, end);
        for (int row = first; row < end; row++)
            DrawTask(context, rows[row], RowTop(row) + RowHeight / 2);
        DrawTodayLine(context);
        context.Pop();
        DrawTodayLabel(context);

        context.PushClip(new RectangleGeometry(new Rect(0, HeaderHeight, split, BodyHeight)));
        for (int row = first; row < end; row++)
        {
            DrawName(context, rows[row], RowTop(row));
            DrawColumnCells(context, rows[row], RowTop(row));
        }
        context.Pop();
        DrawColumnSeparators(context, grid, bottom);
        DrawSummary(context, grid, bottom);
        double frameBottom = bottom + FooterHeight;
        context.DrawLine(grid, new Point(split, 0), new Point(split, frameBottom));
        if (IsKeyboardFocused)
            context.DrawRectangle(null, new Pen(Role("Primary"), 1), new Rect(.5, .5, BodyWidth - 1, frameBottom - 1));
    }

    private void DrawCell(DrawingContext context, string? value, GantColumnAlignment alignment, double left, double top,
        double width, double height, bool bold = false)
    {
        if (string.IsNullOrEmpty(value) || width <= 16)
            return;
        var text = Text(value, width - 16, bold);
        double x = alignment switch
        {
            GantColumnAlignment.Right => left + width - 8 - text.WidthIncludingTrailingWhitespace,
            GantColumnAlignment.Center => left + (width - text.WidthIncludingTrailingWhitespace) / 2,
            _ => left + 8
        };
        context.DrawText(text, new Point(Math.Max(left + 8, x), top + (height - text.Height) / 2));
    }

    private void DrawColumnCells(DrawingContext context, GantRow row, double top)
    {
        double left = NameWidth, split = ListWidth;
        foreach (var column in ExtraColumns)
        {
            double width = ColumnWidth(column);
            if (left >= split)
                break;
            if (column is not null)
                DrawCell(context, column.GetText(row), column.Alignment, left, top, width, RowHeight, row.IsSummary);
            left += width;
        }
    }

    private void DrawColumnSeparators(DrawingContext context, Pen grid, double bottom)
    {
        double left = NameWidth, split = ListWidth, end = bottom + FooterHeight;
        foreach (var column in ExtraColumns)
        {
            if (left >= split)
                break;
            context.DrawLine(grid, new Point(left, 0), new Point(left, end));
            left += ColumnWidth(column);
        }
    }

    private string?[] SummaryTexts()
    {
        if (summaryTexts is { } cached)
            return cached;
        var columns = ExtraColumns;
        var texts = new string?[columns.Count];
        if (Project is { } project)
        {
            var leaves = project.LeafRows;
            for (int i = 0; i < texts.Length; i++)
                texts[i] = columns[i]?.GetSummary(leaves);
        }
        return summaryTexts = texts;
    }

    private void DrawSummary(DrawingContext context, Pen grid, double bottom)
    {
        if (FooterHeight <= 0)
            return;
        double split = ListWidth;
        var area = new Rect(0, bottom, BodyWidth, FooterHeight);
        context.DrawRectangle(Role("SurfaceContainerLow"), null, area);
        context.DrawLine(grid, new Point(0, bottom), new Point(BodyWidth, bottom));
        context.DrawLine(grid, new Point(0, area.Bottom), new Point(BodyWidth, area.Bottom));
        context.PushClip(new RectangleGeometry(new Rect(0, bottom, split, FooterHeight)));
        DrawCell(context, TotalSummaryCaption, GantColumnAlignment.Left, 4, bottom, NameWidth - 4, FooterHeight, bold: true);
        var texts = SummaryTexts();
        var columns = ExtraColumns;
        double left = NameWidth;
        for (int i = 0; i < columns.Count && i < texts.Length && left < split; i++)
        {
            double width = ColumnWidth(columns[i]);
            if (columns[i] is { } column)
                DrawCell(context, texts[i], column.Alignment, left, bottom, width, FooterHeight, bold: true);
            left += width;
        }
        context.Pop();
    }

    private double TodayPosition(DateOnly today) => Position(today) + DayWidth / 2;

    private void DrawTodayLine(DrawingContext context)
    {
        if (TodayDate is not { } today || rows.IsEmpty)
            return;
        double x = TodayPosition(today);
        if (x < ListWidth || x > BodyWidth)
            return;
        var pen = new Pen(Role("Error"), 1.5) { DashStyle = new DashStyle([4, 3], 0) };
        context.DrawLine(pen, new Point(x, HeaderHeight), new Point(x, HeaderHeight + BodyHeight));
    }

    private void DrawTodayLabel(DrawingContext context)
    {
        if (TodayDate is not { } today || rows.IsEmpty)
            return;
        double x = TodayPosition(today);
        double split = ListWidth;
        if (x < split || x > BodyWidth)
            return;
        var label = Text("Today", 80, bold: true);
        label.SetForegroundBrush(Role("Error"));
        double width = label.WidthIncludingTrailingWhitespace + 12, height = label.Height + 2;
        double left = Math.Clamp(x - width / 2, split + 1, Math.Max(split + 1, BodyWidth - width - 1));
        var chip = new Rect(left, HeaderHeight - height - 2, width, height);
        context.PushClip(new RectangleGeometry(new Rect(split, 0, TimelineWidth, HeaderHeight)));
        context.DrawRoundedRectangle(Role("SurfaceContainerLowest"), new Pen(Role("Error"), 1), chip, height / 2, height / 2);
        context.DrawText(label, new Point(left + 6, chip.Top + 1));
        context.DrawLine(new Pen(Role("Error"), 1.5), new Point(x, chip.Bottom), new Point(x, HeaderHeight));
        context.Pop();
    }

    private (int First, int End) VisibleRange() => GantTimeline.VisibleRowRange(rows.Length, vertical, BodyHeight, RowHeight);

    private double RowTop(int index) => HeaderHeight + index * RowHeight - vertical;
    private double Position(DateOnly date) => ListWidth + Ruler.Position(date) - horizontal;
    private Brush Role(string role) => TryFindResource("MatrixGrid.Brush." + role) as Brush ?? Foreground ?? SystemColors.ControlTextBrush;

    private FormattedText Text(string value, double maxWidth, bool bold = false) => new(value, CultureInfo.CurrentCulture,
        FlowDirection, new Typeface(FontFamily, FontStyle, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretch),
        FontSize, Foreground ?? SystemColors.ControlTextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
    {
        MaxTextWidth = Math.Max(1, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
    };

    private void DrawRuler(DrawingContext context, Pen grid)
    {
        if (rows.IsEmpty)
            return;
        int step = DayWidth >= 52 ? 1 : DayWidth >= 19 ? 3 : DayWidth >= 8 ? 7 : 14;
        int first = origin.DayNumber + Math.Max(0, (int)Math.Floor(horizontal / (DayWidth * step)) * step);
        int end = Math.Min(finish.DayNumber, origin.DayNumber + (int)Math.Ceiling((horizontal + TimelineWidth) / DayWidth));
        for (int day = first; day <= end; day += step)
        {
            var date = DateOnly.FromDayNumber(day);
            double x = Position(date);
            context.DrawLine(grid, new Point(x, 0), new Point(x, HeaderHeight + BodyHeight));
            context.DrawText(Text(date.ToString("dd MMM", CultureInfo.CurrentCulture), DayWidth * step - 5), new Point(x + 5, 11));
        }
    }

    private double NameIndent(GantRow row) => Math.Min(12 + row.Depth * 16d, Math.Max(12, NameWidth - 64));

    private void DrawName(DrawingContext context, GantRow row, double top)
    {
        double x = NameIndent(row);
        if (row.IsSummary)
        {
            var pen = new Pen(Foreground ?? SystemColors.ControlTextBrush, 1.5);
            double y = top + RowHeight / 2;
            if (collapsed.Contains(row.Task.Id))
            {
                context.DrawLine(pen, new Point(x + 2, y - 4), new Point(x + 6, y));
                context.DrawLine(pen, new Point(x + 6, y), new Point(x + 2, y + 4));
            }
            else
            {
                context.DrawLine(pen, new Point(x, y - 2), new Point(x + 4, y + 2));
                context.DrawLine(pen, new Point(x + 4, y + 2), new Point(x + 8, y - 2));
            }
        }
        var name = Text(row.Task.Name, NameWidth - x - 26, row.IsSummary);
        context.DrawText(name, new Point(x + 17, top + (RowHeight - name.Height) / 2));
    }

    private void DrawTask(DrawingContext context, GantRow row, double y)
    {
        bool ghost = preview is { } change && change.Before.Id == row.Task.Id;
        if (ghost)
            context.PushOpacity(.62);
        DateOnly start = ghost ? preview!.Value.After.Start : row.Start;
        DateOnly finishDate = ghost ? preview!.Value.After.Finish : row.Finish;
        double left = Position(start), right = Position(finishDate);
        if (left < BodyWidth + 9 && right >= ListWidth - 9)
        {
            if (row.IsSummary)
            {
                var pen = new Pen(Role("OnTertiaryContainer"), 3);
                context.DrawLine(pen, new Point(left, y), new Point(Math.Max(left + 2, right), y));
                context.DrawLine(pen, new Point(left, y), new Point(left, y + 5));
                context.DrawLine(pen, new Point(right, y), new Point(right, y + 5));
            }
            else if (row.Task.IsMilestone)
            {
                var shape = new StreamGeometry();
                using (var polygon = shape.Open())
                {
                    polygon.BeginFigure(new Point(left, y - 7), true, true);
                    polygon.LineTo(new Point(left + 7, y), true, false);
                    polygon.LineTo(new Point(left, y + 7), true, false);
                    polygon.LineTo(new Point(left - 7, y), true, false);
                }
                context.DrawGeometry(Role("OnTertiaryContainer"), null, shape);
            }
            else
            {
                var bar = new Rect(left, y - BarHeight / 2, right - left, BarHeight);
                context.DrawRoundedRectangle(Role("PrimaryContainer"), new Pen(Role("Primary"), 1), bar, 4, 4);
                if (row.Task.Progress > 0)
                    context.DrawRoundedRectangle(Role("Primary"), null, new Rect(bar.X, bar.Y, bar.Width * row.Task.Progress, bar.Height), 4, 4);
            }
        }
        if (ghost)
            context.Pop();
    }

    private void DrawLinks(DrawingContext context, int first, int end)
    {
        if (Project is not { Links.IsEmpty: false } project)
            return;
        var indices = new Dictionary<string, int>(end - first, StringComparer.Ordinal);
        for (int i = first; i < end; i++)
            indices.Add(rows[i].Task.Id, i);

        var pen = new Pen(Role("OnSurfaceVariant"), 1.1);
        for (int target = first; target < end; target++)
            foreach (var link in project.GetIncomingLinks(rows[target].Task.Id))
                if (indices.TryGetValue(link.PredecessorId, out int source))
                    DrawLink(link, source, target);

        void DrawLink(GantLink link, int source, int target)
        {
            var from = rows[source];
            var to = rows[target];
            bool sourceStarts = link.Kind is GantLinkKind.StartToStart or GantLinkKind.StartToFinish;
            bool targetStarts = link.Kind is GantLinkKind.StartToStart or GantLinkKind.FinishToStart;
            double x1 = Position(sourceStarts ? from.Start : from.Finish);
            double x2 = Position(targetStarts ? to.Start : to.Finish);
            double y1 = RowTop(source) + RowHeight / 2, y2 = RowTop(target) + RowHeight / 2;
            double sourceStub = x1 + (sourceStarts ? -8 : 8);
            double targetStub = x2 + (targetStarts ? -8 : 8);
            double midpoint = (y1 + y2) / 2;
            context.DrawLine(pen, new Point(x1, y1), new Point(sourceStub, y1));
            context.DrawLine(pen, new Point(sourceStub, y1), new Point(sourceStub, midpoint));
            context.DrawLine(pen, new Point(sourceStub, midpoint), new Point(targetStub, midpoint));
            context.DrawLine(pen, new Point(targetStub, midpoint), new Point(targetStub, y2));
            context.DrawLine(pen, new Point(targetStub, y2), new Point(x2, y2));
            double arrow = x2 + (targetStarts ? -5 : 5);
            context.DrawLine(pen, new Point(arrow, y2 - 3), new Point(x2, y2));
            context.DrawLine(pen, new Point(arrow, y2 + 3), new Point(x2, y2));
        }
    }
}
