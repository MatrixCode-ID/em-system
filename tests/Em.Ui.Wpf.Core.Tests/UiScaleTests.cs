using System.Windows;
using System.Windows.Media;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Windows;
using Microsoft.Win32;

namespace Em.Ui.Wpf.Core.Tests;

public class UiScaleTests
{
   private static UiScaleService Create(TestRegistry? registry = null, Action<Exception>? onError = null) =>
      new(new UiScaleOptions().ValidateSteps(), registry is null ? null : registry.Open, onError);

   [Fact]
   public void DefaultStepsAreSortedAndContainHundred() {
      var steps = new UiScaleOptions().ValidateSteps();
      Assert.Equal([70, 80, 90, 100, 110, 120, 130, 150], steps);
      Assert.Equal([50, 100, 125], new UiScaleOptions { Steps = [125, 50, 100] }.ValidateSteps());
   }

   [Theory]
   [InlineData(new[] { 80, 90 })]
   [InlineData(new[] { 40, 100 })]
   [InlineData(new[] { 100, 250 })]
   [InlineData(new[] { 90, 100, 90 })]
   [InlineData(new int[0])]
   public void InvalidStepsStopTheBuild(int[] steps) =>
      Assert.Throws<InvalidOperationException>(() => new UiScaleOptions { Steps = steps }.ValidateSteps());

   [Fact]
   public void BuilderKeepsTheLastConfiguration() {
      var builder = new EmAppBuilder();
      builder.UseUiScale(o => o.Steps = [90, 100]);
      builder.UseUiScale();
      Assert.Equal(UiScaleOptions.DefaultSteps, builder.UiScale!.ValidateSteps());
   }

   [WpfFact]
   public void StepsMoveWithinBoundsAndResetToHundred() {
      var scale = Create();
      Assert.Equal(100, scale.Percent);
      var changes = 0;
      scale.Changed += (_, _) => changes++;
      scale.StepUp(); Assert.Equal(110, scale.Percent);
      scale.StepUp(); scale.StepUp(); scale.StepUp(); Assert.Equal(150, scale.Percent);
      Assert.False(scale.CanStepUp);
      scale.StepUp(); Assert.Equal(150, scale.Percent);
      scale.Reset(); Assert.Equal(100, scale.Percent);
      for (var i = 0; i < 6; i++) scale.StepDown();
      Assert.Equal(70, scale.Percent);
      Assert.False(scale.CanStepDown);
      Assert.Equal(0.7, scale.Transform.ScaleX, 6);
      Assert.Equal(0.7, scale.Transform.ScaleY, 6);
      Assert.Equal(8, changes);
   }

   [WpfFact]
   public void SetPicksTheNearestStep() {
      var scale = Create();
      scale.Set(143); Assert.Equal(150, scale.Percent);
      scale.Set(104); Assert.Equal(100, scale.Percent);
      scale.Set(105); Assert.Equal(100, scale.Percent);
      scale.Set(10); Assert.Equal(70, scale.Percent);
      Assert.Equal(140, UiScaleService.Nearest([130, 140, 150], 145));
   }

   [WpfFact]
   public void ChoiceIsStoredUnderTheBaseKeyAndReadBack() {
      using var registry = new TestRegistry();
      var scale = Create(registry);
      scale.Load();
      Assert.Equal(100, scale.Percent);
      scale.Set(120);
      using (var root = registry.Open())
      using (var key = root.OpenSubKey(UiScaleService.RegistrySubKey)) {
         Assert.Equal(RegistryValueKind.DWord, key!.GetValueKind(UiScaleService.RegistryValueName));
         Assert.Equal(120, key.GetValue(UiScaleService.RegistryValueName));
      }
      var next = Create(registry);
      next.Load();
      Assert.Equal(120, next.Percent);
      Assert.Equal(1.2, next.Transform.ScaleX, 6);
   }

   [WpfTheory]
   [InlineData("abc", 100)]
   [InlineData(0, 100)]
   [InlineData(999, 100)]
   [InlineData(145, 150)]
   [InlineData(84, 80)]
   [InlineData("130", 130)]
   public void BrokenStoredValuesFallBack(object stored, int expected) {
      using var registry = new TestRegistry();
      using (var root = registry.Open())
      using (var key = root.CreateSubKey(UiScaleService.RegistrySubKey)) key.SetValue(UiScaleService.RegistryValueName, stored);
      var scale = Create(registry);
      scale.Load();
      Assert.Equal(expected, scale.Percent);
   }

   [WpfFact]
   public void FailedWriteIsReportedAndTheScaleStillApplies() {
      Exception? error = null;
      var scale = new UiScaleService(new UiScaleOptions().ValidateSteps(), () => throw new UnauthorizedAccessException("denied"), x => error = x);
      scale.Load();
      Assert.Equal(100, scale.Percent);
      error = null;
      scale.Set(130);
      Assert.Equal(130, scale.Percent);
      Assert.IsType<UnauthorizedAccessException>(error);
   }

   [WpfFact]
   public void SystemItemsGainTheScaleSlotLeftOfTheVersionOnlyWhenOn() {
      var off = new MainStatusBarVm();
      Assert.Null(off.Scale);
      Assert.Same(off.Version, off.SystemItems[0]);

      var scale = Create();
      var on = new MainStatusBarVm(scale);
      Assert.IsType<StatusScaleItem>(on.SystemItems[0]);
      Assert.Same(on.Version, on.SystemItems[1]);
      on.UseScale(scale);
      Assert.Equal(off.SystemItems.Count + 1, on.SystemItems.Count);
   }

   [WpfFact]
   public void SlotFollowsTheScale() {
      var scale = Create();
      var slot = new StatusScaleItem(scale);
      var changed = new List<string?>();
      slot.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
      Assert.Equal("100%", slot.Text);
      Assert.Equal(8, slot.Options.Count);
      Assert.True(slot.Options.Single(o => o.Percent == 100).IsSelected);
      slot.SelectCommand.Execute(130);
      Assert.Equal("130%", slot.Text);
      Assert.Equal("UI scale 130%\nCtrl+= / Ctrl+- / Ctrl+0", slot.ToolTip);
      Assert.Equal([130], slot.Options.Where(o => o.IsSelected).Select(o => o.Percent));
      Assert.Contains(nameof(StatusScaleItem.Text), changed);
      slot.Options[0].SelectCommand.Execute(slot.Options[0].Percent);
      Assert.Equal(70, scale.Percent);
   }

   [WpfFact]
   public void LayoutTransformGoesOnTheWindowRootOnce() {
      var scale = Create();
      var window = new Window { Content = new System.Windows.Controls.TextBlock { Text = "x" }, SizeToContent = SizeToContent.WidthAndHeight };
      Assert.True(scale.Attach(window));
      var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
      Assert.Same(scale.Transform, root.LayoutTransform);
      Assert.True(scale.Attach(window));
      scale.Set(150);
      Assert.Equal(1.5, ((ScaleTransform)root.LayoutTransform).ScaleX, 6);
      Assert.Equal(TextFormattingMode.Ideal, TextOptions.GetTextFormattingMode(root));
      // A window that sizes to its content keeps no size of its own.
      Assert.True(double.IsNaN(window.Width));
   }

   [WpfFact]
   public void FixedSizeDialogFollowsTheScaleAndOptOutDoesNot() {
      var scale = Create();
      var dialog = new Window { Width = 400, Height = 300, MinWidth = 200, MinHeight = 100 };
      var fixedByHost = new Window { Width = 400, Height = 300 };
      UiScaleService.SetScalesWindowSize(fixedByHost, false);
      scale.Attach(dialog);
      scale.Attach(fixedByHost);

      scale.Set(120);
      Assert.Equal(480, dialog.Width, 3);
      Assert.Equal(360, dialog.Height, 3);
      Assert.Equal(240, dialog.MinWidth, 3);
      Assert.Equal(120, dialog.MinHeight, 3);
      Assert.Equal(400, fixedByHost.Width);

      scale.Set(100);
      Assert.Equal(400, dialog.Width, 3);
      Assert.Equal(300, dialog.Height, 3);
      Assert.Equal(200, dialog.MinWidth, 3);
   }

   [WpfFact]
   public void WindowOpenedAtAScaleStartsScaled() {
      var scale = Create();
      scale.Set(80);
      var dialog = new Window { Width = 500, Height = 250 };
      scale.Attach(dialog);
      Assert.Equal(400, dialog.Width, 3);
      Assert.Equal(200, dialog.Height, 3);
   }

   [WpfFact]
   public void ChromeCaptionHeightFollowsTheScale() {
      var scale = Create();
      var window = new Window();
      System.Windows.Shell.WindowChrome.SetWindowChrome(window, new System.Windows.Shell.WindowChrome { CaptionHeight = 40 });
      scale.Set(150);
      scale.Attach(window);
      Assert.Equal(60, System.Windows.Shell.WindowChrome.GetWindowChrome(window).CaptionHeight, 3);
      scale.Set(70);
      Assert.Equal(28, System.Windows.Shell.WindowChrome.GetWindowChrome(window).CaptionHeight, 3);
   }

   internal sealed class TestRegistry : IDisposable
   {
      private readonly string _path = @"Software\Em.Tests\UiScale\" + Guid.NewGuid().ToString("N");
      public RegistryKey Open() => Registry.CurrentUser.CreateSubKey(_path);
      public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);
   }
}
