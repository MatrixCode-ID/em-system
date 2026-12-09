using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Em.Controls.Grid;
using Em.Controls.Grid.Data;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixGrid
{
    /// <summary>Identifies the <see cref="RowDetailsTemplate"/> dependency property.</summary>
    public static readonly DependencyProperty RowDetailsTemplateProperty = DependencyProperty.Register(
        nameof(RowDetailsTemplate), typeof(DataTemplate), typeof(MatrixGrid),
        new PropertyMetadata(null, (element, _) => ((MatrixGrid)element).RefreshPresentations()));

    private readonly HashSet<RowKey> _detailsRows = [];
    private Canvas? _bands;

    /// <summary>Gets or sets the template of the details panel shown under an expanded row; its data context is the row.</summary>
    public DataTemplate? RowDetailsTemplate
    {
        get => (DataTemplate?)GetValue(RowDetailsTemplateProperty);
        set => SetValue(RowDetailsTemplateProperty, value);
    }

    /// <summary>Gets the per-column cell templates and backgrounds.</summary>
    public ObservableCollection<GridCellPresentation> CellPresentations { get; } = [];

    /// <summary>Gets the per-band header colours. A band without an entry keeps the default look.</summary>
    public ObservableCollection<GridBandPresentation> BandPresentations { get; } = [];

    internal GridBandPresentation? BandPresentationFor(GridColumn column) =>
        string.IsNullOrWhiteSpace(column.Band) ? null : BandPresentations.LastOrDefault(item => item.Band == column.Band);

    private void OnDensityChanged()
    {
        if (_header is not null)
            _header.Height = HeaderHeight;
        if (_bands is not null)
            _bands.Height = BandHeight;
        if (_footer is not null)
            _footer.Height = FooterHeight;
        RebuildColumns(refreshFinderFilter: false);
        RenderBands();
    }
    /// <summary>Identifies the <see cref="RowDetailsHeight"/> dependency property.</summary>
    public static readonly DependencyProperty RowDetailsHeightProperty = DependencyProperty.Register(
        nameof(RowDetailsHeight), typeof(double), typeof(MatrixGrid),
        new PropertyMetadata(82d, (element, _) => ((MatrixGrid)element).RefreshPresentations()),
        value => value is double height && double.IsFinite(height) && height > 0);

    /// <summary>Gets or sets the height of the row details panel.</summary>
    public double RowDetailsHeight
    {
        get => (double)GetValue(RowDetailsHeightProperty);
        set => SetValue(RowDetailsHeightProperty, value);
    }

    /// <summary>Checks whether the details panel of a row is open.</summary>
    /// <param name="row">The row key.</param>
    /// <returns>True when the details are shown.</returns>
    public bool IsRowDetailsOpen(RowKey row) => _detailsRows.Contains(row);

    /// <summary>Opens or closes the details panel of a row.</summary>
    /// <param name="key">The row key.</param>
    /// <returns>True when the details are now open.</returns>
    public bool ToggleRowDetails(RowKey key)
    {
        if (RowDetailsTemplate is null || !VisibleRows.Any(row => row.Key == key && row.Group is null))
            return false;
        if (!_detailsRows.Add(key))
            _detailsRows.Remove(key);
        RefreshPresentations();
        return true;
    }

    /// <summary>Pins a column at the leading edge or releases it.</summary>
    /// <param name="key">The column key.</param>
    /// <param name="frozen">True to freeze the column.</param>
    /// <returns>True when the column exists.</returns>
    public bool SetColumnFrozen(string key, bool frozen)
    {
        EnsureExplicitColumns();
        int index = IndexOfColumn(key);
        if (index < 0)
            return false;
        Columns[index] = Columns[index] with { IsFrozen = frozen };
        return true;
    }

    /// <summary>Redraws the realized cells after <see cref="CellPresentations"/> change.</summary>
    public void RefreshPresentations()
    {
        foreach (var row in _realized.ToArray())
            row.Synchronize();
    }

    internal GridCellPresentation? PresentationFor(GridColumn column) =>
        CellPresentations.LastOrDefault(candidate => candidate.ColumnKey == column.Key);

    internal GridCellInfo CellInfo(GridRow row, GridColumn column) => new(row, column,
        row.Values.GetValueOrDefault(column.Key), FormatCell(row, column), State.SelectedRows.Contains(row.Key))
    {
        Item = GetRowItem(row.Key) ?? row
    };

    /// <summary>Returns the text a loaded data cell shows, after <see cref="GridCellPresentation.DisplayText"/> is applied.</summary>
    /// <param name="key">The row key.</param>
    /// <param name="columnKey">The column key.</param>
    /// <returns>The shown text, or null when the row is not loaded, is a group row, or the column does not exist.</returns>
    public string? GetDisplayText(RowKey key, string columnKey) =>
        DataRow(key) is { } row && GetColumn(columnKey) is { } column ? Display(row, column) : null;

    internal bool HasCellToolTips => CellPresentations.Any(presentation => presentation.ToolTip is not null)
        || _displayColumns.Any(column => column.TextFormat == GridTextFormat.Html);

    /// <summary>Builds the export hook for <see cref="GridCellPresentation.DisplayText"/>, reading from a copy of the row objects.</summary>
    private Func<GridRow, GridColumn, string?>? ExportCellText()
    {
        var presentations = CellPresentations.Where(presentation => presentation.DisplayText is not null)
            .GroupBy(presentation => presentation.ColumnKey).ToDictionary(group => group.Key, group => group.Last().DisplayText!,
                StringComparer.Ordinal);
        // Provider rows keep the HTML of HTML columns; in-memory rows already hold the plain text.
        var html = Provider is null ? [] : _displayColumns.Where(column => column.TextFormat == GridTextFormat.Html)
            .Select(column => column.Key).Where(key => !presentations.ContainsKey(key)).ToHashSet(StringComparer.Ordinal);
        if (presentations.Count == 0 && html.Count == 0)
            return null;
        var items = Provider is null ? _objects.CopyItems() : null;
        var selected = State.SelectedRows;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return (row, column) => html.Contains(column.Key) && row.Group is null
            ? row.Values.GetValueOrDefault(column.Key) is { Kind: GridValueKind.Text } value ? Em.Controls.Html.IO.GridHtmlText.ToPlainText(value.Text) : null
            : presentations.TryGetValue(column.Key, out var text)
            ? text(new GridCellInfo(row, column, row.Values.GetValueOrDefault(column.Key),
                column.Format(row.Values.GetValueOrDefault(column.Key), culture), selected.Contains(row.Key))
            {
                Item = items is not null && items.TryGetValue(row.Key, out var item) ? item : row
            })
            : null;
    }

    private int FrozenColumnCount => _displayColumns.TakeWhile(column => column.IsFrozen).Count();
    private double FrozenWidth => FrozenColumnCount > 0 ? _columnOffsets[FrozenColumnCount] : 0;

    internal double FrozenViewportWidth => FrozenWidth;
    internal double VisualColumnLeft(GridColumn column) => ColumnLeft(column.Key) + (column.IsFrozen ? HorizontalOffset : 0);

    /// <summary>
    /// Clips the part of a scrolling element that lies under the frozen columns, so it cannot show through frozen
    /// headers, bands or footer cells whose background is transparent or tinted.
    /// </summary>
    private void ClipBehindFrozen(UIElement element, bool frozen, double left, double width, double height)
    {
        double covered = frozen ? 0 : Math.Clamp(HorizontalOffset + FrozenWidth - left, 0, Math.Max(0, width));
        element.Clip = covered > 0
            ? new RectangleGeometry(new Rect(covered, 0, Math.Max(0, width - covered), Math.Max(0, height)))
            : null;
    }

    private FrameworkElement HeaderStack()
    {
        _bands = new Canvas { Height = BandHeight, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left };
        _bands.SetResourceReference(BackgroundProperty, "MatrixGrid.Brush.SurfaceContainerLow");
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(_bands);
        stack.Children.Add(_header!);
        return stack;
    }

    private void RenderBands()
    {
        if (_bands is null)
            return;
        _bands.Children.Clear();
        _bands.Width = SurfaceWidth;
        _bands.Visibility = _displayColumns.Any(column => !string.IsNullOrWhiteSpace(column.Band))
            ? Visibility.Visible : Visibility.Collapsed;
        if (_bands.Visibility != Visibility.Visible)
            return;

        double frozenEdge = HorizontalOffset + FrozenWidth;
        foreach (var segment in BandSegments(RenderColumns().OrderBy(item => item.Left)))
        {
            // A scrolling band starts at the frozen edge, so its caption stays readable and never shows under a
            // frozen band.
            var entry = segment;
            if (!entry.Frozen && entry.Left < frozenEdge)
            {
                double cut = frozenEdge - entry.Left;
                if (cut >= entry.Width)
                    continue;
                entry = (entry.Band, frozenEdge, entry.Width - cut, false);
            }
            var label = new TextBlock
            {
                Text = entry.Band, VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 0)
            };
            label.SetResourceReference(ForegroundProperty, "MatrixGrid.Brush.OnSurfaceVariant");
            label.FontSize = Density == GridDensity.Compact ? 11 : 12;
            var band = new Border { Child = label, Width = entry.Width, Height = BandHeight, BorderThickness = new Thickness(0, 0, 1, 1) };
            band.SetResourceReference(BorderBrushProperty, "MatrixGrid.Brush.OutlineVariant");
            band.SetResourceReference(BackgroundProperty, "MatrixGrid.Brush.SurfaceContainerLow");
            if (BandPresentations.FirstOrDefault(item => item.Band == entry.Band) is { } look)
            {
                if (look.Background is { } background)
                    band.Background = background;
                if (look.Foreground is { } foreground)
                    label.Foreground = foreground;
                label.FontWeight = look.FontWeight;
                label.TextAlignment = look.Alignment;
                label.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            Canvas.SetLeft(band, entry.Left);
            Panel.SetZIndex(band, entry.Frozen ? 1 : 0);
            _bands.Children.Add(band);
        }
    }

    private static IEnumerable<(string Band, double Left, double Width, bool Frozen)> BandSegments(
        IEnumerable<(GridColumn Column, double Left, double Width)> columns)
    {
        string? name = null;
        double start = 0, end = 0;
        bool fixedBand = false;
        foreach (var (column, left, width) in columns)
        {
            if (name is not null && (name != column.Band || fixedBand != column.IsFrozen || Math.Abs(left - end) > 0.01))
            {
                yield return (name, start, end - start, fixedBand);
                name = null;
            }
            if (string.IsNullOrWhiteSpace(column.Band))
                continue;
            if (name is null)
            {
                start = left;
                name = column.Band;
                fixedBand = column.IsFrozen;
            }
            end = left + width;
        }
        if (name is not null)
            yield return (name, start, end - start, fixedBand);
    }
}
