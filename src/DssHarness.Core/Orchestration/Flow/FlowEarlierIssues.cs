using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The issues every other run of the repository kept with what was decided of each: each run's own list, read once and again
/// only where its file stands otherwise, and, for an id, the list of the one run it names alone.
/// </summary>
/// <param name="store">Reads a run's records.</param>
/// <param name="fileSystem">Says how a list's file stands.</param>
/// <param name="repository">The repository.</param>
/// <param name="run">The run that asks, whose own list is not among them.</param>
public sealed class FlowEarlierIssues(OrchestrationStore store, IFileSystem fileSystem, HarnessLayout repository, string run)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, OrchestratorLayout> _runs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (FileStanding? Standing, IReadOnlyList<FlowEarlierIssue> Issues)> _read = new(StringComparer.Ordinal);

    /// <summary>All of them, in the order of the runs' names. A run whose list cannot be read says so in its place.</summary>
    public IReadOnlyList<FlowEarlierIssue> All()
    {
        lock (_gate)
        {
            return [.. Listed().SelectMany(Of)];
        }
    }

    /// <summary>The one <paramref name="id"/> names (<see cref="FlowEarlierIssue.Id"/>); null where its run kept none by it, or no run is named so.</summary>
    /// <param name="id">The id.</param>
    public FlowEarlierIssue? Named(string id)
    {
        var name = FlowEarlierIssue.RunOf(id);

        lock (_gate)
        {
            // A run is one the repository lists, never a path made of what an answer says.
            return name == run || (!_runs.ContainsKey(name) && !Listed().Any(listed => listed.Name == name))
                ? null
                : Of(_runs[name]).FirstOrDefault(earlier => earlier.Id == id);
        }
    }

    private List<OrchestratorLayout> Listed()
    {
        var listed = Work.Each(store.Orchestrators(repository)).Where(other => other.Name != run).ToList();
        _runs.Clear();

        foreach (var other in listed)
        {
            _runs[other.Name] = other;
        }

        return listed;
    }

    private IReadOnlyList<FlowEarlierIssue> Of(OrchestratorLayout other)
    {
        try
        {
            var standing = fileSystem.StandingOf(other.PreExistingIssuesFile);

            if (_read.TryGetValue(other.Name, out var held) && held.Standing == standing)
            {
                return held.Issues;
            }

            Work.Step();
            IReadOnlyList<FlowEarlierIssue> issues = [.. (store.ReadPreExistingIssues(other)?.Issues ?? []).Where(issue => issue.Decided is not null).Select(issue => new FlowEarlierIssue(other.Name, issue))];
            _read[other.Name] = (standing, issues);
            return issues;
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            return [new FlowEarlierIssue(other.Name, null, unread.Message)];
        }
    }
}
