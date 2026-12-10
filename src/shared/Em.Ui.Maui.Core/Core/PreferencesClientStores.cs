using Em.Ui.Core.Push;
using Em.Ui.Core.Shared;
using Microsoft.Maui.Storage;

namespace Em.Ui.Maui.Core;

/// <summary>Keeps the installation id in the app preferences, under <c>em.install</c>.</summary>
internal sealed class PreferencesInstallIdStore : IInstallIdStore {
   private const string Key = "em.install";

   public string? Load() => Preferences.Default.Get<string?>(Key, null);

   public void Save(string installId) => Preferences.Default.Set(Key, installId);
}

/// <summary>Keeps small client values in the app preferences, under their own key names.</summary>
internal sealed class PreferencesClientSettingsStore : IClientSettingsStore {
   public string? Get(string key) => Preferences.Default.Get<string?>(key, null);

   public void Set(string key, string value) => Preferences.Default.Set(key, value);

   public void Remove(string key) => Preferences.Default.Remove(key);
}
