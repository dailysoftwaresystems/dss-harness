using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What the codebase graph says a work item's own changes affect, in the selection's words and leg by leg the same: made
/// once for a test step, before any of its legs runs (<see cref="AffectedTests.Of"/>).
/// </summary>
/// <param name="Tests">Each test a change reaches, once for each type that runs it, best first.</param>
/// <param name="DoubtTests">Each test only a doubt adds: the others of the projects it names.</param>
/// <param name="Doubts">Each doubt, once, with why and the tests it adds: those the changes meet themselves first.</param>
/// <param name="Untested">Each change the graph read in full that reaches no test and meets no doubt, with what it reached.</param>
/// <param name="Programs">Each program the changes reach, best first.</param>
/// <param name="Changes">Every change asked of, in its order, each once.</param>
public sealed record AffectedAnswer(
    IReadOnlyList<AffectedReach> Tests,
    IReadOnlyList<AffectedReach> DoubtTests,
    IReadOnlyList<AffectedDoubt> Doubts,
    IReadOnlyList<AffectedUntested> Untested,
    IReadOnlyList<AffectedProgram> Programs,
    IReadOnlyList<AffectedChange> Changes)
{
    /// <summary>An answer of nothing: no change, no test, no doubt.</summary>
    public static AffectedAnswer None { get; } = new([], [], [], [], [], []);

    /// <summary>
    /// Each other test the graph knows - one neither a change reaches nor a doubt adds - once for each type that runs it
    /// (<see cref="Codebase.CodebaseAffected.Known"/>): what a leg's listing is read against with <see cref="Tests"/> and
    /// <see cref="DoubtTests"/>, for a unit of it none of them is held by is one the graph does not know, so it runs for a
    /// doubt (<see cref="AffectedTests.Units"/>). It selects nothing of its own.
    /// </summary>
    public IReadOnlyList<AffectedTest> Known { get; init; } = [];

    /// <summary>The doubts no project bounds, each of which leaves every test of a leg in doubt.</summary>
    [JsonIgnore]
    public IEnumerable<AffectedDoubt> Unbounded => Doubts.Where(doubt => doubt.Unbounded);

    /// <summary>
    /// Whether the graph reaches nothing on any leg: no test reached or added, no doubt that leaves a leg whole, and no
    /// program reached - which leaves whole a leg whose units run programs (<see cref="Shards.ITestShardStrategy.RunsPrograms"/>).
    /// Whether a step selects nothing is its ask's, which holds the units named for it as well (<see cref="AffectedAsk.SelectsNothing"/>).
    /// </summary>
    [JsonIgnore]
    public bool ReachesNothing => Tests.Count == 0 && DoubtTests.Count == 0 && !Unbounded.Any() && Programs.Count == 0;

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Known is null ? "it says not which other tests the graph knows"
            : Tests.Concat(DoubtTests).Select(reach => reach.Test).Concat(Known).Select(test => test.Problem()).FirstOrDefault(problem => problem is not null) is { } test ? test
            : Doubts.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Tests.Concat(DoubtTests).GroupBy(reach => (reach.Test.Id, reach.Test.RunBy)).FirstOrDefault(twice => twice.Count() > 1) is { } same
                ? $"it holds the test '{same.Key.Id}'{(same.Key.RunBy is { } type ? $" run by '{type}'" : string.Empty)} twice"
            : null;
}

/// <summary>
/// Why what one part of a work item's changes changed was before it could not be told, as that part's record says it: the
/// graph makes each change of such a part a doubt of its own (<see cref="Codebase.GraphAffectedDoubts.Unheld"/>), and this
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
    /// Whether the step selects nothing on any leg - the one rule a step is skipped by: the graph reaches nothing
    /// (<see cref="AffectedAnswer.ReachesNothing"/>), and no unit is named for the item, for those always run.
    /// </summary>
    [JsonIgnore]
    public bool SelectsNothing => Answer.ReachesNothing && Named.Count == 0;

    /// <summary>What a step whose ask selects nothing read none of (<see cref="SelectsNothing"/>), as the clause its skip begins with.</summary>
    public const string SelectsNone = "its work item's changes reach no test and leave none in doubt, and no unit is named for it";

    /// <summary>
    /// The hidden option of <c>test</c> that carries it, as the bytes it is kept as read as their base64 text, to the host that
    /// runs a leg for the machine that asked (<see cref="Carried"/>): typed by nobody.
    /// </summary>
    public const string Option = "--affected";

    /// <summary>The record's schema.</summary>
    public int Schema { get; init; } = CurrentSchema;

    /// <summary>Why what each part of the changes changed was before it could not be told, where it could not.</summary>
    public IReadOnlyList<AffectedUnheld> Unheld { get; init; } = [];

    /// <summary>
    /// The ask of a run that has no codebase graph to ask: nothing is reached, and one doubt no project bounds leaves every
    /// leg whole, saying why - more tests, never fewer.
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
        => Schema != CurrentSchema ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : string.IsNullOrWhiteSpace(Item) ? "it names no work item"
            : Named.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } named ? named
            : Named.GroupBy(one => one.Unit, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"it names the unit '{same.Key}' twice"
            : Unheld.FirstOrDefault(part => string.IsNullOrWhiteSpace(part.Why)) is not null ? "a part of its changes says what it changed could not be told, and not why"
            : Answer.Problem();
}
