using System.Text.Json.Serialization;
using DssHarness.Core.Codebase;

namespace DssHarness.Core.Testing.Affected;

/// <summary>Where a unit a leg runs for a work item came from (<see cref="AffectedUnit.Source"/>).</summary>
public static class AffectedSources
{
    /// <summary>It holds a test the item's own changes reach.</summary>
    public const string Changes = "changes";

    /// <summary>
    /// It is a unit named for the item (<see cref="AffectedAsk.Named"/>), or given every leg, or holds a test so named: the
    /// name found as it is written in what its runner listed, never given to the runner as its filter.
    /// </summary>
    public const string Named = "named";

    /// <summary>
    /// A work item of the run kept it on the leg - its changes chose it there - and the step that runs the run's
    /// work items together runs it (a <c>test</c> step's <c>filterFrom: items</c>; <see cref="AffectedTests.Kept"/>).
    /// </summary>
    public const string Kept = "kept";

    /// <summary>
    /// It holds a test a run of the leg reported red, run again to tell who broke it (<see cref="AgainAsk"/>): never the
    /// graph's, and never a work item's own choice.
    /// </summary>
    public const string Again = "again";

    /// <summary>
    /// It holds a test a call named to run as the leg's own listing names it, or is the unit named so (<see cref="NamedTestsAsk"/>):
    /// never the graph's, and never a work item's own choice.
    /// </summary>
    public const string Asked = "asked";

    /// <summary>
    /// Its runner listed it under a filter as a person wrote it in the flow configuration - a test step's own filter,
    /// written out as a list, never an agent's - given to the runner as written to list what it selects
    /// (<see cref="AffectedTogether.Filters"/>, <see cref="AffectedAsk.Filters"/>): never read here as a pattern.
    /// </summary>
    public const string Filter = "filter";

    /// <summary>Every source, in the order a record counts them.</summary>
    public static IReadOnlyList<string> All { get; } = [Changes, Named, Kept, Again, Asked, Filter];
}

/// <summary>
/// What one unit named for a work item chose of a leg's own listing: the one owner of which named unit chose which listed
/// unit, so a reader holds a name to the unit it was found in - the unit of that name, or the one that lists a test of it.
/// </summary>
/// <param name="Unit">The unit as it was named.</param>
/// <param name="Chose">The units of the leg's listing it was found in, by their names, each once.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there, as every writer of one writes each.</remarks>
public sealed record AffectedNamedUnits([property: JsonRequired] string Unit, [property: JsonRequired] IReadOnlyList<string> Chose);

/// <summary>Who named a unit for a work item (<see cref="AffectedNamed.By"/>): never the graph.</summary>
public static class AffectedNamers
{
    /// <summary>Its plan, or its builder, through the step's own filter.</summary>
    public const string Plan = "plan";

    /// <summary>A review of its change, by a finding.</summary>
    public const string Review = "review";

    /// <summary>The audit of the run's work, once it was built.</summary>
    public const string SelfAudit = "self-audit";

    /// <summary>The audit of its plan, before anything of it was built: what it names says nothing of the change that was.</summary>
    public const string PlanAudit = "plan-audit";

    /// <summary>The checks: each names a test the item's own choice was to hold.</summary>
    public static IReadOnlyList<string> Checks { get; } = [Review, SelfAudit, PlanAudit];

    /// <summary>The audits, whose answers name tests by the work item (<c>namesTests</c>).</summary>
    public static IReadOnlyList<string> Audits { get; } = [SelfAudit, PlanAudit];

    /// <summary>Every namer.</summary>
    public static IReadOnlyList<string> All { get; } = [Plan, .. Checks];

    /// <summary>Whether <paramref name="by"/> is one of the checks.</summary>
    /// <param name="by">Who named a unit.</param>
    public static bool IsCheck(string by) => Checks.Contains(by, StringComparer.Ordinal);
}

/// <summary>A unit named for a work item: a unit's or a test's name as the legs' runners list it, found as it is written and never read as a pattern.</summary>
/// <param name="Unit">The unit.</param>
/// <param name="By">Who named it (<see cref="AffectedNamers"/>).</param>
public sealed record AffectedNamed(string Unit, string By)
{
    /// <summary>
    /// <paramref name="named"/>, each once in the order first named: one unit by one namer, but one several checks name by each of them, so what a review named is
    /// never read as the plan's audit's alone.
    /// </summary>
    /// <param name="named">The units, as they were named.</param>
    public static IReadOnlyList<AffectedNamed> Each(IEnumerable<AffectedNamed> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        var held = new HashSet<AffectedNamed>();
        var first = new Dictionary<string, string>(StringComparer.Ordinal);

        return [.. Work.Each(named).Where(one => first.TryAdd(one.Unit, one.By)
            ? held.Add(one)
            : AffectedNamers.IsCheck(first[one.Unit]) && AffectedNamers.IsCheck(one.By) && held.Add(one))];
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Unit) ? "a named unit is empty, or spaces alone"
            : !AffectedNamers.All.Contains(By, StringComparer.Ordinal) ? $"the unit '{Unit}' is named by '{By}', which is none of {string.Join(", ", AffectedNamers.All)}"
            : null;
}

/// <summary>
/// The kinds of what a selection says could not be told: the graph's (<see cref="GraphAffectedDoubts"/>), each kept as the
/// graph says it, and those a leg's match adds, each with one owner (<see cref="AffectedTests"/>). None chooses a test: one
/// leaves a leg whole, saying why (<see cref="AffectedDoubt.Unbounded"/>), or is said alone - but <see cref="GraphAffectedDoubts.Lacking"/>, for
/// which every test of a project runs.
/// </summary>
public static class AffectedDoubtKinds
{
    /// <summary>
    /// No strategy of this build lists the leg's runner's tests, or more than one might; or its runner cannot be given a
    /// choice of them, or the units named for the item as its filter: the leg runs whole. Or its command has it collect by
    /// what the graph does not read, which leaves no leg whole: the units told to hold no test the graph knows run too.
    /// </summary>
    public const string Runner = "runner";

    /// <summary>
    /// The graph reached a test of a framework the leg's runner runs, and no unit of what it listed is told to hold it; or
    /// units it listed hold tests the strategy cannot tell, any of which may be one reached: each is named, and none is chosen for it.
    /// </summary>
    public const string Match = "match";

    /// <summary>The run has no codebase graph to ask what the changes reach: every leg runs whole.</summary>
    public const string NoGraph = "noGraph";

    /// <summary>
    /// What the work is there to mend has the leg run: its run as a whole is what failed, naming no test, and only the whole leg says whether that is gone; or, said beside what it chose, the
    /// leg is none its step names and ran for that alone.
    /// </summary>
    public const string Mended = "mended";

    /// <summary>Every kind a selection says, the graph's first.</summary>
    public static IReadOnlyList<string> All { get; } = [.. GraphAffectedDoubts.All, Runner, Match, NoGraph, Mended];
}

/// <summary>One thing that could not be told of what a change affects, with why: it chooses no test, and where it is <see cref="Unbounded"/> leaves a leg whole.</summary>
/// <param name="Kind">What cannot be told (<see cref="AffectedDoubtKinds"/>).</param>
/// <param name="Path">The file it is in, from the tree's root with <c>/</c> between; empty where it is of no one file.</param>
/// <param name="Why">Why, as a clause that follows the name of what it is of.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there but <see cref="Id"/>, as every writer of one writes each of the rest: it is left out where it is null, and read so.</remarks>
public sealed record AffectedDoubt([property: JsonRequired] string Kind, [property: JsonRequired] string Path, [property: JsonRequired] string Why)
{
    /// <summary>The declaration it is of, by the graph's id; <see langword="null"/> where it is of the file, or of none.</summary>
    public string? Id { get; init; }

    /// <summary>
    /// Whether every test of a leg runs for it: what changed could not be told, there is no graph to ask, or the leg's runner
    /// is given no choice of its tests.
    /// </summary>
    [JsonRequired]
    public bool Unbounded { get; init; }

    /// <summary>It as a line says it: its kind, where it is, and why.</summary>
    [JsonIgnore]
    public string Said => Path.Length == 0 ? $"{Kind}: {Why}" : $"{Kind} at '{Path}': {Why}";

    /// <summary><paramref name="doubt"/>, the graph's, in the selection's words.</summary>
    /// <param name="doubt">What the graph could not tell.</param>
    /// <param name="unbounded">Whether every test is left to run for it (<see cref="CodebaseAffected.Unbounded"/>).</param>
    public static AffectedDoubt Of(GraphAffectedDoubt doubt, bool unbounded)
    {
        ArgumentNullException.ThrowIfNull(doubt);

        return new AffectedDoubt(doubt.Kind, doubt.Path, doubt.Why) { Id = doubt.Id, Unbounded = unbounded };
    }

    /// <summary>What is wrong with it, read as it may be from another machine's ledger; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => !AffectedDoubtKinds.All.Contains(Kind, StringComparer.Ordinal) ? $"a doubt is of the kind '{Kind}', which is none of {string.Join(", ", AffectedDoubtKinds.All)}"
            : Path is null ? $"the doubt {Kind} says not where it is"
            : string.IsNullOrWhiteSpace(Why) ? $"the doubt {Kind} at '{Path}' says no why"
            : null;
}

/// <summary>
/// What a language's resolver lacked where no project the graph reads builds changed files of the language, in the selection's
/// words (<see cref="AffectedAnswer.Unstated"/>): the doubt that says it, which leaves a leg whole that may run what is built on them (<see cref="AffectedRunners.OnLeg"/>).
/// </summary>
/// <param name="Doubt">Which of the answer's doubts says it, by its place among them.</param>
/// <param name="Files">Those files, from the tree's root with <c>/</c> between.</param>
/// <param name="Languages">The languages, by their implementations' names.</param>
public sealed record AffectedUnstated(int Doubt, IReadOnlyList<string> Files, IReadOnlyList<string> Languages);

/// <summary>What a language's resolver lacked to bind a project the changes come to, in the selection's words (<see cref="AffectedAnswer.Lacking"/>).</summary>
/// <param name="Of">What it lacks it for: the language, in its project where it is of one.</param>
/// <param name="Why">What is missing or failed, and what a person does about it.</param>
/// <param name="Projects">The file of each project taken whole for it, from the tree's root with <c>/</c> between.</param>
/// <param name="Files">Each file they are built of.</param>
/// <param name="Types">Each type they declare.</param>
/// <param name="Frameworks">The frameworks a test of theirs may be of; none where it may be of any.</param>
/// <param name="Changes">The changes that come to them.</param>
public sealed record AffectedLack(
    string Of,
    string Why,
    IReadOnlyList<string> Projects,
    IReadOnlyList<string> Files,
    IReadOnlyList<GraphDeclaredType> Types,
    IReadOnlyList<string> Frameworks,
    IReadOnlyList<AffectedChange> Changes)
{
    /// <summary>
    /// Those of <see cref="Projects"/> whose code no implementation reads - an F# or a Visual Basic project - or built of a file the graph could not read: what they declare is, or may be, in neither <see cref="Files"/> nor
    /// <see cref="Types"/>, so of a listing the units that hold no test the graph knows are theirs.
    /// </summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>The graph's lack in the selection's words.</summary>
    /// <param name="lacking">What the graph says was lacking.</param>
    public static AffectedLack From(GraphLackingReached lacking)
    {
        ArgumentNullException.ThrowIfNull(lacking);
        return new AffectedLack(lacking.Lack.Of, lacking.Lack.Why, lacking.Projects, lacking.Files, lacking.Types, lacking.Frameworks, [.. lacking.Changes.Select(AffectedChange.Of)]) { Unread = lacking.Unread };
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Of is { Length: > 0 } && Why is { Length: > 0 } && Projects is { Count: > 0 } && Files is not null && Frameworks is not null && Changes is not null && Unread is not null
            && Types is not null && Types.All(type => type is { Types: { Count: > 0 } names, Files: not null } && names.All(name => !string.IsNullOrEmpty(name)))
            ? null
            : "it says not what was lacking to tell which tests its changes reach, or of which projects";
}

/// <summary>One node on a path from a change to what it reached.</summary>
/// <param name="Id">The node, by the graph's id.</param>
/// <param name="Name">How a path names it: a file's path, a declaration's qualified name.</param>
/// <param name="Said">How it stands to the one before it - <c>calls Cart.Add</c>; of the first, that it was changed or taken out.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - each member must be there, as every writer of one writes each.</remarks>
public sealed record AffectedStep([property: JsonRequired] string Id, [property: JsonRequired] string Name, [property: JsonRequired] string Said)
{
    /// <summary>The graph's step in the selection's words.</summary>
    /// <param name="step">A node on a path the graph walked.</param>
    public static AffectedStep Of(GraphAffectedStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return new AffectedStep(step.Id, step.Name, step.Said);
    }
}

/// <summary>One change asked of: a file's, or a declaration's in it.</summary>
/// <param name="Path">The file, from the tree's root with <c>/</c> between.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Path"/> must be there, as every writer of one writes it; <see cref="Id"/> is left out where it is null, and read so.</remarks>
public sealed record AffectedChange([property: JsonRequired] string Path)
{
    /// <summary>The declaration, by the graph's id; <see langword="null"/> where the change is the file's.</summary>
    public string? Id { get; init; }

    /// <summary>The graph's change in the selection's words.</summary>
    /// <param name="change">A change the graph was asked of.</param>
    public static AffectedChange Of(GraphAffecting change)
    {
        ArgumentNullException.ThrowIfNull(change);

        return new AffectedChange(change.Path) { Id = change.Id };
    }
}

/// <summary>
/// A test a change reaches, with the changes that reach it and the best path to it: what a unit that holds
/// it is selected by, and what the record says of it.
/// </summary>
/// <param name="Test">The test.</param>
/// <param name="Changes">The changes that reach it, in the order they were asked of.</param>
/// <param name="Path">The best path to it, from a change.</param>
public sealed record AffectedReach(AffectedTest Test, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path);

/// <summary>
/// A file in which what the changes reach comes to its end, in the selection's words: what a program is made of that no
/// test the graph knows is, so a leg whose runner starts programs finds, once it is built, which of its units run one made
/// of it (<see cref="Shards.ITestShardStrategy.Reached"/>). It chooses nothing by itself.
/// </summary>
/// <param name="Path">The file, from the tree's root, with <c>/</c> between.</param>
/// <param name="Begins">Whether a program made of it runs what changed as it begins or loads; not where the file only declares a function that nothing the graph read calls.</param>
/// <param name="Changes">The changes that come to it, in the order they were asked of.</param>
/// <param name="Way">The best path to it, from a change.</param>
public sealed record AffectedFile(string Path, bool Begins, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Way)
{
    /// <summary>Each place in the file where what the changes reach comes to its end.</summary>
    public IReadOnlyList<AffectedEnd> Ends { get; init; } = [];

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Path) ? "a file the changes come to is named by nothing"
            : Changes is not { Count: > 0 } || Way is not { Count: > 0 } ? $"the file '{Path}' says the changes come to it, and not which or by what way"
            : null;
}

/// <summary>A place where what the changes reach comes to its end (<see cref="AffectedFile.Ends"/>).</summary>
/// <param name="At">Where it is among <see cref="AffectedAnswer.Places"/>.</param>
/// <param name="Begins">Whether a program begins there or runs it as it does; not where it is a function that nothing the graph read calls.</param>
public sealed record AffectedEnd(int At, bool Begins)
{
    /// <summary>Whether what is there runs as what holds it is loaded, whatever begins the program (<see cref="GraphAffectedEnd.Loads"/>).</summary>
    public bool Loads { get; init; }
}

/// <summary>A place on a way from a change to where it comes to its end, in the selection's words (<see cref="AffectedAnswer.Places"/>).</summary>
/// <param name="Files">The files what is there stands in; none for a place of no one file.</param>
/// <param name="From">Each step to it.</param>
public sealed record AffectedPlace(IReadOnlyList<string> Files, IReadOnlyList<AffectedLink> From)
{
    /// <summary>The files that each define what is named there, where several do: a program holds one of the definitions (<see cref="GraphAffectedPlace.Defined"/>).</summary>
    public IReadOnlyList<string> Defined { get; init; } = [];
}

/// <summary>A step to a place (<see cref="AffectedPlace"/>): from another place, or from a change.</summary>
/// <param name="Place">Where the place it is from is among <see cref="AffectedAnswer.Places"/>; <see langword="null"/> for a step from a change.</param>
/// <param name="Change">Where the change it is from is among <see cref="AffectedAnswer.Changes"/>; <see langword="null"/> for a step from a place.</param>
/// <param name="Said">What a path says of it, the name of the node before it left open (<see cref="Onto"/>) where it is from a place.</param>
public sealed record AffectedLink(int? Place, int? Change, IReadOnlyList<AffectedStep> Said)
{
    /// <summary>Adds the step to <paramref name="path"/>, from what that names last; nothing where that is the same node.</summary>
    /// <param name="path">A path from a change, which it goes on.</param>
    public void Onto(List<AffectedStep> path)
    {
        ArgumentNullException.ThrowIfNull(path);

        foreach (var step in Said)
        {
            if (path.Count == 0 || path[^1].Id != step.Id)
            {
                path.Add(path.Count == 0 ? step : step with { Said = step.Said.Replace(GraphAffectedLink.Before, path[^1].Name, StringComparison.Ordinal) });
            }
        }
    }
}

/// <summary>
/// A change that reaches no test, with all it did reach: what the checks of the
/// flow judge - the review's tests aspect, the self-audit - for every such change, beside changes that reach tests too.
/// </summary>
/// <param name="Change">The change.</param>
/// <param name="Reached">Everything it reached, the nearest first.</param>
public sealed record AffectedUntested(AffectedChange Change, IReadOnlyList<AffectedStep> Reached);
