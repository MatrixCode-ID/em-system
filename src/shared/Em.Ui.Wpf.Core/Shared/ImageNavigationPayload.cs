using Em.Ui.Core.Images;
using Em.Ui.Core.Shared;

namespace Em.Ui.Wpf.Shared;

/// <summary>
/// Payload of the Image Editor navigation (<see cref="Core.EmApp.ImageEditorNavigationName"/>): which image to
/// open and through which client.
/// </summary>
public sealed class ImageNavigationPayload : NavigationPayloadBase
{
   private ImageNavigationPayload(string imageId, IImageClient? client, string? name) : base(imageId) {
      Client = client;
      Name = name;
      DataState = DataState.EditData;
   }

   /// <summary>Creates the payload that opens an image.</summary>
   /// <param name="imageId">Id of the image.</param>
   /// <param name="client">
   /// Client the editor works through. <c>null</c> uses the administrator client, which only administrators may
   /// use; a module passes its own client to open the editor for its own users.
   /// </param>
   /// <param name="name">Display name of the image when the caller knows it, for the tab title before the image is loaded.</param>
   public static ImageNavigationPayload Open(string imageId, IImageClient? client = null, string? name = null) {
      ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
      return new ImageNavigationPayload(imageId.Trim(), client, name);
   }

   /// <summary>Id of the image.</summary>
   public string ImageId => (string)Data!;

   /// <summary>Client the editor works through; <c>null</c> for the administrator client.</summary>
   public IImageClient? Client { get; }

   /// <summary>Display name of the image, when known.</summary>
   public string? Name { get; }

   /// <inheritdoc />
   public override string? Title => TitleOf(Name ?? ImageId);

   internal static string TitleOf(string name) => $"Image: {name}";
}
