using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Em.Controls.Grid.Menus;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

public sealed class GridMenuIconTests
{
    [Fact]
    public Task Image_sources_use_the_same_icon_slot_for_commands_and_submenus() => SheetToolbarTests.OnSta(() =>
    {
        var bitmap = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null);
        var frame = BitmapFrame.Create(bitmap);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(frame);
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        var bitmapImage = new BitmapImage();
        bitmapImage.BeginInit();
        bitmapImage.StreamSource = stream;
        bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
        bitmapImage.EndInit();

        var drawing = Drawing(Brushes.Blue);
        var target = new RenderTargetBitmap(2, 2, 96, 96, PixelFormats.Pbgra32);
        var cropped = new CroppedBitmap(bitmap, new Int32Rect(0, 0, 1, 1));
        ImageSource[] sources = [bitmapImage, drawing, target, frame, bitmap, cropped];
        var submenu = new GridMenuSubmenu { Label = "More", IconSource = drawing, Icon = "Edit" };
        foreach (var source in sources)
            submenu.Items.Add(new GridCommandItem { Label = source.GetType().Name, IconSource = source });

        var (menu, _) = AttachMenu(submenu);
        Open(menu);
        var renderedSubmenu = Assert.Single(menu.Items.Cast<MenuItem>());
        AssertImage(renderedSubmenu, drawing);
        Assert.Equal(sources.Length, renderedSubmenu.Items.Count);
        for (int i = 0; i < sources.Length; i++)
        {
            var item = Assert.IsType<MenuItem>(renderedSubmenu.Items[i]);
            Assert.False(item.IsEnabled);
            item.ApplyTemplate();
            Assert.Equal(0.38, item.Opacity);
            AssertImage(item, sources[i]);
        }
    });

    [Fact]
    public Task Factory_runs_once_per_opening_with_the_current_menu_brush() => SheetToolbarTests.OnSta(() =>
    {
        var suppliedBrushes = new List<Brush>();
        var submenuBrushes = new List<Brush>();
        var source = Drawing(Brushes.Blue);
        var item = new GridCommandItem
        {
            Id = "open",
            Label = "Open",
            Icon = "Edit",
            IconSource = source,
            IconFactory = brush => { suppliedBrushes.Add(brush); return Drawing(brush); },
            IsChecked = true
        };
        var submenu = new GridMenuSubmenu
        {
            Label = "More",
            IconSource = source,
            IconFactory = brush => { submenuBrushes.Add(brush); return Drawing(brush); },
            Items = { new MenuCommand("copy", "Copy") }
        };
        var (menu, owner) = AttachMenu(item, submenu);
        const string iconBrushKey = "MatrixGrid.Brush.OnSurfaceVariant";
        Color? previousColor = null;
        foreach (var mode in new[] { GridThemeMode.Light, GridThemeMode.Dark })
        {
            GridTheme.SetMode(owner, mode);
            int priorCalls = suppliedBrushes.Count;
            Open(menu);

            var brush = Assert.IsAssignableFrom<Brush>(menu.FindResource(iconBrushKey));
            Assert.Equal(priorCalls + 1, suppliedBrushes.Count);
            Assert.Equal(priorCalls + 1, submenuBrushes.Count);
            Assert.Same(brush, suppliedBrushes[^1]);
            Assert.Same(brush, submenuBrushes[^1]);
            var color = Assert.IsType<SolidColorBrush>(brush).Color;
            Assert.NotEqual(previousColor, color);

            var commandItem = Assert.IsType<MenuItem>(menu.Items[0]);
            var commandIcon = Assert.IsType<DrawingImage>(Assert.IsType<Image>(Icon(commandItem)).Source);
            var submenuIcon = Assert.IsType<DrawingImage>(Assert.IsType<Image>(Icon(Assert.IsType<MenuItem>(menu.Items[1]))).Source);
            Assert.Same(brush, Assert.IsType<GeometryDrawing>(commandIcon.Drawing).Brush);
            Assert.Same(brush, Assert.IsType<GeometryDrawing>(submenuIcon.Drawing).Brush);
            Assert.IsType<Viewbox>(Assert.IsType<DockPanel>(commandItem.Tag).Children[1]);
            previousColor = color;
        }
    });

    [Fact]
    public Task Missing_or_throwing_factories_fall_back_to_the_fixed_image_then_the_builtin_icon() =>
        SheetToolbarTests.OnSta(() =>
        {
            var source = Drawing(Brushes.Blue);
            var (menu, owner) = AttachMenu(
                new GridCommandItem { Id = "copy", Label = "Copy", Icon = "Copy", IconSource = source, IconFactory = _ => null },
                new GridCommandItem { Label = "Retry", Icon = "Edit", IconSource = source, IconFactory = _ => throw new InvalidOperationException() },
                new GridCommandItem { Label = "Remove", Icon = "Trash", IconFactory = _ => throw new InvalidOperationException() },
                new GridCommandItem { Label = "Details" },
                new GridCommandItem { Label = "Selected", IsChecked = true });
            owner.MenuOpening += (_, args) => args.Items = [.. args.Items.Select(entry =>
                entry is MenuCommand { CommandId: "copy" } command ? command with { Label = "Copy now" } : entry)];
            Open(menu);

            var items = menu.Items.Cast<MenuItem>().ToArray();
            Assert.Equal("Copy now", items[0].Header);
            AssertImage(items[0], source);
            AssertImage(items[1], source);
            Assert.IsType<Viewbox>(Icon(items[2]));
            Assert.Null(Icon(items[3]));
            Assert.IsType<Viewbox>(Icon(items[4]));

            owner.MenuDefinitions[0].Items[0] = new GridCommandItem { Id = "copy", Label = "Copy", Icon = "Copy" };
            Open(menu);
            Assert.IsType<Viewbox>(Icon(Assert.IsType<MenuItem>(menu.Items[0])));
        });

    [Fact]
    public Task Xaml_accepts_a_drawing_image_resource() => SheetToolbarTests.OnSta(() =>
    {
        var itemType = typeof(GridCommandItem);
        var container = Assert.IsType<ContentControl>(XamlReader.Parse($$"""
            <ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:grid="clr-namespace:{{itemType.Namespace}};assembly={{itemType.Assembly.GetName().Name}}">
              <ContentControl.Resources>
                <DrawingImage x:Key="MenuIcon" />
              </ContentControl.Resources>
              <grid:GridCommandItem Label="Copy" IconSource="{StaticResource MenuIcon}" />
            </ContentControl>
            """));
        var item = Assert.IsType<GridCommandItem>(container.Content);
        Assert.Same(container.Resources["MenuIcon"], Assert.IsType<DrawingImage>(item.IconSource));
    });

    private static (ContextMenu Menu, MatrixGrid Owner) AttachMenu(params MenuEntry[] entries)
    {
        var owner = new MatrixGrid();
        var definition = new GridMenuDefinition { Region = MenuRegion.RowCell };
        foreach (var entry in entries)
            definition.Items.Add(entry);
        owner.MenuDefinitions.Add(definition);
        owner.AttachGridMenu(owner, () => new MenuHit(MenuRegion.RowCell));
        return (owner.ContextMenu, owner);
    }

    private static void Open(ContextMenu menu) => menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));

    private static DrawingImage Drawing(Brush brush) => new(new GeometryDrawing(brush, null,
        new RectangleGeometry(new Rect(0, 0, 2, 2))));

    private static UIElement? Icon(MenuItem item) =>
        Assert.IsType<Border>(Assert.IsType<DockPanel>(item.Tag).Children[0]).Child;

    private static void AssertImage(MenuItem item, ImageSource source)
    {
        var image = Assert.IsType<Image>(Icon(item));
        Assert.Same(source, image.Source);
        Assert.Equal(20, image.Width);
        Assert.Equal(20, image.Height);
        Assert.Equal(Stretch.Uniform, image.Stretch);
        Assert.Equal(BitmapScalingMode.HighQuality, RenderOptions.GetBitmapScalingMode(image));
    }
}
