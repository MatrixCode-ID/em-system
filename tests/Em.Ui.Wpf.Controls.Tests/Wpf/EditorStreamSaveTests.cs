using System.IO;
using System.Text;
using System.Windows.Threading;
using Em.Editing;
using Em.Controls.Sheet.Cells;
using Em.Controls.Sheet.IO;
using Em.Controls.Sheet.Model;
using Em.Ui.Wpf.Controls;
using Em.Controls.Write.IO;
using Em.Controls.Write.Model;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

public sealed class EditorStreamSaveTests
{
    [Fact]
    public Task Sheet_saves_an_xlsx_stream_that_opens_again() => SheetToolbarTests.OnSta(() =>
    {
        var cell = new CellAddress(2, 1);
        using var sheet = new MatrixSheet();
        Assert.True(sheet.Session.SetCell(cell, "42").Accepted);
        Assert.True(sheet.HasChanges);

        using var content = new MemoryStream();
        Pump(sheet.SaveAsync(content, "book.XLSX"));

        Assert.False(sheet.HasChanges);
        Assert.False(sheet.IsSaving);
        Assert.True(content.CanWrite);
        content.Position = 0;
        var reopened = SheetFiles.OpenXlsx(content).Workbook;
        Assert.Equal("42", reopened.Sheets[0][cell].Value.ToString());
    });

    [Fact]
    public Task Sheet_commits_a_pending_edit_before_saving() => SheetToolbarTests.OnSta(() =>
    {
        var cell = new CellAddress(0, 0);
        using var sheet = new MatrixSheet();
        sheet.BeginEdit(cell, "Pending");

        using var content = new MemoryStream();
        Pump(sheet.SaveAsync(content, "items.csv"));

        Assert.StartsWith("Pending", Encoding.UTF8.GetString(content.ToArray()).TrimStart('\uFEFF'));
        // CSV keeps only the active sheet's values, so it is an export and the changes stay marked.
        Assert.True(sheet.HasChanges);
    });

    [Fact]
    public Task Writer_saves_docx_and_pdf_to_streams_that_cannot_seek() => SheetToolbarTests.OnSta(() =>
    {
        using var write = new MatrixWriter();
        write.LoadDocument(WriteDocument.Create("Saved body"));
        Assert.False(write.HasChanges);
        Assert.True(write.Session.InsertText("x").Accepted);
        Assert.True(write.HasChanges);

        using var docx = new ForwardOnlyWriteStream();
        Pump(write.SaveAsync(docx, @"C:\files\letter.docx"));
        Assert.False(write.HasChanges);
        var reopened = WriteFiles.OpenDocx(new MemoryStream(docx.ToArray())).Document;
        var text = reopened.Sections.SelectMany(section => section.Blocks).OfType<WriteParagraph>()
            .SelectMany(paragraph => paragraph.Runs).Select(run => run.Text);
        Assert.Contains("Saved body", string.Concat(text));

        using var pdf = new ForwardOnlyWriteStream();
        Pump(write.SaveAsync(pdf, "letter.pdf"));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf.ToArray(), 0, 4));
    });

    [Fact]
    public Task Viewer_mode_saves_without_marking_changes() => SheetToolbarTests.OnSta(() =>
    {
        using var write = new MatrixWriter { Mode = EditorMode.Viewer };
        write.LoadDocument(WriteDocument.Create("Read only"));
        using var content = new MemoryStream();
        Pump(write.SaveAsync(content, "copy.docx"));
        Assert.True(content.Length > 0);
        Assert.False(write.HasChanges);
    });

    [Fact]
    public Task Unsupported_targets_are_rejected_before_writing() => SheetToolbarTests.OnSta(() =>
    {
        using var sheet = new MatrixSheet();
        using var write = new MatrixWriter();
        using var content = new MemoryStream();
        using var readOnly = new MemoryStream([], false);
        Assert.Throws<NotSupportedException>(() => { _ = sheet.SaveAsync(content, "letter.docx"); });
        Assert.Throws<NotSupportedException>(() => { _ = write.SaveAsync(content, "book.xlsx"); });
        Assert.Throws<ArgumentException>(() => { _ = sheet.SaveAsync(readOnly, "book.xlsx"); });
        Assert.Equal(0, content.Length);
        Assert.Equal(MatrixSheet.SaveFormats, sheet.SaveExtensions);
        Assert.Equal(MatrixWriter.SaveFormats, write.SaveExtensions);
        Assert.Contains(".pdf", MatrixSheet.SaveFormats);
    });

    [Fact]
    public Task Save_command_can_be_taken_over_by_the_host() => SheetToolbarTests.OnSta(() =>
    {
        using var sheet = new MatrixSheet();
        var requests = new List<bool>();
        sheet.SaveRequested += (_, args) =>
        {
            requests.Add(args.IsExport);
            args.Handled = true;
        };
        Assert.True(sheet.ExecuteCommand("save"));
        Assert.True(sheet.ExecuteCommand("export"));
        Assert.Equal([false, true], requests);
    });

    // Runs the dispatcher until the task finishes, so background writes can return to the UI thread.
    private static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!task.IsCompleted)
            Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private sealed class ForwardOnlyWriteStream : Stream
    {
        private readonly MemoryStream inner = new();
        public byte[] ToArray() => inner.ToArray();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
