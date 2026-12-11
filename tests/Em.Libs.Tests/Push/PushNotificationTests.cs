using Em.Api.Core.Models;

namespace Em.Libs.Tests.Push;

public sealed class PushNotificationTests
{
   private static PushNotification Valid() => new() { Title = "Order approved", Body = "Order 42 was approved." };

   [Fact]
   public void ValidNotificationPasses() {
      var notification = Valid();
      notification.Data["order"] = "42";
      notification.Navigation = "orders.editor";
      notification.NavigationArgument = "42";
      notification.Source = "Orders";
      notification.Validate();
   }

   [Theory]
   [InlineData("", "Body")]
   [InlineData("   ", "Body")]
   [InlineData("Title", "")]
   [InlineData("Title", "  ")]
   public void EmptyTitleOrBodyIsRefused(string title, string body) {
      var notification = new PushNotification { Title = title, Body = body };
      Assert.Throws<ArgumentException>(notification.Validate);
   }

   [Fact]
   public void TitleLongerThanTheLimitIsRefused() {
      var notification = Valid();
      notification.Title = new string('t', PushNotification.MaxTitleLength);
      notification.Validate();
      notification.Title += "t";
      Assert.Throws<ArgumentException>(notification.Validate);
   }

   [Fact]
   public void SourceLongerThanTheLimitIsRefused() {
      var notification = Valid();
      notification.Source = new string('s', PushNotification.MaxSourceLength);
      notification.Validate();
      notification.Source += "s";
      Assert.Throws<ArgumentException>(notification.Validate);
   }

   [Theory]
   [InlineData("from")]
   [InlineData("message_type")]
   [InlineData("collapse_key")]
   [InlineData("notification")]
   [InlineData("google.sent_time")]
   [InlineData("gcm.notification.title")]
   [InlineData("title")]
   [InlineData("body")]
   [InlineData("")]
   [InlineData(" ")]
   public void ReservedOrEmptyDataKeysAreRefused(string key) {
      var notification = Valid();
      notification.Data[key] = "x";
      Assert.Throws<ArgumentException>(notification.Validate);
   }

   [Theory]
   [InlineData("em.nav")]
   [InlineData("em.user")]
   [InlineData("em.custom")]
   public void DataKeysWithTheEnginePrefixAreRefused(string key) {
      var notification = Valid();
      notification.Data[key] = "x";
      var error = Assert.Throws<ArgumentException>(notification.Validate);
      Assert.Contains(PushDataKeys.EnginePrefix, error.Message);
   }

   [Theory]
   [InlineData("google.x", true)]
   [InlineData("gcm.x", true)]
   [InlineData("from", true)]
   [InlineData("fromage", false)]
   [InlineData("googlex", false)]
   public void ReservedKeysAreRecognised(string key, bool reserved) => Assert.Equal(reserved, PushNotification.IsReservedKey(key));

   [Fact]
   public void PayloadOverFourKilobytesIsRefusedAndAtTheLimitPasses() {
      var notification = Valid();
      var overhead = notification.PayloadBytes() + "pad".Length;
      notification.Data["pad"] = new string('x', PushNotification.MaxPayloadBytes - overhead);
      Assert.Equal(PushNotification.MaxPayloadBytes, notification.PayloadBytes());
      notification.Validate();

      notification.Data["pad"] += "x";
      Assert.Throws<ArgumentException>(notification.Validate);
   }

   [Fact]
   public void PayloadCountsUtf8Bytes() {
      var notification = Valid();
      var before = notification.PayloadBytes();
      notification.Body += "\u00e9"; // two bytes in UTF-8
      Assert.Equal(before + 2, notification.PayloadBytes());
   }

   [Fact]
   public void PayloadCarriesTheEngineKeysAndTheData() {
      var notification = Valid();
      notification.Navigation = "orders.editor";
      notification.NavigationArgument = "42";
      notification.Tag = "order-42";
      notification.Data["order"] = "42";
      var payload = notification.ToPayload("01JUSER0000000000000000000");
      Assert.Equal("Order approved", payload[PushDataKeys.Title]);
      Assert.Equal("Order 42 was approved.", payload[PushDataKeys.Body]);
      Assert.Equal("01JUSER0000000000000000000", payload[PushDataKeys.User]);
      Assert.Equal("orders.editor", payload[PushDataKeys.Navigation]);
      Assert.Equal("42", payload[PushDataKeys.Argument]);
      Assert.Equal("order-42", payload[PushDataKeys.Tag]);
      Assert.Equal("42", payload["order"]);

      var plain = Valid().ToPayload("u");
      Assert.False(plain.ContainsKey(PushDataKeys.Navigation));
      Assert.False(plain.ContainsKey(PushDataKeys.Argument));
      Assert.False(plain.ContainsKey(PushDataKeys.Tag));
   }
}
