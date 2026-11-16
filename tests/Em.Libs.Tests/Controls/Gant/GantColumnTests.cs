using System.Globalization;
using Em.Controls.Gant;
using Xunit;

namespace Em.Libs.Tests.Controls.Gant;

public sealed class GantColumnTests
{
    private static readonly DateOnly Start = new(2026, 11, 17);
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static GantProject Project() => new([
        new("root", "Root", Start, Start),
        new("a", "A", Start, Start.AddDays(3), .5, "root"),
        new("b", "B", Start.AddDays(3), Start.AddDays(5), 1, "root"),
        new("m", "M", Start.AddDays(6), Start.AddDays(6), ParentId: "root"),
        new("other", "Other", Start.AddDays(1), Start.AddDays(2))]);

    [Fact]
    public void Built_in_columns_format_rows_and_use_an_inclusive_finish()
    {
        var project = Project();
        var root = project.Rows[0];
        var a = project.Rows[1];
        var milestone = project.Rows[3];
        Assert.Equal("2026-11-17", GantColumn.Start(format: "yyyy-MM-dd", culture: Invariant).GetText(a));
        Assert.Equal("2026-11-19", GantColumn.Finish(format: "yyyy-MM-dd", culture: Invariant).GetText(a));
        Assert.Equal(Start.AddDays(6), GantColumn.InclusiveFinish(milestone));
        Assert.Equal("2026-11-22", GantColumn.Finish(format: "yyyy-MM-dd", culture: Invariant).GetText(root));
        Assert.Equal("3", GantColumn.Duration(culture: Invariant).GetText(a));
        Assert.Equal("6", GantColumn.Duration(culture: Invariant).GetText(root));
        Assert.Equal("50 %", GantColumn.Progress(culture: Invariant).GetText(a));
        Assert.Null(GantColumn.Progress(culture: Invariant).GetText(root));
        Assert.Equal(GantColumnAlignment.Right, GantColumn.Duration().Alignment);
        Assert.Equal("Due", GantColumn.Finish("Due").Header);
    }

    [Fact]
    public void Summaries_receive_every_leaf_row_and_widths_have_a_minimum()
    {
        var project = Project();
        Assert.Equal(new[] { "a", "b", "m", "other" }, project.LeafRows.Select(row => row.Task.Id));
        var days = GantColumn.Duration(culture: Invariant) with
        {
            Summary = rows => rows.Sum(row => row.Finish.DayNumber - row.Start.DayNumber).ToString(Invariant)
        };
        Assert.Equal("6", days.GetSummary(project.LeafRows));
        Assert.Null(GantColumn.Start().GetSummary(project.LeafRows));
        Assert.Equal(GantColumn.MinWidth, new GantColumn("Narrow", 2, _ => null).Width);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GantColumn("Bad", double.NaN, _ => null));
        Assert.Throws<ArgumentNullException>(() => new GantColumn("Bad", 40, null!));
    }
}
