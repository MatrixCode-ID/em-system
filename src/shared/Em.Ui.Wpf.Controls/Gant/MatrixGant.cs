using System.Collections.Immutable;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Em.Controls.Gant;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>A bindable task outline and calendar timeline sharing one vertically virtualized viewport.</summary>
[TemplatePart(Name = "PART_Vertical", Type = typeof(ScrollBar))]
[TemplatePart(Name = "PART_Horizontal", Type = typeof(ScrollBar))]
public sealed partial class MatrixGant : Control
{
    private const double RowHeight = 32;
    private const double HeaderHeight = 38;
    private const double ScrollBarSize = 18;
    private readonly HashSet<string> collapsed = new(StringComparer.Ordinal);
    private ImmutableArray<GantRow> rows = [];
    private DateOnly origin;
    private DateOnly finish;
    private ScrollBar? verticalBar;
    private ScrollBar? horizontalBar;
    private double horizontal;
    private double vertical;
    private bool updatingBars;
    private DragState? drag;
    private GantDateEdit? preview;

    static MatrixGant() => DefaultStyleKeyProperty.OverrideMetadata(typeof(MatrixGant), new FrameworkPropertyMetadata(typeof(MatrixGant)));

    /// <summary>Identifies the <see cref="Project"/> dependency property.</summary>
    public static readonly DependencyProperty ProjectProperty = DependencyProperty.Register(nameof(Project),
        typeof(GantProject), typeof(MatrixGant), new FrameworkPropertyMetadata(null, ProjectChanged));

    /// <summary>Identifies the <see cref="SelectedTaskId"/> dependency property.</summary>
    public static readonly DependencyProperty SelectedTaskIdProperty = DependencyProperty.Register(nameof(SelectedTaskId),
        typeof(string), typeof(MatrixGant),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Identifies the <see cref="DayWidth"/> dependency property.</summary>
    public static readonly DependencyProperty DayWidthProperty = DependencyProperty.Register(nameof(DayWidth),
        typeof(double), typeof(MatrixGant), new FrameworkPropertyMetadata(26.0, ScaleChanged),
        value => value is double width && width is >= 4 and <= 160);

    /// <summary>Identifies the <see cref="DateEditCommand"/> dependency property.</summary>
    public static readonly DependencyProperty DateEditCommandProperty = DependencyProperty.Register(nameof(DateEditCommand),
        typeof(ICommand), typeof(MatrixGant));

    /// <summary>Gets or sets the immutable source project. The owner replaces it after a successful edit.</summary>
    public GantProject? Project { get => (GantProject?)GetValue(ProjectProperty); set => SetValue(ProjectProperty, value); }

    /// <summary>Gets or sets the task key selected in either pane.</summary>
    public string? SelectedTaskId { get => (string?)GetValue(SelectedTaskIdProperty); set => SetValue(SelectedTaskIdProperty, value); }

    /// <summary>Gets or sets the timeline width in DIPs per calendar day, from 4 to 160.</summary>
    public double DayWidth { get => (double)GetValue(DayWidthProperty); set => SetValue(DayWidthProperty, value); }

    /// <summary>Gets or sets the command that receives a validated <see cref="GantDateEdit"/>.</summary>
    public ICommand? DateEditCommand { get => (ICommand?)GetValue(DateEditCommandProperty); set => SetValue(DateEditCommandProperty, value); }

    /// <summary>Gets the number of rows in the current expanded view.</summary>
    public int VisibleTaskCount => rows.Length;

    /// <summary>Sets a summary row's expansion state.</summary>
    public bool SetExpanded(string taskId, bool expanded)
    {
        if (Project is not { } project || !project.Rows.Any(row => row.Task.Id == taskId && row.IsSummary))
            return false;
        if (expanded ? !collapsed.Remove(taskId) : !collapsed.Add(taskId))
            return false;
        RefreshRows();
        return true;
    }

    /// <summary>Submits valid leaf-task dates to the owning model and reports whether the command accepted the proposal.</summary>
    public bool RequestDates(string taskId, DateOnly start, DateOnly finish)
    {
        if (Project?.TryProposeDates(taskId, start, finish, out var edit) != true || DateEditCommand is not { } command ||
            !command.CanExecute(edit))
            return false;
        command.Execute(edit);
        return true;
    }

    /// <summary>Scrolls the visible task into view through the shared row offset.</summary>
    public bool BringTaskIntoView(string taskId)
    {
        int index = IndexOf(taskId);
        if (index < 0)
            return false;
        double y = index * RowHeight;
        double height = BodyHeight;
        SetScroll(horizontal, y < vertical ? y : Math.Max(vertical, y + RowHeight - height));
        return true;
    }

    private double BodyWidth => Math.Max(0, ActualWidth - ScrollBarSize);
    private double BodyHeight => Math.Max(0, ActualHeight - ScrollBarSize - HeaderHeight);
    private double ListWidth => Math.Min(260, BodyWidth * .43);
    private double TimelineWidth => Math.Max(0, BodyWidth - ListWidth);
    private GantTimeline Ruler => new(origin, DayWidth);

    /// <summary>Connects the standard WPF scroll bars to the two viewport offsets.</summary>
    public override void OnApplyTemplate()
    {
        if (verticalBar is not null) verticalBar.ValueChanged -= ScrollBarChanged;
        if (horizontalBar is not null) horizontalBar.ValueChanged -= ScrollBarChanged;
        base.OnApplyTemplate();
        verticalBar = GetTemplateChild("PART_Vertical") as ScrollBar;
        horizontalBar = GetTemplateChild("PART_Horizontal") as ScrollBar;
        if (verticalBar is not null) verticalBar.ValueChanged += ScrollBarChanged;
        if (horizontalBar is not null) horizontalBar.ValueChanged += ScrollBarChanged;
        SetScroll(horizontal, vertical);
    }

    /// <summary>Recomputes view limits after arrangement.</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        SetScroll(horizontal, vertical);
    }

    /// <summary>Refreshes drawings when inherited styles change.</summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == GridTheme.ModeProperty || e.Property == BackgroundProperty ||
            e.Property == ForegroundProperty || e.Property == FontFamilyProperty || e.Property == FontSizeProperty ||
            e.Property == IsKeyboardFocusedProperty)
            InvalidateVisual();
    }

    /// <summary>Creates the accessibility peer for the timeline.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new GantPeer(this);

    private int IndexOf(string? taskId)
    {
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].Task.Id == taskId)
                return i;
        return -1;
    }

    private void RefreshRows()
    {
        rows = Project?.GetVisibleRows(collapsed) ?? [];
        SetScroll(horizontal, vertical);
    }

    private void SetScroll(double x, double y)
    {
        double maxX = Math.Max(0, (finish.DayNumber - origin.DayNumber + 1) * DayWidth - TimelineWidth);
        double maxY = Math.Max(0, rows.Length * RowHeight - BodyHeight);
        horizontal = Math.Clamp(x, 0, maxX);
        vertical = Math.Clamp(y, 0, maxY);
        updatingBars = true;
        try
        {
            if (horizontalBar is { } h)
            {
                h.Margin = new Thickness(ListWidth, 0, 0, 0);
                h.Maximum = maxX;
                h.ViewportSize = h.LargeChange = TimelineWidth;
                h.SmallChange = DayWidth;
                h.Value = horizontal;
                h.IsEnabled = maxX > 0;
            }
            if (verticalBar is { } v)
            {
                v.Maximum = maxY;
                v.ViewportSize = v.LargeChange = BodyHeight;
                v.SmallChange = RowHeight;
                v.Value = vertical;
                v.IsEnabled = maxY > 0;
            }
        }
        finally
        {
            updatingBars = false;
        }
        InvalidateVisual();
    }

    private void ScrollBarChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updatingBars)
            SetScroll(horizontalBar?.Value ?? horizontal, verticalBar?.Value ?? vertical);
    }

    private static void ScaleChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var gant = (MatrixGant)owner;
        gant.SetScroll(gant.horizontal / (double)e.OldValue * (double)e.NewValue, gant.vertical);
    }

    private static void ProjectChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var gant = (MatrixGant)owner;
        if (gant.drag is not null)
            gant.CancelDrag();
        DateOnly oldOrigin = gant.origin;
        if (e.NewValue is GantProject { Rows.IsEmpty: false } project)
        {
            var validSummaries = project.Rows.Where(row => row.IsSummary).Select(row => row.Task.Id).ToHashSet(StringComparer.Ordinal);
            gant.collapsed.IntersectWith(validSummaries);
            int min = project.Rows.Min(row => row.Start.DayNumber);
            int max = project.Rows.Max(row => row.Finish.DayNumber);
            gant.origin = DateOnly.FromDayNumber(Math.Max(0, min - 2));
            gant.finish = DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, max + 4));
        }
        else
        {
            gant.collapsed.Clear();
            gant.origin = gant.finish = new DateOnly(2000, 1, 1);
        }
        // Preserve the currently visible calendar date across updates of an existing project.
        gant.horizontal = e.OldValue is null ? 0 : gant.horizontal + (oldOrigin.DayNumber - gant.origin.DayNumber) * gant.DayWidth;
        gant.RefreshRows();
    }

    private sealed class GantPeer(MatrixGant owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetClassNameCore() => nameof(MatrixGant);
        protected override string GetItemStatusCore()
        {
            int index = owner.IndexOf(owner.SelectedTaskId);
            return index < 0 ? $"{owner.VisibleTaskCount} visible tasks" :
                $"{owner.rows[index].Task.Name} selected, {owner.VisibleTaskCount} visible tasks";
        }

        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            if (!string.IsNullOrEmpty(name))
                return name;
            int index = owner.IndexOf(owner.SelectedTaskId);
            return index < 0 ? $"Gantt, {owner.VisibleTaskCount} visible tasks" : $"Gantt, {owner.rows[index].Task.Name} selected";
        }
    }
}
