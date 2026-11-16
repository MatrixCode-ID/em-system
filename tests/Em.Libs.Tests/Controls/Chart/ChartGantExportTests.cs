using System.IO;
using System.Text;
using Em.Controls.Chart;
using Em.Documents.Xlsx;
using Em.Documents.Model;
using Em.Controls.Grid.Export;
using Em.Controls.Gant;
using Xunit;

namespace Em.Libs.Tests.Controls.Chart;

public sealed class ChartGantExportTests
{
    [Fact]
    public async Task Chart_export_writes_all_input_points_and_quotes_categorical_labels()
    {
        var data = new ChartData(ChartAxisKind.Category,
            [new("a", "A, B", ChartSeriesKind.Line, [new("1", 0, 1.5, "West"), new("2", 0, null, "East")])]);
        var csv = await Write(ChartGantDocuments.ChartPoints(data));
        Assert.Contains("a,\"A, B\",1,West,1.5\r\n", csv);
        Assert.EndsWith("a,\"A, B\",2,East,\r\n", csv);
    }

    [Fact]
    public async Task Chart_export_appends_the_stack_group_when_any_series_is_stacked()
    {
        var data = new ChartData(ChartAxisKind.Numeric,
            [new("a", "A", ChartSeriesKind.Column, [new("1", 2, 3)]) { StackGroup = "load" },
             new("b", "B", ChartSeriesKind.Line, [new("1", 2, 4)])]);
        var csv = await Write(ChartGantDocuments.ChartPoints(data));
        Assert.StartsWith("SeriesId,Series,PointId,X,Value,StackGroup\r\n", csv);
        Assert.Contains("a,A,1,2,3,load\r\n", csv);
        Assert.EndsWith("b,B,1,2,4,\r\n", csv);
    }

    [Fact]
    public async Task Gant_export_writes_summary_spans_and_typed_dependencies()
    {
        var date = new DateOnly(2026, 11, 17);
        var project = new GantProject([new("P", "Plan", date, date),
            new("A", "Design", date, date.AddDays(3), .5, "P"),
            new("B", "Review", date.AddDays(4), date.AddDays(4), ParentId: "P")],
            [new("A", "B", GantLinkKind.FinishToStart, 1)]);
        var tasks = await Write(ChartGantDocuments.GantTasks(project));
        Assert.Contains("P,,Plan,2026-11-17,2026-11-21,4,Summary,\r\n", tasks);
        Assert.Contains("A,P,Design,2026-11-17,2026-11-20,3,Task,0.5\r\n", tasks);
        Assert.EndsWith("A,B,FinishToStart,1\r\n", await Write(ChartGantDocuments.GantDependencies(project)));
    }

    private static async Task<string> Write(Document document)
    {
        using var output = new MemoryStream();
        await new CsvDocumentWriter().WriteAsync(document, output);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
