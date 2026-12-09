using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Em.Api.Core.Models;
using Em.Ui.Core.Images;
using Em.Ui.Wpf.Controls;
using Em.Ui.Wpf.Navigations;

namespace Em.Ui.Wpf.Core.Tests;

/// <summary>Answers the calls of <see cref="IImageStorageServices"/> a test registered and records every call.</summary>
public class ImageServiceStub : DispatchProxy
{
   public Dictionary<string, Func<object?[], object?>> Handlers { get; } = new(StringComparer.Ordinal);
   public List<(string Name, object?[] Args)> Calls { get; } = [];

   protected override object? Invoke(MethodInfo? method, object?[]? args) {
      var name = method!.Name;
      Calls.Add((name, args ?? []));
      if (Handlers.TryGetValue(name, out var handler)) return handler(args ?? []);
      if (method.ReturnType == typeof(Task)) return Task.CompletedTask;
      throw new NotSupportedException($"The test did not register an answer for {name}.");
   }

   public static (IImageStorageServices Service, ImageServiceStub Stub) Create() {
      var service = Create<IImageStorageServices, ImageServiceStub>();
      return (service, (ImageServiceStub)(object)service);
   }
}

/// <summary>A client with switchable capabilities that records what the screens ask of it.</summary>
public sealed class FakeImageClient : IImageClient
{
   public ImageInfo Image { get; set; } = ImageStorageTests.Image();
   public byte[] Content { get; set; } = [1, 2, 3];
   public List<ImageSave> Saves { get; } = [];
   public List<ImageVariantSave> VariantSaves { get; } = [];
   public List<string> Deleted { get; } = [];
   public HashSet<int> Threads { get; } = [];

   public string? Owner { get; set; }
   public bool CanUpload { get; set; }
   public bool CanEdit { get; set; }
   public bool CanEditVariants { get; set; }
   public bool CanEditLinks { get; set; }
   public bool CanDelete { get; set; }

   private void Note() { lock (Threads) Threads.Add(Environment.CurrentManagedThreadId); }

   public Task<ImageTree> TreeAsync(CancellationToken ct = default) =>
      Task.FromResult(new ImageTree(1, 0, [new ImageOwnerNode("Sample App", 1, 1, [new ImageFolderInfo("f1", "Sample App", null, "Paintings", 1, 0)])]));
   public Task<ImagePage> ListAsync(ImageListQuery query, CancellationToken ct = default) => Task.FromResult(new ImagePage([], 0, 1, 50));
   public Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default) { Note(); return Task.FromResult(Image); }
   public Task<ImageTagInfo[]> TagsAsync(CancellationToken ct = default) => Task.FromResult<ImageTagInfo[]>([]);
   public Task<string[]> ProfileNamesAsync(CancellationToken ct = default) => Task.FromResult<string[]>([]);
   public Task<string[]> LinkFoldersAsync(CancellationToken ct = default) => Task.FromResult<string[]>([]);
   public Task<Stream> DownloadAsync(string imageId, string? variant, bool asPng, CancellationToken ct = default) { Note(); return Task.FromResult<Stream>(new MemoryStream(Content)); }
   public Task<Stream> ThumbnailAsync(string imageId, CancellationToken ct = default) { Note(); return Task.FromResult<Stream>(new MemoryStream(Content)); }
   public Task<ImageInfo> UploadAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default) => Task.FromResult(Image);
   public Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default) {
      Saves.Add(request);
      Image = Image with { Name = request.Name, Alt = request.Alt, Tags = request.Tags ?? [], FocusX = request.FocusX, FocusY = request.FocusY };
      return Task.FromResult(Image);
   }
   public Task DeleteAsync(string[] imageIds, CancellationToken ct = default) { Deleted.AddRange(imageIds); return Task.CompletedTask; }
   public Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default) {
      VariantSaves.Add(request);
      var saved = ImageStorageTests.Variant(request.Name, ImageVariantState.Pending, null) with { Id = request.Id ?? "v-new", Spec = request.Spec };
      Image = Image with { Variants = [.. Image.Variants.Where(v => v.Id != saved.Id), saved] };
      return Task.FromResult(saved);
   }
   public Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default) => Task.FromResult(Image.Variants.Single(v => v.Id == variantId));
   public Task DeleteVariantAsync(string variantId, CancellationToken ct = default) => Task.CompletedTask;
   public Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default) => throw new NotSupportedException();
   public Task RemoveLinkAsync(string linkId, CancellationToken ct = default) => Task.CompletedTask;
}

public class ImageStorageTests
{
   internal static ImageVariantInfo Variant(string name, ImageVariantState state, int? version, ImageVariantSource source = ImageVariantSource.Manual) =>
      new("v-" + name, "img", name, state, source, new ImageVariantSpec { Width = 100 }, null, 0, version is null ? null : "image/png", 10, 10, 100, version, null,
         DateTime.UtcNow);

   internal static ImageInfo Image(params ImageVariantInfo[] variants) =>
      new("img", "Sunset", ImageState.Active, "Sample App", null, null, null, "artwork", "Evening", 0.5, 0.5, "sunset.png", "image/png", ImageFormat.Png, 200, 100,
         1000, 1, null, ["sky"], variants, null, DateTime.UtcNow, DateTime.UtcNow);

   private static ImageListItem Row(string id, int links = 0) =>
      new(id, id + ".tif", "Sample App", null, null, null, null, ImageFormat.Tiff, "image/tiff", 200, 100, 1000, 1, ImageState.Active, 2, 0, 0, links, null,
         DateTime.UtcNow, DateTime.UtcNow);

   private static byte[] Png() {
      var bitmap = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgr24, null, new byte[4 * 4 * 3], 12);
      var encoder = new PngBitmapEncoder();
      encoder.Frames.Add(BitmapFrame.Create(bitmap));
      using var stream = new MemoryStream();
      encoder.Save(stream);
      return stream.ToArray();
   }

   private static void PumpUntil(Func<bool> done, int milliseconds = 10000) {
      var frame = new DispatcherFrame();
      var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
      var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
      timer.Tick += (_, _) => { if (done() || DateTime.UtcNow > until) frame.Continue = false; };
      timer.Start();
      Dispatcher.PushFrame(frame);
      timer.Stop();
   }

   #region XAML

   // Loads XAML resources only: no window, layout render, screenshot or live application.
   [WpfFact]
   public void ManagerEditorAndSpecEditorXamlLoadWithoutRendering() {
      var app = (EmApp)RuntimeHelpers.GetUninitializedObject(typeof(EmApp));
      var manager = new ImageStorageManager(app);
      Assert.IsType<System.Windows.Controls.TreeView>(manager.FindName("imageTree"));
      Assert.IsType<System.Windows.Controls.ListBox>(manager.FindName("imageList"));
      Assert.IsType<System.Windows.Controls.ListBox>(manager.FindName("linkList"));
      Assert.True(manager.Vm.IsImagesTab);
      Assert.Equal(["Images", "Public links", "Profiles", "Settings"], manager.Vm.Tabs.Select(t => t.Title));

      var editor = new ImageEditor(app);
      Assert.NotNull(editor.FindName("previewHost"));
      Assert.NotNull(editor.FindName("cropFrame"));
      Assert.False(editor.Vm.IsLoaded);

      Assert.NotNull(new ImageVariantSpecEditor { DataContext = new ImageVariantDraft() });
   }

   #endregion

   #region ImageView

   [WpfFact]
   public void ImageView_LoadsAwayFromTheUiThread_AndShowsTheBitmap() {
      ImageLoader.Clear();
      var client = new FakeImageClient { Content = Png() };
      var ui = Environment.CurrentManagedThreadId;
      var view = new ImageView { Client = client, ImageId = "img" };
      view.Reload();
      PumpUntil(() => view.State is ImageLoadState.Ready or ImageLoadState.Failed);
      Assert.Equal(ImageLoadState.Ready, view.State);
      Assert.NotEmpty(client.Threads);
      Assert.DoesNotContain(ui, client.Threads);
   }

   [WpfFact]
   public void ImageView_ShowsPendingAndFailedStates_WithoutThrowing() {
      ImageLoader.Clear();
      var client = new FakeImageClient { Image = Image(Variant("web", ImageVariantState.Pending, null)) };
      var view = new ImageView { Client = client, ImageId = "img", Variant = "web" };
      view.Reload();
      PumpUntil(() => view.State != ImageLoadState.Empty);
      Assert.Equal(ImageLoadState.Pending, view.State);

      view.Variant = "missing";
      view.Reload();
      PumpUntil(() => view.State == ImageLoadState.Failed);
      Assert.Equal(ImageLoadState.Failed, view.State);

      // Bytes that are not a picture end as a failure, not as an exception on the UI thread.
      client.Image = Image();
      client.Content = [1, 2, 3];
      view.Variant = null;
      view.Reload();
      PumpUntil(() => view.State == ImageLoadState.Failed && client.Threads.Count > 0);
      Assert.Equal(ImageLoadState.Failed, view.State);

      view.ImageId = null;
      view.Reload();
      PumpUntil(() => view.State == ImageLoadState.Empty);
      Assert.Equal(ImageLoadState.Empty, view.State);
   }

   [Fact]
   public void ImageView_KnowsWhatWpfDecodes() {
      Assert.True(ImageView.CanDecode("image/jpeg"));
      Assert.True(ImageView.CanDecode("image/png"));
      Assert.False(ImageView.CanDecode("image/webp"));
      Assert.False(ImageView.CanDecode("image/tiff"));
      Assert.False(ImageView.CanDecode("image/svg+xml"));
   }

   #endregion

   #region Editor

   [Fact]
   public async Task Editor_HidesActionsTheClientDoesNotOffer() {
      var limited = new FakeImageClient { Image = Image(Variant("web", ImageVariantState.Ready, 1)) };
      var vm = new ImageEditorVm();
      await vm.LoadAsync(limited, "img");
      Assert.True(vm.IsLoaded);
      Assert.Equal(("Sunset", "Evening", "sky"), (vm.Name, vm.Alt, vm.TagsText));
      Assert.Single(vm.Variants);
      Assert.False(vm.CanEdit);
      Assert.False(vm.CanEditVariants);
      Assert.False(vm.CanEditLinks);
      Assert.False(vm.CanDelete);
      Assert.False(vm.CanEditNow);

      var full = new FakeImageClient { CanEdit = true, CanEditVariants = true, CanEditLinks = true, CanDelete = true };
      var admin = new ImageEditorVm();
      await admin.LoadAsync(full, "img");
      Assert.True(admin.CanEdit && admin.CanEditVariants && admin.CanEditLinks && admin.CanDelete && admin.CanEditNow);

      // A deleted image is read only whatever the client offers.
      full.Image = Image() with { State = ImageState.Deleted };
      await admin.ReloadAsync();
      Assert.True(admin.IsDeleted);
      Assert.False(admin.CanEdit || admin.CanEditVariants || admin.CanEditLinks || admin.CanDelete);
   }

   [Fact]
   public async Task Editor_SavesNameAltTagsAndFocus() {
      var client = new FakeImageClient { CanEdit = true };
      var vm = new ImageEditorVm();
      await vm.LoadAsync(client, "img");
      Assert.False(vm.IsDirty);
      vm.Name = "  Sunset over the field ";
      vm.TagsText = "sky, field ,";
      vm.SetFocus(0.25, 0.75);
      Assert.True(vm.IsDirty);
      await vm.SaveCommand();
      var saved = Assert.Single(client.Saves);
      Assert.Equal(("img", "Sunset over the field", "Sample App"), (saved.Id, saved.Name, saved.Owner));
      Assert.Equal(["sky", "field"], saved.Tags);
      Assert.Equal((0.25, 0.75), (saved.FocusX, saved.FocusY));
      Assert.False(vm.IsDirty);
      Assert.Equal("Sunset over the field", vm.Name);
   }

   [Fact]
   public async Task Editor_AddsAVariant_AndAsksBeforeEditingOneOfAProfile() {
      var client = new FakeImageClient { CanEditVariants = true, Image = Image(Variant("web", ImageVariantState.Ready, 1, ImageVariantSource.Profile)) };
      var vm = new ImageEditorVm();
      await vm.LoadAsync(client, "img");

      vm.AddVariantCommand();
      Assert.True(vm.IsVariantEditorOpen);
      Assert.False(vm.CanBrowse);
      vm.Draft.Name = "Bad Name";
      await vm.SaveVariantCommand();
      Assert.True(vm.IsVariantEditorOpen);
      Assert.Empty(client.VariantSaves);
      Assert.NotEmpty(vm.Status);

      vm.Draft.Name = "thumb";
      vm.Draft.Width = 64;
      await vm.SaveVariantCommand();
      Assert.False(vm.IsVariantEditorOpen);
      var added = Assert.Single(client.VariantSaves);
      Assert.Equal((null, "img", "thumb", 64), (added.Id, added.ImageId, added.Name, added.Spec.Width));
      Assert.Equal("thumb", vm.SelectedVariant?.Name);

      var asked = 0;
      vm.SelectedVariant = vm.Variants.Single(v => v.Name == "web");
      vm.Confirm = (_, _) => { asked++; return false; };
      vm.EditVariantCommand();
      Assert.Equal((1, false), (asked, vm.IsVariantEditorOpen));
      vm.Confirm = (_, _) => true;
      vm.EditVariantCommand();
      Assert.True(vm.IsVariantEditorOpen);
      Assert.False(vm.Draft.CanRename);
      await vm.SaveVariantCommand();
      Assert.Equal("v-web", client.VariantSaves[^1].Id);
   }

   #endregion

   #region Manager

   [Fact]
   public async Task Manager_LoadsTreeAndImages_AndSwitchesToTheDeletedView() {
      var (service, stub) = ImageServiceStub.Create();
      stub.Handlers["GetMeta_ImageTree"] = _ => Task.FromResult(new ImageTree(2, 1,
         [new ImageOwnerNode("Sample App", 2, 1, [new ImageFolderInfo("f1", "Sample App", null, "Paintings", 1, 1)])]));
      stub.Handlers["GetMeta_ImageTags"] = _ => Task.FromResult<ImageTagInfo[]>([new ImageTagInfo("sky", 2)]);
      stub.Handlers["GetMeta_Images"] = args => Task.FromResult(new ImagePage((bool)args[3]! ? [Row("gone")] : [Row("a", 2), Row("b")], (bool)args[3]! ? 1 : 2, 1, 50));
      var vm = new ImageStorageManagerVm(service);
      await vm.LoadAsync();

      Assert.Equal([ImageTreeNodeKind.All, ImageTreeNodeKind.Owner, ImageTreeNodeKind.Deleted], vm.Nodes.Select(n => n.Kind));
      Assert.Equal([ImageTreeNodeKind.Unfiled, ImageTreeNodeKind.Folder], vm.Nodes[1].Children.Select(n => n.Kind));
      Assert.Equal(["(all tags)", "sky"], vm.TagChoices);
      Assert.Equal(["a", "b"], vm.Images.Select(i => i.Id));
      Assert.Equal(2, vm.Total);
      Assert.True(vm.IsActiveView);

      // Deleting asks first and names the public links that stop working.
      string? question = null;
      vm.SetSelection(vm.Images);
      vm.Confirm = (message, _) => { question = message; return false; };
      await vm.DeleteCommand();
      Assert.Contains("2 public link", question);
      Assert.DoesNotContain(stub.Calls, c => c.Name == "PostMeta_ImagesDelete");
      vm.Confirm = (_, _) => true;
      await vm.DeleteCommand();
      var request = (ImageBatchRequest)stub.Calls.Single(c => c.Name == "PostMeta_ImagesDelete").Args[0]!;
      Assert.Equal(["a", "b"], request.ImageIds);

      vm.SelectedNode = vm.Nodes[^1];
      await vm.RefreshCommand();
      Assert.True(vm.IsDeletedView);
      Assert.Equal(["gone"], vm.Images.Select(i => i.Id));
      var last = stub.Calls.Last(c => c.Name == "GetMeta_Images").Args;
      Assert.Equal((null, true), ((string?)last[0], (bool)last[3]!));
   }

   [Fact]
   public async Task Manager_WithoutTheService_SaysSoInsteadOfFailing() {
      var vm = new ImageStorageManagerVm();
      await vm.LoadAsync();
      Assert.Contains("not available", vm.Status);
      Assert.Empty(vm.Nodes);
   }

   #endregion
}
