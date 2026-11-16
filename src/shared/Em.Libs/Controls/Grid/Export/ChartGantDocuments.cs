using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using Em.Controls.Chart;
using Em.Documents.Model;
using Em.Controls.Gant;

namespace Em.Controls.Grid.Export;

/// <summary>Projects chart and Gant snapshots into the shared tabular document writers.</summary>
public static class ChartGantDocuments
{
    /// <summary>Exports every source chart point in input order, including missing values.</summary>
    public static Document ChartPoints(ChartData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        string argument = data.ArgumentKind switch
        {
            ChartAxisKind.Numeric => "X",
            ChartAxisKind.Category => "Category",
            _ => "UtcSeconds"
        };
        bool stacked = !data.StackGroups.IsEmpty;
        ImmutableArray<string> headers = stacked
            ? ["SeriesId", "Series", "PointId", argument, "Value", "StackGroup"]
            : ["SeriesId", "Series", "PointId", argument, "Value"];
        return Table("Chart points", headers, Rows);

        async IAsyncEnumerable<DocumentRow> Rows([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var series in data.Series)
                foreach (var point in series.Points)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ImmutableArray<DocumentCell> cells = [DocumentCell.Text(series.Id), DocumentCell.Text(series.Title), DocumentCell.Text(point.Id),
                        DocumentCell.Text(data.ArgumentKind == ChartAxisKind.Category ? point.Category : Invariant(point.X)),
                        DocumentCell.Text(point.Y is { } value ? Invariant(value) : null)];
                    yield return new(stacked ? cells.Add(DocumentCell.Text(series.StackGroup)) : cells);
                }
            await Task.CompletedTask.ConfigureAwait(false);
        }
    }

    /// <summary>Exports the entire task outline using displayed summary spans and ISO calendar dates.</summary>
    public static Document GantTasks(GantProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Table("Gantt tasks", ["Id", "ParentId", "Task", "Start", "FinishExclusive", "DurationDays", "Kind", "Progress"], Rows);

        async IAsyncEnumerable<DocumentRow> Rows([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var row in project.Rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var task = row.Task;
                yield return new([DocumentCell.Text(task.Id), DocumentCell.Text(task.ParentId), DocumentCell.Text(task.Name),
                    DocumentCell.Date(row.Start, row.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    DocumentCell.Date(row.Finish, row.Finish.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    DocumentCell.Number(row.Finish.DayNumber - row.Start.DayNumber),
                    DocumentCell.Text(row.IsSummary ? "Summary" : task.IsMilestone ? "Milestone" : "Task"),
                    DocumentCell.Text(row.IsSummary ? null : Invariant(task.Progress))], OutlineLevel: row.Depth);
            }
            await Task.CompletedTask.ConfigureAwait(false);
        }
    }

    /// <summary>Exports all typed dependency links with the recorded calendar-day lag.</summary>
    public static Document GantDependencies(GantProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Table("Gantt dependencies", ["PredecessorId", "SuccessorId", "Kind", "LagDays"], Rows);

        async IAsyncEnumerable<DocumentRow> Rows([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var link in project.Links)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new([DocumentCell.Text(link.PredecessorId), DocumentCell.Text(link.SuccessorId),
                    DocumentCell.Text(link.Kind.ToString()), DocumentCell.Number(link.LagDays)]);
            }
            await Task.CompletedTask.ConfigureAwait(false);
        }
    }

    private static Document Table(string name, ImmutableArray<string> headers, Func<CancellationToken, IAsyncEnumerable<DocumentRow>> open) =>
        new(name, [new(new(), [new DocumentTable(headers.Select(header => new DocumentColumn(header, 82)).ToImmutableArray(), open, SheetName: name)])]);

    private static string Invariant(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
