using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Em.Shared;
using Microsoft.AspNetCore.Http;

namespace Em.Api.Core
{
   /// <summary>
   /// The client that opened or renewed a session, as it described itself in the <see cref="Defaults.ClientHeader"/>
   /// header plus the address the server saw it at. Display information only.
   /// </summary>
   /// <param name="Header">The cleaned header values; empty when the client sent none.</param>
   /// <param name="Ip">The caller address after forwarded headers were applied; empty when unknown.</param>
   /// <param name="SeenAt">When the server saw the client (UTC).</param>
   internal sealed record SessionClient(ClientHeaderValues Header, string Ip, DateTime SeenAt)
   {
      /// <summary>Whether the client sent a client header at all.</summary>
      public bool HasHeader => !Header.IsEmpty;
   }

   /// <summary>Client details of one stored session, read back from its <c>json_object</c>.</summary>
   /// <param name="InstallId">Installation id, empty when unknown.</param>
   /// <param name="Platform">Platform name.</param>
   /// <param name="OsVersion">Operating system version.</param>
   /// <param name="DeviceName">Device or machine name.</param>
   /// <param name="AppId">Application id.</param>
   /// <param name="AppVersion">Application version.</param>
   /// <param name="Ip">Address the server saw, empty when not recorded.</param>
   /// <param name="SeenAt">When the session was opened or last renewed (UTC), or <c>null</c> when not recorded.</param>
   /// <param name="SignedInAt">When the user signed in (UTC), kept across renewals; <c>null</c> when not recorded.</param>
   internal sealed record StoredSessionClient(
      string InstallId,
      string Platform,
      string OsVersion,
      string DeviceName,
      string AppId,
      string AppVersion,
      string Ip,
      DateTime? SeenAt,
      DateTime? SignedInAt)
   {
      /// <summary>No client details were stored with the session.</summary>
      public static StoredSessionClient None { get; } = new("", "", "", "", "", "", "", null, null);

      /// <summary>Whether any device detail is known.</summary>
      public bool HasDetails => InstallId.Length > 0 || Platform.Length > 0 || DeviceName.Length > 0 || OsVersion.Length > 0 ||
                                AppId.Length > 0;
   }

   /// <summary>
   /// Writes and reads the client details kept in a session row's <c>json_object</c>:
   /// <c>{"client": {"installId","platform","os","device","appId","appVersion","ip","seenAt"}, "signedInAt": ...}</c>.
   /// Read only when a session is opened (sign in, debug sign in) and when its refresh token is renewed; other
   /// content of <c>json_object</c> is kept as it is.
   /// </summary>
   internal static class SessionClientInfo
   {
      private const string ClientProperty = "client";
      private const string SignedInProperty = "signedInAt";

      /// <summary>Reads the client header and the caller address of <paramref name="http"/>; never throws.</summary>
      /// <param name="http">The request, or <c>null</c> outside a request.</param>
      /// <param name="now">The time to record (UTC).</param>
      public static SessionClient FromRequest(HttpContext? http, DateTime now) {
         if (http is null) return new SessionClient(ClientHeaderValues.Empty, "", now);
         var header = http.Request.Headers.TryGetValue(Defaults.ClientHeader, out var values) ? values.ToString() : null;
         return new SessionClient(ClientHeaderProtocol.Read(header), Address(http.Connection.RemoteIpAddress), now);
      }

      /// <summary>The <c>json_object</c> of a newly opened session.</summary>
      /// <param name="client">The client that opened it.</param>
      public static string ForNewSession(SessionClient client) {
         var root = new JsonObject {
            [ClientProperty] = ToNode(client.Header, client),
            [SignedInProperty] = client.SeenAt
         };
         return root.ToJsonString();
      }

      /// <summary>
      /// The <c>json_object</c> of the session that replaces <paramref name="previousJson"/> on a renewal: the client
      /// details are updated, the sign-in time and any other content are carried over. When the client sent no
      /// header, the previous device details stay and only the address and time are updated.
      /// </summary>
      /// <param name="previousJson">The <c>json_object</c> of the session being renewed.</param>
      /// <param name="client">The client that renewed it.</param>
      /// <param name="previousStartedAt">Creation time of the previous row, used as the sign-in time when none was stored.</param>
      public static string ForRotation(string? previousJson, SessionClient client, DateTime previousStartedAt) {
         var root = ParseObject(previousJson) ?? new JsonObject();
         var header = client.HasHeader ? client.Header : ToHeader(Read(previousJson));
         root[ClientProperty] = ToNode(header, client);
         if (root[SignedInProperty] is null) root[SignedInProperty] = previousStartedAt;
         return root.ToJsonString();
      }

      /// <summary>Reads the client details of a session; <see cref="StoredSessionClient.None"/> when there are none.</summary>
      /// <param name="json">The session's <c>json_object</c>.</param>
      public static StoredSessionClient Read(string? json) {
         var root = ParseObject(json);
         if (root is null) return StoredSessionClient.None;
         var client = root[ClientProperty] as JsonObject;
         var installId = Text(client, ClientHeaderProtocol.InstallIdKey);
         return new StoredSessionClient(
            ClientHeaderProtocol.NormalizeInstallId(installId),
            Text(client, ClientHeaderProtocol.PlatformKey).ToLowerInvariant(),
            Text(client, ClientHeaderProtocol.OsKey),
            Text(client, ClientHeaderProtocol.DeviceKey),
            Text(client, ClientHeaderProtocol.AppIdKey),
            Text(client, ClientHeaderProtocol.AppVersionKey),
            Text(client, "ip"),
            Time(client?["seenAt"]),
            Time(root[SignedInProperty]));
      }

      private static JsonObject ToNode(ClientHeaderValues header, SessionClient client) => new() {
         [ClientHeaderProtocol.InstallIdKey] = header.InstallId,
         [ClientHeaderProtocol.PlatformKey] = header.Platform,
         [ClientHeaderProtocol.OsKey] = header.OsVersion,
         [ClientHeaderProtocol.DeviceKey] = header.DeviceName,
         [ClientHeaderProtocol.AppIdKey] = header.AppId,
         [ClientHeaderProtocol.AppVersionKey] = header.AppVersion,
         ["ip"] = client.Ip,
         ["seenAt"] = client.SeenAt
      };

      private static ClientHeaderValues ToHeader(StoredSessionClient stored) =>
         new(stored.InstallId, stored.Platform, stored.OsVersion, stored.DeviceName, stored.AppId, stored.AppVersion);

      private static JsonObject? ParseObject(string? json) {
         if (string.IsNullOrWhiteSpace(json)) return null;
         try {
            return JsonNode.Parse(json) as JsonObject;
         }
         catch (JsonException) {
            // A json_object somebody else wrote badly must not break signing in; it is replaced on the next renewal.
            return null;
         }
      }

      private static string Text(JsonObject? node, string name) {
         try {
            return node?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? ClientHeaderProtocol.Clean(text) : "";
         }
         catch (InvalidOperationException) {
            return "";
         }
      }

      private static DateTime? Time(JsonNode? node) {
         if (node is not JsonValue value) return null;
         if (value.TryGetValue<DateTime>(out var time))
            return time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();
         return value.TryGetValue<string>(out var text) && DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;
      }

      // An IPv4 caller reached over a dual-stack socket shows as ::ffff:a.b.c.d; the plain form is easier to read.
      private static string Address(IPAddress? address) {
         if (address is null) return "";
         if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
         return ClientHeaderProtocol.Clean(address.ToString());
      }
   }
}
