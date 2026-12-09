namespace Em.Ui.Maui.Push;

/// <summary>A received push message: optional title and body plus its data fields.</summary>
/// <param name="Title">Title from the notification part or the <c>title</c> data field.</param>
/// <param name="Body">Body from the notification part or the <c>body</c> data field.</param>
/// <param name="Data">Data fields sent with the message, without Firebase's own fields.</param>
public sealed record PushMessage(string? Title, string? Body, IReadOnlyDictionary<string, string> Data);
