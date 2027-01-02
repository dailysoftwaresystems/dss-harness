using System.Text.Json.Serialization;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// <c>agentPolicy.isolation</c>: whether each of the tool's own executions of the agents' work - what builds, tests and
/// runs it, and the repository's hooks over it - may run where this machine has no operating-system isolation.
/// <see cref="Required"/> where nothing is said - nothing the agents wrote is built, tested or run, nor a hook run over
/// it - and <see cref="Preferred"/> runs each with none, said at every execution and in its records. An agent's launch
/// starts under either: a launch that starts a process of the agent's - Claude Code's - runs it inside the mechanism
/// where there is one, and with none where there is none, said at its start and in its records.
/// </summary>
public static class AgentIsolationMode
{
    /// <summary>None of the tool's executions of the agents' work runs without the isolation: each is refused, saying why.</summary>
    public const string Required = "required";

    /// <summary>Each of the tool's executions of the agents' work runs without the isolation where there is none, said every time and in its records.</summary>
    public const string Preferred = "preferred";

    /// <summary>Every value the key takes, in the order help names them.</summary>
    public static IReadOnlyList<string> Modes { get; } = [Required, Preferred];

    /// <summary>The configuration's mode: its own where it names one, <see cref="Required"/> where it names none.</summary>
    /// <param name="config">The configuration.</param>
    public static string Of(HarnessConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return config.AgentPolicy?.Isolation ?? Required;
    }

    /// <summary>Why the configuration's <c>agentPolicy.isolation</c> does not read, where it does not: a value none of <see cref="Modes"/>, matched exactly.</summary>
    /// <param name="policy">The configuration's <c>agentPolicy</c>; null where it has none.</param>
    public static string? Problem(AgentPolicyConfig? policy)
        => policy?.Isolation is { } given && !Modes.Contains(given, StringComparer.Ordinal)
            ? $"agentPolicy.isolation '{given}' is none of: {string.Join(", ", Modes)}"
            : null;
}

/// <summary>What a launch's records say of the isolation its agent ran under.</summary>
/// <param name="Mode">The configuration's mode (<see cref="AgentIsolationMode"/>).</param>
public sealed record AgentIsolationRecord(string Mode)
{
    /// <summary>The mechanism it ran inside; null where none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mechanism { get; init; }

    /// <summary>That mechanism's version; null where none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Version { get; init; }

    /// <summary>What that mechanism left reached outside on this machine; null where nothing, or where there was none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Leaves { get; init; }

    /// <summary>What holding the directories above its guarded places cost what ran under that mechanism; null where nothing, or where there was none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AnchorCost { get; init; }

    /// <summary>Why it ran inside none; null where it ran inside one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? None { get; init; }

    /// <summary>What of the Windows machine's files that the isolation hides it could read all the same, each said with why, in a WSL distribution; null where nothing.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Readable { get; init; }

    /// <summary>The record as a step's output holds it: each key the record file holds, each left out where it holds none.</summary>
    public System.Text.Json.Nodes.JsonObject ToOutput()
    {
        var output = new System.Text.Json.Nodes.JsonObject { ["mode"] = Mode };

        foreach (var (key, value) in new[] { ("mechanism", Mechanism), ("version", Version), ("leaves", Leaves), ("anchorCost", AnchorCost), ("none", None) })
        {
            if (value is not null)
            {
                output[key] = value;
            }
        }

        if (Readable is { } readable)
        {
            output["readable"] = new System.Text.Json.Nodes.JsonArray([.. readable.Select(said => System.Text.Json.Nodes.JsonValue.Create(said))]);
        }

        return output;
    }
}

/// <summary>
/// The decision of the operating system's isolation for one thing that runs what an agent may have written - a launch of
/// an agent, or one of the tool's own executions of an agent's work: the configuration's mode, the mechanism proved on
/// this machine, or why there is none and what would give one. The one place either is said and recorded - and an
/// execution refused - so the two never answer the same mode two ways; and, once it has run, the one question of whether
/// anything goes on over what it ran over (<see cref="AfterwardAsync(CancellationToken)"/>). Disposed once it has run, it
/// takes its temporary directory away.
/// </summary>
/// <param name="Mode">The configuration's mode (<see cref="AgentIsolationMode"/>).</param>
/// <param name="Mechanism">The mechanism, proved on this machine; null where there is none.</param>
/// <param name="Without">Why it runs under no mechanism, as the opening of a sentence; null where it runs under one.</param>
/// <param name="Remedy">What would give it one, where it has none and needs it; null otherwise.</param>
public abstract record IsolationDecision(string Mode, IIsolationMechanism? Mechanism, string? Without, string? Remedy) : IDisposable
{
    private Action? _release;
    private readonly Func<Action<WaitTold>?, CancellationToken, Task<string?>>? _after;

    /// <summary>What takes its temporary directory away, once, as it is disposed; nothing where it has none.</summary>
    public Action? Release { init => _release = value; }

    /// <summary>
    /// What looks, once it has run, at what it left in git's own directories (<see cref="AfterwardAsync(Action{WaitTold}?, CancellationToken)"/>),
    /// telling each wait it makes; nothing where it ran under no mechanism.
    /// </summary>
    public Func<Action<WaitTold>?, CancellationToken, Task<string?>>? After { init => _after = value; }

    /// <summary>Whether it runs under no mechanism though it needs one: there is none to hold it, and what would give one is said.</summary>
    protected bool Unheld => Mechanism is null && Remedy is not null;

    /// <summary>
    /// The place the user keeps credentials in, or the Claude Code directory, that no reader can tell, or the place it hides
    /// whose spellings cannot all be told (<see cref="HiddenSpelt.Untold"/>), which leaves it no mechanism under either mode
    /// (<see cref="EveryMode"/>): said by its one owner (<see cref="UnplacedPlace.Said"/>) where what it would hold is
    /// refused. Null where no such place stands in its way.
    /// </summary>
    public UnplacedPlace? Unplaced { get; init; }

    /// <summary>
    /// Whether what it would hold may not run under either mode, where it has no mechanism: a place the user keeps
    /// credentials in, or a Claude Code directory, that no reader can tell, or a place whose spellings cannot all be told
    /// (<see cref="Unplaced"/>) can be hidden by none, so no execution of the agents' work runs, whatever
    /// <see cref="AgentIsolationMode.Preferred"/> lets, and no launch of an agent begins (<see cref="AgentRunner"/> refuses
    /// its step).
    /// </summary>
    public bool EveryMode => Unplaced is not null;

    /// <summary>
    /// What of the Windows machine's files that it hides what runs can read all the same, each said with why (<see cref="HollowedMounts"/>):
    /// in every record of it, whoever writes it. Empty where nothing, and off a WSL distribution.
    /// </summary>
    public IReadOnlyList<string> Readable { get; init; } = [];

    /// <summary>Why the user's packages could not be copied for its work (<see cref="PersonsPackages"/>), said as it starts; empty where they were, or nothing of it takes any.</summary>
    public IReadOnlyList<string> UnlaidPackages { get; init; } = [];

    /// <summary>What one of its children could read for want of a rule on its own command line, each once (<see cref="Said"/>).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _readable = new(StringComparer.Ordinal);

    /// <summary>Told each thing a child of it could read that was not said as it started (<see cref="Readable"/>), once, as that child starts; null where its record alone says it.</summary>
    public Action<string>? Told { get; set; }

    /// <summary>What says such a thing for a child.</summary>
    protected Action<string> Said()
        => said =>
        {
            if (!Readable.Contains(said, StringComparer.Ordinal) && _readable.TryAdd(said, true))
            {
                Told?.Invoke(said);
            }
        };

    /// <summary>What its records say of it.</summary>
    public AgentIsolationRecord Record => new(Mode)
    {
        Mechanism = Mechanism?.Name,
        Version = Mechanism?.Version,
        Leaves = Mechanism?.Leaves,
        AnchorCost = Mechanism?.AnchorCost,
        None = Mechanism is null ? Without : null,
        Readable = Readable.Concat(_readable.Keys.Order(StringComparer.Ordinal)).ToList() is { Count: > 0 } readable ? readable : null,
    };

    /// <summary>
    /// Asked once what it isolated has run, however it ended, before anything of the tool's goes on over its trees: why
    /// nothing may - what it left in a git directory it wrote that git started outside would go on with as it lies, and the
    /// isolation could not hold: the state of an operation under way, made or changed while it ran, whose continue runs
    /// what its todo says; or a replacement made or moved in a repository whose refs it wrote, which puts other content in
    /// place of an object for every git that reads it - or that git could not say what is there - as a sentence with the
    /// remedy; null where nothing keeps it from going on.
    /// </summary>
    /// <param name="cancellationToken">Stops the look, which lasts as long as git takes to answer it.</param>
    public Task<string?> AfterwardAsync(CancellationToken cancellationToken) => AfterwardAsync(null, cancellationToken);

    /// <summary>
    /// The look <see cref="AfterwardAsync(CancellationToken)"/> makes, each wait of it - git listing a repository's refs,
    /// however many there are - told through <paramref name="told"/> every <see cref="Waits.SaidEvery"/> it lasts.
    /// </summary>
    /// <param name="told">Told where a wait of the look stands; the running operation's teller (<see cref="Waits.Told"/>) where none is given.</param>
    /// <param name="cancellationToken">Stops the look, which lasts as long as git takes to answer it.</param>
    public Task<string?> AfterwardAsync(Action<WaitTold>? told, CancellationToken cancellationToken)
        => _after?.Invoke(told, cancellationToken) ?? Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public void Dispose()
    {
        Interlocked.Exchange(ref _release, null)?.Invoke();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// What is said where it runs with no mechanism though it needs one, and <paramref name="runsWithout"/>: the mode, why
    /// there is none, <paramref name="so"/>, and what would give one - under <see cref="AgentIsolationMode.Preferred"/> never
    /// the configuration's own way past, which is the mode it runs under already
    /// (<see cref="Platform.IsolationPlatform.UnderPreferred"/>); and where it runs under a mechanism that leaves something
    /// reached (<see cref="IIsolationMechanism.Leaves"/>) - bubblewrap on a kernel with no Landlock scope - that
    /// <paramref name="runs"/> inside it and what it leaves. Null where it runs under one that leaves nothing, needs none, or
    /// does not run.
    /// </summary>
    /// <param name="runsWithout">Whether it runs where it needs a mechanism and has none.</param>
    /// <param name="so">What follows for it with no mechanism, as the sentence's middle says it.</param>
    /// <param name="runs">What runs inside a mechanism, as the sentence's opening says it.</param>
    protected string? NoticeSaying(bool runsWithout, string so, string runs)
        => Unheld && runsWithout
            ? $"agentPolicy.isolation is \"{Mode}\" and {Without}, so {so}{((Mode == AgentIsolationMode.Preferred ? Platform.IsolationPlatform.UnderPreferred(Remedy!) : Remedy) is { } way ? $"; {way}" : string.Empty)}"
            : Mechanism is { Leaves: { } leaves }
                ? $"{runs} inside {Mechanism.Name}, which leaves {leaves} reached"
                : null;
}

/// <summary>
/// The isolation one launch of an agent runs under: for a launch that starts a process of the agent's - Claude Code's -
/// the mechanism and the profile its whole process is started with, or why it runs under none, which it says as it starts
/// under either mode and is never refused for; for one that starts none - an API client's, which reaches the model from
/// the tool's own process - none needed and none probed (<see cref="Unneeded"/>). No agent runs a command line, so nothing else
/// of a launch is started inside it.
/// </summary>
/// <param name="Mode">The configuration's mode.</param>
/// <param name="Mechanism">The mechanism, proved on this machine; null where there is none.</param>
/// <param name="Without">Why the launch runs under no mechanism, as the opening of a sentence; null where it runs under one.</param>
/// <param name="Remedy">What would give it one, where it has none and needs it; null otherwise.</param>
public sealed record LaunchIsolation(
    string Mode,
    IIsolationMechanism? Mechanism,
    string? Without,
    string? Remedy) : IsolationDecision(Mode, Mechanism, Without, Remedy)
{
    /// <summary>Why a launch that starts no process of the agent's needs no isolation, as its record says it.</summary>
    public const string StartsNoProcess = "the launch starts no process of the agent's: its client reaches the model from the tool's own";

    /// <summary>
    /// The one profile a Claude Code launch's whole process is started with, on every mechanism: the launch's own, with
    /// Claude Code's own places and a temporary directory of its own written - in the run's temp for a step's of a run, in
    /// the launch's own records else (<see cref="AgentIsolation.ClaudeCodeTempDirectory"/>). Given wherever there is a
    /// mechanism and null where there is none, so the launch's record names a mechanism only for a process that ran inside
    /// it.
    /// </summary>
    public IsolationProfile? ClaudeCode { get; init; }

    /// <summary>What is said as it starts of each place hidden on a drive of the Windows machine (<see cref="ExecutionIsolation.HiddenOnADrive"/>).</summary>
    public IReadOnlyList<string> HiddenOnADrive { get; init; } = [];

    /// <summary>
    /// The isolation a Claude Code launch's whole process is started with, which its client is handed in its run
    /// (<see cref="AgentRun.Isolation"/>): the decision stays with the one who asked it, who releases it once the launch has
    /// run, so a client is handed nothing it could end. Null where there is none.
    /// </summary>
    public ProcessIsolation? ForClaudeCode => Mechanism is not null && ClaudeCode is not null ? new ProcessIsolation(Mechanism, ClaudeCode) { Says = Said() } : null;

    /// <summary>
    /// What every launch whose ground writes a linked worktree says as it starts, each tree one saying: inside the isolation
    /// the work writes the tree's own git directory alone, so git add and git fetch fail there. Empty where no tree
    /// the ground writes is a linked worktree, and where it runs under no mechanism, whose denial nothing fails.
    /// </summary>
    public IReadOnlyList<string> LinkedWorktrees { get; init; } = [];

    /// <summary>
    /// Whether the machine's mechanism holds the agents' work, and does not hold a launch's own process alone: what the agent
    /// writes is built, tested and run inside all the same (<see cref="Platform.IIsolationPlatform.CannotRunAsync"/>).
    /// </summary>
    public bool LaunchAlone { get; init; }

    /// <summary>
    /// Records for every process that the launch's work writes every place, where it runs without the isolation and was
    /// recorded as writing its own directories alone (<see cref="IsolationGround.WritesUnheld"/>): told by its client once Claude
    /// Code says it runs a hook, which only the machine's administrator can have left on, and which runs any program. Null
    /// where the launch is isolated.
    /// </summary>
    public Action? RanAHook { get; init; }

    /// <summary>
    /// What a launch says as an attempt of it starts a process of the agent's - Claude Code's - with no isolation of the
    /// operating system's, under either mode: why there is no mechanism, and what would give one - under
    /// <see cref="AgentIsolationMode.Required"/> that nothing the agent writes is built, tested or run here then; or, under a
    /// mechanism that leaves something reached, what. Null where it runs under one that leaves nothing, or needs none, or
    /// begins under no mode (<see cref="IsolationDecision.EveryMode"/>); and never said by an attempt that starts none
    /// (<see cref="StartsAProcess"/>).
    /// </summary>
    public string? Notice => NoticeSaying(
        runsWithout: !EveryMode,
        LaunchAlone
            ? "Claude Code's own process runs outside it, with no tool of its own but a side-task's two for the web, and what this tool's tools build, test and run is held inside"
            : Mode == AgentIsolationMode.Preferred
            ? "the agent runs with no isolation of the operating system's"
            : "the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here",
        "the agent runs");

    /// <summary>
    /// A launch that starts no process of the agent's - an API client's, which reaches the model from the tool's own
    /// process: no isolation is needed, none is probed, and its record names no mechanism.
    /// </summary>
    /// <param name="mode">The configuration's mode.</param>
    public static LaunchIsolation Unneeded(string mode) => new(mode, null, StartsNoProcess, null);

    /// <summary>
    /// Whether an attempt on the client <paramref name="client"/> starts a process of the agent's: the client that starts a
    /// program of its own (<c>claude-code</c>), every other reaching the model from the tool's own process. The one owner
    /// of the question, for the launch's decision and for each attempt of it alike.
    /// </summary>
    /// <param name="client">The attempt's client.</param>
    public static bool StartsAProcess(string? client) => string.Equals(client, Agents.ClaudeCode.ClaudeCodeClient.ClientName, StringComparison.Ordinal);

    /// <summary>
    /// What a run's record says of its isolation: what this decision gives - the mechanism, or why there was none - where an
    /// attempt of it started a process of the agent's (<paramref name="startedTheProgram"/>), which then ran under it; and
    /// otherwise, every attempt served from the tool's own process, that none was needed (<see cref="Unneeded"/>) - so the
    /// record names the mechanism a process ran under, never the launch's plan.
    /// </summary>
    /// <param name="startedTheProgram">Whether an attempt of the run started a process of the agent's.</param>
    public AgentIsolationRecord RecordFor(bool startedTheProgram)
    {
        if (startedTheProgram)
        {
            return Record;
        }

        using var unneeded = Unneeded(Mode);

        return unneeded.Record;
    }
}

/// <summary>
/// Which of the tool's own executions of an agent's work an <see cref="ExecutionGround"/> is of: what decides the
/// words its refusal and its notice say.
/// </summary>
public enum IsolatedExecution
{
    /// <summary>The phases of a run's machine step's legs this machine runs itself: what builds, tests and runs the agents' work.</summary>
    Legs,

    /// <summary>A run's commit or push, which runs the repository's hooks over the agents' work.</summary>
    Hooks,

    /// <summary>What a tree's own toolchain runs as the codebase graph asks it of what the agents wrote: a restore, a project's evaluation, a compiler, a language's server (<see cref="Codebase.GraphToolchain"/>).</summary>
    Toolchain,
}

/// <summary>The git of a run's that runs the repository's hooks: a commit or a push.</summary>
/// <param name="Name">What it is called where it is said.</param>
/// <param name="Hooks">The hooks it runs, by the names git finds them by.</param>
/// <param name="Remote">The remote a push goes to, by its name or its address; null for a commit.</param>
public sealed record HookedGit(string Name, IReadOnlyList<string> Hooks, string? Remote)
{
    /// <summary>A commit.</summary>
    public static HookedGit Commit { get; } = new("commit", GitHooks.OfCommit, null);

    /// <summary>A push to <paramref name="remote"/>.</summary>
    /// <param name="remote">The remote, by its name or its address.</param>
    public static HookedGit Push(string remote) => new("push", GitHooks.OfPush, remote);
}

/// <summary>
/// The ground of one of the tool's own executions of an agent's work - a leg's phases, or a commit's or a push's git with
/// the repository's hooks: the trees whose git's code-running files nothing it runs writes, the places it writes, and the
/// slots and the tool's state it neither reads nor writes, and writes, as an agent's launch does not. Built by
/// <see cref="ExecutionGrounds"/>, never by hand.
/// </summary>
/// <param name="Kind">Which execution it is.</param>
/// <param name="Trees">The trees it works over, each asked of git for where it keeps its own files.</param>
/// <param name="WritableRoots">The places it writes, written again wherever they stand inside a place written by nobody.</param>
/// <param name="SlotDirectories">The credential slots of the main checkout, neither read nor written.</param>
/// <param name="StateDirectories">The tool's own state under each tree, written by nobody.</param>
public sealed record ExecutionGround(
    IsolatedExecution Kind,
    IReadOnlyList<string> Trees,
    IReadOnlyList<string> WritableRoots,
    IReadOnlyList<string> SlotDirectories,
    IReadOnlyList<string> StateDirectories)
{
    /// <summary>
    /// Whether what it runs reaches the user's SSH agent: a push to a remote over ssh, or a commit the repository signs with
    /// an ssh key (<see cref="GitSsh"/>) - and nothing else, so no other hook, and no leg's work, signs as the user.
    /// </summary>
    public bool ReachesSshAgent { get; init; }

    /// <summary>
    /// Whether its work writes the git directory of a tree it writes, as a build may; not where it only asks a tree's toolchain,
    /// which nothing of git's is written for: every git directory is then sealed whole, so nothing it could leave there is ever
    /// looked for once it ran.
    /// </summary>
    public bool WritesGit { get; init; } = true;

    /// <summary>
    /// What its work starts that a mechanism may not serve, each asked before anything starts
    /// (<see cref="IIsolationPlatform.CannotRunAsync"/>): the isolation is judged by what the work at hand starts, never by what
    /// other work would.
    /// </summary>
    public IReadOnlyList<IsolatedStart> Starts { get; init; } = [];

    /// <summary>Which git of a run's it is, whose hooks say whether git works alone (<see cref="ExecutionIsolation.GitAlone"/>); null for any other execution.</summary>
    public HookedGit? Git { get; init; }

    /// <summary>The places it reads besides its trees and what it writes, as they stand outside: one below the system's temporary directory too, in whose place a child has its own.</summary>
    public IReadOnlyList<string> Reads { get; init; } = [];
}

/// <summary>The builder of every <see cref="ExecutionGround"/>: the one place each of the tool's executions of an agent's work is given its ground.</summary>
public static class ExecutionGrounds
{
    /// <summary>
    /// The ground of a run's machine step's legs on this machine, before any is placed: the tree the step works in - an
    /// agent's worktree, or the main checkout - written, as what its decision is asked of before each leg's own.
    /// </summary>
    /// <param name="config">The configuration, whose worktrees root is among the state.</param>
    /// <param name="mainCheckout">The main checkout, whose slots are hidden.</param>
    /// <param name="tree">The tree the step works in.</param>
    public static ExecutionGround OfLegs(HarnessConfig config, string mainCheckout, string tree)
        => Of(IsolatedExecution.Legs, config, mainCheckout, [tree], [tree]);

    /// <summary>
    /// The ground of one leg's phases on this machine: the tree it works in - the step's tree itself, or the leg's copy of
    /// it - written; the step's tree's git files, configuration directory and state, and the leg's own, written by nobody,
    /// but what the leg writes inside them - its copy, and <paramref name="besides"/>. The run's records are none of it:
    /// every log, the ledger, the run's claim and its stop are the tool's own, written from what each phase prints, so
    /// nothing a phase runs plants a link the tool would then write through, or read a hidden place by. What a test phase starts writes its
    /// reports in that phase's own results directory alone, for as long as the phase runs (<see cref="Testing.TestResults.Written"/>), and the tool
    /// goes there through no link.
    /// </summary>
    /// <param name="config">The configuration, whose worktrees root is among the state.</param>
    /// <param name="mainCheckout">The main checkout, whose slots are hidden.</param>
    /// <param name="tree">The tree the step works in.</param>
    /// <param name="legTree">The tree the leg works in: <paramref name="tree"/>, or its copy.</param>
    /// <param name="besides">
    /// What else the leg's work writes inside the tool's own places: a sweep's workers in the state, and each action's
    /// build directory for the run in the configuration directory (<see cref="Legs.LegWorkload.WritesIn"/>), where its
    /// steps write what they declare.
    /// </param>
    /// <param name="starts">What the leg's work starts that a mechanism may not serve (<c>ContainedLeg</c>); none where left out.</param>
    public static ExecutionGround OfLeg(HarnessConfig config, string mainCheckout, string tree, string legTree, IReadOnlyList<string> besides, IReadOnlyList<IsolatedStart>? starts = null)
    {
        ArgumentNullException.ThrowIfNull(besides);

        return Of(IsolatedExecution.Legs, config, mainCheckout, [tree, legTree], [legTree, .. besides]) with { Starts = starts ?? [] };
    }

    /// <summary>
    /// The ground of one program an agent's <c>run_program</c> call runs: <paramref name="tree"/>, whose git files,
    /// configuration directory and state are written by nobody, as a leg's are, and what the agent may write -
    /// <paramref name="writable"/>, the tree among it or not - written.
    /// </summary>
    /// <param name="config">The configuration, whose worktrees root is among the state.</param>
    /// <param name="mainCheckout">The main checkout, whose slots are hidden.</param>
    /// <param name="tree">The tree the agent works in.</param>
    /// <param name="writable">What the program writes.</param>
    /// <param name="program">The program, as the call names it; null where none is named yet.</param>
    public static ExecutionGround OfProgram(HarnessConfig config, string mainCheckout, string tree, IReadOnlyList<string> writable, string? program = null)
        => Of(IsolatedExecution.Legs, config, mainCheckout, [tree], writable) with
        {
            Starts = string.IsNullOrWhiteSpace(program) ? [] : [new IsolatedStart(program, $"the call names '{program}'")],
        };

    /// <summary>
    /// The ground of a commit's or a push's git in <paramref name="tree"/> with the repository's hooks: the tree written -
    /// its work tree, and what git keeps of it but its code-running files - its slots hidden and its state sealed; the
    /// user's SSH agent reached where git's own work needs it (<see cref="GitSsh"/>).
    /// </summary>
    /// <param name="config">The configuration, whose worktrees root is among the state.</param>
    /// <param name="mainCheckout">The main checkout, whose slots are hidden.</param>
    /// <param name="tree">The tree git works in.</param>
    /// <param name="sshAgent">Whether git's own work signs or pushes through the user's SSH agent: a push over ssh, a commit signed with an ssh key.</param>
    /// <param name="pushesTo">The remote a push goes to, by its name or its address; null for a commit.</param>
    public static ExecutionGround OfHooks(HarnessConfig config, string mainCheckout, string tree, bool sshAgent, string? pushesTo = null)
        => Of(IsolatedExecution.Hooks, config, mainCheckout, [tree], [tree]) with { ReachesSshAgent = sshAgent, Git = pushesTo is null ? HookedGit.Commit : HookedGit.Push(pushesTo) };

    /// <summary>
    /// The ground of what a tree's own toolchain runs as the codebase graph asks it: the tree, whose restore and evaluation write
    /// their files beside its projects, and <paramref name="besides"/>, the folders of the graph's own its children write - never
    /// the graph's records, nor anything of git's.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="mainCheckout">The main checkout.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="besides">The folders its children write besides it.</param>
    /// <param name="reads">The folders this tool puts a program in for its children to run (<see cref="IsolationCaches.OutsideDirectory"/>), which they read and never write.</param>
    public static ExecutionGround OfToolchain(HarnessConfig config, string mainCheckout, string tree, IReadOnlyList<string> besides, IReadOnlyList<string> reads)
    {
        ArgumentNullException.ThrowIfNull(besides);
        ArgumentNullException.ThrowIfNull(reads);

        return Of(IsolatedExecution.Toolchain, config, mainCheckout, [tree], [tree, .. besides]) with { WritesGit = false, Reads = reads };
    }

    private static ExecutionGround Of(IsolatedExecution kind, HarnessConfig config, string mainCheckout, IReadOnlyList<string> trees, IReadOnlyList<string> writable)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var worktreesRoot = config.Worktrees?.Root ?? WorktreeSettings.DefaultRoot;
        IReadOnlyList<string> over = [.. trees.Prepend(mainCheckout).Distinct(PathCase.Comparer)];
        IReadOnlyList<string> written = [.. writable.Distinct(PathCase.Comparer)];

        // A place of the tool's state the execution writes as a whole - the slot a sweep keeps its workers in - is its own,
        // and is not sealed: the profile keeps a place both sealed and written sealed.
        return new ExecutionGround(
            kind,
            over,
            written,
            HarnessLayout.SecretSlotDirectoriesUnder(mainCheckout),
            [.. over.SelectMany(each => HarnessLayout.StatePathsUnder(each, worktreesRoot))
                .Distinct(PathCase.Comparer)
                .Where(state => !written.Contains(state, PathCase.Comparer))]);
    }
}

/// <summary>
/// The isolation one of the tool's own executions of an agent's work runs under (<see cref="ExecutionGround"/>): the
/// mechanism and the profile it is started with, or why it runs under none, and, under
/// <see cref="AgentIsolationMode.Required"/>, the refusal that keeps it from running.
/// </summary>
/// <param name="Kind">Which execution it is.</param>
/// <param name="Mode">The configuration's mode.</param>
/// <param name="Mechanism">The mechanism, proved on this machine; null where there is none.</param>
/// <param name="Profile">What it is denied; null where there is no mechanism.</param>
/// <param name="Without">Why it runs under no mechanism, as the opening of a sentence; null where it runs under one.</param>
/// <param name="Remedy">What would give it one, where it has none; null otherwise.</param>
public sealed record ExecutionIsolation(
    IsolatedExecution Kind,
    string Mode,
    IIsolationMechanism? Mechanism,
    IsolationProfile? Profile,
    string? Without,
    string? Remedy) : IsolationDecision(Mode, Mechanism, Without, Remedy)
{
    /// <summary>The isolation its processes are started with; null where there is none.</summary>
    public ProcessIsolation? ForProcess => Mechanism is not null && Profile is not null ? new ProcessIsolation(Mechanism, Profile) { Says = Said() } : null;

    /// <summary>
    /// The names of the tool's own environment a leg's work runs without, in their order (<see cref="AgentChildEnvironment.Taken"/>); under a mechanism or under none; empty where there are
    /// none, and for every other execution.
    /// </summary>
    public IReadOnlyList<string> Withheld { get; init; } = [];

    /// <summary>What a leg's work that failed is said with, where names were kept from it (<see cref="Withheld"/>); null where none were.</summary>
    public string? WithheldSaid => Withheld.Count == 0 ? null
        : $"what the agents wrote ran without {string.Join(", ", Withheld)}, which this tool's environment holds: where the work needs one, name it in agentPolicy.keepEnvironment";

    /// <summary>
    /// An empty directory of the execution's own under the isolation's own (<see cref="IsolationCaches.OutsideDirectory"/>),
    /// with no tree above it and no place any isolated child writes: where what the tool runs outside the isolation for a
    /// leg's work starts - a set-up's commands - so nothing it finds where it runs, or above it, is the agents'. Taken away
    /// with the decision; null where there is no mechanism, and for a commit's or a push's hooks, which start nothing
    /// outside.
    /// </summary>
    public string? Outside { get; init; }

    /// <summary>
    /// Whether git works alone, a commit or a push no hook stands for under a mechanism git does neither in: outside the isolation under
    /// either mode, and only with the hooks off, as every other git of the tool's runs - never as one that runs them
    /// (<see cref="IGitClient.RunWithHooksAsync"/>). Its record says so (<see cref="AgentIsolationRecord.None"/>).
    /// </summary>
    public bool GitAlone { get; init; }

    /// <summary>
    /// What an execution whose ground writes a linked worktree - a leg pinned to a plain worktree - says on the leg's line as its work starts, each tree one saying: inside the isolation
    /// the work writes the tree's own git directory alone, so git add and git fetch fail there. Empty where no tree the ground writes is a linked worktree, and
    /// where it runs under no mechanism, whose denial nothing fails.
    /// </summary>
    public IReadOnlyList<string> LinkedWorktrees { get; init; } = [];

    /// <summary>
    /// What is said as its work starts of each place it hides that a link leads onto a drive of the Windows machine, in a WSL
    /// distribution under a mechanism whose rules hold one spelling: what is not seen there, and why; and there, which of the
    /// Windows machine's user's own places its work can still read, and why. Empty everywhere else.
    /// </summary>
    public IReadOnlyList<string> HiddenOnADrive { get; init; } = [];

    /// <summary>
    /// What is said as its work starts of each .NET SDK a tree of it is built by that has run no command in the user's account and could not be made to before
    /// (<see cref="DotnetFirstCommand"/>): why, and what puts it right. Empty where each has, and where it runs under no mechanism.
    /// </summary>
    public IReadOnlyList<string> UnreadiedSdks { get; init; } = [];

    /// <summary>
    /// What the refusal of a git whose hooks ran inside ends with, a sentence each: what keeps a <c>dotnet</c> of theirs from running there (<see cref="UnreadiedSdks"/>), which
    /// git's own words for the hook do not say; empty where nothing does.
    /// </summary>
    public string BesideTheHooksWords => string.Concat(UnreadiedSdks.Select(said => $" {ReportText.Sentence(said)}"));

    /// <summary>
    /// Whether it may not run: it needs the isolation, there is no mechanism to hold it, and the mode is anything but
    /// <see cref="AgentIsolationMode.Preferred"/> - the one word that lets it - or no mode lets it
    /// (<see cref="IsolationDecision.EveryMode"/>).
    /// </summary>
    public bool Refused => Unheld && (Mode != AgentIsolationMode.Preferred || EveryMode);

    /// <summary>
    /// What is said wherever it runs with no mechanism under <see cref="AgentIsolationMode.Preferred"/>: why there is none,
    /// what then runs outside, and what would give one; or, under a mechanism that leaves something reached, what. Null
    /// where it runs under one that leaves nothing, or does not run.
    /// </summary>
    public string? Notice => Kind switch
    {
        IsolatedExecution.Legs => NoticeSaying(!Refused, "what the agents wrote is built, tested and run here with no isolation of the operating system's", "what the agents wrote is built, tested and run"),
        IsolatedExecution.Toolchain => NoticeSaying(!Refused, "the toolchain of what the agents wrote is run here for the codebase graph with no isolation of the operating system's", "the toolchain of what the agents wrote is run for the codebase graph"),
        _ => NoticeSaying(!Refused, "the repository's hooks run over the agents' work with no isolation of the operating system's", "the repository's hooks run"),
    };

    /// <summary>What its refusal keeps from running here.</summary>
    private string Kept => Kind switch
    {
        IsolatedExecution.Legs => "nothing the agents wrote is built, tested or run here",
        IsolatedExecution.Toolchain => "no toolchain is run here over what the agents wrote",
        _ => "no hook of the repository's runs over the agents' work here",
    };

    /// <summary>
    /// The refusal of <paramref name="what"/> where it may not run (<see cref="Refused"/>), as a sentence: what is refused,
    /// why, what the mode - or, where no mode lets it, either mode - keeps from running here, and what would let it run;
    /// null where it may.
    /// </summary>
    /// <param name="what">What is refused, as the refusal names it: <c>'step'</c>.</param>
    public string? Refusal(string what)
        => !Refused ? null
            : Unplaced is { } unplaced ? $"{what} is refused: {unplaced.Said($"and under either mode of agentPolicy.isolation {Kept}")}"
            : $"{what} is refused: agentPolicy.isolation is \"{AgentIsolationMode.Required}\" and {Without}, so {Kept}; {Remedy}";

    /// <summary>
    /// The isolation of the work of a leg placed in the WSL distribution <paramref name="distribution"/> under
    /// <paramref name="mode"/>: none. The distribution runs on this machine outside its isolation, and reaches this
    /// machine's drives under <c>/mnt</c> as the user, written - the credential slots and every tree's git files among
    /// them - so required refuses the leg, and preferred runs it there saying so.
    /// </summary>
    /// <remarks>
    /// A host reached over ssh is decided by nothing here: it is taken to be another machine, which reaches none of this
    /// one's files. One that is this machine, or a WSL distribution, a virtual machine or a container reached over ssh that
    /// shares this machine's drives, would run the agents' work outside the isolation as a distribution does, but cannot be
    /// told from another machine before it is reached: ssh's own configuration may point the name anywhere - a
    /// <c>HostName</c>, a <c>ProxyJump</c>, a <c>ProxyCommand</c> - a loopback address may be a port forwarded into a
    /// distribution, a virtual machine or a container, and a network address may be a virtual machine's that mounts this
    /// machine's drives; and asked once reached, the host answers with what the agents' work there may already have
    /// written. A check that held for some such hosts would read as a guarantee for all, so none is made, and help says to
    /// name no such host where the agents' work must be held.
    /// </remarks>
    /// <param name="mode">The configuration's mode.</param>
    /// <param name="distribution">The distribution, as the leg's host names it.</param>
    public static ExecutionIsolation InDistribution(string mode, string distribution)
        => new(
            IsolatedExecution.Legs,
            mode,
            null,
            null,
            $"the leg runs in the WSL distribution '{distribution}', which this machine's isolation does not hold and which reaches this machine's drives under /mnt",
            "place the leg on this machine, or on another machine reached over ssh");
}


/// <summary>
/// What an isolation profile is built from, whoever asks: the trees worked over, the places written, read and kept from the
/// child, the user's SSH agent it reaches outside, and the launch's own directory - an agent's ground (<see cref="Of(AgentPolicyGround, string)"/>), or an
/// execution of the tool's over what an agent wrote (<see cref="ExecutionGround"/>).
/// </summary>
/// <param name="Trees">Every tree worked over, whose git's code-running files, git's own pointers, configuration directory and state no write reaches.</param>
/// <param name="WritableRoots">The places written - and, for a tree among them, its git directories but their code-running files.</param>
/// <param name="ReadRoots">The places read as they stand, wherever the mechanism gives the child a place of its own in their stead.</param>
/// <param name="SlotDirectories">The credential slots, neither read nor written.</param>
/// <param name="Hidden">The Claude Code directories and the places the user keeps credentials in, neither read nor written - but the files each leaves read - and any of either no reader can tell, which refuses the ground (<see cref="HiddenGround.Refusing"/>).</param>
/// <param name="StateDirectories">The tool's own state under each tree, written by nobody but where a writable root stands in it.</param>
/// <param name="LaunchDirectory">The launch's own directory, which holds its settings and records; null for an execution with none.</param>
/// <param name="RunDirectory">The run's directory the launch works for, whose temp keeps the temporary directory of each of the run's Claude Code launches, held for the run's life; null for a launch outside every run, for a reporter's or an analyst's, which keeps it in its own held directory (<see cref="AgentPolicyGround.RunDirectory"/>), and for an execution.</param>
/// <param name="AgentSocket">The user's SSH agent's socket, which the child reaches outside alone and is named at its real spelling; null for an agent's launch, and for an execution that signs and pushes through none.</param>
internal sealed record IsolationGround(
    IReadOnlyList<string> Trees,
    IReadOnlyList<string> WritableRoots,
    IReadOnlyList<string> ReadRoots,
    IReadOnlyList<string> SlotDirectories,
    HiddenGround Hidden,
    IReadOnlyList<string> StateDirectories,
    string? LaunchDirectory,
    string? RunDirectory,
    string? AgentSocket)
{
    /// <summary>Whether its work writes the git directory of a tree it writes (<see cref="ExecutionGround.WritesGit"/>).</summary>
    public bool WritesGit { get; init; } = true;

    /// <summary>What its work starts that a mechanism may not serve (<see cref="ExecutionGround.Starts"/>).</summary>
    public IReadOnlyList<IsolatedStart> Starts { get; init; } = [];

    /// <summary>Which git of a run's it is (<see cref="ExecutionGround.Git"/>).</summary>
    public HookedGit? Git { get; init; }

    /// <summary>
    /// The places its work writes where no mechanism holds it; null for every place. A Claude Code launch given no tool of
    /// Claude Code's own but a side-task's two for the web, which write and start nothing (<see cref="ClaudeCode.ClaudeCodeTools.Of"/>, which its <c>--tools</c> is) runs nothing and writes no
    /// file of the agent's itself: every tool it has is the engine's, which decides each file and runs each leg under an
    /// isolation of its own; its MCP servers are the engine's alone (<c>--strict-mcp-config</c>), its hooks are off but an
    /// administrator's, the first of which has it recorded as writing every place (<see cref="LaunchIsolation.RanAHook"/>), and one
    /// whose first message names anything beside is ended before the model's first word (<see cref="ClaudeCode.ClaudeCodeClient"/>).
    /// So it writes its own directories and its records; the engine's tools write the agent's files, and never a <c>.git</c>.
    /// Any other launch, and an execution, writes any place.
    /// </summary>
    public IReadOnlyList<string>? WritesUnheld { get; init; }

    /// <summary>The ground of an agent's launch, from its policy's ground.</summary>
    /// <param name="ground">The agent's ground.</param>
    /// <param name="launchDirectory">The launch's own directory.</param>
    public static IsolationGround Of(AgentPolicyGround ground, string launchDirectory)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentException.ThrowIfNullOrWhiteSpace(launchDirectory);

        return new(
            ground.Trees ?? [ground.WorkingDirectory],
            ground.WritableRoots,
            ground.Roots(StringComparison.Ordinal),
            ground.SlotDirectories,
            ground.Hidden,
            ground.StateDirectories,
            launchDirectory,
            ground.RunDirectory,
            null)
        {
            Starts = [ClaudeCodesSignIn],
            WritesUnheld = Agents.ClaudeCode.ClaudeCodeTools.Of(ground.Given, ground.SideTask).Any(tool => Agents.ClaudeCode.ClaudeCodeTools.OwnWeb.All(own => own.Name != tool))
                ? null
                : [launchDirectory, .. ground.Hidden.ClaudeCodeDirectories.SelectMany(directory => new[] { directory, directory + ".json" })],
        };
    }

    /// <summary>
    /// Why Windows' container does not hold Claude Code's own process, though it answers there: Claude Code for Windows may keep
    /// the person's sign-in in Windows' Credential Manager, which refuses every program inside (measured with Claude Code
    /// 2.1.355 and MXC 1.3.0, build 26300: a read of it is denied), and it renews the sign-in as it runs - a renewal the
    /// provider made and it could not keep may leave the person signed out of every session. It is never tried.
    /// </summary>
    internal static IsolatedStart ClaudeCodesSignIn { get; } = new(
        null,
        "lets no program in it reach Windows' Credential Manager, where Claude Code may keep the person's sign-in, and a renewal of it that could not be kept may sign them out");

    /// <summary>
    /// The ground of one of the tool's own executions: its trees, its writable roots and what it reads besides read as they stand, every Claude Code
    /// directory and every place the user keeps credentials in hidden as from an agent's own launch, no launch directory -
    /// and, where git's own work signs or pushes through it, the user's SSH agent's socket.
    /// </summary>
    /// <param name="ground">The execution's ground.</param>
    /// <param name="hidden">Every Claude Code directory and every place the user keeps credentials in on this machine, as their one owner reads them (<see cref="HiddenGroundReader.OfAsync"/>).</param>
    /// <param name="agentSocket">The user's SSH agent's socket, whole; null where there is none.</param>
    public static IsolationGround Of(ExecutionGround ground, HiddenGround hidden, string? agentSocket)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(hidden);

        return new(
            ground.Trees,
            ground.WritableRoots,
            [.. ground.Trees.Concat(ground.WritableRoots).Concat(ground.Reads)],
            ground.SlotDirectories,
            hidden,
            ground.StateDirectories,
            null,
            null,
            ground.ReachesSshAgent ? agentSocket : null)
        {
            WritesGit = ground.WritesGit,
            Starts = ground.Starts,
            Git = ground.Git,
        };
    }
}

/// <summary>Decides the operating system's isolation each launch of an agent, and each execution of the tool's over what an agent wrote, runs under (<see cref="AgentIsolation"/>).</summary>
public interface IAgentIsolation
{
    /// <summary>
    /// The isolation a launch over <paramref name="ground"/> that starts a process of the agent's - Claude Code's - runs
    /// under, whatever the agent is given: the mechanism and the profile its whole process is started with, or why there is
    /// none, which the launch says as it starts under either mode. A launch that starts none is never asked
    /// (<see cref="LaunchIsolation.Unneeded"/>).
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.isolation</c> is the mode.</param>
    /// <param name="ground">The agent's ground.</param>
    /// <param name="mainCheckout">The main checkout: no program on the PATH inside it is the mechanism.</param>
    /// <param name="launchDirectory">The launch's own directory, which holds its settings and records.</param>
    /// <param name="cancellationToken">Stops the probe and the questions of the trees.</param>
    Task<LaunchIsolation> ForLaunchAsync(HarnessConfig config, AgentPolicyGround ground, string mainCheckout, string launchDirectory, CancellationToken cancellationToken);

    /// <summary>
    /// The isolation one of the tool's own executions of an agent's work over <paramref name="ground"/> runs under - the
    /// profile built by the rules every launch's is: the mechanism and its profile, or why there is none - which the mode
    /// turns into a refusal or a notice.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.isolation</c> is the mode.</param>
    /// <param name="ground">The execution's ground (<see cref="ExecutionGrounds"/>).</param>
    /// <param name="mainCheckout">The main checkout: no program on the PATH inside it is the mechanism.</param>
    /// <param name="cancellationToken">Stops the probe and the questions of the trees.</param>
    Task<ExecutionIsolation> ForExecutionAsync(HarnessConfig config, ExecutionGround ground, string mainCheckout, CancellationToken cancellationToken);

    /// <summary>
    /// The places the isolation hides from every isolated child over the repository whose main checkout is
    /// <paramref name="mainCheckout"/> (<see cref="IsolationHidden.Places"/>): its credential slots, every Claude Code
    /// directory there is for <paramref name="config"/> and the file Claude Code keeps beside one, and every place the user
    /// keeps credentials in on this machine, as their one owner reads them (<see cref="HiddenGroundReader.OfAsync"/>) - each by
    /// every spelling it judged it by (<see cref="PlaceSpellings.All"/>), told here once, so whoever reads them spells none
    /// again: what a read of the tool's that follows a link never reaches - a pull out of a copy isolated work wrote, on a
    /// host its own and, where that host reaches this machine's files, this machine's, the host's mounts judged against
    /// these spellings (<see cref="Sync.ISyncTransport.HiddenAsync"/>).
    /// </summary>
    /// <param name="config">The configuration, whose providers name the Claude Code directory a slot sets and whose <c>agentPolicy.hiddenPlaces</c> adds places.</param>
    /// <param name="mainCheckout">The main checkout, whose slots are hidden.</param>
    /// <exception cref="Results.HarnessException">
    /// <see cref="Results.HarnessExit.Refused"/>: a place among them no reader can tell (<see cref="HiddenGround.Refusing"/>),
    /// or whose spellings cannot all be told (<see cref="HiddenSpelt.Untold"/>), which no read could be kept from - so no
    /// such read is made, in its words and its remedy.
    /// </exception>
    /// <param name="cancellationToken">Stops the search for the person's other checkouts.</param>
    Task<HiddenSpelt> HiddenAsync(HarnessConfig config, string mainCheckout, CancellationToken cancellationToken);

    /// <summary>
    /// The one reader of every Claude Code directory and every place the user keeps credentials in on this machine, with the
    /// one environment the isolation reads (<see cref="HiddenGroundReader.Variables"/>): what a launch of an agent reads the
    /// places it keeps each action from through (<see cref="Orchestration.Flow.ReasonLaunch"/>), so the launch and the
    /// isolation it runs under read them alike, from one environment.
    /// </summary>
    HiddenGroundReader GroundReader { get; }
}

/// <summary>
/// The owner of the operating system's isolation of an agent's launch, and of what the tool runs of an agent's work: the
/// configuration's mode, this machine's mechanism as its platform proved it once, and each profile built from its ground -
/// the machine read-only; written only the ground's writable roots, what git writes of a tree that is itself written -
/// its own git directory (<see cref="GitWritten"/>) - an execution's own temporary directory under the isolation's own,
/// taken away at its end, a Claude Code launch's own - in the run's temp for a step's of a run, in the launch's own
/// records for a side-task's, a reporter's or an analyst's (<see cref="ClaudeCodeTempDirectory"/>) - and the
/// declared tool caches of its write scope's own (<see cref="IsolationCaches"/>), which no child of another reach shares; neither read nor written the
/// credential slots, every Claude Code directory and every place the user keeps credentials in, as their one owner reads
/// them (<see cref="HiddenGroundReader"/>), but the files each leaves read; reached outside no Unix socket but the
/// one the ground names - the user's SSH
/// agent's, for a push over ssh or a commit signed with an ssh key, named to the child at its real spelling, which no
/// hidden place stands on the way to; and inside what is written, written by nobody git's
/// code-running files and its pointers to its own directories, every git directory's submodules, its replacements and
/// its alternates, every configuration file git reads and every file one includes, each tree's configuration directory,
/// the tool's state and the launch's own directory. Every place is ruled at its real spelling; one inside a written place
/// that is not there is made first, so no command makes it and has it read or run outside later - but the
/// <see cref="CommonDirectoryFile"/> of a git directory the work writes that keeps its refs in a reftable is never made,
/// for any file there breaks every commit git makes on a branch: the path is held absent where the mechanism holds a path
/// that is not there, and where none can, the ground is refused. Every git directory it
/// names is pinned for every later git of the tool's in its tree, and what the work leaves in those it writes that no
/// rule holds - an operation's state, a replacement - is looked at once it has run (<see cref="IsolationDecision.AfterwardAsync(CancellationToken)"/>).
/// </summary>
/// <remarks>
/// A launch or an execution is given no isolation - which a launch says as it starts and the mode turns into an
/// execution's refusal or notice - where its places
/// cannot be held: git cannot say where a tree keeps its files or what replacements its repository holds, a main
/// checkout's git directory holds a <c>commondir</c> leading to another repository's own, or one at all - or none, where
/// the mechanism holds no path that is not there - in a repository that keeps its refs in a reftable, in which any
/// <c>commondir</c> file in a git directory the work writes breaks every commit git makes on a branch, a file git's
/// configuration includes is not there inside a written place, a guarded place stands on a file system that ignores
/// letter case and the mechanism holds the one spelling, a link stands where the child writes on the way to a guarded
/// place, which a command could replace with one leading elsewhere, or a place the user keeps credentials in holds a
/// tree or a place written, which hiding it would hide too.
/// </remarks>
/// <param name="platform">Finds and proves this machine's mechanism, once per process.</param>
/// <param name="git">Asks git where each tree keeps its own files, its worktrees and its replacements.</param>
/// <param name="fileSystem">Finds what each place is and where it leads, and makes one that is not there.</param>
/// <param name="host">This machine: its home, and how it compares paths.</param>
/// <param name="windows">What Windows says of where a place is: which machine a path names, and what a place of this machine really opens.</param>
/// <param name="pins">Keeps each tree's git directories, as git named them, for every later git of this tool's in it; none where left out.</param>
/// <param name="hidden">The one owner of every Claude Code directory and every place the user keeps credentials in on this machine, which an execution and a pull hide as a launch does: always given, never made here, for one made here could not read the slot, whose Claude Code directory would then be left reached. It carries the one environment the isolation reads (<see cref="HiddenGroundReader.Variables"/>) - for where the isolation's own directory (<see cref="UserState.IsolationDirectory"/>), the places the user keeps credentials in and the user's SSH agent are - the only way an isolation is given one, so the two never differ.</param>
/// <param name="clock">What a wait of the look once the work has run is measured and told on; the system's where left out.</param>
/// <param name="dotnet">Runs the first command of a .NET SDK before work that would start it inside; none is run where left out.</param>
/// <param name="own">This process's whole environment, which its children inherit, and whose names a leg's work may be kept from; its own where left out.</param>
public sealed class AgentIsolation(
    IIsolationPlatform platform,
    IGitClient git,
    IFileSystem fileSystem,
    IHostPlatform host,
    IWindowsPlaces windows,
    HiddenGroundReader hidden,
    GitDirectoryPins? pins = null,
    TimeProvider? clock = null,
    DotnetFirstCommand? dotnet = null,
    Func<IReadOnlyDictionary<string, string>>? own = null) : IAgentIsolation
{
    private readonly Func<IReadOnlyDictionary<string, string>> _own = own ?? AgentChildEnvironment.Own;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>What the Windows machine's directories list, kept for every leg of the process.</summary>
    private readonly WindowsListings _listings = new(fileSystem);

    /// <summary>The variable the user's SSH agent's socket is named by.</summary>
    public const string SshAgentSocketVariable = "SSH_AUTH_SOCK";

    /// <summary>
    /// Why no work is isolated where the system keeps no home for the account this process runs as - names none, or names
    /// one that is not there (<see cref="IHostPlatform.AccountHome"/>): the tool makes no home, nor anything above one.
    /// </summary>
    public const string AccountUnnamed =
        "the lock every git of the tool's over a place holds has nowhere to be kept: the system keeps no home that is there for the account this process runs as, and the tool takes it from the system alone";

    /// <summary>What puts <see cref="AccountUnnamed"/> right.</summary>
    public const string AccountUnnamedRemedy = "run the tool as an account the system keeps a home for that is there (its passwd entry's on Linux and macOS, its profile on Windows)";

    /// <summary>
    /// The directory that is Claude Code's own temporary directory inside its profile: in the run's temp, named for the
    /// launch, where the launch is a step's of a run (its ground names the run), in the launch's own records for a
    /// side-task's, and in its call's own directory, taken away with the run's, for a reporter's or an analyst's - written
    /// there alone, named to it by
    /// <c>TMPDIR</c> and <c>CLAUDE_CODE_TMPDIR</c>, and its <c>/tmp</c> under bubblewrap, so its temp is put away with its
    /// records.
    /// </summary>
    public const string ClaudeCodeTempDirectory = "claude-tmp";

    /// <summary>The variable that names Claude Code's own temporary directory to it.</summary>
    public const string ClaudeCodeTempVariable = "CLAUDE_CODE_TMPDIR";

    /// <summary>
    /// The file git reads in a git directory as the pointer to the common directory it takes the repository's
    /// configuration, hooks, objects and refs from: a linked worktree's leads to its repository's, and one in a main
    /// checkout's git directory would lead every git started there to another repository's own files.
    /// </summary>
    public const string CommonDirectoryFile = "commondir";

    /// <summary>
    /// What a <see cref="CommonDirectoryFile"/> the isolation makes in a main checkout's git directory holds: that directory
    /// itself, which git takes as no pointer at all - it refuses to read an empty one - so the file can be held as every
    /// other guarded place is, and no command makes one leading elsewhere. Made only where the repository keeps its refs
    /// as loose files or a <c>packed-refs</c>: where it keeps them in a reftable, no file at all may stand there, for any
    /// breaks every commit git makes on a branch, and the path is held absent instead.
    /// </summary>
    public const string ItsOwnDirectory = ".";

    /// <summary>
    /// Whether <paramref name="file"/>, a file of git's, holds what the isolation itself makes there and no more: a <see cref="CommonDirectoryFile"/> that
    /// names its own directory, or an empty <c>config.worktree</c> - which hold the place against a command's making one, and are nobody's doing but the
    /// tool's. Looked at each time it is asked, for a file is filled where it stands with nothing its directory shows; one that does not read is not.
    /// </summary>
    /// <param name="fileSystem">The file system it is on.</param>
    /// <param name="file">The file, whole.</param>
    internal static bool IsOfItsMaking(IFileSystem fileSystem, string file)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var made = Path.GetFileName(file) switch
        {
            CommonDirectoryFile => ItsOwnDirectory,
            "config.worktree" => string.Empty,
            _ => null,
        };

        if (made is null)
        {
            return false;
        }

        try
        {
            if (fileSystem.KindOf(file) != PathKind.File)
            {
                return false;
            }

            // One byte past what is made tells the two apart, however much the file holds.
            using var stream = UnfollowedFiles.OpenRead(fileSystem, Path.GetDirectoryName(file)!, file);
            var held = new byte[made.Length + 1];
            var read = stream.ReadAtLeast(held, held.Length, throwOnEndOfStream: false);

            return read == made.Length && System.Text.Encoding.ASCII.GetString(held, 0, read) == made;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// What an operation under way keeps in a tree's own git directory, which git's next continue - the user's, an
    /// editor's - goes on with as it lies: an interactive rebase's todo, whose <c>exec</c> lines it runs, an am's or a
    /// rebase's patches, a cherry-pick's or a revert's commits. None can be made empty first - git reads an empty one as an
    /// operation under way - so what the work leaves of them is looked at once it has run.
    /// </summary>
    public static IReadOnlyList<string> OperationState { get; } = ["rebase-merge", "rebase-apply", "sequencer"];

    /// <summary>
    /// The reader of the hidden places, whose environment is the one this machine's is read with (<see cref="HiddenGroundReader.Variables"/>),
    /// so where they are and every other place the isolation reads are read alike.
    /// </summary>
    private readonly HiddenGroundReader _hidden = hidden ?? throw new ArgumentNullException(nameof(hidden));

    /// <inheritdoc/>
    public HiddenGroundReader GroundReader => _hidden;

    /// <inheritdoc/>
    public async Task<HiddenSpelt> HiddenAsync(HarnessConfig config, string mainCheckout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var judged = Judged(HarnessLayout.SecretSlotDirectoriesUnder(mainCheckout), await _hidden.OwnOfAsync(config, mainCheckout, cancellationToken).ConfigureAwait(false));

        // A place no reader can tell, or one whose spellings cannot all be told, can be kept from no read: none is made, said
        // in its words, never dropped.
        if (judged.Unplaced is { } unplaced)
        {
            throw new HarnessException(HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: {unplaced.Said("and no read may reach a place the isolation hides")}.");
        }

        return judged.Spelt;
    }

    /// <summary>
    /// What the isolation hides among the slots <paramref name="slots"/> and <paramref name="hidden"/>, judged by the one
    /// owner of it, which its start and every pull ask: each place by every spelling told of it
    /// (<see cref="PlaceSpellings.All"/>), spelt once, which a pull hands on as it is; and the place among them the isolation
    /// can hide from nothing - the first place the user keeps credentials in, or Claude Code directory, that no reader can
    /// tell (<see cref="HiddenGround.Refusing"/>), which leaves none spelt; else the first place whose spellings cannot all be
    /// told (<see cref="HiddenSpelt.Untold"/>), for a read by one untold reaches it unheld - null where every one is placed
    /// and told.
    /// </summary>
    private (HiddenSpelt Spelt, UnplacedPlace? Unplaced) Judged(IReadOnlyList<string> slots, HiddenGround hidden)
    {
        if (hidden.Refusing is { } refusing)
        {
            return (new HiddenSpelt([], [], null), refusing);
        }

        var spelt = new PlaceSpellings(fileSystem, windows).All(IsolationHidden.Places(slots, hidden));

        return (spelt, spelt.Untold);
    }

    /// <inheritdoc/>
    public async Task<LaunchIsolation> ForLaunchAsync(HarnessConfig config, AgentPolicyGround ground, string mainCheckout, string launchDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(ground);

        var held = await HeldAsync(config, IsolationGround.Of(ground, launchDirectory), mainCheckout, "make sure git 2.31 or newer answers in the agent's trees", cancellationToken).ConfigureAwait(false);

        return new LaunchIsolation(held.Mode, held.Mechanism, held.Without, held.Remedy)
        {
            Unplaced = held.Unplaced,
            ClaudeCode = held.ClaudeCode,
            LaunchAlone = held.LaunchAlone,
            RanAHook = held.Mechanism is null ? () => pins?.Records?.Record([], writes: null) : null,
            Release = held.Release,
            After = held.After,
            LinkedWorktrees = held.LinkedWorktrees,
            HiddenOnADrive = held.HiddenOnADrive,
            Readable = held.Readable,
            UnlaidPackages = held.UnlaidPackages,
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its profile is built as an agent's launch's is, from the same places: the slots, every Claude Code directory and
    /// every place the user keeps credentials in hidden, git's code-running files of each tree, every configuration file
    /// git reads and the tool's state written by nobody, the ground's own places written again inside them, the private
    /// temporary directory and the declared caches
    /// of its write scope written - for what it runs is the agents' work however it is started. Where git's own work signs
    /// or pushes through it - a push over ssh, a commit signed with an ssh key - the user's SSH agent's socket is reached
    /// alone. A leg's work is given an empty directory outside every tree for what the tool starts outside it
    /// (<see cref="ExecutionIsolation.Outside"/>).
    /// </remarks>
    public async Task<ExecutionIsolation> ForExecutionAsync(HarnessConfig config, ExecutionGround ground, string mainCheckout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(ground);

        var socket = _hidden.Variables(SshAgentSocketVariable) is { Length: > 0 } named && Path.IsPathFullyQualified(named) && fileSystem.KindOf(named) != PathKind.None ? Real(named) : null;
        var held = await HeldAsync(config, IsolationGround.Of(ground, await _hidden.OfAsync(config, mainCheckout, cancellationToken).ConfigureAwait(false), socket), mainCheckout, "make sure git 2.31 or newer answers in the trees the run works over", cancellationToken).ConfigureAwait(false);

        // A leg's set-ups start outside the isolation, in a directory of the execution's own beside its caches and temporary
        // directories, which no child writes.
        var outside = ground.Kind == IsolatedExecution.Legs && held.Mechanism is not null ? OutsideOfItsOwn() : null;

        var release = outside is null ? held.Release : () =>
        {
            held.Release?.Invoke();
            Removed(outside);
        };
        IReadOnlyList<string> unreadied;

        // Until the decision is handed over nobody else can let go of what it holds: a stop, or a failure, does so here.
        try
        {
            if (outside is not null)
            {
                fileSystem.CreateDirectory(outside);
            }

            unreadied = await UnreadiedAsync(ground, held, mainCheckout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            release?.Invoke();
            throw;
        }

        return new ExecutionIsolation(ground.Kind, held.Mode, held.Mechanism, held.Profile, held.Without, held.Remedy)
        {
            UnreadiedSdks = unreadied,
            Unplaced = held.Unplaced,
            Release = release,
            After = held.After,
            Outside = outside,
            Withheld = ground.Kind == IsolatedExecution.Legs ? AgentChildEnvironment.Taken(_own().Keys, config) : [],
            LinkedWorktrees = held.LinkedWorktrees,
            HiddenOnADrive = held.HiddenOnADrive,
            Readable = held.Readable,
            UnlaidPackages = held.UnlaidPackages,
            GitAlone = held.GitAlone,
        };
    }

    /// <summary>
    /// The decision over a run's commit or push in <paramref name="tree"/> under <paramref name="mechanism"/>, a mechanism in
    /// which git does neither: no lock file is made directly in a git directory that holds a sealed place
    /// (<see cref="IIsolationMechanism.AnchorCost"/>), and no shell starts there to reach a remote by. Either isolates one
    /// thing, the hooks it runs. Where none stands for it git works alone, as every other git of the tool's does, a push's
    /// own question among them (<see cref="PublisherCommands.AskPush"/>) - with the hooks off (<see cref="GitHooks.Off"/>), so
    /// one made in between is run by nobody, outside the isolation under either mode - and nothing the agents wrote runs. Where
    /// one stands, or is configured, it is never passed over: no mechanism, and why. What signs, what filters, the remote's
    /// address and what reaches it and hands it a credential are the person's configuration, which no work writes - but a
    /// fold puts the agents' work in the work tree, so one is refused wherever what it reads, starts or reaches is not told to
    /// be outside (<see cref="GitStartedPrograms"/>); an address that leads to a place the work writes is refused by the one rule of
    /// it (<see cref="GitMirrors"/>).
    /// </summary>
    private async Task<Held> GitOfAsync(string mode, IIsolationMechanism mechanism, HookedGit work, string tree, GitPlaces places, string mainCheckout, string worktrees, CancellationToken cancellationToken)
    {
        var directory = places.Hooks.GetValueOrDefault(tree);
        var file = directory is null ? null : GitHooks.FilesOf(work.Hooks, host.Current == PlatformId.Windows).Select(name => Path.Combine(directory, name)).FirstOrDefault(fileSystem.IsFileOrUnlooked);
        var hook = file is null ? null : $"'{file}'";
        var byShell = file is null || StartsAShell(file);

        if (hook is null)
        {
            var asked = await git.RunAsync(tree, ["config", "--list", "--show-origin", "--includes", "-z"], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!asked.Succeeded)
            {
                return Held.None(mode, IsolationLack.Tree, $"git could not say what the configuration of '{tree}' has it run ({asked.FailureMessage})", "put right what git reports");
            }

            // One the configuration names is no file of the hooks' directory, and pointing git at another turns it off for none.
            hook = GitStartedPrograms.ConfiguredHook(asked.StandardOutput) is { } configured ? $"its configuration names as {configured}" : null;

            if (hook is null)
            {
                IReadOnlyList<string>? addresses = null;

                if (work.Remote is { } remote)
                {
                    var told = await git.RunAsync(tree, ["remote", "get-url", "--push", "--all", remote], cancellationToken: cancellationToken).ConfigureAwait(false);
                    addresses = told.Succeeded ? [.. told.OutputLines.Where(line => line.Length > 0)] : [remote];
                }

                var onWindows = host.Current == PlatformId.Windows;
                var placing = new GitPlacing(GitHome.Of(name => _hidden.Variables(name), fileSystem.DirectoryExists), GitMirrors.FollowedOn(fileSystem), fileSystem.Opened, fileSystem.KindOf, fileSystem.IsSpecialFile, onWindows);

                return new GitStartedPrograms(tree, _hidden.Variables, host.HomeDirectory, [mainCheckout, tree, worktrees], fileSystem.ResolveLinks, place => fileSystem.FileExists(place) || fileSystem.DirectoryExists(place), address => GitLocalPlace.Of(address, tree, placing), onWindows)
                    .NotTold(asked.StandardOutput, places.Includes, addresses) is { } reached
                    ? Held.None(
                        mode,
                        IsolationLack.Machine,
                        $"git makes no {work.Name} inside {mechanism.Name}'s container, and outside it could run what agents wrote: {reached}",
                        "keep what git reads and starts outside the repository, a program named by its whole path with no words of its own, or run the agents from WSL 2, where bubblewrap isolates them")
                    : Held.Alone(mode, NoHook(work));
            }
        }

        if (byShell && await platform.CannotRunAsync(mainCheckout, new IsolatedStart(IsolatedStart.GitShell, $"git runs the hook {hook} by it"), cancellationToken).ConfigureAwait(false) is { } noShell)
        {
            return Held.None(mode, IsolationLack.Machine, noShell.Unavailable, noShell.Remedy);
        }

        return Held.None(
            mode,
            IsolationLack.Machine,
            $"git makes no {work.Name} inside {mechanism.Name}'s container, where it can make no lock file in a .git that holds a guarded place, and the {work.Name} runs the hook {hook}, which nothing may run outside",
            $"run the agents from WSL 2, where bubblewrap isolates them, or {IsolationPlatform.PreferredRemedy}");
    }

    /// <summary>What is said of a commit or a push git made alone (<see cref="ExecutionIsolation.GitAlone"/>), in its record.</summary>
    /// <param name="work">Which it is.</param>
    internal static string NoHook(HookedGit work) => $"no hook of a {work.Name}'s is there, so git alone made the {work.Name}, with every hook off: nothing the agents wrote ran";

    /// <summary>
    /// Whether git for Windows starts the hook <paramref name="file"/> by its shell: its first line names a shell, or
    /// <c>env</c>, which stands beside it, or no program at all.
    /// </summary>
    private bool StartsAShell(string file)
    {
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var line = fileSystem.ReadAllText(file).Split('\n', 2)[0].Trim();
            var program = line.StartsWith("#!", StringComparison.Ordinal) ? line[2..].Trim().Split(' ', 2)[0] : null;

            return program is null or "" || Path.GetFileNameWithoutExtension(program) is "env" || program.EndsWith("sh", StringComparison.Ordinal) || program.EndsWith("sh.exe", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }
    }

    /// <summary>A directory of an execution's own beside its caches and temporary directories, which no child writes, by a name of its own.</summary>
    private string OutsideOfItsOwn()
        => Path.Combine(UserState.IsolationDirectory(host.HomeDirectory, host.Current, _hidden.Variables), IsolationCaches.OutsideDirectory, Guid.NewGuid().ToString("N")[..12]);

    /// <summary>
    /// Runs the first command of each .NET SDK the trees of <paramref name="ground"/> are built by, where the account holds no sign of one, outside the isolation and before its
    /// work starts inside: what is said of each that could not be. For a tree's toolchain, whose <c>dotnet</c> leaves no mark, only where NuGet's configuration is missing and no home given it holds one; none where nothing isolates the work, which makes its own.
    /// </summary>
    private async Task<IReadOnlyList<string>> UnreadiedAsync(ExecutionGround ground, Held held, string mainCheckout, CancellationToken cancellationToken)
    {
        if (dotnet is null || held.Mechanism is null)
        {
            return [];
        }

        var empty = OutsideOfItsOwn();

        try
        {
            return await dotnet.ReadyAsync(ground.Trees, [mainCheckout, .. ground.WritableRoots], empty, cancellationToken, nuGetAlone: ground.Kind == IsolatedExecution.Toolchain).ConfigureAwait(false);
        }
        finally
        {
            Removed(empty);
        }
    }

    /// <summary>
    /// The decision over <paramref name="ground"/>, whoever asks: the mode; the mechanism and the profile built from the
    /// ground, with what takes its temporary directory away; or why there is none and the remedy. Work that starts without
    /// the isolation - a launch's under either mode, an execution's where the mode lets it - writes every place, but a launch
    /// given no tool of its own (<see cref="IsolationGround.WritesUnheld"/>), and is
    /// recorded so for every process (<see cref="GitWorkRecords"/>) before it starts: no git directory is sealed while it
    /// may run, and no object store or include trusted. It refuses no git of the tool's a place to start in
    /// (<see cref="GitMirrors.InTheWorks"/>): what isolated work writes alone does.
    /// </summary>
    private async Task<Held> HeldAsync(HarnessConfig config, IsolationGround ground, string mainCheckout, string unreadRemedy, CancellationToken cancellationToken)
    {
        var held = await DecidedAsync(config, ground, mainCheckout, unreadRemedy, cancellationToken).ConfigureAwait(false);

        // What may not run under either mode starts nothing to record, nor does git alone, which runs nothing of the agents'.
        if (held.Mechanism is null && !held.GitAlone && !held.EveryMode && (ground.LaunchDirectory is not null || string.Equals(held.Mode, AgentIsolationMode.Preferred, StringComparison.Ordinal)))
        {
            pins?.Records?.Record([], ground.WritesUnheld is { } writes ? [.. writes.Select(Real).Distinct(PathCase.Comparer)] : null);
        }

        return held;
    }

    /// <summary>The decision over <paramref name="ground"/>, as <see cref="HeldAsync"/> gives it, before what is recorded of it.</summary>
    private async Task<Held> DecidedAsync(HarnessConfig config, IsolationGround ground, string mainCheckout, string unreadRemedy, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var mode = AgentIsolationMode.Of(config);

        // A place the user keeps credentials in, or a Claude Code directory, that no reader can tell, or a place hidden whose
        // spellings cannot all be told, can be hidden nowhere, by any mechanism: what would need it hidden is refused under
        // either mode, before anything is probed.
        if (Judged(ground.SlotDirectories, ground.Hidden).Unplaced is { } unplaced)
        {
            return Held.None(mode, unplaced);
        }

        var availability = await platform.ProbeAsync(mainCheckout, cancellationToken).ConfigureAwait(false);

        if (availability.Mechanism is not { } mechanism)
        {
            return Held.None(mode, IsolationLack.Machine, availability.Unavailable, availability.Remedy);
        }

        // The machine has the mechanism; whether it serves this work is asked of what this work starts, and of nothing else.
        foreach (var start in ground.Starts)
        {
            if (await platform.CannotRunAsync(mainCheckout, start, cancellationToken).ConfigureAwait(false) is { } unserved)
            {
                return Held.None(mode, IsolationLack.Machine, unserved.Unavailable, unserved.Remedy) with { LaunchAlone = ground.LaunchDirectory is not null };
            }
        }

        string root;

        try
        {
            root = UserState.IsolationDirectory(host.HomeDirectory, host.Current, _hidden.Variables);
        }
        catch (VariableNamesNoDirectoryException ex)
        {
            return Held.None(mode, IsolationLack.Machine, $"the isolation's caches have nowhere to be kept: {ex.Message.TrimEnd('.')}", VariableNamesNoDirectoryException.Remedy);
        }

        if (host.Current == PlatformId.Windows && UserState.IsBelowAppData(host.HomeDirectory, root))
        {
            return Held.None(
                mode,
                IsolationLack.Machine,
                $"the isolation's caches would be kept in '{root}', and Windows lets nothing inside its container write below AppData",
                $"name another directory in {UserState.Variable}, or none, or {IsolationPlatform.PreferredRemedy}");
        }

        // The lock of every mirror's place is the account's, kept by its home as the system keeps it, never by a variable of
        // this process's: every process of the account - a service's, the user's shell's - holds the same lock for a place,
        // and every launch hides that one directory, whatever environment the process that launched it was given.
        if (UserState.AccountIsolationDirectory(host) is not { } account)
        {
            return Held.None(mode, IsolationLack.Machine, AccountUnnamed, AccountUnnamedRemedy);
        }

        var locks = GitWorkRecords.LocksIn(account);

        // Before git is asked in any of them; each command line of the profile looks again (IsolationProfile.LedAway).
        var spelt = Beneath(ground, mainCheckout);

        if (LedAway(spelt) is { } led)
        {
            return Held.None(mode, led);
        }

        // A root beneath a tree of the agents' is given by its own path below that tree, never by where following it led: a link
        // put there at any moment then leads the work to nothing it may write.
        var below = spelt.ToDictionary(each => each.Root, each => Path.Combine(Real(each.Tree), Path.GetRelativePath(each.Tree, each.Root)), PathCase.Comparer);
        string PlaceOf(string path) => below.TryGetValue(path, out var own) ? own : Real(path);

        var gitPlaces = await GitPlacesAsync(ground.Trees, cancellationToken).ConfigureAwait(false);

        if (gitPlaces.Unread is { } unread)
        {
            return Held.None(mode, gitPlaces.Lack, unread, gitPlaces.Remedy ?? unreadRemedy);
        }

        if (ground.Git is { } hooked && mechanism.AnchorCost is not null)
        {
            if (gitPlaces.Untrusted is var (unlisted, listing))
            {
                return Held.None(mode, IsolationLack.Machine, unlisted, listing);
            }

            return await GitOfAsync(mode, mechanism, hooked, ground.WritableRoots[0], gitPlaces, mainCheckout, Path.GetFullPath(Path.Combine(mainCheckout, config.Worktrees?.Root ?? WorktreeSettings.DefaultRoot)), cancellationToken).ConfigureAwait(false);
        }

        // What the work may leave in the git directories it writes that no rule holds is looked at once it has run, against
        // what is there before it starts.
        var writtenTrees = Written(ground, gitPlaces, PlaceOf);
        var before = await LeftAsync(writtenTrees, told: null, cancellationToken).ConfigureAwait(false);

        if (before.Unread is { } unreadBefore)
        {
            return Held.None(mode, IsolationLack.Tree, unreadBefore, "look at what keeps git from listing the repository's refs, and remove it");
        }

        var cachesRoot = Path.Combine(root, IsolationCaches.Directory);
        var comparer = PathCase.Comparer;

        // A tree the ground writes that is one of git's linked worktrees is said at the start: the work writes its own git
        // directory alone there, so git add and git fetch fail inside the isolation.
        var linkedWorktrees = gitPlaces.Directories
            .Where(directory => ground.WritableRoots.Any(writable => comparer.Equals(PlaceOf(writable), PlaceOf(directory.Tree)))
                && !comparer.Equals(Real(directory.GitDirectory), Real(directory.CommonDirectory)))
            .Select(directory => $"'{directory.Tree}' is one of git's linked worktrees: git add and git fetch fail there inside the isolation")
            .ToList();

        // What is written: the ground's roots, and what git writes of a tree that is itself written - its own git directory,
        // whatever the tree's kind. Its caches are its write scope's own, those of every scope gone swept.
        var written = ground.WritableRoots
            .Select(PlaceOf)
            .Concat(writtenTrees.SelectMany(GitWritten).Select(Real))
            .Distinct(comparer)
            .ToList();

        IsolationCaches.Sweep(fileSystem, cachesRoot);

        // On Windows an older version kept them in the account's directory, below AppData, and one may still run: those of
        // places that are gone go, as here.
        if (host.Current == PlatformId.Windows && Path.Combine(account, IsolationCaches.Directory) is var kept && !comparer.Equals(kept, cachesRoot))
        {
            IsolationCaches.Sweep(fileSystem, kept);
        }

        // So is the lock of every mirror's place whose git directory is gone - an agent's repository taken back with its
        // tree - at the launch's start, before any git of its own holds one: one pass over the locks, each removed only where
        // it is held alone at once, so a git of another process's that holds one keeps it.
        MirrorLock.Sweep(HeldDirectory.SystemNative, locks);
        pins?.Records?.Made?.Sweep();
        var caches = IsolationCaches.Prepared(fileSystem, cachesRoot, written, ground.AgentSocket is { } reached ? [Real(reached)] : []);

        IReadOnlyList<string> unlaid = [];

        // Before the scope's first work that starts dotnet, and never for work that starts none: what is laid is copied.
        if (ground.Starts.Any(start => string.Equals(Path.GetFileNameWithoutExtension(start.Program), "dotnet", StringComparison.OrdinalIgnoreCase))
            && PersonsPackages.Folder(fileSystem, host, _hidden.Variables, mainCheckout) is { } persons)
        {
            var (_, why) = await PersonsPackages.LayAsync(
                fileSystem,
                git,
                persons,
                mainCheckout,
                IsolationCaches.Environment(caches).Single(one => one.Key == PersonsPackages.Variable).Value,
                Path.Combine(root, IsolationCaches.TempDirectory, Guid.NewGuid().ToString("N")[..12]),
                cancellationToken).ConfigureAwait(false);
            unlaid = why is null ? [] : [why];
        }

        // An execution's temporary directory is its own, under the isolation's own, taken away when it ends; a mechanism
        // that gives the child one of its own is named none. A launch keeps none: no agent runs a command line, and Claude
        // Code's own process, the one thing of a launch started inside, is given a temporary directory of its own
        // (ClaudeCodeOf).
        var temp = mechanism.OwnTemp || ground.LaunchDirectory is not null
            ? null
            : Path.Combine(root, IsolationCaches.TempDirectory, Guid.NewGuid().ToString("N")[..12]);

        if (temp is not null)
        {
            fileSystem.CreateDirectory(temp);
        }

        var built = Built(ground, gitPlaces, [.. written, Real(caches)], caches, temp, mechanism, locks, mode);

        if (built.Unheld is { } unheld)
        {
            if (temp is not null)
            {
                Removed(temp);
            }

            return Held.None(mode, unheld.Lack, unheld.Why, unheld.Remedy);
        }

        // Said once every fault of the trees was looked for, which no mode passes: what the mode lets run without the isolation goes on so.
        if (gitPlaces.Untrusted is var (untrusted, trusted))
        {
            if (temp is not null)
            {
                Removed(temp);
            }

            return Held.None(mode, IsolationLack.Machine, untrusted, trusted);
        }

        // Each tree's git directories, as git named them now, for every later git of the tool's in it: a linked worktree's
        // .git file, and a commondir a main checkout's .git came to hold, would lead it elsewhere. With them the places the
        // isolation hides, for the mirror every such git is run over; the places the work writes, its own temporary
        // directory among them, below each of which a sealed place may stand - taken for written all the same, so an
        // alternate the mirror keeps is one the work writes no part of; and whether the work writes the git directory that
        // holds the tree's configuration (GitWritten, the one owner of what git directory the work writes, for the seal as
        // for the mirror), whose configuration the mirror then makes, never the person's kept whole.
        IReadOnlyList<string> writes = [.. written, Real(caches), .. built.Profile.Temp is { } launchTemp ? [launchTemp] : Array.Empty<string>()];
        var pinned = gitPlaces.Directories
            .Select(directory => (Directory: directory, WritesGit: writtenTrees
                .Where(tree => comparer.Equals(Real(tree.Tree), Real(directory.Tree)))
                .SelectMany(GitWritten)
                .Any(gitDirectory => comparer.Equals(Real(gitDirectory), Real(directory.CommonDirectory)))))
            .ToList();

        // A git directory below a place the work writes that is no tree of its own is written with it, and named with it: a record
        // names what its work writes of git itself, so what another launch of this process seals never hides it (GitWorkRecords).
        if (ground.WritesGit)
        {
            writes = [.. writes, .. gitPlaces.Directories.Select(directory => Real(directory.CommonDirectory)).Where(common => written.Any(place => PathContainment.IsBelow(place, common, PathCase.Compared) && !writes.Contains(common, comparer))).Distinct(comparer)];
        }

        // Recorded for every process before the work starts, as every git of a tool's process in these trees then reads it
        // (GitWorkRecords) - the trees pinned among it, which every other process's gits then meet as this one's do: a launch
        // whose record cannot be kept starts no work.
        try
        {
            pins?.Records?.Record(
                [.. pinned.Where(pin => !pin.WritesGit).Select(pin => Real(pin.Directory.CommonDirectory)).Distinct(comparer)],
                writes,
                [.. pinned.Select(pin => new GitWorkPin(pin.Directory.Tree, pin.Directory.GitDirectory, pin.Directory.CommonDirectory, pin.WritesGit, built.Profile.Hidden, writes, pins.MarkOf(pin.Directory.Tree)))]);
        }
        catch (HarnessException)
        {
            if (temp is not null)
            {
                Removed(temp);
            }

            throw;
        }

        // Before any pin is met: what is read of a tree while this work goes on is read again.
        var ended = pins?.Working(writes);

        foreach (var (directory, writesGit) in pinned)
        {
            pins?.Pin(directory.Tree, directory.GitDirectory, directory.CommonDirectory, built.Profile.Hidden, writes, writesGit, sealsAlternates: true);
        }

        // What tells a git of the tool's inside that it runs in the isolation made over these trees, set by the isolation itself and
        // nowhere else: every launch's own, so one started inside another is given none of the other's.
        IsolationProfile Marked(IsolationProfile profile)
            => pins?.Records is null ? profile : profile with { Environment = [.. profile.Environment, new(HeldTrees.Variable, HeldTrees.Said(pinned.Select(pin => pins.MarkOf(pin.Directory.Tree))))] };

        string? LedSince()
        {
            // Asked outside the work's own view of the machine, as what stands at a hidden place is.
            using var whole = PhaseIsolation.Leave();

            // And each root itself, its temporary directory among them, whose place was its real one as the profile was made.
            if (LedAway(spelt) is { } away)
            {
                return away.Said();
            }

            return new[] { built.Profile, built.ClaudeCode }.OfType<IsolationProfile>()
                .SelectMany(profile => profile.Writes.Where(write => write is { Writable: true, Directory: true }).Select(write => write.Path).Concat(profile.Temp is { } own ? [own] : []))
                .Distinct(PathCase.Comparer)
                .Select(Elsewhere)
                .FirstOrDefault(led => led is not null)
                ?.Said();
        }

        // The refusal of a place a link stands at that leads away from it: a volume mounted on a folder is told as a link, and is that place itself.
        UnplacedPlace? Elsewhere(string place)
        {
            try
            {
                return fileSystem.IsLink(place) && !PathContainment.AreSame(fileSystem.ResolveLinks(place), place, PathCase.Compared)
                    ? new UnplacedPlace(place, $"'{place}' is a link where the agents' work writes, and what a link there leads to is not theirs to write", $"take the link '{place}' away, or put a directory in its place")
                    : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return new UnplacedPlace(place, $"whether '{place}', which the agents' work writes, is a link that leads elsewhere cannot be told: {ex.Message.TrimEnd('.')}", "put right what keeps it from being looked at");
            }
        }

        void Release()
        {
            if (temp is not null)
            {
                Removed(temp);
            }

            ended?.Invoke();
        }

        return new Held(mode, mechanism, Marked(built.Profile) with { LedAway = LedSince }, built.ClaudeCode is { } claude ? Marked(claude) with { LedAway = LedSince } : null, null, null, linkedWorktrees, Release, async (told, token) => LeftSince(before, await LeftAsync(writtenTrees, told, token).ConfigureAwait(false)))
        {
            HiddenOnADrive = built.HiddenOnADrive,
            Readable = built.Readable,
            UnlaidPackages = unlaid,
        };
    }

    /// <summary>A decision as the builder makes it, before it is a launch's or an execution's.</summary>
    private sealed record Held(string Mode, IIsolationMechanism? Mechanism, IsolationProfile? Profile, IsolationProfile? ClaudeCode, string? Without, string? Remedy, IReadOnlyList<string> LinkedWorktrees, Action? Release, Func<Action<WaitTold>?, CancellationToken, Task<string?>>? After = null)
    {
        /// <summary>The place no reader can tell that leaves it no mechanism under either mode (<see cref="IsolationDecision.Unplaced"/>).</summary>
        public UnplacedPlace? Unplaced { get; init; }

        /// <summary>What is said of each place hidden on a drive of the Windows machine (<see cref="ExecutionIsolation.HiddenOnADrive"/>).</summary>
        public IReadOnlyList<string> HiddenOnADrive { get; init; } = [];

        /// <summary>What of them can be read all the same (<see cref="IsolationDecision.Readable"/>).</summary>
        public IReadOnlyList<string> Readable { get; init; } = [];

        /// <summary>Why the user's packages could not be copied for it (<see cref="IsolationDecision.UnlaidPackages"/>).</summary>
        public IReadOnlyList<string> UnlaidPackages { get; init; } = [];

        /// <summary>Whether what has no mechanism by it may not run under either mode (<see cref="IsolationDecision.EveryMode"/>).</summary>
        public bool EveryMode => Unplaced is not null;

        /// <summary>No isolation for <paramref name="why"/>: the one place a cause's side decides whether the mode may let the work run without.</summary>
        public static Held None(string mode, IsolationLack lack, string? why, string? remedy)
            => lack == IsolationLack.Tree && why is not null && remedy is not null
                ? None(mode, new UnplacedPlace(string.Empty, why, remedy))
                : new(mode, null, null, null, why, remedy, [], null);

        /// <summary>None needed, for <paramref name="why"/>: nothing of the agents' runs, so it runs outside under either mode, with no remedy to say (<see cref="IsolationDecision.Unheld"/>).</summary>
        public static Held Alone(string mode, string why) => new(mode, null, null, null, why, null, [], null) { GitAlone = true };

        /// <summary>Whether the machine's mechanism holds the agents' work, and a launch's own process alone runs without it (<see cref="LaunchIsolation.LaunchAlone"/>).</summary>
        public bool LaunchAlone { get; init; }

        /// <summary>Whether it is git's alone (<see cref="ExecutionIsolation.GitAlone"/>).</summary>
        public bool GitAlone { get; init; }

        /// <summary>No isolation, and no work under either mode, for a place that cannot be held.</summary>
        public static Held None(string mode, UnplacedPlace unplaced) => new(mode, null, null, null, unplaced.Why, unplaced.Remedy, [], null) { Unplaced = unplaced };
    }

    /// <summary>
    /// What the work may leave in the git directories it writes that no rule of the isolation holds, and git started outside
    /// goes on with as it lies.
    /// </summary>
    /// <param name="Operations">Each operation's state there is (<see cref="OperationState"/>), by its path, with what it holds.</param>
    /// <param name="Replacements">Every replacement of each repository whose refs are written: its common directory, its ref and the object it names.</param>
    /// <param name="Unread">Why git could not say what replacements there are; null where it did.</param>
    private sealed record Left(IReadOnlyDictionary<string, string> Operations, IReadOnlySet<(string Common, string Ref, string Object)> Replacements, string? Unread);

    /// <summary>
    /// Each tree of <paramref name="gitPlaces"/> that is one of <paramref name="ground"/>'s writable roots, with its git
    /// directories: those whose git the work writes - a linked worktree's own git directory alone, a main checkout's and an
    /// agent repository's whole (<see cref="GitWritten"/>). Told by <paramref name="placeOf"/>, which follows no root beneath a
    /// tree of the agents' to where a link leads it.
    /// </summary>
    private IReadOnlyList<(string Tree, string GitDirectory, string CommonDirectory, bool Reftable)> Written(IsolationGround ground, GitPlaces gitPlaces, Func<string, string> placeOf)
    {
        var comparer = PathCase.Comparer;

        return !ground.WritesGit ? [] : [.. gitPlaces.Directories.Where(directory => ground.WritableRoots.Any(root => comparer.Equals(placeOf(root), placeOf(directory.Tree))))];
    }

    /// <summary>
    /// What there is in the git directories of <paramref name="written"/> that git started outside would go on with: each
    /// operation's state in each tree's own git directory, with what it holds; and every replacement of each repository,
    /// listed by git - whatever keeps its refs, loose files, <c>packed-refs</c> or a reftable - so nothing the work wrote is
    /// read by the tool itself, and git waited for to its end, however many refs it lists (<see cref="Waits.ForAsync"/>),
    /// each wait told through <paramref name="told"/>, or the running operation's teller (<see cref="Waits.Told"/>) where none
    /// is given.
    /// </summary>
    private async Task<Left> LeftAsync(IReadOnlyList<(string Tree, string GitDirectory, string CommonDirectory, bool Reftable)> written, Action<WaitTold>? told, CancellationToken cancellationToken)
    {
        var comparer = PathCase.Comparer;
        var operations = new Dictionary<string, string>(comparer);
        var replacements = new HashSet<(string Common, string Ref, string Object)>();

        foreach (var gitDirectory in written.Select(directory => directory.GitDirectory).Distinct(comparer))
        {
            foreach (var place in OperationState.Select(name => Path.Combine(gitDirectory, name)))
            {
                if (Holding(gitDirectory, place) is { } holds)
                {
                    operations[place] = holds;
                }
            }
        }

        // The repositories whose refs the work writes are those whose git directory it writes whole - a main checkout's, an
        // agent repository's own. A linked worktree's work writes no ref of its repository's: its common directory is
        // read-only to it, so its replacements are not the work's to make or move.
        foreach (var (tree, _, common, _) in written
                     .Where(directory => comparer.Equals(Real(directory.GitDirectory), Real(directory.CommonDirectory)))
                     .DistinctBy(directory => directory.CommonDirectory, comparer))
        {
            var listing = await Waits.ForAsync(
                token => git.RunAsync(tree, ["for-each-ref", "--format=%(objectname) %(refname)", ReplaceRefs], cancellationToken: token),
                new WaitWatch($"git to list the replacements of '{common}'", told ?? Waits.Told, Bound: null, _clock),
                cancellationToken).ConfigureAwait(false);

            // Only the caller's stop ends the wait short of git's answer: no bound of the tool's own stands on it.
            if (cancellationToken.IsCancellationRequested)
            {
                throw listing.Stopped(cancellationToken);
            }

            if (listing.Value is not { } listed || !listed.Succeeded)
            {
                return new Left(operations, replacements, $"git could not list the replacements of '{common}' ({listing.Value?.FailureMessage ?? "it was stopped"})");
            }

            foreach (var line in listed.OutputLines)
            {
                if (line.Trim().Split(' ', 2) is [var named, var reference])
                {
                    replacements.Add((common, reference, named));
                }
            }
        }

        return new Left(operations, replacements, null);
    }

    /// <summary>Where git keeps the refs that put one object's content in place of another's.</summary>
    private const string ReplaceRefs = "refs/replace/";

    /// <summary>
    /// What the operation's state at <paramref name="place"/>, in <paramref name="gitDirectory"/>, holds, as one text that
    /// differs wherever it does - each file beneath it by its path and its content's hash, every byte of it read once as it
    /// streams, however large, never through a link - and a text no other equals where it cannot be read whole: a link, a
    /// pipe or a device, a file that went while it was read. Null where nothing is there.
    /// </summary>
    private string? Holding(string gitDirectory, string place)
    {
        try
        {
            var kind = fileSystem.KindOf(place);
            List<string>? files = kind switch
            {
                PathKind.None => null,
                PathKind.File => [place],
                PathKind.Directory => fileSystem.EnumerateFiles(place, recursive: true).Order(StringComparer.Ordinal).ToList(),
                _ => throw new IOException($"'{place}' is a link"),
            };

            if (files is null)
            {
                return null;
            }

            using var hash = FileContentHash.Running();
            var buffer = new byte[81920];

            foreach (var file in files)
            {
                hash.Append(System.Text.Encoding.UTF8.GetBytes($"{Path.GetRelativePath(gitDirectory, file)}\0"));
                using var stream = UnfollowedFiles.OpenRead(fileSystem, gitDirectory, file);

                while (stream.Read(buffer) is var count and > 0)
                {
                    hash.Append(buffer.AsSpan(0, count));
                }

                hash.Append([0]);
            }

            return $"{kind} {hash.Content()}";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"unread {Guid.NewGuid():N}";
        }
    }

    /// <summary>
    /// Why nothing of the tool's may go on over the trees once the work has run, from what was there before it,
    /// <paramref name="before"/>, and what is there now, <paramref name="now"/>: git could not say what is there; the
    /// first operation's state made or changed; else the first replacement made or moved - as a sentence with the remedy;
    /// null where none.
    /// </summary>
    private static string? LeftSince(Left before, Left now)
    {
        if (now.Unread is { } unread)
        {
            return $"{unread}, and whether the work put other content in place of an object cannot be told - so nothing goes on over the trees; look at what keeps git from listing the repository's refs, and remove it";
        }

        foreach (var (place, holds) in now.Operations.OrderBy(operation => operation.Key, StringComparer.Ordinal))
        {
            var was = before.Operations.GetValueOrDefault(place);

            if (!string.Equals(was, holds, StringComparison.Ordinal))
            {
                return $"'{place}' {(was is null ? "was made" : "changed")} while it ran: the state of an operation under way, which git's next continue outside - the user's, an editor's - goes on with as it lies, running each exec line its todo holds - so nothing goes on over the trees; look at what it holds, and remove it - never continue the operation, nor abort it, which puts the branch where the state says";
            }
        }

        return now.Replacements.Where(replacement => !before.Replacements.Contains(replacement)).OrderBy(replacement => replacement.Ref, StringComparer.Ordinal).FirstOrDefault() is ({ } common, { } name, _)
            ? $"'{common}' came to hold {name} while it ran: a replacement, which puts other content in place of an object for every git started outside that reads it - so nothing goes on over the trees; look at what it puts in place, and remove it with git update-ref -d {name}"
            : null;
    }

    /// <summary>
    /// Keeps the checkouts of other repositories that stand in <paramref name="tree"/> before any work this process knows of writes
    /// it (<see cref="GitDirectoryPins.KeepOthers"/>), once: what stands there later may be the work's, made to have its changes taken
    /// for another repository's. None of an agent's tree, which began with none; and where git cannot say, none is known.
    /// </summary>
    private async Task KeepOthersAsync(string tree, string common, CancellationToken cancellationToken)
    {
        if (pins is null || pins.OthersOf(tree) is not null || AgentRepositoryMark.OfMet(fileSystem, tree) is not null)
        {
            return;
        }

        try
        {
            if (!pins.Covers(tree))
            {
                pins.KeepOthers(tree, await OtherCheckouts.AmongAsync(fileSystem, tree, common, await git.ListNamesAsync(tree, ["ls-files", "-z", "--others", "--exclude-standard"], cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false));
            }
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Said by the git that is asked next of the tree, where it matters: without the list less is believed, never more.
        }
    }

    /// <summary>
    /// git's own places of each of <paramref name="trees"/>, as git names them: what a write must not reach - the hooks
    /// directory git runs hooks from (<c>core.hooksPath</c> where it is set) and the common directory's own <c>hooks/</c>
    /// beside it, which git runs from again once the setting is gone; the common directory's <c>config</c>,
    /// <c>config.worktree</c> and <c>info/</c>; its <c>refs/replace/</c>, whose refs put other content in place of an
    /// object every checkout reads, and <c>objects/info/</c>, whose alternates lend it another store's; its own
    /// <c>commondir</c>, which leads git to another repository's own files, and its <c>worktrees/</c>, which holds every
    /// linked worktree's git directory; each linked worktree's <c>config.worktree</c> and its <c>commondir</c> and
    /// <c>gitdir</c>, which say where its repository is, and its <c>.git</c> file, which says where its git directory is -
    /// the tree's own and every other's git lists; every git directory's <c>modules/</c> - the common one's and each
    /// linked worktree's - whole, for it holds the submodules' own git directories,
    /// their configuration and hooks; and every configuration file git reads in the tree, the user's and what each includes
    /// among them - and each tree's own and common git directory, where the tree is its repository's top, with every file a
    /// configuration file names to include, whether its condition holds now or not (<see cref="GitPlaces.Includes"/>): of
    /// the files git reads in the tree, and of every configuration a git of a submodule or a worktree reads - each
    /// submodule's own, at any depth, and each linked worktree's <c>config.worktree</c> (<see cref="ConfigurationsBelow"/>)
    /// - read by the tool itself as git reads it, a file it cannot read so refusing the isolation naming it; and
    /// whether the repository keeps its refs in a reftable. Or why git could not
    /// say - an answer that is no whole path among it, which git before 2.31 gives - or why what it says cannot be
    /// trusted: a main checkout's <c>.git</c> holding a <c>commondir</c> that leads anywhere but to itself. Each directory
    /// git answers or lists is made whole as every program joining a name to it reads it, git among them
    /// (<see cref="PlatformPaths.MadeWhole"/>), never trimmed; one no reader can tell - <c>core.hooksPath</c> naming
    /// <c>C:\x\hooks </c>, which git joins <c>pre-commit</c> to as <c>C:\x\hooks \pre-commit</c> while every reader handed
    /// it whole reads <c>C:\x\hooks</c> - is refused, naming the setting that moves it (<see cref="GitAnswer"/>).
    /// </summary>
    /// <param name="trees">The trees the agent touches.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="UntoldPathException">Where a main checkout's <c>commondir</c> leads cannot be told past a place, which is named.</exception>
    public async Task<GitPlaces> GitPlacesAsync(IReadOnlyList<string> trees, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trees);

        var comparer = PathCase.Comparer;
        var windows = OperatingSystem.IsWindows();
        var places = new List<IsolatedPath>();
        var directories = new List<(string Tree, string GitDirectory, string CommonDirectory, bool Reftable)>();
        var listed = new HashSet<string>(comparer);
        var read = new HashSet<string>(comparer);
        var includes = new List<string>();
        var configurations = new List<string>();
        var hooked = new Dictionary<string, string>(comparer);
        (string Why, string Remedy)? untrusted = null;
        var ownConfigurations = new List<string>();

        foreach (var tree in trees.Distinct(comparer))
        {
            var dotGit = Path.Combine(tree, ".git");

            // A main checkout's .git holding a commondir that leads anywhere but to itself leads git - this tool's own
            // unpinned among it - to another repository's own files: git's answers here would be that one's.
            if (fileSystem.IsDirectoryOrUnlooked(dotGit) && !LeadsToItselfAsRead(dotGit))
            {
                var pointer = Path.Combine(dotGit, CommonDirectoryFile);

                return GitPlaces.Not(
                    IsolationLack.Tree,
                    $"'{pointer}' leads git to another repository's own files, where a main checkout's git directory holds none but one naming itself - something made it",
                    $"look at where '{pointer}' leads, and remove it");
            }

            // Each place asked for, one line of git's answer each, in the order asked: the words that ask git for it and what
            // its line is read as come from one list (GitAnswer.All), so no reorder pairs a line with another's words.
            var answer = await git.RunAsync(tree, ["rev-parse", AbsoluteAsked, .. GitAnswer.All.SelectMany(asked => asked.Asked), "--show-ref-format"], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!answer.Succeeded || answer.OutputLines.Count < GitAnswer.All.Count)
            {
                return GitPlaces.Not(IsolationLack.Tree, $"git could not say where '{tree}' keeps its own files ({answer.FailureMessage})");
            }

            var whole = new Dictionary<GitAnswer, string>();

            // One reading of each line, which says why it is none: git before 2.31 knows no --path-format=absolute and answers
            // it back as a line of its own, every place after it a line late and relative - no whole path, which says git's
            // age and is the machine's; any other is what a configuration says, and one no reader can tell names the setting that moves it.
            foreach (var (asked, line) in GitAnswer.All.Zip(answer.OutputLines))
            {
                if (!PlatformPaths.TryMadeWhole(line, windows, directory: true, out var made, out var why))
                {
                    return Path.IsPathFullyQualified(line)
                        ? GitPlaces.Not(
                            IsolationLack.Tree,
                            PlatformPaths.Untold($"git answered '{line}' for {asked.What} of '{tree}'", why, "what git runs and reads there could not be held from the work"),
                            asked.SetTo(PlatformPaths.WholePlace(windows, directory: true)))
                        : GitPlaces.Not(answer.OutputLines[0] == AbsoluteAsked ? IsolationLack.Machine : IsolationLack.Tree, $"git answered '{line}' for where '{tree}' keeps its own files, which is no whole path");
                }

                whole[asked] = made;
            }

            var (gitDirectory, common, hooks, top) = (
                whole[GitAnswer.GitDirectory],
                whole[GitAnswer.CommonDirectory],
                whole[GitAnswer.Hooks],
                whole[GitAnswer.WorkTree]);

            // A tree's git directories are its own only where it is its repository's top: a directory inside another's work
            // tree - a leg's copy that is no repository of its own - is answered by that one, whose git it never writes.
            // Where the repository keeps its refs is git's to say, by the sealed configuration: a directory named reftable is
            // one the work could make in any. A git that knows no such question knows no reftable, and answers the question.
            if (comparer.Equals(Real(top), Real(tree)))
            {
                directories.Add((tree, gitDirectory, common, answer.OutputLines.ElementAtOrDefault(GitAnswer.All.Count) == "reftable"));
            }

            hooked[tree] = hooks;
            places.Add(new IsolatedPath(hooks, Directory: true));
            places.Add(new IsolatedPath(Path.Combine(common, "hooks"), Directory: true));
            places.Add(new IsolatedPath(Path.Combine(common, "config"), Directory: false));
            places.Add(new IsolatedPath(Path.Combine(common, "config.worktree"), Directory: false));
            places.Add(new IsolatedPath(Path.Combine(common, "info"), Directory: true));
            places.Add(new IsolatedPath(Path.Combine(common, "refs", "replace"), Directory: true));
            places.Add(new IsolatedPath(Path.Combine(common, "objects", "info"), Directory: true));
            places.Add(new IsolatedPath(Path.Combine(common, "modules"), Directory: true));
            configurations.Add(Path.Combine(common, "config.worktree"));

            // The repository's own is read by the tool itself, whatever git lists below: over a mirror git reads the one the
            // tool made of it, which names no file it includes.
            ownConfigurations.Add(Path.Combine(common, "config"));

            // The common directory's own commondir, which a main checkout's git directory, written whole, would otherwise let
            // a command make; and its worktrees/, so the work makes no worktree's git directory there and writes no other's.
            places.Add(new IsolatedPath(Path.Combine(common, CommonDirectoryFile), Directory: false));
            places.Add(new IsolatedPath(Path.Combine(common, "worktrees"), Directory: true));

            if (fileSystem.IsFileOrUnlooked(dotGit))
            {
                places.Add(new IsolatedPath(dotGit, Directory: false));
            }

            var worktrees = Path.Combine(common, "worktrees");

            if (fileSystem.IsDirectoryOrUnlooked(worktrees))
            {
                foreach (var linked in fileSystem.EnumerateDirectories(worktrees))
                {
                    places.Add(new IsolatedPath(Path.Combine(linked, "config.worktree"), Directory: false));
                    places.Add(new IsolatedPath(Path.Combine(linked, CommonDirectoryFile), Directory: false));
                    places.Add(new IsolatedPath(Path.Combine(linked, "gitdir"), Directory: false));
                    places.Add(new IsolatedPath(Path.Combine(linked, "modules"), Directory: true));
                }
            }

            // Every other linked worktree's .git file, which a ground writing the directory it stands in - a worktree a person
            // or another tool made inside the main checkout - would otherwise let a command point at a repository of its own.
            if (listed.Add(common))
            {
                GitWorktreeList? linkedTrees = null;

                // Over a git directory that work writes no git lists its worktrees: the tool reads their records itself, and holds
                // what they say with what git listed before the first launch, so what a record says can only add a place to hold.
                bool mirrored;

                try
                {
                    mirrored = pins?.Of(tree) is { GitMirrored: true };
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                {
                    // The record of what other launches write does not read: said by the git asked, or as this launch is recorded.
                    mirrored = false;
                }

                if (!mirrored)
                {
                    try
                    {
                        linkedTrees = await git.ListWorktreesAsync(tree, cancellationToken).ConfigureAwait(false);
                    }
                    catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                    {
                        return GitPlaces.Not(IsolationLack.Tree, $"git could not list the worktrees of '{tree}' ({ex.Message})");
                    }
                }

                // Each as git printed it, its place made whole by the one reading (GitClient): one no reader can tell is
                // refused, never trimmed into another place.
                if (linkedTrees?.Unplaced is [var untold, ..])
                {
                    return GitPlaces.Not(IsolationLack.Tree, untold.Untold(tree, "its .git file, which says where its git directory is, could not be held from the work"), untold.Remedy);
                }

                IEnumerable<string> linkedFiles = [.. (linkedTrees?.Placed ?? []).Where(worktree => !worktree.IsMain && !worktree.IsBare).Select(worktree => Path.Combine(worktree.Path, GitFile.Name))];

                if (mirrored)
                {
                    bool recorded;

                    try
                    {
                        var records = LinkedWorktrees.In(fileSystem, worktrees, windows);

                        if (records.Fault is { } fault)
                        {
                            return GitPlaces.Not(IsolationLack.Tree, fault, $"look at what is in '{worktrees}', and remove what git did not make");
                        }

                        var kept = pins!.LinkedOf(common);
                        recorded = kept.Count > 0
                            || (fileSystem.IsDirectoryOrUnlooked(worktrees) && fileSystem.EnumerateNames(worktrees).Any());
                        linkedFiles = [.. kept.Concat(await records.HeldBelowAsync(fileSystem, trees, cancellationToken).ConfigureAwait(false)).Distinct(comparer)];
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        return GitPlaces.Not(IsolationLack.Tree, $"the records of the linked worktrees of '{tree}' could not be read ({ex.Message.TrimEnd('.')})");
                    }

                    // Work that ran without the isolation may have written the records and what they name - told only where the
                    // repository records a worktree, or did before the work began: with none there is nothing whose word is taken -
                    // and only once the tool looked at them itself.
                    if (recorded && pins.OutsideProcesses is [_, ..] outside)
                    {
                        var distrust = $"work that ran without the isolation, of a command of the tool's that still runs, may have written the records of the linked worktrees of '{tree}', so what they say cannot be trusted";

                        // Beside isolated work that writes the git directory, no mode passes it: what a repository holds takes no isolation away.
                        if (!pins.MirroredForWorkOutsideAlone(tree))
                        {
                            return GitPlaces.Not(
                                IsolationLack.Tree, distrust,
                                $"end the command that works without the isolation, {(outside.Count == 1 ? "process" : "one of the processes")} {string.Join(", ", outside)}, or wait until it ends, and start this again");
                        }

                        // Where no isolated work writes it, no fault of the trees: what the mode lets run without the isolation goes on so.
                        untrusted ??= (distrust, $"end every command of the tool's that runs, and start this again, or {IsolationPlatform.PreferredRemedy}");
                    }
                }
                else
                {
                    pins?.KeepLinked(common, linkedFiles);
                }

                await KeepOthersAsync(tree, common, cancellationToken).ConfigureAwait(false);

                foreach (var file in linkedFiles)
                {
                    if (fileSystem.IsFileOrUnlooked(file))
                    {
                        places.Add(new IsolatedPath(file, Directory: false));
                    }
                }

                // Every configuration a git of a submodule or of a linked worktree reads, which no git asked here lists: what
                // each includes is the work's to write unless it is held too, and such a git - one recursing into a submodule,
                // one in another worktree - reads it.
                try
                {
                    configurations.AddRange(ConfigurationsBelow(common, Path.Combine(common, "modules")));
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    return GitPlaces.Not(IsolationLack.Tree, $"the git directories of the submodules and worktrees of '{tree}' could not be listed ({ex.Message.TrimEnd('.')})");
                }
            }

            var configuration = await git.RunAsync(tree, ["config", "--list", "--show-origin", "--includes", "-z"], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!configuration.Succeeded)
            {
                return GitPlaces.Not(IsolationLack.Tree, $"git could not say which configuration files it reads in '{tree}' ({configuration.FailureMessage})");
            }

            // git moves to the top of the work tree before it reads, so a file it names relatively is named from there: each
            // read as git printed it, never trimmed, and made whole by the one reading of a file - one no reader can tell is
            // refused, never trimmed into another place. Each is held once by the one set of what is read and the places' one
            // pass below, never by a scan of its own.
            foreach (var origin in ConfigurationOrigins(configuration.StandardOutput))
            {
                var spelled = OriginPlace(origin, top);

                if (!PlatformPaths.TryMadeWhole(spelled, windows, directory: false, out var file, out var why))
                {
                    return GitPlaces.Not(
                        IsolationLack.Tree,
                        PlatformPaths.Untold($"git answered '{origin}' for a configuration file it reads in '{tree}'", why, "what it says could not be held from the work"),
                        GitPlaceRemedy.Moving("that configuration file").For(spelled));
                }

                read.Add(file);
                places.Add(new IsolatedPath(file, Directory: false));
            }

            includes.AddRange(IncludeTargets(configuration.StandardOutput, top, host.HomeDirectory));
        }

        // A file an include names that git reads nothing from now - its condition does not hold, or it is empty - and every
        // configuration of a submodule's or a worktree's no git asked here read, are read by the tool itself for the files
        // they include in turn, each once: never by a git handed their names, which a git of a live launch's would refuse
        // where the work writes them, and never waiting on what is no regular file.
        read.ExceptWith(ownConfigurations);
        var waiting = new Queue<string>([.. includes, .. configurations, .. ownConfigurations]);
        var named = new HashSet<string>(includes, comparer);

        while (waiting.TryDequeue(out var target))
        {
            if (!read.Add(target))
            {
                continue;
            }

            var (more, unread) = IncludedBy(target);

            if (unread is not null)
            {
                return GitPlaces.Not(
                    IsolationLack.Tree,
                    $"'{target}', a configuration git reads or one it includes, is none the tool reads as git does ({unread}): what it includes could not be held from the work",
                    $"make '{target}' a regular file git reads, in UTF-8, or take out what names it");
            }

            foreach (var file in more)
            {
                if (named.Add(file))
                {
                    waiting.Enqueue(file);
                }
            }
        }

        return new GitPlaces([.. places.DistinctBy(place => place.Path, comparer)], directories, null) { Includes = [.. named], Hooks = hooked, Untrusted = untrusted };
    }

    /// <summary>What asks git for whole paths; one before 2.31 knows it for no option, and answers it back as its first line.</summary>
    private const string AbsoluteAsked = "--path-format=absolute";

    /// <summary>
    /// Whether the <see cref="CommonDirectoryFile"/> in a main checkout's <paramref name="gitDirectory"/> leads git nowhere
    /// but to that directory itself, by the one reading of it (<see cref="LeadsToItself(IFileSystem, string)"/>); one that
    /// could not be looked at or read leads nowhere it can be told, which the launch refuses.
    /// </summary>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place, which is named.</exception>
    private bool LeadsToItselfAsRead(string gitDirectory)
    {
        try
        {
            return LeadsToItself(fileSystem, gitDirectory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the <see cref="CommonDirectoryFile"/> in <paramref name="gitDirectory"/> leads git nowhere but to that
    /// directory itself - none there, or one naming it (<see cref="ItsOwnDirectory"/>), as the isolation makes it - read as
    /// git reads it: whole, however long, its line ends at its end taken off and a relative path against the directory,
    /// made whole by the one reading of a directory (<see cref="PlatformPaths.MadeWhole"/>), as git joining <c>objects</c>
    /// and <c>refs</c> to it reads it; never through a link, and not where it is a link, a directory, a pipe or a device, or
    /// names a place that reading makes none of - on Windows the git directory itself with a space at its end, whose
    /// objects git reads in the directory of that name - or a path that is the asker's to put right
    /// (<see cref="KnownCauses.TheAskersPath"/>: a link cycle, text no system takes as a path, a name it takes no file by), at
    /// which nothing is for any process. The one reading of it: a
    /// launch's isolation asks it of a main checkout's git directory (<see cref="GitPlacesAsync"/>), and a sync of a copy's
    /// (<see cref="Sync.LocalSyncTransport"/>, its door to git), each reading a look the machine could not make as its own.
    /// </summary>
    /// <param name="fileSystem">The file system the git directory is on.</param>
    /// <param name="gitDirectory">A git directory, whole.</param>
    /// <exception cref="UntoldPathException">
    /// Where it leads past a place the walk could not see past, which says nothing of where it leads: the place is named.
    /// </exception>
    /// <exception cref="IOException">What is there, or what it holds, could not be looked at or read: the machine's failure.</exception>
    /// <exception cref="UnauthorizedAccessException">The system refused the look or the read.</exception>
    internal static bool LeadsToItself(IFileSystem fileSystem, string gitDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = Path.Combine(gitDirectory, CommonDirectoryFile);

        switch (fileSystem.KindOf(file))
        {
            case PathKind.None:
                return true;
            case not PathKind.File:
                return false;
        }

        // git reads the whole file and takes the line ends at its end off: what is left, any length, is the path.
        string named;

        using (var stream = UnfollowedFiles.OpenRead(fileSystem, gitDirectory, file))
        using (var reader = new StreamReader(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false))
        {
            named = reader.ReadToEnd().TrimEnd('\r', '\n');
        }

        return Names(fileSystem, gitDirectory, named, gitDirectory);
    }

    /// <summary>
    /// Whether <paramref name="named"/>, as a file of <paramref name="gitDirectory"/> names a directory to git - whole, or from that directory - is <paramref name="directory"/>,
    /// by where both lead. A path no system takes, or that leads nowhere for any process, is not.
    /// </summary>
    /// <param name="fileSystem">The file system the git directory is on.</param>
    /// <param name="gitDirectory">The git directory, whole.</param>
    /// <param name="named">What its file names.</param>
    /// <param name="directory">The directory it is to be, whole.</param>
    /// <exception cref="UntoldPathException">Where it leads past a place the walk could not see past: the place is named.</exception>
    internal static bool Names(IFileSystem fileSystem, string gitDirectory, string named, string directory)
    {
        try
        {
            return named.Length > 0
                && PlatformPaths.MadeWhole(Path.Combine(gitDirectory, named), OperatingSystem.IsWindows(), directory: true) is { } whole
                && PathCase.Comparer.Equals(Real(fileSystem, whole), Real(fileSystem, directory));
        }
        catch (Exception ex) when (KnownCauses.TheAskersPath(ex))
        {
            // A path no system takes, one that leads nowhere for any process - a link cycle - or a name the system takes no
            // file by, as the one rule of the asker's path tells it: never the directory itself, and never the machine's
            // failure to look.
            return false;
        }
    }

    /// <summary>
    /// Every file an <c>include.path</c> or <c>includeIf.&lt;condition&gt;.path</c> of <c>git config --list --show-origin -z</c>
    /// names, whole, as git takes it whether its condition holds or not: <c>~/</c> in the user's home, a relative path
    /// against the directory of the file that names it - itself read as git printed it, against <paramref name="top"/> where
    /// git names it relatively, made whole by the one reading of a file. One under another user's home, under git's own
    /// install, or named relatively by no file is none of them; nor is one named relatively by a file no reader can tell,
    /// which the launch refuses (<see cref="GitPlacesAsync"/>).
    /// </summary>
    /// <param name="answered">What git answered.</param>
    /// <param name="top">
    /// The top of the work tree git was asked in, which it moves to before it reads anything: a directory below it is
    /// answered with the repository's own configuration named from there, as <c>.git/config</c>.
    /// </param>
    /// <param name="home">The user's home.</param>
    public static IReadOnlyList<string> IncludeTargets(string answered, string top, string home)
    {
        ArgumentNullException.ThrowIfNull(answered);

        var fields = answered.Split('\0');
        var targets = new List<string>();

        for (var at = 0; at + 1 < fields.Length; at += 2)
        {
            var (origin, entry) = (fields[at], fields[at + 1]);

            if (entry.IndexOf('\n') is var split and > 0
                && entry[..split] is var key
                && (key == "include.path" || (key.StartsWith("includeif.", StringComparison.Ordinal) && key.EndsWith(".path", StringComparison.Ordinal)))
                && entry[(split + 1)..] is { Length: > 0 } value)
            {
                var from = OriginFile(origin) is { } file
                    ? PlatformPaths.MadeWhole(OriginPlace(file, top), OperatingSystem.IsWindows(), directory: false)
                    : null;

                if (IncludeTarget(value, from, home) is { } target)
                {
                    targets.Add(target);
                }
            }
        }

        return [.. targets.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The file an include's <paramref name="value"/> names, whole, as git takes it: <c>~/</c> in the user's home, a whole
    /// path as it is, a relative one against the directory of <paramref name="from"/>, the file that names it. None for one
    /// under another user's home, under git's own install, or named relatively by no file.
    /// </summary>
    private static string? IncludeTarget(string value, string? from, string home) => value switch
    {
        "~" => home,
        _ when value.StartsWith("~/", StringComparison.Ordinal) => Path.GetFullPath(Path.Combine(home, value[2..])),
        _ when value.StartsWith('~') || value.StartsWith("%(prefix)/", StringComparison.Ordinal) => null,
        _ when Path.IsPathFullyQualified(value) => Path.GetFullPath(value),
        _ => from is not null && Path.GetDirectoryName(from) is { } directory ? Path.GetFullPath(Path.Combine(directory, value)) : null,
    };

    /// <summary>
    /// The files the configuration file <paramref name="file"/> names to include - <c>include.path</c>, and
    /// <c>includeIf.&lt;condition&gt;.path</c> whether its condition holds or not - each whole as git takes it
    /// (<see cref="IncludeTarget"/>): read by the tool itself as git reads it (<see cref="GitConfigText.Read"/>), reached
    /// by handles, a link followed as git follows one and what is no regular file never waited on
    /// (<see cref="HiddenPlaces.Reach"/>); none where nothing, or a directory, is there. Or why it cannot be read so - no
    /// regular file, none git reads, no UTF-8 and naming a file to include (<see cref="GitConfigText.ReadBytes"/>) - for
    /// then what it includes cannot be told.
    /// </summary>
    private (IReadOnlyList<string> Targets, string? Unread) IncludedBy(string file)
    {
        byte[] bytes;

        try
        {
            using var reach = new HiddenPlaces(fileSystem, windows, []).Reach(file, itself: false);

            if (reach.Kind is PathKind.None or PathKind.Directory)
            {
                return ([], null);
            }

            if (reach.Parent is not { } parent || reach.Name is not { } name)
            {
                return ([], "it leads to no file");
            }

            using var opened = parent.OpenRead(name);
            using var whole = new MemoryStream();
            opened.CopyTo(whole);
            bytes = whole.ToArray();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ([], ex.Message.TrimEnd('.'));
        }

        IReadOnlyList<GitConfigEntry> entries;

        try
        {
            entries = GitConfigText.ReadBytes(bytes);
        }
        catch (FormatException ex)
        {
            return ([], ex.Message);
        }

        return ([.. entries
            .Where(GitConfigText.Includes)
            .Select(entry => entry.Value is { Length: > 0 } value ? IncludeTarget(value, file, host.HomeDirectory) : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)], null);
    }

    /// <summary>
    /// Every configuration file a git of a submodule or of a linked worktree reads, of the git directories below
    /// <paramref name="modules"/> - a git directory's <c>modules/</c>, which holds its submodules' own git directories, one
    /// named with slashes below a directory for each part of its name - and of the linked worktrees of
    /// <paramref name="gitDirectory"/>, whose <c>modules/</c> that is: each linked worktree's <c>config.worktree</c> and
    /// what its own <c>modules/</c> holds; each submodule's <c>config</c> and <c>config.worktree</c>, and in turn its
    /// linked worktrees' and its own submodules', at any depth. A directory holding a <c>HEAD</c> is a git directory, of
    /// which nothing else is walked - its objects, refs and logs - and a link is never followed: each directory is walked
    /// once.
    /// </summary>
    /// <param name="gitDirectory">The git directory, whose linked worktrees' configurations are named too.</param>
    /// <param name="modules">Its <c>modules/</c>.</param>
    /// <exception cref="IOException">A directory could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list one.</exception>
    private List<string> ConfigurationsBelow(string gitDirectory, string modules)
    {
        var found = new List<string>();
        var waiting = new Stack<string>();

        Worktrees(gitDirectory);
        waiting.Push(modules);

        while (waiting.TryPop(out var directory))
        {
            if (fileSystem.KindOf(directory) is not PathKind.Directory)
            {
                continue;
            }

            foreach (var child in fileSystem.EnumerateDirectories(directory))
            {
                if (fileSystem.KindOf(child) is not PathKind.Directory)
                {
                    continue;
                }

                if (fileSystem.KindOf(Path.Combine(child, "HEAD")) is PathKind.None)
                {
                    // A part of a submodule's name with slashes in it.
                    waiting.Push(child);
                    continue;
                }

                found.Add(Path.Combine(child, "config"));
                found.Add(Path.Combine(child, "config.worktree"));
                Worktrees(child);
                waiting.Push(Path.Combine(child, "modules"));
            }
        }

        return found;

        // A git directory's linked worktrees: each one's config.worktree, and its own submodules' git directories.
        void Worktrees(string git)
        {
            var worktrees = Path.Combine(git, "worktrees");

            if (fileSystem.KindOf(worktrees) is not PathKind.Directory)
            {
                return;
            }

            foreach (var linked in fileSystem.EnumerateDirectories(worktrees))
            {
                if (fileSystem.KindOf(linked) is PathKind.Directory)
                {
                    found.Add(Path.Combine(linked, "config.worktree"));
                    waiting.Push(Path.Combine(linked, "modules"));
                }
            }
        }
    }

    /// <summary>
    /// Every file <c>git config --list --show-origin -z</c> names as a source, as git printed it, never trimmed: each entry's
    /// origin before its key, <c>file:</c> and the path, each once - relative to the top of the work tree where git names
    /// it so, and read from there (<see cref="OriginPlace"/>).
    /// </summary>
    /// <param name="answered">What git answered.</param>
    public static IReadOnlyList<string> ConfigurationOrigins(string answered)
    {
        ArgumentNullException.ThrowIfNull(answered);

        var fields = answered.Split('\0');

        return [.. fields
            .Where((_, at) => at % 2 == 0)
            .Select(OriginFile)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>What git prints before a configuration file's path where it names one as an entry's origin.</summary>
    private const string FileOrigin = "file:";

    /// <summary>
    /// The file an entry's <paramref name="origin"/> names, as git printed it after <c>file:</c>; none for an origin that
    /// is no file - the command line, a blob, standard input - or names no path. The one reading of an origin, for every
    /// reader of <c>git config --show-origin</c>'s answer.
    /// </summary>
    /// <param name="origin">An entry's origin, as git printed it.</param>
    private static string? OriginFile(string origin)
        => origin.StartsWith(FileOrigin, StringComparison.Ordinal) && origin.Length > FileOrigin.Length ? origin[FileOrigin.Length..] : null;

    /// <summary>
    /// The place a configuration file git names as a source is read at, before it is made whole: <paramref name="origin"/>
    /// as git printed it, against <paramref name="top"/> where git names it relatively.
    /// </summary>
    /// <param name="origin">The file as git printed it, after <c>file:</c>.</param>
    /// <param name="top">
    /// The top of the work tree git was asked in, which it moves to before it reads anything: a directory below it is
    /// answered with the repository's own configuration named from there, as <c>.git/config</c>.
    /// </param>
    private static string OriginPlace(string origin, string top) => Path.Combine(top, origin);

    /// <summary>The account's own directory of locks, where this build is on trial and keeps its own (<see cref="UserState.Trial"/>): a lock of the installed tool's is no more its work's to hold.</summary>
    private IEnumerable<string> OthersLocks()
        => UserState.Trial is not null && UserState.AccountsOwn(host) is { } account && GitWorkRecords.LocksIn(account) is var locks && fileSystem.DirectoryExists(locks) ? [locks] : [];

    /// <summary>
    /// The profile of <paramref name="ground"/> as this machine's mechanism holds it - an execution's, and a Claude Code
    /// launch's whole process's where the mechanism holds one (<see cref="ClaudeCodeOf"/>) - or why it cannot be held:
    /// <paramref name="written"/> written, its write scope's <paramref name="caches"/> among them.
    /// </summary>
    private BuiltProfile Built(IsolationGround ground, GitPlaces gitPlaces, IReadOnlyList<string> written, string caches, string? temp, IIsolationMechanism mechanism, string locks, string mode)
    {
        var comparer = PathCase.Comparer;
        var open = new IsolationProfile([], [.. written.Select(root => new IsolatedWrite(root, Directory: true, Writable: true))]) { Temp = temp is null ? null : Real(temp) };

        // A git directory the work writes whole - a main checkout's, an agent repository's own - that keeps its refs in a
        // reftable holds no commondir of its own, whatever the file holds: git reads one there and splits the repository's
        // refs over two stores, and every commit git makes on a branch fails ('fatal: cannot lock references'). Where the
        // file is there the ground is refused, for the work's own commits inside would fail whatever it holds; where it is
        // not, it is never made, the path held against every command's making one - which only a mechanism that holds a
        // path that is not there can do, and where none can, the ground is refused with the remedy.
        var heldAbsent = new HashSet<string>(comparer);

        foreach (var directory in gitPlaces.Directories)
        {
            if (!directory.Reftable
                || !comparer.Equals(Real(directory.GitDirectory), Real(directory.CommonDirectory))
                || !open.Writable(Real(directory.GitDirectory)))
            {
                continue;
            }

            var pointer = Path.Combine(directory.GitDirectory, CommonDirectoryFile);

            if (fileSystem.IsFileOrRaise(pointer))
            {
                return (IsolationProfile.Nothing, IsolationProfile.Nothing, (
                    IsolationLack.Tree,
                    $"'{pointer}' is there, and the repository keeps its refs in a reftable, where any commondir file in a git directory the work writes breaks every commit git makes on a branch, whatever it holds - something made it",
                    $"remove '{pointer}', which nothing makes in a repository that keeps its refs in a reftable"));
            }

            if (!mechanism.HoldsAnAbsentFile)
            {
                return (IsolationProfile.Nothing, IsolationProfile.Nothing, (
                    IsolationLack.Machine,
                    $"'{pointer}' cannot be held, for the repository keeps its refs in a reftable, where no commondir file may stand in a git directory the work writes, and {mechanism.Name} holds no path that is not there - whatever it mounted over one would put a file of its own there",
                    "put the repository's refs in the files format (git refs migrate --ref-format=files), where a main checkout's commondir naming itself breaks nothing"));
            }

            heldAbsent.Add(pointer);
        }

        // A place the user keeps credentials in that holds a tree or a place written would hide it with them.
        foreach (var credential in ground.Hidden.CredentialPlaces)
        {
            var real = RealOrRound(credential.Path);

            if (ground.Trees.Select(Real).Concat(written).Concat(open.Temp is { } own ? [own] : []).FirstOrDefault(root => IsolationProfile.Covers(real, root)) is { } held)
            {
                return (IsolationProfile.Nothing, IsolationProfile.Nothing, (
                    IsolationLack.Machine,
                    $"'{credential.Path}' is hidden as {credential.As ?? "a place the user keeps credentials in"}, and holds '{held}', which the isolated work needs, so hiding it would hide that too",
                    "keep the trees and the isolation's own directory outside it - a place agentPolicy.hiddenPlaces adds may be taken out of it"
                        + (credential.As is null ? string.Empty : $", or have that checkout sign in from another directory, start it there once, and take the login ({string.Join(", ", KeptLogins.Files)}) out of this one")));
            }
        }

        // Each tree's mirror's place in its git directory too, on every system, made first where it is not there: a mirror the
        // work could write would have git open what the work put there. And the directory every place's lock is kept in
        // (MirrorLock), the account's, whatever trees this launch works over: a lock a work could open it could hold for ever,
        // and every git of the tool's over that place - another launch's tree's, another process's, among them - would wait on it.
        IReadOnlyList<string> mirrorPlaces = [.. gitPlaces.Directories.Select(directory => Path.Combine(directory.GitDirectory, GitMirrors.PlaceName)), locks, .. OthersLocks()];

        foreach (var place in mirrorPlaces)
        {
            fileSystem.CreateDirectory(place);
        }

        var hidden = IsolationHidden.Places(ground.SlotDirectories, ground.Hidden)
            .Select(place => (place: place.Path, directory: place.Directory))
            .Concat(mirrorPlaces.Select(place => (place, directory: true)))
            .ToList();

        // A file git's configuration includes is held as it stands; one not there, where a command could make it, cannot be.
        var included = new List<IsolatedPath>();

        foreach (var target in gitPlaces.Includes)
        {
            if (fileSystem.FileExists(target) || fileSystem.DirectoryExists(target))
            {
                included.Add(new IsolatedPath(target, Directory: fileSystem.DirectoryExists(target)));
            }
            else if (Path.GetDirectoryName(target) is { Length: > 0 } holder && open.Writable(Real(holder)))
            {
                return (IsolationProfile.Nothing, IsolationProfile.Nothing, (
                    IsolationLack.Tree,
                    $"git's configuration includes '{target}', which is not there, inside a place the agent writes: a command could make it, and every git started outside would read it",
                    $"make '{target}' - an empty file includes nothing - or take its include out of git's configuration"));
            }
        }

        var sealedPlaces = gitPlaces.Places
            .Concat(included)
            .Concat(ground.Trees.Select(tree => new IsolatedPath(Path.Combine(tree, HarnessLayout.DirectoryName), Directory: true)))
            .Concat(ground.StateDirectories.Select(State))
            .Concat(ground.WritesGit ? [] : gitPlaces.Directories.SelectMany(directory => new[] { directory.GitDirectory, directory.CommonDirectory }).Select(directory => new IsolatedPath(directory, Directory: true)))
            .Concat(ground.LaunchDirectory is { } launch ? [new IsolatedPath(launch, Directory: true)] : [])
            .ToList();

        // A place outside every written place is read-only already, and one beneath another guarded place is held by it.
        var keptHidden = new List<IsolatedPath>();

        // A place hidden is kept in each spelling a list of places to guard keeps apart; every other in one.
        var hiddenOnce = PathCase.Guarded(host.Current);

        // One a link leads from to where nothing is, under a mechanism whose rule finds nothing there to lie on: it starts
        // nothing. What comes to be there while the work runs is hidden where it can be, and else said. Links that lead round
        // are one too, under any: nothing is read through them until one is put right, and then where that leads.
        var gone = new List<(string Place, string Real, bool Round)>();

        // Every one by its own name: where each leads is walked for every command line.
        var watched = hidden.Select(entry => new IsolatedPath(Path.TrimEndingDirectorySeparator(entry.place), entry.directory)).ToList();

        // One not there that no command could make, which has no rule until something is there.
        var absent = new List<IsolatedPath>();

        foreach (var (place, directory) in hidden.DistinctBy(entry => entry.place, hiddenOnce))
        {
            if (Round(place) is { } round)
            {
                gone.Add((place, round, Round: true));
                continue;
            }

            if (!mechanism.HoldsAnAbsentFile && LedToNothing(place) is { } nothing)
            {
                gone.Add((place, nothing, Round: false));
                continue;
            }

            if (Kept(place, directory, open, stateFile: false, absent: false) is { } kept)
            {
                keptHidden.Add(kept);
            }
            else
            {
                absent.Add(new IsolatedPath(Real(place), directory));
            }
        }

        var keptSealed = new List<IsolatedPath>();

        foreach (var place in sealedPlaces.DistinctBy(place => place.Path, comparer).OrderBy(place => IsolationProfile.Depth(place.Path)))
        {
            var real = Real(place.Path);

            // Written by nobody already: outside every written place, or beneath a guarded directory with no written place between.
            if (!open.Writable(real) || keptSealed.Concat(keptHidden).Any(guarded => Holds(guarded, real, written)))
            {
                continue;
            }

            if (Kept(place.Path, place.Directory, open, stateFile: IsStateFile(place.Path), absent: heldAbsent.Contains(place.Path)) is { } kept)
            {
                keptSealed.Add(kept);
            }
        }

        foreach (var guarded in sealedPlaces.Select(place => place.Path).Concat(hidden.Select(entry => entry.place)))
        {
            if (LinkOnTheWay(guarded, open) is { } link)
            {
                return (IsolationProfile.Nothing, IsolationProfile.Nothing, (
                    IsolationLack.Tree,
                    $"'{link}' is a link inside a place the agent writes, on the way to '{guarded}', and leads to '{Real(link)}': a command could replace it with one leading elsewhere",
                    $"take the link '{link}' away, putting what it leads to in its place, or move it out of what the step writes"
                        + (Path.GetFileName(link) == "hooks" && Path.GetFileName(Path.GetDirectoryName(link)) == ".git" ? $"; git config core.hooksPath '{Real(link)}' runs the same hooks with no link" : string.Empty)));
            }
        }

        // A hidden place on the Windows machine's files, in a WSL distribution, is held by each mount that opens it made anew
        // without it. One a link of this user's leads to - ~/.aws, as Docker Desktop makes it - is held by that alone, for a rule
        // at it holds one name of many: under required, and only where every path to it is held; under preferred the work runs there
        // as it did before, with no isolation and saying so. One whose own rule holds it keeps that rule where its mount cannot be
        // made anew. The Windows machine's user's own are hidden by the same means and under either mode, whether or not a link
        // leads to one; each that cannot be is said, and no home that worked is refused, or loses its isolation, for it.
        var table = mechanism.HoldsEveryCase ? null : WindowsDriveMounts.Table(fileSystem);
        var there = table is null ? [] : keptHidden.Where(place => table.OnWindows(place.Path) is not null).ToList();
        var folding = there.Where(FoldsCase).ToList();
        var namedThere = folding.Count == 0 ? [] : hidden.Where(entry => table!.OnWindows(entry.place) is not null).Select(entry => RealOrRound(entry.place)).ToHashSet(comparer);
        var linked = mode != AgentIsolationMode.Preferred && table is { Untold: null } && !folding.Any(place => namedThere.Contains(place.Path)) ? folding : [];

        if (!mechanism.HoldsEveryCase && keptSealed.Concat(keptHidden.Except(linked)).FirstOrDefault(FoldsCase) is { } folded)
        {
            return Folded(folded.Path);
        }

        BuiltProfile Folded(string path)
        {
            var link = hidden.Select(entry => entry.place).FirstOrDefault(place => !comparer.Equals(place, path) && comparer.Equals(RealOrRound(place), path));

            return (IsolationProfile.Nothing, IsolationProfile.Nothing, (
                IsolationLack.Machine,
                $"{(link is null ? $"'{path}'" : $"'{link}' leads to '{path}', which")} stands on a file system that ignores letter case, where {mechanism.Name}'s rules hold the one spelling they are made at",
                "keep the trees and every guarded place on a file system that tells letter case apart - WSL's own, not a Windows drive under /mnt"));
        }

        var ownThere = there.Select(place => place.Path).ToHashSet(StringComparer.Ordinal);
        var (users, readable, looked) = WindowsUsers(ground.Hidden.WindowsUser, table);
        IReadOnlyList<string> stands =
        [
            .. ground.Trees,
            .. written,
            .. open.Temp is { } childs ? [childs] : Array.Empty<string>(),
            .. ground.LaunchDirectory is { } launching ? [launching, .. ground.Hidden.ClaudeCodeDirectories, .. hidden.Select(entry => entry.place).Where(IsolationHidden.IsClaudeFile)] : Array.Empty<string>(),
        ];

        // What every git of the launch reads as set on its own command line, after the person's own: a count git would refuse
        // leaves the launch with no isolation, as no git of it would run.
        var (gitVariables, gitRefused) = ground.LaunchDirectory is null ? (Array.Empty<KeyValuePair<string, string>>(), (string?)null) : GitVariablesOver(_hidden.Variables);

        if (gitRefused is not null)
        {
            return (IsolationProfile.Nothing, IsolationProfile.Nothing, (IsolationLack.Machine, gitRefused, $"set {GitCount} and the pairs it counts as git reads them, or unset it, before the tool starts"));
        }

        // The profile but for what is hidden on the Windows machine's files, whose names have what it leaves of a command line.
        var socket = ground.AgentSocket is { } agent ? Real(agent) : null;
        var bare = new IsolationProfile([.. keptHidden.Except(there)], IsolationProfiles.Ordered(keptSealed, written, comparer))
        {
            Reads = [.. ground.Trees.Concat(ground.ReadRoots).Select(Real).Distinct(comparer)],
            Temp = open.Temp,
            Environment = [.. TempVariable(open.Temp), .. IsolationCaches.Environment(Real(caches)), .. DotnetFirstRun.Settings, .. mechanism.Settings, .. gitVariables, .. IsolationCaches.Installed(host.HomeDirectory, host.Current, _hidden.Variables, fileSystem.DirectoryExists), .. AgentSocketVariable(socket)],
            Sockets = socket is null ? [] : [socket],
        };
        string? OnWindows(WindowsMountTable mounts, string path) => TreeMachines.PlaceOnWindows(fileSystem, mounts, path, () => ground.Hidden.WindowsUser.Told ?? new WindowsHostTold(null, null, null));

        // What a program reads by itself inside a hidden directory of the user's credentials - ssh's known_hosts and config -
        // is read again there, at the hidden directory's real spelling, whatever the file itself leads to.
        IReadOnlyList<string> ReopenedIn(IEnumerable<string> directories)
        {
            var hiddenDirectories = directories.ToHashSet(comparer);

            return
            [
                .. ground.Hidden.CredentialPlaces
                    .Concat(users.Count == 0 ? [] : ground.Hidden.WindowsUser.Places.Where(place => place.Readable.Count > 0))
                    .Select(credential => (credential, real: RealOrRound(credential.Path)))
                    .Where(pair => hiddenDirectories.Contains(pair.real))
                    .SelectMany(pair => pair.credential.Readable.Select(file => Path.Combine(pair.real, Path.GetRelativePath(pair.credential.Path, file))))
                    .Distinct(comparer),
            ];
        }

        // Every argument but the names' own, on the longer of an execution's line and Claude Code's process's.
        int Beside() => new[] { bare, ClaudeCodeOf(bare, ground, hidden, comparer) }.OfType<IsolationProfile>().Max(one => mechanism.Command(one, "program", []).Arguments.Count)
            + (3 * ReopenedIn(keptHidden.Select(place => place.Path).Concat(users)).Count);

        var goneThere = table is null ? [] : gone.Where(place => table.OnWindows(place.Real) is not null).ToList();
        // One of this user's that is not there yet is held for what comes to be there, as one a link leads to is.
        var absentThere = table is null ? [] : absent.Select(place => place.Path).Where(place => table.OnWindows(place) is not null).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> places = [.. ownThere, .. goneThere.Select(place => place.Real), .. absentThere, .. users];
        var made = table is null || places.Count == 0 ? new HollowedMounts([], [], []) : Made(table, places, late: null, looked);

        HollowedMounts Made(WindowsMountTable mounts, IReadOnlyList<string> hides, string? late, IReadOnlyDictionary<string, PathKind?>? looked, WindowsListings? listings = null, HollowedOnce? once = null)
            => HollowedMounts.Of(
                fileSystem,
                listings ?? _listings,
                mounts,
                hides,
                path => OnWindows(mounts, path),
                [.. stands.Select(Real)],
                [.. written.Select(Real), .. open.Temp is { } temporary ? [temporary] : Array.Empty<string>()],
                point => mechanism.Replaced is { } replaced
                    && IsolationProfile.Covers(replaced, point)
                    && !ground.Trees.Concat(ground.ReadRoots).Concat(written).Select(Real).Any(root => IsolationProfile.Covers(root, point) || IsolationProfile.Covers(point, root)),
                new HollowedBounds(
                    mechanism.Name,
                    mechanism.MostArguments is { } most ? most - Beside() : null,
                    place => ownThere.Contains(place) || absentThere.Contains(place),
                    Idle),
                late,
                looked,
                once);

        // The Windows machine's temporary directory, which its programs keep nothing in and WSL's own never lead to, where nothing
        // the work was given is in it: a directory a program is found in, or a root it reads.
        bool Idle(string directory)
        {
            if (!TemporaryNames.Any(name => directory.EndsWith(name, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            var given = (_hidden.Variables(ProcessRunner.PathVariable) ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries).Where(entry => entry[0] == '/').Concat(bare.Reads);

            // As spelt, and where it leads: a directory of PATH may be a link into it.
            return !given.SelectMany(place => new[] { place, LedTo(place) }).Any(place => $"{place.TrimEnd('/')}/".StartsWith(directory + "/", StringComparison.OrdinalIgnoreCase))
                && !bare.Reads.Any(root => $"{directory}/".StartsWith(root.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
        }

        if (made.Openings.FirstOrDefault(opening => (opening.Why ?? opening.Covered) is not null && linked.Any(place => place.Path == opening.Place)) is { } unheld)
        {
            return Folded(unheld.Place);
        }

        IReadOnlySet<string> ownPlaces = keptHidden.Concat(watched).Select(place => place.Path).ToHashSet(StringComparer.Ordinal);

        keptHidden =
        [
            .. keptHidden
                .Concat(made.Openings.Where(opening => opening is { Why: null, Ruled: true }).Select(opening => new IsolatedPath(opening.Path, fileSystem.DirectoryExists(opening.Path))))
                .DistinctBy(place => place.Path, hiddenOnce),
        ];

        readable =
        [
            .. gone.Where(place => place.Round).Select(place => ReadOncePutRight(place.Place, place.Real)),
            .. gone.Except(goneThere).Where(place => !place.Round).Select(place => $"nothing is at '{place.Real}', where '{place.Place}' leads, and the agents' work can read what comes to be there while a command of it runs: {mechanism.Name} holds no path that is not there"),
            .. ReadOf(made),
            .. made.Untold.Select(ReadByAnotherWay),
            .. readable,
        ];

        // The Windows machine's user's by their own names, each path that opens one that is not there, and each that opens a place
        // and has no rule, beside this user's own.
        const string Late = "it came to be there once the work had begun";
        IReadOnlyList<string> usersNames = table is null ? [] : [.. ground.Hidden.WindowsUser.Places.Select(place => Path.TrimEndingDirectorySeparator(place.Path)).Distinct(StringComparer.Ordinal)];
        IReadOnlyList<string> usersAbsent = [.. usersNames.Except(users, StringComparer.Ordinal)];
        watched.AddRange(usersNames.Select(place => new IsolatedPath(place, Directory: true)));
        watched.AddRange((usersAbsent.Count == 0 ? [] : Made(table!, usersAbsent, Late, looked).Openings)
            .Concat(made.Openings.Where(opening => !opening.Ruled))
            .Select(opening => new IsolatedPath(opening.Path, Directory: true)));

        IReadOnlySet<string> found = keptHidden.Select(place => place.Path).ToHashSet(StringComparer.Ordinal);
        var standing = new HiddenStanding(
            fileSystem,
            mechanism,
            found,
            ownPlaces,
            made.Openings,
            [.. ground.Trees.Concat(written).Select(Real), .. open.Temp is { } needed ? [needed] : Array.Empty<string>()],
            Windows,
            [.. ground.Hidden.CredentialPlaces, .. table is null ? [] : ground.Hidden.WindowsUser.Places],
            FoldsCase);

        // Which mounts there are is one read, asked for each command line: one made since opens what is hidden by a path of its own.
        WindowsNow Windows()
        {
            if (table is null)
            {
                return WindowsNow.None;
            }

            var mounts = WindowsDriveMounts.Table(fileSystem) ?? table;
            var (listed, once) = (_listings.ForOneCommand(), new HollowedOnce());

            return new WindowsNow(mounts.Mounts.SequenceEqual(table.Mounts) && mounts.Untold == table.Untold, path => mounts.OnWindows(path) is null ? null : Made(mounts, [path], Late, looked: null, listed, once));
        }

        var profile = bare with
        {
            Hidden = [.. keptHidden.DistinctBy(place => place.Path, hiddenOnce)],
            Reopened = ReopenedIn(keptHidden.Where(place => place.Directory).Select(place => place.Path)),
            Hollowed = made.Mounts,
            Shorter = Shorter(made),
            Watched = [.. watched.Where(place => !found.Contains(place.Path)).DistinctBy(place => place.Path, StringComparer.Ordinal)],
            Standing = () =>
            {
                var look = standing.OnACommand();

                return place =>
                {
                    // Asked while the work's own view of the machine is held, to which no hidden place is there: looked at outside it.
                    using var whole = PhaseIsolation.Leave();

                    return look(place);
                };
            },
            Own = ownPlaces,
            Required = mode != AgentIsolationMode.Preferred,
        };

        var claudeCode = ClaudeCodeOf(profile, ground, hidden, comparer);

        // Counted once more here, before anything starts, by the one owner of the count, which asks again with each program's own
        // arguments. Where what must be given up alone holds a place, refused as a place it cannot hold.
        if (made.Mounts.Count > 0)
        {
            var fitting = new ProcessIsolation(mechanism, profile).Fitting("program", [], claudeCode is null ? [profile] : [profile, claudeCode]);

            if (!fitting.Fits && linked.Count > 0)
            {
                return Folded(linked[0].Path);
            }

            profile = fitting.Profiles[0];
            claudeCode = claudeCode is null ? null : fitting.Profiles[1];
            readable = [.. fitting.Said, .. readable];
        }

        // Every hidden place is held, or said: one that must be and is not is refused as any place that cannot be held.
        foreach (var (place, said) in new[] { profile, claudeCode }.OfType<IsolationProfile>().SelectMany(one => new ProcessIsolation(mechanism, one).Unruled()).Distinct())
        {
            if (profile.Required && profile.Own.Contains(place))
            {
                return (IsolationProfile.Nothing, IsolationProfile.Nothing, (IsolationLack.Machine, said, $"this is a fault of this tool's: report it, or set agentPolicy.isolation to {AgentIsolationMode.Preferred} to run without"));
            }

            readable = [said, .. readable];
        }

        // What a line of so many arguments fewer holds of what is made anew, nothing listed again; none where a place of this
        // user's under a rule that must hold it under every spelling would be held by one.
        Func<int, HollowedShorter?>? Shorter(HollowedMounts from) => from.Within is not { } within ? null : over =>
        {
            using var whole = PhaseIsolation.Leave();
            var less = within(from.Taken - over);

            return less.Openings.Any(opening => (opening.Why ?? opening.Covered) is not null && linked.Any(place => place.Path == opening.Place))
                ? null
                : new HollowedShorter(less.Mounts, [.. ReadOf(less).Except(ReadOf(from), StringComparer.Ordinal)], Shorter(less));
        };

        // What is said of the paths that open a place and are not held under every spelling: the Windows machine's user's of one
        // reason in one line, and each where nothing is yet in its own. One that leads round is said by itself.
        IReadOnlyList<string> ReadOf(HollowedMounts of)
        {
            var said = of.Openings.Where(opening => (opening.Why ?? opening.Covered) is not null && !gone.Any(place => place.Round && place.Real == opening.Path)).ToList();
            var theirs = said.Where(opening => !ownThere.Contains(opening.Place) && !OnceThere(opening)).ToList();

            return
            [
                .. theirs.Where(opening => opening.Why is not null).GroupBy(opening => opening.Why).Select(reached => ReadOfUsers(reached.Select(opening => opening.Path), reached.Key!)),
                .. said.Where(opening => OnceThere(opening) && opening.Why is not null).Select(opening => ReadOnceThere(opening.Path, opening.Why!)),
                .. said.Where(opening => ownThere.Contains(opening.Place)).Select(opening => ReadToo(opening, opening.Why ?? opening.Covered!)),
                .. theirs.Where(opening => opening.Why is null).GroupBy(opening => opening.Covered).Select(covered => ReadOfUsers(covered.Select(opening => opening.Path), covered.Key!, " by another spelling of a name on its way")),
            ];
        }

        bool OnceThere(HollowedOpening opening) => opening.Absent || gone.Any(place => place.Real == opening.Path);

        string ReadOnceThere(string path, string why)
            => $"nothing is at '{path}', where {(gone.Where(place => place.Real == path).Select(place => $"'{place.Place}' leads").FirstOrDefault() ?? "a hidden place is reached")}, and the agents' work can read what comes to be there while it runs: {why}";

        return new BuiltProfile(profile, claudeCode, null)
        {
            HiddenOnADrive =
            [
                .. linked.Count == 0 ? [] : hidden.DistinctBy(entry => entry.place, comparer).Select(entry => (entry.place, real: RealOrRound(entry.place))).Where(entry => linked.Any(place => place.Path == entry.real)).Select(entry =>
                    $"'{entry.place}' leads to '{entry.real}', on a Windows drive, which finds a name in any case: the agents' work reads the drive without it, under no name of it"),
                .. made.Slow.Where(slow => profile.Hollowed.Any(mount => IsolationProfile.Covers(mount.Point, slow.Directory))).Select(slow =>
                    $"'{slow.Directory}' holds {slow.Names} names, and {mechanism.Name} lays each by itself to keep '{slow.Place}' hidden, so each start takes longer: with no hidden place in it, or fewer names, a start is quick"),
                .. made.Closed.Select(directory => $"'{directory}' is not there to the agents' work: a hidden place is in it, and it could not be looked at as the work started, so what is in it could not be told apart"),
                .. made.Emptied.Select(directory => $"'{directory}' is empty to the agents' work, for a hidden place is in it: it is a temporary directory of the Windows machine's, where a program of this distribution keeps nothing - its own is /tmp"),
                .. readable,
            ],
            Readable = readable,
        };
    }

    /// <summary>What is said where nothing tells whether a mount opens a hidden place.</summary>
    /// <param name="why">The mount, and why.</param>
    internal static string ReadByAnotherWay(string why) => $"the agents' work may read what is hidden on the Windows machine's drives by another way: {why}";

    /// <summary>What is said of a hidden place whose links lead round (<see cref="Round"/>).</summary>
    /// <param name="place">The place.</param>
    /// <param name="link">The link they lead back to.</param>
    internal static string ReadOncePutRight(string place, string link)
        => $"the links at '{place}' lead back to '{link}', so nothing is read through them, and the agents' work can read what comes to be there while it runs: where a link put right will lead cannot be told";

    /// <summary>Where <paramref name="path"/> leads, or itself where that cannot be told.</summary>
    private string LedTo(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(PathContainment.PlaceOrSpelling(fileSystem, path).Text);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return path;
        }
    }

    /// <summary>What is said of the paths the work reads what the Windows machine's user keeps credentials in at, and why.</summary>
    private static string ReadOfUsers(IEnumerable<string> paths, string why, string how = "")
        => $"the agents' work can read what the Windows machine's user keeps credentials in at {string.Join(", ", paths.Select(path => $"'{path}'"))}{how}: {why}";

    /// <summary>How the path of a temporary directory of the Windows machine's ends: its user's, and its own.</summary>
    private static readonly string[] TemporaryNames = ["/AppData/Local/Temp", "/Windows/Temp"];

    /// <summary>What is said of how the work reads a hidden place of this user's, and why: at another mount's path, or, its own rule holding one spelling alone, by another of a name on its way.</summary>
    internal static string ReadToo(HollowedOpening opening, string why)
        => $"the agents' work can read what is hidden at '{opening.Place}' {(opening.Path == opening.Place ? "by another spelling of a name on its way" : $"at '{opening.Path}' too{(opening.Covered is null ? string.Empty : ", by another spelling of a name on its way")}")}: {why}";

    /// <summary>A ground's profile as it is built (<see cref="Built"/>), or why it cannot be held.</summary>
    /// <param name="Profile">The profile.</param>
    /// <param name="ClaudeCode">A Claude Code launch's whole process's; null for an execution.</param>
    /// <param name="Unheld">Why it cannot be held, with the remedy; null where it is.</param>
    private readonly record struct BuiltProfile(IsolationProfile Profile, IsolationProfile? ClaudeCode, (IsolationLack Lack, string Why, string Remedy)? Unheld)
    {
        /// <summary>What is said of each place hidden on a drive of the Windows machine (<see cref="ExecutionIsolation.HiddenOnADrive"/>).</summary>
        public IReadOnlyList<string> HiddenOnADrive { get; init; } = [];

        /// <summary>What of them can be read all the same (<see cref="IsolationDecision.Readable"/>).</summary>
        public IReadOnlyList<string> Readable { get; init; } = [];

        public static implicit operator BuiltProfile((IsolationProfile Profile, IsolationProfile? ClaudeCode, (IsolationLack Lack, string Why, string Remedy)? Unheld) built)
            => new(built.Profile, built.ClaudeCode, built.Unheld);
    }

    /// <summary>
    /// The places of the Windows machine's user that are there (<see cref="WindowsUserPlaces"/>), each at its own name, whatever
    /// is there, and where it leads, where that is on that machine's files too; and what is said of those that cannot be told.
    /// </summary>
    /// <param name="user">The places, by each path that reaches one.</param>
    /// <param name="table">What is mounted here; null where it is not read.</param>
    private (IReadOnlyList<string> There, IReadOnlyList<string> Said, IReadOnlyDictionary<string, PathKind?> Looked) WindowsUsers(WindowsUserGround user, WindowsMountTable? table)
    {
        var there = new List<string>();
        var said = new List<string>();
        var looked = new Dictionary<string, PathKind?>(StringComparer.Ordinal);

        foreach (var path in user.Places.Select(place => Path.TrimEndingDirectorySeparator(place.Path)))
        {
            looked.TryAdd(path, fileSystem.KindAtNameOrUnlooked(path));
        }

        var standing = looked.Where(place => place.Value != PathKind.None).Select(place => (Path: place.Key, Kind: place.Value)).ToList();
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (place, kind) in standing)
        {
            try
            {
                if (kind == PathKind.Link && Round(place) is { } round)
                {
                    said.Add(ReadOncePutRight(place, round));
                }

                // Most stand in one directory, whose way is walked once; and one that is no link is where its name is.
                var above = Path.GetDirectoryName(place)!;
                var parent = parents.TryGetValue(above, out var walked) ? walked : parents[above] = Real(above);
                var named = $"{parent}/{Path.GetFileName(place)}";

                there.AddRange(new[] { named, kind is PathKind.File or PathKind.Directory ? named : RealOrRound(place) }.Where(led => table?.OnWindows(led) is not null));
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                said.Add($"the agents' work can read what the Windows machine's user keeps credentials in at '{place}': where it leads could not be told: {ex.Message.TrimEnd('.')}");
            }
        }

        if (user.Untold is { } untold)
        {
            said.Add(standing.Count == 0
                ? $"the agents' work may read what the Windows machine's user keeps credentials in, wherever a mount here reaches it: {untold}"
                : $"the agents' work may read more of what the Windows machine's user keeps credentials in than what is hidden from it: {untold}");
        }

        return ([.. there.Distinct(StringComparer.Ordinal)], said, looked);
    }

    /// <summary>
    /// The one profile a Claude Code launch's whole process is started with, on every mechanism - bubblewrap's layer,
    /// macOS's sandbox, MXC's container: the launch's <paramref name="profile"/> with Claude Code's own places written -
    /// its directories and <c>~/.claude.json</c>, without which it does not start; nothing of the agent's runs inside, so
    /// nothing there plants what Claude Code runs later - and a temporary directory of its own, in the run's temp for a
    /// step's of a run and in the launch's own records else (<see cref="ClaudeCodeTempDirectory"/>), named to it by
    /// <c>TMPDIR</c> and <c>CLAUDE_CODE_TMPDIR</c>, so its temp is put away with its records; every other place as the
    /// launch's profile holds it: the slots hidden, the machine read-only, git's code-running files and the tool's state
    /// sealed, the files a program reads by itself inside a hidden directory of the user's credentials still read. Null for
    /// an execution, which has no launch.
    /// </summary>
    private IsolationProfile? ClaudeCodeOf(IsolationProfile profile, IsolationGround ground, IReadOnlyList<(string place, bool directory)> hidden, IEqualityComparer<string> comparer)
    {
        if (ground.LaunchDirectory is null)
        {
            return null;
        }

        var own = hidden.Where(entry => ground.Hidden.ClaudeCodeDirectories.Contains(entry.place, comparer) || IsolationHidden.IsClaudeFile(entry.place)).ToList();
        var slots = hidden.Except(own).Select(entry => RealOrRound(entry.place)).ToHashSet(comparer);
        var owned = own.Select(entry => RealOrRound(entry.place)).ToHashSet(comparer);

        // Claude Code's temporary directory is its own, in the run's temp, named for the launch, where the launch's ground
        // names a run - in the launch's own records else, a reporter's or an analyst's among them, whose directory is held
        // made while it works: nothing else runs inside it, and what it leaves there is put away with its records. Made by the
        // launch's client, as its settings are - the directory is its caller's to make.
        var temp = Real(ground.RunDirectory is { } run
            ? Orchestration.OrchestratorLayout.LaunchTemp(run, TempName(ground.LaunchDirectory) + "-" + ClaudeCodeTempDirectory)
            : Path.Combine(ground.LaunchDirectory, ClaudeCodeTempDirectory));

        IReadOnlyList<IsolatedWrite> written =
        [
            .. profile.Writes,
            new(temp, Directory: true, Writable: true),
            .. own.DistinctBy(entry => entry.place, comparer).Where(entry => Round(entry.place) is null).Select(entry => new IsolatedWrite(Real(entry.place), entry.directory, Writable: true)),
        ];

        return profile with
        {
            Since = new HiddenSince(),
            Hidden = [.. profile.Hidden.Where(place => slots.Contains(place.Path) || !owned.Contains(place.Path))],
            Watched = [.. profile.Watched.Where(place => slots.Contains(place.Path) || !(owned.Contains(place.Path) || own.Any(entry => comparer.Equals(Path.TrimEndingDirectorySeparator(entry.place), place.Path))))],
            Writes = IsolationProfiles.Ordered(written, comparer),
            Temp = temp,
            Environment = [new(IsolationCaches.TempVariable, temp), new(ClaudeCodeTempVariable, temp), .. profile.Environment],
        };
    }

    /// <summary>
    /// The variable that names the user's SSH agent's socket to a child that reaches it, at its real spelling: the name the
    /// user's environment gives it may be a link inside a hidden place - ssh's own directory among them - which the child
    /// cannot follow. None where it reaches no agent.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> AgentSocketVariable(string? socket)
        => socket is null ? [] : [new(SshAgentSocketVariable, socket)];

    /// <summary>
    /// What git writes of a tree that is itself written: its own git directory alone. A main checkout's is written whole,
    /// and an agent's repository's, which is its repository's own common directory, for git makes its lock files directly
    /// in it, which no rule at a path grants one name at a time - but a main checkout's <c>commondir</c>, made naming
    /// itself, and never made where the repository keeps its refs in a reftable, the path held absent instead, and its
    /// <c>worktrees/</c>, hold no write (<see cref="GitPlacesAsync"/>); a linked worktree's is its
    /// directory under the common directory's <c>worktrees/</c>, and the common directory itself - its <c>objects/</c>,
    /// its <c>refs/</c> and its <c>reftable/</c> wherever the repository keeps them, its <c>logs/</c> and Git LFS's
    /// <c>lfs/</c> - is read-only to the work, so git add and git fetch fail inside the isolation there, a leg
    /// pinned to a plain worktree among them. What is left in a git directory it wrote
    /// that no rule holds is looked at once the work has run
    /// (<see cref="IsolationDecision.AfterwardAsync(CancellationToken)"/>).
    /// </summary>
    private static IEnumerable<string> GitWritten((string Tree, string GitDirectory, string CommonDirectory, bool Reftable) directory)
        => [directory.GitDirectory];

    /// <summary>
    /// What every git an agent's launch runs reads as set on its own command line, where the person sets nothing of their
    /// own over it (<see cref="GitVariablesOver"/>): a bare repository used only where it is named (<c>safe.bareRepository=explicit</c>) -
    /// a cheap default, not a guard: a process that runs git chooses every place git reads the setting from through its own
    /// environment, so nothing leans on it (the architecture's threat model of the seal). An execution of the tool's is
    /// given none: it runs what the configuration names, which no rule of an agent's reads.
    /// </summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> GitVariables = GitVariablesOver(_ => null).Variables;

    /// <summary>The variable that counts the pairs git reads as set on its own command line.</summary>
    private const string GitCount = "GIT_CONFIG_COUNT";

    /// <summary>
    /// What every git an agent's launch runs reads as set on its own command line, given the environment it inherits
    /// (<paramref name="environment"/>): the person's own pairs - <c>GIT_CONFIG_COUNT</c>, each <c>GIT_CONFIG_KEY_i</c> and
    /// <c>GIT_CONFIG_VALUE_i</c> - inherited as they are, and one more after them, counted with them, so it stands over each
    /// of theirs: <c>safe.bareRepository=explicit</c> (<see cref="GitVariables"/>). Git reads <c>GIT_CONFIG_PARAMETERS</c> -
    /// a <c>git -c</c> above the launch, inherited - after all those pairs, so a setting there stands over this one: the
    /// person's own choice, as the setting is a default, not a guard. A count git
    /// would refuse - read as git reads it, white space, a sign and decimal digits with nothing after, more than a whole
    /// number holds, a pair it counts missing - leaves the launch with no isolation, naming it: no git of the launch would run.
    /// </summary>
    /// <param name="environment">Reads the environment the launch inherits.</param>
    /// <returns>The variables set over the inherited ones; or why none can be, said whole.</returns>
    public static (IReadOnlyList<KeyValuePair<string, string>> Variables, string? Refused) GitVariablesOver(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var counted = 0;

        if (environment(GitCount) is { } count)
        {
            if (CountOf(count) is not { } read)
            {
                return ([], $"{GitCount} is '{count}', which git reads as no count of the pairs it is set on its command line, and refuses to run");
            }

            for (var at = 0; at < read; at++)
            {
                foreach (var part in (ReadOnlySpan<string>)["KEY", "VALUE"])
                {
                    var name = $"GIT_CONFIG_{part}_{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

                    if (environment(name) is null)
                    {
                        return ([], $"{GitCount} is '{count}', and {name}, which it counts, is not set: git refuses to run");
                    }
                }
            }

            counted = read;
        }

        var own = counted.ToString(System.Globalization.CultureInfo.InvariantCulture);

        return ([new(GitCount, (counted + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)), new($"GIT_CONFIG_KEY_{own}", "safe.bareRepository"), new($"GIT_CONFIG_VALUE_{own}", "explicit")], null);

        // As git reads it (strtoul, then nothing after): leading white space, a sign, decimal digits; no digits at all, nothing
        // read - none where it is empty, refused otherwise; a minus, or more than a whole number holds, refused.
        static int? CountOf(string text)
        {
            var at = 0;

            while (at < text.Length && text[at] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
            {
                at++;
            }

            var negative = at < text.Length && text[at] == '-';
            at += at < text.Length && text[at] is '+' or '-' ? 1 : 0;
            var digits = at;
            var value = 0L;

            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                value = Math.Min(value * 10 + (text[at] - '0'), (long)int.MaxValue + 1);
                at++;
            }

            if (at == digits)
            {
                return text.Length == 0 ? 0 : null;
            }

            return at != text.Length || value > int.MaxValue || (negative && value != 0) ? null : (int)value;
        }
    }

    /// <summary>The variable that names a child's temporary directory where the profile has one of its own; none where the mechanism gives it one.</summary>
    private static IEnumerable<KeyValuePair<string, string>> TempVariable(string? temp)
        => temp is null ? [] : [new(IsolationCaches.TempVariable, temp)];

    /// <summary>
    /// <paramref name="path"/> as its guarded place, at its real spelling: there as it stands; not there and inside a
    /// written place, made first - a directory, or a file of git's, empty but a <see cref="CommonDirectoryFile"/>, made
    /// naming its own directory (<see cref="ItsOwnDirectory"/>), for git refuses an empty one - so no command makes it
    /// inside and has it read or run outside later; held absent instead, made by nobody, where <paramref name="absent"/>
    /// says so, which only a mechanism that holds a path that is not there serves
    /// (<see cref="IIsolationMechanism.HoldsAnAbsentFile"/>); null where it is not there and no command could make it, and
    /// for a state file not there, which the tool reads as meaning something and so is never made: the agent policy alone
    /// guards it, refusing an agent's write of it.
    /// </summary>
    private IsolatedPath? Kept(string path, bool directory, IsolationProfile open, bool stateFile, bool absent)
    {
        if (fileSystem.DirectoryExists(path))
        {
            return new IsolatedPath(Real(path), Directory: true);
        }

        if (fileSystem.FileExists(path))
        {
            return new IsolatedPath(Real(path), Directory: false);
        }

        if (stateFile || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) is not { Length: > 0 } parent || !open.Writable(Real(parent)))
        {
            return null;
        }

        if (!absent)
        {
            if (directory)
            {
                fileSystem.CreateDirectory(path);
            }
            else
            {
                fileSystem.CreateDirectory(parent);
                fileSystem.WriteAllTextAtomic(path, Path.GetFileName(path) == CommonDirectoryFile ? ItsOwnDirectory : string.Empty, CancellationToken.None);
            }
        }

        return new IsolatedPath(Real(path), directory);
    }

    /// <summary>The link the links on <paramref name="path"/>'s way lead back to, so nothing is read through them; null where they lead round to none.</summary>
    /// <param name="path">A hidden place.</param>
    private string? Round(string path)
    {
        try
        {
            _ = fileSystem.ResolveLinks(path);
            return null;
        }
        catch (LinkCycleException ex)
        {
            return Path.TrimEndingDirectorySeparator(ex.Step);
        }
    }

    /// <summary>A hidden place's real spelling (<see cref="Real(string)"/>), that of the link its own lead back to where they lead round (<see cref="Round"/>).</summary>
    /// <param name="path">A hidden place.</param>
    private string RealOrRound(string path)
    {
        try
        {
            return Real(path);
        }
        catch (LinkCycleException ex)
        {
            return Path.TrimEndingDirectorySeparator(ex.Step);
        }
    }

    /// <summary>
    /// Where <paramref name="path"/> leads where a link, its own or one on its way, leads to where nothing is; null where
    /// something is there, and where nothing is with no such link, for that is a place no one made yet.
    /// </summary>
    /// <param name="path">The place.</param>
    private string? LedToNothing(string path)
    {
        for (var at = Path.TrimEndingDirectorySeparator(path); at is { Length: > 0 }; at = Path.GetDirectoryName(at))
        {
            switch (fileSystem.KindAtNameOrUnlooked(at))
            {
                case PathKind.None:
                    continue;
                case PathKind.Link when !fileSystem.StandsAtNameOrUnlooked(Real(at)):
                    return Real(path);
                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="guarded"/>, a directory, holds <paramref name="place"/> beneath it with no place of
    /// <paramref name="written"/> between them, which would write it again.
    /// </summary>
    private static bool Holds(IsolatedPath guarded, string place, IReadOnlyList<string> written)
        => guarded.Directory
            && guarded.Path != place
            && IsolationProfile.Covers(guarded.Path, place)
            && !written.Any(root => root != guarded.Path && IsolationProfile.Covers(guarded.Path, root) && IsolationProfile.Covers(root, place));

    /// <summary>
    /// Each root <paramref name="ground"/> writes that stands beneath a tree the agents' work writes - at this launch or at
    /// another of the same agent's - with the outermost such tree: the main checkout, which holds the worktrees and is the
    /// person's, only where the work writes it whole.
    /// </summary>
    /// <param name="ground">The ground.</param>
    /// <param name="mainCheckout">The main checkout.</param>
    private static List<(string Tree, string Root)> Beneath(IsolationGround ground, string mainCheckout)
    {
        var trees = ground.Trees
            .Where(tree => !PathContainment.AreSame(tree, mainCheckout, PathCase.Compared) || ground.WritableRoots.Any(root => PathContainment.AreSame(root, tree, PathCase.Compared)))
            .OrderBy(IsolationProfile.Depth)
            .ToList();

        return [.. ground.WritableRoots
            .Distinct(PathCase.Comparer)
            .Select(root => (Tree: trees.FirstOrDefault(tree => PathContainment.IsStrictlyInside(tree, root, PathCase.Compared)), Root: root))
            .Where(each => each.Tree is not null)
            .Select(each => (each.Tree!, each.Root))];
    }

    /// <summary>
    /// The refusal of the first of <paramref name="spelt"/> a link stands at, or on the way to from its tree; null where none
    /// does. Such a root is written as it is spelt: a program of the agent's may put a link in the place of a directory of its
    /// tree - or the repository may track one - and a root taken through it would give the work whatever the link names, the
    /// home or another tree among it. It is refused under either mode, for a link the work made would else take its own
    /// isolation away under <see cref="AgentIsolationMode.Preferred"/>.
    /// </summary>
    /// <param name="spelt">The roots, each with its tree (<see cref="Beneath"/>).</param>
    private UnplacedPlace? LedAway(IReadOnlyList<(string Tree, string Root)> spelt)
    {
        foreach (var (tree, root) in spelt)
        {
            try
            {
                if (UnfollowedFiles.LinkOnTheWay(fileSystem, tree, root, itself: true) is { } link)
                {
                    return new UnplacedPlace(
                        root,
                        $"'{link}' is a link {(PathContainment.AreSame(link, root, PathCase.Compared) ? "where" : $"on the way to '{root}', which")} the agents' work writes inside '{tree}', and what a link there leads to is not theirs to write",
                        $"take the link '{link}' away, or put a directory in its place");
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return new UnplacedPlace(
                    root,
                    $"whether a link leads '{root}', which the agents' work writes, out of '{tree}' cannot be told: {ex.Message.TrimEnd('.')}",
                    "put right what keeps it from being looked at");
            }
        }

        return null;
    }

    /// <summary>
    /// The first link on the way to <paramref name="guarded"/> that stands in a directory a command writes - the place
    /// itself, or a directory above it - which a command could remove and put another in the place of; null where none.
    /// </summary>
    private string? LinkOnTheWay(string guarded, IsolationProfile open)
    {
        var at = Path.TrimEndingDirectorySeparator(guarded);

        while (Path.GetDirectoryName(at) is { Length: > 0 } parent && parent != at)
        {
            if (open.Writable(RealOrRound(parent)) && (fileSystem.FileExists(at) || fileSystem.DirectoryExists(at)) && fileSystem.IsLink(at))
            {
                return at;
            }

            at = parent;
        }

        return null;
    }

    /// <summary>
    /// Whether the file system <paramref name="place"/> stands on finds it under another case of its name: its name with
    /// every letter's case turned is there too, as on a Windows drive under WSL or a disk of macOS's own.
    /// </summary>
    private bool FoldsCase(IsolatedPath place)
    {
        var name = Path.GetFileName(place.Path);
        var turned = new string([.. name.Select(letter => char.IsUpper(letter) ? char.ToLowerInvariant(letter) : char.ToUpperInvariant(letter))]);

        if (turned == name || Path.GetDirectoryName(place.Path) is not { } parent)
        {
            return false;
        }

        var other = Path.Combine(parent, turned);

        if (!fileSystem.DirectoryExists(other) && !fileSystem.FileExists(other))
        {
            return false;
        }

        // Both names listed are two entries, told apart: the second is one the work can make beside any place of its tree.
        var names = fileSystem.EnumerateNames(parent).ToHashSet(StringComparer.Ordinal);

        return !(names.Contains(name) && names.Contains(turned));
    }

    /// <summary>
    /// The name a launch is known by in its run's temp: the one its own directory names, so every launch of one step shares
    /// it however often it is set up again, and short, for a Unix socket's path is.
    /// </summary>
    private static string TempName(string launchDirectory)
        => FileContentHash.OfText(Path.GetFullPath(launchDirectory))[..12];

    /// <summary>A place's real spelling: every link along it followed, as the mechanism meets it.</summary>
    private string Real(string path) => Real(fileSystem, path);

    /// <summary>A place's real spelling on <paramref name="fileSystem"/>: every link along it followed.</summary>
    private static string Real(IFileSystem fileSystem, string path) => Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(path));

    /// <summary>
    /// Removes a directory of an execution's own under the isolation's own - its temporary directory, the one its set-ups
    /// ran from - whatever was left in it; one that cannot be removed is left.
    /// </summary>
    private void Removed(string directory)
    {
        try
        {
            if (fileSystem.StandsAtNameOrUnlooked(directory))
            {
                fileSystem.DeleteDirectory(directory);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A directory left under the isolation's own is harmless, and the next launch or execution makes its own.
        }
    }

    /// <summary>One state path as it stands: a directory, or one of the layout's state files.</summary>
    private static IsolatedPath State(string path) => new(path, Directory: !IsStateFile(path));

    /// <summary>Whether <paramref name="path"/> is one of the layout's state files.</summary>
    private static bool IsStateFile(string path) => HarnessLayout.StateFileNames.Contains(Path.GetFileName(path), StringComparer.Ordinal);
}

/// <summary>
/// Where the cause stands that leaves work with no isolation. A mode may let work run without one for want of the machine's,
/// <see cref="AgentIsolationMode.Preferred"/>; never for what stands in a tree, which the work itself may have made to be let
/// out. Every cause is on one side, said where it is found.
/// </summary>
public enum IsolationLack
{
    /// <summary>
    /// The machine, its user's settings or the mechanism: none proves itself here, a variable names no place, the file system
    /// the trees were put on, or a repository's kind, which its sealed configuration holds, is one the mechanism holds no rule on.
    /// </summary>
    Machine,

    /// <summary>A tree or its git directory: a link, a file or a state there the work, or another of the agent's, could have made.</summary>
    Tree,
}

/// <summary>git's own places of the trees a launch works over (<see cref="AgentIsolation.GitPlacesAsync"/>), or why git could not say them.</summary>
/// <param name="Places">The places no write reaches.</param>
/// <param name="Directories">Each tree's own git directory and the common directory it shares, and whether the repository keeps its refs in a reftable.</param>
/// <param name="Unread">Why git could not say them; null where it did.</param>
public sealed record GitPlaces(IReadOnlyList<IsolatedPath> Places, IReadOnlyList<(string Tree, string GitDirectory, string CommonDirectory, bool Reftable)> Directories, string? Unread)
{
    /// <summary>Every file git's configuration names to include, whether its condition holds now or not, there or not.</summary>
    public IReadOnlyList<string> Includes { get; init; } = [];

    /// <summary>The directory git runs each tree's hooks from, by the tree.</summary>
    public IReadOnlyDictionary<string, string> Hooks { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Why the records of a repository's linked worktrees cannot be trusted, and what would let them be, where all else git says of its places was read: work
    /// that ran without the isolation may have written them, which is the machine's lack and no fault of the trees. Null where they can.
    /// </summary>
    public (string Why, string Remedy)? Untrusted { get; init; }

    /// <summary>What would let git's places be read, where they could not be for a reason of their own; null for the asker's.</summary>
    public string? Remedy { get; init; }

    /// <summary>Where what kept them from being read stands; said only where <see cref="Unread"/> is.</summary>
    public IsolationLack Lack { get; init; }

    /// <summary>git could not say them, and why.</summary>
    /// <param name="lack">Where what kept it from saying stands.</param>
    /// <param name="why">Why.</param>
    /// <param name="remedy">What would let them be read, where it is not the asker's own.</param>
    public static GitPlaces Not(IsolationLack lack, string why, string? remedy = null) => new([], [], why) { Remedy = remedy, Lack = lack };
}

/// <summary>
/// One place git answers of where a tree keeps its own files (<see cref="AgentIsolation.GitPlacesAsync"/>): the words of
/// <c>git rev-parse</c> that ask for it, what its line names and what moves it - a git setting, and the variable that
/// stands in for it where there is one - which a refusal of one names (<see cref="SetTo"/>) and help lists
/// (<see cref="Moves"/>). Each line git answers is read as the one asked in its place (<see cref="All"/>), never by a
/// position kept apart.
/// </summary>
/// <param name="Asked">The words of <c>git rev-parse</c> that ask for it: <c>--git-path hooks</c>.</param>
/// <param name="What">What its line names: <c>the hooks git runs</c>.</param>
/// <param name="Setting">The git setting that moves it: <c>core.hooksPath</c>.</param>
/// <param name="Variable">The variable that moves it in the setting's stead, where one does: <c>GIT_DIR</c>; none else.</param>
public sealed record GitAnswer(IReadOnlyList<string> Asked, string What, string Setting, string? Variable = null)
{
    /// <summary>The tree's own git directory.</summary>
    public static GitAnswer GitDirectory { get; } = new(["--git-dir"], "its git directory", "the gitdir its .git file names", "GIT_DIR");

    /// <summary>The common directory the tree's git directory shares.</summary>
    public static GitAnswer CommonDirectory { get; } = new(["--git-common-dir"], "its common directory", "the commondir its git directory holds", "GIT_COMMON_DIR");

    /// <summary>The directory git runs hooks from.</summary>
    public static GitAnswer Hooks { get; } = new(["--git-path", "hooks"], "the hooks git runs", "core.hooksPath");

    /// <summary>The top of the tree's work tree.</summary>
    public static GitAnswer WorkTree { get; } = new(["--show-toplevel"], "its work tree", "core.worktree", "GIT_WORK_TREE");

    /// <summary>What moves it, as a list names it: <c>core.worktree, or GIT_WORK_TREE</c>.</summary>
    public string Moves => Variable is null ? Setting : $"{Setting}, or {Variable}";

    /// <summary>
    /// What a refusal of it says to do: set what moves it to <paramref name="place"/>, in one sentence however many things
    /// move it - <c>set core.worktree, or GIT_WORK_TREE, to ...</c>.
    /// </summary>
    /// <param name="place">Where it is to be: a directory every reader can tell (<see cref="PlatformPaths.WholePlace"/>).</param>
    public string SetTo(string place) => Variable is null ? $"set {Setting} to {place}" : $"set {Moves}, to {place}";

    /// <summary>Every place asked for, in the order git is asked and answers - one line each: the one list of them.</summary>
    public static IReadOnlyList<GitAnswer> All { get; } = [GitDirectory, CommonDirectory, Hooks, WorkTree];
}

/// <summary>The order a profile's write rules are laid in, the one rule of it.</summary>
public static class IsolationProfiles
{
    /// <summary>
    /// The write rules of <paramref name="sealedPlaces"/> and <paramref name="writableRoots"/>, each once, parent first:
    /// each place's rule stands over the rule of every place above it, so a place written by nobody inside a writable root
    /// stays so; a place sealed and writable both is sealed, the tighter rule standing.
    /// </summary>
    /// <param name="sealedPlaces">The places written by nobody.</param>
    /// <param name="writableRoots">The places written.</param>
    /// <param name="comparer">How this machine compares paths.</param>
    public static IReadOnlyList<IsolatedWrite> Ordered(IReadOnlyList<IsolatedPath> sealedPlaces, IReadOnlyList<string> writableRoots, IEqualityComparer<string> comparer)
    {
        ArgumentNullException.ThrowIfNull(sealedPlaces);
        ArgumentNullException.ThrowIfNull(writableRoots);

        return Ordered(
            [
                .. sealedPlaces.Select(place => new IsolatedWrite(place.Path, place.Directory, Writable: false)),
                .. writableRoots.Select(root => new IsolatedWrite(root, Directory: true, Writable: true)),
            ],
            comparer);
    }

    /// <summary>
    /// <paramref name="writes"/>, each place once, parent first: the places written by nobody before the places written,
    /// a place both standing sealed, then every place's rule laid over the rule of every place above it.
    /// </summary>
    /// <param name="writes">The write rules, a file written alone among them.</param>
    /// <param name="comparer">How this machine compares paths.</param>
    public static IReadOnlyList<IsolatedWrite> Ordered(IReadOnlyList<IsolatedWrite> writes, IEqualityComparer<string> comparer)
    {
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(comparer);

        var sealedSet = writes.Where(write => !write.Writable).Select(write => write.Path).ToHashSet(comparer);

        return
        [
            .. writes.Where(write => !write.Writable).DistinctBy(write => write.Path, comparer)
                .Concat(writes.Where(write => write.Writable && !sealedSet.Contains(write.Path)).DistinctBy(write => write.Path, comparer))
                .Select((write, at) => (write, at))
                .OrderBy(pair => IsolationProfile.Depth(pair.write.Path))
                .ThenBy(pair => pair.at)
                .Select(pair => pair.write),
        ];
    }
}
