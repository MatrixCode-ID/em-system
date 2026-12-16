using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using Em.Ui.Core;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Controls.Tests;

// The control is measured without a window and its popup never opens, so nothing appears on the desktop.
public class MatrixDropDownTests
{
   public sealed class Language(string code, string name, string country)
   {
      public string Code { get; } = code;
      public string Name { get; } = name;
      public string Country { get; } = country;
   }

   private sealed class Host : MvvmModelBase
   {
      public Language? Item { get => Get<Language?>(); set => Set(value); }
      public string? Value { get => Get<string?>(); set => Set(value); }
      public string? Custom { get => Get<string?>(); set => Set(value); }
      public int Index { get => Get(-1); set => Set(value); }
      public ObservableCollection<Language> Items { get; } = [];
      public System.Collections.IList? Values { get => Get<System.Collections.IList?>(); set => Set(value); }
   }

   private static readonly Language English = new("en-US", "English", "United States");
   private static readonly Language French = new("fr-FR", "Français", "France");

   private static MatrixDropDown Control(Action<MatrixDropDown>? setup = null) {
      var control = new MatrixDropDown { Width = 240, DisplayMemberPath = "Name", SelectedValuePath = "Code", ItemsSource = new[] { English, French } };
      setup?.Invoke(control);
      Layout(control);
      return control;
   }

   private static void Layout(UIElement element) {
      element.Measure(new Size(400, 400)); element.Arrange(new Rect(0, 0, 400, 400)); element.UpdateLayout();
   }

   private static T Part<T>(MatrixDropDown control, string name) where T : class => Assert.IsAssignableFrom<T>(control.FindName(name));
   private static void Bind(MatrixDropDown control, DependencyProperty property, Host host, string path, BindingMode mode = BindingMode.Default) =>
      BindingOperations.SetBinding(control, property, new Binding(path) { Source = host, Mode = mode });
   private static void Press(MatrixDropDown control, string name) => Part<ButtonBase>(control, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

   [WpfFact]
   public void XamlLoadsThroughTheSharedNamespace() {
      var control = Assert.IsType<MatrixDropDown>(XamlReader.Parse(
         """<emc:MatrixDropDown xmlns:emc="https://MatrixCode/wpf/controls" Placeholder="Select a language" AllowMultiple="True" MaxDropDownHeight="200"/>"""));
      Layout(control);
      Assert.Equal(42, control.ActualHeight); Assert.Equal("Select a language", Part<TextBlock>(control, "ValueText").Text);
      Assert.Equal(200, Part<ListBox>(control, "List").MaxHeight);
   }

   [WpfFact]
   public void SelectionPropertiesBindTwoWayAndAgree() {
      var host = new Host { Value = "fr-FR" };
      var control = Control(c => {
         Bind(c, MatrixDropDown.SelectedItemProperty, host, nameof(Host.Item));
         Bind(c, MatrixDropDown.SelectedIndexProperty, host, nameof(Host.Index));
         Bind(c, MatrixDropDown.CustomValueProperty, host, nameof(Host.Custom));
         Bind(c, MatrixDropDown.SelectedValueProperty, host, nameof(Host.Value));
      });
      Assert.Same(French, control.SelectedItem); Assert.Same(French, host.Item); Assert.Equal(1, host.Index); Assert.Equal("Français", control.DisplayValue);

      control.Choices.Choose(control.Choices.Rows[0]);
      Assert.Same(English, host.Item); Assert.Equal("en-US", host.Value); Assert.Equal(0, host.Index);

      host.Custom = "Klingon";
      Assert.Null(host.Item); Assert.Null(host.Value); Assert.Equal(-1, host.Index); Assert.Equal("Klingon", control.DisplayValue);
      host.Item = French;
      Assert.Null(host.Custom); Assert.Equal("fr-FR", host.Value);
   }

   [WpfFact]
   public void SelectedItemsBindToACollectionOfTheHost() {
      var host = new Host();
      var control = Control(c => { c.AllowMultiple = true;
         // WPF refuses a two-way binding to a property without a setter; the list itself is updated in place.
         Bind(c, MatrixDropDown.SelectedItemsProperty, host, nameof(Host.Items), BindingMode.OneWay);
         Bind(c, MatrixDropDown.SelectedValuesProperty, host, nameof(Host.Values));
      });
      foreach (var row in control.Choices.Rows.Reverse().ToArray()) Assert.False(control.Choices.Choose(row));
      Assert.Equal([French, English], host.Items); Assert.Equal(["fr-FR", "en-US"], host.Values!.Cast<string>()); Assert.Equal("English, Français", control.DisplayValue);
      Assert.Equal("English, Français", Part<TextBlock>(control, "ValueText").Text);
      host.Items.Remove(English);
      Assert.Equal("Français", control.DisplayValue); Assert.Same(French, control.SelectedItem);
      control.ClearSelection();
      Assert.Empty(host.Items); Assert.Same(host.Items, control.SelectedItems);
   }

   [WpfFact]
   public void SelectedItemsAreHandedToAnEmptyProperty() {
      var control = Control(c => c.AllowMultiple = true);
      Assert.Null(control.SelectedItems);
      control.Choices.Choose(control.Choices.Rows[0]);
      Assert.Equal([English], control.SelectedItems!.Cast<Language>()); Assert.Equal(["en-US"], control.SelectedValues!.Cast<string>());
   }

   [WpfFact]
   public void FieldShowsPlaceholderTextTemplateAndClearButton() {
      var control = Control(c => { c.Placeholder = "Select a language"; c.ShowClearButton = true; });
      var text = Part<TextBlock>(control, "ValueText"); var content = Part<ContentPresenter>(control, "ValueContent"); var clear = Part<Button>(control, "ClearButton");
      Assert.Equal("Select a language", text.Text); Assert.Equal(0.45, text.Opacity); Assert.Equal(Visibility.Collapsed, clear.Visibility);

      control.SelectedItem = English;
      Assert.Equal("English", text.Text); Assert.Equal(1, text.Opacity); Assert.Equal(Visibility.Visible, clear.Visibility);

      control.SelectedItemTemplate = (DataTemplate)XamlReader.Parse(
         """<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Country}"/></DataTemplate>""");
      Layout(control);
      Assert.Equal(Visibility.Collapsed, text.Visibility); Assert.Same(English, content.Content); Assert.Equal(Visibility.Visible, content.Visibility);

      Press(control, "ClearButton");
      Assert.Null(control.SelectedItem); Assert.Equal("Select a language", text.Text); Assert.Equal(Visibility.Visible, text.Visibility);
      Assert.Equal(Visibility.Collapsed, clear.Visibility);
   }

   [WpfFact]
   public void OnlyTextThatDoesNotFitGetsAToolTip() {
      var control = Control(c => c.AllowMultiple = true);
      control.SelectedItem = English; Layout(control);
      Assert.Null(Part<ToggleButton>(control, "Toggle").ToolTip);
      control.Width = 90; control.SelectedItems = new[] { English, French }; Layout(control);
      Assert.Equal("English, Français", Part<ToggleButton>(control, "Toggle").ToolTip);
   }

   [WpfFact]
   public void ReadOnlyAndDisabledFieldsDoNotOpen() {
      var control = Control(c => { c.SelectedItem = English; c.ShowClearButton = true; c.IsReadOnly = true; });
      control.IsDropDownOpen = true;
      Assert.False(control.IsDropDownOpen); Assert.Equal(Visibility.Collapsed, Part<Button>(control, "ClearButton").Visibility);
      Assert.Equal(Visibility.Collapsed, Part<ToggleButton>(control, "Toggle").Visibility); Assert.Equal(Visibility.Visible, Part<Border>(control, "ReadOnlySurface").Visibility);
      control.IsReadOnly = false; control.IsEnabled = false; control.IsDropDownOpen = true;
      Assert.False(control.IsDropDownOpen); Assert.Equal(0.4, Part<Grid>(control, "Field").Opacity);
   }

   [WpfFact]
   public void GroupButtonsFollowTheGroups() {
      var control = Control();
      var tools = Part<StackPanel>(control, "GroupTools"); var collapse = Part<Button>(control, "CollapseAllButton"); var expand = Part<Button>(control, "ExpandAllButton");
      Assert.Equal(Visibility.Collapsed, tools.Visibility);
      control.GroupMemberPath = "Country";
      Assert.Equal(Visibility.Visible, tools.Visibility); Assert.True(collapse.IsEnabled); Assert.False(expand.IsEnabled);
      Assert.Equal("Collapse all", collapse.ToolTip); Assert.Equal("Expand all", expand.ToolTip);
      Press(control, "CollapseAllButton");
      Assert.Equal(2, control.Choices.Rows.Count); Assert.False(collapse.IsEnabled); Assert.True(expand.IsEnabled);
      Press(control, "ExpandAllButton");
      Assert.Equal(4, control.Choices.Rows.Count);
   }

   // The popup stays closed, so its content is laid out on its own to look at the rows.
   private static ListBoxItem[] Rows(MatrixDropDown control) {
      var popup = Part<Popup>(control, "DropDown"); var border = Assert.IsType<Border>(popup.Child);
      popup.Child = null;
      border.Width = 360; Layout(border);
      var list = (ListBox)LogicalTreeHelper.FindLogicalNode(border, "List");
      return [.. Enumerable.Range(0, list.Items.Count).Select(i => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i)))];
   }

   private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject {
      for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) {
         var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
         if (child is UIElement { Visibility: not Visibility.Visible }) continue;
         if (child is T match) yield return match;
         foreach (var nested in Find<T>(child)) yield return nested;
      }
   }

   [WpfFact]
   public void RowsShowTextGroupsAndCheckBoxes() {
      var control = Control(c => { c.GroupMemberPath = "Country"; c.AllowMultiple = true; c.SelectedItem = English; });
      var rows = Rows(control);
      Assert.Equal(4, rows.Length);
      Assert.Equal(["United States", "1"], Find<TextBlock>(rows[0]).Select(text => text.Text).Where(text => text.Length > 1 || char.IsDigit(text[0])));
      Assert.Empty(Find<CheckBox>(rows[0])); Assert.Equal(33, rows[0].ActualHeight);
      Assert.True(Assert.Single(Find<CheckBox>(rows[1])).IsChecked); Assert.False(Assert.Single(Find<CheckBox>(rows[3])).IsChecked);
      Assert.Contains(Find<TextBlock>(rows[1]), text => text.Text == "English"); Assert.Equal(45, rows[1].ActualHeight);
      Assert.Equal("English", AutomationProperties.GetName(rows[1])); Assert.Equal("Checked", AutomationProperties.GetItemStatus(rows[1]));
      Assert.Equal("Expanded", AutomationProperties.GetItemStatus(rows[0]));
   }

   [WpfFact]
   public void ItemTemplateReplacesTheTextAndGetsTheItem() {
      var control = Control(c => c.ItemTemplate = (DataTemplate)XamlReader.Parse(
         """<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Country}"/></DataTemplate>"""));
      var rows = Rows(control);
      Assert.Equal("France", Assert.Single(Find<TextBlock>(rows[1])).Text); Assert.Empty(Find<CheckBox>(rows[1]));
   }

   [WpfFact]
   public void AutomationDescribesTheControlAsAComboBox() {
      var control = Control(c => c.SelectedItem = French);
      var peer = UIElementAutomationPeer.CreatePeerForElement(control);
      Assert.Equal(AutomationControlType.ComboBox, peer.GetAutomationControlType());
      Assert.Equal("Français", Assert.IsAssignableFrom<IValueProvider>(peer.GetPattern(PatternInterface.Value)).Value);
      Assert.Equal(ExpandCollapseState.Collapsed, Assert.IsAssignableFrom<IExpandCollapseProvider>(peer.GetPattern(PatternInterface.ExpandCollapse)).ExpandCollapseState);
   }

   [WpfFact]
   public void SelectionChangedComesAfterTheProperties() {
      var control = Control(); var seen = new List<string?>();
      control.SelectionChanged += (sender, e) => { seen.Add(((MatrixDropDown)sender!).DisplayValue); Assert.Equal("en-US", e.NewValue); };
      control.SelectedIndex = 0; control.SelectedValue = "en-US";
      Assert.Equal(["English"], seen);
   }
}
