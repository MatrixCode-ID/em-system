using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Ui.Core;

namespace Em.Ui.Wpf.Controls;

/// <summary>
/// A drop-down with a search box over a plain list, for choosing one or several entries of a list that is already in
/// memory, such as fonts, units or languages. Items can be grouped and have their own template, and the user can be
/// allowed to use text that is not in the list.
/// </summary>
/// <remarks>
/// The closed field always shows the selection. F4, Alt+Down, Enter or Space opens the popup and typing opens it with
/// the typed text in the search box. Down moves into the list, Enter chooses, Space checks an item, Left and Right
/// close and open a group, and Escape closes the popup without a choice. Use <see cref="LookupEditor"/> for records
/// with columns, paging or a search on the server. Guide: doc/engine/engine-matrix-drop-down.md.
/// </remarks>
public partial class MatrixDropDown : UserControl
{
   private const double MaxPopupWidth = 480;

   /// <summary>Identifies <see cref="ItemsSource"/>.</summary>
   public static readonly DependencyProperty ItemsSourceProperty = Register<IEnumerable?>(nameof(ItemsSource), null, (c, v) => c._list.ItemsSource = v);
   /// <summary>Identifies <see cref="DisplayMemberPath"/>.</summary>
   public static readonly DependencyProperty DisplayMemberPathProperty = Register<string?>(nameof(DisplayMemberPath), null, (c, v) => c._list.DisplayMemberPath = v);
   /// <summary>Identifies <see cref="SearchMemberPath"/>.</summary>
   public static readonly DependencyProperty SearchMemberPathProperty = Register<string?>(nameof(SearchMemberPath), null, (c, v) => c._list.SearchMemberPath = v);
   /// <summary>Identifies <see cref="GroupMemberPath"/>.</summary>
   public static readonly DependencyProperty GroupMemberPathProperty = Register<string?>(nameof(GroupMemberPath), null, (c, v) => c._list.GroupMemberPath = v);
   /// <summary>Identifies <see cref="SelectedValuePath"/>.</summary>
   public static readonly DependencyProperty SelectedValuePathProperty = Register<string?>(nameof(SelectedValuePath), null, (c, v) => c._list.SelectedValuePath = v);
   /// <summary>Identifies <see cref="Filter"/>.</summary>
   public static readonly DependencyProperty FilterProperty = Register<Func<object, string, bool>?>(nameof(Filter), null, (c, v) => c._list.Filter = v);
   /// <summary>Identifies <see cref="AllowMultiple"/>.</summary>
   public static readonly DependencyProperty AllowMultipleProperty = Register(nameof(AllowMultiple), false, (c, v) => c._list.AllowMultiple = v);
   /// <summary>Identifies <see cref="AllowCustomValue"/>.</summary>
   public static readonly DependencyProperty AllowCustomValueProperty = Register(nameof(AllowCustomValue), false, (c, v) => c._list.AllowCustomValue = v);

   /// <summary>Identifies <see cref="SelectedItem"/>.</summary>
   public static readonly DependencyProperty SelectedItemProperty = RegisterSelection<object?>(nameof(SelectedItem), null, (c, v) => c._list.SelectedItem = v);
   /// <summary>Identifies <see cref="SelectedValue"/>.</summary>
   public static readonly DependencyProperty SelectedValueProperty = RegisterSelection<object?>(nameof(SelectedValue), null, (c, v) => c._list.SelectedValue = v);
   /// <summary>Identifies <see cref="SelectedIndex"/>.</summary>
   public static readonly DependencyProperty SelectedIndexProperty = RegisterSelection(nameof(SelectedIndex), -1, (c, v) => c._list.SelectedIndex = v);
   /// <summary>Identifies <see cref="SelectedItems"/>.</summary>
   public static readonly DependencyProperty SelectedItemsProperty = RegisterSelection<IList?>(nameof(SelectedItems), null, (c, v) => c._list.SelectedItems = v);
   /// <summary>Identifies <see cref="SelectedValues"/>.</summary>
   public static readonly DependencyProperty SelectedValuesProperty = RegisterSelection<IList?>(nameof(SelectedValues), null, (c, v) => c._list.SelectedValues = v);
   /// <summary>Identifies <see cref="CustomValue"/>.</summary>
   public static readonly DependencyProperty CustomValueProperty = RegisterSelection<string?>(nameof(CustomValue), null, (c, v) => c._list.CustomValue = v);

   private static readonly DependencyPropertyKey DisplayValuePropertyKey =
      DependencyProperty.RegisterReadOnly(nameof(DisplayValue), typeof(string), typeof(MatrixDropDown), new PropertyMetadata(null));
   /// <summary>Identifies <see cref="DisplayValue"/>.</summary>
   public static readonly DependencyProperty DisplayValueProperty = DisplayValuePropertyKey.DependencyProperty;

   /// <summary>Identifies <see cref="ItemTemplate"/>.</summary>
   public static readonly DependencyProperty ItemTemplateProperty = Register<DataTemplate?>(nameof(ItemTemplate), null, (c, v) => c.List.Tag = v);
   /// <summary>Identifies <see cref="SelectedItemTemplate"/>.</summary>
   public static readonly DependencyProperty SelectedItemTemplateProperty = Register<DataTemplate?>(nameof(SelectedItemTemplate), null, (c, _) => c.UpdateField());
   /// <summary>Identifies <see cref="ShowClearButton"/>.</summary>
   public static readonly DependencyProperty ShowClearButtonProperty = Register(nameof(ShowClearButton), false, (c, _) => c.UpdateField());
   /// <summary>Identifies <see cref="Placeholder"/>.</summary>
   public static readonly DependencyProperty PlaceholderProperty = Register(nameof(Placeholder), "", (c, _) => c.UpdateField());
   /// <summary>Identifies <see cref="SearchPlaceholder"/>.</summary>
   public static readonly DependencyProperty SearchPlaceholderProperty = Register(nameof(SearchPlaceholder), "Search", (c, _) => c.UpdateSearchPlaceholder());
   /// <summary>Identifies <see cref="IsReadOnly"/>.</summary>
   public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), false, (c, _) => c.UpdateField());
   /// <summary>Identifies <see cref="MaxDropDownHeight"/>.</summary>
   public static readonly DependencyProperty MaxDropDownHeightProperty = Register(nameof(MaxDropDownHeight), 280d, (c, v) => c.List.MaxHeight = v);
   /// <summary>Identifies <see cref="IsDropDownOpen"/>.</summary>
   public static readonly DependencyProperty IsDropDownOpenProperty = DependencyProperty.Register(nameof(IsDropDownOpen), typeof(bool), typeof(MatrixDropDown),
      new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MatrixDropDown)d).ApplyOpen()));

   private readonly MatrixDropDownList _list = new();
   private bool _pushing, _pushAgain;
   private bool _wasOpen;
   private string _openText = "";

   /// <summary>Creates an empty drop-down.</summary>
   public MatrixDropDown() {
      InitializeComponent();
      _list.Dispatch = action => {
         if (Dispatcher.CheckAccess()) return false;
         Dispatcher.BeginInvoke(action);
         return true;
      };
      _list.Updated += (_, _) => Push();
      _list.SelectionChanged += (_, e) => SelectionChanged?.Invoke(this, e);
      List.ItemsSource = _list.Rows;
      List.MaxHeight = MaxDropDownHeight;
      Loaded += (_, _) => ApplyOpen();
      Unloaded += (_, _) => SetCurrentValue(IsDropDownOpenProperty, false);
      IsEnabledChanged += (_, _) => UpdateField();
      UpdateSearchPlaceholder();
      UpdateField();
   }

   private static DependencyProperty Register<T>(string name, T value, Action<MatrixDropDown, T> changed) =>
      DependencyProperty.Register(name, typeof(T), typeof(MatrixDropDown), new PropertyMetadata(value, (d, e) => changed((MatrixDropDown)d, (T)e.NewValue)));

   // The selection properties are also written by the control itself, after the list has settled on a new selection.
   private static DependencyProperty RegisterSelection<T>(string name, T value, Action<MatrixDropDown, T> changed) =>
      DependencyProperty.Register(name, typeof(T), typeof(MatrixDropDown), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
         (d, e) => { if (d is MatrixDropDown { _pushing: false } control) changed(control, (T)e.NewValue); }));

   /// <summary>Raised once after the selection or the custom value has changed, by the user or by code.</summary>
   public event EventHandler<MatrixDropDownSelectionChangedEventArgs>? SelectionChanged;
   /// <summary>Raised after the popup has opened.</summary>
   public event EventHandler? DropDownOpened;
   /// <summary>Raised after the popup has closed.</summary>
   public event EventHandler? DropDownClosed;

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
   /// <summary>Shows a check box per item and allows more than one selected item. The popup then stays open while checking.</summary>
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

   /// <summary>Draws an item in the list. Its data context is the item.</summary>
   public DataTemplate? ItemTemplate { get => (DataTemplate?)GetValue(ItemTemplateProperty); set => SetValue(ItemTemplateProperty, value); }
   /// <summary>Draws the selected item in the closed field. Not used with <see cref="AllowMultiple"/> or a custom value.</summary>
   public DataTemplate? SelectedItemTemplate { get => (DataTemplate?)GetValue(SelectedItemTemplateProperty); set => SetValue(SelectedItemTemplateProperty, value); }
   /// <summary>Shows a button that clears the selection while there is one.</summary>
   public bool ShowClearButton { get => (bool)GetValue(ShowClearButtonProperty); set => SetValue(ShowClearButtonProperty, value); }
   /// <summary>The hint in the field while nothing is selected.</summary>
   public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
   /// <summary>The hint in the empty search box.</summary>
   public string SearchPlaceholder { get => (string)GetValue(SearchPlaceholderProperty); set => SetValue(SearchPlaceholderProperty, value); }
   /// <summary>Shows the value without letting the user change it: the popup does not open and nothing can be cleared.</summary>
   public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
   /// <summary>The largest height of the list in the popup; 280 by default.</summary>
   public double MaxDropDownHeight { get => (double)GetValue(MaxDropDownHeightProperty); set => SetValue(MaxDropDownHeightProperty, value); }
   /// <summary>Whether the popup is open. Binds two-way by default.</summary>
   public bool IsDropDownOpen { get => (bool)GetValue(IsDropDownOpenProperty); set => SetValue(IsDropDownOpenProperty, value); }

   /// <summary>Removes the selection and the custom value.</summary>
   public void ClearSelection() => _list.Clear();

   internal MatrixDropDownList Choices => _list;

   #region Field

   // SetCurrentValue keeps the bindings of the properties and writes the new value to their source.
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
      UpdateField();
      UpdatePopup();
   }

   private void Put(DependencyProperty property, object? value) {
      if (!Equals(GetValue(property), value)) SetCurrentValue(property, value);
   }

   private void UpdateField() {
      var clear = ShowClearButton && !IsReadOnly && _list.HasSelection;
      var template = !AllowMultiple && CustomValue is null && SelectedItem is not null ? SelectedItemTemplate : null;
      var hasText = !string.IsNullOrEmpty(DisplayValue);
      ValueText.Text = hasText ? DisplayValue : Placeholder;
      ValueText.Opacity = hasText ? 1 : 0.45;
      ValueText.Visibility = template is null ? Visibility.Visible : Visibility.Collapsed;
      ValueContent.ContentTemplate = template;
      ValueContent.Content = template is null ? null : SelectedItem;
      ValueContent.Visibility = template is null ? Visibility.Collapsed : Visibility.Visible;
      ValueArea.Margin = new Thickness(14, 0, clear ? 60 : IsReadOnly ? 14 : 32, 0);
      ClearButton.Visibility = clear ? Visibility.Visible : Visibility.Collapsed;
      Toggle.Visibility = IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
      ReadOnlySurface.Visibility = IsReadOnly ? Visibility.Visible : Visibility.Collapsed;
      Field.Opacity = IsEnabled ? 1 : 0.4;
      if (IsReadOnly || !IsEnabled) SetCurrentValue(IsDropDownOpenProperty, false);
      UpdateValueToolTip();
   }

   private void OnValueSizeChanged(object sender, SizeChangedEventArgs e) => UpdateValueToolTip();

   // Only a text that does not fit gets a tool tip; otherwise a tool tip set on the control itself stays in charge.
   private void UpdateValueToolTip() {
      string? text = null;
      if (ValueText.Visibility == Visibility.Visible && ValueText.ActualWidth > 0 && DisplayValue is { Length: > 0 } value) {
         var probe = new TextBlock { Text = value, FontFamily = FontFamily, FontSize = FontSize, FontStyle = FontStyle, FontWeight = FontWeight, FontStretch = FontStretch };
         probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
         if (probe.DesiredSize.Width > ValueText.ActualWidth + 0.5) text = value;
      }
      Toggle.ToolTip = ReadOnlySurface.ToolTip = text;
   }

   private void UpdateSearchPlaceholder() {
      Search.Tag = SearchPlaceholder;
      AutomationProperties.SetName(Search, string.IsNullOrWhiteSpace(SearchPlaceholder) ? "Search" : SearchPlaceholder);
   }

   private void OnToggleClick(object sender, RoutedEventArgs e) {
      Focus();
      SetCurrentValue(IsDropDownOpenProperty, true);
   }

   private void OnClearClick(object sender, RoutedEventArgs e) {
      _list.Clear();
      // The button disappears with the selection, so the focus moves to the field and not out of the control.
      Focus();
   }

   /// <inheritdoc />
   protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e) {
      base.OnIsKeyboardFocusedChanged(e);
      FocusRing.Visibility = IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
   }

   /// <inheritdoc />
   protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
      base.OnMouseLeftButtonDown(e);
      if (IsReadOnly && !e.Handled) e.Handled = Focus();
   }

   /// <inheritdoc />
   protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.Handled || IsDropDownOpen || IsReadOnly || !IsKeyboardFocused) return;
      var key = e.Key == Key.System ? e.SystemKey : e.Key;
      if (key is Key.F4 or Key.Enter or Key.Space && Keyboard.Modifiers == ModifierKeys.None
          || key == Key.Down && Keyboard.Modifiers == ModifierKeys.Alt) {
         SetCurrentValue(IsDropDownOpenProperty, true);
         e.Handled = true;
      }
   }

   /// <inheritdoc />
   protected override void OnTextInput(TextCompositionEventArgs e) {
      base.OnTextInput(e);
      if (e.Handled || IsDropDownOpen || IsReadOnly || !IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
      _openText = e.Text;
      SetCurrentValue(IsDropDownOpenProperty, true);
      e.Handled = true;
   }

   #endregion

   #region Popup

   private void ApplyOpen() {
      var open = IsDropDownOpen;
      if (open && (IsReadOnly || !IsEnabled)) { SetCurrentValue(IsDropDownOpenProperty, false); return; }
      // A popup needs the window of its field; before that the wish is kept and carried out on Loaded.
      if (open && !IsLoaded) return;
      if (DropDown.IsOpen == open) return;
      if (open) {
         Search.Text = _openText;
         _list.SearchText = _openText;
         _openText = "";
         PopupBorder.MinWidth = ActualWidth;
         PopupBorder.MaxWidth = Math.Max(MaxPopupWidth, ActualWidth);
         UpdatePopup();
      }
      DropDown.IsOpen = open;
   }

   private void OnPopupOpened(object? sender, EventArgs e) {
      _wasOpen = true;
      Dispatcher.InvokeAsync(() => {
         if (!DropDown.IsOpen) return;
         // The list only measures the rows on screen. Without this the popup would become narrower while scrolling.
         PopupBorder.MinWidth = Math.Max(PopupBorder.MinWidth, PopupBorder.ActualWidth);
         if (_list.Rows.FirstOrDefault(row => row.IsSelected) is { } selected) { List.SelectedItem = selected; List.ScrollIntoView(selected); }
         else List.SelectedIndex = -1;
         Keyboard.Focus(Search);
         Search.CaretIndex = Search.Text.Length;
      }, DispatcherPriority.Input);
      (UIElementAutomationPeer.FromElement(this) as Peer)?.RaiseExpanded(true);
      DropDownOpened?.Invoke(this, EventArgs.Empty);
   }

   private void OnPopupClosed(object? sender, EventArgs e) {
      SetCurrentValue(IsDropDownOpenProperty, false);
      if (!_wasOpen) return;
      _wasOpen = false;
      (UIElementAutomationPeer.FromElement(this) as Peer)?.RaiseExpanded(false);
      DropDownClosed?.Invoke(this, EventArgs.Empty);
   }

   private void UpdatePopup() {
      var tools = _list.HasGroups;
      GroupTools.Visibility = tools ? Visibility.Visible : Visibility.Collapsed;
      CollapseAllButton.IsEnabled = tools && _list.CanCollapseAll;
      ExpandAllButton.IsEnabled = tools && _list.CanExpandAll;
      EmptyText.Visibility = _list.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
      List.Visibility = _list.Rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
   }

   private void OnSearchChanged(object sender, TextChangedEventArgs e) => _list.SearchText = Search.Text;

   private void OnCollapseAll(object sender, RoutedEventArgs e) => CollapseAll();
   private void OnExpandAll(object sender, RoutedEventArgs e) => ExpandAll();

   // The pressed button has nothing left to do and is disabled; its counterpart takes the focus over.
   private void CollapseAll() { _list.CollapseAll(); ExpandAllButton.Focus(); }
   private void ExpandAll() { _list.ExpandAll(); CollapseAllButton.Focus(); }

   // A button takes the mouse from the popup while Space is down. When it lets go with the pointer outside, the popup
   // sees a click outside and closes. So Space runs the command right here, without the button.
   private void OnGroupToolKey(object sender, KeyEventArgs e) {
      if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None) return;
      e.Handled = true;
      // The focus has moved to the counterpart by now; a held key must not switch back and forth.
      if (e.IsRepeat) return;
      if (CollapseAllButton.IsKeyboardFocused) CollapseAll();
      else if (ExpandAllButton.IsKeyboardFocused) ExpandAll();
   }

   private void OnPopupKey(object sender, KeyEventArgs e) {
      var key = e.Key == Key.System ? e.SystemKey : e.Key;
      if (key is Key.Escape or Key.F4 || key == Key.Up && Keyboard.Modifiers == ModifierKeys.Alt) { Close(); e.Handled = true; }
   }

   private void OnSearchKey(object sender, KeyEventArgs e) {
      if (e.Key == Key.Enter) {
         if (_list.DefaultRow is { } row) Choose(row);
         e.Handled = true;
      }
      else if (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.None && List.Items.Count > 0) {
         FocusRow(Math.Max(0, List.SelectedIndex));
         e.Handled = true;
      }
   }

   private void OnListKey(object sender, KeyEventArgs e) {
      if (List.SelectedItem is not MatrixDropDownRow row) return;
      switch (e.Key) {
         case Key.Enter:
         case Key.Space when row.ShowCheckBox || row.IsGroup:
            Choose(row);
            // A large group replaces all containers, so the row has to take the focus again.
            if (row.IsGroup) FocusRow(_list.Rows.IndexOf(row));
            break;
         case Key.Left when row.IsGroup: _list.SetExpanded(row, false); FocusRow(_list.Rows.IndexOf(row)); break;
         case Key.Right when row.IsGroup: _list.SetExpanded(row, true); FocusRow(_list.Rows.IndexOf(row)); break;
         // From an item Left goes to the header of its group, so the next Left closes it.
         case Key.Left when row.IsIndented && _list.Rows.FirstOrDefault(r => r.IsGroup && r.Text == row.Group) is { } header:
            FocusRow(_list.Rows.IndexOf(header));
            break;
         case Key.Up when List.SelectedIndex == 0: Keyboard.Focus(Search); break;
         default: return;
      }
      e.Handled = true;
   }

   // Typing anywhere in the popup continues the search.
   private void OnPopupText(object sender, TextCompositionEventArgs e) {
      if (Search.IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
      Keyboard.Focus(Search);
      Search.AppendText(e.Text);
      Search.CaretIndex = Search.Text.Length;
      e.Handled = true;
   }

   private void OnListClick(object sender, MouseButtonEventArgs e) {
      if (ItemsControl.ContainerFromElement(List, e.OriginalSource as DependencyObject) is not ListBoxItem { DataContext: MatrixDropDownRow row }) return;
      Choose(row);
      e.Handled = true;
   }

   private void FocusRow(int index) {
      if (index < 0 || index >= List.Items.Count) return;
      List.SelectedIndex = index;
      List.ScrollIntoView(List.SelectedItem);
      List.UpdateLayout();
      (List.ItemContainerGenerator.ContainerFromIndex(index) as UIElement ?? List).Focus();
   }

   private void Choose(MatrixDropDownRow row) { if (_list.Choose(row)) Close(); }

   private void Close() {
      SetCurrentValue(IsDropDownOpenProperty, false);
      Focus();
   }

   #endregion

   /// <inheritdoc />
   protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

   // Announces the control as a combo box with its current text and popup state.
   private sealed class Peer(MatrixDropDown owner) : UserControlAutomationPeer(owner), IExpandCollapseProvider, IValueProvider
   {
      private MatrixDropDown Control => (MatrixDropDown)Owner;

      protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;
      protected override string GetClassNameCore() => nameof(MatrixDropDown);
      public override object? GetPattern(PatternInterface patternInterface) =>
         patternInterface is PatternInterface.ExpandCollapse or PatternInterface.Value ? this : base.GetPattern(patternInterface);

      public ExpandCollapseState ExpandCollapseState => Control.IsDropDownOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
      public void Expand() { if (!IsEnabled()) throw new ElementNotEnabledException(); Control.SetCurrentValue(IsDropDownOpenProperty, true); }
      public void Collapse() => Control.SetCurrentValue(IsDropDownOpenProperty, false);

      public bool IsReadOnly => true;
      public string Value => Control.DisplayValue ?? "";
      public void SetValue(string value) => throw new InvalidOperationException("Choose a value from the list.");

      public void RaiseExpanded(bool expanded) => RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
         expanded ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded, expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
   }
}

// Picks the look of a row by its kind.
internal sealed class MatrixDropDownRowTemplateSelector : DataTemplateSelector
{
   public DataTemplate? Item { get; set; }
   public DataTemplate? Group { get; set; }
   public DataTemplate? CustomValue { get; set; }

   public override DataTemplate? SelectTemplate(object item, DependencyObject container) => (item as MatrixDropDownRow)?.Kind switch {
      MatrixDropDownRowKind.Group => Group,
      MatrixDropDownRowKind.CustomValue => CustomValue,
      _ => Item
   };
}
