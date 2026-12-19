using System.Windows;
using Em.Ui.Wpf.Navigations;
using Em.Ui.Wpf.Shared.Pdf;

namespace Em.Ui.Wpf.Core.Tests;

public class PdfViewerLayoutTests
{
   private const double PointToDip = 96.0 / 72.0;

   // A4 in points: both sides are fractional, so rounding differences between layout and render would show.
   private static readonly Size A4 = new(595.28, 841.89);

   [Theory]
   [InlineData(1.0, 1.0)]
   [InlineData(0.67, 1.0)]
   [InlineData(1.1, 1.25)]
   [InlineData(1.33, 1.5)]
   [InlineData(2.5, 1.75)]
   [InlineData(0.9, 2.0)]
   public void ContentCoversExactlyTheRenderedBitmapPixels(double zoom, double deviceScale) {
      var page = new PdfPageVm(0, A4);
      var renderScale = zoom * PointToDip * deviceScale;

      page.Layout(zoom * PointToDip, deviceScale, 0);

      Assert.Equal(PdfiumDocument.DevicePixels(A4.Width, renderScale), page.ContentWidth * deviceScale, 6);
      Assert.Equal(PdfiumDocument.DevicePixels(A4.Height, renderScale), page.ContentHeight * deviceScale, 6);
   }

   [Fact]
   public void FrameSitsOutsideTheContent() {
      var page = new PdfPageVm(0, A4);

      page.Layout(PointToDip, 1.5, 16);

      Assert.Equal(page.ContentWidth + 2 * PdfPageVm.FrameThickness, page.Width, 6);
      Assert.Equal(page.ContentHeight + 2 * PdfPageVm.FrameThickness, page.Height, 6);
      Assert.Equal(16, page.Top);
   }

   [Theory]
   [InlineData(0.2, 1)]
   [InlineData(0.6, 1)]
   [InlineData(100.4, 100)]
   [InlineData(100.5, 100)]
   [InlineData(100.6, 101)]
   public void DevicePixelsRoundsToWholePixelsAndNeverZero(double points, int expected) =>
      Assert.Equal(expected, PdfiumDocument.DevicePixels(points, 1));
}
