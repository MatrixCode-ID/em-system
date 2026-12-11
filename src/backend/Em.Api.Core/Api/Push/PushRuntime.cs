using Em.Api.Core.Models;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Push;

/// <summary>
/// In-memory state of push notifications for one API instance: counters since startup, the last error, the last
/// broadcast and the worker state, whose changes are logged once each.
/// </summary>
internal sealed class PushRuntime(PushServerOptions options, ILogger<PushRuntime> logger)
{
   private readonly object _gate = new();
   private long _enqueued, _sent, _failed, _removed, _skipped, _dropped;
   private string? _lastError;
   private DateTime? _lastErrorAt;
   private PushBroadcastSummary? _lastBroadcast;
   private PushWorkerState? _state;

   public PushServerOptions Options { get; } = options;
   public DateTime StartedAtUtc { get; } = DateTime.UtcNow;

   public void CountEnqueued(int count = 1) => Interlocked.Add(ref _enqueued, count);
   public void CountSent(int count) => Interlocked.Add(ref _sent, count);
   public void CountFailed(int count) => Interlocked.Add(ref _failed, count);
   public void CountRemoved(int count) => Interlocked.Add(ref _removed, count);
   public void CountSkipped(int count = 1) => Interlocked.Add(ref _skipped, count);
   public long CountDropped(int count = 1) => Interlocked.Add(ref _dropped, count);

   /// <summary>Remembers the last send error. The text must not contain key material or full tokens.</summary>
   public void ReportError(string error) {
      lock (_gate) { _lastError = error.Length > 500 ? error[..500] : error; _lastErrorAt = DateTime.UtcNow; }
   }

   /// <summary>Records the worker state and logs once when it changes (not once per message).</summary>
   public void ObserveState(PushWorkerState state) {
      PushWorkerState? previous;
      lock (_gate) { previous = _state; _state = state; }
      if (previous == state) return;
      switch (state) {
         case PushWorkerState.SkippingServiceOff:
            logger.LogWarning("Push notifications are switched off: messages are skipped until the service is switched on in Push Notification Manager.");
            break;
         case PushWorkerState.SkippingNoKey:
            logger.LogWarning("Push notifications have no usable service account key: messages are skipped until a key is uploaded in Push Notification Manager.");
            break;
         default:
            if (previous is not null) logger.LogInformation("Push notifications are sending again.");
            break;
      }
   }

   /// <summary>Replaces the summary of the last broadcast.</summary>
   public void SetBroadcast(PushBroadcastSummary summary) { lock (_gate) _lastBroadcast = Copy(summary); }

   /// <summary>Changes the summary of the last broadcast when it is still the one with <paramref name="messageId"/>.</summary>
   public void UpdateBroadcast(string messageId, Action<PushBroadcastSummary> change) {
      lock (_gate) if (_lastBroadcast?.MessageId == messageId) change(_lastBroadcast);
   }

   /// <summary>Fills the counters, the last error and the last broadcast of a status answer.</summary>
   public void Fill(PushStatusInfo status) {
      status.StartedAtUtc = StartedAtUtc;
      status.Enqueued = Interlocked.Read(ref _enqueued);
      status.Sent = Interlocked.Read(ref _sent);
      status.Failed = Interlocked.Read(ref _failed);
      status.Removed = Interlocked.Read(ref _removed);
      status.Skipped = Interlocked.Read(ref _skipped);
      status.Dropped = Interlocked.Read(ref _dropped);
      lock (_gate) {
         status.LastError = _lastError;
         status.LastErrorAtUtc = _lastErrorAt;
         status.LastBroadcast = _lastBroadcast is null ? null : Copy(_lastBroadcast);
      }
   }

   private static PushBroadcastSummary Copy(PushBroadcastSummary s) => new() {
      MessageId = s.MessageId, StartedBy = s.StartedBy, QueuedAtUtc = s.QueuedAtUtc, FinishedAtUtc = s.FinishedAtUtc,
      Users = s.Users, Devices = s.Devices, Sent = s.Sent, Removed = s.Removed, Failed = s.Failed
   };
}

/// <summary>Whether messages can be sent now, and with which key.</summary>
internal sealed record PushGateState(PushWorkerState State, PushCredentialMaterial? Credential);

/// <summary>Reads the service switch and the stored key for the sender.</summary>
/// <remarks>An interface so that tests can drive the sender without a database or a feature registry.</remarks>
internal interface IPushGate
{
   /// <summary>The current state; the key is cached until <see cref="Invalidate"/>.</summary>
   Task<PushGateState> ReadAsync(CancellationToken ct);

   /// <summary>
   /// Forgets the cached key after it was saved or removed, and releases what the transport built from it. Never
   /// blocks: it is called on a request thread while the sender may be reading the key.
   /// </summary>
   /// <param name="revision">The stored revision after the change; a key with a lower revision is no longer used.</param>
   void Invalidate(long revision);
}

/// <summary>
/// <see cref="IPushGate"/> over the feature switch registry and <see cref="PushSettingsStore"/>. Assumes one API
/// instance per database: a key changed by another instance is seen only after a restart.
/// </summary>
internal sealed class PushGate(FeatureServiceRegistry features, PushSettingsStore store, IPushTransport transport, PushRuntime runtime,
   ILogger<PushGate> logger) : IPushGate
{
   internal const string Feature = "Push";
   // Serializes loading the key; Invalidate never takes it, so a request thread never waits for a load.
   private readonly SemaphoreSlim _lock = new(1, 1);
   // Bumped by Invalidate; a loaded key is cached only for the version it was loaded under.
   private long _version;
   private CachedCredential? _cache;

   public async Task<PushGateState> ReadAsync(CancellationToken ct) {
      PushGateState state;
      if (!await features.Get(Feature).ReadAsync()) state = new PushGateState(PushWorkerState.SkippingServiceOff, null);
      else {
         var credential = await CredentialAsync(ct);
         state = new PushGateState(credential is null ? PushWorkerState.SkippingNoKey : PushWorkerState.Running, credential);
      }
      runtime.ObserveState(state.State);
      return state;
   }

   public void Invalidate(long revision) {
      Interlocked.Increment(ref _version);
      // The Firebase app of the old key is not needed any more, and must not be created again for it.
      transport.Reset(revision);
   }

   private async Task<PushCredentialMaterial?> CredentialAsync(CancellationToken ct) {
      await _lock.WaitAsync(ct);
      try {
         var version = Interlocked.Read(ref _version);
         if (_cache is { } cache && cache.Version == version) return cache.Credential;
         PushCredentialMaterial? credential;
         try { credential = await store.LoadCredentialAsync(ct); }
         catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException) {
            // Logged without the exception text of the payload; the key stays unusable until it is uploaded again.
            logger.LogError("The stored push service account key cannot be decrypted ({Reason}). Upload the key again.", ex.GetType().Name);
            runtime.ReportError("The stored service account key cannot be decrypted. Upload the key again.");
            credential = null;
         }
         // Cached under the version read before loading: a change saved meanwhile makes the next read load again.
         _cache = new CachedCredential(version, credential);
         return credential;
      }
      finally { _lock.Release(); }
   }

   private sealed record CachedCredential(long Version, PushCredentialMaterial? Credential);
}
