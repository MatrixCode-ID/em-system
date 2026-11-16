using System.Collections.Immutable;

namespace Em.Controls.Gant;

/// <summary>A task using calendar dates and a half-open interval for its duration.</summary>
/// <param name="Id">The stable task key.</param>
/// <param name="Name">The task name.</param>
/// <param name="Start">The inclusive start date.</param>
/// <param name="Finish">The exclusive finish date. Equal endpoints describe a milestone.</param>
/// <param name="Progress">The completion fraction from zero to one.</param>
/// <param name="ParentId">The optional key of the enclosing task.</param>
public sealed record GantTask(string Id, string Name, DateOnly Start, DateOnly Finish, double Progress = 0, string? ParentId = null)
{
    /// <summary>Gets the duration in calendar days.</summary>
    public int Duration => Finish.DayNumber - Start.DayNumber;

    /// <summary>Gets whether this task has no duration.</summary>
    public bool IsMilestone => Start == Finish;
}

/// <summary>Describes the endpoints joined by a dependency.</summary>
public enum GantLinkKind
{
    /// <summary>Predecessor finish to successor start.</summary>
    FinishToStart,
    /// <summary>Predecessor start to successor start.</summary>
    StartToStart,
    /// <summary>Predecessor finish to successor finish.</summary>
    FinishToFinish,
    /// <summary>Predecessor start to successor finish.</summary>
    StartToFinish
}

/// <summary>A directed task relationship and optional descriptive lag in calendar days.</summary>
/// <param name="PredecessorId">The upstream task key.</param>
/// <param name="SuccessorId">The downstream task key.</param>
/// <param name="Kind">The connected endpoints.</param>
/// <param name="LagDays">The documented lag, displayed as relationship metadata.</param>
public readonly record struct GantLink(string PredecessorId, string SuccessorId, GantLinkKind Kind = GantLinkKind.FinishToStart, int LagDays = 0);

/// <summary>A flattened hierarchy row with its derived display dates.</summary>
/// <param name="Task">The original task.</param>
/// <param name="Depth">The zero-based indentation level.</param>
/// <param name="IsSummary">Whether this row has children.</param>
/// <param name="Start">The task or summary start date.</param>
/// <param name="Finish">The task or summary finish date.</param>
public readonly record struct GantRow(GantTask Task, int Depth, bool IsSummary, DateOnly Start, DateOnly Finish);

/// <summary>A validated date edit against a specific task snapshot.</summary>
/// <param name="Before">The task as it was when the proposal was created.</param>
/// <param name="After">The same task with changed dates.</param>
public readonly record struct GantDateEdit(GantTask Before, GantTask After);

/// <summary>An immutable validated task hierarchy and relationship graph.</summary>
public sealed class GantProject
{
    private readonly Dictionary<string, int> indices;
    private readonly List<int>?[] children;
    private readonly ImmutableArray<GantRow> hierarchy;
    private readonly ImmutableArray<int> subtreeEnds;
    private readonly bool[] summaries;
    private readonly Dictionary<string, ImmutableArray<GantLink>> incoming;
    private ImmutableArray<GantRow> leaves;

    /// <summary>Validates tasks and links and prepares deterministic depth-first display order.</summary>
    public GantProject(IEnumerable<GantTask> tasks, IEnumerable<GantLink>? links = null)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        Tasks = tasks.ToImmutableArray();
        Links = links?.ToImmutableArray() ?? [];
        indices = new(Tasks.Length, StringComparer.Ordinal);
        children = new List<int>?[Tasks.Length];
        summaries = new bool[Tasks.Length];
        for (int i = 0; i < Tasks.Length; i++)
        {
            var task = Tasks[i];
            if (task is null || string.IsNullOrWhiteSpace(task.Id) || !indices.TryAdd(task.Id, i) ||
                task.Name is null || task.Start > task.Finish ||
                !double.IsFinite(task.Progress) || task.Progress is < 0 or > 1)
                throw new ArgumentException($"Invalid or duplicate Gant task at position {i}.", nameof(tasks));
        }

        var roots = new List<int>();
        for (int i = 0; i < Tasks.Length; i++)
        {
            if (Tasks[i].ParentId is not { } key)
                roots.Add(i);
            else
            {
                if (!indices.TryGetValue(key, out int parent))
                    throw new ArgumentException($"Unknown task parent: {key}.", nameof(tasks));
                (children[parent] ??= []).Add(i);
                summaries[parent] = true;
            }
        }
        (hierarchy, subtreeEnds) = BuildHierarchy(roots);
        if (hierarchy.Length != Tasks.Length)
            throw new ArgumentException("The task hierarchy contains a cycle.", nameof(tasks));
        ValidateLinks();
        incoming = Links.GroupBy(link => link.SuccessorId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToImmutableArray(), StringComparer.Ordinal);
    }

    /// <summary>Gets the original tasks in input order.</summary>
    public ImmutableArray<GantTask> Tasks { get; }

    /// <summary>Gets the validated dependency edges in input order.</summary>
    public ImmutableArray<GantLink> Links { get; }

    /// <summary>Returns links that terminate at the specified task, in original link order.</summary>
    public ImmutableArray<GantLink> GetIncomingLinks(string taskId) =>
        incoming.TryGetValue(taskId, out var links) ? links : [];

    /// <summary>Gets all flattened rows in tree order, ignoring expansion state.</summary>
    public ImmutableArray<GantRow> Rows => hierarchy;

    /// <summary>Gets the rows without children in tree order, ignoring expansion state. Total summaries use these rows.</summary>
    public ImmutableArray<GantRow> LeafRows => leaves.IsDefault ? leaves = [.. hierarchy.Where(row => !row.IsSummary)] : leaves;

    /// <summary>Builds visible rows. Collapsed branches retain their derived summary spans.</summary>
    public ImmutableArray<GantRow> GetVisibleRows(IReadOnlySet<string>? collapsed = null)
    {
        if (collapsed is null || collapsed.Count == 0)
            return hierarchy;
        var rows = ImmutableArray.CreateBuilder<GantRow>();
        for (int i = 0; i < hierarchy.Length;)
        {
            var row = hierarchy[i];
            rows.Add(row);
            i = row.IsSummary && collapsed.Contains(row.Task.Id) ? subtreeEnds[i] : i + 1;
        }
        return rows.ToImmutable();
    }

    /// <summary>Checks a date change for a leaf task while preserving its milestone status.</summary>
    public bool TryProposeDates(string id, DateOnly start, DateOnly finish, out GantDateEdit edit)
    {
        edit = default;
        if (id is null || !indices.TryGetValue(id, out int index) || summaries[index] || start > finish)
            return false;
        var task = Tasks[index];
        if (task.IsMilestone != (start == finish) || (start == task.Start && finish == task.Finish))
            return false;
        edit = new(task, task with { Start = start, Finish = finish });
        return true;
    }

    /// <summary>Applies a date edit to an unchanged source task and returns the validated snapshot.</summary>
    public bool TryApply(GantDateEdit edit, out GantProject result)
    {
        result = this;
        if (edit.Before is null || edit.After is null || !TryProposeDates(edit.Before.Id, edit.After.Start, edit.After.Finish, out var current) ||
            edit != current)
            return false;
        result = new(Tasks.SetItem(indices[edit.Before.Id], edit.After), Links);
        return true;
    }

    private (ImmutableArray<GantRow>, ImmutableArray<int>) BuildHierarchy(List<int> roots)
    {
        var rows = ImmutableArray.CreateBuilder<GantRow>(Tasks.Length);
        var ends = ImmutableArray.CreateBuilder<int>(Tasks.Length);
        var stack = new Stack<(int Index, int Depth, int Row)>();
        for (int i = roots.Count - 1; i >= 0; i--)
            stack.Push((roots[i], 0, -1));
        while (stack.TryPop(out var entry))
        {
            if (entry.Row >= 0)
            {
                var row = rows[entry.Row];
                DateOnly start = DateOnly.MaxValue, finish = DateOnly.MinValue;
                for (int i = entry.Row + 1; i < rows.Count; i = ends[i])
                {
                    if (rows[i].Start < start) start = rows[i].Start;
                    if (rows[i].Finish > finish) finish = rows[i].Finish;
                }
                rows[entry.Row] = row with { Start = start, Finish = finish };
                ends[entry.Row] = rows.Count;
                continue;
            }

            var task = Tasks[entry.Index];
            int current = rows.Count;
            var descendants = children[entry.Index];
            rows.Add(new(task, entry.Depth, descendants is not null, task.Start, task.Finish));
            ends.Add(current + 1);
            if (descendants is null)
                continue;
            stack.Push((entry.Index, entry.Depth, current));
            for (int i = descendants.Count - 1; i >= 0; i--)
                stack.Push((descendants[i], entry.Depth + 1, -1));
        }
        return (rows.ToImmutable(), ends.ToImmutable());
    }

    private void ValidateLinks()
    {
        if (Links.IsEmpty)
            return;
        var degrees = new int[Tasks.Length];
        var edges = new List<int>?[Tasks.Length];
        var seen = new HashSet<(int, int, GantLinkKind)>();
        foreach (var link in Links)
        {
            if (link.PredecessorId is null || link.SuccessorId is null ||
                !indices.TryGetValue(link.PredecessorId, out int predecessor) ||
                !indices.TryGetValue(link.SuccessorId, out int successor) ||
                predecessor == successor || !Enum.IsDefined(link.Kind) || !seen.Add((predecessor, successor, link.Kind)))
                throw new ArgumentException("A Gant link has invalid endpoints, an invalid kind, or is a duplicate.", nameof(Links));

            (edges[predecessor] ??= []).Add(successor);
            degrees[successor]++;
        }

        var queue = new Queue<int>();
        for (int i = 0; i < degrees.Length; i++)
            if (degrees[i] == 0)
                queue.Enqueue(i);
        int visited = 0;
        while (queue.TryDequeue(out int node))
        {
            visited++;
            if (edges[node] is not { } successors)
                continue;
            foreach (int successor in successors)
                if (--degrees[successor] == 0)
                    queue.Enqueue(successor);
        }
        if (visited != Tasks.Length)
            throw new ArgumentException("The dependency graph contains a cycle.", nameof(Links));
    }
}
