using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Em.Editors;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>A lookup editor whose popup searches the options as the user types and shows extra fields in columns.</summary>
public sealed class LookupEditor : ValueEditor
{
    private const int PageSize = 100;
    private const double NameWidth = 160;
    private const double FieldWidth = 120;
    private const double MinimumColumnWidth = 60;
    private const double MaximumColumnWidth = 420;
    // GridViewRowPresenter insets each cell text by 6 DIP on both sides; the row border adds 6 DIP on both sides.
    private const double CellInset = 14;
    private const double RowInset = 12;

    /// <summary>Identifies the <see cref="AutoWidth"/> dependency property.</summary>
    public static readonly DependencyProperty AutoWidthProperty = DependencyProperty.Register(
        nameof(AutoWidth), typeof(bool), typeof(LookupEditor), new PropertyMetadata(true));

    private static readonly string[] DefaultHeaders = ["Details"];
    private IReadOnlyList<string>? _fieldHeaders;
    private IReadOnlyList<string> _headers = [];
    private GridView _view = null!;
    private Border _card = null!;
    private double[] _widths = [];
    private TextBox _input = null!;
    private TextBox _search = null!;
    private ListView _list = null!;
    private TextBlock _status = null!;
    private Button _previous = null!;
    private Button _next = null!;
    private Popup _popup = null!;
    private CancellationTokenSource? _request;
    private EditorOption? _selected;
    private int _offset;
    private LookupSettings Options => (LookupSettings)Settings;

    static LookupEditor() => DefaultStyleKeyProperty.OverrideMetadata(
        typeof(LookupEditor), new FrameworkPropertyMetadata(typeof(LookupEditor)));

    /// <summary>Creates a lookup editor with default lookup settings.</summary>
    public LookupEditor() : base(new LookupSettings()) { }

    /// <summary>
    /// Gets the column headers for the option search fields shown in the popup. An empty list shows the Name column only.
    /// When it is not set, the popup shows a Details column only if an option has search fields or the options come from
    /// <see cref="LookupSettings.AsyncSource"/>.
    /// </summary>
    public IReadOnlyList<string> FieldHeaders
    {
        get => _fieldHeaders ?? DefaultHeaders;
        init => _fieldHeaders = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets or sets whether the popup is as wide as its content, and at least as wide as the editor. Columns fit the
    /// listed choices up to a limit, and the popup only grows while it is open. The default is true; false keeps fixed
    /// column widths. A change applies the next time the popup opens.
    /// </summary>
    public bool AutoWidth
    {
        get => (bool)GetValue(AutoWidthProperty);
        set => SetValue(AutoWidthProperty, value);
    }

    /// <inheritdoc/>
    protected override FrameworkElement CreateEditor()
    {
        _input = CreateTextBox(readOnly: true);
        _search = new TextBox { Style = Material.Style("SearchField"), Margin = new Thickness(0, 0, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search choices");
        _search.SetResourceReference(ForegroundProperty, "MatrixGrid.Brush.OnSurface");
        _search.SetResourceReference(BackgroundProperty, "MatrixGrid.Brush.SurfaceContainerLowest");
        _search.TextChanged += (_, _) => { if (_popup.IsOpen) StartSearch(0); };

        _headers = VisibleHeaders();
        _view = new GridView { ColumnHeaderContainerStyle = Material.Style("LookupHeader") };
        _view.Columns.Add(new GridViewColumn { Header = "Name", Width = NameWidth, DisplayMemberBinding = new Binding(nameof(ChoiceRow.Label)) });
        for (int index = 0; index < _headers.Count; index++)
            _view.Columns.Add(new GridViewColumn { Header = _headers[index], Width = FieldWidth, DisplayMemberBinding = new Binding($"Fields[{index}]") });
        _list = new ListView { View = _view, Height = 220,
            BorderThickness = new Thickness(0), ItemContainerStyle = Material.Style("ListViewItem") };
        _list.SetResourceReference(ForegroundProperty, "MatrixGrid.Brush.OnSurface");
        _list.SetResourceReference(BackgroundProperty, "MatrixGrid.Brush.SurfaceContainerLowest");
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(_list, true);
        _list.SizeChanged += (_, e) => { if (e.WidthChanged) ApplyWidths(); };
        _list.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) is ListViewItem)
                SelectChoice();
        };

        _status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        _status.SetResourceReference(ForegroundProperty, "MatrixGrid.Brush.OnSurface");
        _previous = CreateButton("‹", "Previous result page", (_, _) => StartSearch(Math.Max(0, _offset - PageSize)), "ChevronLeft");
        _next = CreateButton("›", "Next result page", (_, _) => StartSearch(_offset + PageSize), "ChevronRight");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(_status);
        actions.Children.Add(_previous);
        actions.Children.Add(_next);
        var select = Material.Button("Select", "FilledButton");
        System.Windows.Automation.AutomationProperties.SetName(select, "Select choice");
        select.Click += (_, _) => SelectChoice();
        actions.Children.Add(select);

        var body = new StackPanel();
        body.Children.Add(_search);
        body.Children.Add(_list);
        body.Children.Add(actions);
        body.PreviewKeyDown += OnPopupKey;
        var card = Material.Panel(body, "SurfaceContainer", 12, new Thickness(12));
        card.Margin = new Thickness(0, 0, 10, 10);
        _card = card;
        _popup = new Popup { PlacementTarget = _input, StaysOpen = false, Child = card, AllowsTransparency = true };
        _popup.Opened += (_, _) =>
        {
            GridTheme.SetMode(card, GridTheme.GetMode(this));
            StartSearch(0);
            _search.Focus();
        };
        _popup.Closed += (_, _) => CancelSearch();
        // The clear button stores null, so it is only offered when the settings accept null, as in the combo editor.
        var buttons = new List<FrameworkElement> { CreateButton("▾", "Open lookup", (_, _) => TogglePopup(), "ChevronDown") };
        if (Settings.AllowNull && Options.ShowClearButton)
            buttons.Add(CreateButton("×", "Clear selection", (_, _) => { _selected = null; Clear(); }, "Close"));
        var panel = WithButtons(_input, [.. buttons]);
        DockPanel.SetDock(_popup, Dock.Right);
        panel.Children.Insert(0, _popup);
        Unloaded += OnUnloaded;
        return panel;
    }

    /// <inheritdoc/>
    protected override void RefreshEditor()
    {
        _input.Text = _selected is { } option && Equals(option.Value, Value)
            ? option.Label : Settings.Format(Value);
    }

    /// <inheritdoc/>
    protected override void ReleaseEditor()
    {
        _popup.IsOpen = false;
        CancelSearch();
        Unloaded -= OnUnloaded;
    }

    /// <summary>Opens the popup on Alt+Down or F4 and moves through the matches with the arrow keys.</summary>
    /// <param name="e">The key event data.</param>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F4 || e.Key == Key.System && e.SystemKey == Key.Down)
        {
            TogglePopup();
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void OnPopupKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F4)
        {
            _popup.IsOpen = false;
            _input.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _search.IsKeyboardFocusWithin && _list.Items.Count > 0)
        {
            _list.SelectedIndex = 0;
            _list.ScrollIntoView(_list.SelectedItem);
            if (_list.ItemContainerGenerator.ContainerFromIndex(0) is ListViewItem first)
                first.Focus();
            else
                _list.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            SelectChoice();
            e.Handled = true;
        }
    }

    private void SelectChoice()
    {
        if (_list.SelectedItem is not ChoiceRow row)
            return;
        var result = Settings.ConvertAndValidate(row.Option.Value, ValueType);
        if (result.IsValid)
            _selected = row.Option;
        if (Accept(result))
        {
            _popup.IsOpen = false;
            if (Host is null)
                _input.Focus();
        }
    }

    private void TogglePopup()
    {
        if (Settings.IsReadOnly)
            return;
        if (!_popup.IsOpen)
            PrepareWidths();
        _popup.IsOpen = !_popup.IsOpen;
    }

    private IReadOnlyList<string> VisibleHeaders() =>
        _fieldHeaders ?? (Options.AsyncSource is null && Options.Options.All(option => option.SearchFields.IsDefaultOrEmpty)
            ? [] : DefaultHeaders);

    private void PrepareWidths()
    {
        _widths = [];
        if (!AutoWidth)
        {
            _card.MinWidth = 0;
            _list.MinWidth = 320;
            for (int index = 0; index < _view.Columns.Count; index++)
                _view.Columns[index].Width = index == 0 ? NameWidth : FieldWidth;
            return;
        }
        _card.MinWidth = ActualWidth;
        _widths = new double[_view.Columns.Count];
        // In-memory options are measured before the popup opens, so it does not change size when the first page arrives.
        FitWidths(Options.AsyncSource is null
            ? [.. Options.Options.Take(PageSize).Select(option => new ChoiceRow(option, _headers.Count))] : []);
    }

    private void FitWidths(IReadOnlyList<ChoiceRow> rows)
    {
        if (_widths.Length == 0)
            return;
        for (int index = 0; index < _widths.Length; index++)
        {
            int field = index - 1;
            double width = TextWidth(field < 0 ? "Name" : _headers[field], FontWeights.Medium);
            foreach (var row in rows)
                width = Math.Max(width, TextWidth(field < 0 ? row.Label : row.Fields[field], FontWeights.Normal));
            width = Math.Clamp(Math.Ceiling(width) + CellInset, MinimumColumnWidth, MaximumColumnWidth);
            _widths[index] = Math.Max(_widths[index], width);
        }
        _list.MinWidth = _widths.Sum() + ListInset;
        ApplyWidths();
    }

    // The last column takes the space left when the editor or the action row is wider than the columns.
    private void ApplyWidths()
    {
        if (_widths.Length == 0)
            return;
        double spare = Math.Max(0, Math.Max(_list.ActualWidth, _list.MinWidth) - ListInset - _widths.Sum());
        for (int index = 0; index < _widths.Length; index++)
            _view.Columns[index].Width = _widths[index] + (index == _widths.Length - 1 ? spare : 0);
    }

    private static double ListInset => RowInset + SystemParameters.VerticalScrollBarWidth + 4;

    // The popup rows use the Material control font, not the font of the editor field.
    private double TextWidth(string text, FontWeight weight) =>
        string.IsNullOrEmpty(text) ? 0 : new FormattedText(text, Settings.Culture, FlowDirection,
            new Typeface(System.Windows.Documents.TextElement.GetFontFamily(_card), FontStyles.Normal, weight, FontStretches.Normal),
            14, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;

    private async void StartSearch(int offset)
    {
        CancelSearch();
        var source = _request = new CancellationTokenSource();
        var token = source.Token;
        var options = Options;
        var query = _search.Text;
        _status.Text = "Searching…";
        _list.ItemsSource = null;
        _previous.IsEnabled = _next.IsEnabled = false;
        try
        {
            await Task.Delay(120, token);
            var rows = await Task.Run(async () => await options.SearchAsync(query, offset, PageSize + 1, token), token);
            if (!ReferenceEquals(_request, source))
                return;
            _offset = offset;
            var choices = rows.Take(PageSize).Select(option => new ChoiceRow(option, _headers.Count)).ToArray();
            FitWidths(choices);
            _list.ItemsSource = choices;
            _status.Text = rows.Count == 0 ? "No results" : $"{offset + 1}–{offset + Math.Min(PageSize, rows.Count)}";
            _previous.IsEnabled = offset > 0;
            _next.IsEnabled = rows.Count > PageSize;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (ReferenceEquals(_request, source))
                _status.Text = "Search unavailable";
        }
        finally
        {
            if (ReferenceEquals(_request, source))
                _request = null;
            source.Dispose();
        }
    }

    private void CancelSearch()
    {
        var previous = _request;
        _request = null;
        previous?.Cancel();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _popup.IsOpen = false;

    private sealed class ChoiceRow(EditorOption option, int fieldCount)
    {
        public EditorOption Option { get; } = option;
        public string Label => Option.Label;
        public string[] Fields { get; } = Enumerable.Range(0, fieldCount)
            .Select(index => index < (option.SearchFields.IsDefault ? 0 : option.SearchFields.Length)
                ? option.SearchFields[index] : string.Empty).ToArray();
    }
}
