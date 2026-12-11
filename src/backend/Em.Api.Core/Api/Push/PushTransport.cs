using System.Net.Sockets;
using Em.Shared;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>What Firebase did with a message for one token.</summary>
internal enum PushTokenOutcome
{
   /// <summary>Accepted.</summary>
   Sent,
   /// <summary>The token is no longer valid for this project (unregistered or sender id mismatch); its row is removed.</summary>
   Unregistered,
   /// <summary>A temporary failure (unavailable, internal error, quota exceeded, network); tried again.</summary>
   Retry,
   /// <summary>Failed for another reason; the row stays.</summary>
   Failed
}

/// <summary>Result of one token, with the Firebase error code when it was not sent.</summary>
internal readonly record struct PushTokenResult(PushTokenOutcome Outcome, string? Error)
{
   public static PushTokenResult Ok { get; } = new(PushTokenOutcome.Sent, null);
}

/// <summary>A data-only message as handed to the transport.</summary>
/// <param name="Data">Payload: title, body, the <c>em.*</c> keys and the caller's data.</param>
/// <param name="CollapseKey">Tag of the message; a newer message with the same key replaces the older one while waiting.</param>
/// <param name="TimeToLive">How long Firebase keeps the message for an offline device.</param>
internal sealed record PushTransportMessage(IReadOnlyDictionary<string, string> Data, string? CollapseKey, TimeSpan TimeToLive);

/// <summary>Sends one message to at most 500 tokens. Separate from the sender so that tests can use a fake transport.</summary>
internal interface IPushTransport
{
   /// <summary>Sends <paramref name="message"/> to <paramref name="tokens"/> and returns one result per token, in the same order.</summary>
   /// <remarks>Never throws for a Firebase or network failure: such failures come back as per-token results.</remarks>
   Task<IReadOnlyList<PushTokenResult>> SendAsync(PushCredentialMaterial credential, PushTransportMessage message, IReadOnlyList<string> tokens,
      CancellationToken ct);

   /// <summary>
   /// Releases the Firebase app of the previous key after the key was changed or removed. From then on a key with a
   /// revision below <paramref name="currentRevision"/> is refused instead of getting its app back.
   /// </summary>
   /// <param name="currentRevision">The stored revision after the change.</param>
   void Reset(long currentRevision);
}

/// <summary>
/// <see cref="IPushTransport"/> over the Firebase Admin SDK (FCM HTTP v1). One named <see cref="FirebaseApp"/> per key
/// revision (<c>em-push-&lt;revision&gt;</c>), created when first needed and deleted when the key changes; the default
/// instance is never used, so a host may keep its own. A key older than the last <see cref="Reset"/> is refused with
/// <see cref="ReplacedCredentialError"/>, so a send that still holds the old key cannot create its app again.
/// </summary>
internal sealed class FirebasePushTransport(ILogger<FirebasePushTransport> logger) : IPushTransport, IDisposable
{
   /// <summary>Most tokens Firebase accepts in one multicast call.</summary>
   public const int MaxTokens = 500;

   /// <summary>Error of every token sent with a key that was replaced or removed meanwhile.</summary>
   public const string ReplacedCredentialError = "CREDENTIAL_REPLACED";

   private readonly object _gate = new();
   private FirebaseApp? _app;
   private long _revision = -1;
   private long _minRevision = long.MinValue;

   public async Task<IReadOnlyList<PushTokenResult>> SendAsync(PushCredentialMaterial credential, PushTransportMessage message,
      IReadOnlyList<string> tokens, CancellationToken ct) {
      if (tokens.Count == 0) return [];
      if (tokens.Count > MaxTokens) throw new ArgumentException($"At most {MaxTokens} tokens per call.", nameof(tokens));
      FirebaseMessaging? messaging;
      try { messaging = App(credential) is { } app ? FirebaseMessaging.GetMessaging(app) : null; }
      catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException) {
         // The key was checked when it was saved; reaching this means it was damaged afterwards.
         logger.LogError("The push service account key cannot be used ({Reason}).", ex.GetType().Name);
         return Same(tokens.Count, new PushTokenResult(PushTokenOutcome.Failed, "INVALID_CREDENTIAL"));
      }
      if (messaging is null) return Same(tokens.Count, new PushTokenResult(PushTokenOutcome.Failed, ReplacedCredentialError));
      var multicast = new MulticastMessage {
         // Registration tokens are the device addresses the clients hand in; FIDs are reserved (address kind 2).
#pragma warning disable CS0618 // MulticastMessage.Tokens is marked deprecated in favour of Fids, which are not supported yet.
         Tokens = [.. tokens],
#pragma warning restore CS0618
         Data = new Dictionary<string, string>(message.Data, StringComparer.Ordinal),
         Android = new AndroidConfig { Priority = Priority.High, TimeToLive = message.TimeToLive, CollapseKey = message.CollapseKey }
      };
      try {
         var batch = await messaging.SendEachForMulticastAsync(multicast, ct);
         return [.. batch.Responses.Select(r => r.IsSuccess ? PushTokenResult.Ok : Map(r.Exception))];
      }
      catch (FirebaseMessagingException ex) {
         return Same(tokens.Count, Map(ex));
      }
      catch (FirebaseException ex) {
         return Same(tokens.Count, new PushTokenResult(IsTemporary(ex.ErrorCode) ? PushTokenOutcome.Retry : PushTokenOutcome.Failed, Code(ex.ErrorCode)));
      }
      catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException || (ex is TaskCanceledException && !ct.IsCancellationRequested)) {
         return Same(tokens.Count, new PushTokenResult(PushTokenOutcome.Retry, "NETWORK"));
      }
      catch (TokenResponseException) {
         return Same(tokens.Count, new PushTokenResult(PushTokenOutcome.Failed, "AUTHENTICATION"));
      }
   }

   public void Reset(long currentRevision) {
      lock (_gate) {
         _minRevision = Math.Max(_minRevision, currentRevision);
         Release();
      }
   }

   public void Dispose() {
      lock (_gate) Release();
   }

   private void Release() {
      _app?.Delete();
      _app = null;
      _revision = -1;
   }

   /// <summary>The app of <paramref name="credential"/>, or <c>null</c> when that key was replaced or removed.</summary>
   private FirebaseApp? App(PushCredentialMaterial credential) {
      lock (_gate) {
         if (credential.Revision < _minRevision) return null;
         if (_app is not null && _revision == credential.Revision) return _app;
         _app?.Delete();
         _app = null;
         var name = "em-push-" + credential.Revision;
         // A previous transport of this process may have left the app behind; take it over.
         _app = FirebaseApp.GetInstance(name) ?? FirebaseApp.Create(new AppOptions {
            Credential = PushGoogleCredential.FromJson(credential.Json), ProjectId = credential.ProjectId
         }, name);
         _revision = credential.Revision;
         return _app;
      }
   }

   private static PushTokenResult[] Same(int count, PushTokenResult result) => Enumerable.Repeat(result, count).ToArray();

   private static PushTokenResult Map(FirebaseMessagingException? ex) {
      if (ex is null) return new PushTokenResult(PushTokenOutcome.Failed, "UNKNOWN");
      return ex.MessagingErrorCode switch {
         MessagingErrorCode.Unregistered => new(PushTokenOutcome.Unregistered, "UNREGISTERED"),
         MessagingErrorCode.SenderIdMismatch => new(PushTokenOutcome.Unregistered, "SENDER_ID_MISMATCH"),
         MessagingErrorCode.Unavailable => new(PushTokenOutcome.Retry, "UNAVAILABLE"),
         MessagingErrorCode.Internal => new(PushTokenOutcome.Retry, "INTERNAL"),
         MessagingErrorCode.QuotaExceeded => new(PushTokenOutcome.Retry, "QUOTA_EXCEEDED"),
         MessagingErrorCode.InvalidArgument => new(PushTokenOutcome.Failed, "INVALID_ARGUMENT"),
         MessagingErrorCode.ThirdPartyAuthError => new(PushTokenOutcome.Failed, "THIRD_PARTY_AUTH_ERROR"),
         _ => new(IsTemporary(ex.ErrorCode) ? PushTokenOutcome.Retry : PushTokenOutcome.Failed, Code(ex.ErrorCode))
      };
   }

   private static bool IsTemporary(ErrorCode code) =>
      code is ErrorCode.Unavailable or ErrorCode.Internal or ErrorCode.ResourceExhausted or ErrorCode.DeadlineExceeded;

   private static string Code(ErrorCode code) => code switch {
      ErrorCode.Unavailable => "UNAVAILABLE",
      ErrorCode.Internal => "INTERNAL",
      ErrorCode.ResourceExhausted => "RESOURCE_EXHAUSTED",
      ErrorCode.DeadlineExceeded => "DEADLINE_EXCEEDED",
      ErrorCode.Unauthenticated => "UNAUTHENTICATED",
      ErrorCode.PermissionDenied => "PERMISSION_DENIED",
      ErrorCode.NotFound => "NOT_FOUND",
      ErrorCode.InvalidArgument => "INVALID_ARGUMENT",
      _ => code.ToString().ToUpperInvariant()
   };
}

/// <summary>Reads a service account key into a Google credential, in one place.</summary>
internal static class PushGoogleCredential
{
   /// <summary>Scope of Firebase Cloud Messaging.</summary>
   public const string MessagingScope = "https://www.googleapis.com/auth/firebase.messaging";

   public static GoogleCredential FromJson(string json) =>
      CredentialFactory.FromJson<ServiceAccountCredential>(json).ToGoogleCredential();
}

/// <summary>
/// Proves an uploaded key works by requesting one Google access token for the messaging scope. A refused key answers
/// 400; Google being unreachable answers 502. Nothing is stored in either case.
/// </summary>
internal sealed class GooglePushKeyValidator : IPushKeyValidator
{
   private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

   public async Task ValidateAsync(PushServiceAccount account, string json, CancellationToken ct) {
      ITokenAccess credential;
      try { credential = PushGoogleCredential.FromJson(json).CreateScoped(PushGoogleCredential.MessagingScope); }
      catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or System.Security.Cryptography.CryptographicException) {
         throw new ActionException("The service account key cannot be read: the private key is damaged or not a service account key.", 400);
      }
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(Timeout);
      try {
         var token = await credential.GetAccessTokenForRequestAsync(cancellationToken: timeout.Token);
         if (string.IsNullOrEmpty(token)) throw new ActionException("Google returned no access token for this service account key.", 400);
      }
      catch (TokenResponseException ex) {
         var reason = ex.Error?.Error is { Length: > 0 } error ? $" ({error})" : "";
         throw new ActionException($"Google refused the service account key{reason}. The key may be disabled or deleted; create a new key in the Firebase console.", 400);
      }
      catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested)) {
         throw new ActionException("Google could not be reached to check the service account key. Try again when the server has internet access.", 502);
      }
   }
}
