using Em.Controls.Gant;
using Xunit;

namespace Em.Libs.Tests.Controls.Gant;

public sealed class GantProjectTests
{
    private static readonly DateOnly Start = new(2026, 11, 17);
    private static GantTask Task(string id, int start, int end, string? parent = null) =>
        new(id, id, Start.AddDays(start), Start.AddDays(end), ParentId: parent);

    [Fact]
    public void Collapse_retains_summary_span_and_input_order()
    {
        var project = new GantProject([Task("C", 3, 6, "B"), Task("root", -10, 20), Task("B", 0, 0, "root"),
            Task("D", 8, 8, "root"), Task("other", 1, 2)]);
        Assert.Equal(new[] { "root", "B", "C", "D", "other" }, project.Rows.Select(row => row.Task.Id));
        var visible = project.GetVisibleRows(new HashSet<string> { "root" });
        Assert.Equal(new[] { "root", "other" }, visible.Select(row => row.Task.Id));
        Assert.Equal(Start.AddDays(3), visible[0].Start);
        Assert.Equal(Start.AddDays(8), visible[0].Finish);
    }

    [Fact]
    public void Date_edits_preserve_task_identity_and_do_not_schedule_successors()
    {
        var project = new GantProject([Task("A", 0, 4), Task("B", 4, 9), Task("C", 9, 9)], [new("A", "B"), new("B", "C")]);
        Assert.False(project.TryProposeDates("A", Start, Start, out _));
        Assert.False(project.TryProposeDates("C", Start, Start.AddDays(1), out _));
        Assert.True(project.TryProposeDates("A", Start.AddDays(2), Start.AddDays(7), out var proposal));
        Assert.True(project.TryApply(proposal, out var edited));
        Assert.Equal(5, edited.Tasks[0].Duration);
        Assert.Equal(new GantLink("A", "B"), Assert.Single(edited.GetIncomingLinks("B")));
        Assert.Empty(edited.GetIncomingLinks("A"));
        Assert.Equal(Start.AddDays(4), edited.Tasks[1].Start);
        Assert.False(edited.TryApply(proposal, out _));
        Assert.True(project.TryProposeDates("C", Start.AddDays(10), Start.AddDays(10), out var milestone));
        Assert.True(milestone.After.IsMilestone);
    }

    [Fact]
    public void Unknown_and_cyclic_hierarchy_or_dependencies_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new GantProject([Task("A", 0, 1, "missing")]));
        Assert.Throws<ArgumentException>(() => new GantProject([Task("A", 0, 1, "B"), Task("B", 1, 2, "A")]));
        GantTask[] tasks = [Task("A", 0, 1), Task("B", 1, 2)];
        Assert.Throws<ArgumentException>(() => new GantProject(tasks, [new("A", "Missing")]));
        Assert.Throws<ArgumentException>(() => new GantProject(tasks, [new("A", "B"), new("B", "A", GantLinkKind.StartToFinish)]));
    }

    [Fact]
    public void Timeline_rounds_symmetrically_and_clamps_calendar_extremes()
    {
        var ruler = new GantTimeline(Start, 22.75);
        Assert.Equal(Start.AddDays(-19), ruler.DateAt(ruler.Position(Start.AddDays(-19))));
        Assert.Equal(Start.AddDays(1), ruler.DateAt(11.375));
        Assert.Equal(Start.AddDays(-1), ruler.DateAt(-11.375));
        Assert.Equal(DateOnly.MinValue, ruler.DateAt(double.MinValue));
        Assert.Equal(DateOnly.MaxValue, ruler.DateAt(double.MaxValue));
        Assert.Equal((1, 5), GantTimeline.VisibleRowRange(1000, 36, 100, 32));
        Assert.Equal((1000, 1000), GantTimeline.VisibleRowRange(1000, 1e50, 40, 32));
    }
}
