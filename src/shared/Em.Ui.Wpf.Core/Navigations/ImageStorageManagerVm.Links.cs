using System.Collections.ObjectModel;
using Em.Api.Core.Models;

namespace Em.Ui.Wpf.Navigations;

// Public links and profiles of Image Storage Manager.
public sealed partial class ImageStorageManagerVm
{
   private void RegisterLinkCommands() {
      RegisterCommand(nameof(LinkSearchCommand), LinkSearchCommand, () => CanBrowse);
      RegisterCommand(nameof(LinkPreviousPageCommand), LinkPreviousPageCommand, () => CanBrowse && LinkPage > 1);
      RegisterCommand(nameof(LinkNextPageCommand), LinkNextPageCommand, () => CanBrowse && LinkPage * PageSize < LinkTotal);
      RegisterCommand(nameof(EditLinkCommand), EditLinkCommand, () => CanBrowse && SelectedLinks.Count == 1);
      RegisterCommand(nameof(RemoveLinksCommand), RemoveLinksCommand, () => CanBrowse && SelectedLinks.Count > 0);
      RegisterCommand(nameof(CopyUrlCommand), CopyUrlCommand, () => CanBrowse && SelectedLinks.Count == 1);
      RegisterCommand(nameof(OpenInBrowserCommand), OpenInBrowserCommand, () => CanBrowse && SelectedLinks.Count == 1);
      RegisterCommand(nameof(OpenLinkImageCommand), OpenLinkImageCommand, () => CanBrowse && SelectedLinks.Count == 1);
      RegisterCommand(nameof(RenameLinkFolderCommand), RenameLinkFolderCommand, () => CanBrowse && SelectedLinkFolder is { IsAll: false, Path.Length: > 0 });
      RegisterCommand(nameof(MoveLinkFolderCommand), MoveLinkFolderCommand, () => CanBrowse && SelectedLinkFolder is { IsAll: false, Path.Length: > 0 });
      RegisterCommand(nameof(RemoveLinkFolderCommand), RemoveLinkFolderCommand, () => CanBrowse && SelectedLinkFolder is { IsAll: false, Path.Length: > 0 });
   }

   #region Public links

   /// <summary>Roots of the public folder tree.</summary>
   public ObservableCollection<ImageLinkFolderNode> LinkFolders { get; } = [];

   /// <summary>Selected public folder.</summary>
   public ImageLinkFolderNode? SelectedLinkFolder {
      get => Get<ImageLinkFolderNode>();
      set => Set(value, changed => {
         NotifyChanged(nameof(LinkListCaption));
         UpdateState();
         if (_loaded && IsNotBusy && value is not null) { LinkPage = 1; _ = RunAsync("Loading public links...", LoadLinksCoreAsync); }
      });
   }

   /// <summary>Links of the current page.</summary>
   public ObservableCollection<ImageLinkInfo> Links { get; } = [];

   /// <summary>Selected links.</summary>
   public List<ImageLinkInfo> SelectedLinks { get; private set; } = [];

   /// <summary>Text searched in paths and image names.</summary>
   public string LinkSearch { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Current page of links, from 1.</summary>
   public int LinkPage { get => Get(1); private set => Set(value); }

   /// <summary>Links that match the filter.</summary>
   public int LinkTotal { get => Get<int>(); private set => Set(value); }

   /// <summary>Position in the list of links.</summary>
   public string LinkPageCaption => LinkTotal == 0 ? "No public links" : $"{(LinkPage - 1) * PageSize + 1:N0}–{Math.Min(LinkPage * PageSize, LinkTotal):N0} of {LinkTotal:N0}";

   /// <summary>Heading of the list of links.</summary>
   public string LinkListCaption => SelectedLinkFolder is { IsAll: false } folder ? ("/" + folder.Path).ToUpperInvariant() : "ALL PUBLIC LINKS";

   /// <summary>Called by the view when the selection of the list of links changed.</summary>
   /// <param name="items">Selected rows.</param>
   public void SetLinkSelection(IEnumerable<ImageLinkInfo> items) {
      SelectedLinks = [.. items];
      UpdateState();
   }

   private static IEnumerable<ImageLinkFolderNode> Flatten(IEnumerable<ImageLinkFolderNode> nodes) {
      foreach (var node in nodes) {
         yield return node;
         foreach (var child in Flatten(node.Children)) yield return child;
      }
   }

   private async Task LoadLinkFoldersAsync() {
      var selected = SelectedLinkFolder;
      var expanded = Flatten(LinkFolders).Where(x => x.IsExpanded).Select(x => x.Path).ToHashSet();
      var folders = await _service!.GetMeta_ImageLinkFolders();
      var status = await _service.GetMeta_ImageStatus();
      LinkFolders.Clear();
      LinkFolders.Add(new ImageLinkFolderNode { IsAll = true, Caption = "All public links", Count = status.Links });
      var byPath = new Dictionary<string, ImageLinkFolderNode>(StringComparer.Ordinal);
      foreach (var folder in folders.OrderBy(x => x.Path, StringComparer.Ordinal)) {
         var node = new ImageLinkFolderNode { Path = folder.Path, Caption = folder.Name, Count = folder.TotalLinks, IsExpanded = expanded.Contains(folder.Path) };
         byPath[folder.Path] = node;
         if (folder.Parent.Length > 0 && byPath.TryGetValue(folder.Parent, out var parent)) parent.Children.Add(node);
         else LinkFolders.Add(node);
      }
      var target = (selected is { IsAll: false } ? byPath.GetValueOrDefault(selected.Path) : null) ?? LinkFolders[0];
      target.IsSelected = true;
      Set<ImageLinkFolderNode?>(target, null, nameof(SelectedLinkFolder));
      NotifyChanged(nameof(LinkListCaption));
   }

   private async Task LoadLinksCoreAsync() {
      var folder = SelectedLinkFolder;
      var search = string.IsNullOrWhiteSpace(LinkSearch) ? null : LinkSearch.Trim();
      var all = folder is null or { IsAll: true };
      var page = await _service!.GetMeta_ImageLinks(all ? null : folder!.Path, all, search, LinkPage, PageSize);
      if (page.Items.Length == 0 && page.Total > 0 && LinkPage > 1) {
         LinkPage = Math.Max(1, (page.Total + PageSize - 1) / PageSize);
         page = await _service.GetMeta_ImageLinks(all ? null : folder!.Path, all, search, LinkPage, PageSize);
      }
      Links.Clear();
      foreach (var link in page.Items) Links.Add(link);
      SelectedLinks = [];
      LinkTotal = page.Total;
      NotifyChanged(nameof(LinkPageCaption));
   }

   private async Task ReloadLinksAsync() {
      await LoadLinkFoldersAsync();
      await LoadLinksCoreAsync();
   }

   /// <summary>Searches links from the first page.</summary>
   public Task LinkSearchCommand() { LinkPage = 1; return RunAsync("Loading public links...", LoadLinksCoreAsync); }

   /// <summary>Shows the previous page of links.</summary>
   public Task LinkPreviousPageCommand() { LinkPage = Math.Max(1, LinkPage - 1); return RunAsync("Loading public links...", LoadLinksCoreAsync); }

   /// <summary>Shows the next page of links.</summary>
   public Task LinkNextPageCommand() { LinkPage++; return RunAsync("Loading public links...", LoadLinksCoreAsync); }

   /// <summary>Changes folder or file name of the selected link, or removes it.</summary>
   public async Task EditLinkCommand() {
      if (SelectedLinks is not [var link]) return;
      string[] folders = [.. Flatten(LinkFolders).Where(x => !x.IsAll).Select(x => x.Path)];
      var mime = link.Mime ?? "";
      if (EditLink?.Invoke(link.ImageName + " · " + link.VariantName, mime, link, link.FileName, folders) is not { } choice) return;
      await RunAsync("Saving public link...", async () => {
         if (choice.Remove) {
            await _service!.PostMeta_ImageLinksRemove(new ImageLinkRemoveRequest { LinkIds = [link.Id] });
            Status = "Public link removed.";
         }
         else {
            var saved = await _service!.PostGetMeta_ImageLinkSave(new ImageLinkSave { ImageId = link.ImageId, VariantId = link.VariantId, Folder = choice.Folder, FileName = choice.FileName });
            Status = "Public link: " + saved.Url;
         }
         var status = Status;
         await ReloadLinksAsync();
         Status = status;
      });
   }

   /// <summary>Removes the selected links; the images and variants stay.</summary>
   public async Task RemoveLinksCommand() {
      var links = SelectedLinks;
      if (links.Count == 0) return;
      if (Confirm?.Invoke($"Remove {links.Count:N0} public link(s)? The images and variants stay. The addresses answer 404 at once; a copy in a CDN lasts until its cache expires.",
             "Remove public links") != true) return;
      await RunAsync("Removing public links...", async () => {
         await _service!.PostMeta_ImageLinksRemove(new ImageLinkRemoveRequest { LinkIds = [.. links.Select(x => x.Id)] });
         await ReloadLinksAsync();
         Status = $"{links.Count:N0} public link(s) removed.";
      });
   }

   /// <summary>Copies the address of the selected link.</summary>
   public void CopyUrlCommand() {
      if (SelectedLinks is not [var link]) return;
      CopyText?.Invoke(link.Url);
      Status = "Copied " + link.Url;
   }

   /// <summary>Opens the address of the selected link in the browser.</summary>
   public void OpenInBrowserCommand() {
      if (SelectedLinks is [var link]) OpenUrl?.Invoke(link.Url);
   }

   /// <summary>Opens the image of the selected link in Image Editor.</summary>
   public Task OpenLinkImageCommand() => SelectedLinks is [var link] ? OpenImageAsync(link.ImageId, link.ImageName) : Task.CompletedTask;

   /// <summary>Renames the selected public folder; every address below it changes.</summary>
   public async Task RenameLinkFolderCommand() {
      if (SelectedLinkFolder is not { IsAll: false, Path.Length: > 0 } folder) return;
      var slash = folder.Path.LastIndexOf('/');
      var parent = slash < 0 ? "" : folder.Path[..slash];
      if (AskText?.Invoke("Rename public folder", "New name of the folder: 1 to 100 lowercase letters, digits, '-', '_' and '.'.", folder.Caption) is not { } name) return;
      name = ImageNames.NormalizeFolder(name);
      if (name.Length == 0 || name == folder.Caption) return;
      if (name.Contains('/')) { Status = "A folder name cannot contain '/'. Use Move folder to put it below another folder."; return; }
      await MoveLinkFolderAsync(folder, ImageNames.CombinePath(parent, name), "renamed");
   }

   /// <summary>Moves the selected public folder below another folder; every address below it changes.</summary>
   public async Task MoveLinkFolderCommand() {
      if (SelectedLinkFolder is not { IsAll: false, Path.Length: > 0 } folder) return;
      var slash = folder.Path.LastIndexOf('/');
      if (AskText?.Invoke("Move public folder", $"Folder that '{folder.Caption}' moves into, for example 'paintings'. Type '/' to move it to the top.", slash < 0 ? "/" : folder.Path[..slash]) is not { } parent) return;
      var target = ImageNames.CombinePath(ImageNames.NormalizeFolder(parent.Trim().Trim('/')), folder.Caption);
      if (target == folder.Path) return;
      await MoveLinkFolderAsync(folder, target, "moved");
   }

   private async Task MoveLinkFolderAsync(ImageLinkFolderNode folder, string target, string done) {
      if (ImageNames.ValidateFolder(target) is { } error) { Status = error; return; }
      if (Confirm?.Invoke($"Change /{folder.Path} to /{target}? The addresses of its {folder.Count:N0} link(s) change. The old addresses answer 404 at once; copies in a CDN last until their cache expires.",
             "Change public folder") != true) return;
      await RunAsync("Changing public folder...", async () => {
         var changed = await _service!.PostGetMeta_ImageLinkFolderMove(new ImageLinkFolderMove { From = folder.Path, To = target });
         Set<ImageLinkFolderNode?>(new ImageLinkFolderNode { Path = target }, null, nameof(SelectedLinkFolder));
         await ReloadLinksAsync();
         Status = $"Public folder {done}; {changed:N0} address(es) changed.";
      });
   }

   /// <summary>Removes every link in the selected public folder and below it.</summary>
   public async Task RemoveLinkFolderCommand() {
      if (SelectedLinkFolder is not { IsAll: false, Path.Length: > 0 } folder) return;
      if (Confirm?.Invoke($"Remove the {folder.Count:N0} public link(s) in /{folder.Path} and its folders? The images and variants stay. The addresses answer 404 at once; copies in a CDN last until their cache expires.",
             "Remove links in folder") != true) return;
      await RunAsync("Removing public links...", async () => {
         var removed = await _service!.PostGetMeta_ImageLinkFolderRemove(folder.Path);
         await ReloadLinksAsync();
         Status = $"{removed:N0} public link(s) removed.";
      });
   }

   #endregion

   #region Profiles

   private string? _editingProfileId;

   private void RegisterProfileCommands() {
      RegisterCommand(nameof(NewProfileCommand), NewProfileCommand, () => CanBrowse);
      RegisterCommand(nameof(EditProfileCommand), EditProfileCommand, () => CanBrowse && SelectedProfile is not null);
      RegisterCommand(nameof(DeleteProfileCommand), DeleteProfileCommand, () => CanBrowse && SelectedProfile is not null);
      RegisterCommand(nameof(AddProfileVariantCommand), AddProfileVariantCommand, () => IsNotBusy && IsProfileEditorOpen);
      RegisterCommand(nameof(RemoveProfileVariantCommand), RemoveProfileVariantCommand, () => IsNotBusy && IsProfileEditorOpen && SelectedProfileVariant is not null);
      RegisterCommand(nameof(SaveProfileCommand), SaveProfileCommand, () => IsNotBusy && IsProfileEditorOpen);
      RegisterCommand(nameof(CloseProfileEditorCommand), CloseProfileEditorCommand, () => IsNotBusy);
   }

   /// <summary>Profiles.</summary>
   public ObservableCollection<ImageProfileInfo> Profiles { get; } = [];

   /// <summary>Selected profile.</summary>
   public ImageProfileInfo? SelectedProfile { get => Get<ImageProfileInfo>(); set => Set(value, changed => UpdateState()); }

   /// <summary>Whether the profile editor is open.</summary>
   public bool IsProfileEditorOpen { get => Get<bool>(); private set => Set(value, changed => UpdateState()); }

   /// <summary>Title of the profile editor.</summary>
   public string ProfileEditorTitle => _editingProfileId is null ? "NEW PROFILE" : "PROFILE";

   /// <summary>Whether the profile in the editor can be renamed; a stored profile keeps its name.</summary>
   public bool CanRenameProfile => _editingProfileId is null;

   /// <summary>Name of the profile in the editor.</summary>
   public string ProfileName { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Note of the profile in the editor.</summary>
   public string ProfileNote { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Whether the profile in the editor can be chosen for new images.</summary>
   public bool ProfileIsActive { get => Get(true); set => Set(value); }

   /// <summary>Whether the profile in the editor is declared by a module.</summary>
   public bool ProfileIsDeclared { get => Get<bool>(); private set => Set(value); }

   /// <summary>Variants of the profile in the editor.</summary>
   public ObservableCollection<ImageVariantDraft> ProfileVariants { get; } = [];

   /// <summary>Variant of the profile whose fields are shown.</summary>
   public ImageVariantDraft? SelectedProfileVariant { get => Get<ImageVariantDraft>(); set => Set(value, changed => UpdateState()); }

   private async Task LoadProfilesCoreAsync() {
      var selected = SelectedProfile?.Id;
      var profiles = await _service!.GetMeta_ImageProfiles();
      Profiles.Clear();
      foreach (var profile in profiles) Profiles.Add(profile);
      SelectedProfile = Profiles.FirstOrDefault(x => x.Id == selected);
   }

   /// <summary>Opens the editor for a new profile.</summary>
   public void NewProfileCommand() => OpenProfileEditor(null);

   /// <summary>Opens the editor for the selected profile.</summary>
   public void EditProfileCommand() {
      if (SelectedProfile is { } profile) OpenProfileEditor(profile);
   }

   private void OpenProfileEditor(ImageProfileInfo? profile) {
      _editingProfileId = profile?.Id;
      ProfileName = profile?.Name ?? "";
      ProfileNote = profile?.Note ?? "";
      ProfileIsActive = profile?.IsActive ?? true;
      ProfileIsDeclared = profile?.IsDeclared ?? false;
      ProfileVariants.Clear();
      foreach (var variant in profile?.Variants ?? []) {
         var draft = new ImageVariantDraft();
         draft.Load(variant.Name, variant.Spec.Clone(), 0, 0, canRename: true);
         ProfileVariants.Add(draft);
      }
      SelectedProfileVariant = ProfileVariants.FirstOrDefault();
      NotifyChanged(nameof(ProfileEditorTitle));
      NotifyChanged(nameof(CanRenameProfile));
      IsProfileEditorOpen = true;
   }

   /// <summary>Adds a variant to the profile in the editor.</summary>
   public void AddProfileVariantCommand() {
      var draft = new ImageVariantDraft();
      var name = "variant";
      for (var i = 2; ProfileVariants.Any(x => x.Name == name); i++) name = "variant" + i;
      draft.Load(name, new ImageVariantSpec { Width = 1600 }, 0, 0, canRename: true);
      ProfileVariants.Add(draft);
      SelectedProfileVariant = draft;
   }

   /// <summary>Removes the shown variant from the profile in the editor.</summary>
   public void RemoveProfileVariantCommand() {
      if (SelectedProfileVariant is not { } draft) return;
      ProfileVariants.Remove(draft);
      SelectedProfileVariant = ProfileVariants.FirstOrDefault();
   }

   /// <summary>Closes the profile editor without saving.</summary>
   public void CloseProfileEditorCommand() => IsProfileEditorOpen = false;

   /// <summary>Saves the profile, after showing how many variants are generated or deleted.</summary>
   public async Task SaveProfileCommand() {
      var name = ProfileName.Trim();
      if (ImageNames.ValidateProfileName(name) is { } nameError) { Status = nameError; return; }
      var variants = new List<ImageProfileVariantInfo>();
      foreach (var draft in ProfileVariants) {
         var variantName = draft.Name.Trim();
         if (ImageNames.ValidateVariantName(variantName) is { } variantError) { Status = variantError; SelectedProfileVariant = draft; return; }
         if (variants.Any(x => x.Name == variantName)) { Status = $"The variant '{variantName}' is listed twice."; SelectedProfileVariant = draft; return; }
         var spec = draft.ToSpec();
         if (spec.Validate() is { } specError) { Status = $"Variant '{variantName}': {specError}"; SelectedProfileVariant = draft; return; }
         variants.Add(new ImageProfileVariantInfo(variantName, spec));
      }
      var request = new ImageProfileSave { Id = _editingProfileId, Name = name, Note = ProfileNote.Trim(), IsActive = ProfileIsActive, Variants = [.. variants] };
      ImageProfileImpact? impact = null;
      if (!await RunAsync("Checking the profile...", async () => impact = await _service!.PostGetMeta_ImageProfileImpact(request)) || impact is null) return;
      if (impact.VariantsToGenerate + impact.VariantsToDelete > 0 && Confirm?.Invoke(
             $"Profile '{name}' is used by {impact.Images:N0} image(s). Saving generates {impact.VariantsToGenerate:N0} variant(s) again and deletes {impact.VariantsToDelete:N0} variant(s)"
             + " whose name is no longer in the profile, together with their public links. Variants that were edited by hand are not touched. Save?", "Save profile") != true) return;
      if (await RunAsync("Saving profile...", async () => {
             var saved = await _service!.PostGetMeta_ImageProfileSave(request);
             await LoadProfilesCoreAsync();
             SelectedProfile = Profiles.FirstOrDefault(x => x.Id == saved.Profile.Id);
             Status = $"Profile '{saved.Profile.Name}' saved; {saved.Impact.VariantsToGenerate:N0} variant(s) queued, {saved.Impact.VariantsToDelete:N0} deleted.";
          })) IsProfileEditorOpen = false;
   }

   /// <summary>Deletes the selected profile; only a profile that no image uses can be deleted.</summary>
   public async Task DeleteProfileCommand() {
      if (SelectedProfile is not { } profile) return;
      var declared = profile.IsDeclared ? " A module declares this profile, so it is created again with its declared variants when the server restarts." : "";
      if (profile.ImageCount > 0) { Status = $"Profile '{profile.Name}' is used by {profile.ImageCount:N0} image(s) and cannot be deleted. Make it inactive instead."; return; }
      if (Confirm?.Invoke($"Delete profile '{profile.Name}'?{declared}", "Delete profile") != true) return;
      await RunAsync("Deleting profile...", async () => {
         await _service!.PostMeta_ImageProfileDelete(profile.Id);
         await LoadProfilesCoreAsync();
         Status = $"Profile '{profile.Name}' deleted.";
      });
   }

   #endregion
}
