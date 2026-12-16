using Em.Ui.Core;
using Microsoft.Maui.Controls.Shapes;

namespace Em.Ui.Maui.Controls;

// The options of an open MatrixDropDown: title, search box, group buttons and the virtual list.
// Design: doc/design/MatrixDropDown.figcraft, page 20.
internal sealed class MatrixDropDownPanel : ContentView
{
   private readonly MatrixDropDownList _list;
   private readonly Entry _search;
   private readonly IconButton _clearSearch = new() { Glyph = FontIcons.Xmark, IconSize = 20, IsVisible = false };
   private readonly IconButton _collapseAll = new() { Glyph = FontIcons.AnglesUp, IconSize = 16 };
   private readonly IconButton _expandAll = new() { Glyph = FontIcons.AnglesDown, IconSize = 16 };
   private readonly HorizontalStackLayout _tools;
   private readonly Border _searchField;
   private readonly CollectionView _rows;
   private readonly Action _close;

   public MatrixDropDownPanel(MatrixDropDownList list, string title, string searchPlaceholder, DataTemplate? itemTemplate, Action close) {
      _list = list; _close = close;

      var heading = new Label { Text = title, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, VerticalOptions = LayoutOptions.Center };
      heading.SetDynamicResource(StyleProperty, "titleLargeTextStyle");
      SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
      var closeButton = Named(new IconButton { Glyph = FontIcons.Xmark }, "Close");
      closeButton.Clicked += (_, _) => _close();
      var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Padding = new Thickness(24, 8, 8, 0), MinimumHeightRequest = 64 };
      header.Add(heading, 0); header.Add(closeButton, 1);

      var glass = new FontIcon { Glyph = FontIcons.MagnifyingGlass, IconSize = 20 };
      MatrixDropDownLook.Paint(glass, FontIcon.TintColorProperty, "onSurfaceVariant");
      AutomationProperties.SetIsInAccessibleTree(glass, false);
      _search = new Entry { Placeholder = searchPlaceholder, ReturnType = ReturnType.Done, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, VerticalOptions = LayoutOptions.Center };
      SemanticProperties.SetDescription(_search, string.IsNullOrWhiteSpace(searchPlaceholder) ? "Search" : searchPlaceholder);
#if ANDROID
      // The rounded search field has its own outline, so the line Android draws under the text goes.
      _search.HandlerChanged += (_, _) => {
         if (_search.Handler?.PlatformView is Android.Widget.EditText edit) edit.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
      };
#endif
      _search.TextChanged += (_, e) => _list.SearchText = e.NewTextValue ?? "";
      _search.Completed += (_, _) => { if (_list.DefaultRow is { } row) Choose(row); };
      Named(_clearSearch, "Clear search").Clicked += (_, _) => { _search.Text = ""; _search.Focus(); };
      var searchRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
      searchRow.Add(glass, 0); searchRow.Add(_search, 1); searchRow.Add(_clearSearch, 2);
      // As tall as the clear button with the outline, so the list does not move when the button appears.
      _searchField = new Border { Content = searchRow, Margin = new Thickness(16, 4, 16, 8), MinimumHeightRequest = 50 };
      _searchField.SetDynamicResource(StyleProperty, "searchFieldStyle");

      Named(_collapseAll, "Collapse all").Clicked += (_, _) => _list.CollapseAll();
      Named(_expandAll, "Expand all").Clicked += (_, _) => _list.ExpandAll();
      _tools = new HorizontalStackLayout { HorizontalOptions = LayoutOptions.End, Padding = new Thickness(0, 0, 12, 0), Children = { _collapseAll, _expandAll } };

      var empty = new Label { Text = "No results", HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center, HeightRequest = 96, VerticalOptions = LayoutOptions.Start };
      empty.SetDynamicResource(StyleProperty, "bodyMediumTextStyle");
      MatrixDropDownLook.Paint(empty, Label.TextColorProperty, "onSurfaceVariant");
      _rows = new CollectionView {
         SelectionMode = SelectionMode.None, ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems, EmptyView = empty,
         ItemTemplate = new RowTemplateSelector(
            new DataTemplate(() => new ItemRowView(itemTemplate, Choose)),
            new DataTemplate(() => new GroupRowView(Choose)),
            new DataTemplate(() => new CustomRowView(Choose))),
         ItemsSource = _list.Rows
      };

      foreach (var button in new[] { closeButton, _clearSearch, _collapseAll, _expandAll }) MatrixDropDownLook.Paint(button, IconButton.TintColorProperty, "onSurfaceVariant");
      var layout = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) } };
      layout.Add(header, 0, 0); layout.Add(_searchField, 0, 1); layout.Add(_tools, 0, 2); layout.Add(_rows, 0, 3);
      var surface = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(28, 28, 0, 0) }, Content = layout };
      MatrixDropDownLook.Paint(surface, BackgroundColorProperty, "surfaceContainerLow");
      Content = surface;

      _list.Updated += OnUpdated;
      OnUpdated(null, EventArgs.Empty);
   }

   /// <summary>Brings the first selected choice into view.</summary>
   public void ShowSelected() {
      if (_list.Rows.FirstOrDefault(row => row.IsSelected) is { } row)
         Dispatcher.Dispatch(() => { if (_rows.ItemsSource is not null) _rows.ScrollTo(row, position: ScrollToPosition.Center, animate: false); });
   }

   /// <summary>Lets go of the list, which belongs to the field and lives on.</summary>
   public void Release() {
      // Done on the keyboard closes the panel but not the keyboard itself.
      if (_search.IsSoftInputShowing()) _ = _search.HideSoftInputAsync(CancellationToken.None);
      _list.Updated -= OnUpdated;
      // The rows stay until the closing animation has taken the panel off the screen.
      if (IsLoaded) Unloaded += (_, _) => { if (!IsLoaded) _rows.ItemsSource = null; };
      else _rows.ItemsSource = null;
   }

   private void Choose(MatrixDropDownRow row) { if (_list.Choose(row)) _close(); }

   private void OnUpdated(object? sender, EventArgs e) {
      _tools.IsVisible = _list.HasGroups;
      _collapseAll.IsEnabled = _list.CanCollapseAll; _collapseAll.Opacity = _list.CanCollapseAll ? 1 : .4;
      _expandAll.IsEnabled = _list.CanExpandAll; _expandAll.Opacity = _list.CanExpandAll ? 1 : .4;
      _clearSearch.IsVisible = _list.SearchText.Length > 0;
      _searchField.Padding = new Thickness(16, 0, _clearSearch.IsVisible ? 0 : 16, 0);
   }

   private static IconButton Named(IconButton button, string name) {
      SemanticProperties.SetDescription(button, name);
      ToolTipProperties.SetText(button, name);
      return button;
   }

   private sealed class RowTemplateSelector(DataTemplate item, DataTemplate group, DataTemplate customValue) : DataTemplateSelector
   {
      protected override DataTemplate OnSelectTemplate(object value, BindableObject container) => (value as MatrixDropDownRow)?.Kind switch {
         MatrixDropDownRowKind.Group => group,
         MatrixDropDownRowKind.CustomValue => customValue,
         _ => item
      };
   }

   // A row that can be tapped. State is bound to its row, so a recycled view always shows the row it has now.
   private abstract class RowView : ContentView
   {
      private static readonly BindableProperty StateProperty = BindableProperty.Create("State", typeof(string), typeof(RowView), null, propertyChanged: (b, _, _) => ((RowView)b).Refresh());
      private static readonly BindableProperty CaptionProperty = BindableProperty.Create("Caption", typeof(string), typeof(RowView), null, propertyChanged: (b, _, _) => ((RowView)b).Refresh());
      private static readonly BindableProperty CountProperty = BindableProperty.Create("Count", typeof(int), typeof(RowView), 0, propertyChanged: (b, _, _) => ((RowView)b).Refresh());

      protected RowView(Action<MatrixDropDownRow> choose) {
         var tap = new TapGestureRecognizer();
         tap.Tapped += (_, _) => { if (Row is { } row) choose(row); };
         GestureRecognizers.Add(tap);
         this.SetBinding(StateProperty, static (MatrixDropDownRow row) => row.StateText, BindingMode.OneWay);
         this.SetBinding(CaptionProperty, static (MatrixDropDownRow row) => row.Caption, BindingMode.OneWay);
         this.SetBinding(CountProperty, static (MatrixDropDownRow row) => row.Count, BindingMode.OneWay);
      }

      protected MatrixDropDownRow? Row => BindingContext as MatrixDropDownRow;

      protected override void OnBindingContextChanged() {
         base.OnBindingContextChanged();
         Refresh();
      }

      private void Refresh() {
         if (Row is not { } row) return;
         SemanticProperties.SetDescription(this, string.Join(", ", new[] { row.Caption, row.IsGroup ? $"{row.Count} items" : "", row.StateText }.Where(text => text.Length > 0)));
         Show(row);
      }

      protected abstract void Show(MatrixDropDownRow row);

      protected static Label Text(string style) {
         var label = new Label { LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
         label.SetDynamicResource(StyleProperty, style);
         AutomationProperties.SetIsInAccessibleTree(label, false);
         return label;
      }
   }

   private sealed class ItemRowView : RowView
   {
      private readonly DataTemplate? _template;
      private readonly Label _text = Text("bodyLargeParagraphStyle");
      private readonly ContentView _content = new() { VerticalOptions = LayoutOptions.Center, InputTransparent = true };
      // The native box draws 18 inside an area of 32; the negative margin brings its slot back to the 24 of the design.
      private readonly CheckBox _check = new() { WidthRequest = 32, HeightRequest = 32, Margin = new Thickness(-4, 0, 8, 0), VerticalOptions = LayoutOptions.Center, InputTransparent = true };
      private readonly FontIcon _mark = new() { Glyph = FontIcons.Check, IconSize = 20, Margin = new Thickness(12, 0, 0, 0), VerticalOptions = LayoutOptions.Center, InputTransparent = true };
      private readonly Border _surface;

      public ItemRowView(DataTemplate? template, Action<MatrixDropDownRow> choose) : base(choose) {
         _template = template;
         foreach (var part in new View[] { _check, _mark, _content }) AutomationProperties.SetIsInAccessibleTree(part, false);
         MatrixDropDownLook.Paint(_mark, FontIcon.TintColorProperty, "onSecondaryContainer");
         var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
         row.Add(_check, 0); row.Add(_text, 1); row.Add(_content, 1); row.Add(_mark, 2);
         _surface = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, MinimumHeightRequest = 56, Content = row, InputTransparent = true };
         Padding = new Thickness(12, 0);
         Content = _surface;
      }

      protected override void Show(MatrixDropDownRow row) {
         var marked = row is { IsSelected: true, ShowCheckBox: false };
         _surface.Padding = new Thickness(row.IsIndented ? 28 : 12, 12, 12, 12);
         _check.IsVisible = row.ShowCheckBox;
         _check.IsChecked = row.IsSelected;
         _mark.IsVisible = marked;
         _text.Text = row.Text;
         _text.IsVisible = _template is null;
         _content.IsVisible = _template is not null;
         MatrixDropDownLook.ShowTemplate(_content, _template, row.Item, this);
         MatrixDropDownLook.Paint(_text, Label.TextColorProperty, marked ? "onSecondaryContainer" : "onSurface");
         if (marked) MatrixDropDownLook.Paint(_surface, BackgroundColorProperty, "secondaryContainer");
         else _surface.BackgroundColor = Colors.Transparent;
      }
   }

   private sealed class GroupRowView : RowView
   {
      private readonly Label _name = Text("labelLargeTextStyle");
      private readonly Label _count = Text("supportTextStyle");
      private readonly FontIcon _chevron = new() { IconSize = 16, VerticalOptions = LayoutOptions.Center, InputTransparent = true };

      public GroupRowView(Action<MatrixDropDownRow> choose) : base(choose) {
         AutomationProperties.SetIsInAccessibleTree(_chevron, false);
         foreach (var label in new[] { _name, _count }) MatrixDropDownLook.Paint(label, Label.TextColorProperty, "onSurfaceVariant");
         MatrixDropDownLook.Paint(_chevron, FontIcon.TintColorProperty, "onSurfaceVariant");
         var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8, Padding = new Thickness(24, 0), MinimumHeightRequest = 48, InputTransparent = true };
         row.Add(_name, 0); row.Add(_count, 1); row.Add(_chevron, 2);
         Content = row;
      }

      protected override void Show(MatrixDropDownRow row) {
         _name.Text = row.Text;
         _count.Text = row.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
         _chevron.Glyph = row.IsExpanded ? FontIcons.ChevronUp : FontIcons.ChevronDown;
      }
   }

   private sealed class CustomRowView : RowView
   {
      private readonly Label _text = Text("bodyLargeParagraphStyle");

      public CustomRowView(Action<MatrixDropDownRow> choose) : base(choose) {
         var plus = new FontIcon { Glyph = FontIcons.Plus, IconSize = 20, VerticalOptions = LayoutOptions.Center };
         AutomationProperties.SetIsInAccessibleTree(plus, false);
         MatrixDropDownLook.Paint(plus, FontIcon.TintColorProperty, "primary");
         MatrixDropDownLook.Paint(_text, Label.TextColorProperty, "primary");
         var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 12, Padding = new Thickness(24, 0), MinimumHeightRequest = 56, InputTransparent = true };
         row.Add(plus, 0); row.Add(_text, 1);
         Content = row;
      }

      protected override void Show(MatrixDropDownRow row) => _text.Text = row.Caption;
   }
}

// The colours and templates shared by the field and its panel.
internal static class MatrixDropDownLook
{
   private static readonly Lazy<Styles.Palette> s_palette = new(() => new Styles.Palette());

   public static void Paint(BindableObject target, BindableProperty property, string role) =>
      target.SetAppThemeColor(property, (Color)s_palette.Value[role + "Light"], (Color)s_palette.Value[role + "Dark"]);

   public static void PaintBrush(BindableObject target, BindableProperty property, string role) =>
      target.SetAppTheme<Brush>(property, new SolidColorBrush((Color)s_palette.Value[role + "Light"]), new SolidColorBrush((Color)s_palette.Value[role + "Dark"]));

   /// <summary>Shows an item with a template, and only builds new content when the template is another one.</summary>
   public static void ShowTemplate(ContentView host, DataTemplate? template, object? item, BindableObject container) {
      if (template is DataTemplateSelector selector && item is not null) template = selector.SelectTemplate(item, container);
      if (template is null) { host.Content = null; return; }
      if (host.Content is null || !ReferenceEquals(host.GetValue(TemplateProperty), template)) {
         host.Content = template.CreateContent() as View ?? throw new InvalidOperationException("The template of a MatrixDropDown must contain a View.");
         host.SetValue(TemplateProperty, template);
      }
      host.Content.BindingContext = item;
   }

   private static readonly BindableProperty TemplateProperty = BindableProperty.CreateAttached("Template", typeof(DataTemplate), typeof(MatrixDropDownLook), null);
}
