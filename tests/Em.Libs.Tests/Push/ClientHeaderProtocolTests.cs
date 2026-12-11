using Em.Shared;

namespace Em.Libs.Tests.Push;

public sealed class ClientHeaderProtocolTests
{
   private static readonly string InstallId = Ulid.NewUlid().ToString();

   [Fact]
   public void CreateAndReadRoundTrip() {
      var header = ClientHeaderProtocol.Create(InstallId, "android", "14", "Pixel 8; \"Office\" = phone", "com.example.app", "1.2.0-beta.3");
      var values = ClientHeaderProtocol.Read(header);
      Assert.Equal(InstallId, values.InstallId);
      Assert.Equal("android", values.Platform);
      Assert.Equal("14", values.OsVersion);
      Assert.Equal("Pixel 8; \"Office\" = phone", values.DeviceName);
      Assert.Equal("com.example.app", values.AppId);
      Assert.Equal("1.2.0-beta.3", values.AppVersion);
      Assert.False(values.IsEmpty);
   }

   [Fact]
   public void EmptyValuesAreLeftOut() {
      var header = ClientHeaderProtocol.Create(null, "windows", "", null, "app", null);
      Assert.DoesNotContain("installId", header);
      Assert.DoesNotContain("device", header);
      var values = ClientHeaderProtocol.Read(header);
      Assert.Equal("", values.InstallId);
      Assert.Equal("windows", values.Platform);
      Assert.Equal("", values.DeviceName);
   }

   [Theory]
   [InlineData(null)]
   [InlineData("")]
   [InlineData("   ")]
   public void BlankHeaderReadsAsEmpty(string? header) => Assert.True(ClientHeaderProtocol.Read(header).IsEmpty);

   [Fact]
   public void HeaderOverTheLimitReadsAsEmpty() {
      var header = "platform=android;device=" + new string('x', ClientHeaderProtocol.MaxHeaderLength);
      Assert.True(ClientHeaderProtocol.Read(header).IsEmpty);
   }

   [Fact]
   public void LongValuesAreCutToTheFieldLimit() {
      var header = ClientHeaderProtocol.Create(null, "android", null, new string('d', 400), null, null);
      Assert.Equal(ClientHeaderProtocol.MaxFieldLength, ClientHeaderProtocol.Read(header).DeviceName.Length);
      var raw = ClientHeaderProtocol.Read("device=" + new string('e', 300));
      Assert.Equal(ClientHeaderProtocol.MaxFieldLength, raw.DeviceName.Length);
   }

   [Fact]
   public void ControlCharactersAreRemoved() {
      var values = ClientHeaderProtocol.Read("device=" + Uri.EscapeDataString("Pixel\r\n8\t\u0007 ") + ";os=%0A14");
      Assert.Equal("Pixel8", values.DeviceName);
      Assert.Equal("14", values.OsVersion);
   }

   [Theory]
   [InlineData("not-a-ulid")]
   [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FA")]
   [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAVX")]
   [InlineData("01ARZ3NDEKTSV4RRFFQ69G5FAU")]
   public void InvalidInstallIdBecomesEmpty(string value) {
      Assert.Equal("", ClientHeaderProtocol.Read("installId=" + value).InstallId);
      Assert.Equal("", ClientHeaderProtocol.NormalizeInstallId(value));
   }

   [Fact]
   public void InstallIdIsReturnedInCanonicalUppercase() {
      Assert.Equal(InstallId, ClientHeaderProtocol.Read("installId=" + InstallId.ToLowerInvariant()).InstallId);
   }

   [Fact]
   public void FirstKeyWinsCaseInsensitively() {
      var values = ClientHeaderProtocol.Read("device=First;DEVICE=Second;platform=Android;platform=windows");
      Assert.Equal("First", values.DeviceName);
      Assert.Equal("android", values.Platform);
   }

   [Fact]
   public void InvalidEscapesAndUnknownKeysAreTolerated() {
      var values = ClientHeaderProtocol.Read("device=%E0%A4%A;unknown=1;;=x;platform=android;noequals");
      Assert.Equal("android", values.Platform);
      Assert.True(values.DeviceName.Length <= ClientHeaderProtocol.MaxFieldLength);
   }
}
