using System.Text;
using Em.Documents.Pdf;
using Xunit;

namespace Em.Libs.Tests.Documents;

public sealed class PdfOrganizeTests
{
    private static PdfDocument Four() =>
        PdfDocument.Open(PdfMerger.Merge([
            PdfFixture.Classic(PdfFixture.TwoPages("A", 101, 102)),
            PdfFixture.Compressed(PdfFixture.TwoPages("B", 103, 104))
        ]));

    private static double[] Widths(PdfDocument document) => [.. document.GetPages().Select(p => p.Width)];

    [Fact]
    public void Deleted_pages_and_their_content_are_not_saved()
    {
        var document = Four();
        document.DeletePages(1, 2);
        Assert.Equal([101d, 104], Widths(document));
        byte[] saved = document.ToArray();
        string text = Encoding.Latin1.GetString(saved);
        Assert.Contains("(A-1)", text);
        Assert.DoesNotContain("(A-2)", text);
        Assert.DoesNotContain("(B-1)", text);
        Assert.Equal([101d, 104], Widths(PdfDocument.Open(saved)));
        Assert.Throws<InvalidOperationException>(() => document.DeletePages(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.DeletePages(5));
    }

    [Fact]
    public void Moved_pages_keep_their_relative_order()
    {
        var document = Four();
        document.MovePages(0, 3, 2);
        Assert.Equal([103d, 104, 101, 102], Widths(document));
        document.MovePages(10, 0);
        Assert.Equal([104d, 101, 102, 103], Widths(document));
        Assert.Equal([104d, 101, 102, 103], Widths(PdfDocument.Open(document.ToArray())));
    }

    [Fact]
    public void Rotation_adds_to_the_current_and_inherited_rotation()
    {
        var document = Four();
        document.RotatePages(90, 0, 1);
        document.RotatePages(-180, 1);
        Assert.Equal([90, 0, 0, 90], document.GetPages().Select(p => p.Rotation));
        Assert.Equal(500, document.GetPage(0).DisplayWidth);
        Assert.Throws<ArgumentException>(() => document.RotatePages(45, 0));
        Assert.Equal([90, 0, 0, 90], PdfDocument.Open(document.ToArray()).GetPages().Select(p => p.Rotation));
    }

    [Fact]
    public void Blank_pages_are_inserted_with_their_size()
    {
        var document = Four();
        document.InsertBlankPage(0, 595, 842);
        document.InsertBlankPage(document.PageCount, 612, 792);
        Assert.Equal([595d, 101, 102, 103, 104, 612], Widths(document));
        var reopened = PdfDocument.Open(document.ToArray());
        Assert.Equal(new PdfRectangle(0, 0, 595, 842), reopened.GetPage(0).MediaBox);
        Assert.Throws<ArgumentOutOfRangeException>(() => document.InsertBlankPage(99, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.InsertBlankPage(0, 0, 10));
    }

    [Fact]
    public void Pages_can_be_duplicated_and_inserted_from_the_same_document()
    {
        var document = Four();
        document.ImportPages(document, [0, 0], 2);
        Assert.Equal([101d, 102, 101, 101, 103, 104], Widths(document));
        Assert.Equal(6, PdfDocument.Open(document.ToArray()).PageCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => document.ImportPages(document, [9], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.ImportPages(document, [0], 99));
    }
}
