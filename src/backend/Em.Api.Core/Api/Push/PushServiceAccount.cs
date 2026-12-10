using System.Text.Json;
using Em.Shared;

namespace Em.Api.Core.Push;

/// <summary>
/// The fields of a Google service account key the engine reads. The private key itself is only checked for
/// presence: it stays in the uploaded JSON, which is stored encrypted and never returned or logged.
/// </summary>
internal sealed class PushServiceAccount
{
   /// <summary>Largest key file accepted, in characters.</summary>
   public const int MaxJsonLength = 65_536;

   public string ProjectId { get; private init; } = "";
   public string ClientEmail { get; private init; } = "";
   public string PrivateKeyId { get; private init; } = "";

   /// <summary>Reads and checks an uploaded key file.</summary>
   /// <exception cref="ActionException">400 naming what is wrong with the file.</exception>
   public static PushServiceAccount Parse(string? json) {
      if (string.IsNullOrWhiteSpace(json)) throw Bad("The service account key is empty. Upload the JSON key file of a Firebase service account.");
      if (json.Length > MaxJsonLength) throw Bad($"The service account key is larger than {MaxJsonLength} characters; it is not a key file.");
      JsonDocument document;
      try { document = JsonDocument.Parse(json); }
      catch (JsonException) { throw Bad("The service account key is not valid JSON. Upload the JSON key file as downloaded from the Firebase console."); }
      using (document) {
         var root = document.RootElement;
         if (root.ValueKind != JsonValueKind.Object) throw Bad("The service account key is not a JSON object.");
         var type = Text(root, "type");
         if (type != "service_account")
            throw Bad(type.Length == 0
               ? "The key file has no 'type'. Upload a service account key (type 'service_account')."
               : $"The key file has type '{type}'. Upload a service account key (type 'service_account').");
         var projectId = Required(root, "project_id");
         var clientEmail = Required(root, "client_email");
         Required(root, "private_key");
         return new PushServiceAccount { ProjectId = projectId, ClientEmail = clientEmail, PrivateKeyId = Text(root, "private_key_id") };
      }
   }

   private static string Required(JsonElement root, string name) {
      var value = Text(root, name);
      return value.Length > 0 ? value : throw Bad($"The service account key has no '{name}'.");
   }

   private static string Text(JsonElement root, string name) =>
      root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";

   private static ActionException Bad(string message) => new(message, 400);
}

/// <summary>Proves that an uploaded service account key works before it is stored.</summary>
/// <remarks>Separate from the store so that tests can check the rest of the save without calling Google.</remarks>
internal interface IPushKeyValidator
{
   /// <summary>Checks the key; throws <see cref="ActionException"/> 400 when it does not work.</summary>
   /// <param name="account">Fields already read from the key.</param>
   /// <param name="json">The key file.</param>
   /// <param name="ct">Cancellation.</param>
   Task ValidateAsync(PushServiceAccount account, string json, CancellationToken ct);
}

/// <summary>Accepts every key that passed <see cref="PushServiceAccount.Parse"/>; no request is made to Google.</summary>
internal sealed class StructuralPushKeyValidator : IPushKeyValidator
{
   public Task ValidateAsync(PushServiceAccount account, string json, CancellationToken ct) => Task.CompletedTask;
}
