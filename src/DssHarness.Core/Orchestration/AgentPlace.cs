using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// One agent's place in its run, as it stood at its name when it was asked: no link at the agents' directory or at the
/// agent's own, and what stands at the agent's name (<see cref="Kind"/>). The one owner of an agent's place by its name and
/// of every path of one agent's own - its directory, record, seed, shared bytes, anchor rows, applied rows, closure ledger,
/// steps, conversations, evidence, work and plans - and of the ask that makes one: none is made but by asking
/// (<see cref="OrchestratorLayout.AgentPlaceAt"/> for one agent by its name, <see cref="OrchestratorLayout.AgentPlacesIn"/>
/// for each agent the run's listing finds), so no reader or writer of one agent reaches a path of it without the ask, and a
/// link there has one answer everywhere: refused, naming the link and where it leads, nothing read, written, made or run
/// through it.
/// </summary>
public sealed class AgentPlace
{
    private readonly OrchestratorLayout _run;

    private AgentPlace(OrchestratorLayout run, string name, PathKind kind)
    {
        _run = run;
        Name = name;
        Kind = kind;
        Directory = DirectoryOf(run, name);
    }

    /// <summary>The agent's name.</summary>
    public string Name { get; }

    /// <summary>What stood at the agent's own place, no link: nothing, a directory or a file.</summary>
    public PathKind Kind { get; }

    /// <summary>Where the agent is kept, in its run's agents' directory.</summary>
    public string Directory { get; }

    /// <summary>The agent's record.</summary>
    public string RecordFile => Path.Combine(Directory, OrchestratorLayout.RecordFileName);

    /// <summary>The agent's seed.</summary>
    public string SeedFile => Path.Combine(Directory, OrchestratorLayout.SeedFileName);

    /// <summary>Where the bytes of the files the agent shares with the main tree are kept, one file for each digest its seed records.</summary>
    public string SharedDirectory => Path.Combine(Directory, OrchestratorLayout.SharedDirectoryName);

    /// <summary>Where the agent files its anchor rows.</summary>
    public string RowsDirectory => Path.Combine(Directory, OrchestratorLayout.RowsDirectoryName);

    /// <summary>The rows the agent's folds applied, each as declared then.</summary>
    public string AppliedRowsFile => Path.Combine(Directory, OrchestratorLayout.AppliedRowsFileName);

    /// <summary>The issues the agent filed, changed or closed through its issue tools, each beside the row it is kept as.</summary>
    public string IssuesFile => Path.Combine(Directory, OrchestratorLayout.IssuesFileName);

    /// <summary>The closure ledger of the agent's item: how often each of its classes a review reopened.</summary>
    public string ClosureLedgerFile => Path.Combine(Directory, OrchestratorLayout.ClosureLedgerFileName);

    /// <summary>
    /// Where the steps the agent runs are kept - every reason step, and every step that names it with <c>in</c> or
    /// <c>of</c> - one directory for each.
    /// </summary>
    public string StepsDirectory => Path.Combine(Directory, OrchestratorLayout.StepsDirectoryName);

    /// <summary>
    /// Where the conversations the agent holds with an API client are kept, one directory for each
    /// (<see cref="OrchestratorLayout.SessionDirectoryIn"/>). A Claude Code launch has none: a conversation cannot be handed to it.
    /// </summary>
    public string SessionsDirectory => Path.Combine(Directory, OrchestratorLayout.SessionsDirectoryName);

    /// <summary>Where the agent's evidence is kept when it is deleted.</summary>
    public string EvidenceDirectory => Path.Combine(Directory, OrchestratorLayout.EvidenceDirectoryName);

    /// <summary>Where the agent keeps its scratch and task files, in its run's work directory.</summary>
    public string WorkDirectory => Path.Combine(_run.WorkRoot, Name);

    /// <summary>Where the agent's plans are kept, among its run's.</summary>
    public string PlansDirectory => Path.Combine(_run.Directory, OrchestratorLayout.PlansDirectoryName, Name);

    /// <summary>The kept bytes of a file the agent shares: a file named by their SHA-256, as its seed records it.</summary>
    /// <param name="digest">The SHA-256 its seed records for the file.</param>
    public string SharedFile(string digest) => Path.Combine(SharedDirectory, digest);

    /// <summary>One keeping of the agent's evidence, named <paramref name="keeping"/>.</summary>
    /// <param name="keeping">The keeping's name, as <see cref="OrchestratorLayout.KeptEvidence(string)"/> gives it or the directory is called.</param>
    public string KeptEvidence(string keeping) => Path.Combine(Directory, keeping.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// The place of <paramref name="agent"/> of <paramref name="run"/>, asked at its names (<see cref="LookedFiles.KindAtName"/>):
    /// the agents' directory first, then the agent's own in it. A link at either is no agent's place, wherever it leads, to
    /// nothing too - another orchestrator's agent among what it leads to - so it is refused (<see cref="ThroughALink"/>).
    /// </summary>
    /// <exception cref="HarnessException">
    /// A link stands at the agents' directory or at the agent's (<see cref="HarnessExit.Refused"/>), the place carried where the
    /// link's end cannot be told past one (<see cref="HarnessException.Untold"/>); or what stands at one could not be told, in
    /// that failure's code (<see cref="KnownCauses.UnplacedInOtherWords"/>).
    /// </exception>
    internal static AgentPlace At(OrchestratorLayout run, IFileSystem fileSystem, string agent)
    {
        var (place, behind) = AtOrBehind(run, fileSystem, agent);
        return place ?? throw behind!;
    }

    /// <summary>
    /// The place of <paramref name="agent"/> of <paramref name="run"/>, asked as <see cref="At"/> asks it; or, where a link
    /// stands at the agents' directory or at the agent's, no place and that link's refusal in its stead
    /// (<see cref="ThroughALink"/>), whose end cannot be told too, for a reader that only names or lists what is kept there to
    /// say as behind the link, nothing looked at through it (<see cref="OrchestratorLayout.InstanceNamed"/>).
    /// </summary>
    /// <exception cref="HarnessException">What stands at one could not be told, in that failure's code (<see cref="KnownCauses.UnplacedInOtherWords"/>).</exception>
    internal static (AgentPlace? Place, HarnessException? Behind) AtOrBehind(OrchestratorLayout run, IFileSystem fileSystem, string agent)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);

        string? link;
        AgentPlace? place;

        try
        {
            (link, place) = Asked(run, fileSystem, agent);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(
                ex,
                why => $"What stands at the place of agent '{agent}' of '{run.Name}', '{ReportText.Printable(DirectoryOf(run, agent))}', could not be told: {why}");
        }

        return link is not null ? (null, ThroughALink(run, fileSystem, link)) : (place, null);
    }

    /// <summary>
    /// The link that stands now where none did as this place was made, at the agents' directory or at the agent's own: asked
    /// again right before what is removed or written by a place taken earlier; null where none stands there.
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <exception cref="IOException">A name could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look.</exception>
    internal string? LinkNow(IFileSystem fileSystem) => Asked(_run, fileSystem, Name).Link;

    /// <summary>The refusal of the link that stands now where none did as this place was made (<see cref="LinkNow"/>), or null.</summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <exception cref="IOException">A name could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look.</exception>
    internal HarnessException? BehindNow(IFileSystem fileSystem) => LinkNow(fileSystem) is { } link ? ThroughALink(_run, fileSystem, link) : null;

    /// <summary>
    /// Every place of <paramref name="run"/>'s agents, each entry of the agents' directory asked at its name as one agent's
    /// place is (<see cref="Named"/>): see <see cref="OrchestratorLayout.AgentPlacesIn"/>.
    /// </summary>
    /// <exception cref="IOException">A name could not be looked at, or the directory listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look, or list.</exception>
    internal static AgentPlaces AllIn(OrchestratorLayout run, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (AgentsLink(run, fileSystem) is { } link)
        {
            return new(null, link, [], []);
        }

        if (!fileSystem.IsDirectoryOrUnlooked(run.AgentsDirectory))
        {
            return new(null, null, [], []);
        }

        var agents = new List<AgentPlace>();
        var links = new List<string>();

        // Every entry, a link to nothing among them, which no listing of directories alone gives on Linux and macOS.
        var names = fileSystem.EnumerateDirectories(run.AgentsDirectory)
            .Concat(fileSystem.EnumerateFiles(run.AgentsDirectory, recursive: false))
            .Select(entry => Path.GetFileName(Path.TrimEndingDirectorySeparator(entry)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        foreach (var name in names)
        {
            switch (Named(run, fileSystem, name))
            {
                case { Link: { } named }:
                    links.Add(named);
                    break;
                case { Place: { Kind: PathKind.Directory } place }:
                    agents.Add(place);
                    break;
            }
        }

        return new(run.AgentsDirectory, null, agents, links);
    }

    /// <summary>
    /// The refusal of what would reach an agent of <paramref name="run"/> through <paramref name="link"/>, naming it and where it
    /// leads - or the place its end cannot be told past, which the refusal then carries (<see cref="HarnessException.Untold"/>):
    /// a link stands there wherever it leads, so whoever only names what is behind it goes on in these words, and whoever would
    /// open it ends 13 on them, the place named and carried.
    /// </summary>
    internal static HarnessException ThroughALink(OrchestratorLayout run, IFileSystem fileSystem, string link)
    {
        try
        {
            return new(HarnessExit.Refused, Said(WorktreeInspector.SaidLink(fileSystem, link)));
        }
        catch (UntoldPathException untold)
        {
            return KnownCauses.InOtherWords(untold, _ => Said($"a link, and where it leads {untold.Past}"));
        }

        string Said(string leads)
            => $"No agent of '{run.Name}' is reached through a link: '{ReportText.Printable(link)}' is {leads}. Nothing was read, "
                + "written or run through it; remove the link, or put the agent's directory back in its place.";
    }

    /// <summary>
    /// The one ask of one agent's place: the link at the agents' directory, or the agent's own name in it
    /// (<see cref="Named"/>). A look that fails is raised as it came.
    /// </summary>
    private static (string? Link, AgentPlace? Place) Asked(OrchestratorLayout run, IFileSystem fileSystem, string agent)
        => AgentsLink(run, fileSystem) is { } link ? (link, null) : Named(run, fileSystem, agent);

    /// <summary>The link at <paramref name="run"/>'s agents' directory itself, asked at its name; null where none stands there. A look that fails is raised as it came.</summary>
    private static string? AgentsLink(OrchestratorLayout run, IFileSystem fileSystem)
        => fileSystem.KindAtName(run.AgentsDirectory) == PathKind.Link ? run.AgentsDirectory : null;

    /// <summary>
    /// The link at <paramref name="agent"/>'s own name in <paramref name="run"/>'s agents' directory, with what stands there: the
    /// one look of an agent's own name, its caller having asked the agents' directory. A look that fails is raised as it came.
    /// </summary>
    private static (string? Link, AgentPlace Place) Named(OrchestratorLayout run, IFileSystem fileSystem, string agent)
    {
        var directory = DirectoryOf(run, agent);
        var kind = fileSystem.KindAtName(directory);

        return (kind == PathKind.Link ? directory : null, new(run, agent, kind));
    }

    /// <summary>Where <paramref name="agent"/> of <paramref name="run"/> is kept, in its agents' directory.</summary>
    private static string DirectoryOf(OrchestratorLayout run, string agent) => Path.Combine(run.AgentsDirectory, agent);
}

/// <summary>A run's agents' places as they stand at their names (<see cref="OrchestratorLayout.AgentPlacesIn"/>).</summary>
/// <param name="Directory">The agents' directory, where a directory stands there to be emptied; null where none does, or a link.</param>
/// <param name="AgentsLink">The link that stands at the agents' directory itself, wherever it leads; null where none does.</param>
/// <param name="Agents">The place of each agent in it, in name order: a directory, no link.</param>
/// <param name="Links">Each link at an agent's name in it, in name order: no agent, wherever it leads.</param>
public sealed record AgentPlaces(string? Directory, string? AgentsLink, IReadOnlyList<AgentPlace> Agents, IReadOnlyList<string> Links)
{
    /// <summary>Every link the listing met: the one at the agents' directory, or each at an agent's name in it.</summary>
    public IReadOnlyList<string> AllLinks => AgentsLink is { } link ? [link] : Links;
}
