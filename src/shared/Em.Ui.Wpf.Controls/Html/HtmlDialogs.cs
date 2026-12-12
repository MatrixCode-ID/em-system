using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Em.Controls.Html.Css;
using Em.Controls.Html.Editing;
using Em.Controls.Html.Model;
using Em.Controls.Grid.Menus;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>The dialogs and pop-ups of the HTML editor, in the Material style of FigCraft page 100.</summary>
internal static class HtmlDialogs
{
    /// <summary>The standard colours: the <see cref="HtmlEditorText"/> key of the name and the hex value.</summary>
    public static readonly (string Name, string Hex)[] StandardColors =
    [
        ("Color.DarkRed", "#C00000"), ("Color.Red", "#FF0000"), ("Color.Orange", "#FFC000"), ("Color.Yellow", "#FFFF00"), ("Color.LightGreen", "#92D050"),
        ("Color.Green", "#00B050"), ("Color.LightBlue", "#00B0F0"), ("Color.Blue", "#0070C0"), ("Color.DarkBlue", "#002060"), ("Color.Purple", "#7030A0"),
    ];

    private static readonly string[] ThemeRoles =
        ["Primary", "OnPrimaryContainer", "TertiaryContainer", "OnTertiaryContainer", "SecondaryContainer", "Error", "Success", "OnSurface", "OnSurfaceVariant", "Outline"];

    private static TextBlock Label(string text) =>
        new() { Text = text, FontSize = 12, Margin = new Thickness(0, 0, 0, 4), Foreground = Brushes.Gray };

    private static TextBox Field(string value, double width = double.NaN)
    {
        var box = new TextBox { Text = value, Height = 40, Width = width, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Material.Field");
        if (Application.Current?.TryFindResource("Material.Field") is null) box.ClearValue(FrameworkElement.StyleProperty);
        return box;
    }

    private static FrameworkElement Labeled(string label, FrameworkElement control)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
        var l = Label(label);
        Material.Paint(l, TextBlock.ForegroundProperty, "OnSurfaceVariant");
        stack.Children.Add(l);
        stack.Children.Add(control);
        return stack;
    }

    private static (Window Window, StackPanel Body, Button Ok) Dialog(HtmlEditor owner, string title, double width, string? okText = null)
    {
        var body = new StackPanel();
        var root = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(body);
        var window = Material.Dialog(owner, title, root, width);
        if (window.Content is FrameworkElement content)
        {
            owner.ScalePopup(content);
            window.Width = width * owner.PopupScale;
        }
        var cancel = Material.Button(owner.T("Dialog.Cancel"), "TextButton");
        cancel.IsCancel = true;
        cancel.Click += (_, _) => window.DialogResult = false;
        var ok = Material.Button(okText ?? owner.T("Dialog.Ok"), "FilledButton");
        ok.IsDefault = true;
        ok.Margin = new Thickness(8, 0, 0, 0);
        ok.Click += (_, _) => window.DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        return (window, body, ok);
    }

    public static void Message(HtmlEditor owner, string message)
    {
        var (window, body, _) = Dialog(owner, owner.T("Dialog.MessageTitle"), 400);
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        window.ShowDialog();
    }

    public static void Link(HtmlEditor owner)
    {
        var state = owner.Session.GetFormatState();
        var (window, body, _) = Dialog(owner, owner.T("Link.Title"), 440);
        var address = Field(state.LinkHref ?? "https://");
        var text = Field(owner.Session.GetSelectedText());
        body.Children.Add(Labeled(owner.T("Link.Address"), address));
        bool collapsed = owner.Session.Selection.IsCollapsed && state.LinkHref is null;
        if (collapsed) body.Children.Add(Labeled(owner.T("Link.Text"), text));
        if (state.LinkHref is not null)
        {
            var remove = Material.Button(owner.T("Link.Remove"), "TextButton");
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            remove.Click += (_, _) => { owner.Session.RemoveLink(); window.DialogResult = false; };
            body.Children.Add(remove);
        }
        window.Loaded += (_, _) => { address.Focus(); address.SelectAll(); };
        if (window.ShowDialog() != true) return;
        var result = owner.Session.InsertLink(address.Text.Trim(), collapsed && text.Text.Length > 0 ? text.Text : null);
        if (!result.Accepted && result.Reason is { } reason) Message(owner, owner.Reason(reason));
    }

    public static void Paragraph(HtmlEditor owner)
    {
        var f = owner.Session.GetParagraphFormat(owner.Styles);
        var (window, body, _) = Dialog(owner, owner.T("Paragraph.Title"), 560);
        ComboBox Choice(string[] items, int selected, double width)
        {
            var box = new ComboBox { Style = Material.Style("ComboBox"), Height = 40, Width = width, ItemsSource = items, SelectedIndex = selected };
            return box;
        }
        string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var align = Choice([owner.T("Paragraph.Align.Left"), owner.T("Paragraph.Align.Center"), owner.T("Paragraph.Align.Right"), owner.T("Paragraph.Align.Justified")], (int)f.Alignment switch { 0 => 0, 1 => 2, 2 => 1, _ => 3 }, 240);
        var left = Field(N(f.LeftIndent), 120);
        var right = Field(N(f.RightIndent), 120);
        var special = Choice([owner.T("Paragraph.Special.None"), owner.T("Paragraph.Special.FirstLine"), owner.T("Paragraph.Special.Hanging")], (int)f.Special, 140);
        var by = Field(N(f.SpecialBy), 96);
        var before = Field(N(f.SpaceBefore), 120);
        var after = Field(N(f.SpaceAfter), 120);
        var spacing = Choice([owner.T("Paragraph.LineSpacing.Single"), owner.T("Paragraph.LineSpacing.OneAndHalf"), owner.T("Paragraph.LineSpacing.Double"), owner.T("Paragraph.LineSpacing.Multiple")], (int)f.LineSpacing, 140);
        var at = Field(N(f.LineSpacingValue), 96);
        WrapPanel Row(params FrameworkElement[] items)
        {
            var row = new WrapPanel();
            foreach (var i in items) row.Children.Add(i);
            return row;
        }
        TextBlock Section(string t) => new() { Text = t, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 4, 0, 8) };
        body.Children.Add(Section(owner.T("Paragraph.General")));
        body.Children.Add(Row(Labeled(owner.T("Paragraph.Alignment"), align)));
        body.Children.Add(Section(owner.T("Paragraph.Indentation")));
        body.Children.Add(Row(Labeled(owner.T("Paragraph.Left"), left), Labeled(owner.T("Paragraph.Right"), right), Labeled(owner.T("Paragraph.Special"), special), Labeled(owner.T("Paragraph.By"), by)));
        body.Children.Add(Section(owner.T("Paragraph.Spacing")));
        body.Children.Add(Row(Labeled(owner.T("Paragraph.Before"), before), Labeled(owner.T("Paragraph.After"), after), Labeled(owner.T("Paragraph.LineSpacing"), spacing), Labeled(owner.T("Paragraph.At"), at)));
        if (window.ShowDialog() != true) return;
        double D(TextBox t) => double.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(0, v) : 0;
        owner.Session.ApplyParagraphFormat(new HtmlParagraphFormat
        {
            Alignment = align.SelectedIndex switch { 1 => CssTextAlign.Center, 2 => CssTextAlign.Right, 3 => CssTextAlign.Justify, _ => CssTextAlign.Left },
            LeftIndent = D(left), RightIndent = D(right), Special = (HtmlSpecialIndent)Math.Max(0, special.SelectedIndex), SpecialBy = D(by),
            SpaceBefore = D(before), SpaceAfter = D(after), LineSpacing = (HtmlLineSpacing)Math.Max(0, spacing.SelectedIndex), LineSpacingValue = Math.Max(0.5, D(at)),
        });
    }

    public static void TableSize(HtmlEditor owner)
    {
        var target = owner.Toolbar?.Groups.SelectMany(g => ((Panel)g.Group).Children.OfType<FrameworkElement>())
            .FirstOrDefault(e => e.Tag is string[] ids && ids.Contains(HtmlCommands.Table)) ?? (FrameworkElement)owner;
        var grid = new UniformGrid { Rows = 8, Columns = 10 };
        var caption = new TextBlock { Text = owner.T("Table.Insert"), Margin = new Thickness(0, 0, 0, 8), FontWeight = FontWeights.Medium };
        var cells = new List<Border>();
        var popup = Popup(owner, target, out var panel);
        for (int r = 0; r < 8; r++)
            for (int c = 0; c < 10; c++)
            {
                int rows = r + 1, cols = c + 1;
                var cell = new Border { Width = 18, Height = 18, Margin = new Thickness(1), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) };
                Material.Paint(cell, Border.BorderBrushProperty, "OutlineVariant");
                cell.MouseEnter += (_, _) =>
                {
                    caption.Text = owner.F("Table.Size", cols, rows);
                    foreach (var (b, i) in cells.Select((b, i) => (b, i)))
                    {
                        bool on = i / 10 < rows && i % 10 < cols;
                        if (on) Material.Paint(b, Border.BackgroundProperty, "SecondaryContainer"); else b.ClearValue(Border.BackgroundProperty);
                    }
                };
                cell.MouseLeftButtonUp += (_, _) => { popup.IsOpen = false; owner.Session.InsertTable(rows, cols); owner.Surface?.Focus(); };
                cells.Add(cell);
                grid.Children.Add(cell);
            }
        var stack = new StackPanel();
        stack.Children.Add(caption);
        stack.Children.Add(grid);
        panel.Child = stack;
        popup.IsOpen = true;
    }

    public static void ColumnWidth(HtmlEditor owner)
    {
        var (window, body, _) = Dialog(owner, owner.T("ColumnWidth.Title"), 360);
        var width = Field("120", 160);
        body.Children.Add(Labeled(owner.T("ColumnWidth.Width"), width));
        if (window.ShowDialog() != true) return;
        if (double.TryParse(width.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var w)) owner.Session.SetColumnWidth(w);
    }

    public static void AltText(HtmlEditor owner, HtmlElement image)
    {
        var (window, body, _) = Dialog(owner, owner.T("AltText.Title"), 400);
        var text = Field(image.GetAttribute("alt") ?? "");
        body.Children.Add(Labeled(owner.T("AltText.Describe"), text));
        if (window.ShowDialog() == true) owner.Session.SetImageAlt(image, text.Text);
    }

    private static Popup Popup(HtmlEditor owner, FrameworkElement target, out Border panel)
    {
        panel = Material.Panel(new Border(), "SurfaceContainer", 4, new Thickness(12));
        panel.Margin = new Thickness(6);
        owner.ScalePopup(panel);
        var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = panel };
        GridTheme.SetMode(panel, GridTheme.GetMode(target));
        Material.Scope(panel);
        return popup;
    }

    public static void ColorPicker(HtmlEditor owner, FrameworkElement target, string id)
    {
        bool text = id == HtmlCommands.FontColor;
        var popup = Popup(owner, target, out var panel);
        var stack = new StackPanel { Width = 240 };
        void Apply(string? color)
        {
            popup.IsOpen = false;
            if (owner.Toolbar is { } bar && color is not null)
            {
                if (text) bar.LastTextColor = color; else bar.LastHighlight = color;
                bar.RecentColors.Remove(color);
                bar.RecentColors.Insert(0, color);
                if (bar.RecentColors.Count > 8) bar.RecentColors.RemoveAt(8);
            }
            if (text) owner.Session.SetTextColor(color); else owner.Session.SetHighlight(color);
            owner.Toolbar?.Rebuild();
            owner.Surface?.Focus();
        }
        var automatic = Material.Button(owner.T("ColorPicker.AutomaticTheme"), "TextButton");
        automatic.HorizontalContentAlignment = HorizontalAlignment.Left;
        automatic.Click += (_, _) => Apply(null);
        stack.Children.Add(automatic);
        void Swatches(string title, IEnumerable<(string Name, Brush Brush, string Hex)> colors)
        {
            var l = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 8, 0, 4) };
            Material.Paint(l, TextBlock.ForegroundProperty, "OnSurfaceVariant");
            stack.Children.Add(l);
            var wrap = new WrapPanel();
            foreach (var (name, brush, hex) in colors)
            {
                var swatch = new Button { Width = 20, Height = 20, Margin = new Thickness(0, 0, 4, 4), Background = brush, ToolTip = name, BorderThickness = new Thickness(1), Focusable = false };
                Material.Paint(swatch, Control.BorderBrushProperty, "OutlineVariant");
                swatch.Template = SwatchTemplate();
                System.Windows.Automation.AutomationProperties.SetName(swatch, name);
                swatch.Click += (_, _) => Apply(hex);
                wrap.Children.Add(swatch);
            }
            stack.Children.Add(wrap);
        }
        Swatches(owner.T("ColorPicker.Theme"), ThemeRoles.Select(r =>
        {
            var b = owner.TryFindResource("MatrixGrid.Brush." + r) as SolidColorBrush ?? Brushes.Gray;
            return (owner.T("ColorRole." + r), (Brush)b, $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}");
        }));
        Swatches(owner.T("ColorPicker.Standard"), StandardColors.Select(c => (owner.T(c.Name), (Brush)new SolidColorBrush(HtmlEditorToolbar.ToColor(c.Hex)), c.Hex)));
        if (owner.Toolbar?.RecentColors is { Count: > 0 } recent)
            Swatches(owner.T("ColorPicker.Recent"), recent.Select(c => (c, (Brush)new SolidColorBrush(HtmlEditorToolbar.ToColor(c)), c)));
        var hexRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var hexBox = new TextBox { Text = text ? owner.Toolbar?.LastTextColor ?? "#000000" : owner.Toolbar?.LastHighlight ?? "#FFFF00", Width = 120, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas") };
        var apply = Material.Button(owner.T("ColorPicker.Apply"), "TextButton");
        apply.Click += (_, _) =>
        {
            if (CssColor.TryParse(hexBox.Text, out var c)) Apply(c.ToHex().ToUpperInvariant());
            else Material.Paint(hexBox, Control.BorderBrushProperty, "Error");
        };
        DockPanel.SetDock(apply, Dock.Right);
        hexRow.Children.Add(apply);
        var more = new TextBlock { Text = owner.T("ColorPicker.MoreColours"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        hexRow.Children.Add(more);
        hexRow.Children.Add(hexBox);
        stack.Children.Add(hexRow);
        panel.Child = stack;
        popup.IsOpen = true;
    }

    private static ControlTemplate SwatchTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        template.VisualTree = border;
        return template;
    }

    public static void FieldPicker(HtmlEditor owner, FrameworkElement target)
    {
        var fields = owner.FieldList();
        var popup = Popup(owner, target, out var panel);
        var stack = new StackPanel { Width = 248 };
        var search = new TextBox { Height = 36, Margin = new Thickness(0, 0, 0, 8), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(search, owner.T("Fields.Search"));
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            string q = search.Text.Trim();
            foreach (var group in fields.Where(f => q.Length == 0 || f.Caption.Contains(q, StringComparison.OrdinalIgnoreCase) || f.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                         .GroupBy(f => f.Group ?? ""))
            {
                if (group.Key.Length > 0)
                {
                    var h = new TextBlock { Text = group.Key, FontSize = 12, FontWeight = FontWeights.Medium, Margin = new Thickness(4, 8, 0, 4) };
                    Material.Paint(h, TextBlock.ForegroundProperty, "OnSurfaceVariant");
                    list.Children.Add(h);
                }
                foreach (var f in group)
                {
                    var item = Material.Button("", "TextButton");
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(EditorToolbar.Icon("DataField"));
                    row.Children.Add(new TextBlock { Text = f.Caption, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                    item.Content = row;
                    item.HorizontalContentAlignment = HorizontalAlignment.Left;
                    item.Click += (_, _) => { popup.IsOpen = false; owner.Session.InsertField(f.Name, f.Caption); owner.Surface?.Focus(); };
                    list.Children.Add(item);
                }
            }
            if (list.Children.Count == 0)
                list.Children.Add(new TextBlock { Text = fields.Count == 0 ? owner.T("Fields.None") : owner.T("Fields.NoMatch"), Margin = new Thickness(4) });
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        stack.Children.Add(search);
        stack.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Child = stack;
        popup.Opened += (_, _) => search.Focus();
        popup.IsOpen = true;
    }
}

/// <summary>Builds the editor's context menu each time it opens.</summary>
internal static class HtmlContextMenu
{
    public static void Prepare(HtmlEditor owner, HtmlSurface surface)
    {
        if (owner.Toolbar is null) return;
        var e = ImmutableArray.CreateBuilder<MenuEntry>();
        void Add(string id)
        {
            var c = HtmlCommands.Get(id)!;
            e.Add(new MenuCommand(id, owner.Label(c), c.IconKey, c.Shortcut, owner.CanRun(id)));
        }
        Add(HtmlCommands.Cut);
        Add(HtmlCommands.Copy);
        Add(HtmlCommands.Paste);
        Add(HtmlCommands.PastePlain);
        if (owner.SelectedImage is { } img && !owner.IsReadOnly)
        {
            e.Add(new MenuSeparator());
            e.Add(new MenuCommand("image-alt", owner.T("Context.AltText"), "Edit"));
            e.Add(new MenuCommand("image-size", owner.T("Context.OriginalSize"), "History"));
            e.Add(new MenuCommand("image-remove", owner.T("Context.Remove"), "Trash"));
        }
        var state = owner.Session.GetFormatState();
        if (!owner.IsReadOnly)
        {
            e.Add(new MenuSeparator());
            if (owner.Tools.HasFlag(HtmlEditorTools.Link)) { Add(HtmlCommands.Link); if (state.LinkHref is not null) Add(HtmlCommands.Unlink); }
            if (owner.Tools.HasFlag(HtmlEditorTools.Paragraph)) Add(HtmlCommands.Paragraph);
            if (state.InTable && owner.Tools.HasFlag(HtmlEditorTools.Table))
                e.Add(new MenuSubmenu(owner.T("Toolbar.Table"), [.. HtmlCommands.All.Where(c => c.Parent == HtmlCommands.Table && c.Id != HtmlCommands.InsertTable)
                    .Select(c => (MenuEntry)new MenuCommand(c.Id, owner.Label(c), c.IconKey, null, owner.CanRun(c.Id)))], "Table"));
        }
        e.Add(new MenuSeparator());
        Add(HtmlCommands.SelectAll);
        var entries = e.ToImmutable();
        var menu = MenuRenderer.Attach(surface, () => new MenuOpeningEventArgs(new MenuHit(MenuRegion.RowCell), entries), id => new ContextAction(owner, id));
        owner.ScalePopup(menu);
    }

    private sealed class ContextAction(HtmlEditor owner, string id) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            switch (id)
            {
                case "image-alt" when owner.SelectedImage is { } a: HtmlDialogs.AltText(owner, a); break;
                case "image-size" when owner.SelectedImage is { } s: owner.Session.SetImageSize(s, null, null); break;
                case "image-remove" when owner.SelectedImage is { } r: owner.Session.RemoveElement(r); owner.SelectedImage = null; break;
                case HtmlCommands.SelectAll: owner.Session.SelectAll(); break;
                default: owner.Run(id); break;
            }
        }
    }
}

/// <summary>The find and replace bar shown above the content (Ctrl+F, Ctrl+H).</summary>
internal sealed class FindBar : Border
{
    private readonly HtmlEditor _owner;
    private readonly TextBox _find = new() { Width = 200, Height = 32, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
    private readonly TextBox _replace = new() { Width = 160, Height = 32, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), MinWidth = 48 };
    private readonly StackPanel _replaceRow = new() { Orientation = Orientation.Horizontal };
    private readonly List<(FrameworkElement Element, string Key)> _texts = [];

    public FindBar(HtmlEditor owner)
    {
        _owner = owner;
        Height = 48;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(8, 0, 8, 0);
        Material.Paint(this, BackgroundProperty, "SurfaceContainerLow");
        Material.Paint(this, BorderBrushProperty, "OutlineVariant");
        _texts.Add((_find, "Find.Find"));
        _texts.Add((_replace, "Find.ReplaceWith"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(EditorToolbar.Icon("Search"));
        _find.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(_find);
        row.Children.Add(_count);
        Button Icon(string icon, string name, Action action)
        {
            var b = Material.IconButton(icon, owner.T(name));
            b.Focusable = false;
            _texts.Add((b, name));
            b.Click += (_, _) => action();
            return b;
        }
        row.Children.Add(Icon("ChevronUp", "Find.Previous", () => Next(true)));
        row.Children.Add(Icon("ChevronDown", "Find.Next", () => Next(false)));
        _replaceRow.Children.Add(_replace);
        var one = Material.Button(owner.T("Find.Replace"), "TextButton");
        _texts.Add((one, "Find.Replace"));
        one.Click += (_, _) => { _owner.Session.Replace(_find.Text, _replace.Text); Count(); };
        var all = Material.Button(owner.T("Find.ReplaceAll"), "TextButton");
        _texts.Add((all, "Find.ReplaceAll"));
        all.Click += (_, _) => { _owner.Session.ReplaceAll(_find.Text, _replace.Text); Count(); };
        _replaceRow.Children.Add(one);
        _replaceRow.Children.Add(all);
        _replaceRow.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(_replaceRow);
        var close = Icon("Close", "Find.Close", Close);
        DockPanel.SetDock(close, Dock.Right);
        var dock = new DockPanel();
        dock.Children.Add(close);
        dock.Children.Add(row);
        Child = dock;
        ApplyTexts();
        _find.TextChanged += (_, _) => Count();
        _find.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Next(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
    }

    /// <summary>Applies the localized names, tooltips and captions of the bar.</summary>
    public void ApplyTexts()
    {
        foreach (var (element, key) in _texts)
        {
            string text = _owner.T(key);
            System.Windows.Automation.AutomationProperties.SetName(element, text);
            if (element is Button { Content: string }) ((Button)element).Content = text;
            else if (element is Button) element.ToolTip = text;
        }
        Count();
    }

    public void Open(bool replace)
    {
        _replaceRow.Visibility = replace && !_owner.IsReadOnly && _owner.ViewMode == HtmlViewMode.Design ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;
        if (!_owner.Session.Selection.IsCollapsed) _find.Text = _owner.Session.GetSelectedText().Split('\n')[0];
        _find.Focus();
        _find.SelectAll();
        Count();
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        _owner.Surface?.Focus();
    }

    private void Count()
    {
        int n = _find.Text.Length == 0 ? 0 : _owner.Session.FindAll(_find.Text).Count;
        _count.Text = _find.Text.Length == 0 ? _owner.T("Find.Empty") : n == 0 ? _owner.T("Find.NoResults") : _owner.F("Find.Found", n);
    }

    private void Next(bool backwards)
    {
        if (_owner.ViewMode == HtmlViewMode.Source)
        {
            _owner.SourceView?.Find(_find.Text, backwards);
            return;
        }
        if (_owner.Session.Find(_find.Text, backwards: backwards) is { } match) _owner.Session.Selection = match;
    }
}
