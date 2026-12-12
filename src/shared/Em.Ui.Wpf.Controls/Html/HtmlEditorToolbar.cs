using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Em.Controls.Html.Css;
using Em.Controls.Html.Editing;
using Em.Controls.Grid.Menus;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>The compact toolbar of the HTML editor, built from the command catalog in the groups of FigCraft page
/// 100 HtmlEditor. Trailing groups move into a More menu when the editor is narrow.</summary>
internal sealed class HtmlEditorToolbar : Border
{
    private readonly HtmlEditor _owner;
    private readonly List<(Button Button, string Id)> _buttons = [];
    private readonly List<(FrameworkElement Group, HtmlEditorTools Tool, string[] Ids)> _groups = [];
    private readonly StackPanel _line = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _bar = new() { LastChildFill = true };
    private ComboBox? _block, _class, _family, _size;
    private Button? _more;
    private bool _syncing;
    internal string LastTextColor { get; set; } = "#C00000";
    internal string LastHighlight { get; set; } = "#FFE08A";
    internal List<string> RecentColors { get; } = [];

    /// <summary>The measurements of one toolbar size.</summary>
    internal sealed record Metrics(double Bar, double Button, double Icon, double Gap, double Divider, double DividerSpace, double Edge, double Arrow, bool Compact)
    {
        public static Metrics For(HtmlToolbarSize size) => size switch
        {
            HtmlToolbarSize.Compact24 => new(28, 24, 16, 1, 16, 3, 4, 12, true),
            HtmlToolbarSize.Compact16 => new(20, 16, 12, 1, 12, 2, 2, 10, true),
            _ => new(48, 32, 20, 2, 24, 5, 8, 18, false),
        };
    }

    private Metrics _m = Metrics.For(HtmlToolbarSize.Standard);
    private Button? _styleMenu, _fontMenu;

    internal Metrics Sizes => _m;

    public HtmlEditorToolbar(HtmlEditor owner)
    {
        _owner = owner;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Material.Paint(this, BackgroundProperty, "SurfaceContainer");
        Material.Paint(this, BorderBrushProperty, "OutlineVariant");
        Child = _bar;
        ApplyMetrics();
        SizeChanged += (_, _) => Fit();
    }

    private void ApplyMetrics()
    {
        _m = Metrics.For(_owner.EffectiveToolbarSize);
        Height = _m.Bar;
        _bar.Margin = new Thickness(_m.Edge, 0, _m.Edge, 0);
    }

    /// <summary>A toolbar icon at the size of the current metrics; the 20-DIP glyphs are scaled.</summary>
    private FrameworkElement Glyph(string key)
    {
        var icon = EditorToolbar.Icon(key);
        if (_m.Icon == 20) return icon;
        return new Viewbox { Width = _m.Icon, Height = _m.Icon, Stretch = Stretch.Uniform, Child = icon, IsHitTestVisible = false };
    }

    /// <summary>Sizes an icon button to the current metrics.</summary>
    private Button Sized(Button button)
    {
        button.Width = _m.Button;
        button.Height = _m.Button;
        button.MinWidth = 0;
        button.MinHeight = 0;
        button.Padding = new Thickness(0);
        return button;
    }

    private bool ReadOnlyView => _owner.IsReadOnly;

    internal IReadOnlyList<(FrameworkElement Group, HtmlEditorTools Tool, string[] Ids)> Groups => _groups;

    internal IEnumerable<string> VisibleCommandIds => _groups.Where(g => g.Group.Visibility == Visibility.Visible).SelectMany(g => g.Ids);

    internal IEnumerable<string> OverflowCommandIds => _groups.Where(g => g.Group.Visibility != Visibility.Visible).SelectMany(g => g.Ids);

    public void Rebuild()
    {
        _buttons.Clear();
        _groups.Clear();
        _line.Children.Clear();
        _bar.Children.Clear();
        _block = _class = _family = _size = null;
        _styleMenu = _fontMenu = null;
        ApplyMetrics();
        var tools = _owner.Tools;
        bool source = _owner.ViewMode == HtmlViewMode.Source;
        if (ReadOnlyView)
        {
            AddGroup(HtmlEditorTools.None, Button(HtmlCommands.Copy));
            if (tools.HasFlag(HtmlEditorTools.Find)) AddGroup(HtmlEditorTools.Find, Button(HtmlCommands.Find));
            var view = new List<FrameworkElement>();
            if (tools.HasFlag(HtmlEditorTools.Source)) view.Add(Button(HtmlCommands.Source));
            if (tools.HasFlag(HtmlEditorTools.PaperView) && !source) view.Add(Button(HtmlCommands.PaperView));
            if (view.Count > 0) AddGroup(HtmlEditorTools.Source, [.. view]);
            var chip = ReadOnlyChip();
            DockPanel.SetDock(chip, Dock.Right);
            _bar.Children.Add(chip);
        }
        else
        {
            if (tools.HasFlag(HtmlEditorTools.History)) AddGroup(HtmlEditorTools.History, Button(HtmlCommands.Undo), Button(HtmlCommands.Redo));
            bool block = tools.HasFlag(HtmlEditorTools.BlockStyle);
            bool classes = tools.HasFlag(HtmlEditorTools.ClassStyle) && CssStylesheet.Parse(_owner.Css).ClassStyles().Count > 0;
            if (_m.Compact)
            {
                // Compact sizes have no drop-down boxes: style and font open menus instead.
                if (block || classes) AddGroup(HtmlEditorTools.BlockStyle, _styleMenu = StyleMenuButton(block, classes));
                if (tools.HasFlag(HtmlEditorTools.Font)) AddGroup(HtmlEditorTools.Font, _fontMenu = FontMenuButton());
            }
            else
            {
                var styles = new List<FrameworkElement>();
                if (block) styles.Add(_block = BlockBox());
                if (classes) styles.Add(_class = ClassBox());
                if (styles.Count > 0) AddGroup(HtmlEditorTools.BlockStyle, [.. styles]);
                if (tools.HasFlag(HtmlEditorTools.Font)) AddGroup(HtmlEditorTools.Font, _family = FamilyBox(), _size = SizeBox());
            }
            var text = new List<FrameworkElement>();
            if (tools.HasFlag(HtmlEditorTools.TextStyle))
                text.AddRange([Button(HtmlCommands.Bold), Button(HtmlCommands.Italic), Button(HtmlCommands.Underline), Button(HtmlCommands.Strikethrough)]);
            if (tools.HasFlag(HtmlEditorTools.Script)) text.AddRange([Button(HtmlCommands.Subscript), Button(HtmlCommands.Superscript)]);
            if (text.Count > 0) AddGroup(HtmlEditorTools.TextStyle, [.. text]);
            if (tools.HasFlag(HtmlEditorTools.Color))
                AddGroup(HtmlEditorTools.Color, ColorSplit(HtmlCommands.FontColor), ColorSplit(HtmlCommands.Highlight));
            var para = new List<FrameworkElement>();
            if (tools.HasFlag(HtmlEditorTools.Alignment))
                para.AddRange([Button(HtmlCommands.AlignLeft), Button(HtmlCommands.AlignCenter), Button(HtmlCommands.AlignRight), Button(HtmlCommands.AlignJustify)]);
            if (tools.HasFlag(HtmlEditorTools.Indent)) para.AddRange([Button(HtmlCommands.Outdent), Button(HtmlCommands.Indent)]);
            if (tools.HasFlag(HtmlEditorTools.Paragraph)) para.Add(Button(HtmlCommands.Paragraph));
            if (para.Count > 0) AddGroup(HtmlEditorTools.Alignment, [.. para]);
            if (tools.HasFlag(HtmlEditorTools.List)) AddGroup(HtmlEditorTools.List, Button(HtmlCommands.Bullets), Button(HtmlCommands.Numbering));
            var insert = new List<FrameworkElement>();
            if (tools.HasFlag(HtmlEditorTools.Link)) insert.Add(Button(HtmlCommands.Link));
            if (tools.HasFlag(HtmlEditorTools.Table)) insert.Add(TableSplit());
            if (tools.HasFlag(HtmlEditorTools.Picture)) insert.Add(Button(HtmlCommands.Picture));
            if (tools.HasFlag(HtmlEditorTools.Field)) insert.Add(FieldSplit());
            if (insert.Count > 0) AddGroup(HtmlEditorTools.Link, [.. insert]);
            var misc = new List<FrameworkElement>();
            if (tools.HasFlag(HtmlEditorTools.ClearFormat)) misc.Add(Button(HtmlCommands.ClearFormat));
            if (tools.HasFlag(HtmlEditorTools.Find)) misc.Add(Button(HtmlCommands.Find));
            if (misc.Count > 0) AddGroup(HtmlEditorTools.ClearFormat, [.. misc]);
            var view = new List<FrameworkElement>();
            if (tools.HasFlag(HtmlEditorTools.Source)) view.Add(Button(HtmlCommands.Source));
            if (tools.HasFlag(HtmlEditorTools.PaperView)) view.Add(Button(HtmlCommands.PaperView));
            if (view.Count > 0) AddGroup(HtmlEditorTools.Source, [.. view]);
        }
        _more = Sized(Material.IconButton("MoreHoriz", _owner.T("Toolbar.More")));
        _more.Content = Glyph("MoreHoriz");
        _more.Focusable = false;
        _more.Click += (_, _) => OpenOverflow();
        DockPanel.SetDock(_more, Dock.Right);
        _bar.Children.Add(_more);
        _bar.Children.Add(_line);
        Refresh();
        Fit();
    }

    private void AddGroup(HtmlEditorTools tool, params FrameworkElement[] items)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_line.Children.Count > 0)
        {
            var divider = new Border { Width = 1, Height = _m.Divider, Margin = new Thickness(_m.DividerSpace, 0, _m.DividerSpace + 1, 0) };
            Material.Paint(divider, Border.BackgroundProperty, "OutlineVariant");
            group.Children.Add(divider);
        }
        foreach (var item in items)
        {
            item.Margin = new Thickness(0, 0, _m.Gap, 0);
            group.Children.Add(item);
        }
        var ids = items.SelectMany(IdsOf).ToArray();
        _groups.Add((group, tool, ids));
        _line.Children.Add(group);
    }

    private IEnumerable<string> IdsOf(FrameworkElement e) => e.Tag switch
    {
        string id => [id],
        string[] ids => ids,
        _ => []
    };

    internal void Fit(double? width = null)
    {
        if (_more is null) return;
        double actual = width ?? ActualWidth;
        double available = Math.Max(0, actual - 2 * _m.Edge - _m.Button - 8);
        double used = 0;
        bool overflow = false;
        foreach (var (group, _, _) in _groups)
        {
            group.Visibility = Visibility.Visible;
            group.Measure(new Size(double.PositiveInfinity, _m.Bar));
            used += group.DesiredSize.Width;
            if (overflow || (used > available && actual > 0 && group != _groups[0].Group && !ReadOnlyView))
            {
                overflow = true;
                group.Visibility = Visibility.Collapsed;
            }
        }
        // Keep at least the first groups: History, block style and the text style.
        _more.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------------------------------------ controls

    private Button Button(string id)
    {
        var command = HtmlCommands.Get(id)!;
        string label = _owner.Label(command);
        var button = Sized(Material.IconButton(command.IconKey, label));
        button.Content = Glyph(command.IconKey);
        button.Focusable = false;
        button.Tag = id;
        button.ToolTip = command.Shortcut is null ? label : _owner.F("Toolbar.ShortcutTip", label, command.Shortcut);
        button.Click += (_, _) => _owner.Run(id);
        _buttons.Add((button, id));
        return button;
    }

    private FrameworkElement Split(string id, string icon, Action main, Action<FrameworkElement> drop, Brush? swatch = null)
    {
        var command = HtmlCommands.Get(id)!;
        var left = Material.Button("", "ToolbarButton");
        left.Focusable = false;
        left.Height = _m.Button;
        left.Width = _m.Button - 2;
        left.MinWidth = 0;
        left.MinHeight = 0;
        left.Padding = new Thickness(0);
        var glyph = new System.Windows.Controls.Grid();
        glyph.Children.Add(Glyph(icon));
        if (swatch is not null)
        {
            double bar = _m.Compact ? 2 : 3;
            glyph.Children.Add(new Border { Height = bar, Width = _m.Icon * 0.8, Background = swatch, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -bar) });
        }
        left.Content = glyph;
        string label = _owner.Label(command);
        left.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(left, label);
        left.Click += (_, _) => main();
        var arrow = Material.Button("", "ToolbarButton");
        arrow.Focusable = false;
        arrow.Height = _m.Button;
        arrow.Width = _m.Arrow;
        arrow.MinWidth = 0;
        arrow.MinHeight = 0;
        arrow.Padding = new Thickness(0);
        arrow.Content = Material.Icon("ChevronDown", _m.Compact ? _m.Icon * 0.75 : 16);
        arrow.ToolTip = _owner.F("Toolbar.Options", label);
        System.Windows.Automation.AutomationProperties.SetName(arrow, _owner.F("Toolbar.Options", label));
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Tag = new[] { id } };
        arrow.Click += (_, _) => drop(panel);
        panel.Children.Add(left);
        panel.Children.Add(arrow);
        _buttons.Add((left, id));
        _buttons.Add((arrow, id));
        return panel;
    }

    private FrameworkElement ColorSplit(string id)
    {
        bool text = id == HtmlCommands.FontColor;
        var swatch = new SolidColorBrush(ToColor(text ? LastTextColor : LastHighlight));
        return Split(id, text ? "FontColor" : "Highlight",
            () => _owner.Run(id, text ? LastTextColor : LastHighlight),
            target => HtmlDialogs.ColorPicker(_owner, target, id), swatch);
    }

    internal static Color ToColor(string css) => CssColor.TryParse(css, out var c) ? Color.FromArgb(c.A, c.R, c.G, c.B) : Colors.Transparent;

    private FrameworkElement TableSplit() => Split(HtmlCommands.Table, "Table",
        () => _owner.Run(HtmlCommands.InsertTable),
        target => OpenMenu(target, HtmlCommands.All.Where(c => c.Parent == HtmlCommands.Table).ToList()));

    private FrameworkElement FieldSplit() => Split(HtmlCommands.Field, "DataField",
        () => HtmlDialogs.FieldPicker(_owner, _buttons.Last(b => b.Id == HtmlCommands.Field).Button),
        target => HtmlDialogs.FieldPicker(_owner, target));

    private (string Label, string Tag)[] BlockStyles =>
        [(_owner.T("Block.Normal"), "p"), (_owner.T("Block.Heading1"), "h1"), (_owner.T("Block.Heading2"), "h2"),
         (_owner.T("Block.Heading3"), "h3"), (_owner.T("Block.Quote"), "blockquote")];

    /// <summary>A compact menu button: an icon with a small chevron that opens a menu below it.</summary>
    private Button MenuButton(string id, string icon, string name, Action<FrameworkElement> open)
    {
        var button = Material.Button("", "ToolbarButton");
        button.Focusable = false;
        button.Height = _m.Button;
        button.Width = _m.Button + _m.Arrow - 4;
        button.MinWidth = 0;
        button.MinHeight = 0;
        button.Padding = new Thickness(0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(Glyph(icon));
        row.Children.Add(Material.Icon("ChevronDown", _m.Icon * 0.75));
        button.Content = row;
        button.ToolTip = name;
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => open(button);
        _buttons.Add((button, id));
        return button;
    }

    private Button StyleMenuButton(bool block, bool classes)
    {
        string id = block ? HtmlCommands.BlockStyle : HtmlCommands.ClassStyle;
        var button = MenuButton(id, "Styles", _owner.T("Toolbar.ParagraphStyle"), OpenStyleMenu);
        button.Tag = block && classes ? new[] { HtmlCommands.BlockStyle, HtmlCommands.ClassStyle } : new[] { id };
        return button;
    }

    private Button FontMenuButton()
    {
        var button = MenuButton(HtmlCommands.FontFamily, "FontSize", _owner.T("Toolbar.Font"), OpenFontMenu);
        button.Tag = new[] { HtmlCommands.FontFamily, HtmlCommands.FontSize };
        return button;
    }

    private HtmlFormatState CurrentState() =>
        _owner.ViewMode == HtmlViewMode.Design ? _owner.Session.GetFormatState(_owner.Styles) : new HtmlFormatState();

    private void OpenStyleMenu(FrameworkElement target)
    {
        var state = CurrentState();
        var entries = ImmutableArray.CreateBuilder<MenuEntry>();
        if (_owner.Tools.HasFlag(HtmlEditorTools.BlockStyle))
        {
            bool enabled = _owner.CanRun(HtmlCommands.BlockStyle);
            foreach (var (label, tag) in BlockStyles)
                entries.Add(new MenuCommand("block:" + tag, label, null, null, enabled, state.BlockStyle == tag));
        }
        IReadOnlyList<(string ClassName, string? Element)> classStyles =
            _owner.Tools.HasFlag(HtmlEditorTools.ClassStyle) ? CssStylesheet.Parse(_owner.Css).ClassStyles() : [];
        if (classStyles.Count > 0)
        {
            bool enabled = _owner.CanRun(HtmlCommands.ClassStyle);
            if (entries.Count > 0) entries.Add(new MenuSeparator());
            entries.Add(new MenuCommand("class:", _owner.T("Toolbar.NoClass"), null, null, enabled, state.ClassName is null));
            foreach (var (name, element) in classStyles)
                entries.Add(new MenuCommand("class:" + name + "|" + element, element is null ? "." + name : element + "." + name, null, null, enabled, state.ClassName == name));
        }
        Show(target, entries.ToImmutable());
    }

    private void OpenFontMenu(FrameworkElement target)
    {
        var state = CurrentState();
        var entries = ImmutableArray.CreateBuilder<MenuEntry>();
        bool familyEnabled = _owner.CanRun(HtmlCommands.FontFamily), sizeEnabled = _owner.CanRun(HtmlCommands.FontSize);
        var sizes = ImmutableArray.CreateBuilder<MenuEntry>();
        foreach (var s in _owner.FontSizes)
        {
            string text = s.ToString("0.##", CultureInfo.InvariantCulture);
            sizes.Add(new MenuCommand("size:" + text, _owner.F("Toolbar.Points", text), null, null, sizeEnabled, state.FontSizePoints is { } p && Math.Abs(p - s) < 0.05));
        }
        entries.Add(new MenuSubmenu(_owner.T("Toolbar.FontSize"), sizes.ToImmutable(), "FontSize", HtmlCommands.FontSize));
        entries.Add(new MenuSeparator());
        var families = _owner.FontFamilies.ToList();
        if (state.FontFamily is { } current && !families.Contains(current, StringComparer.OrdinalIgnoreCase))
            entries.Add(new MenuCommand("family:" + current, _owner.F("Toolbar.NotInList", current), null, null, familyEnabled, true));
        foreach (var f in families)
            entries.Add(new MenuCommand("family:" + f, f, null, null, familyEnabled, string.Equals(f, state.FontFamily, StringComparison.OrdinalIgnoreCase)));
        Show(target, entries.ToImmutable());
    }

    private ComboBox Combo(string name, double width, bool editable = false)
    {
        var box = new ComboBox
        {
            Style = Material.Style("ComboBox"), Height = 32, Width = width, Padding = new Thickness(8, 0, 24, 0),
            MaxDropDownHeight = 360, IsEditable = editable, Focusable = editable, ToolTip = name,
        };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    private ComboBox BlockBox()
    {
        var box = Combo(_owner.T("Toolbar.ParagraphStyle"), 104);
        box.Tag = HtmlCommands.BlockStyle;
        box.ItemsSource = BlockStyles
            .Select(i => new ComboBoxItem { Content = i.Label, Tag = i.Tag }).ToList();
        box.SelectionChanged += (_, _) =>
        {
            if (!_syncing && box.SelectedItem is ComboBoxItem { Tag: string tag }) _owner.Run(HtmlCommands.BlockStyle, tag);
        };
        return box;
    }

    private ComboBox ClassBox()
    {
        var box = Combo(_owner.T("Toolbar.ClassStyle"), 96);
        box.Tag = HtmlCommands.ClassStyle;
        var items = new List<ComboBoxItem> { new() { Content = _owner.T("Toolbar.NoneClass"), Tag = null } };
        foreach (var (name, element) in CssStylesheet.Parse(_owner.Css).ClassStyles())
            items.Add(new ComboBoxItem { Content = element is null ? "." + name : element + "." + name, Tag = (name, element) });
        box.ItemsSource = items;
        box.SelectionChanged += (_, _) =>
        {
            if (_syncing || box.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is ValueTuple<string, string?> cls) _owner.Session.SetClass(cls.Item1, cls.Item2);
            else _owner.Session.SetClass(null);
        };
        return box;
    }

    private ComboBox FamilyBox()
    {
        var box = Combo(_owner.T("Toolbar.Font"), 104);
        box.Tag = HtmlCommands.FontFamily;
        box.SelectionChanged += (_, _) =>
        {
            if (!_syncing && box.SelectedItem is ComboBoxItem { Tag: string family }) _owner.Run(HtmlCommands.FontFamily, family);
        };
        return box;
    }

    private ComboBox SizeBox()
    {
        var box = Combo(_owner.T("Toolbar.FontSize"), 56, editable: true);
        box.Tag = HtmlCommands.FontSize;
        box.ItemsSource = _owner.FontSizes.Select(s => s.ToString("0.##", CultureInfo.InvariantCulture)).ToList();
        void Apply()
        {
            if (_syncing) return;
            var text = box.Text?.Trim();
            if (string.IsNullOrEmpty(text)) return;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) _owner.Run(HtmlCommands.FontSize, text);
        }
        box.SelectionChanged += (_, _) =>
        {
            if (!_syncing && box.SelectedItem is string s) _owner.Run(HtmlCommands.FontSize, s);
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Apply(); e.Handled = true; _owner.Surface?.Focus(); }
        };
        box.LostKeyboardFocus += (_, _) => Apply();
        return box;
    }

    private Border ReadOnlyChip()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Glyph("Lock"));
        var label = new TextBlock { Text = _owner.T("Toolbar.ReadOnly"), FontWeight = FontWeights.Medium, Margin = new Thickness(_m.Compact ? 3 : 6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (_m.Compact) label.FontSize = _m.Button >= 24 ? 12 : 10;
        row.Children.Add(label);
        var chip = new Border
        {
            Child = row, Height = _m.Button, CornerRadius = new CornerRadius(_m.Compact ? 4 : 8),
            Padding = _m.Compact ? new Thickness(4, 0, 6, 0) : new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        Material.Paint(chip, BackgroundProperty, "SecondaryContainer");
        Material.Paint(chip, TextElement_Foreground, "OnSecondaryContainer");
        return chip;
    }

    private static readonly DependencyProperty TextElement_Foreground = System.Windows.Documents.TextElement.ForegroundProperty;

    // ------------------------------------------------------------------------------------------------ state

    public void Refresh()
    {
        var session = _owner.Session;
        var state = _owner.ViewMode == HtmlViewMode.Design ? session.GetFormatState(_owner.Styles) : new HtmlFormatState();
        foreach (var (button, id) in _buttons)
        {
            button.IsEnabled = _owner.CanRun(id);
            bool on = id switch
            {
                HtmlCommands.Bold => state.Bold,
                HtmlCommands.Italic => state.Italic,
                HtmlCommands.Underline => state.Underline,
                HtmlCommands.Strikethrough => state.Strikethrough,
                HtmlCommands.Subscript => state.Subscript,
                HtmlCommands.Superscript => state.Superscript,
                HtmlCommands.AlignLeft => state.Alignment == CssTextAlign.Left,
                HtmlCommands.AlignCenter => state.Alignment == CssTextAlign.Center,
                HtmlCommands.AlignRight => state.Alignment == CssTextAlign.Right,
                HtmlCommands.AlignJustify => state.Alignment == CssTextAlign.Justify,
                HtmlCommands.Bullets => state.List == "ul",
                HtmlCommands.Numbering => state.List == "ol",
                HtmlCommands.Link => state.LinkHref is not null,
                HtmlCommands.Source => _owner.ViewMode == HtmlViewMode.Source,
                HtmlCommands.PaperView => _owner.PaperView,
                HtmlCommands.Picture => _owner.SelectedImage is not null,
                _ => false
            };
            if (on) Material.Paint(button, BackgroundProperty, "SecondaryContainer");
            else button.ClearValue(BackgroundProperty);
        }
        // Compact menu buttons show the current values in their tooltips.
        if (_styleMenu is not null)
        {
            var label = BlockStyles.FirstOrDefault(b => b.Tag == state.BlockStyle).Label ?? state.BlockStyle ?? _owner.T("Block.Normal");
            _styleMenu.ToolTip = state.ClassName is null ? _owner.F("Toolbar.ParagraphStyleValue", label) : _owner.F("Toolbar.ParagraphStyleClassValue", label, state.ClassName);
        }
        if (_fontMenu is not null)
        {
            var size = state.FontSizePoints?.ToString("0.#", CultureInfo.InvariantCulture);
            _fontMenu.ToolTip = size is null ? _owner.F("Toolbar.FontValue", state.FontFamily ?? _owner.T("Toolbar.Mixed")) : _owner.F("Toolbar.FontSizeValue", state.FontFamily ?? _owner.T("Toolbar.Mixed"), size);
        }
        _syncing = true;
        try
        {
            if (_block is not null)
            {
                _block.SelectedItem = _block.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == state.BlockStyle);
                _block.IsEnabled = _owner.CanRun(HtmlCommands.BlockStyle);
            }
            if (_class is not null)
            {
                _class.SelectedItem = _class.Items.OfType<ComboBoxItem>().FirstOrDefault(i =>
                    i.Tag is ValueTuple<string, string?> c ? c.Item1 == state.ClassName : state.ClassName is null);
                _class.IsEnabled = _owner.CanRun(HtmlCommands.ClassStyle);
            }
            if (_family is not null)
            {
                var families = _owner.FontFamilies.ToList();
                var items = families.Select(f => new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) }).ToList();
                var current = state.FontFamily;
                var match = items.FirstOrDefault(i => string.Equals((string)i.Tag, current, StringComparison.OrdinalIgnoreCase));
                if (match is null && current is not null)
                {
                    // A font outside the list is kept and shown in italics.
                    match = new ComboBoxItem { Content = current, Tag = current, FontStyle = FontStyles.Italic };
                    items.Insert(0, match);
                }
                _family.ItemsSource = items;
                _family.SelectedItem = match;
                _family.FontStyle = match?.FontStyle ?? FontStyles.Normal;
                _family.IsEnabled = _owner.CanRun(HtmlCommands.FontFamily);
            }
            if (_size is not null && !_size.IsKeyboardFocusWithin)
            {
                _size.Text = state.FontSizePoints?.ToString("0.#", CultureInfo.InvariantCulture) ?? "";
                _size.IsEnabled = _owner.CanRun(HtmlCommands.FontSize);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    // ------------------------------------------------------------------------------------------------ menus

    internal void OpenMenu(FrameworkElement target, IReadOnlyList<Em.Editing.EditorCommand> commands)
    {
        var entries = ImmutableArray.CreateBuilder<MenuEntry>();
        foreach (var c in commands)
        {
            if (c.Id is HtmlCommands.DeleteRow or HtmlCommands.MergeCells or HtmlCommands.DeleteTable && entries.Count > 0) entries.Add(new MenuSeparator());
            if (c.Id == HtmlCommands.InsertRowAbove && entries.Count > 0) entries.Add(new MenuSeparator());
            if (c.Id == HtmlCommands.CellShading)
            {
                entries.Add(new MenuSubmenu(_owner.Label(c), ColorEntries("shade:"), c.IconKey, c.Id));
                continue;
            }
            entries.Add(new MenuCommand(c.Id, _owner.Label(c), c.IconKey, c.Shortcut, _owner.CanRun(c.Id)));
        }
        Show(target, entries.ToImmutable());
    }

    internal ImmutableArray<MenuEntry> ColorEntries(string prefix)
    {
        var list = ImmutableArray.CreateBuilder<MenuEntry>();
        list.Add(new MenuCommand(prefix + "auto", _owner.T("Color.Automatic"), null));
        foreach (var (name, hex) in HtmlDialogs.StandardColors)
            list.Add(new MenuCommand(prefix + hex, _owner.T(name), null));
        return list.ToImmutable();
    }

    internal void Show(FrameworkElement target, ImmutableArray<MenuEntry> entries)
    {
        var menu = MenuRenderer.Attach(target, () => new MenuOpeningEventArgs(new MenuHit(MenuRegion.RowCell), entries), id => new MenuAction(_owner, id));
        target.ContextMenu = null;
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        _owner.ScalePopup(menu);
        menu.IsOpen = true;
    }

    private void OpenOverflow()
    {
        var entries = ImmutableArray.CreateBuilder<MenuEntry>();
        foreach (var (group, _, ids) in _groups.Where(g => g.Group.Visibility != Visibility.Visible))
        {
            if (entries.Count > 0) entries.Add(new MenuSeparator());
            foreach (var id in ids)
            {
                var c = HtmlCommands.Get(id)!;
                switch (id)
                {
                    case HtmlCommands.BlockStyle:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.ParagraphStyle"), [.. BlockStyles
                            .Select(i => (MenuEntry)new MenuCommand("block:" + i.Tag, i.Label, null))], "Styles", id));
                        break;
                    case HtmlCommands.ClassStyle:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.ClassStyle"), [new MenuCommand("class:", _owner.T("Toolbar.NoneClass"), null),
                            .. CssStylesheet.Parse(_owner.Css).ClassStyles().Select(s => (MenuEntry)new MenuCommand("class:" + s.ClassName + "|" + s.Element, "." + s.ClassName, null))], "Styles", id));
                        break;
                    case HtmlCommands.FontFamily:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.Font"), [.. _owner.FontFamilies.Select(f => (MenuEntry)new MenuCommand("family:" + f, f, null))], "Bold", id));
                        break;
                    case HtmlCommands.FontSize:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.FontSize"), [.. _owner.FontSizes.Select(f => (MenuEntry)new MenuCommand("size:" + f.ToString(CultureInfo.InvariantCulture), f.ToString(CultureInfo.InvariantCulture), null))], "FontSize", id));
                        break;
                    case HtmlCommands.FontColor:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.TextColour"), ColorEntries("color:"), "FontColor", id));
                        break;
                    case HtmlCommands.Highlight:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.Highlight"), ColorEntries("highlight:"), "Highlight", id));
                        break;
                    case HtmlCommands.Table:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.Table"), [.. HtmlCommands.All.Where(x => x.Parent == HtmlCommands.Table)
                            .Select(x => (MenuEntry)new MenuCommand(x.Id, _owner.Label(x), x.IconKey, null, _owner.CanRun(x.Id)))], "Table", id));
                        break;
                    case HtmlCommands.Field:
                        entries.Add(new MenuSubmenu(_owner.T("Toolbar.Field"), [.. _owner.FieldList().Select(f => (MenuEntry)new MenuCommand("field:" + f.Name, f.Caption, "DataField"))], "DataField", id));
                        break;
                    default:
                        entries.Add(new MenuCommand(id, _owner.Label(c), c.IconKey, c.Shortcut, _owner.CanRun(id)));
                        break;
                }
            }
        }
        if (_more is not null) Show(_more, entries.ToImmutable());
    }

    /// <summary>Routes menu identifiers, including the prefixed values of overflow submenus.</summary>
    internal sealed class MenuAction(HtmlEditor owner, string id) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            int colon = id.IndexOf(':');
            if (colon < 0)
            {
                owner.Run(id);
                return;
            }
            string kind = id[..colon], value = id[(colon + 1)..];
            string? color = value == "auto" ? null : value;
            switch (kind)
            {
                case "block": owner.Run(HtmlCommands.BlockStyle, value); break;
                case "class":
                    var parts = value.Split('|');
                    owner.Session.SetClass(parts[0].Length == 0 ? null : parts[0], parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null);
                    break;
                case "family": owner.Run(HtmlCommands.FontFamily, value); break;
                case "size": owner.Run(HtmlCommands.FontSize, value); break;
                case "color": owner.Session.SetTextColor(color); break;
                case "highlight": owner.Session.SetHighlight(color); break;
                case "shade": owner.Session.SetCellShading(color); break;
                case "field":
                    var field = owner.FieldList().FirstOrDefault(f => f.Name == value);
                    if (field is not null) owner.Session.InsertField(field.Name, field.Caption);
                    break;
            }
        }
    }
}
