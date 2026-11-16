using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Em.Controls.Gant;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixGant
{
    private sealed record DragState(GantTask Task, double X, bool ResizeFinish);

    /// <summary>Selects a task, toggles a branch, or starts editing a timeline bar.</summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Left)
            return;
        Point point = e.GetPosition(this);
        int index = HitRow(point);
        if (index < 0)
            return;
        Focus();
        var row = rows[index];
        SetCurrentValue(SelectedTaskIdProperty, row.Task.Id);
        if (row.IsSummary && point.X < ListWidth && point.X <= NameIndent(row) + 17)
            SetExpanded(row.Task.Id, collapsed.Contains(row.Task.Id));
        else if (DateEditCommand is not null && !row.IsSummary && point.X >= ListWidth && IsBarPoint(point, row, index))
        {
            double end = Position(row.Finish);
            if (CaptureMouse())
                drag = new(row.Task, point.X, !row.Task.IsMilestone && Math.Abs(point.X - end) <= 7);
        }
        e.Handled = true;
    }

    /// <summary>Shows task details and updates the date edit preview while dragging.</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (drag is { } state)
        {
            preview = TryOffset(state.Task, Ruler.DayDelta(point.X - state.X), state.ResizeFinish, out var proposal)
                ? proposal : null;
            InvalidateVisual();
            return;
        }
        int index = HitRow(point);
        if (index < 0)
            ToolTip = null;
        else
        {
            var row = rows[index];
            var text = $"{row.Task.Name} · {row.Start.ToString("d", CultureInfo.CurrentCulture)} – {row.Finish.ToString("d", CultureInfo.CurrentCulture)}";
            if (!row.IsSummary && !row.Task.IsMilestone)
                text += $" · {row.Task.Progress:P0}";
            if (!Equals(ToolTip, text))
                ToolTip = text;
        }
    }

    /// <summary>Submits the active date edit once when the pointer is released.</summary>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (drag is null || e.ChangedButton != MouseButton.Left)
            return;
        var change = preview;
        CancelDrag();
        if (change is { } edit)
            RequestDates(edit.Before.Id, edit.After.Start, edit.After.Finish);
        e.Handled = true;
    }

    /// <summary>Discards the date edit preview if WPF breaks capture.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        drag = null;
        preview = null;
        InvalidateVisual();
    }

    /// <summary>Clears hover details when the pointer leaves the control.</summary>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ToolTip = null;
    }

    /// <summary>Scrolls both panes vertically, scrolls time with Shift, and zooms time with Ctrl.</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta == 0 || rows.IsEmpty)
            return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double offset = Math.Clamp(e.GetPosition(this).X - ListWidth, 0, TimelineWidth);
            double day = (horizontal + offset) / DayWidth;
            SetCurrentValue(DayWidthProperty, Math.Clamp(DayWidth * Math.Pow(1.25, e.Delta / 120d), 4, 160));
            SetScroll(day * DayWidth - offset, vertical);
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            SetScroll(horizontal - e.Delta / 120d * DayWidth * 3, vertical);
        else
            SetScroll(horizontal, vertical - e.Delta / 120d * RowHeight * 3);
        e.Handled = true;
    }

    /// <summary>Supports task navigation, disclosure, scale changes and date proposals from the keyboard.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && drag is not null)
            CancelDrag();
        else if (rows.IsEmpty)
            return;
        else if (e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            int index = IndexOf(SelectedTaskId);
            int page = Math.Max(1, (int)(BodyHeight / RowHeight));
            int target = e.Key switch
            {
                Key.Home => 0, Key.End => rows.Length - 1,
                Key.Down => index + 1, Key.Up => index - 1,
                Key.PageUp => index - page, _ => index + page
            };
            var id = rows[Math.Clamp(target, 0, rows.Length - 1)].Task.Id;
            SetCurrentValue(SelectedTaskIdProperty, id);
            BringTaskIntoView(id);
        }
        else if (e.Key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus)
            SetCurrentValue(DayWidthProperty, Math.Clamp(DayWidth * (e.Key is Key.Add or Key.OemPlus ? 1.25 : .8), 4, 160));
        else if ((e.Key == Key.System ? e.SystemKey : e.Key) is Key.Left or Key.Right)
        {
            bool right = e.Key == Key.Right || e.SystemKey == Key.Right;
            int direction = right ? 1 : -1;
            int index = IndexOf(SelectedTaskId);
            if (index >= 0 && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (TryOffset(rows[index].Task, direction, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), out var edit))
                    RequestDates(edit.Before.Id, edit.After.Start, edit.After.Finish);
            }
            else if (index >= 0 && rows[index].IsSummary && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                SetExpanded(rows[index].Task.Id, right);
            else
                SetScroll(horizontal + direction * DayWidth * 3, vertical);
        }
        else
            return;
        e.Handled = true;
    }

    private int HitRow(Point point)
    {
        if (point.X < 0 || point.X >= BodyWidth || point.Y < HeaderHeight || point.Y >= HeaderHeight + BodyHeight)
            return -1;
        int index = (int)((point.Y - HeaderHeight + vertical) / RowHeight);
        return index < rows.Length ? index : -1;
    }

    private bool IsBarPoint(Point point, GantRow row, int index)
    {
        double padding = row.Task.IsMilestone ? 8 : 3;
        return Math.Abs(point.Y - (RowTop(index) + RowHeight / 2)) <= BarHeight / 2 + 3 &&
            point.X >= Position(row.Start) - padding && point.X <= Position(row.Finish) + padding;
    }

    private bool TryOffset(GantTask task, int days, bool resize, out GantDateEdit edit)
    {
        edit = default;
        if (Project is null || days == 0)
            return false;
        int start = task.Start.DayNumber + (resize ? 0 : days);
        int end = task.Finish.DayNumber + days;
        return start >= 0 && end >= 0 && start <= DateOnly.MaxValue.DayNumber && end <= DateOnly.MaxValue.DayNumber &&
            Project.TryProposeDates(task.Id, DateOnly.FromDayNumber(start), DateOnly.FromDayNumber(end), out edit);
    }

    private void CancelDrag()
    {
        drag = null;
        preview = null;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        InvalidateVisual();
    }
}
