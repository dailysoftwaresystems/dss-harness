using System.Text.Json.Serialization;
using DssHarness.Core.Codebase;

namespace DssHarness.Core.Testing.Affected;

/// <summary>Where a unit a leg runs for a work item came from (<see cref="AffectedUnit.Source"/>).</summary>
public static class AffectedSources
{
    /// <summary>It holds a test the item's own changes reach.</summary>
    public const string Changes = "changes";

    /// <summary>It holds a test a doubt adds: where what a change affects could not be told, the tests of its projects.</summary>
    public const string Doubt = "doubt";

    /// <summary>
    /// Its runner lists it for a unit named for the item (<see cref="AffectedAsk.Named"/>): given that name as its filter, as
    /// the step's own filter is given to it, the runner says which of its units the name chooses.
    /// </summary>
    public const string Named = "named";

    /// <summary>
    /// A work item of the run kept it on the leg - its changes, or a doubt, chose it there - and the step that runs the run's
    /// work items together runs it (a <c>test</c> step's <c>filterFrom: items</c>; <see cref="AffectedTests.Kept"/>).
    /// </summary>
    public const string Kept = "kept";

    /// <summary>
    /// It holds a test a run of the leg reported red, run again to tell who broke it (<see cref="AgainAsk"/>): never the
    /// graph's, and never a work item's own choice.
    /// </summary>
    public const string Again = "again";

    /// <summary>Every source, in the order a record counts them.</summary>
    public static IReadOnlyList<string> All { get; } = [Changes, Doubt, Named, Kept, Again];
}

/// <summary>
/// What one unit named for a work item chose of a leg's own listing, as its runner says it: the one owner of which named
/// unit chose which listed unit, so a reader holds a name to the units it chose - never a name to a unit's name, which is
/// another language for most runners (a test's name against a file's path).
/// </summary>
/// <param name="Unit">The unit as it was named, as every leg's runner takes it after its filter option.</param>
/// <param name="Chose">The units of the leg's listing its runner listed for it, by their names, each once.</param>
public sealed record AffectedNamedUnits(string Unit, IReadOnlyList<string> Chose);

/// <summary>Who named a unit for a work item (<see cref="AffectedNamed.By"/>): never the graph.</summary>
public static class AffectedNamers
{
    /// <summary>Its plan, or its builder, through the step's own filter.</summary>
    public const string Plan = "plan";

    /// <summary>A check that judged a change that reached no test: the review's tests aspect, the self-audit.</summary>
    public const string Check = "check";

    /// <summary>Every namer.</summary>
    public static IReadOnlyList<string> All { get; } = [Plan, Check];
}

/// <summary>A unit named for a work item, written as every leg's runner takes it after its filter option.</summary>
/// <param name="Unit">The unit.</param>
/// <param name="By">Who named it (<see cref="AffectedNamers"/>).</param>
public sealed record AffectedNamed(string Unit, string By)
{
    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Unit) ? "a named unit is empty, or spaces alone"
            : !AffectedNamers.All.Contains(By, StringComparer.Ordinal) ? $"the unit '{Unit}' is named by '{By}', which is none of {string.Join(", ", AffectedNamers.All)}"
            : null;
}

/// <summary>
/// The kinds of doubt a selection says: the graph's (<see cref="GraphAffectedDoubts"/>), each kept as the graph says it,
/// and those a leg's match adds, each with one owner (<see cref="AffectedTests"/>).
/// </summary>
public static class AffectedDoubtKinds
{
    /// <summary>
    /// No strategy of this build lists the leg's runner's tests, or more than one might; or its runner cannot be given a
    /// choice of them, or the units named for the item as its filter: the leg runs whole.
    /// </summary>
    public const string Runner = "runner";

    /// <summary>
    /// The graph reached a test of a framework the leg's runner runs, and no unit of what it listed holds it: the strategy
    /// cannot tell which runs it, so the leg runs whole.
    /// </summary>
    public const string Match = "match";

    /// <summary>
    /// The changes reach a program the leg's units run, and nothing says which unit runs which program
    /// (<see cref="Shards.ITestShardStrategy.RunsPrograms"/>): the leg runs whole. The graph's own kind
    /// (<see cref="GraphAffectedDoubts.Program"/>), of a program nothing says which tests run.
    /// </summary>
    public const string Program = GraphAffectedDoubts.Program;

    /// <summary>The run has no codebase graph to ask what the changes reach: every leg runs whole.</summary>
    public const string NoGraph = "noGraph";

    /// <summary>Every kind a selection says, the graph's first.</summary>
    public static IReadOnlyList<string> All { get; } = [.. GraphAffectedDoubts.All, Runner, Match, NoGraph];
}

/// <summary>One place where what a change affects cannot be told, with why: more tests run for it, never fewer.</summary>
/// <param name="Kind">What cannot be told (<see cref="AffectedDoubtKinds"/>).</param>
/// <param name="Path">The file it is in, from the tree's root with <c>/</c> between; empty where it is of no one file.</param>
/// <param name="Why">Why, as a clause that follows the name of what it is of.</param>
public sealed record AffectedDoubt(string Kind, string Path, string Why)
{
    /// <summary>The declaration it is of, by the graph's id; <see langword="null"/> where it is of the file, or of none.</summary>
    public string? Id { get; init; }

    /// <summary>The projects whose tests it adds, by the graph's id; none where no project is known, and every test of a leg is in doubt.</summary>
    public IReadOnlyList<string> Projects { get; init; } = [];

    /// <summary>The tests it adds, by the graph's id, for the record.</summary>
    public IReadOnlyList<string> Tests { get; init; } = [];

    /// <summary>
    /// The units of its leg it adds, as its runner lists them: a leg's <see cref="AffectedDoubtKinds.Match"/> of the units no
    /// test the graph knows is held by, which they bound; none for any other.
    /// </summary>
    public IReadOnlyList<string> Units { get; init; } = [];

    /// <summary>
    /// Whether no project's tests answer it - it names none, or none of theirs is a test the graph sees - so every test of a
    /// leg is in doubt, and the leg runs whole.
    /// </summary>
    public bool Unbounded { get; init; }

    /// <summary>It as a line says it: its kind, where it is, and why.</summary>
    [JsonIgnore]
    public string Said => Path.Length == 0 ? $"{Kind}: {Why}" : $"{Kind} at '{Path}': {Why}";

    /// <summary>
    /// <paramref name="doubt"/>, the graph's, in the selection's words, with the tests it adds and whether the graph says no
    /// project's tests answer it; its projects as the graph names them.
    /// </summary>
    /// <param name="doubt">A doubt the graph met.</param>
    /// <param name="tests">The ids of the tests it adds.</param>
    /// <param name="unbounded">Whether the graph says it is one no project's tests answer (<see cref="CodebaseAffected.Unbounded"/>).</param>
    public static AffectedDoubt Of(GraphAffectedDoubt doubt, IReadOnlyList<string> tests, bool unbounded)
    {
        ArgumentNullException.ThrowIfNull(doubt);

        return new AffectedDoubt(doubt.Kind, doubt.Path, doubt.Why) { Id = doubt.Id, Projects = [.. doubt.Projects], Tests = tests, Unbounded = unbounded };
    }

    /// <summary>What is wrong with it, read as it may be from another machine's ledger; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => !AffectedDoubtKinds.All.Contains(Kind, StringComparer.Ordinal) ? $"a doubt is of the kind '{Kind}', which is none of {string.Join(", ", AffectedDoubtKinds.All)}"
            : Path is null || Projects is null || Tests is null || Units is null ? $"the doubt {Kind} says not where it is, the projects it names, the tests or the units it adds"
            : string.IsNullOrWhiteSpace(Why) ? $"the doubt {Kind} at '{Path}' says no why"
            : Units.Any(string.IsNullOrWhiteSpace) ? $"the doubt {Kind} at '{Path}' adds a unit that is empty"
            : Projects.Count == 0 && Units.Count == 0 && !Unbounded ? $"the doubt {Kind} at '{Path}' names no project and no unit, and says some project's tests answer it"
            : null;
}

/// <summary>One node on a path from a change to what it reached.</summary>
/// <param name="Id">The node, by the graph's id.</param>
/// <param name="Name">How a path names it: a file's path, a declaration's qualified name.</param>
/// <param name="Said">How it stands to the one before it - <c>calls Cart.Add</c>; of the first, that it was changed or taken out.</param>
public sealed record AffectedStep(string Id, string Name, string Said)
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
public sealed record AffectedChange(string Path)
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
/// A test a change reaches or a doubt adds, with the changes that reach it and the best path to it: what a unit that holds
/// it is selected by, and what the record says of it.
/// </summary>
/// <param name="Test">The test.</param>
/// <param name="Changes">The changes that reach it, in the order they were asked of; none where only a doubt adds it.</param>
/// <param name="Path">The best path to it: from a change where one reaches it, else from the doubt that adds it.</param>
public sealed record AffectedReach(AffectedTest Test, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path);

/// <summary>
/// A change the graph read in full that reaches no test and meets no doubt, with all it did reach: what the checks of the
/// flow judge - the review's tests aspect, the self-audit - for every such change, beside changes that reach tests too.
/// </summary>
/// <param name="Change">The change.</param>
/// <param name="Reached">Everything it reached, the nearest first.</param>
public sealed record AffectedUntested(AffectedChange Change, IReadOnlyList<AffectedStep> Reached);

/// <summary>A program the changes reach - a declaration a program begins at - with the best path to it.</summary>
/// <param name="Id">Its declaration, by the graph's id.</param>
/// <param name="Path">The best path to it from a change.</param>
public sealed record AffectedProgram(string Id, IReadOnlyList<AffectedStep> Path);
