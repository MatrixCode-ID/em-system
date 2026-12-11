using System.Globalization;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Ui.Core.Push;

/// <summary>Small values a client keeps on the device between runs of the application.</summary>
public interface IClientSettingsStore
{
   /// <summary>Reads the value stored under <paramref name="key"/>; <c>null</c> when nothing is stored.</summary>
   string? Get(string key);

   /// <summary>Stores <paramref name="value"/> under <paramref name="key"/>, replacing a previous value.</summary>
   void Set(string key, string value);

   /// <summary>Removes the value stored under <paramref name="key"/>; nothing happens when there is none.</summary>
   void Remove(string key);
}

/// <summary>The platform's push messaging service as the registration coordinator sees it.</summary>
public interface IPushTokenSource
{
   /// <summary>The last device token the platform issued, or <c>null</c> when it has not issued one yet.</summary>
   string? Token { get; }

   /// <summary>
   /// Asks the platform for its current token. The answer arrives later through
   /// <see cref="PushRegistrationCoordinator.OnTokenChangedAsync"/> when it differs from <see cref="Token"/>.
   /// </summary>
   void RequestToken();

   /// <summary>Deletes the device token so messages sent to it are no longer delivered, and forgets it locally.</summary>
   Task DeleteTokenAsync();
}

/// <summary>
/// Keeps the push registration of this device in step with the signed-in user: registers the device token on the
/// server when a session starts or the token changes, refreshes the registration now and then, and removes it when
/// the session ends. Platform neutral; the host calls the <c>On...</c> methods from its session and lifecycle hooks.
/// </summary>
/// <remarks>
/// Failures never break signing in or out: they are only logged. A server without push notifications answers 404;
/// the coordinator then stops trying for the rest of the session. Built-in system accounts never register.
/// </remarks>
public sealed class PushRegistrationCoordinator
{
   /// <summary>Settings key of the id of the user the device is registered for.</summary>
   public const string UserKey = "em.push.user";

   /// <summary>Settings key of the time of the last successful registration, in round-trip format.</summary>
   public const string RegisteredAtKey = "em.push.registered-at";

   /// <summary>How old the last successful registration may be before returning to the foreground registers again.</summary>
   public static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);

   /// <summary>How long removing the registration may take before signing out goes on without it.</summary>
   public static readonly TimeSpan UnregisterTimeout = TimeSpan.FromSeconds(5);

   private readonly IPushNotificationServices _services;
   private readonly ClientIdentity _identity;
   private readonly IPushTokenSource _tokens;
   private readonly IClientSettingsStore _store;
   private readonly ILogger _logger;
   private readonly TimeProvider _time;
   // Runs the session steps one at a time in the order they were called: a registration, removing the
   // registration before sign out, deleting the token after sign out and the start of the next session. A session
   // that starts right after a sign out thus waits until the old token is deleted and never registers it.
   private readonly SemaphoreSlim _registerGate = new(1, 1);
   private readonly object _gate = new();

   private string? _sessionUserId;
   private bool _featureUnavailable;
   // Raised on every session start and end, so a registration that finishes after its session ended does not
   // write the marker of a user who is no longer signed in.
   private int _epoch;
   // The token deleted at the last sign out: the platform may still report it for a moment, but it is never registered
   // again. Cleared when deleting failed, because the token then stays valid.
   private string? _deletedToken;

   /// <summary>Creates the coordinator.</summary>
   /// <param name="services">Push notification actions of the active connection.</param>
   /// <param name="identity">Identity of this installation; its id and device values are sent with the registration.</param>
   /// <param name="tokens">The platform's push messaging service.</param>
   /// <param name="store">Where the registration marker is kept.</param>
   /// <param name="logger">Where failures are logged; <c>null</c> logs nothing.</param>
   /// <param name="time">Clock; <c>null</c> uses the system clock.</param>
   public PushRegistrationCoordinator(IPushNotificationServices services, ClientIdentity identity, IPushTokenSource tokens,
      IClientSettingsStore store, ILogger? logger = null, TimeProvider? time = null) {
      ArgumentNullException.ThrowIfNull(services);
      ArgumentNullException.ThrowIfNull(identity);
      ArgumentNullException.ThrowIfNull(tokens);
      ArgumentNullException.ThrowIfNull(store);
      _services = services;
      _identity = identity;
      _tokens = tokens;
      _store = store;
      _logger = logger ?? NullLogger.Instance;
      _time = time ?? TimeProvider.System;
   }

   /// <summary>
   /// The user whose session the coordinator follows, or <c>null</c> when no session of a stored user is active
   /// (nobody signed in, or a built-in system account).
   /// </summary>
   public string? SessionUserId {
      get { lock (_gate) return _sessionUserId; }
   }

   /// <summary>Whether the server answered that it has no push notifications; reset when the next session starts.</summary>
   public bool IsFeatureUnavailable {
      get { lock (_gate) return _featureUnavailable; }
   }

   /// <summary>The user the device is registered for on this device, as last stored; <c>null</c> when none.</summary>
   public string? RegisteredUserId => _store.Get(UserKey);

   /// <summary>
   /// Whether a message with <paramref name="data"/> may be shown on a device registered for
   /// <paramref name="registeredUserId"/>: a message without <see cref="PushDataKeys.User"/> is always shown, a message
   /// for a user only while that user is the registered one.
   /// </summary>
   /// <param name="data">Data fields of the message.</param>
   /// <param name="registeredUserId">The user the device is registered for, or <c>null</c> when none.</param>
   public static bool IsForRegisteredUser(IReadOnlyDictionary<string, string> data, string? registeredUserId) {
      ArgumentNullException.ThrowIfNull(data);
      if (!data.TryGetValue(PushDataKeys.User, out var user) || string.IsNullOrWhiteSpace(user)) return true;
      return !string.IsNullOrWhiteSpace(registeredUserId) && string.Equals(user, registeredUserId, StringComparison.Ordinal);
   }

   /// <summary>
   /// A session of <paramref name="userId"/> started (sign in, restored session or a simulated sign in of a stored
   /// user). Registers the device token, or asks the platform for one when there is none yet. Waits for a sign out
   /// still in progress; when that sign out deleted the token, a fresh one is requested instead.
   /// </summary>
   /// <param name="userId">The signed-in user.</param>
   public async Task OnSessionStartedAsync(string? userId) {
      int epoch;
      lock (_gate) {
         epoch = ++_epoch;
         _featureUnavailable = false;
         _sessionUserId = IsStoredUser(userId) ? userId : null;
      }
      if (!IsStoredUser(userId)) return;

      await _registerGate.WaitAsync();
      try {
         if (!IsCurrent(userId!, epoch)) return;
         // The device may still carry the marker of an earlier user whose session was never ended on this device.
         if (_store.Get(UserKey) is { } previous && !string.Equals(previous, userId, StringComparison.Ordinal)) ClearMarker();

         if (UsableToken(_tokens.Token) is not { } token) {
            RequestToken();
            return;
         }
         await RegisterCoreAsync(userId!, token, epoch);
      }
      finally {
         _registerGate.Release();
      }
   }

   /// <summary>The platform issued a new token. Registered when a session is active, otherwise ignored.</summary>
   /// <param name="token">The new token.</param>
   public async Task OnTokenChangedAsync(string? token) {
      if (UsableToken(token) is not { } usable) return;
      if (!TryGetActive(out var userId, out var epoch)) return;
      await RegisterAsync(userId, usable, epoch);
   }

   /// <summary>
   /// The application returned to the foreground. Registers again when the last successful registration is older
   /// than <see cref="RefreshInterval"/>, so the server keeps the device while it is used.
   /// </summary>
   public async Task OnResumedAsync() {
      if (!TryGetActive(out var userId, out var epoch)) return;
      var registeredAt = ReadRegisteredAt();
      var current = string.Equals(_store.Get(UserKey), userId, StringComparison.Ordinal)
                    && registeredAt is { } at && _time.GetUtcNow() - at < RefreshInterval;
      if (current) return;

      if (UsableToken(_tokens.Token) is not { } token) {
         RequestToken();
         return;
      }
      await RegisterAsync(userId, token, epoch);
   }

   /// <summary>
   /// The session is about to end while it is still alive: waits for a registration in progress, then removes the
   /// registration on the server. Waits at most <see cref="UnregisterTimeout"/> in all; a failure or a timeout is
   /// ignored.
   /// </summary>
   public async Task OnSessionEndingAsync() {
      if (!TryGetActive(out _, out _)) return;
      var timeout = Task.Delay(UnregisterTimeout, _time);
      var entered = _registerGate.WaitAsync();
      if (await Task.WhenAny(entered, timeout) != entered) {
         // The registration in progress keeps the gate; give it back as soon as it is ours.
         _ = entered.ContinueWith(_ => _registerGate.Release(), TaskContinuationOptions.ExecuteSynchronously);
         LogUnregisterTimeout();
         return;
      }
      try {
         var registration = new PushDeviceUnregistration { InstallId = _identity.InstallId, Address = _tokens.Token ?? "" };
         Task call;
         try {
            call = _services.PostMeta_PushDeviceUnregister(registration);
         }
         catch (Exception ex) {
            _logger.LogInformation(ex, "Removing the push registration before sign out failed: {Message}", ex.Message);
            return;
         }
         // Observed in any case, so a call that finishes after the timeout does not raise an unobserved exception.
         _ = call.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
         try {
            if (await Task.WhenAny(call, timeout) != call) {
               LogUnregisterTimeout();
               return;
            }
            await call;
         }
         catch (Exception ex) {
            _logger.LogInformation(ex, "Removing the push registration before sign out failed: {Message}", ex.Message);
         }
      }
      finally {
         _registerGate.Release();
      }
   }

   private void LogUnregisterTimeout() =>
      _logger.LogInformation("Removing the push registration before sign out did not finish within {Seconds} seconds.", UnregisterTimeout.TotalSeconds);

   /// <summary>
   /// The session ended, on every path including an expired session: forgets the registered user on this device and
   /// asks the platform to delete its token, so messages for that user no longer arrive. The token is deleted after a
   /// registration still in progress, and before the next session starts.
   /// </summary>
   public async Task OnSessionEndedAsync() {
      lock (_gate) {
         _epoch++;
         _sessionUserId = null;
      }
      ClearMarker();
      await _registerGate.WaitAsync();
      try {
         var token = _tokens.Token;
         if (!string.IsNullOrWhiteSpace(token)) lock (_gate) _deletedToken = token;
         try {
            await _tokens.DeleteTokenAsync();
         }
         catch (Exception ex) {
            lock (_gate) {
               if (_deletedToken == token) _deletedToken = null;
            }
            _logger.LogWarning(ex, "Deleting the push token after sign out failed: {Message}", ex.Message);
         }
      }
      finally {
         _registerGate.Release();
      }
   }

   private async Task RegisterAsync(string userId, string token, int epoch) {
      await _registerGate.WaitAsync();
      try {
         await RegisterCoreAsync(userId, token, epoch);
      }
      finally {
         _registerGate.Release();
      }
   }

   // Called with the gate held.
   private async Task RegisterCoreAsync(string userId, string token, int epoch) {
      try {
         if (!IsCurrent(userId, epoch)) return;
         await _services.PostMeta_PushDeviceRegister(new PushDeviceRegistration {
            InstallId = _identity.InstallId,
            AddressKind = PushAddressKind.RegistrationToken,
            Address = token,
            Platform = _identity.Platform,
            AppId = _identity.AppId,
            DeviceName = _identity.DeviceName
         });
         if (!IsCurrent(userId, epoch)) return;
         _store.Set(UserKey, userId);
         // RAW value: round-trip text, independent of the culture of the device.
         _store.Set(RegisteredAtKey, _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
      }
      catch (ActionException ex) when (ex.StatusCode == 404) {
         lock (_gate) {
            if (_epoch == epoch) _featureUnavailable = true;
         }
         _logger.LogInformation("The server has no push notifications; the device is not registered for this session.");
      }
      catch (Exception ex) {
         _logger.LogWarning(ex, "Registering the device for push notifications failed: {Message}", ex.Message);
      }
   }

   /// <summary><paramref name="token"/> when it may be registered: not empty and not the token deleted at sign out.</summary>
   private string? UsableToken(string? token) {
      if (string.IsNullOrWhiteSpace(token)) return null;
      lock (_gate) return string.Equals(token, _deletedToken, StringComparison.Ordinal) ? null : token;
   }

   private void RequestToken() {
      try {
         _tokens.RequestToken();
      }
      catch (Exception ex) {
         _logger.LogWarning(ex, "Requesting the push token failed: {Message}", ex.Message);
      }
   }

   private bool TryGetActive(out string userId, out int epoch) {
      lock (_gate) {
         userId = _sessionUserId ?? "";
         epoch = _epoch;
         return _sessionUserId is not null && !_featureUnavailable;
      }
   }

   private bool IsCurrent(string userId, int epoch) {
      lock (_gate) return _epoch == epoch && _sessionUserId == userId && !_featureUnavailable;
   }

   private DateTimeOffset? ReadRegisteredAt() =>
      DateTimeOffset.TryParse(_store.Get(RegisteredAtKey), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
         ? at
         : null;

   private void ClearMarker() {
      _store.Remove(UserKey);
      _store.Remove(RegisteredAtKey);
   }

   private static bool IsStoredUser(string? userId) =>
      !string.IsNullOrWhiteSpace(userId) && userId is not Defaults.DebuggerUserId and not Defaults.AdminUserId;
}
