using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using Em.Editing;
using Em.Ui.Wpf.Controls;
using Em.Controls.Write.Model;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

public sealed class WriteRtfBindingTests
{
    private sealed class Holder : INotifyPropertyChanged
    {
        private string? rtf;
        public event PropertyChangedEventHandler? PropertyChanged;
        public string? Rtf
        {
            get => rtf;
            set
            {
                rtf = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Name()));
            }
        }
        private static string Name([CallerMemberName] string name = "") => name;
    }

    [Fact]
    public Task RtfText_loads_bound_content_and_writes_edits_back() => SheetToolbarTests.OnSta(() =>
    {
        var holder = new Holder { Rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\pard\f0\fs24 Stored text\par}" };
        using var writer = new MatrixWriter();
        writer.SetBinding(MatrixWriter.RtfTextProperty, new Binding(nameof(Holder.Rtf)) { Source = holder });

        var paragraph = Assert.IsType<WriteParagraph>(writer.Session.Document.Sections[0].Blocks[0]);
        Assert.Equal("Stored text", paragraph.Text);
        Assert.False(writer.HasChanges);

        writer.Session.SelectAll();
        Assert.True(writer.Session.InsertText("Edited").Accepted);
        writer.FlushRtfText();
        Assert.Contains("Edited", holder.Rtf, StringComparison.Ordinal);
        Assert.StartsWith(@"{\rtf1", holder.Rtf, StringComparison.Ordinal);

        holder.Rtf = null;
        Assert.Equal("", Assert.IsType<WriteParagraph>(writer.Session.Document.Sections[0].Blocks[0]).Text);
        Assert.False(writer.HasChanges);
    });

    [Fact]
    public Task Viewer_mode_keeps_bound_content_read_only() => SheetToolbarTests.OnSta(() =>
    {
        using var writer = new MatrixWriter { Mode = EditorMode.Viewer, RtfText = @"{\rtf1\ansi Read only\par}" };
        Assert.False(writer.Session.InsertText("x").Accepted);
        Assert.Equal("Read only", Assert.IsType<WriteParagraph>(writer.Session.Document.Sections[0].Blocks[0]).Text);
    });
}
