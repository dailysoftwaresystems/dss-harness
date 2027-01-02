using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What the codebase graph says a work item's own changes affect, in the selection's words and leg by leg the same: made
/// once for a test step, before any of its legs runs (<see cref="AffectedTests.Of"/>).
/// </summary>
/// <param name="Tests">Each test a change reaches, once for each type that runs it, best first.</param>
/// <param name="Doubts">What could not be told, once each, with why: none chooses a test, and one that is <see cref="AffectedDoubt.Unbounded"/> leaves every leg whole.</param>
/// <param name="Untested">Each change that reaches no test, with what it reached.</param>
/// <param name="Changes">Every change asked of, in its order, each once.</param>
public sealed record AffectedAnswer(
    IReadOnlyList<AffectedReach> Tests,
    IReadOnlyList<AffectedDoubt> Doubts,
    IReadOnlyList<AffectedUntested> Untested,
    IReadOnlyList<AffectedChange> Changes)
{
    /// <summary>An answer of nothing: no change, no test, no doubt.</summary>
    public static AffectedAnswer None { get; } = new([], [], [], []);

    /// <summary>
    /// Each other test the graph knows - one no change reaches - once for each type that runs it
    /// (<see cref="Codebase.CodebaseAffected.Known"/>): where a test a run reports is declared. It selects nothing.
    /// </summary>
    public IReadOnlyList<AffectedTest> Known { get; init; } = [];

    /// <summary>
    /// Each file in which what the changes reach comes to its end (<see cref="Codebase.CodebaseAffected.Files"/>), best
    /// first: what a program no test the graph knows is of may be made of. None where they were not asked
    /// (<see cref="ProgramsAsked"/>).
    /// </summary>
    public IReadOnlyList<AffectedFile> Files { get; init; } = [];

    /// <summary>Each file of the tree in which a program begins (<see cref="Codebase.CodebaseAffected.Programs"/>), asked with <see cref="Files"/>: a program made of one runs what that one does, and no more of its other files than that calls.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];

    /// <summary>
    /// Whether <see cref="Files"/>, <see cref="Places"/>, <see cref="Programs"/> and <see cref="Edited"/> were asked: they are
    /// where a leg the ask is made for starts programs, so that none is told apart from never asked.
    /// </summary>
    public bool ProgramsAsked { get; init; }

    /// <summary>
    /// Each place on a way from a change to an end of <see cref="Files"/> (<see cref="Codebase.CodebaseAffected.Places"/>), by
    /// which a leg, whose build alone says of which files a program is made, follows the changes inside each program's own.
    /// </summary>
    public IReadOnlyList<AffectedPlace> Places { get; init; } = [];

    /// <summary>Each file whose text changed, once, whatever reads it: a unit whose command names one by its path runs what changed.</summary>
    public IReadOnlyList<string> Edited { get; init; } = [];

    /// <summary>
    /// What a language's resolver lacked to bind a project the changes come to (<see cref="Codebase.CodebaseAffected.Lacking"/>): each
    /// test the graph knows of each project taken whole for it is in <see cref="Tests"/>, and that is one of <see cref="Doubts"/>
    /// with why; the units that may run one it does not know are chosen by this (<see cref="AffectedTests.Units"/>).
    /// </summary>
    public IReadOnlyList<AffectedLack> Lacking { get; init; } = [];

    /// <summary>
    /// What a language's resolver lacked where no project the graph reads builds changed files of it (<see cref="Codebase.CodebaseAffected.Unstated"/>):
    /// which legs run whole for it, the configuration says of each (<see cref="AffectedRunners.OnLeg"/>).
    /// </summary>
    public IReadOnlyList<AffectedUnstated> Unstated { get; init; } = [];

    /// <summary>Those of <see cref="Doubts"/> each of which leaves every leg whole.</summary>
    [JsonIgnore]
    public IEnumerable<AffectedDoubt> Unbounded => Doubts.Where(doubt => doubt.Unbounded);

    /// <summary>
    /// Whether the graph reaches no test on any leg, and nothing leaves every leg whole: a leg may still run a program made
    /// of a file the changes come to (<see cref="Files"/>).
    /// Whether a step selects nothing is its ask's, which holds the units named for it as well (<see cref="AffectedAsk.SelectsNothing"/>).
    /// </summary>
    [JsonIgnore]
    public bool ReachesNothing => Tests.Count == 0 && !Unbounded.Any();

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Known is null ? "it says not which other tests the graph knows"
            : Files is null || Programs is null || Programs.Any(string.IsNullOrWhiteSpace) ? "it says not in which files what its changes reach ends, or in which a program begins"
            : Files.Select(file => file is null ? "it holds a file it says nothing of" : file.Problem()).FirstOrDefault(problem => problem is not null) is { } file ? file
            : Edited is null || Places is null || Places.Any(place => place is not { Files: not null, From: not null, Defined: not null } || place.From.Any(link => link is not { Said: not null } || !Leads(link)))
                || Files.Any(file => file.Ends is null || file.Ends.Any(end => end is null || end.At < 0 || end.At >= Places.Count))
                ? "it says not by which places its changes come to the files they end in"
            : Tests.Select(reach => reach.Test).Concat(Known).Select(test => test.Problem()).FirstOrDefault(problem => problem is not null) is { } test ? test
            : Lacking is null ? "it says not what was lacking to tell which tests its changes reach"
            : Lacking.Select(lack => lack is null ? "it holds a lack it says nothing of" : lack.Problem()).FirstOrDefault(problem => problem is not null) is { } lacking ? lacking
            : Unstated is null || Unstated.Any(one => one is not { Files.Count: > 0, Languages: not null } || one.Doubt < 0 || one.Doubt >= Doubts.Count) ? "it says not which changed files are of no project"
            : Doubts.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Tests.GroupBy(reach => (reach.Test.Id, reach.Test.RunBy)).FirstOrDefault(twice => twice.Count() > 1) is { } same
                ? $"it holds the test '{same.Key.Id}'{(same.Key.RunBy is { } type ? $" run by '{type}'" : string.Empty)} twice"
            : null;

    /// <summary>Whether <paramref name="link"/> is from one place of the answer, or from one change of it.</summary>
    private bool Leads(AffectedLink link) => (link.Place, link.Change) switch
    {
        ({ } place, null) => place >= 0 && place < Places.Count,
        (null, { } change) => change >= 0 && change < Changes.Count && link.Said.Count > 0,
        _ => false,
    };
}

/// <summary>
/// Why what one part of a work item's changes changed was before it could not be told, as that part's record says it: the
/// graph says each change of such a part (<see cref="Codebase.GraphAffectedDoubts.Unheld"/>), and this
/// says why, for the record and the report.
/// </summary>
/// <param name="Why">Why it could not be told.</param>
public sealed record AffectedUnheld(string Why)
{
    /// <summary>The fold that took the part, by the entry of the run's ledger; <see langword="null"/> for what is not folded yet.</summary>
    public string? Fold { get; init; }
}

/// <summary>
/// The ask of one work item's test step: what the item's own changes affect (<see cref="Answer"/>), and the units named for
/// it, which never come from the graph. Leg-independent and storable, so it is kept before any of the step's legs runs and
/// travels to a machine that runs a leg for another; each leg's runner then says which of its units hold the tests
/// (<see cref="AffectedTests.Units"/>).
/// </summary>
/// <param name="Item">The item: the instance that first carried it, never its name.</param>
/// <param name="Name">The item's name as its plan spelled it, for a reader; never a key.</param>
/// <param name="Named">Each unit named for it, once.</param>
/// <param name="Answer">What its changes affect.</param>
public sealed record AffectedAsk(string Item, string Name, IReadOnlyList<AffectedNamed> Named, AffectedAnswer Answer)
{
    /// <summary>The record's schema this build writes.</summary>
    public const int CurrentSchema = 1;

    /// <summary>
    /// The step's own filter as a person wrote it in the flow configuration, written out as a list, under
    /// <c>filterFrom: both</c>: given to each leg's runner as written to list what it selects, whose units run beside what
    /// the changes choose (<see cref="AffectedSources.Filter"/>) - never found in a listing as a name, and never an agent's.
    /// None where the step's filter is an expression, whose names are an agent's and are <see cref="Named"/>.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// Whether the graph alone selects nothing on any leg: it reaches no test
    /// (<see cref="AffectedAnswer.ReachesNothing"/>), and no unit is named for the item and no filter is written for it, for
    /// those always run. Whether a leg is skipped by it is the leg's runner's to say (<see cref="SelectsNothingOf"/>).
    /// </summary>
    [JsonIgnore]
    public bool SelectsNothing => Answer.ReachesNothing && Named.Count == 0 && Filters.Count == 0;

    /// <summary>
    /// Whether it selects nothing on a leg whose tests <paramref name="serving"/> would list - the one rule a leg, and a step
    /// all of whose legs are such, is skipped by, before it is built: the graph selects nothing
    /// (<see cref="SelectsNothing"/>), and either nothing changed, or one strategy serves the leg's runner and that says all
    /// there is to say - never where it starts programs (<see cref="ITestShardStrategy.StartsPrograms"/>): which of its units
    /// starts one made of what changed, or names a changed file in its command, only the leg's own build tells - nor where a
    /// project is taken whole whose tests it may run, one the graph does not know among them. A leg no
    /// one strategy serves can choose nothing, so it is asked, and runs whole, saying why.
    /// </summary>
    /// <param name="serving">The strategies that serve the leg's runner (<see cref="TestShardStrategies.Serving"/>).</param>
    public bool SelectsNothingOf(IReadOnlyList<ITestShardStrategy> serving)
    {
        ArgumentNullException.ThrowIfNull(serving);

        return SelectsNothing && (Answer.Changes.Count == 0 || (serving is [{ StartsPrograms: false } one] && !Answer.Lacking.Any(lack => AffectedTests.MayRun(one, lack))));
    }

    /// <summary>The legs built also where nothing is selected on them: a failure of their build is what the item is there to mend, and only that build says whether it is gone.</summary>
    public IReadOnlyList<string> Builds { get; init; } = [];

    /// <summary>What a step whose ask selects nothing read none of (<see cref="SelectsNothingOf"/>), as the clause its skip begins with.</summary>
    public const string SelectsNone = "the changes reach no test, and no unit is named for them";

    /// <summary>
    /// The hidden option of <c>test</c> that carries it, as the bytes it is kept as read as their base64 text, to the host that
    /// runs a leg for the machine that asked (<see cref="Carried"/>): typed by nobody.
    /// </summary>
    public const string Option = "--affected-ask";

    /// <summary>The record's schema.</summary>
    public int Schema { get; init; } = CurrentSchema;

    /// <summary>Why what each part of the changes changed was before it could not be told, where it could not.</summary>
    public IReadOnlyList<AffectedUnheld> Unheld { get; init; } = [];

    /// <summary>
    /// What each changed file was before, where a leg's programs may be built: each leg CMake builds tells whether its build is made by one of them, and then what of it that change changes, and which of its
    /// tests that chooses (<see cref="Build.IBuildService.ChangedAsync"/>).
    /// </summary>
    public IReadOnlyList<Build.FileBefore> Before { get; init; } = [];

    /// <summary>
    /// The ask of a run that has no codebase graph to ask: nothing is reached, and every leg runs whole, saying why.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="name">Its name, for a reader.</param>
    /// <param name="named">The units named for it.</param>
    /// <param name="why">Why there is no graph, as a clause.</param>
    public static AffectedAsk NoGraph(string item, string name, IReadOnlyList<AffectedNamed> named, string why)
        => new(item, name, named, AffectedAnswer.None with { Doubts = [new AffectedDoubt(AffectedDoubtKinds.NoGraph, string.Empty, why) { Unbounded = true }] });

    /// <summary>
    /// It as the bytes a dispatch carries to a host that runs one of the step's legs (<see cref="Option"/>): its record's own
    /// shape on one line, so the host reads exactly what was kept, and chooses its leg's units after its own build.
    /// </summary>
    public byte[] Carried() => JsonSerializer.SerializeToUtf8Bytes(this, JsonStateFile.LineOptions);

    /// <summary>The ask <paramref name="carried"/> holds, as a host reads what the machine that asked gave it as <see cref="Option"/>.</summary>
    /// <param name="carried">The base64 text of the bytes <see cref="Carried"/> made.</param>
    /// <exception cref="HarnessException">It is no ask this build reads, saying why: nothing was run.</exception>
    public static AffectedAsk OfCarried(string carried)
    {
        ArgumentNullException.ThrowIfNull(carried);

        AffectedAsk? ask;

        try
        {
            ask = JsonSerializer.Deserialize<AffectedAsk>(Convert.FromBase64String(carried), JsonStateFile.Options);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw Refused(ex.Message, ex);
        }

        return ask is null ? throw Refused("it holds nothing", null)
            : ask.Problem() is { } problem ? throw Refused(problem, null)
            : ask;

        static HarnessException Refused(string why, Exception? inner)
            => new(HarnessExit.UsageError, $"{Option} carries no work item's ask this build reads, so no test was run: {why}.", inner);
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (string.IsNullOrWhiteSpace(Item) ? "it names no work item"
            : Named.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } named ? named
            : Named.GroupBy(one => one.Unit, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"it names the unit '{same.Key}' twice"
            : Filters is null || Filters.Any(string.IsNullOrWhiteSpace) ? "it gives a filter as written that is empty, or spaces alone, or not its list of them"
            : Builds is null || Builds.Any(string.IsNullOrWhiteSpace) ? "it names a leg to build that is empty, or spaces alone, or not its list of them"
            : Before is null ? "it says not what its files were before the changes"
            : Before.Select(file => file is null ? "it holds a file it says nothing of" : file.Problem()).FirstOrDefault(problem => problem is not null) is { } before ? before
            : Before.GroupBy(file => file.Path, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } again ? $"it says twice what '{again.Key}' was before the change"
            : Unheld.FirstOrDefault(part => string.IsNullOrWhiteSpace(part.Why)) is not null ? "a part of its changes says what it changed could not be told, and not why"
            : Answer.Problem());
}
