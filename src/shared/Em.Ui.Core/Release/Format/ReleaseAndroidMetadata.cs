namespace Em.Ui.Core.Release.Format;

/// <summary>Signed identity and minimum supported version of a single Android APK.</summary>
public sealed record ReleaseAndroidMetadata
{
   /// <summary>Name of the APK listed in the signed manifest.</summary>
   public required string FileName { get; init; }
   /// <summary>Android package identifier that must match the installed application.</summary>
   public required string ApplicationId { get; init; }
   /// <summary>Android version code used to order releases.</summary>
   public required int VersionCode { get; init; }
   /// <summary>User-facing Android release version.</summary>
   public required string VersionName { get; init; }
   /// <summary>Lowest installed version code that can defer the update, if a minimum is configured.</summary>
   public int? MinVersionCode { get; init; }
}
