using System.Text.Json.Nodes;

namespace DssHarness.Core.Agents;

/// <summary>
/// A run's leg tools: how its agent builds, tests and runs what the repository declares - <c>measure</c>, <c>build_leg</c>
/// and <c>run_runner</c> - each call run as a leg step's legs are, where the agent works, its records kept under the
/// call's own id in the step's directory (<see cref="AgentLegCalls.RecordsOf"/>). Each is given where its row of the
/// registry gives it to the agent's ground (<see cref="Runtime.AgentTools.GivenOn(Policy.AgentPolicyGround, string)"/>),
/// the one rule the engine builds them by for a reason step and a side-task alike, the tool runtime offers them by and the
/// Claude Code client serves them by; and where there is something for it to run - legs for <c>measure</c> and
/// <c>build_leg</c>, runners for <c>run_runner</c>.
/// </summary>
public sealed record AgentLegs
{
    /// <summary>Answers one <c>measure</c> call: runs what it asks and says what it showed, or why it could not be measured; null where the repository declares no leg.</summary>
    public Func<AgentMeasureCall, CancellationToken, Task<AgentMeasureAnswer>>? Measure { get; init; }

    /// <summary>Answers one <c>build_leg</c> call: builds the legs it names, as a build step builds them; null where the repository declares no leg.</summary>
    public Func<AgentBuildCall, CancellationToken, Task<AgentLegRun>>? Build { get; init; }

    /// <summary>Answers one <c>run_runner</c> call: runs the runner it names, as a run step runs it; null where the repository declares no runner.</summary>
    public Func<AgentRunnerCall, CancellationToken, Task<AgentLegRun>>? RunRunner { get; init; }

    /// <summary>The runners the repository declares, by name, in its order: what <c>run_runner</c>'s schema takes.</summary>
    public IReadOnlyList<string> Runners { get; init; } = [];

}

/// <summary>One call of <c>build_leg</c>: its id, the legs it builds, whether each goes on past its failing units, and where the call keeps its records.</summary>
/// <param name="Id">The call's id, as the run's stored stream records it.</param>
/// <param name="Legs">The legs to build, each one the configuration declares.</param>
/// <param name="KeepGoing">Whether each leg's build goes on past the units that fail to build, so its answer names every one.</param>
/// <param name="Records">Where the call keeps its records (<see cref="AgentLegCalls.RecordsOf"/>): the ledger of its leg run among them.</param>
public sealed record AgentBuildCall(string Id, IReadOnlyList<string> Legs, bool KeepGoing, string Records)
{
    /// <summary>Whether the agent may read a file, by its path: a red leg's log is named in the answer only where it may.</summary>
    public Func<string, bool> Reads { get; init; } = AgentLegCalls.ReadsNothing;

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
/// <param name="Inputs">A value for each of its action's inputs the call gives, by the input's name.</param>
/// <param name="Records">Where the call keeps its records (<see cref="AgentLegCalls.RecordsOf"/>): the ledger of its leg run among them.</param>
public sealed record AgentRunnerCall(string Id, string Runner, IReadOnlyList<string> Legs, IReadOnlyDictionary<string, string> Inputs, string Records)
{
    /// <summary>Whether the agent may read a file, by its path: a red leg's log is named in the answer only where it may.</summary>
    public Func<string, bool> Reads { get; init; } = AgentLegCalls.ReadsNothing;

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

/// <summary>
/// What one <c>build_leg</c> or <c>run_runner</c> call came to: the leg step's own output (<see cref="Output"/>) - whether
/// every leg passed, the exit, each leg's verdict, each red leg's entry and where the run's records are - or why nothing
/// was run.
/// </summary>
/// <param name="Output">The output a leg step of the same work answers with; null where nothing was run.</param>
/// <param name="Refusal">Why nothing was run; null where the legs ran.</param>
public sealed record AgentLegRun(JsonObject? Output, string? Refusal)
{
    /// <summary>Whether every leg passed.</summary>
    public bool Passed => Output?["passed"] is JsonValue passed && passed.TryGetValue<bool>(out var yes) && yes;

    /// <summary>A call that ran nothing, saying why.</summary>
    /// <param name="why">Why nothing was run.</param>
    public static AgentLegRun Refused(string why) => new(null, why);
}

/// <summary>
/// What the leg tools share: their names, where each call keeps its records - one folder of its own for each call, under
/// its tool's folder of the step's directory, named by the call's id - what <c>build_leg</c> and <c>run_runner</c> are told
/// they do and take, and what each of their calls answered, as the agent is given it and the call's records keep it.
/// </summary>
public static class AgentLegCalls
{
    /// <summary><c>build_leg</c>'s name, as the runtime offers it and an agent calls it.</summary>
    public const string BuildToolName = "build_leg";

    /// <summary><c>run_runner</c>'s name, as the runtime offers it and an agent calls it.</summary>
    public const string RunRunnerToolName = "run_runner";

    /// <summary>The file, in a <c>build_leg</c> or <c>run_runner</c> call's own folder, that holds the call and what it answered, as the agent was given it.</summary>
    public const string CallFileName = "call.json";

    /// <summary>Each leg tool's folder of the step's directory, which keeps a folder of its own for each of its calls: <c>measures/</c> as the first release of the tool wrote it.</summary>
    public static IReadOnlyList<(string Tool, string Directory)> Directories { get; } =
    [
        (AgentMeasureSupport.ToolName, AgentMeasureSupport.RecordsDirectoryName),
        (BuildToolName, "builds"),
        (RunRunnerToolName, "runner-runs"),
    ];

    /// <summary>What reads no file: the reader of a call no runtime made, whose answer names no log.</summary>
    public static Func<string, bool> ReadsNothing { get; } = _ => false;

    /// <summary>Whether <paramref name="tool"/> is one of the leg tools (<see cref="Directories"/>, the one list of them).</summary>
    /// <param name="tool">A tool's name, as an agent calls it.</param>
    public static bool IsOne(string tool) => Directories.Any(each => each.Tool == tool);

    /// <summary>What <c>build_leg</c> is told it does.</summary>
    public const string BuildTold =
        "Builds legs this run's configuration declares, as a build step builds them, where this run works, and tests nothing: a proof that what is "
        + "written builds, before any test is run. Answers whether every leg built, each leg's verdict, and for each that did not, red: the phase that "
        + "did not pass, the digest of what it printed with the lines it does not hold, its log where you may read it, and the units that failed to "
        + "build. With keep_going each leg's build goes on past the first units that fail, so every one is named. A leg that is not declared is "
        + "refused, and where this machine cannot hold an agent's work inside the isolation the configuration requires, nothing is run. The answer "
        + "names where the run's records are.";

    /// <summary>What <c>build_leg</c> takes, as its input schema says it.</summary>
    public const string BuildAsked =
        """
        {"type":"object","additionalProperties":false,"required":["legs"],"properties":{
        "legs":{"type":"array","items":{"type":"string"},"minItems":1,"description":"The legs to build, each one this run's configuration declares."},
        "keep_going":{"type":"boolean","description":"Whether each leg's build goes on past the units that fail to build, so every one is named."}}}
        """;

    /// <summary>What <c>run_runner</c> is told it does.</summary>
    public const string RunRunnerTold =
        "Runs a runner this run's configuration declares (its predefinedRunners) on its legs, as a run step runs it, where this run works: the "
        + "runner's own phases or action steps alone, with the values you give the inputs its action declares - never a command of yours. Answers "
        + "whether every leg passed, each leg's verdict, and for each that did not, red: the phase that did not pass, the digest of what it printed "
        + "with the lines it does not hold, and its log where you may read it. A runner that writes the tree runs in your tree itself, and is refused "
        + "where you write no file or your step narrows what you write, for its writes cannot be held to them. A leg that is not declared, one "
        + "outside the runner's own where it names them, or one none of the runner's steps runs on, an input its action does not declare, a value "
        + "for an input the runner's .env or secrets supply, a value beginning with - that the input's pattern does not take, and a secret given "
        + "as a value are refused, and where this "
        + "machine cannot hold an agent's work inside the isolation the configuration requires, nothing is run. The answer names where the run's "
        + "records are.";

    /// <summary>
    /// What <c>run_runner</c> takes, as its input schema says it: <c>runner</c> one of <paramref name="runners"/> where it
    /// names any - the registry's row names none, as <c>web_search</c>'s names no source - its legs, and a value for each
    /// of its action's inputs given.
    /// </summary>
    /// <param name="runners">The runners the repository declares, by name.</param>
    public static string RunRunnerAsked(IReadOnlyList<string> runners)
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
                ["legs"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = "string" },
                    ["minItems"] = 1,
                    ["description"] = "The legs it runs on, each one this run's configuration declares - among the runner's own where it names them; the runner's own where it is left out.",
                },
                ["inputs"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "A value for each of the action's inputs you give, by the input's name; the rest take their defaults.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["additionalProperties"] = false,
                        ["required"] = new JsonArray("name", "value"),
                        ["properties"] = new JsonObject
                        {
                            ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The input, as the action declares it." },
                            ["value"] = new JsonObject { ["type"] = "string", ["description"] = "Its value; never a secret, never one the runner's .env supplies, never beginning with - unless the input's pattern takes it." },
                        },
                    },
                },
            },
        }.ToJsonString(AgentEnvelope.Written);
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

        var said = (JsonObject)asked.DeepClone();

        if (run.Output is { } output)
        {
            foreach (var (name, value) in output)
            {
                said[name] = value?.DeepClone();
            }
        }
        else
        {
            said["passed"] = false;
            said["refused"] = run.Refusal;
        }

        said["records"] = records;

        return said;
    }
}
