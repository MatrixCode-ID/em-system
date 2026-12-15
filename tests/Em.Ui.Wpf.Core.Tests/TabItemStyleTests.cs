using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Navigations;

namespace Em.Ui.Wpf.Core.Tests;

/// <summary>
/// The selected tab marks its caption with weight and accent. Both are inherited properties, so a template that sets
/// them on the TabItem hands them to the whole tab content; these tests keep them on the caption.
/// Layout runs without a window: nothing is shown, rendered or captured.
/// </summary>
public class TabItemStyleTests {
   private const string MaterialDesignUri = "pack://application:,,,/Em.Ui.Wpf.Core;component/Styles/MaterialDesign.xaml";
   private static readonly SolidColorBrush Accent = new(Colors.OrangeRed);
   private static readonly SolidColorBrush WindowForeground = new(Colors.DarkSlateGray);

   [WpfFact]
   public void MaterialTabKeepsWeightAndAccentOnTheCaption() =>
      AssertCaptionOnly((Style)LoadMaterialDesign()["materialTabItemStyle"]);

   [WpfFact]
   public void UserEditorTabKeepsWeightAndAccentOnTheCaption() {
      var app = (EmApp)RuntimeHelpers.GetUninitializedObject(typeof(EmApp));
      AssertCaptionOnly(Find<TabControl>(new UserEditor(app))!.ItemContainerStyle);
   }

   [WpfFact]
   public void ExceptionDetailTabKeepsWeightAndAccentOnTheCaption() {
      var dialog = new DisplayExceptionData(new InvalidOperationException("Sample"));
      try {
         AssertCaptionOnly(Find<TabControl>(dialog)!.ItemContainerStyle);
      }
      finally {
         dialog.Close();
      }
   }

   // A header built from elements inherits from the TabItem, so its text needs the shared header style.
   [WpfFact]
   public void ElementHeaderTextFollowsTheSelection() {
      var resources = LoadMaterialDesign();
      var headerStyle = (Style)resources["tabHeaderTextStyle"];
      var firstCaption = new TextBlock { Text = "First", Style = headerStyle };
      var secondCaption = new TextBlock { Text = "Second", Style = headerStyle };
      var content = new TextBlock { Text = "Content" };
      var tabs = NewTabs((Style)resources["materialTabItemStyle"],
         new TabItem { Header = Panel(firstCaption), Content = content },
         new TabItem { Header = Panel(secondCaption), Content = new TextBlock() });

      Assert.Equal(FontWeights.SemiBold, firstCaption.FontWeight);
      Assert.Equal(FontWeights.Normal, secondCaption.FontWeight);
      Assert.Equal(FontWeights.Normal, content.FontWeight);

      tabs.SelectedIndex = 1;
      Settle(tabs);
      Assert.Equal(FontWeights.Normal, firstCaption.FontWeight);
      Assert.Equal(FontWeights.SemiBold, secondCaption.FontWeight);
   }

   [WpfFact]
   public void UserManagerElementHeadersUseTheHeaderStyle() {
      var app = (EmApp)RuntimeHelpers.GetUninitializedObject(typeof(EmApp));
      var tabs = Find<TabControl>(new UserManager(app))!;
      foreach (var caption in new[] { "Users", "Robots", "Sessions" }) {
         var text = tabs.Items.OfType<TabItem>().Select(tab => tab.Header).OfType<Panel>()
            .SelectMany(panel => panel.Children.OfType<TextBlock>()).Single(block => block.Text == caption);
         var trigger = Assert.IsType<DataTrigger>(Assert.Single(text.Style.Triggers));
         Assert.Equal(FontWeights.SemiBold, Assert.IsType<Setter>(Assert.Single(trigger.Setters)).Value);
      }
   }

   private static void AssertCaptionOnly(Style style) {
      Assert.NotNull(style);
      var content = new TextBlock { Text = "Content" };
      var tabs = NewTabs(style, new TabItem { Header = "First", Content = content }, new TabItem { Header = "Second", Content = new TextBlock() });
      var selected = (TabItem)tabs.Items[0];
      var other = (TabItem)tabs.Items[1];

      Assert.True(selected.IsSelected);
      Assert.Equal(FontWeights.SemiBold, CaptionWeight(selected));
      Assert.Equal(Accent.Color, CaptionColor(selected));
      Assert.Equal(FontWeights.Normal, CaptionWeight(other));
      Assert.Equal(WindowForeground.Color, CaptionColor(other));

      Assert.Equal(FontWeights.Normal, selected.FontWeight);
      Assert.Equal(FontWeights.Normal, content.FontWeight);
      Assert.Equal(WindowForeground.Color, ((SolidColorBrush)content.Foreground).Color);
   }

   private static TabControl NewTabs(Style itemStyle, params TabItem[] items) {
      var tabs = new TabControl { ItemContainerStyle = itemStyle };
      tabs.Resources["themeAccentBrush"] = Accent;
      tabs.Resources["themeWindowForegroundBrush"] = WindowForeground;
      foreach (var item in items) tabs.Items.Add(item);
      tabs.SelectedIndex = 0;
      Settle(tabs);
      return tabs;
   }

   private static void Settle(FrameworkElement element) {
      element.Measure(new Size(600, 400));
      element.Arrange(new Rect(0, 0, 600, 400));
      element.UpdateLayout();
      // Bindings to an ancestor resolve on the dispatcher, after the tree is complete.
      element.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
   }

   private static StackPanel Panel(UIElement child) => new() { Children = { child } };

   private static FontWeight CaptionWeight(TabItem tab) => TextElement.GetFontWeight(StateLayer(tab));

   private static Color CaptionColor(TabItem tab) => ((SolidColorBrush)TextElement.GetForeground(StateLayer(tab))).Color;

   private static Border StateLayer(TabItem tab) {
      tab.ApplyTemplate();
      return Assert.IsType<Border>(tab.Template.FindName("stateLayer", tab));
   }

   private static T? Find<T>(DependencyObject root) where T : DependencyObject {
      foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) {
         if (child is T match) return match;
         if (Find<T>(child) is { } found) return found;
      }
      return null;
   }

   private static ResourceDictionary LoadMaterialDesign() {
      // Registers the pack:// handler that ResourceDictionary.Source reads through.
      RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
      return new ResourceDictionary { Source = new Uri(MaterialDesignUri, UriKind.Absolute) };
   }
}
