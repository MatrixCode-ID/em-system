using System.Collections.Immutable;
using System.IO;
using System.Text;
using Em.Controls.Write.Editing;
using Em.Controls.Write.IO;
using Em.Controls.Write.Model;
using Xunit;

namespace Em.Libs.Tests.Controls.Write;

public sealed class WriteRtfTests
{
    private const string Sample = """
        {\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\froman\fcharset0 Times New Roman;}{\f1\fswiss\fcharset0 Arial;}}
        {\colortbl ;\red255\green0\blue0;\red0\green0\blue255;}
        {\*\generator Sample writer;}\paperw11906\paperh16838\margl1440\margr1440\margt1080\margb1080
        \pard\qc\f1\fs32\b Title\b0\par
        \pard\ql\li720\sa120\f0\fs24 Plain {\i italic} {\ul under} {\strike gone} \cf1 red\cf0  and {\highlight2 marked} caf\'e9 \u8364?.\par
        \pard\qr x{\super 2}\line next\tab tab\par
        {\*\listtable{\list\listtemplateid1{\listlevel\levelnfc23\levelstartat1{\leveltext\'01\u8226 ?;}{\levelnumbers;}}\listid10}
        {\list\listtemplateid2{\listlevel\levelnfc0\levelstartat3{\leveltext\'02\'00.;}{\levelnumbers\'01;}}\listid20}}
        {\*\listoverridetable{\listoverride\listid10\listoverridecount0\ls1}{\listoverride\listid20\listoverridecount0\ls2}}
        \pard\ls1{\listtext \'95\tab}Bullet one\par
        \pard\ls2{\listtext 3.\tab}Number three\par
        \trowd\trgaph108\clcbpat2\cellx2000\clvmgf\cellx4000\cellx6000
        \pard\intbl A1\cell \pard\intbl B1\cell \pard\intbl C1\cell \row
        \trowd\trgaph108\cellx2000\clvmrg\cellx4000\cellx6000
        \pard\intbl A2\cell \pard\intbl \cell \pard\intbl C2\cell \row
        \trowd\trgaph108\cellx4000\cellx6000
        \pard\intbl A3\cell \pard\intbl C3\cell \row
        \pard Page {\field{\*\fldinst PAGE}{\fldrslt 1}} of {\field{\*\fldinst {NUMPAGES}}{\fldrslt 2}}
        {\*\bkmkstart hidden}{\v secret}{\pict\pngblip\picw2\pich2\picwgoal300\pichgoal150 89504E47}\par
        }
        """;

    [Fact]
    public void Reader_maps_characters_paragraphs_lists_tables_fields_pictures_and_page()
    {
        var result = WriteFiles.ReadRtf(Sample);
        var section = Assert.Single(result.Document.Sections);
        Assert.Equal(794, section.Page.Width, 0);
        Assert.Equal(72, section.Page.Top, 0);

        var blocks = section.Blocks;
        var title = Assert.IsType<WriteParagraph>(blocks[0]);
        Assert.Equal("Title", title.Text);
        Assert.Equal(WriteAlignment.Center, title.Format!.Alignment);
        Assert.Equal("Arial", title.Runs[0].Format!.FontFamily);
        Assert.Equal(21.333, title.Runs[0].Format!.FontSize!.Value, 2);
        Assert.True(title.Runs[0].Format!.Bold);

        var plain = Assert.IsType<WriteParagraph>(blocks[1]);
        Assert.Equal("Plain italic under gone red and marked caf\u00E9 \u20AC.", plain.Text);
        Assert.Equal(48, plain.Format!.LeftIndent);
        Assert.Equal(8, plain.Format!.SpaceAfter);
        Assert.Contains(plain.Runs, run => run.Text == "italic" && run.Format!.Italic == true);
        Assert.Contains(plain.Runs, run => run.Text == "under" && run.Format!.Underline == true);
        Assert.Contains(plain.Runs, run => run.Text == "gone" && run.Format!.Strike == true);
        Assert.Contains(plain.Runs, run => run.Text == "red" && run.Format!.Color == 0xFF0000);
        Assert.Contains(plain.Runs, run => run.Text == "marked" && run.Format!.Highlight == 0x0000FF);
        Assert.Equal("Times New Roman", plain.Runs[0].Format!.FontFamily);

        var right = Assert.IsType<WriteParagraph>(blocks[2]);
        Assert.Equal(WriteAlignment.Right, right.Format!.Alignment);
        Assert.Equal("x2\nnext\ttab", right.Text);
        Assert.Contains(right.Runs, run => run.Text == "2" && run.Format!.Baseline == WriteBaseline.Superscript);

        var bullet = Assert.IsType<WriteParagraph>(blocks[3]);
        Assert.Equal("Bullet one", bullet.Text);
        Assert.Equal(WriteListKind.Bullet, result.Document.Numbering[bullet.NumberingId!.Value].Kind);
        var number = Assert.IsType<WriteParagraph>(blocks[4]);
        var numbering = result.Document.Numbering[number.NumberingId!.Value];
        Assert.Equal(WriteListKind.Decimal, numbering.Kind);
        Assert.Equal(3, numbering.Start);

        var table = Assert.IsType<WriteTable>(blocks[5]);
        Assert.Equal(3, table.ColumnWidths.Length);
        Assert.Equal(3, table.Rows.Length);
        Assert.Equal(0x0000FFu, table.Rows[0].Cells[0].Fill);
        Assert.Equal("B1", Assert.IsType<WriteParagraph>(table.Rows[0].Cells[1].Blocks[0]).Text);
        Assert.Equal(2, table.Rows[0].Cells[1].RowSpan);
        Assert.True(table.Rows[1].Cells[1].ContinuesMerge);
        Assert.Equal(2, table.Rows[2].Cells[0].ColumnSpan);
        Assert.Equal("C3", Assert.IsType<WriteParagraph>(table.Rows[2].Cells[1].Blocks[0]).Text);

        var last = Assert.IsType<WriteParagraph>(blocks[6]);
        Assert.Equal(WriteField.Page, last.Runs.Single(run => run.Field == WriteField.Page).Field);
        Assert.Contains(last.Runs, run => run.Field == WriteField.PageCount);
        Assert.DoesNotContain("secret", last.Text, StringComparison.Ordinal);
        var image = last.Runs.Single(run => run.Image is not null).Image!;
        Assert.Equal("image/png", image.ContentType);
        Assert.Equal(20, image.Width, 1);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, image.Bytes.ToArray());
    }

    [Fact]
    public void Round_trip_keeps_text_formatting_lists_tables_and_pictures()
    {
        var first = WriteFiles.ReadRtf(Sample).Document;
        string written = WriteFiles.WriteRtf(first);
        Assert.StartsWith(@"{\rtf1", written, StringComparison.Ordinal);
        Assert.All(written, c => Assert.True(c < 128));

        var second = WriteFiles.ReadRtf(written);
        var blocks = second.Document.Sections[0].Blocks;
        var expected = first.Sections[0].Blocks;
        Assert.Equal(string.Join(" || ", Texts(expected)), string.Join(" || ", Texts(blocks)));

        var plain = Assert.IsType<WriteParagraph>(blocks[1]);
        Assert.Contains(plain.Runs, run => run.Text == "italic" && run.Format!.Italic == true);
        Assert.Contains(plain.Runs, run => run.Text == "red" && run.Format!.Color == 0xFF0000);
        Assert.Contains(plain.Runs, run => run.Text == "marked" && run.Format!.Highlight == 0x0000FF);
        Assert.Equal(WriteAlignment.Center, Assert.IsType<WriteParagraph>(blocks[0]).Format!.Alignment);
        Assert.Equal(WriteListKind.Bullet,
            second.Document.Numbering[Assert.IsType<WriteParagraph>(blocks[3]).NumberingId!.Value].Kind);
        Assert.Equal(3, second.Document.Numbering[Assert.IsType<WriteParagraph>(blocks[4]).NumberingId!.Value].Start);
        var table = Assert.IsType<WriteTable>(blocks[5]);
        Assert.Equal(2, table.Rows[0].Cells[1].RowSpan);
        Assert.Equal(2, table.Rows[2].Cells[0].ColumnSpan);
        Assert.Equal(0x0000FFu, table.Rows[0].Cells[0].Fill);
        Assert.Contains(Assert.IsType<WriteParagraph>(blocks[6]).Runs, run => run.Image is { ContentType: "image/png" });
        Assert.Equal(794, second.Document.Sections[0].Page.Width, 0);
    }

    [Fact]
    public void Session_edits_survive_save_and_open_through_streams()
    {
        var session = new WriteSession(WriteDocument.Create("Hello {world}\\"));
        session.SelectAll();
        session.FormatCharacters(style => style with { Bold = true, FontFamily = "Courier New" });
        using var stream = new MemoryStream();
        WriteFiles.SaveRtf(session.Document, stream);
        stream.Position = 0;
        var opened = WriteFiles.OpenRtf(stream);
        var paragraph = Assert.IsType<WriteParagraph>(Assert.Single(opened.Document.Sections[0].Blocks));
        Assert.Equal("Hello {world}\\", paragraph.Text);
        Assert.All(paragraph.Runs, run => Assert.True(run.Format!.Bold));
        Assert.Equal("Courier New", paragraph.Runs[0].Format!.FontFamily);
    }

    [Fact]
    public void Plain_text_and_unknown_destinations_are_handled_with_warnings()
    {
        var plain = WriteFiles.ReadRtf("line one\nline two");
        Assert.Equal(2, plain.Document.Sections[0].Blocks.Length);
        Assert.NotEmpty(plain.Warnings);

        var skipped = WriteFiles.ReadRtf(@"{\rtf1\ansi{\footnote note}Body{\pict\wmetafile8 0102}\par}");
        Assert.Equal("Body", Assert.IsType<WriteParagraph>(skipped.Document.Sections[0].Blocks[0]).Text);
        Assert.Contains(skipped.Warnings, warning => warning.Contains("footnote", StringComparison.Ordinal));
        Assert.Contains(skipped.Warnings, warning => warning.Contains("wmetafile", StringComparison.Ordinal));
    }

    [Fact]
    public void Headers_footers_and_old_style_lists_are_read()
    {
        const string rtf = @"{\rtf1\ansi{\header\pard Head\par}{\footer\pard Foot {\field{\*\fldinst PAGE}{\fldrslt 1}}\par}" +
                           @"\pard{\pntext 1.\tab}{\*\pn\pnlvlbody\pndec\pnstart1}One\par" +
                           @"\pard{\pntext 2.\tab}{\*\pn\pnlvlbody\pndec\pnstart1}Two\par}";
        var document = WriteFiles.ReadRtf(rtf).Document;
        var section = document.Sections[0];
        Assert.Equal("Head", Assert.IsType<WriteParagraph>(section.Stories[WriteStory.Header][0]).Text);
        var footer = Assert.IsType<WriteParagraph>(section.Stories[WriteStory.Footer][0]);
        Assert.Contains(footer.Runs, run => run.Field == WriteField.Page);
        var one = Assert.IsType<WriteParagraph>(section.Blocks[0]);
        var two = Assert.IsType<WriteParagraph>(section.Blocks[1]);
        Assert.Equal("One", one.Text);
        Assert.Equal(one.NumberingId, two.NumberingId);
        Assert.Equal(WriteListKind.Decimal, document.Numbering[one.NumberingId!.Value].Kind);

        string written = WriteFiles.WriteRtf(document);
        var again = WriteFiles.ReadRtf(written).Document.Sections[0];
        Assert.Equal("Head", Assert.IsType<WriteParagraph>(again.Stories[WriteStory.Header][0]).Text);
        Assert.Equal(2, again.Blocks.OfType<WriteParagraph>().Count(paragraph => paragraph.NumberingId is not null));
    }

    private static ImmutableArray<string> Texts(ImmutableArray<WriteBlock> blocks) =>
    [
        .. blocks.Select(block => block switch
        {
            WriteParagraph paragraph => paragraph.Text,
            WriteTable table => string.Join("|", table.Rows.SelectMany(row => row.Cells)
                .Select(cell => string.Concat(cell.Blocks.OfType<WriteParagraph>().Select(item => item.Text)))),
            _ => block.GetType().Name
        })
    ];
}
