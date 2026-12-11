using Em.Api.Core.Models;

namespace Em.Ui.Core.Push;

/// <summary>What the app does with a tap on a push notification.</summary>
public enum PushTapAction
{
   /// <summary>
   /// The notification names no navigation: the tap opens the app's home screen when someone is signed in, and the
   /// login screen otherwise.
   /// </summary>
   OpenApp,

   /// <summary>No session of a stored user is active yet: the tap is kept and decided again when one starts.</summary>
   KeepForLater,

   /// <summary>
   /// The notification is meant for another user than the one signed in: its screen is not opened, the app opens its
   /// home screen instead.
   /// </summary>
   OtherUser,

   /// <summary>Open the navigation <see cref="PushTap.Navigation"/> with <see cref="PushTap.Argument"/>.</summary>
   Navigate
}

/// <summary>
/// The decision about one tap: what to do and, for <see cref="PushTapAction.Navigate"/>, the navigation name and its
/// optional text argument. Nothing else of the notification is carried: the target screen loads its own data through
/// the API with the rights of the signed-in user.
/// </summary>
/// <param name="Action">What to do with the tap.</param>
/// <param name="Navigation">The navigation to open; empty unless <paramref name="Action"/> is <see cref="PushTapAction.Navigate"/>.</param>
/// <param name="Argument">The text argument for the navigation, or <c>null</c> when the notification carries none.</param>
public readonly record struct PushTap(PushTapAction Action, string Navigation = "", string? Argument = null);

/// <summary>
/// Decides what a tap on a push notification does, from the data keys of the engine (<see cref="PushDataKeys"/>) and
/// the user of the active session. Platform-neutral, so the rule is the same on every client and can be tested
/// without a device.
/// </summary>
public static class PushTapRouter
{
   /// <summary>
   /// Decides what a tap does. Without <see cref="PushDataKeys.Navigation"/> it opens the app; without a session it is
   /// kept for later; a tap naming another user than <paramref name="sessionUserId"/> does not open its screen;
   /// otherwise it opens the navigation with <see cref="PushDataKeys.Argument"/>. The client opens its home screen for
   /// every tap that does not end on its screen. A notification without
   /// <see cref="PushDataKeys.User"/> is taken as meant for the signed-in user.
   /// </summary>
   /// <param name="data">The data of the tapped notification.</param>
   /// <param name="sessionUserId">The stored user whose session is active, or <c>null</c> when there is none.</param>
   /// <returns>The decision; only <see cref="PushTapAction.Navigate"/> carries a navigation and an argument.</returns>
   public static PushTap Decide(IReadOnlyDictionary<string, string> data, string? sessionUserId) {
      ArgumentNullException.ThrowIfNull(data);
      if (!data.TryGetValue(PushDataKeys.Navigation, out var navigation) || string.IsNullOrWhiteSpace(navigation))
         return new PushTap(PushTapAction.OpenApp);
      if (string.IsNullOrEmpty(sessionUserId)) return new PushTap(PushTapAction.KeepForLater);
      if (data.TryGetValue(PushDataKeys.User, out var target) && !string.IsNullOrEmpty(target) &&
          !string.Equals(target, sessionUserId, StringComparison.Ordinal))
         return new PushTap(PushTapAction.OtherUser);
      var argument = data.GetValueOrDefault(PushDataKeys.Argument);
      return new PushTap(PushTapAction.Navigate, navigation, string.IsNullOrEmpty(argument) ? null : argument);
   }
}
