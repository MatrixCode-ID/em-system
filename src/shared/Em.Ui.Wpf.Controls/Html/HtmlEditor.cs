using System.Collections;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Em.Controls.Html.Css;
using Em.Controls.Html.Editing;
using Em.Controls.Html.IO;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>Whether the HTML editor shows the formatted content or its HTML source.</summary>
public enum HtmlViewMode
{
    /// <summary>WYSIWYG editing.</summary>
    Design,
    /// <summary>The raw HtmlSource with syntax colouring.</summary>
    Source,
}

/// <summary>The size of the HTML editor toolbar. The number of a compact size is the height of its buttons in DIPs.</summary>
public enum HtmlToolbarSize
{
    /// <summary>A 48-DIP bar with 32-DIP buttons, 20-DIP icons and drop-down boxes for style, font and size.</summary>
    Standard,
    /// <summary>A 28-DIP bar with 24-DIP buttons and 16-DIP icons. Style and font are menu buttons instead of drop-down
    /// boxes.</summary>
    Compact24,
    /// <summary>A 20-DIP bar with 16-DIP buttons and 12-DIP icons, for small text fields used with a mouse. Style and font
    /// are menu buttons.</summary>
    Compact16,
    /// <summary>Picks the size from the editor height: <see cref="Compact16"/> below 120 DIPs, <see cref="Compact24"/>
    /// below 200 DIPs, otherwise <see cref="Standard"/>. A larger size returns only 30 DIPs above its threshold, so the
    /// toolbar does not flip while an auto-sized editor grows or shrinks.</summary>
    Auto,
}

/// <summary>
/// A multiline WYSIWYG editor for an HTML fragment (plan decision D1–D24). <see cref="HtmlSource"/> holds the clean
/// fragment and binds two-way; <see cref="Css"/> only styles what the editor shows. The content is rendered with the
/// base CSS of the active theme (<see cref="LightBaseCss"/> or <see cref="DarkBaseCss"/>), then <see cref="Css"/>, then
/// inline styles, and never runs script. Hosts usually set the base CSS, fonts and tools once per application with an
/// implicit <see cref="Style"/>.
/// </summary>
public sealed partial class HtmlEditor : ContentControl
{
    /// <summary>The default font families offered by the font drop-down.</summary>
    public static readonly IReadOnlyList<string> DefaultFontFamilies =
        ["Arial", "Calibri", "Cambria", "Courier New", "Georgia", "Segoe UI", "Tahoma", "Times New Roman", "Verdana"];

    /// <summary>The default font sizes in points offered by the size drop-down.</summary>
    public static readonly IReadOnlyList<double> DefaultFontSizes = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 36];

    /// <summary>Identifies <see cref="HtmlSource"/>.</summary>
    public static readonly DependencyProperty HtmlSourceProperty = DependencyProperty.Register(nameof(HtmlSource), typeof(string),
        typeof(HtmlEditor), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((HtmlEditor)d).OnHtmlSourceChanged((string?)e.NewValue)));
    /// <summary>Identifies <see cref="Css"/>.</summary>
    public static readonly DependencyProperty CssProperty = DependencyProperty.Register(nameof(Css), typeof(string),
        typeof(HtmlEditor), new PropertyMetadata(null, (d, _) => ((HtmlEditor)d).StylesChanged()));
    /// <summary>Identifies <see cref="LightBaseCss"/>.</summary>
    public static readonly DependencyProperty LightBaseCssProperty = DependencyProperty.Register(nameof(LightBaseCss), typeof(string),
        typeof(HtmlEditor), new PropertyMetadata(HtmlBaseCss.Light, (d, _) => ((HtmlEditor)d).StylesChanged()));
    /// <summary>Identifies <see cref="DarkBaseCss"/>.</summary>
    public static readonly DependencyProperty DarkBaseCssProperty = DependencyProperty.Register(nameof(DarkBaseCss), typeof(string),
        typeof(HtmlEditor), new PropertyMetadata(HtmlBaseCss.Dark, (d, _) => ((HtmlEditor)d).StylesChanged()));
    /// <summary>Identifies <see cref="ShowToolbar"/>.</summary>
    public static readonly DependencyProperty ShowToolbarProperty = DependencyProperty.Register(nameof(ShowToolbar), typeof(bool),
        typeof(HtmlEditor), new PropertyMetadata(true, (d, _) => ((HtmlEditor)d).ChromeChanged()));
    /// <summary>Identifies <see cref="ToolbarSize"/>.</summary>
    public static readonly DependencyProperty ToolbarSizeProperty = DependencyProperty.Register(nameof(ToolbarSize), typeof(HtmlToolbarSize),
        typeof(HtmlEditor), new PropertyMetadata(HtmlToolbarSize.Standard, (d, _) => ((HtmlEditor)d).UpdateToolbarSize(true)));
    /// <summary>Identifies <see cref="Tools"/>.</summary>
    public static readonly DependencyProperty ToolsProperty = DependencyProperty.Register(nameof(Tools), typeof(HtmlEditorTools),
        typeof(HtmlEditor), new PropertyMetadata(HtmlEditorTools.All, (d, _) => ((HtmlEditor)d).ChromeChanged()));
    /// <summary>Identifies <see cref="IsReadOnly"/>.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(nameof(IsReadOnly), typeof(bool),
        typeof(HtmlEditor), new PropertyMetadata(false, (d, _) => ((HtmlEditor)d).ChromeChanged()));
    /// <summary>Identifies <see cref="ViewMode"/>.</summary>
    public static readonly DependencyProperty ViewModeProperty = DependencyProperty.Register(nameof(ViewMode), typeof(HtmlViewMode),
        typeof(HtmlEditor), new PropertyMetadata(HtmlViewMode.Design, (d, e) => ((HtmlEditor)d).OnViewModeChanged((HtmlViewMode)e.OldValue)));
    /// <summary>Identifies <see cref="PaperView"/>.</summary>
    public static readonly DependencyProperty PaperViewProperty = DependencyProperty.Register(nameof(PaperView), typeof(bool),
        typeof(HtmlEditor), new PropertyMetadata(false, (d, _) => ((HtmlEditor)d).StylesChanged()));
    /// <summary>Identifies <see cref="Fields"/>.</summary>
    public static readonly DependencyProperty FieldsProperty = DependencyProperty.Register(nameof(Fields), typeof(IEnumerable),
        typeof(HtmlEditor), new PropertyMetadata(null, (d, _) => ((HtmlEditor)d).StylesChanged()));
    /// <summary>Identifies <see cref="IndentStep"/>.</summary>
    public static readonly DependencyProperty IndentStepProperty = DependencyProperty.Register(nameof(IndentStep), typeof(double),
        typeof(HtmlEditor), new PropertyMetadata(40.0, (d, e) => ((HtmlEditor)d).Session.IndentStep = (double)e.NewValue), v => v is double x && x > 0);
    /// <summary>Identifies <see cref="MaxSourceLength"/>.</summary>
    public static readonly DependencyProperty MaxSourceLengthProperty = DependencyProperty.Register(nameof(MaxSourceLength), typeof(int),
        typeof(HtmlEditor), new PropertyMetadata(0, (d, e) => ((HtmlEditor)d).Session.MaxSourceLength = (int)e.NewValue), v => v is int x && x >= 0);
    /// <summary>Identifies <see cref="MaxImageBytes"/>.</summary>
    public static readonly DependencyProperty MaxImageBytesProperty = DependencyProperty.Register(nameof(MaxImageBytes), typeof(int),
        typeof(HtmlEditor), new PropertyMetadata(1024 * 1024, (d, e) => ((HtmlEditor)d).Session.MaxImageBytes = (int)e.NewValue), v => v is int x && x > 0);
    /// <summary>Identifies <see cref="FontFamilies"/>.</summary>
    public static readonly DependencyProperty FontFamiliesProperty = DependencyProperty.Register(nameof(FontFamilies), typeof(IEnumerable<string>),
        typeof(HtmlEditor), new PropertyMetadata(DefaultFontFamilies, (d, _) => ((HtmlEditor)d).ChromeChanged()));
    /// <summary>Identifies <see cref="FontSizes"/>.</summary>
    public static readonly DependencyProperty FontSizesProperty = DependencyProperty.Register(nameof(FontSizes), typeof(IEnumerable<double>),
        typeof(HtmlEditor), new PropertyMetadata(DefaultFontSizes, (d, _) => ((HtmlEditor)d).ChromeChanged()));
    /// <summary>Identifies <see cref="TextResolver"/>.</summary>
    public static readonly DependencyProperty TextResolverProperty = DependencyProperty.Register(nameof(TextResolver), typeof(Func<string, string?>),
        typeof(HtmlEditor), new PropertyMetadata(null, (d, _) => ((HtmlEditor)d).TextsChanged()));
    /// <summary>Identifies <see cref="PopupScale"/>.</summary>
    public static readonly DependencyProperty PopupScaleProperty = DependencyProperty.Register(nameof(PopupScale), typeof(double),
        typeof(HtmlEditor), new PropertyMetadata(1.0), v => v is double x && double.IsFinite(x) && x > 0);
    private static readonly DependencyPropertyKey HasChangesKey = DependencyProperty.RegisterReadOnly(nameof(HasChanges), typeof(bool),
        typeof(HtmlEditor), new PropertyMetadata(false));
    /// <summary>Identifies the read-only <see cref="HasChanges"/>.</summary>
    public static readonly DependencyProperty HasChangesProperty = HasChangesKey.DependencyProperty;

    /// <summary>The idle time after the last change before <see cref="HtmlSource"/> is updated.</summary>
    public static readonly TimeSpan PushDelay = TimeSpan.FromMilliseconds(300);

    private readonly DispatcherTimer _push;
    private readonly DispatcherTimer _blink;
    private bool _pushing;
    private bool _built;
    private HtmlStyleResolver? _styles;
    private HtmlSurface? _surface;
    private ScrollViewer? _scroller;
    private HtmlSourceView? _source;
    private HtmlEditorToolbar? _toolbar;
    private Border? _frame;
    private DockPanel? _layout;
    private FindBar? _find;
    private double? _desiredX;

    /// <summary>Creates the editor. The surface is built when the control is first loaded.</summary>
    public HtmlEditor()
    {
        // Follows the palette of the parent: a palette change (GridTheme.Mode or host brushes) restyles the view.
        SetResourceReference(PaletteSurfaceProperty, GridTheme.SurfaceKey);
        Session = new HtmlSession();
        Session.SourceLengthExceeded += (_, _) => System.Media.SystemSounds.Beep.Play();
        Session.Changed += (_, _) => OnSessionChanged();
        Session.SelectionChanged += (_, _) => OnSelectionChanged();
        Focusable = true;
        IsTabStop = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        MinHeight = 80;
        _push = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = PushDelay };
        _push.Tick += (_, _) => Flush();
        _blink = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(530) };
        _blink.Tick += (_, _) =>
        {
            CaretOn = !CaretOn;
            _surface?.InvalidateVisual();
        };
        Loaded += (_, _) => EnsureBuilt();
        SizeChanged += (_, _) =>
        {
            if (ToolbarSize == HtmlToolbarSize.Auto) UpdateToolbarSize(false);
        };
        Unloaded += (_, _) =>
        {
            Flush();
            _blink.Stop();
        };
        Material.Scope(this);
    }

    /// <summary>Gets or sets the edited HTML fragment. It binds two-way by default; edits are pushed after an idle time
    /// of 300 ms and immediately when the editor loses keyboard focus. Null is treated as empty.</summary>
    public string? HtmlSource { get => (string?)GetValue(HtmlSourceProperty); set => SetValue(HtmlSourceProperty, value); }
    /// <summary>Gets or sets the consumer stylesheet. It styles only what the editor shows and is never written into
    /// <see cref="HtmlSource"/>; a change re-renders immediately.</summary>
    public string? Css { get => (string?)GetValue(CssProperty); set => SetValue(CssProperty, value); }
    /// <summary>Gets or sets the base CSS used in the light theme and the paper view.</summary>
    public string? LightBaseCss { get => (string?)GetValue(LightBaseCssProperty); set => SetValue(LightBaseCssProperty, value); }
    /// <summary>Gets or sets the base CSS used in the dark theme.</summary>
    public string? DarkBaseCss { get => (string?)GetValue(DarkBaseCssProperty); set => SetValue(DarkBaseCssProperty, value); }
    /// <summary>Gets or sets whether the compact toolbar is shown. Shortcuts keep working without it.</summary>
    public bool ShowToolbar { get => (bool)GetValue(ShowToolbarProperty); set => SetValue(ShowToolbarProperty, value); }
    /// <summary>Gets or sets the toolbar size. The compact sizes keep every tool but replace the style, font and size
    /// drop-downs with menu buttons, so the toolbar fits a small text field. The default is
    /// <see cref="HtmlToolbarSize.Standard"/>.</summary>
    public HtmlToolbarSize ToolbarSize { get => (HtmlToolbarSize)GetValue(ToolbarSizeProperty); set => SetValue(ToolbarSizeProperty, value); }
    /// <summary>Gets or sets the visible tool groups. A hidden tool is also disabled: its shortcuts do nothing and
    /// pasted content of that kind is dropped or flattened.</summary>
    public HtmlEditorTools Tools { get => (HtmlEditorTools)GetValue(ToolsProperty); set => SetValue(ToolsProperty, value); }
    /// <summary>Gets or sets whether the content can only be viewed, selected and copied.</summary>
    public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
    /// <summary>Gets or sets whether the formatted content or the HTML source is shown.</summary>
    public HtmlViewMode ViewMode { get => (HtmlViewMode)GetValue(ViewModeProperty); set => SetValue(ViewModeProperty, value); }
    /// <summary>Gets or sets whether the content is previewed on white paper with the light base CSS and no contrast
    /// correction, as it prints.</summary>
    public bool PaperView { get => (bool)GetValue(PaperViewProperty); set => SetValue(PaperViewProperty, value); }
    /// <summary>Gets or sets the report fields offered by the Insert Field menu, as <see cref="HtmlField"/> items. Chips
    /// that name other fields are shown as invalid.</summary>
    public IEnumerable? Fields { get => (IEnumerable?)GetValue(FieldsProperty); set => SetValue(FieldsProperty, value); }
    /// <summary>Gets or sets one indent step in CSS pixels (1 px = 1 DIP). Must be greater than zero.</summary>
    public double IndentStep { get => (double)GetValue(IndentStepProperty); set => SetValue(IndentStepProperty, value); }
    /// <summary>Gets or sets the largest picture accepted, in bytes.</summary>
    public int MaxImageBytes { get => (int)GetValue(MaxImageBytesProperty); set => SetValue(MaxImageBytesProperty, value); }
    /// <summary>
    /// Gets or sets the longest <see cref="HtmlSource"/> the user can produce, in characters, for example the size of
    /// the database column; 0, the default, means no limit. Typing, pasting, formatting or any other edit that would
    /// make the serialized fragment longer is not applied and the editor beeps. Deleting, undo and redo keep working,
    /// and a longer value from the binding is still shown as it is. The length counts the HTML markup, not only the
    /// visible text. Changes made in Source view are rejected as a whole when they exceed the limit.
    /// </summary>
    public int MaxSourceLength { get => (int)GetValue(MaxSourceLengthProperty); set => SetValue(MaxSourceLengthProperty, value); }
    /// <summary>Gets or sets the font families of the font drop-down. A font outside the list in loaded content is
    /// kept and shown in italics.</summary>
    public IEnumerable<string> FontFamilies { get => (IEnumerable<string>)GetValue(FontFamiliesProperty); set => SetValue(FontFamiliesProperty, value); }
    /// <summary>Gets or sets the font sizes in points of the size drop-down; other sizes can be typed.</summary>
    public IEnumerable<double> FontSizes { get => (IEnumerable<double>)GetValue(FontSizesProperty); set => SetValue(FontSizesProperty, value); }
    /// <summary>Gets or sets the function that localizes the editor's texts: it receives a key of
    /// <see cref="HtmlEditorText.Defaults"/> and returns the text to show, or null to keep the English default. Null (the
    /// default) shows English. A change rebuilds the toolbar.</summary>
    public Func<string, string?>? TextResolver { get => (Func<string, string?>?)GetValue(TextResolverProperty); set => SetValue(TextResolverProperty, value); }
    /// <summary>Gets or sets the scale applied to the menus, pop-ups and dialogs the editor opens, which do not inherit the
    /// transforms of the editor's window. A host that scales its whole interface (a zoom of the UI) sets the same factor
    /// here; the editor itself follows the host transform. Must be finite and greater than zero; the default is 1.</summary>
    public double PopupScale { get => (double)GetValue(PopupScaleProperty); set => SetValue(PopupScaleProperty, value); }
    /// <summary>Gets whether the content changed since it was loaded from <see cref="HtmlSource"/> or since
    /// <see cref="AcceptChanges"/>.</summary>
    public bool HasChanges { get => (bool)GetValue(HasChangesProperty); private set => SetValue(HasChangesKey, value); }
    /// <summary>Gets the renderer-neutral editing session, for tests and advanced hosts.</summary>
    public HtmlSession Session { get; }

    internal bool CaretOn { get; private set; } = true;
    internal HtmlStyleResolver Styles => _styles ??= CreateStyles();
    internal bool IsDark => GridTheme.IsDark(this);
    internal IReadOnlySet<string>? KnownFields => FieldList().Count == 0 ? null : FieldList().Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
    internal HtmlElement? SelectedImage { get; set; }
    internal HtmlSurface? Surface => _surface;
    internal HtmlSourceView? SourceView => _source;
    internal HtmlEditorToolbar? Toolbar => _toolbar;

    internal IReadOnlyList<HtmlField> FieldList() => Fields?.OfType<HtmlField>().ToList() ?? [];

    /// <summary>Gets a localized text of <see cref="HtmlEditorText"/>.</summary>
    internal string T(string key) => HtmlEditorText.Get(TextResolver, key);

    /// <summary>Formats a localized text of <see cref="HtmlEditorText"/> with the current culture.</summary>
    internal string F(string key, params object?[] args) => HtmlEditorText.Format(TextResolver, key, args);

    /// <summary>Gets the localized label of a command.</summary>
    internal string Label(Em.Editing.EditorCommand command) => T(HtmlEditorText.CommandKey(command.Id));

    /// <summary>Gets the localized label of a command by identifier.</summary>
    internal string Label(string commandId) => HtmlCommands.Get(commandId) is { } command ? Label(command) : commandId;

    /// <summary>Localizes a known message of a rejected edit; other texts are returned unchanged.</summary>
    internal string Reason(string message) => HtmlEditorText.MessageKey(message) is { } key ? T(key) : message;

    /// <summary>Applies <see cref="PopupScale"/> to the root of a menu, pop-up or dialog the editor opens.</summary>
    internal void ScalePopup(FrameworkElement root)
    {
        root.LayoutTransform = PopupTransform();
        // Submenus open in pop-ups of their own, which do not inherit the menu transform.
        if (root is ContextMenu menu && menu.Tag is not ScaledMenuTag)
        {
            menu.Tag = ScaledMenuTag.Instance;
            menu.AddHandler(MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is MenuItem item && item.Template?.FindName("PART_Popup", item) is System.Windows.Controls.Primitives.Popup { Child: FrameworkElement child })
                    child.LayoutTransform = PopupTransform();
            }));
        }
    }

    private Transform PopupTransform()
    {
        double scale = PopupScale;
        return Math.Abs(scale - 1) < 0.0001 ? Transform.Identity : new ScaleTransform(scale, scale);
    }

    private sealed class ScaledMenuTag
    {
        public static readonly ScaledMenuTag Instance = new();
    }

    private void TextsChanged()
    {
        _toolbar?.Rebuild();
        _find?.ApplyTexts();
    }

    /// <summary>The toolbar size in use: <see cref="ToolbarSize"/>, or the size picked from the height for Auto.</summary>
    internal HtmlToolbarSize EffectiveToolbarSize { get; private set; } = HtmlToolbarSize.Standard;

    private void UpdateToolbarSize(bool rebuild)
    {
        var size = ToolbarSize == HtmlToolbarSize.Auto ? AutoToolbarSize(ActualHeight, EffectiveToolbarSize) : ToolbarSize;
        if (size == EffectiveToolbarSize && !rebuild) return;
        EffectiveToolbarSize = size;
        _toolbar?.Rebuild();
    }

    /// <summary>Picks the Auto toolbar size for an editor height. Shrinking uses the 120/200 DIP thresholds; growing back
    /// needs 30 DIPs more, which is larger than any change of the bar height, so an auto-sized editor cannot flip.</summary>
    internal static HtmlToolbarSize AutoToolbarSize(double height, HtmlToolbarSize current)
    {
        if (height <= 0 || double.IsNaN(height)) return current;
        static int Rank(HtmlToolbarSize s) => s switch { HtmlToolbarSize.Compact16 => 0, HtmlToolbarSize.Compact24 => 1, _ => 2 };
        static HtmlToolbarSize Pick(double h, double small, double medium) =>
            h < small ? HtmlToolbarSize.Compact16 : h < medium ? HtmlToolbarSize.Compact24 : HtmlToolbarSize.Standard;
        var shrink = Pick(height, 120, 200);
        if (Rank(shrink) <= Rank(current)) return shrink;
        var grow = Pick(height, 150, 230);
        return Rank(grow) > Rank(current) ? grow : current;
    }

    /// <summary>Marks the current content as unchanged.</summary>
    public void AcceptChanges()
    {
        Session.AcceptChanges();
        HasChanges = false;
    }

    /// <summary>Pushes pending edits to <see cref="HtmlSource"/> now. Safe to call from any thread.</summary>
    public void Flush()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(Flush);
            return;
        }
        _push.Stop();
        if (ViewMode == HtmlViewMode.Source && _source is not null && !IsReadOnly) ApplySource();
        var html = Session.Html;
        if (html == (HtmlSource ?? string.Empty)) return;
        _pushing = true;
        try
        {
            SetCurrentValue(HtmlSourceProperty, html);
        }
        finally
        {
            _pushing = false;
        }
    }

    /// <summary>Reads a picture file on a background thread and inserts it at the caret on the UI thread. Only PNG,
    /// JPEG and GIF files up to <see cref="MaxImageBytes"/> are accepted. Safe to call from any thread.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The result message: null when inserted, otherwise the reason.</returns>
    public async Task<string?> InsertPictureFileAsync(string path)
    {
        byte[] data = await Task.Run(() => File.ReadAllBytes(path)).ConfigureAwait(false);
        return await Dispatcher.InvokeAsync(() =>
        {
            var result = Session.InsertImage(data, Path.GetFileNameWithoutExtension(path));
            return result.Accepted || result.Reason is not { } reason ? null : Reason(reason);
        });
    }

    private void OnHtmlSourceChanged(string? html)
    {
        if (_pushing) return;
        _push.Stop();
        Session.Load(html);
        HasChanges = false;
        SelectedImage = null;
    }

    private void OnSessionChanged()
    {
        HasChanges = Session.HasChanges;
        SelectedImage = SelectedImage?.Parent is null ? null : SelectedImage;
        // Edits rename elements and change attributes in place, so computed styles cached per element go stale.
        _styles?.Invalidate();
        _surface?.Relayout();
        _push.Stop();
        _push.Start();
        _toolbar?.Refresh();
    }

    private void OnSelectionChanged()
    {
        CaretOn = true;
        _blink.Stop();
        if (IsKeyboardFocusWithin) _blink.Start();
        _surface?.InvalidateVisual();
        _surface?.RevealCaret();
        _toolbar?.Refresh();
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == GridTheme.ModeProperty) StylesChanged();
    }

    private static readonly DependencyProperty PaletteSurfaceProperty = DependencyProperty.Register("PaletteSurface",
        typeof(Brush), typeof(HtmlEditor), new PropertyMetadata(null, (d, _) => ((HtmlEditor)d).StylesChanged()));

    // The base CSS styles the view only; it is never written to HtmlSource.
    private HtmlStyleResolver CreateStyles()
    {
        bool dark = IsDark && !PaperView;
        var baseCss = dark ? DarkBaseCss : LightBaseCss;
        // With a host palette, the built-in base CSS takes the host colours so the content matches the window.
        if (GridTheme.UseHostPalette && !PaperView && baseCss == (dark ? HtmlBaseCss.Dark : HtmlBaseCss.Light) && PaletteColors() is { } colors)
            baseCss = HtmlBaseCss.Create(colors);
        return new HtmlStyleResolver(baseCss, Css, dark ? CssColorScheme.Dark : CssColorScheme.Light);
    }

    private HtmlBaseColors? PaletteColors()
    {
        CssColor? Role(string role) => TryFindResource("MatrixGrid.Brush." + role) is SolidColorBrush { Color: var c }
            ? new CssColor(c.R, c.G, c.B, c.A) : null;
        if (Role("OnSurface") is not { } text || Role("SurfaceContainerLowest") is not { } canvas)
            return null;
        var fallback = IsDark ? HtmlBaseCss.DarkColors : HtmlBaseCss.LightColors;
        return new HtmlBaseColors(text, canvas, Role("Primary") ?? fallback.Link, Role("OutlineVariant") ?? fallback.Rule,
            Role("SurfaceContainerHigh") ?? fallback.HeaderFill, Role("SecondaryContainer") ?? fallback.ChipFill,
            Role("OnSecondaryContainer") ?? fallback.ChipText);
    }

    private void StylesChanged()
    {
        _styles = null;
        _surface?.Relayout();
        _toolbar?.Rebuild();
    }

    private void ChromeChanged()
    {
        Session.IsReadOnly = IsReadOnly;
        Session.Tools = Tools;
        if (_toolbar is not null) _toolbar.Visibility = ShowToolbar ? Visibility.Visible : Visibility.Collapsed;
        _toolbar?.Rebuild();
        if (_source is not null) _source.IsReadOnly = IsReadOnly;
        UpdateFrame();
        _surface?.InvalidateVisual();
    }

    internal void EnsureBuilt()
    {
        if (_built) return;
        _built = true;
        Session.IsReadOnly = IsReadOnly;
        Session.Tools = Tools;
        Session.IndentStep = IndentStep;
        Session.MaxImageBytes = MaxImageBytes;
        Session.MaxSourceLength = MaxSourceLength;
        _surface = new HtmlSurface(this);
        _scroller = new ScrollViewer
        {
            Content = _surface, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, CanContentScroll = false,
        };
        _surface.Scroller = _scroller;
        _toolbar = new HtmlEditorToolbar(this) { Visibility = ShowToolbar ? Visibility.Visible : Visibility.Collapsed };
        _find = new FindBar(this) { Visibility = Visibility.Collapsed };
        _layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_toolbar, Dock.Top);
        DockPanel.SetDock(_find, Dock.Top);
        _layout.Children.Add(_toolbar);
        _layout.Children.Add(_find);
        _layout.Children.Add(_scroller);
        _frame = new Border { Child = _layout, CornerRadius = new CornerRadius(8), ClipToBounds = true, SnapsToDevicePixels = true };
        _layout.SizeChanged += (_, _) => ClipLayout();
        Material.Paint(_frame, Border.BackgroundProperty, "SurfaceContainerLowest");
        Content = _frame;
        UpdateFrame();
        if (ViewMode == HtmlViewMode.Source) OnViewModeChanged(HtmlViewMode.Design);
        _toolbar.Rebuild();
    }

    private void UpdateFrame()
    {
        if (_frame is null) return;
        bool focused = IsKeyboardFocusWithin && !IsReadOnly;
        _frame.BorderThickness = new Thickness(focused ? 2 : 1);
        Material.Paint(_frame, Border.BorderBrushProperty, focused ? "Primary" : "OutlineVariant");
        ClipLayout();
    }

    /// <summary>Clips the toolbar and content to the inner rounded corners of the frame. Border does not clip its child to
    /// the corner radius, so the square toolbar and Source view backgrounds would cover the rounded corners, most visibly
    /// with the 2-DIP focus border.</summary>
    private void ClipLayout()
    {
        if (_frame is null || _layout is null || _layout.ActualWidth <= 0 || _layout.ActualHeight <= 0) return;
        double radius = Math.Max(0, _frame.CornerRadius.TopLeft - _frame.BorderThickness.Left);
        _layout.Clip = new RectangleGeometry(new Rect(0, 0, _layout.ActualWidth, _layout.ActualHeight), radius, radius);
    }

    /// <inheritdoc/>
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        UpdateFrame();
        if (IsKeyboardFocusWithin)
        {
            _blink.Start();
        }
        else
        {
            _blink.Stop();
            Flush();
        }
        _surface?.InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus == this && _surface is not null && ViewMode == HtmlViewMode.Design) _surface.Focus();
    }

    private void OnViewModeChanged(HtmlViewMode old)
    {
        if (!_built || _layout is null || _scroller is null) return;
        if (ViewMode == HtmlViewMode.Source)
        {
            _source ??= new HtmlSourceView(this);
            _source.IsReadOnly = IsReadOnly;
            _source.Text = HtmlSourceFormatter.Format(Session.Html);
            _layout.Children.Remove(_scroller);
            if (!_layout.Children.Contains(_source)) _layout.Children.Add(_source);
            _source.FocusEditor();
        }
        else
        {
            if (old == HtmlViewMode.Source && _source is not null && !IsReadOnly) ApplySource();
            if (_source is not null) _layout.Children.Remove(_source);
            if (!_layout.Children.Contains(_scroller)) _layout.Children.Add(_scroller);
            _surface?.Focus();
        }
        _toolbar?.Rebuild();
    }

    private void ApplySource()
    {
        if (_source is null) return;
        var cleaned = HtmlSanitizer.Sanitize(_source.Text);
        if (cleaned != Session.Html) Session.SetHtml(cleaned);
    }

    // ------------------------------------------------------------------------------------------------ commands

    internal bool CanRun(string id)
    {
        if (ViewMode == HtmlViewMode.Source)
            return id is HtmlCommands.Undo or HtmlCommands.Redo ? !IsReadOnly && Tools.HasFlag(HtmlEditorTools.History) :
                id is HtmlCommands.Source or HtmlCommands.Find or HtmlCommands.Copy or HtmlCommands.SelectAll;
        if (id == HtmlCommands.Undo) return Session.CanExecute(id).Accepted;
        if (id == HtmlCommands.Redo) return Session.CanExecute(id).Accepted;
        var r = Session.CanExecute(id);
        if (!r.Accepted) return false;
        bool inTable = Session.GetFormatState().InTable;
        if (HtmlCommands.Get(id)?.Parent == HtmlCommands.Table && id != HtmlCommands.InsertTable) return inTable;
        if (id == HtmlCommands.Unlink) return Session.GetFormatState().LinkHref is not null || !Session.Selection.IsCollapsed;
        return true;
    }

    internal void Run(string id, object? argument = null)
    {
        if (!CanRun(id)) return;
        if (ViewMode == HtmlViewMode.Source && _source is not null)
        {
            switch (id)
            {
                case HtmlCommands.Undo: _source.Undo(); return;
                case HtmlCommands.Redo: _source.Redo(); return;
                case HtmlCommands.Source: ViewMode = HtmlViewMode.Design; return;
                case HtmlCommands.Find: _find?.Open(false); return;
                case HtmlCommands.Copy: _source.Copy(); return;
                case HtmlCommands.SelectAll: _source.SelectAll(); return;
            }
            return;
        }
        string? message = null;
        switch (id)
        {
            case HtmlCommands.Source: ViewMode = HtmlViewMode.Source; return;
            case HtmlCommands.PaperView: PaperView = !PaperView; return;
            case HtmlCommands.Find: _find?.Open(false); return;
            case HtmlCommands.Replace: _find?.Open(true); return;
            case HtmlCommands.Copy: CopyToClipboard(false); return;
            case HtmlCommands.Cut: CopyToClipboard(true); return;
            case HtmlCommands.Paste: PasteFromClipboard(false); return;
            case HtmlCommands.PastePlain: PasteFromClipboard(true); return;
            case HtmlCommands.Link when argument is null: HtmlDialogs.Link(this); return;
            case HtmlCommands.Paragraph when argument is null: HtmlDialogs.Paragraph(this); return;
            case HtmlCommands.InsertTable when argument is null: HtmlDialogs.TableSize(this); return;
            case HtmlCommands.ColumnWidth when argument is null: HtmlDialogs.ColumnWidth(this); return;
            case HtmlCommands.Picture: message = PickPicture(); break;
            default:
                var result = Session.Execute(id, argument);
                if (!result.Accepted && result.Reason is { } reason && argument is not null) message = reason;
                break;
        }
        if (message is not null) HtmlDialogs.Message(this, Reason(message));
        _surface?.Focus();
    }

    private string? PickPicture()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = T("Picture.Filter") + " (*.png;*.jpg;*.jpeg;*.gif)|*.png;*.jpg;*.jpeg;*.gif" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return null;
        var data = File.ReadAllBytes(dialog.FileName);
        var r = Session.InsertImage(data, Path.GetFileNameWithoutExtension(dialog.FileName));
        return r.Accepted ? null : r.Reason;
    }

    // ------------------------------------------------------------------------------------------------ clipboard

    internal void CopyToClipboard(bool cut)
    {
        if (Session.Selection.IsCollapsed) return;
        var html = Session.GetSelectedHtml();
        var text = HtmlPlainText.ToPlainText(html);
        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.Html, ClipboardHtml(html));
            data.SetData(DataFormats.UnicodeText, text);
            Clipboard.SetDataObject(data, true);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return;
        }
        if (cut) Session.DeleteSelection();
    }

    /// <summary>Builds a Windows CF_HTML clipboard block around a fragment.</summary>
    /// <param name="fragment">The fragment.</param>
    /// <returns>The clipboard text.</returns>
    internal static string ClipboardHtml(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        string pre = "<html><body><!--StartFragment-->", post = "<!--EndFragment--></body></html>";
        int headerLength = string.Format(header, 0, 0, 0, 0).Length;
        int startHtml = headerLength;
        int startFragment = startHtml + Encoding.UTF8.GetByteCount(pre);
        int endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        int endHtml = endFragment + Encoding.UTF8.GetByteCount(post);
        return string.Format(header, startHtml, endHtml, startFragment, endFragment) + pre + fragment + post;
    }

    internal void PasteFromClipboard(bool plain)
    {
        try
        {
            if (!plain && Clipboard.ContainsData(DataFormats.Html) && Clipboard.GetData(DataFormats.Html) is string html)
            {
                Session.PasteHtml(html);
                return;
            }
            if (!plain && Tools.HasFlag(HtmlEditorTools.Picture) && Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = new MemoryStream();
                encoder.Save(stream);
                var result = Session.InsertImage(stream.ToArray());
                if (!result.Accepted && result.Reason is { } reason) HtmlDialogs.Message(this, Reason(reason));
                return;
            }
            if (Clipboard.ContainsText()) Session.PastePlainText(Clipboard.GetText());
        }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }

    // ------------------------------------------------------------------------------------------------ keyboard

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || ViewMode == HtmlViewMode.Source || _surface is null || !_surface.IsKeyboardFocused) return;
        e.Handled = HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
    }

    internal bool HandleKey(Key key, ModifierKeys mods)
    {
        bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift);
        if (ctrl)
        {
            string? id = key switch
            {
                Key.B => HtmlCommands.Bold,
                Key.I => HtmlCommands.Italic,
                Key.U => HtmlCommands.Underline,
                Key.Z => HtmlCommands.Undo,
                Key.Y => HtmlCommands.Redo,
                Key.K => HtmlCommands.Link,
                Key.F => HtmlCommands.Find,
                Key.H => HtmlCommands.Replace,
                Key.L => HtmlCommands.AlignLeft,
                Key.E => HtmlCommands.AlignCenter,
                Key.R => HtmlCommands.AlignRight,
                Key.J => HtmlCommands.AlignJustify,
                Key.M => shift ? HtmlCommands.Outdent : HtmlCommands.Indent,
                Key.C => HtmlCommands.Copy,
                Key.X => HtmlCommands.Cut,
                Key.V => shift ? HtmlCommands.PastePlain : HtmlCommands.Paste,
                Key.A => HtmlCommands.SelectAll,
                Key.Space => HtmlCommands.ClearFormat,
                Key.OemPlus => shift ? HtmlCommands.Superscript : HtmlCommands.Subscript,
                _ => null
            };
            if (id is not null)
            {
                if (id == HtmlCommands.SelectAll) Session.SelectAll();
                else Run(id);
                return true;
            }
            if (key == Key.Tab) return false; // Ctrl+Tab moves focus out
        }
        switch (key)
        {
            case Key.Back:
                if (SelectedImage is { } img) { Session.RemoveElement(img); SelectedImage = null; }
                else if (ctrl) DeleteWord(false);
                else Session.DeleteBackward();
                return true;
            case Key.Delete:
                if (SelectedImage is { } img2) { Session.RemoveElement(img2); SelectedImage = null; }
                else if (ctrl) DeleteWord(true);
                else Session.DeleteForward();
                return true;
            case Key.Enter:
                if (shift) Session.InsertLineBreak();
                else Session.InsertParagraph();
                return true;
            case Key.Tab:
                if (Session.GetFormatState().InTable) Session.MoveToCell(shift);
                else if (shift) Session.Outdent();
                else Session.Indent();
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown:
                _surface?.MoveCaret(key, shift, ctrl, ref _desiredX);
                SelectedImage = null;
                return true;
            case Key.Escape:
                if (_find?.Visibility == Visibility.Visible) { _find.Close(); return true; }
                if (SelectedImage is not null) { SelectedImage = null; _surface?.InvalidateVisual(); return true; }
                return false;
        }
        return false;
    }

    private void DeleteWord(bool forward)
    {
        if (!Session.Selection.IsCollapsed) { Session.DeleteSelection(); return; }
        var focus = Session.Selection.Focus;
        if (focus.Node is not HtmlText t) { if (forward) Session.DeleteForward(); else Session.DeleteBackward(); return; }
        int i = focus.Offset;
        if (forward)
        {
            while (i < t.Text.Length && char.IsWhiteSpace(t.Text[i])) i++;
            while (i < t.Text.Length && !char.IsWhiteSpace(t.Text[i])) i++;
        }
        else
        {
            while (i > 0 && char.IsWhiteSpace(t.Text[i - 1])) i--;
            while (i > 0 && !char.IsWhiteSpace(t.Text[i - 1])) i--;
        }
        if (i == focus.Offset) { if (forward) Session.DeleteForward(); else Session.DeleteBackward(); return; }
        Session.Selection = new HtmlSelection(focus, new HtmlPosition(t, i));
        Session.DeleteSelection();
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || ViewMode == HtmlViewMode.Source || string.IsNullOrEmpty(e.Text)) return;
        if (e.Text.Any(char.IsControl)) return;
        SelectedImage = null;
        Session.InsertText(e.Text);
        e.Handled = true;
    }

    internal void ShowFind() => _find?.Open(false);
}
