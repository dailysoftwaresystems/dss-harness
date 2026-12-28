namespace DssHarness.Core.Orchestration;

/// <summary>What creating an agent was asked: its orchestrator, its name, its model, and what its making hands it.</summary>
/// <param name="StartDirectory">The directory the command was run from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Model">The model the agent works as, as a definition names one.</param>
/// <param name="Empty">Whether its making hands it nothing, rather than the main tree's uncommitted state.</param>
/// <param name="Session">The session to record for it, where one is given.</param>
/// <param name="ReadsOnly">
/// Whether it is made to only read: the engine's own, for a read-only reason step, its tree made by the same making as
/// every agent's and brought to the main checkout's HEAD, or to the commit its step names, as each of its steps starts,
/// nothing of it ever folded. Such an agent is handed nothing and records no session, so <paramref name="Empty"/> or
/// <paramref name="Session"/> beside it is a usage error.
/// </param>
public sealed record AgentCreateRequest(string StartDirectory, string Orchestrator, string Agent, string Model, bool Empty, string? Session, bool ReadsOnly = false)
{
    /// <summary>
    /// The step attempt the tree of an agent made to only read is made for, recorded on the agent as the tree it is made
    /// where that attempt's step reads is (<see cref="AgentRecord.ReadiedFor"/>), so that attempt's start, which brings a reader's
    /// tree there, finds it brought already and brings it nowhere again; null where it is made for none the engine names.
    /// </summary>
    public AgentReadiedFor? ReadiedFor { get; init; }

    /// <summary>
    /// The commit the tree of an agent made to only read is made at, as its step names it; null for the main checkout's HEAD.
    /// One that names no commit of the repository is left for the step's start to refuse (<see cref="AgentReadyRequest.Commit"/>):
    /// the tree is then made for no attempt.
    /// </summary>
    public string? Commit { get; init; }

    /// <summary>
    /// The steps of the run whose failure the agent is made to put right, each by its instance: where the main tree holds part
    /// of a fold of one of them, that part is the agent's work, and it is handed it. Empty for every other agent.
    /// </summary>
    public IEnumerable<string> Mends { get; init; } = [];

    /// <summary>
    /// Whether the engine of a run asks it, which decides itself how many of its agents are at work at once - by the run's
    /// <c>maxOpenAgents</c>, and a use's own - and keeps the worktree of one that is paused, which that does not count: so the
    /// orchestrator's limit of open agents, which holds whoever makes an agent by hand, holds none it makes.
    /// </summary>
    public bool ByRun { get; init; }
}

/// <summary>
/// What bringing a read-only agent's tree to the main checkout's HEAD - or to the commit its step names - was asked, as one
/// of its steps starts.
/// </summary>
/// <param name="StartDirectory">The directory the run works from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Commit">
/// The commit the tree is brought to, as the step's <c>commit</c> was filled: one the main checkout's repository holds, read
/// as git reads a commit; null for the main checkout's HEAD.
/// </param>
/// <param name="For">
/// The step attempt the tree is brought for, recorded on the agent once the tree stands there
/// (<see cref="AgentRecord.ReadiedFor"/>); null where it is brought for none the engine names.
/// </param>
public sealed record AgentReadyRequest(string StartDirectory, string Orchestrator, string Agent, string? Commit = null, AgentReadiedFor? For = null);

/// <summary>
/// One step attempt a read-only agent's tree is brought to the main checkout's HEAD, or to the commit its step names, for:
/// the step's instance, as the run names it, and which attempt of it.
/// </summary>
/// <param name="Instance">The step's instance id.</param>
/// <param name="Attempt">The attempt, from 1.</param>
public sealed record AgentReadiedFor(string Instance, int Attempt)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Instance) ? "it names no step"
            : Attempt < 1 ? $"its attempt is {Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)}, and an attempt counts from 1"
            : null;
}

/// <summary>What bringing a read-only agent's tree to the main checkout's HEAD, or to the commit asked, answered.</summary>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Name">The agent's name.</param>
/// <param name="Tree">Its tree's path.</param>
/// <param name="Commit">The commit the tree now stands on, exactly as committed: the one asked, else the main checkout's HEAD.</param>
/// <param name="Made">Whether the tree was made, for it was not there, rather than brought there from where it stood.</param>
/// <param name="Asked">The commit asked, as the request named it; null where none was, and the tree stands on the main checkout's HEAD.</param>
public sealed record AgentReady(string Orchestrator, string Name, string Tree, string Commit, bool Made, string? Asked = null);

/// <summary>What seeding an agent again was asked: what its seeding hands it, and whether it may overwrite its own work.</summary>
/// <param name="StartDirectory">The directory the command was run from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Empty">Whether it is handed nothing more, keeping what it was handed before.</param>
/// <param name="Force">Whether it is seeded over changes of its own.</param>
public sealed record AgentSeedRequest(string StartDirectory, string Orchestrator, string Agent, bool Empty, bool Force)
{
    /// <summary>The steps of the run whose failure the agent is made to put right (<see cref="AgentCreateRequest.Mends"/>).</summary>
    public IEnumerable<string> Mends { get; init; } = [];
}

/// <summary>What an agent's making answered: where its worktree is, and what its seed recorded.</summary>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Name">The agent's name.</param>
/// <param name="Worktree">Its worktree's path.</param>
/// <param name="Base">The commit its worktree was made from; <see langword="null"/> where making it stopped before recording one.</param>
/// <param name="Empty">Whether it was handed nothing, as asked.</param>
/// <param name="Session">The session recorded for it, where one was; <see langword="null"/> where none.</param>
public sealed record AgentCreated(string Orchestrator, string Name, string Worktree, string? Base, bool Empty, string? Session)
{
    /// <summary>How long it waited for the main tree's lock before it weighed what it handed; zero where it did not wait.</summary>
    public TimeSpan Waited { get; init; }
}

/// <summary>What seeding an agent again answered: what it was handed.</summary>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Name">The agent's name.</param>
/// <param name="Empty">Whether it was handed nothing more, keeping what it was handed before.</param>
/// <param name="Handed">How many paths it was handed.</param>
public sealed record AgentSeeded(string Orchestrator, string Name, bool Empty, int Handed)
{
    /// <summary>How long it waited for the main tree's lock before it weighed what it handed; zero where it did not wait.</summary>
    public TimeSpan Waited { get; init; }
}

/// <summary>What refreshing an agent was asked, beside the request that says which paths: the agent, and whether it applies.</summary>
/// <param name="StartDirectory">The directory the command was run from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Request">What the refresh weighs: the paths, the exceptions, the stale copies and the merges.</param>
/// <param name="Apply">Whether to do the work rather than weigh it.</param>
/// <param name="Json">Whether to answer with one JSON document.</param>
public sealed record RefreshAgentRequest(string StartDirectory, string Orchestrator, string Agent, RefreshRequest Request, bool Apply, bool Json = false)
{
    /// <summary>
    /// What a step of a run told before this <c>--apply</c> of its, which is held to it and records it as it begins to
    /// write. Null from the command line, which told nothing and records each path it takes in, and for a dry run.
    /// </summary>
    internal AgentOwnTold? Told { get; init; }
}

/// <summary>What moving an agent's base was asked, beside the request that says which paths: the agent, and whether it applies.</summary>
/// <param name="StartDirectory">The directory the command was run from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Request">What the move weighs: the paths to leave, to merge and to declare settled.</param>
/// <param name="Apply">Whether to do the work rather than weigh it.</param>
/// <param name="Json">Whether to answer with one JSON document.</param>
public sealed record RebaseAgentRequest(string StartDirectory, string Orchestrator, string Agent, RebaseRequest Request, bool Apply, bool Json = false)
{
    /// <summary>What a step of a run told before this <c>--apply</c> of its, as <see cref="RefreshAgentRequest.Told"/> says.</summary>
    internal AgentOwnTold? Told { get; init; }
}

/// <summary>What folding an agent was asked, beside the allowances its person lets it through with: the agent, and whether it applies.</summary>
/// <param name="StartDirectory">The directory the command was run from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Allowances">What the person folding it lets through that the fold otherwise refuses.</param>
/// <param name="Apply">Whether to do the work rather than weigh it.</param>
/// <param name="Json">Whether to answer with one JSON document.</param>
public sealed record FoldAgentRequest(string StartDirectory, string Orchestrator, string Agent, FoldAllowances Allowances, bool Apply, bool Json = false)
{
    /// <summary>
    /// What its dry run named, where an <c>--apply</c> is to write exactly that: measured again under its hold and found to
    /// write anything else, or another change of the agent's at any path (<see cref="AgentPlanned.DifferenceFrom"/>), it is
    /// refused (13) and writes nothing. Null from the command line, which holds it to nothing.
    /// </summary>
    public AgentPlanned? Expected { get; init; }

    /// <summary>
    /// The entry of the run's ledger of its folds an <c>--apply</c> of a step of a run was intended under: under the main
    /// tree's lock its write is made under, before it lets that lock go, the fold records through it that its write begins
    /// and what it left at each path. Null from the command line, whose fold has no entry there.
    /// </summary>
    public Flow.FoldIntent? Intent { get; init; }

    /// <summary>
    /// Whether a step of a run asks it - a <c>fold</c>, or the dry weighing a <c>class-closure</c> check reads - rather than
    /// a person at the command line. A run's builder answers the closing record of its classes in its own answer, which
    /// the run's class-closure check judges before every fold, so a row the fold closes is held to no
    /// <c>closure.json</c>: <c>anchors.closure</c> is the rule of a lane folded by hand. False from the command line.
    /// </summary>
    public bool ByRun { get; init; }

    /// <summary>
    /// Whether a dry run is asked only what the agent changed itself (<see cref="AgentPlanned.Own"/>), its rows among it:
    /// no merge of what both trees changed changes that, so none is measured, and what is merged is not to be read from
    /// its answer. Never asked of an <c>--apply</c>, nor from the command line.
    /// </summary>
    internal bool OwnOnly { get; init; }
}

/// <summary>What deleting an agent was asked, beside the allowances its last fold is let through with.</summary>
/// <param name="StartDirectory">The directory the command was run from.</param>
/// <param name="Orchestrator">The orchestrator the agent belongs to.</param>
/// <param name="Agent">The agent's name.</param>
/// <param name="Allowances">What the person deleting it lets its fold through that it otherwise refuses.</param>
/// <param name="Apply">Whether to do the work rather than weigh it.</param>
/// <param name="DiscardUncommitted">Whether to abandon its work with nothing folded.</param>
/// <param name="Json">Whether to answer with one JSON document.</param>
public sealed record DeleteAgentRequest(string StartDirectory, string Orchestrator, string Agent, FoldAllowances Allowances, bool Apply, bool DiscardUncommitted, bool Json = false)
{
    /// <summary>
    /// What its dry run named of the fold it makes, where an <c>--apply</c> is to fold exactly that: measured again under its
    /// hold and found to fold anything else, or another change of the agent's at any path, it is refused (13) and writes
    /// nothing. Null from the command line.
    /// </summary>
    public AgentPlanned? Expected { get; init; }

    /// <summary>
    /// The entry of the run's ledger of its folds the fold it makes was intended under, where a step of a run deletes it:
    /// under the main tree's lock that fold is written under, before the deletion lets that lock go - ahead of its
    /// transcripts, its evidence and its worktree's removal - it records through it that its write begins and what it left
    /// at each path. Null from the command line, whose fold has no entry there, and for a deletion that folds nothing.
    /// </summary>
    public Flow.FoldIntent? Intent { get; init; }

    /// <summary>
    /// Whether a run deletes it - a <c>delete-agent</c> step, or the engine's own deleting of an agent it made - rather than
    /// a person at the command line: the fold it makes is held to no <c>closure.json</c>, as <see cref="FoldAgentRequest.ByRun"/>
    /// says. False from the command line.
    /// </summary>
    public bool ByRun { get; init; }

    /// <summary>
    /// Whether an agent that only reads is kept, refused (13), where its tree holds a change of its own - an uncommitted file,
    /// or something under an evidence root - which its deletion otherwise removes with the tree: as a run deletes one at its done end,
    /// after which nobody comes back to look. A commit made there keeps it either way. Nothing for an agent that works.
    /// </summary>
    public bool KeepsChanged { get; init; }
}
