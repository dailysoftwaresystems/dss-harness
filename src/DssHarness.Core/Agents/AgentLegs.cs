using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents;

/// <summary>
/// A run's leg tools: how its agent builds, tests, lists and runs what the repository declares - <c>measure</c>,
/// <c>list_tests</c>, <c>build_leg</c> and <c>run_runner</c> - each call run as a leg step's legs are, where the agent works,
/// its records kept under the call's own id in the step's directory (<see cref="AgentLegCalls.RecordsOf"/>). Each is given
/// where its row of the registry gives it to the agent's ground (<see cref="Runtime.AgentTools.GivenOn(Policy.AgentPolicyGround, string)"/>),
/// the one rule the engine builds them by for a reason step and a side-task alike, the tool runtime offers them by and the
/// Claude Code client serves them by; and where there is something for it to run - legs for <c>measure</c>,
/// <c>list_tests</c> and <c>build_leg</c>, runners for <c>run_runner</c>.
/// </summary>
public sealed record AgentLegs
{
    /// <summary>Answers one <c>measure</c> call: runs what it asks and says what it showed, or why it could not be measured; null where the repository declares no leg.</summary>
    public Func<AgentMeasureCall, CancellationToken, Task<AgentMeasureAnswer>>? Measure { get; init; }

    /// <summary>Answers one <c>list_tests</c> call: lists the leg's tests on its own build, running none, or says why it lists none; null where the repository declares no leg.</summary>
    public Func<AgentListTestsCall, CancellationToken, Task<AgentTestListing>>? ListTests { get; init; }

    /// <summary>
    /// Answers one <c>request_test_tree</c> call: makes the tree an advisor's <c>list_tests</c> and <c>measure</c> test in, waiting for the room it takes, or says why
    /// there is none; null for every agent but an advisor.
    /// </summary>
    public Func<CancellationToken, Task<AgentTestTreeAnswer>>? TestTree { get; init; }

    /// <summary>Answers one <c>build_leg</c> call: builds the legs it names, as a build step builds them; null where the repository declares no leg.</summary>
    public Func<AgentBuildCall, CancellationToken, Task<AgentLegRun>>? Build { get; init; }

    /// <summary>Answers one <c>run_runner</c> call: runs the runner it names, as a run step runs it; null where the repository declares no runner.</summary>
    public Func<AgentRunnerCall, CancellationToken, Task<AgentLegRun>>? RunRunner { get; init; }

    /// <summary>What <c>run_program</c> and <c>run_programs</c> run one program inside; null where the agent's ground gives them none.</summary>
    public AgentPrograms? Programs { get; init; }

    /// <summary>The runners the repository declares, by name, in its order: what <c>run_runner</c>'s schema takes.</summary>
    public IReadOnlyList<string> Runners { get; init; } = [];

    /// <summary>The legs the repository declares, by name, in the order its configuration declares them: what the leg tools' schemas take.</summary>
    public IReadOnlyList<string> Legs { get; init; } = [];

    /// <summary>The leg sets the repository declares, by name, in the order its configuration declares them: what <c>build_leg</c>'s and <c>run_runner</c>'s schemas take beside its legs.</summary>
    public IReadOnlyList<string> LegSets { get; init; } = [];

    /// <summary>
    /// The inputs each runner's call may give a value (<see cref="AgentRunnerInputs.Givable"/>), by the runner's name, as
    /// the commit the tree the agent works in names at its HEAD declares them - the commit a call's run reads - what
    /// <c>run_runner</c>'s schema types its <c>inputs</c> by. A runner of
    /// phases has none, and its call is answered by the runner service all the same; one whose action could not be read
    /// has none either, and is among <see cref="RunnersRefused"/>.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Runners.ActionInput>> RunnerInputs { get; init; } = Unread;

    /// <summary>
    /// The runners whose action could not be read as the tools were offered, each with why, by the runner's name: a
    /// <c>run_runner</c> call naming one is answered with that, whatever inputs it gives, before the schema judges them -
    /// it types none of that runner's, so its words would say only that each is none of its properties. Every other
    /// runner's call is answered as it would be without them.
    /// </summary>
    public IReadOnlyDictionary<string, string> RunnersRefused { get; init; } = NoneRefused;

    /// <summary>No runner's inputs read.</summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<Runners.ActionInput>> Unread { get; } = new Dictionary<string, IReadOnlyList<Runners.ActionInput>>();

    /// <summary>No runner refused.</summary>
    internal static IReadOnlyDictionary<string, string> NoneRefused { get; } = new Dictionary<string, string>();
}

/// <summary>What one <c>request_test_tree</c> call came to.</summary>
/// <param name="Ready">Whether there is a tree to test in.</param>
/// <param name="Code">The code tested in it, by name.</param>
/// <param name="Why">Why there is none; null where there is.</param>
/// <param name="WaitedSeconds">How long it waited for room on the disk; nothing where it did not.</param>
public sealed record AgentTestTreeAnswer(bool Ready, string Code, string? Why, double WaitedSeconds)
{
    /// <summary>The answer, as the agent is given it.</summary>
    internal JsonObject Said()
    {
        var said = new JsonObject { ["ready"] = Ready, ["code"] = Code };

        if (Why is not null)
        {
            said["reason"] = Why;
        }

        if (WaitedSeconds > 0)
        {
            said["waitedForRoomSeconds"] = Math.Round(WaitedSeconds);
        }

        return said;
    }
}

/// <summary>One call of <c>build_leg</c>: its id, the legs it builds, whether each goes on past its failing units, and where the call keeps its records.</summary>
/// <param name="Id">The call's id, as the run's stored stream records it.</param>
/// <param name="Legs">The legs to build, each one the configuration declares.</param>
/// <param name="KeepGoing">Whether each leg's build goes on past the units that fail to build, so its answer names every one.</param>
/// <param name="Records">Where the call keeps its records (<see cref="AgentLegCalls.RecordsOf"/>): the ledger of its leg run among them.</param>
public sealed record AgentBuildCall(string Id, IReadOnlyList<string> Legs, bool KeepGoing, string Records)
{
    /// <summary>What the answer names a red leg's log by, given its path (<see cref="Runtime.HandedPlaces.Named"/>): null where it names it by nothing, its last lines beside its digest then.</summary>
    public Func<string, string?> LogNamed { get; init; } = AgentLegCalls.NamesNothing;

    /// <summary>The id <c>read_result</c> reads a red leg's digest's items by, given the log's path - null where the answer names no log - and its digest (<see cref="Runtime.KeptResults.HandDigest"/>): the log's id where one is named, else the digest's own.</summary>
    public Func<string?, Results.ResultDigest, string?> DigestRead { get; init; } = AgentLegCalls.ReadsNothing;

    /// <summary>
    /// What the call's legs hold of the main tree once each that works in it is admitted, for its work - a side-task's
    /// hold of the main tree's write lock, handed by its runtime (<see cref="Runs.LegRunRequest.TreeHold"/>) - or
    /// <see langword="null"/> where they hold nothing of it: a step's agent's legs work in its own tree.
    /// </summary>
    public Func<CancellationToken, Task<IDisposable?>>? HoldTree { get; init; }
}

/// <summary>One call of <c>run_runner</c>: its id, the runner, its legs, the values of its action's inputs, and where the call keeps its records.</summary>
/// <param name="Id">The call's id, as the run's stored stream records it.</param>
/// <param name="Runner">The runner, as <c>predefinedRunners</c> names it.</param>
/// <param name="Legs">The legs it runs on; empty for the runner's own.</param>
/// <param name="Inputs">
/// A value for each of its action's inputs the call gives, by the input's name, an agent's call's
/// (<see cref="Runners.InputsGiven.Agent"/>): each path a value names judged by the agent's own place tables, the path as
/// the call gave it, relative to the tree the agent works in.
/// </param>
/// <param name="Records">Where the call keeps its records (<see cref="AgentLegCalls.RecordsOf"/>): the ledger of its leg run among them.</param>
public sealed record AgentRunnerCall(string Id, string Runner, IReadOnlyList<string> Legs, Runners.InputsGiven Inputs, string Records)
{
    /// <summary>What the answer names a red leg's log by, given its path (<see cref="Runtime.HandedPlaces.Named"/>): null where it names it by nothing, its last lines beside its digest then.</summary>
    public Func<string, string?> LogNamed { get; init; } = AgentLegCalls.NamesNothing;

    /// <summary>The id <c>read_result</c> reads a red leg's digest's items by, given the log's path - null where the answer names no log - and its digest (<see cref="Runtime.KeptResults.HandDigest"/>): the log's id where one is named, else the digest's own.</summary>
    public Func<string?, Results.ResultDigest, string?> DigestRead { get; init; } = AgentLegCalls.ReadsNothing;

    /// <summary>
    /// What the call's legs hold of the main tree once each that works in it is admitted, for its work - a side-task's
    /// hold of the main tree's write lock, handed by its runtime (<see cref="Runs.LegRunRequest.TreeHold"/>) - or
    /// <see langword="null"/> where they hold nothing of it: a step's agent's legs work in its own tree.
    /// </summary>
    public Func<CancellationToken, Task<IDisposable?>>? HoldTree { get; init; }

    /// <summary>
    /// What follows the runner's writes of the tree where it writes it - the run's codebase graph synced by what the tree
    /// holds now, as every write is followed - run by the call's legs inside what they hold of the tree, as the last that
    /// worked in it leaves (<see cref="Runs.LegRunRequest.TreeWritten"/>), so it reads the tree as the runner left it; null
    /// where nothing follows.
    /// </summary>
    public Func<Task>? TreeWritten { get; init; }
}

/// <summary>One call of <c>list_tests</c>: its id, the leg whose tests it lists, and where the call keeps its records.</summary>
/// <param name="Id">The call's id, as the run's stored stream records it.</param>
/// <param name="Leg">The leg, one the configuration declares.</param>
/// <param name="Records">Where the call keeps its records (<see cref="AgentLegCalls.RecordsOf"/>): the ledger of its leg run among them.</param>
public sealed record AgentListTestsCall(string Id, string Leg, string Records)
{
    /// <summary>The name, or part of one, the units and tests answered hold; null for every one.</summary>
    public string? Name { get; init; }

    /// <summary>What the answer names a red leg's log by, given its path (<see cref="Runtime.HandedPlaces.Named"/>): null where it names it by nothing, its last lines beside its digest then.</summary>
    public Func<string, string?> LogNamed { get; init; } = AgentLegCalls.NamesNothing;

    /// <summary>The id <c>read_result</c> reads a red leg's digest's items by, given the log's path - null where the answer names no log - and its digest (<see cref="Runtime.KeptResults.HandDigest"/>): the log's id where one is named, else the digest's own.</summary>
    public Func<string?, Results.ResultDigest, string?> DigestRead { get; init; } = AgentLegCalls.ReadsNothing;

    /// <summary>
    /// What the call's leg holds of the main tree once it is admitted, for its work - a side-task's hold of the main tree's
    /// write lock, handed by its runtime (<see cref="Runs.LegRunRequest.TreeHold"/>) - or <see langword="null"/> where it
    /// holds nothing of it: a step's agent's legs work in its own tree.
    /// </summary>
    public Func<CancellationToken, Task<IDisposable?>>? HoldTree { get; init; }
}

/// <summary>
/// What one <c>list_tests</c> call came to: each unit the leg's runner lists on the leg's own build, with the names its tests
/// are listed by (<see cref="Testing.Affected.LegListedUnit"/>) - or why it lists none, nothing of it run or its build not
/// passed - with the leg's verdict and, where its build failed, its red entry as a leg step hands it.
/// </summary>
/// <param name="Units">Each unit listed, in the listing's order; null where none was listed.</param>
/// <param name="Reason">Why nothing was listed; null where the leg listed its tests.</param>
public sealed record AgentTestListing(IReadOnlyList<Testing.Affected.LegListedUnit>? Units, string? Reason) : IAgentLegRunAnswer
{
    /// <summary>The leg run's verdict, as the ledger spells it (<see cref="Execution.Verdicts.Display"/>); empty where no leg reached one.</summary>
    public string Verdict { get; init; } = string.Empty;

    /// <summary>What the leg's line said beside its verdict; null where it said nothing.</summary>
    public string? Detail { get; init; }

    /// <summary>Where the leg run the call made keeps its records; null where none was made.</summary>
    public string? RunDirectory { get; init; }

    /// <inheritdoc/>
    public Runs.LegsWaited Waited { get; init; } = Runs.LegsWaited.None;

    /// <summary>A red leg's entry, as a leg step hands it (<see cref="Orchestration.Flow.LegRedEntry.Of"/>): where its build failed; null otherwise.</summary>
    public JsonObject? Red { get; init; }

    /// <summary>
    /// What the leg showed where it listed nothing and is not red - it reached no verdict of its own - by the owner of a red
    /// leg's entry (<see cref="Orchestration.Flow.LegRedEntry.Unpassed"/>); null where it listed its tests, is red, or no leg ran.
    /// </summary>
    public JsonObject? Unpassed { get; init; }

    /// <inheritdoc/>
    public Results.EndMend? Mend { get; init; }

    /// <inheritdoc/>
    public bool Done => Units is not null;

    /// <summary>
    /// This listing with what holds <paramref name="part"/> alone, whatever its case: a unit whose own name does, whole, and of
    /// any other the tests whose names do. As it is where no part is given, or nothing was listed.
    /// </summary>
    /// <param name="part">The name, or part of one; null for every one.</param>
    public AgentTestListing Holding(string? part)
    {
        return part is null || Units is null ? this : this with
        {
            Units = [.. Units
                .Select(unit => Holds(unit.Name) ? unit : unit with { Tests = [.. unit.Tests.Where(Holds)], Off = [.. unit.Off.Where(Holds)] })
                .Where(unit => unit.Tests.Count > 0 || Holds(unit.Name))],
            Of = Units.Count,
        };

        bool Holds(string name) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>How many units the leg's runner lists, where the answer holds those of one name alone (<see cref="Holding"/>); null where it holds them all.</summary>
    public int? Of { get; init; }

    /// <summary>A call that listed nothing, saying why.</summary>
    /// <param name="why">Why nothing was listed.</param>
    public static AgentTestListing Refused(string why) => new(null, why);
}

/// <summary>
/// What one <c>build_leg</c> or <c>run_runner</c> call came to: the leg step's own output (<see cref="Output"/>) - whether
/// every leg passed, the exit, each leg's verdict, each red leg's entry and where the run's records are - or why nothing
/// was run.
/// </summary>
/// <param name="Output">The output a leg step of the same work answers with; null where nothing was run.</param>
/// <param name="Refusal">Why nothing was run; null where the legs ran.</param>
public sealed record AgentLegRun(JsonObject? Output, string? Refusal)
{
    /// <summary>Who mends what ended its legs, where no change of the code does (<see cref="IAgentLegRunAnswer.Mend"/>).</summary>
    public Results.EndMend? Mend { get; init; }

    /// <summary>Whether every leg passed.</summary>
    public bool Passed => Output?["passed"] is JsonValue passed && passed.TryGetValue<bool>(out var yes) && yes;

    /// <summary>A call that ran nothing, saying why.</summary>
    /// <param name="why">Why nothing was run.</param>
    public static AgentLegRun Refused(string why) => new(null, why);
}

/// <summary>
/// What the leg tools share: their names, where each call keeps its records - one folder of its own for each call, under
/// its tool's folder of the step's directory, named by the call's id - what <c>list_tests</c>, <c>build_leg</c> and
/// <c>run_runner</c> are told they do and take, and what each of their calls answered, as the agent is given it and the
/// call's records keep it.
/// </summary>
public static class AgentLegCalls
{
    /// <summary><c>list_tests</c>'s name, as the runtime offers it and an agent calls it.</summary>
    public const string ListTestsToolName = "list_tests";

    /// <summary><c>build_leg</c>'s name, as the runtime offers it and an agent calls it.</summary>
    public const string BuildToolName = "build_leg";

    /// <summary><c>run_runner</c>'s name, as the runtime offers it and an agent calls it.</summary>
    public const string RunRunnerToolName = "run_runner";

    /// <summary>The file, in a <c>list_tests</c>, <c>build_leg</c> or <c>run_runner</c> call's own folder, that holds the call and what it answered, as the agent was given it.</summary>
    public const string CallFileName = "call.json";

    /// <summary>
    /// Each leg tool's folder of the step's directory, which keeps a folder of its own for each of its calls, in the
    /// registry's order of the tools: <c>measures/</c> as the first release of the tool wrote it.
    /// </summary>
    public static IReadOnlyList<(string Tool, string Directory)> Directories { get; } =
    [
        (AgentMeasureSupport.ToolName, AgentMeasureSupport.RecordsDirectoryName),
        (ListTestsToolName, "listings"),
        (BuildToolName, "builds"),
        (RunRunnerToolName, "runner-runs"),
    ];

    /// <summary>The leg tools by name, in the registry's order, as a sentence names them: "measure, list_tests, build_leg and run_runner".</summary>
    public static string Named { get; } = ReportText.Listed(Directories.Select(each => each.Tool), "and");

    /// <summary>Whether <paramref name="said"/>, what a <c>build_leg</c> or <c>run_runner</c> call's legs came to as a leg step answers it, says that every leg passed.</summary>
    internal static bool Passed(JsonObject said) => said["passed"] is JsonValue passed && passed.TryGetValue<bool>(out var yes) && yes;

    /// <summary>What names no file: the namer of a call no runtime made, whose answer names no log.</summary>
    public static Func<string, string?> NamesNothing { get; } = _ => null;

    /// <summary>A call's reader of digests where none is given: no red leg's digest is read by an id.</summary>
    public static Func<string?, Results.ResultDigest, string?> ReadsNothing { get; } = (_, _) => null;

    /// <summary>Whether <paramref name="tool"/> is one of the leg tools (<see cref="Directories"/>, the one list of them).</summary>
    /// <param name="tool">A tool's name, as an agent calls it.</param>
    public static bool IsOne(string tool) => Directories.Any(each => each.Tool == tool);

    /// <summary>What every leg tool is told of how long its legs waited (<see cref="Runs.LegWaits"/>).</summary>
    public const string WaitedTold =
        "Where a leg was held back by its machine before its work was let start, waited says for what - its queue, its memory or room on its "
        + "disk - or by another run in its tree (lock), and for how many seconds: time of the call that no build or test took.";

    /// <summary>What each leg tool reads of files run beside (<see cref="Runtime.AgentTools.LetsReadsBy"/>) is told of them: what the leg writes they may not see.</summary>
    public const string ReadBesideTold =
        "A read of files asked after this call in the same message does not wait for it and sees them as they stand meanwhile: ask for what the leg writes once this has answered.";

    /// <summary>What <c>measure</c> and <c>build_leg</c> are told of where their legs built (<see cref="BuiltIn"/>).</summary>
    public const string BuiltTold =
        "built names where each leg builds, so nothing has to be looked for: its build directory, and as outputs each file its project declares the build "
        + "to make - from your tree's root where it is in it, else as the leg's machine spells it.";

    /// <summary>
    /// Where each leg of <paramref name="lines"/> builds, as an agent whose tree is <paramref name="tree"/> is told it: the leg,
    /// its build directory and each file its project declares the build to make, a path in the agent's tree from its root with
    /// forward slashes, and any other as the leg's machine spells it; null where none of them builds.
    /// </summary>
    /// <param name="tree">The tree the agent works in.</param>
    /// <param name="lines">The legs' lines.</param>
    internal static JsonArray? BuiltIn(string tree, IEnumerable<LedgerLine> lines)
    {
        var built = lines.Where(line => line.Tree?.Build is not null).Select(line =>
        {
            var build = line.Tree!.Build!;
            var said = new JsonObject { ["leg"] = line.Leg, ["directory"] = Said(build.Directory) };

            if (build.Outputs.Count > 0)
            {
                said["outputs"] = new JsonArray([.. build.Outputs.Select(output => (JsonNode)Said(output))]);
            }

            return (JsonNode)said;
        }).ToArray();

        return built.Length == 0 ? null : new JsonArray(built);

        string Said(string path) => PlatformPaths.RelativeAsWritten(tree, path) ?? path;
    }

    /// <summary>What <c>list_tests</c> is told it does.</summary>
    public const string ListTestsTold =
        "Lists the tests of a leg this run's configuration declares: builds the leg where this run works, as measure builds it, and asks its test "
        + "runner for what it lists of that build, running none of its tests - or, where this run listed the leg on a tree that held the same already, answers from that listing and builds nothing. "
        + "Give name, a class's or part of any unit's or test's name, for those alone: a whole suite's listing is long. Answers each unit the runner lists, with the names its tests are "
        + "listed by, one name to a line, each exactly as the listing names it and as measure takes it in tests - a unit's own name runs the unit "
        + "whole, a test's that test alone where its runner can be given one, else the unit that holds it - and, as off, the names whose tests the runner runs none of: skipped or disabled, or run only "
        + "where that is asked for, so a measure naming one runs none of the leg's tests and measures nothing. A leg whose runner no "
        + "shard strategy of this harness lists, or whose runner cannot be given a choice of its tests, lists nothing and says why - refused before "
        + "the build where that is known then, nothing run, the answer holding the reason alone; where it is met only after the build, it fails the "
        + "leg, its answer holding red - and so does one "
        + "whose build or listing failed, its answer holding red: the phase that did not pass, the digest of what it printed with the lines it does not hold, "
        + "and its log - its path where you may open it, else the id read_result gives it by, or nothing where your policy keeps you from it, its last lines beside the digest then and where the log does not read. Where this machine cannot hold an agent's work inside the isolation the configuration requires, "
        + "nothing is run. " + ReadBesideTold + " " + WaitedTold + " " + MendTold + " The answer names where the run's records are. " + Runtime.AgentTools.PagedAnswer;

    /// <summary>
    /// What <c>list_tests</c> takes, as its input schema says it: <c>leg</c> one of <paramref name="legs"/> where it names
    /// any - the registry's row names none, as <c>run_runner</c>'s names no runner.
    /// </summary>
    /// <param name="legs">The legs the repository declares, by name, in its configuration's order.</param>
    public static string ListTestsAsked(IReadOnlyList<string> legs)
    {
        ArgumentNullException.ThrowIfNull(legs);

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("leg"),
            ["properties"] = new JsonObject
            {
                ["leg"] = LegChosen(legs, "The leg whose tests to list, one this run's configuration declares."),
                ["name"] = new JsonObject { ["type"] = "string", ["description"] = "A unit's or a test's name, or part of one, in any case: only the units and tests whose names hold it are answered. Absent for every one of the leg." },
            },
        }.ToText(AgentEnvelope.Written);
    }

    /// <summary>
    /// A member that takes one leg of <paramref name="legs"/> - an enumeration of them where there are any, the registry's
    /// row naming none - said by <paramref name="description"/>: the one form every leg tool takes a leg in.
    /// </summary>
    /// <param name="legs">The legs the repository declares, by name, in its configuration's order.</param>
    /// <param name="description">What the member is said to be.</param>
    public static JsonObject LegChosen(IReadOnlyList<string> legs, string description)
    {
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        return OneOf(legs, description);
    }

    /// <summary>
    /// A string that is one of <paramref name="names"/> - an enumeration of them where there are any, else any text, which
    /// the tool's service holds to the configuration - said by <paramref name="description"/> where one is given: the one
    /// form a leg, or a leg set, is taken in, alone (<see cref="LegChosen"/>) or as an item of a tool's <c>legs</c>.
    /// </summary>
    private static JsonObject OneOf(IReadOnlyList<string> names, string? description)
    {
        var one = new JsonObject { ["type"] = "string" };

        if (description is not null)
        {
            one["description"] = description;
        }

        if (names.Count > 0)
        {
            one["enum"] = new JsonArray([.. names.Select(name => (JsonNode)name)]);
        }

        return one;
    }

    /// <summary>
    /// What a <c>list_tests</c> call answered, as the agent is given it and its records keep it (<see cref="CallFileName"/>):
    /// the leg it asked of and whether it was listed, then each unit listed with the names its tests are listed by and those
    /// its runner runs no test of (<see cref="Testing.Affected.LegListedUnit.Off"/>) - or the
    /// verdict, its detail, why nothing was listed and the leg's red or unpassed entry - where the run's records are, and
    /// where the call's own are.
    /// </summary>
    /// <param name="call">The call, as the agent made it.</param>
    /// <param name="listing">What it came to.</param>
    public static JsonObject ListedSaid(AgentListTestsCall call, AgentTestListing listing)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(listing);

        var said = new JsonObject { ["leg"] = call.Leg, ["listed"] = listing.Done };

        if (listing.Of is { } of)
        {
            said["name"] = call.Name;
            said["holding"] = $"{(listing.Units!.Count == 0 ? "none" : listing.Units.Count.ToString(CultureInfo.InvariantCulture))} of the leg's {ReportText.Counted(of, "unit")}";
        }

        if (listing.Units is { } units)
        {
            said["units"] = new JsonArray([.. units.Select(unit =>
            {
                var one = new JsonObject
                {
                    ["unit"] = unit.Name,
                    ["tests"] = new JsonArray([.. unit.Tests.Select(test => (JsonNode)test)]),
                };

                // The names its runner runs no test of, which a call that names them runs nothing of.
                if (unit.Off.Count > 0)
                {
                    one["off"] = new JsonArray([.. unit.Off.Select(name => (JsonNode)name)]);
                }

                return (JsonNode)one;
            })]);
        }

        return AgentMeasureSupport.WithRun(said, listing, call.Records);
    }

    /// <summary>What <c>build_leg</c> is told it does.</summary>
    public const string BuildTold =
        "Builds legs this run's configuration declares, as a build step builds them, where this run works, and tests nothing: a proof that what is "
        + "written builds, before any test is run. Answers whether every leg built, each leg's verdict, and for each that did not, red: the phase that "
        + "did not pass, the digest of what it printed with the lines it does not hold, its log - its path where you may open it, else the id read_result gives it by, or nothing where your policy keeps you from it, its last lines beside the digest then and where the log does not read, and the units that failed to "
        + "build. With keep_going each leg's build goes on past the first units that fail, so every one is named. A leg that is not declared is "
        + "refused, and where this machine cannot hold an agent's work inside the isolation the configuration requires, nothing is run. " + ReadBesideTold + " " + BuiltTold + " " + WaitedTold + " " + MendTold + " The answer "
        + "names where the run's records are.";

    /// <summary>
    /// What <c>build_leg</c> takes, as its input schema says it: its legs, each one of <paramref name="legs"/> and
    /// <paramref name="legSets"/> where they name any - the registry's row names none - and whether each goes on past its
    /// failing units.
    /// </summary>
    /// <param name="legs">The legs the repository declares, by name, in its order.</param>
    /// <param name="legSets">The leg sets it declares, by name, in its order.</param>
    public static string BuildAsked(IReadOnlyList<string> legs, IReadOnlyList<string> legSets)
        => new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("legs"),
            ["properties"] = new JsonObject
            {
                ["legs"] = LegsMember(legs, legSets, "The legs to build, each a leg or a leg set this run's configuration declares."),
                ["keep_going"] = new JsonObject { ["type"] = "boolean", ["description"] = "Whether each leg's build goes on past the units that fail to build, so every one is named." },
            },
        }.ToText(AgentEnvelope.Written);

    /// <summary>
    /// A leg tool's <c>legs</c>: at least one, each one of <paramref name="legs"/> and <paramref name="legSets"/> where they
    /// name any, else any text, which the tool's service holds to the configuration.
    /// </summary>
    private static JsonObject LegsMember(IReadOnlyList<string> legs, IReadOnlyList<string> legSets, string description)
    {
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(legSets);

        return new JsonObject { ["type"] = "array", ["items"] = OneOf([.. legs, .. legSets], description: null), ["minItems"] = 1, ["description"] = description };
    }

    /// <summary>What <c>run_runner</c> is told it does.</summary>
    public const string RunRunnerTold =
        "Runs a runner this run's configuration declares (its predefinedRunners) on its legs, as a run step runs it, where this run works: the "
        + "runner's own phases or action steps alone, with the values you give the inputs its action declares - never a command of yours. Answers "
        + "whether every leg passed, each leg's verdict, and for each that did not, red: the phase that did not pass, the digest of what it printed "
        + "with the lines it does not hold, and its log - its path where you may open it, else the id read_result gives it by, or nothing where your policy keeps you from it, its last lines beside the digest then and where the log does not read. A runner that writes the tree runs in your tree itself, and is refused "
        + "where you write no file or your step narrows what you write, for its writes cannot be held to them. A leg that is not declared, one "
        + "outside the runner's own where it names them, or one none of the runner's steps runs on, an input its action does not declare, a value "
        + "for an input the runner's .env or secrets supply, a value for an input that declares no kind, and a secret given "
        + "as a value are refused, and where this "
        + "machine cannot hold an agent's work inside the isolation the configuration requires, nothing is run. " + WaitedTold + " " + MendTold + " The answer names where the run's "
        + "records are.";

    /// <summary>
    /// What <c>run_runner</c> takes, as its input schema says it - one closed object, no <c>anyOf</c> at its top, which the
    /// Claude API refuses: <c>runner</c> one of <paramref name="runners"/> where it names any - the registry's row names
    /// none, as <c>web_search</c>'s names no source - its legs, each one of <paramref name="legs"/> and
    /// <paramref name="legSets"/> where they name any, and its <c>inputs</c>, typed by <paramref name="inputs"/>
    /// (<see cref="AgentRunnerInputs.Member"/>).
    /// </summary>
    /// <param name="runners">The runners the repository declares, by name.</param>
    /// <param name="legs">The legs it declares, by name, in its order.</param>
    /// <param name="legSets">The leg sets it declares, by name, in its order.</param>
    /// <param name="inputs">The inputs each runner's call may give a value, by the runner's name.</param>
    public static string RunRunnerAsked(
        IReadOnlyList<string> runners,
        IReadOnlyList<string> legs,
        IReadOnlyList<string> legSets,
        IReadOnlyDictionary<string, IReadOnlyList<Runners.ActionInput>> inputs)
    {
        ArgumentNullException.ThrowIfNull(runners);

        var runner = new JsonObject { ["type"] = "string", ["description"] = "The runner, as this run's configuration names it under predefinedRunners." };

        if (runners.Count > 0)
        {
            runner["enum"] = new JsonArray([.. runners.Select(name => (JsonNode)name)]);
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("runner"),
            ["properties"] = new JsonObject
            {
                ["runner"] = runner,
                ["legs"] = LegsMember(
                    legs,
                    legSets,
                    "The legs it runs on, each a leg or a leg set this run's configuration declares - among the runner's own where it names them; the runner's own where it is left out."),
                ["inputs"] = AgentRunnerInputs.Member(runners, inputs),
            },
        }.ToText(AgentEnvelope.Written);
    }

    /// <summary>
    /// Where the call <paramref name="callId"/> of the leg tool <paramref name="tool"/>, of the step kept at
    /// <paramref name="stepDirectory"/>, keeps its records: its tool's folder of the step's directory
    /// (<see cref="Directories"/>), and in it a folder named by the call's id (<see cref="AgentCallRecords.NameOf"/>) - the
    /// ledger of the leg run it made, the failing log of each red leg where the step works in an agent's worktree, and what
    /// it answered.
    /// </summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    /// <param name="tool">The leg tool, by its name.</param>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <exception cref="ArgumentException"><paramref name="tool"/> is no leg tool.</exception>
    public static string RecordsOf(string stepDirectory, string tool, string callId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepDirectory);

        var directory = Directories.FirstOrDefault(each => each.Tool == tool).Directory
            ?? throw new ArgumentException($"'{tool}' is no leg tool: they are {string.Join(", ", Directories.Select(each => each.Tool))}", nameof(tool));

        return Path.Combine(stepDirectory, directory, AgentCallRecords.NameOf(callId));
    }

    /// <summary>
    /// What a <c>build_leg</c> or <c>run_runner</c> call answered, as the agent is given it and its records keep it
    /// (<see cref="CallFileName"/>): what it asked, said back, then the leg step's output it came to - or why nothing ran -
    /// and where the call's own records are.
    /// </summary>
    /// <param name="asked">What the call asked, as its answer says it back.</param>
    /// <param name="run">What it came to.</param>
    /// <param name="records">Where the call keeps its records.</param>
    public static JsonObject Said(JsonObject asked, AgentLegRun run, string records)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(run);

        var said = (JsonObject)asked.Copy();

        if (run.Output is { } output)
        {
            foreach (var (name, value) in output)
            {
                said[name] = value?.Copy();
            }
        }
        else
        {
            said["passed"] = false;
            said["refused"] = run.Refusal;
        }

        SayMend(said, run.Mend);
        said["records"] = records;

        return said;
    }

    /// <summary>The member of a leg tool's answer that says who mends what ended its legs, where no change of the code does.</summary>
    public const string MendMember = "mend";

    /// <summary>What every leg tool is told of an answer's <see cref="MendMember"/>.</summary>
    public const string MendTold =
        "Where what ended a leg is nothing the code is at fault for, mend says by whom it is put right: person - the harness refused, or the machine or the "
        + "configuration did not let it run, file naming the one refused where one was - or time - another run or process stood in the way, so "
        + "ask again later. It shows nothing of the code: report no problem of the code for it, and change none, unless you changed that file yourself.";

    /// <summary>Writes <paramref name="mend"/> into the answer <paramref name="said"/>; nothing where there is none.</summary>
    /// <param name="said">The answer.</param>
    /// <param name="mend">The mark.</param>
    internal static void SayMend(JsonObject said, Results.EndMend? mend)
    {
        if (Results.LedgerMend.Of(mend) is not { } written)
        {
            return;
        }

        said[MendMember] = written.By;

        if (written.File is { } file)
        {
            said["file"] = file;
        }
    }

    /// <summary>
    /// Whether the leg tool's call <paramref name="call"/> was ended by what no change of the code mends, as its own record says it; false for any other call,
    /// for one whose record says nothing of it, and where the record does not read: what it showed is then taken for what it may be, a finding of the code.
    /// </summary>
    /// <param name="fileSystem">Reads the record.</param>
    /// <param name="steps">The directory that holds each step of the agent's.</param>
    /// <param name="call">The call.</param>
    public static bool ShowsNothingOfTheCode(FileSystem.IFileSystem fileSystem, string steps, AgentCitedCall call)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(call);

        if (!IsOne(call.Tool))
        {
            return false;
        }

        var file = Path.Combine(RecordsOf(Path.Combine(steps, call.Step), call.Tool, call.Id), call.Tool == AgentMeasureSupport.ToolName ? AgentMeasureSupport.RecordFileName : CallFileName);

        try
        {
            return fileSystem.IsFileOrUnlooked(file)
                && Json.JsonDepth.ParseNode(FileSystem.WholeFiles.ReadAllText(fileSystem, file)) is JsonObject said
                && said[MendMember] is JsonValue mend && mend.TryGetValue<string>(out var word)
                && Results.EndMends.Read(word) != Results.EndMendedBy.Code;
        }
        catch (Exception unread) when (unread is System.Text.Json.JsonException || Results.KnownCauses.Answerable(unread) || Results.KnownCauses.FileFailure(unread))
        {
            return false;
        }
    }
}
