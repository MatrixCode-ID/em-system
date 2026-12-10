using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Em.Api.Core.Models;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.Push;

/// <summary>Stored push settings in <c>ta_Meta</c> (<see cref="PushSettingsStore.SettingsKey"/>). A missing row means "not configured, revision 0".</summary>
internal sealed class PushSettingsDocument
{
   [JsonPropertyName("revision")] public long Revision { get; set; }
   /// <summary>The service account JSON in an <see cref="EmSecretBox"/> envelope, base64; <c>null</c> when no key is stored.</summary>
   [JsonPropertyName("credential")] public string? Credential { get; set; }
   [JsonPropertyName("projectId")] public string? ProjectId { get; set; }
   [JsonPropertyName("clientEmail")] public string? ClientEmail { get; set; }
   [JsonPropertyName("privateKeyId")] public string? PrivateKeyId { get; set; }
   [JsonPropertyName("updatedBy")] public string? UpdatedBy { get; set; }
   [JsonPropertyName("updatedAt")] public DateTime? UpdatedAt { get; set; }

   [JsonIgnore] public bool Configured => !string.IsNullOrEmpty(Credential);
}

/// <summary>The decrypted service account key of one settings revision, held in memory by the sender.</summary>
internal sealed class PushCredentialMaterial(long revision, string json, string projectId)
{
   public long Revision { get; } = revision;
   public string Json { get; } = json;
   public string ProjectId { get; } = projectId;

   /// <summary>Never prints the key.</summary>
   public override string ToString() => $"Push credential (revision {Revision})";
}

/// <summary>
/// Reads and changes the push settings and the encryption key in <c>ta_Meta</c>. Saves and removals compare the
/// revision under a row lock, so a stale manager answers 409 instead of overwriting a newer key.
/// </summary>
internal sealed class PushSettingsStore(IDbContextFactory<ApiCoreContext> factory)
{
   internal const string SettingsKey = "Em.Push.Settings";
   internal const string SecretKey = "Em.Push.Key";
   internal const string ServiceSwitchKey = "Em.Push.ServiceEnabled";
   private const string Label = "push";

   private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

   /// <summary>The current settings; the default document when nothing is stored or the row cannot be read.</summary>
   public async Task<PushSettingsDocument> ReadAsync(CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      var value = await db.ta_Metas.Where(x => x.cMetaKey == SettingsKey).Select(x => x.cMetaValue).SingleOrDefaultAsync(ct);
      return Parse(value);
   }

   /// <summary>The decrypted key, or <c>null</c> when none is stored.</summary>
   /// <exception cref="CryptographicException">The stored key cannot be decrypted (the encryption key row was changed or lost).</exception>
   public async Task<PushCredentialMaterial?> LoadCredentialAsync(CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      var rows = await db.ta_Metas.Where(x => x.cMetaKey == SettingsKey || x.cMetaKey == SecretKey)
         .ToDictionaryAsync(x => x.cMetaKey, x => x.cMetaValue, ct);
      var document = Parse(rows.GetValueOrDefault(SettingsKey));
      if (!document.Configured) return null;
      if (!rows.TryGetValue(SecretKey, out var key) || string.IsNullOrWhiteSpace(key))
         throw new CryptographicException("The push encryption key is missing.");
      var json = EmSecretBox.Decrypt(Convert.FromBase64String(key), Convert.FromBase64String(document.Credential!), Label);
      return new PushCredentialMaterial(document.Revision, json, document.ProjectId ?? "");
   }

   /// <summary>Stores a checked key, encrypted, and raises the revision.</summary>
   /// <exception cref="ActionException">409 when <paramref name="expectedRevision"/> is not the stored revision.</exception>
   public Task<PushSettingsDocument> SaveAsync(PushServiceAccount account, string json, long expectedRevision, string updatedBy, CancellationToken ct) =>
      ChangeAsync(expectedRevision, async (db, document) => {
         var key = await db.ta_Metas.AsTracking().SingleOrDefaultAsync(x => x.cMetaKey == SecretKey, ct);
         if (key is null) {
            key = new ta_Meta {
               cMetaKey = SecretKey, cMetaValue = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
               cMetaDescription = "Push notification AES-GCM key. Back up with the settings; do not change.", ustamp = DateTime.UtcNow
            };
            db.ta_Metas.Add(key);
         }
         document.Credential = Convert.ToBase64String(EmSecretBox.Encrypt(Convert.FromBase64String(key.cMetaValue), json));
         document.ProjectId = account.ProjectId;
         document.ClientEmail = account.ClientEmail;
         document.PrivateKeyId = account.PrivateKeyId;
      }, updatedBy, ct);

   /// <summary>Removes the stored key and raises the revision; the encryption key row stays for the next key.</summary>
   /// <exception cref="ActionException">409 when <paramref name="expectedRevision"/> is not the stored revision.</exception>
   public Task<PushSettingsDocument> DeleteAsync(long expectedRevision, string updatedBy, CancellationToken ct) =>
      ChangeAsync(expectedRevision, (_, document) => {
         document.Credential = null;
         document.ProjectId = null;
         document.ClientEmail = null;
         document.PrivateKeyId = null;
         return Task.CompletedTask;
      }, updatedBy, ct);

   private async Task<PushSettingsDocument> ChangeAsync(long expectedRevision, Func<ApiCoreContext, PushSettingsDocument, Task> change,
      string updatedBy, CancellationToken ct) {
      try {
         await using var db = await factory.CreateDbContextAsync(ct);
         await using var tx = await db.Database.BeginTransactionAsync(ct);
         // The lock also covers a missing row, so two first saves cannot both see revision 0.
         var query = EmSqlDialects.TryFor(db) is null
            ? db.ta_Metas.Where(x => x.cMetaKey == SettingsKey)
            : db.ta_Metas.LockRows(EmRowLock.Range, (nameof(ta_Meta.cMetaKey), SettingsKey));
         var row = await query.AsTracking().SingleOrDefaultAsync(ct);
         var document = Parse(row?.cMetaValue);
         if (document.Revision != expectedRevision)
            throw new ActionException("Push notification settings changed. Reload before saving.", 409);
         await change(db, document);
         document.Revision = checked(document.Revision + 1);
         document.UpdatedBy = updatedBy;
         document.UpdatedAt = DateTime.UtcNow;
         if (row is null) {
            row = new ta_Meta { cMetaKey = SettingsKey, cMetaDescription = "Push notification settings (service account key, encrypted)." };
            db.ta_Metas.Add(row);
         }
         row.cMetaValue = JsonSerializer.Serialize(document, Json);
         row.ustamp = DateTime.UtcNow;
         await db.SaveChangesAsync(ct);
         await tx.CommitAsync(ct);
         return document;
      }
      catch (Exception ex) when (EmDbErrors.IsUniqueConflict(ex) || EmDbErrors.IsDeadlock(ex)) {
         throw new ActionException("Push notification settings changed. Reload before saving.", 409);
      }
   }

   private static PushSettingsDocument Parse(string? value) {
      if (string.IsNullOrWhiteSpace(value)) return new PushSettingsDocument();
      try { return JsonSerializer.Deserialize<PushSettingsDocument>(value, Json) ?? new PushSettingsDocument(); }
      catch (JsonException) { return new PushSettingsDocument(); }
   }
}
