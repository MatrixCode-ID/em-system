using System.Collections;
using Em.Ui.Core;
using Em.Ui.Maui.Navigations;
using Microsoft.Maui.Controls.Shapes;

namespace Em.Ui.Maui.Controls;

/// <summary>
/// An outlined field that opens a panel with a search box over a plain list, for choosing one or several entries of a
/// list that is already in memory. Items can be grouped and have their own template, and the user can be allowed to
/// use text that is not in the list.
/// </summary>
/// <remarks>
/// The properties match the WPF control of the same name; <see cref="Label"/>, <see cref="Help"/> and
/// <see cref="Error"/> match <see cref="MaterialField"/>. The panel is a modal layer of the shell: Back, a tap outside
/// and a change of screen or account close it. Guide: doc/engine/engine-matrix-drop-down.md.
/// </remarks>
public sealed class MatrixDropDown : ContentView
{
   /// <summary>Identifies <see cref="Label"/>.</summary>
   public static readonly BindableProperty LabelProperty = Register(nameof(Label), "", (c, _) => c.Update());
   /// <summary>Identifies <see cref="Help"/>.</summary>
   public static readonly BindableProperty HelpProperty = Register(nameof(Help), "", (c, _) => c.Update());
   /// <summary>Identifies <see cref="Error"/>.</summary>
   public static readonly BindableProperty ErrorProperty = Register(nameof(Error), "", (c, _) => c.Update());

   /// <summary>Identifies <see cref="ItemsSource"/>.</summary>
   public static readonly BindableProperty ItemsSourceProperty = Register<IEnumerable?>(nameof(ItemsSource), null, (c, v) => c._list.ItemsSource = v);
   /// <summary>Identifies <see cref="DisplayMemberPath"/>.</summary>
   public static readonly BindableProperty DisplayMemberPathProperty = Register<string?>(nameof(DisplayMemberPath), null, (c, v) => c._list.DisplayMemberPath = v);
   /// <summary>Identifies <see cref="SearchMemberPath"/>.</summary>
   public static readonly BindableProperty SearchMemberPathProperty = Register<string?>(nameof(SearchMemberPath), null, (c, v) => c._list.SearchMemberPath = v);
   /// <summary>Identifies <see cref="GroupMemberPath"/>.</summary>
   public static readonly BindableProperty GroupMemberPathProperty = Register<string?>(nameof(GroupMemberPath), null, (c, v) => c._list.GroupMemberPath = v);
   /// <summary>Identifies <see cref="SelectedValuePath"/>.</summary>
   public static readonly BindableProperty SelectedValuePathProperty = Register<string?>(nameof(SelectedValuePath), null, (c, v) => c._list.SelectedValuePath = v);
   /// <summary>Identifies <see cref="Filter"/>.</summary>
   public static readonly BindableProperty FilterProperty = Register<Func<object, string, bool>?>(nameof(Filter), null, (c, v) => c._list.Filter = v);
   /// <summary>Identifies <see cref="AllowMultiple"/>.</summary>
   public static readonly BindableProperty AllowMultipleProperty = Register(nameof(AllowMultiple), false, (c, v) => c._list.AllowMultiple = v);
   /// <summary>Identifies <see cref="AllowCustomValue"/>.</summary>
   public static readonly BindableProperty AllowCustomValueProperty = Register(nameof(AllowCustomValue), false, (c, v) => c._list.AllowCustomValue = v);

   /// <summary>Identifies <see cref="SelectedItem"/>.</summary>
   public static readonly BindableProperty SelectedItemProperty = RegisterSelection<object?>(nameof(SelectedItem), null, (c, v) => c._list.SelectedItem = v);
   /// <summary>Identifies <see cref="SelectedValue"/>.</summary>
   public static readonly BindableProperty SelectedValueProperty = RegisterSelection<object?>(nameof(SelectedValue), null, (c, v) => c._list.SelectedValue = v);
   /// <summary>Identifies <see cref="SelectedIndex"/>.</summary>
   public static readonly BindableProperty SelectedIndexProperty = RegisterSelection(nameof(SelectedIndex), -1, (c, v) => c._list.SelectedIndex = v);
   /// <summary>Identifies <see cref="SelectedItems"/>.</summary>
   public static readonly BindableProperty SelectedItemsProperty = RegisterSelection<IList?>(nameof(SelectedItems), null, (c, v) => c._list.SelectedItems = v);
   /// <summary>Identifies <see cref="SelectedValues"/>.</summary>
   public static readonly BindableProperty SelectedValuesProperty = RegisterSelection<IList?>(nameof(SelectedValues), null, (c, v) => c._list.SelectedValues = v);
   /// <summary>Identifies <see cref="CustomValue"/>.</summary>
   public static readonly BindableProperty CustomValueProperty = RegisterSelection<string?>(nameof(CustomValue), null, (c, v) => c._list.CustomValue = v);

   private static readonly BindablePropertyKey DisplayValuePropertyKey = BindableProperty.CreateReadOnly(nameof(DisplayValue), typeof(string), typeof(MatrixDropDown), null);
   /// <summary>Identifies <see cref="DisplayValue"/>.</summary>
   public static readonly BindableProperty DisplayValueProperty = DisplayValuePropertyKey.BindableProperty;

   /// <summary>Identifies <see cref="ItemTemplate"/>.</summary>
   public static readonly BindableProperty ItemTemplateProperty = Register<DataTemplate?>(nameof(ItemTemplate), null, (_, _) => { });
   /// <summary>Identifies <see cref="SelectedItemTemplate"/>.</summary>
   public static readonly BindableProperty SelectedItemTemplateProperty = Register<DataTemplate?>(nameof(SelectedItemTemplate), null, (c, _) => c.Update());
   /// <summary>Identifies <see cref="ShowClearButton"/>.</summary>
   public static readonly BindableProperty ShowClearButtonProperty = Register(nameof(ShowClearButton), false, (c, _) => c.Update());
   /// <summary>Identifies <see cref="Placeholder"/>.</summary>
   public static readonly BindableProperty PlaceholderProperty = Register(nameof(Placeholder), "", (c, _) => c.Update());
   /// <summary>Identifies <see cref="SearchPlaceholder"/>.</summary>
   public static readonly BindableProperty SearchPlaceholderProperty = Register(nameof(SearchPlaceholder), "Search", (_, _) => { });
   /// <summary>Identifies <see cref="IsReadOnly"/>.</summary>
   public static readonly BindableProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), false, (c, _) => c.Update());
   /// <summary>Identifies <see cref="IsDropDownOpen"/>.</summary>
   public static readonly BindableProperty IsDropDownOpenProperty = BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(MatrixDropDown), false,
      BindingMode.TwoWay, propertyChanged: (b, _, _) => ((MatrixDropDown)b).ApplyOpen());

   private readonly MatrixDropDownList _list = new();
   private readonly Label _label = new(), _help = new(), _error = new();
   private readonly Label _value = new() { LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
   private readonly ContentView _template = new() { IsVisible = false };
   private readonly IconButton _clear = new() { Glyph = FontIcons.Xmark, IconSize = 20 };
   private readonly FontIcon _chevron = new() { Glyph = FontIcons.ChevronDown, IconSize = 16, Margin = new Thickness(4, 0, 14, 0), VerticalOptions = LayoutOptions.Center };
   // The whole field is one native button, which brings the keyboard, the ripple and the screen reader with it. The
   // empty explicit style keeps the look of ordinary buttons away.
   private readonly Button _open = new() { Style = new Style(typeof(Button)), BackgroundColor = Colors.Transparent, BorderWidth = 0, CornerRadius = 12, MinimumHeightRequest = 56 };
   private readonly Border _outline;
   private MatrixDropDownPanel? _panel;
   private SpaNavigationHost? _host;
   private ContentPage? _page;
   private bool _pushing, _pushAgain;

   /// <summary>Creates an empty field.</summary>
   public MatrixDropDown() {
      _label.SetDynamicResource(StyleProperty, "bodyMediumTextStyle");
      _help.SetDynamicResource(StyleProperty, "supportTextStyle");
      _error.SetDynamicResource(StyleProperty, "supportTextStyle");
      _value.SetDynamicResource(StyleProperty, "bodyLargeParagraphStyle");
      foreach (var part in new View[] { _value, _template, _chevron }) AutomationProperties.SetIsInAccessibleTree(part, false);
      SemanticProperties.SetDescription(_clear, "Clear");
      ToolTipProperties.SetText(_clear, "Clear");

      // Android draws and hits buttons above their siblings, so the opening button never lies under the clear button:
      // it ends before it, and the chevron opens the panel by itself then.
      var value = new Grid { VerticalOptions = LayoutOptions.Center, Margin = new Thickness(14, 4, 4, 4), InputTransparent = true, Children = { _value, _template } };
      var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) } };
      row.Add(_open, 0); row.Add(value, 0); row.Add(_clear, 1); row.Add(_chevron, 2);
      var tap = new TapGestureRecognizer();
      tap.Tapped += (_, _) => { if (!IsReadOnly) IsDropDownOpen = true; };
      _chevron.GestureRecognizers.Add(tap);
      _outline = new Border { Padding = 0, MinimumHeightRequest = 56, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Content = row };
      Content = new VerticalStackLayout { Spacing = 8, Children = { _label, _outline, _help, _error } };

      _list.Dispatch = action => {
         if (!Dispatcher.IsDispatchRequired) return false;
         Dispatcher.Dispatch(action);
         return true;
      };
      _list.Updated += (_, _) => Push();
      _list.SelectionChanged += (_, e) => SelectionChanged?.Invoke(this, e);
      _open.Clicked += (_, _) => { if (!IsReadOnly) IsDropDownOpen = true; };
      _clear.Clicked += (_, _) => _list.Clear();
      _open.Focused += (_, _) => Update(); _open.Unfocused += (_, _) => Update();
      Loaded += (_, _) => ApplyOpen();
      // Android takes a page off the window and puts it back when a layer opens above it, and reports that as unloaded too.
      Unloaded += (_, _) => { if (!IsLoaded) IsDropDownOpen = false; };
      Update();
   }

   private static BindableProperty Register<T>(string name, T value, Action<MatrixDropDown, T> changed) =>
      BindableProperty.Create(name, typeof(T), typeof(MatrixDropDown), value, propertyChanged: (b, _, n) => changed((MatrixDropDown)b, (T)n));

   // The selection properties are also written by the control itself, after the list has settled on a new selection.
   private static BindableProperty RegisterSelection<T>(string name, T value, Action<MatrixDropDown, T> changed) =>
      BindableProperty.Create(name, typeof(T), typeof(MatrixDropDown), value, BindingMode.TwoWay,
         propertyChanged: (b, _, n) => { if (b is MatrixDropDown { _pushing: false } control) changed(control, (T)n); });

   /// <summary>Raised once after the selection or the custom value has changed, by the user or by code.</summary>
   public event EventHandler<MatrixDropDownSelectionChangedEventArgs>? SelectionChanged;
   /// <summary>Raised after the panel has opened.</summary>
   public event EventHandler? DropDownOpened;
   /// <summary>Raised after the panel has closed.</summary>
   public event EventHandler? DropDownClosed;

   /// <summary>The permanent field label; also the title of the panel.</summary>
   public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
   /// <summary>Supporting instructions.</summary>
   public string Help { get => (string)GetValue(HelpProperty); set => SetValue(HelpProperty, value); }
   /// <summary>The current validation error, expressed in words.</summary>
   public string Error { get => (string)GetValue(ErrorProperty); set => SetValue(ErrorProperty, value); }

   /// <summary>The choices. Changes of a source with collection change notification are followed.</summary>
   public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
   /// <summary>The property with the display text, or a dotted path. Set it for objects, also when an <see cref="ItemTemplate"/> is used: the closed field and the search need the text.</summary>
   public string? DisplayMemberPath { get => (string?)GetValue(DisplayMemberPathProperty); set => SetValue(DisplayMemberPathProperty, value); }
   /// <summary>The properties that are searched, separated by commas. Empty searches the display text.</summary>
   public string? SearchMemberPath { get => (string?)GetValue(SearchMemberPathProperty); set => SetValue(SearchMemberPathProperty, value); }
   /// <summary>The property with the group name. Items without a name come first, without a header. Empty shows no groups.</summary>
   public string? GroupMemberPath { get => (string?)GetValue(GroupMemberPathProperty); set => SetValue(GroupMemberPathProperty, value); }
   /// <summary>The property used for <see cref="SelectedValue"/>. Empty makes the item its own value.</summary>
   public string? SelectedValuePath { get => (string?)GetValue(SelectedValuePathProperty); set => SetValue(SelectedValuePathProperty, value); }
   /// <summary>Replaces the built-in matching. Receives an item and the trimmed, non-empty search text.</summary>
   public Func<object, string, bool>? Filter { get => (Func<object, string, bool>?)GetValue(FilterProperty); set => SetValue(FilterProperty, value); }
   /// <summary>Shows a check box per item and allows more than one selected item. The panel then stays open while checking.</summary>
   public bool AllowMultiple { get => (bool)GetValue(AllowMultipleProperty); set => SetValue(AllowMultipleProperty, value); }
   /// <summary>Offers the search text as a value when no item has exactly that text. Not available with <see cref="AllowMultiple"/>.</summary>
   public bool AllowCustomValue { get => (bool)GetValue(AllowCustomValueProperty); set => SetValue(AllowCustomValueProperty, value); }

   /// <summary>The selected item; with several the first one in the order of <see cref="ItemsSource"/>. Binds two-way by default.</summary>
   public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
   /// <summary>The value of the selected item by <see cref="SelectedValuePath"/>. A value without an item is kept until one appears. Binds two-way by default.</summary>
   public object? SelectedValue { get => GetValue(SelectedValueProperty); set => SetValue(SelectedValueProperty, value); }
   /// <summary>The position of the selected item in <see cref="ItemsSource"/>, not in the search result, or -1. Binds two-way by default.</summary>
   public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
   /// <summary>
   /// The selected items. A bound list such as an <c>ObservableCollection</c> is updated in place and its changes are
   /// followed. Binds two-way by default.
   /// </summary>
   public IList? SelectedItems { get => (IList?)GetValue(SelectedItemsProperty); set => SetValue(SelectedItemsProperty, value); }
   /// <summary>The values of the selected items by <see cref="SelectedValuePath"/>; works like <see cref="SelectedItems"/>.</summary>
   public IList? SelectedValues { get => (IList?)GetValue(SelectedValuesProperty); set => SetValue(SelectedValuesProperty, value); }
   /// <summary>Text used instead of an item. It is never set together with <see cref="SelectedItem"/>. Binds two-way by default.</summary>
   public string? CustomValue { get => (string?)GetValue(CustomValueProperty); set => SetValue(CustomValueProperty, value); }
   /// <summary>The text of the closed field: the selected display texts separated by commas, or the custom value; <c>null</c> without a selection.</summary>
   public string? DisplayValue => (string?)GetValue(DisplayValueProperty);

   /// <summary>Draws an item in the list. Its binding context is the item.</summary>
   public DataTemplate? ItemTemplate { get => (DataTemplate?)GetValue(ItemTemplateProperty); set => SetValue(ItemTemplateProperty, value); }
   /// <summary>Draws the selected item in the closed field. Not used with <see cref="AllowMultiple"/> or a custom value.</summary>
   public DataTemplate? SelectedItemTemplate { get => (DataTemplate?)GetValue(SelectedItemTemplateProperty); set => SetValue(SelectedItemTemplateProperty, value); }
   /// <summary>Shows a button that clears the selection while there is one.</summary>
   public bool ShowClearButton { get => (bool)GetValue(ShowClearButtonProperty); set => SetValue(ShowClearButtonProperty, value); }
   /// <summary>The hint in the field while nothing is selected.</summary>
   public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
   /// <summary>The hint in the empty search box.</summary>
   public string SearchPlaceholder { get => (string)GetValue(SearchPlaceholderProperty); set => SetValue(SearchPlaceholderProperty, value); }
   /// <summary>Shows the value without letting the user change it: the panel does not open and nothing can be cleared.</summary>
   public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
   /// <summary>Whether the panel is open. Binds two-way by default.</summary>
   public bool IsDropDownOpen { get => (bool)GetValue(IsDropDownOpenProperty); set => SetValue(IsDropDownOpenProperty, value); }

   /// <summary>Removes the selection and the custom value.</summary>
   public void ClearSelection() => _list.Clear();

   /// <inheritdoc />
   protected override void OnPropertyChanged(string? propertyName = null) {
      base.OnPropertyChanged(propertyName);
      if (propertyName == nameof(IsEnabled) && _outline is not null) Update();
   }

   private void Push() {
      // A view model may change its selected list while it receives a new value; the rest is then written once more.
      if (_pushing) { _pushAgain = true; return; }
      _pushing = true;
      try {
         do {
            _pushAgain = false;
            Put(SelectedItemProperty, _list.SelectedItem);
            Put(SelectedValueProperty, _list.SelectedValue);
            Put(SelectedIndexProperty, _list.SelectedIndex);
            Put(SelectedItemsProperty, _list.SelectedItems);
            Put(SelectedValuesProperty, _list.SelectedValues);
            Put(CustomValueProperty, _list.CustomValue);
            SetValue(DisplayValuePropertyKey, _list.DisplayValue);
         } while (_pushAgain);
      }
      finally { _pushing = false; }
      Update();
   }

   private void Put(BindableProperty property, object? value) {
      if (!Equals(GetValue(property), value)) SetValue(property, value);
   }

   private void Update() {
      if (!IsEnabled || IsReadOnly) IsDropDownOpen = false;
      _label.Text = Label; _label.IsVisible = !string.IsNullOrWhiteSpace(Label);
      _help.Text = Help; _help.IsVisible = !string.IsNullOrWhiteSpace(Help);
      _error.Text = string.IsNullOrWhiteSpace(Error) ? "" : "Error: " + Error; _error.IsVisible = !string.IsNullOrWhiteSpace(Error);
      _clear.IsVisible = ShowClearButton && !IsReadOnly && _list.HasSelection;
      _chevron.IsVisible = !IsReadOnly;
      _chevron.InputTransparent = !_clear.IsVisible;
      Grid.SetColumnSpan(_open, _clear.IsVisible ? 1 : 3);
      Opacity = IsEnabled ? 1 : .4;

      var hasText = !string.IsNullOrEmpty(DisplayValue);
      var template = !AllowMultiple && CustomValue is null && SelectedItem is not null ? SelectedItemTemplate : null;
      _value.Text = hasText ? DisplayValue : Placeholder;
      _value.IsVisible = template is null;
      _template.IsVisible = template is not null;
      MatrixDropDownLook.ShowTemplate(_template, template, SelectedItem, this);
      SemanticProperties.SetDescription(_open, string.Join(". ", new[] { Label, hasText ? DisplayValue : Placeholder, Help, _error.Text }.Where(text => !string.IsNullOrWhiteSpace(text))));
      SemanticProperties.SetHint(_open, IsReadOnly ? "Read only" : "Opens the choices");

      var stroke = !string.IsNullOrWhiteSpace(Error) ? "error" : _open.IsFocused ? "primary" : "outline";
      MatrixDropDownLook.PaintBrush(_outline, Border.StrokeProperty, stroke);
      MatrixDropDownLook.Paint(_outline, BackgroundColorProperty, "surface");
      MatrixDropDownLook.Paint(_value, Microsoft.Maui.Controls.Label.TextColorProperty, hasText ? "onSurface" : "onSurfaceVariant");
      MatrixDropDownLook.Paint(_clear, IconButton.TintColorProperty, "onSurfaceVariant");
      MatrixDropDownLook.Paint(_chevron, FontIcon.TintColorProperty, "onSurfaceVariant");
      MatrixDropDownLook.Paint(_error, Microsoft.Maui.Controls.Label.TextColorProperty, "error");
   }

   private void ApplyOpen() {
      if (IsDropDownOpen && (IsReadOnly || !IsEnabled)) { IsDropDownOpen = false; return; }
      // The panel needs the page of the field; before that the wish is kept and carried out on Loaded.
      if (IsDropDownOpen) { if (IsLoaded && _panel is null) OpenPanel(); }
      else if (_panel is not null) ClosePanel();
   }

   private void OpenPanel() {
      _list.SearchText = "";
      var panel = _panel = new MatrixDropDownPanel(_list, Label, SearchPlaceholder, ItemTemplate, () => IsDropDownOpen = false);
      Element? parent = this;
      while (parent is not null and not SpaNavigationHost) parent = parent.Parent;
      _host = parent as SpaNavigationHost;
      if (_host is not null) _host.ShowChoices(panel, _open, () => PanelClosed(panel));
      else ShowPage(panel);
      panel.ShowSelected();
      DropDownOpened?.Invoke(this, EventArgs.Empty);
   }

   // Outside the shell, for example on a page of the host's own, the panel gets a modal page.
   private async void ShowPage(MatrixDropDownPanel panel) {
      var page = _page = new ContentPage { Content = panel };
      page.Disappearing += (_, _) => PanelClosed(panel);
      await Navigation.PushModalAsync(page);
   }

   private async void ClosePanel() {
      var panel = _panel;
      if (_host is not null) { _host.CloseChoices(panel!); return; }
      if (_page is { } page && page.Navigation.ModalStack.Contains(page)) await page.Navigation.PopModalAsync();
   }

   private void PanelClosed(MatrixDropDownPanel panel) {
      if (_panel != panel) return;
      _panel = null; _host = null; _page = null;
      panel.Release();
      IsDropDownOpen = false;
      DropDownClosed?.Invoke(this, EventArgs.Empty);
   }
}
