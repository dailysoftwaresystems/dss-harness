using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Text;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The states an agent's record can be in, in the order it can reach them: live, then closed, then deleted - or live
/// then deleted straight away, where its worktree was gone or never made and there was nothing to close.
/// </summary>
public static class AgentStates
{
    /// <summary>Working: its worktree is there, and folding it or deleting it are open.</summary>
    public const string Live = "live";

    /// <summary>
    /// Its fold and rows are in the main tree, or it was abandoned, its evidence is kept, and its worktree's removal
    /// began: it is never folded, seeded or given rows again, and deleting it again finishes the removal.
    /// </summary>
    public const string Closed = "closed";

    /// <summary>Gone: its worktree and its copies on hosts are removed, and its directory is kept as its history.</summary>
    public const string Deleted = "deleted";

    /// <summary>Every state, in order.</summary>
    public static IReadOnlyList<string> All { get; } = [Live, Closed, Deleted];
}

/// <summary>An orchestrator's own record: <c>.orchestrators/&lt;name&gt;/agent.json</c>.</summary>
public sealed record OrchestratorRecord
{
    /// <summary>What <see cref="Kind"/> holds for an orchestrator.</summary>
    public const string KindName = "orchestrator";

    /// <summary>How many of its agents may have a worktree at once when nothing says otherwise.</summary>
    public const int DefaultParallel = 4;

    /// <summary>What this record is: always <see cref="KindName"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>The orchestrator's name: its directory's.</summary>
    public required string Name { get; init; }

    /// <summary>The model the orchestrating session runs on, as it was given.</summary>
    public required string Model { get; init; }

    /// <summary>When it was created.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The most of its agents that may have a worktree at once.</summary>
    public required int Parallel { get; init; }

    /// <summary>The Claude session the orchestrating session runs as, where it was given.</summary>
    public string? Session { get; init; }

    /// <summary>What is wrong with this record, kept in the directory named <paramref name="directoryName"/>; null when nothing is.</summary>
    /// <param name="directoryName">The name of the directory it is kept in.</param>
    public string? Problem(string directoryName)
        => Kind != KindName ? $"its kind is '{Kind}', not '{KindName}'"
            : Name != directoryName ? $"it names '{Name}', and it is kept in '{directoryName}'"
            : OrchestrationRules.NameProblem(Name)
                ?? OrchestrationRules.ModelProblem(Model)
                ?? OrchestrationRules.ParallelProblem(Parallel)
                ?? OrchestrationRules.SessionProblem(Session);
}

/// <summary>
/// The mark of an orchestrator's deletion begun: <c>.orchestrators/&lt;name&gt;/agent.json.deleting</c>, beside its record, which keeps
/// the shape a released build reads - a file no released build reads, put down by <c>delete-orchestrator</c> once every refusal
/// is passed and before anything of the orchestrator goes, its reading agents' trees included, and removed after its record,
/// the last of all, so the orchestrator reads as gone from the moment its deletion begins to every reader of its name
/// (<see cref="OrchestrationStore.Gone"/>), and a deletion stopped part way leaves it so until <c>delete-orchestrator</c> run
/// again finishes it. It marks the record made when <see cref="RecordCreatedAt"/> says alone: one a removal stopped past
/// leaves in a folder another record is made in by the name marks nothing (<see cref="OrchestrationStore.DeletionMark"/>).
/// </summary>
public sealed record OrchestratorDeletion
{
    /// <summary>What <see cref="Kind"/> holds for the mark.</summary>
    public const string KindName = "orchestrator-deletion";

    /// <summary>What this record is: always <see cref="KindName"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>The orchestrator's name: its directory's.</summary>
    public required string Name { get; init; }

    /// <summary>When the record it marks was created (<see cref="OrchestratorRecord.CreatedAt"/>).</summary>
    public required DateTimeOffset RecordCreatedAt { get; init; }

    /// <summary>
    /// True where the deletion begun was given <c>--delete-evidence</c>: what it decided, kept with its mark, so
    /// <c>delete-orchestrator</c> run again finishes what it decided and says it (<see cref="OrchestratorDeleted.EvidenceDeleted"/>),
    /// whether or not it is given the flag again. Null where the deletion was not given <c>--delete-evidence</c> (it had no
    /// evidence to delete), so the tool writes no <c>evidence</c> for it.
    /// </summary>
    public bool? Evidence { get; init; }

    /// <summary>What is wrong with this mark, kept in the directory named <paramref name="directoryName"/>; null when nothing is.</summary>
    /// <param name="directoryName">The name of the directory it is kept in.</param>
    public string? Problem(string directoryName)
        => Kind != KindName ? $"its kind is '{Kind}', not '{KindName}'"
            : Name != directoryName ? $"it names '{Name}', and it is kept in '{directoryName}'"
            : Evidence == false ? "its evidence is false, which the tool writes as no evidence at all"
            : OrchestrationRules.NameProblem(Name);
}

/// <summary>
/// An orchestrator's deletion begun, as its mark says it (<see cref="OrchestrationStore.DeletionMark"/>): the mark as it reads,
/// or - where one is there and does not read as one - why, a deletion begun all the same, what it decided of the evidence
/// untold; a mark this process could not read at all is no answer of it, but the read's failure, raised by the one read of
/// the mark (<see cref="OrchestrationStore.DeletionMark"/>, through the store's read of a record or why it does not read),
/// so none can be built of it. The one answer every reader of the mark takes, so a mark never reads as none to one reader
/// and as down to another. Exactly one of the two is held, made only by its two makers (<see cref="Of"/>, <see cref="NotReading"/>).
/// </summary>
public sealed class DeletionBegun
{
    private DeletionBegun(OrchestratorDeletion? mark, string? unread)
    {
        Mark = mark;
        Unread = unread;
    }

    /// <summary>The mark as it reads; null where it does not.</summary>
    public OrchestratorDeletion? Mark { get; }

    /// <summary>Why the mark there does not read as one; null where it reads.</summary>
    public string? Unread { get; }

    /// <summary>A deletion begun whose mark reads.</summary>
    /// <param name="mark">The mark, as it reads.</param>
    public static DeletionBegun Of(OrchestratorDeletion mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return new(mark, null);
    }

    /// <summary>A deletion begun whose mark is there and does not read as one.</summary>
    /// <param name="unread">Why it does not read as one.</param>
    public static DeletionBegun NotReading(string unread)
    {
        ArgumentNullException.ThrowIfNull(unread);
        return new(null, unread);
    }

    /// <summary>
    /// Whether the evidence goes, as the deletion begun decided it: the mark's own decision where it reads, else
    /// <paramref name="given"/> - the flag of the deletion that finishes it.
    /// </summary>
    /// <param name="given">Whether the deletion finishing it was given <c>--delete-evidence</c>.</param>
    public bool EvidenceGoes(bool given) => Mark is { } mark ? mark.Evidence == true : given;
}

/// <summary>An agent's record: <c>.orchestrators/&lt;orchestrator&gt;/agents/&lt;name&gt;/agent.json</c>.</summary>
public sealed record AgentRecord
{
    /// <summary>What <see cref="Kind"/> holds for an agent.</summary>
    public const string KindName = "agent";

    /// <summary>What this record is: always <see cref="KindName"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>The agent's name: its directory's.</summary>
    public required string Name { get; init; }

    /// <summary>Its orchestrator's name.</summary>
    public required string Orchestrator { get; init; }

    /// <summary>The model the agent's session runs on, as it was given.</summary>
    public required string Model { get; init; }

    /// <summary>When it was created.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>What <see cref="Access"/> holds for an agent that works in a worktree of its own.</summary>
    public const string AccessWrite = "write";

    /// <summary>
    /// What <see cref="Access"/> holds for an agent that only reads: its tree is its own scratch, which the engine brings to
    /// the main checkout's HEAD - or to the commit its step names - as each of its steps starts, and nothing it writes there
    /// is ever folded.
    /// </summary>
    public const string AccessRead = "read";

    /// <summary>
    /// Whether the agent works in a worktree of its own whose work is folded (<see cref="AccessWrite"/>, which every
    /// record said before there was another kind) or only reads (<see cref="AccessRead"/>), which the engine makes for a
    /// read-only reason step: a tree of its own as well, made by the same making, never folded, brought to the main
    /// checkout's HEAD, or to the commit its step names, as each of its steps starts with whatever it wrote there before
    /// discarded. Null is write, so the tool writes no <c>access</c> for an agent whose work is folded and an older tool
    /// still reads its record.
    /// </summary>
    public string? Access { get; init; }

    /// <summary>
    /// Whether the agent only reads: what <see cref="Access"/> spells, read here as a fact and written nowhere - a record
    /// is what another tool reads, and this is not one of its members.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Reads => Access == AccessRead;

    /// <summary>
    /// Its worktree's address, <c>orchestrator/agent</c>, which <see cref="Problem(string, string)"/> requires of an agent
    /// whose work is folded. Absent for an agent that only reads only in a record an older tool wrote, before such an
    /// agent had a tree: the start of its next step makes the tree and records it.
    /// </summary>
    public string? Worktree { get; init; }

    /// <summary>What <see cref="Tree"/> holds for an agent whose worktree is a repository of its own.</summary>
    public const string TreeRepository = Worktrees.WorktreeListing.RepositoryKind;

    /// <summary>
    /// What kind of tree its worktree is: <see cref="TreeRepository"/>, a repository of its own borrowing the main
    /// checkout's objects. Null where the record names no worktree, and in one a release before v0.6.19 wrote, which made
    /// each agent one of git's linked worktrees: refused (<see cref="Problem(string, string)"/>), but where the agent is deleted.
    /// </summary>
    public string? Tree { get; init; }

    /// <summary>
    /// The worktrees root its worktree was made under, relative to the main checkout, as the configuration named it then:
    /// where its worktree is, whatever the configuration says later. <see cref="Problem(string, string)"/> requires it of
    /// every record that names a worktree; absent where an older tool wrote an agent that only reads.
    /// </summary>
    public string? WorktreesRoot { get; init; }

    /// <summary>
    /// The commit its worktree was made from; null until the worktree is made. For an agent that only reads, the main
    /// checkout's HEAD its tree was last brought to as its last step started, or the commit that step named.
    /// </summary>
    public string? Base { get; init; }

    /// <summary>
    /// For an agent that only reads, the step attempt its tree was last brought to the main checkout's HEAD - or to the
    /// commit its step names - for (<see cref="AgentReadyRequest.For"/>), written once the tree stands there, and naming none while it is brought: an
    /// attempt that goes on after an answer reads it to tell whether another step's start brought the tree elsewhere while
    /// it waited, and brings it there again where one did - or where this says none, as a record an older tool wrote does,
    /// for then nothing tells. Null for an agent whose work is folded, whose tree is never brought anywhere.
    /// </summary>
    public AgentReadiedFor? ReadiedFor { get; init; }

    /// <summary>
    /// The commit a move of its base goes to, written before the move writes anything into its worktree and gone once
    /// <see cref="Base"/> names it: present, a move stopped part way, which only rebase-agent finishes. Null otherwise.
    /// </summary>
    public string? Moving { get; init; }

    /// <summary>
    /// What the move <see cref="Moving"/> names was told - each path it merges or keeps, after its option, as its command
    /// line names them - so the line that finishes it, said by whichever command meets it, is let through the very paths
    /// it was: said bare, it would be refused over them. Null where it was told nothing, or no move stands.
    /// </summary>
    public IReadOnlyList<string>? MovingWith { get; init; }

    /// <summary>
    /// The old names of files renamed in case alone that the move <see cref="Moving"/> names took out of the agent's git
    /// index (<see cref="RebasePlan.RenamedFrom"/>), recorded once the git that checks out what it writes first ends - having
    /// written it all or stopped part way. Only such a name is missing by the move's doing: git leaves the index and the
    /// disk alike after that checkout and after a git rm of the agent's session. Null before any is, where no move stands,
    /// and in a record a build that kept none wrote.
    /// </summary>
    public IReadOnlyList<string>? MovingRemoved { get; init; }

    /// <summary>
    /// The submodules of its worktree whose files its work may change, by their paths from the tree's root with forward separators: each that
    /// the paths a step of it may write named (<see cref="SubmoduleMends"/>), written before that step's agent starts, so whatever weighs,
    /// folds or records its work takes a change there as of any other file. Null where there is none: its submodules are read and built with alone.
    /// </summary>
    public IReadOnlyList<string>? Mends { get; init; }

    /// <summary>
    /// The Claude session the agent runs as - a session's id or a subagent's - where it was given: never for an agent that
    /// only reads, which <see cref="Problem(string, string)"/> refuses.
    /// </summary>
    public string? Session { get; init; }

    /// <summary>
    /// True where every time a change of the agent's own leaves it is recorded while its orchestrator is a run's - by a
    /// fold, a refresh, a move of its base or a seed, of a step or by hand (<see cref="Flow.ItemChanges"/>) - as it is of
    /// every agent made since whose work is folded. Null for an agent that only reads, which has no change of its own, and
    /// in a record an older tool wrote: some of that agent's may have left it with nothing recorded. Never false.
    /// </summary>
    /// <remarks>
    /// Kept beside the record, never in it (<see cref="OrchestrationStore.ChangesKeptKind"/>): a release before this one
    /// reads an agent's record strictly, and would refuse it - and list the agent as unreadable - over a member it does not
    /// know. Named there by the record's digest and the seed's as written, so a fold, a refresh or a seed such a release runs by
    /// hand - which rewrites the seed and records nothing of what it takes - leaves it unsaid, as a rebase or a closing of
    /// that release does by rewriting the record.
    /// </remarks>
    [JsonIgnore]
    public bool? ChangesKept { get; init; }

    /// <summary>One of <see cref="AgentStates"/>.</summary>
    public required string State { get; init; }

    /// <summary>
    /// What deleting it recorded before its worktree's removal began: present from its closing on, kept as its history
    /// once it is deleted; absent where it was deleted with no worktree left to close.
    /// </summary>
    public AgentClosing? Closing { get; init; }

    /// <summary>When it was deleted; present exactly once it is.</summary>
    public DateTimeOffset? DeletedAt { get; init; }

    /// <summary>Whether it was abandoned rather than folded; present exactly once it is closed or deleted.</summary>
    public bool? Abandoned { get; init; }

    /// <summary>
    /// Where its worktree is in the repository at <paramref name="layout"/>: under the worktrees root it was made under,
    /// whatever the configuration names now - an agent that only reads as well, whose tree is its own scratch. Null where
    /// the record names no worktrees root: an agent that only reads whose record an older tool wrote.
    /// </summary>
    /// <param name="layout">The repository.</param>
    public string? WorktreePath(Repository.HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return WorktreesRoot is not { } root
            ? null
            : WorktreeAddress.Nested(Orchestrator, Name).PathUnder(layout.WorktreesDirectoryUnder(root));
    }

    /// <summary>What is wrong with this record, kept in <paramref name="directoryName"/> under <paramref name="orchestrator"/>; null when nothing is.</summary>
    /// <param name="orchestrator">The orchestrator it is kept under.</param>
    /// <param name="directoryName">The name of the directory it is kept in.</param>
    public string? Problem(string orchestrator, string directoryName)
    {
        if (Kind != KindName)
        {
            return $"its kind is '{Kind}', not '{KindName}'";
        }

        if (Name != directoryName || Orchestrator != orchestrator)
        {
            return $"it names agent '{Name}' of '{Orchestrator}', and it is kept as '{directoryName}' of '{orchestrator}'";
        }

        if (OrchestrationRules.NameProblem(Name) is { } name)
        {
            return name;
        }

        if (OrchestrationRules.AgentNameProblem(Orchestrator, Name) is { } named)
        {
            return named;
        }

        if (Access is not null && Access != AccessRead && Access != AccessWrite)
        {
            return $"its access is '{Access}', and an agent's is '{AccessRead}' or '{AccessWrite}'";
        }

        if (Tree is not null && Tree != TreeRepository)
        {
            return $"its tree is '{Tree}', and an agent's is '{TreeRepository}'";
        }

        if (Worktree is not null && Tree is null && State != AgentStates.Deleted)
        {
            return "a release before v0.6.19 made this agent, its worktree one of git's linked worktrees, and no such agent is worked on: take its work out of it with git, "
                + $"remove it by 'git worktree remove', then delete the agent's directory{(WorktreesRoot is null ? string.Empty : $"; its worktree is '{Worktree}' below '{WorktreesRoot}'")}";
        }

        if (ChangesKept == false)
        {
            return "it says its own changes are not kept, which a record says by leaving it out";
        }

        if (Reads)
        {
            if (ChangesKept is not null)
            {
                return "it only reads, and says its own changes are kept";
            }

            // An agent that only reads never moves a base - its tree is brought to the main checkout's HEAD, or to the commit its
            // step names, never rebased - and a record that says a move of one is not the record of such an agent.
            if (Moving is { } to)
            {
                return $"it only reads, and records a move of a base to '{to}'";
            }

            if (MovingWith is not null)
            {
                return "it only reads, and records what a move of a base was told";
            }

            if (MovingRemoved is not null)
            {
                return "it only reads, and records what a move of a base removed";
            }

            if (Mends is not null)
            {
                return "it only reads, and records submodules it may change";
            }

            // Nor does it record a session: deleting it looks for no transcript, so a session it named would be kept by
            // nothing.
            if (Session is { } session)
            {
                return $"it only reads, and records the session '{session}'";
            }

            // Its tree is a repository of its own at its address, made under a worktrees root, and its record names the
            // three together or - written by an older tool, before such an agent had a tree - none of them, nor a base.
            if (Worktree is null)
            {
                if (WorktreesRoot is { } root)
                {
                    return $"it only reads, records no worktree, and records the worktrees root '{root}'";
                }

                if (Tree is { } tree)
                {
                    return $"it only reads, records no worktree, and records its worktree as a '{tree}'";
                }

                if (Base is { } from)
                {
                    return $"it only reads, records no worktree, and records the base '{from}'";
                }
            }
            else
            {
                if (WorktreesRoot is null)
                {
                    return "it only reads, and records a worktree and no worktrees root it was made under";
                }

                if (Worktree != WorktreeAddress.Nested(Orchestrator, Name).Name)
                {
                    return $"its worktree is '{Worktree}', and an agent's is '{WorktreeAddress.Nested(Orchestrator, Name).Name}'";
                }
            }
        }
        else
        {
            // Only the tree of an agent that only reads is ever brought anywhere for a step.
            if (ReadiedFor is { } readied)
            {
                return $"its work is folded, and it records its tree as brought for '{readied.Instance}'";
            }

            if (Worktree is null)
            {
                return "it records no worktree, and an agent whose work is folded has one of its own";
            }

            if (WorktreesRoot is null)
            {
                return "it records no worktrees root, and an agent whose work is folded was made under one";
            }

            if (Worktree != WorktreeAddress.Nested(Orchestrator, Name).Name)
            {
                return $"its worktree is '{Worktree}', and an agent's is '{WorktreeAddress.Nested(Orchestrator, Name).Name}'";
            }
        }

        if ((OrchestrationRules.ModelProblem(Model)
            ?? OrchestrationRules.SessionProblem(Session)
            ?? OrchestrationRules.CommitProblem(Base, "base")
            ?? OrchestrationRules.CommitProblem(Moving, "base's move")
            ?? (WorktreesRoot is { } under ? OrchestrationRules.RelativePathProblem(under, "its worktrees root") : null)) is { } problem)
        {
            return problem;
        }

        if (ReadiedFor?.Problem() is { } readiedFor)
        {
            return $"the step its tree was last brought for: {readiedFor}";
        }

        if (Moving is not null && (Base is null || Moving == Base))
        {
            return $"it records a move of its base to {Moving}, from {(Base is null ? "no base" : "that very commit")}";
        }

        if (MovingWith is not null && (Moving is null || MovingWith.Count == 0 || MovingWith.Any(string.IsNullOrEmpty)))
        {
            return Moving is null
                ? "it records what a move of its base was told, and no move of it"
                : "it records what the move of its base was told as nothing, or with an empty word";
        }

        if (MovingRemoved is not null && (Moving is null || MovingRemoved.Count == 0 || MovingRemoved.Any(string.IsNullOrEmpty)))
        {
            return Moving is null
                ? "it records what a move of its base removed, and no move of it"
                : "it records what the move of its base removed as nothing, or with an empty name";
        }

        if (Mends is not null && (Mends.Count == 0 || Mends.Any(path => OrchestrationRules.RelativePathProblem(path, "a submodule it may change that") is not null)))
        {
            return "it records the submodules it may change as none, or by a path that is not one of its tree";
        }

        return State switch
        {
            AgentStates.Live when Closing is not null || DeletedAt is not null || Abandoned is not null => "it is live, and records a closing or a deletion",
            AgentStates.Closed when Closing is null || Abandoned is null || DeletedAt is not null => "it is closed, and records no closing, or records a deletion",
            AgentStates.Deleted when DeletedAt is null || Abandoned is null => "it is deleted, and records no deletion",
            AgentStates.Closed or AgentStates.Deleted => Closing?.Problem(),
            AgentStates.Live => null,
            _ => $"its state is '{State}', and an agent's is one of {string.Join(", ", AgentStates.All)}",
        };
    }
}

/// <summary>
/// What deleting an agent records the moment before its worktree's removal is asked for: from then on it is never folded
/// again, and deleting it again compares its worktree with <see cref="Held"/> rather than with the main tree.
/// </summary>
public sealed record AgentClosing
{
    /// <summary>When it was closed.</summary>
    public required DateTimeOffset At { get; init; }

    /// <summary>Where its evidence was kept, relative to the agent's directory; empty when its evidence roots held nothing.</summary>
    public required string Evidence { get; init; }

    /// <summary>Which git worktree it was: <see cref="Worktrees.WorktreeStamp"/>, which a new worktree at the same path does not share.</summary>
    public required string Stamp { get; init; }

    /// <summary>Every path it held that the closing weighed, with its digest, or null where it held no file.</summary>
    public required Dictionary<string, string?> Held { get; init; }

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => (Evidence.Length > 0 ? OrchestrationRules.RelativePathProblem(Evidence, "its evidence") : null)
            ?? (Stamp.Length == 0 ? "it records no stamp of the worktree it closed" : null)
            ?? Held.Select(pair => OrchestrationRules.RelativePathProblem(pair.Key, "a path it held") ?? OrchestrationRules.DigestProblem(pair.Value, pair.Key, allowNone: true))
                .FirstOrDefault(problem => problem is not null);
}

/// <summary>
/// What an agent shares with the main tree, path by path: every path handed to it from the main tree's uncommitted
/// state - when it began, was seeded again or was refreshed - and every path a fold of it wrote or removed since, each
/// with what both trees then held. What a fold subtracts, since such a path is the agent's own work only once the agent
/// changes it, and what it weighs the main tree against, since the main tree held the same.
/// </summary>
public sealed record SeedRecord
{
    /// <summary>When it was seeded.</summary>
    public required DateTimeOffset SeededAt { get; init; }

    /// <summary>Whether it was handed nothing, as asked, rather than finding nothing to hand it; never once it shares a path.</summary>
    public required bool Empty { get; init; }

    /// <summary>Every path both trees held a file at, with the digest of that file.</summary>
    public required Dictionary<string, string> Paths { get; init; }

    /// <summary>
    /// The paths of <see cref="Paths"/> whose file could be run - its execute bit set - where the platform has such a bit;
    /// absent on Windows, which has none. A mode is part of what a file is, and the fold compares it with the content.
    /// </summary>
    public List<string>? Executable { get; init; }

    /// <summary>
    /// The paths both trees were left without: a deletion in the main tree's uncommitted state, made in the agent's worktree
    /// too when it was handed over, or a path a fold of it removed from the main tree. Weighed against that absence as a
    /// path of <see cref="Paths"/> is weighed against its file.
    /// </summary>
    public List<string>? Absent { get; init; }

    /// <summary>
    /// Whether handing the agent the main tree's uncommitted state stopped part way as it was made, so its seed names only
    /// what was handed before it stopped: the agent is not whole (<see cref="AgentService.MakingUnfinished"/>) until a seed
    /// finishes the hand-over, which writes it absent. True or absent, so a whole agent's seed says nothing of it.
    /// </summary>
    public bool? HandOverStopped { get; init; }

    /// <summary>Every path it shares with the main tree: each a fold weighs whatever the agent's status says.</summary>
    [JsonIgnore]
    public IEnumerable<string> Weighed => Paths.Keys.Concat(Absent ?? []);

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => HandOverStopped is false ? "it says its hand-over did not stop, which only its absence says"
            : Empty && HandOverStopped is true ? "it was handed nothing, and says handing it over stopped part way"
            : Empty && (Paths.Count > 0 || Absent is { Count: > 0 }) ? "it was handed nothing, and names paths it shares"
            : Executable?.FirstOrDefault(path => !Paths.ContainsKey(path)) is { } stray ? $"'{stray}' is named executable, and it holds no file there"
            : Absent?.FirstOrDefault(Paths.ContainsKey) is { } both ? $"'{both}' is named both as a file and as absent"
            : Absent?.Count != Absent?.Distinct(StringComparer.Ordinal).Count() ? "it names a path absent twice"
            : Paths.Select(pair => OrchestrationRules.RelativePathProblem(pair.Key, "a path it shares") ?? OrchestrationRules.DigestProblem(pair.Value, pair.Key, allowNone: false))
                .Concat((Absent ?? []).Select(path => OrchestrationRules.RelativePathProblem(path, "a path it shares")))
                .FirstOrDefault(problem => problem is not null);
}

/// <summary>
/// The anchor rows an agent's folds applied, each as it declared it when it was applied: what a later fold weighs its rows
/// against, so a row it has not declared anew since is never applied again over a change the registries took meanwhile.
/// </summary>
public sealed record AppliedRowsRecord
{
    /// <summary>Every row applied, as declared then, one for each id.</summary>
    public required List<Anchors.AnchorRowDeclaration> Rows { get; init; }

    /// <summary>
    /// What is wrong with it; null when nothing is. A row named twice, or declared with a status or a priority that does not
    /// read, is no record of a row applied: every one was a row the registries took.
    /// </summary>
    public string? Problem()
    {
        if (Rows.GroupBy(row => row.Id, Anchors.AnchorIdMatch.Comparer).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            return $"it names row '{twice.Key}' {ReportText.Times(twice.Count())}";
        }

        return Rows.FirstOrDefault(row => !Anchors.AnchorStatus.TryParse(row.Status, out _) || (row.Priority is { } band && !Anchors.AnchorPriority.TryNormalize(band, out _))) is { } unread
            ? $"it declares row '{unread.Id}' with status '{unread.Status}' and priority '{unread.Priority}', and one of them is not one"
            : null;
    }
}

/// <summary>
/// The issues an agent filed, changed or closed through its issue tools (<see cref="Flow.FlowIssues"/>): what each call said,
/// in order, and how far its folds took them in. The one source of what the agent does to an issue: its tools and its fold
/// both make the issue's row from it, onto the registries' own as it stands (<see cref="Anchors.ComposedIssue"/>), and no row
/// is written beside it. Kept as a log of its changes, <c>issues.jsonl</c> (<see cref="AgentIssuesChange"/>), so a call costs
/// its own line, however many the agent made.
/// </summary>
/// <param name="Run">The run's name.</param>
/// <param name="Said">What each call said, in order.</param>
/// <param name="Taken">How many of them the agent's folds took in: the first so many.</param>
public sealed record AgentIssuesRecord(string Run, IReadOnlyList<AgentIssueEntry> Said, int Taken = 0) : ILoggedRecord<AgentIssuesRecord, AgentIssuesChange>
{
    /// <summary>The schema the log of its changes says.</summary>
    static int ILoggedRecord<AgentIssuesRecord, AgentIssuesChange>.LogSchema => 1;

    /// <summary>The record of an agent that said nothing of an issue.</summary>
    /// <param name="run">The run's name.</param>
    public static AgentIssuesRecord Begun(string run) => new(run, RecordEntries<AgentIssueEntry>.None());

    /// <summary>The record with <paramref name="line"/> taken in.</summary>
    /// <param name="line">The change.</param>
    public AgentIssuesRecord With(AgentIssuesChange line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return this with { Said = RecordEntries<AgentIssueEntry>.Over(Said).With([], line.Put), Taken = line.Taken ?? Taken };
    }

    /// <summary>All of it as one change; null where it holds nothing.</summary>
    public AgentIssuesChange? Whole() => Said.Count == 0 ? null : new(Said) { Taken = Taken };

    /// <summary>What no fold took in yet, each issue's in the order it was said, the issues in the order first named.</summary>
    internal IEnumerable<IGrouping<string, AgentIssueEntry>> Untaken() => Said.Skip(Taken).GroupBy(entry => entry.Issue, Anchors.AnchorIdMatch.Comparer);
}

/// <summary>One change of an agent's issues, as a line of its <c>issues.jsonl</c> holds it.</summary>
/// <param name="Put">What a call said.</param>
public sealed record AgentIssuesChange(IReadOnlyList<AgentIssueEntry> Put) : ILoggedLine<AgentIssuesRecord>
{
    /// <summary>How many of all that was said a fold has taken in now; null where the change is of no fold.</summary>
    public int? Taken { get; init; }

    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds; null where it may: each call follows the last one
    /// said, and a fold takes in no less than the folds before it and no more than was said.
    /// </summary>
    /// <param name="file">The record as the changes before this one left it.</param>
    public string? Problem(AgentIssuesRecord file)
        => Put.Count == 0 && Taken is null ? "it makes and changes nothing"
            : Put.Where((entry, index) => entry.N != file.Said.Count + index + 1).FirstOrDefault() is { } stray
                ? $"it says call {stray.N.ToString(CultureInfo.InvariantCulture)} of issue '{stray.Issue}' after call {file.Said.Count.ToString(CultureInfo.InvariantCulture)}"
            : Taken is { } taken && (taken < file.Taken || taken > file.Said.Count + Put.Count)
                ? $"it takes in {taken.ToString(CultureInfo.InvariantCulture)} of {(file.Said.Count + Put.Count).ToString(CultureInfo.InvariantCulture)} calls, and {file.Taken.ToString(CultureInfo.InvariantCulture)} were taken in before"
                : null;
}

/// <summary>What one call said of one issue.</summary>
/// <param name="N">Its place among the agent's calls, from 1.</param>
/// <param name="Issue">The issue's id.</param>
/// <param name="Said">What it said.</param>
public sealed record AgentIssueEntry(int N, string Issue, Agents.AgentIssueSaid Said) : IRecordEntry
{
    /// <summary>The entry's id in the record: its place.</summary>
    string IRecordEntry.Id => N.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The rules every orchestration record's values are held to, each spelt once.</summary>
public static partial class OrchestrationRules
{
    /// <summary>What is wrong with an orchestrator's or an agent's name: the worktree name rule, as each names a directory.</summary>
    /// <param name="name">The name.</param>
    public static string? NameProblem(string? name)
        => WorktreeName.ValidateFormat(name).TryGetName(out _, out var error) ? null : error;

    /// <summary>
    /// What is wrong with the first of <paramref name="paths"/> that could name nothing in the tree - each relative to it,
    /// a trailing separator allowed - naming <paramref name="what"/>; null where every one could.
    /// </summary>
    /// <param name="paths">Paths as a command was given them.</param>
    /// <param name="what">What they are, as a refusal names them.</param>
    public static string? PathsProblem(IReadOnlyList<string> paths, string what)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return paths.Select(path => RelativePathProblem(path.TrimEnd('/', '\\'), what)).FirstOrDefault(problem => problem is not null);
    }

    /// <summary>
    /// What is wrong where one path is named with two options that say different things of it, whichever command takes
    /// them - each option given with the paths named with it, and what it does to a path, to follow "a path is" - or null
    /// where none is.
    /// </summary>
    /// <param name="options">Each option, the paths named with it as they were typed, and what it does to a path.</param>
    public static string? NamedTwiceProblem(params (string Option, IReadOnlyList<string> Paths, string Does)[] options)
    {
        ArgumentNullException.ThrowIfNull(options);

        for (var first = 0; first < options.Length; first++)
        {
            for (var second = first + 1; second < options.Length; second++)
            {
                var named = options[second].Paths.Select(PathPatterns.Normalize).ToHashSet(StringComparer.Ordinal);

                if (options[first].Paths.Select(PathPatterns.Normalize).FirstOrDefault(named.Contains) is { } path)
                {
                    return $"'{path}' is named with both {options[first].Option} and {options[second].Option}: a path is {options[first].Does}, or "
                        + $"{options[second].Does}, never both.";
                }
            }
        }

        return null;
    }

    /// <summary>The letter every agent a run makes is named with, before its number: <c>a1</c>, <c>a2</c> and up.</summary>
    public const string GeneratedAgentPrefix = "a";

    /// <summary>
    /// The longest name a run that may name <paramref name="mostAgents"/> agents gives one: the letter and the digits of that
    /// bound. Each agent is named by one step instance and numbered one past the highest number given before, from 1, so no
    /// run numbers one past the most it may name - but a run whose own name is one of those, which its agents pass over
    /// (<see cref="AgentNames"/>), and so numbers one more.
    /// </summary>
    /// <param name="mostAgents">The most agents the run may name (<see cref="Flow.FlowInstanceCaps.MostAgents"/>).</param>
    /// <param name="orchestrator">The run's name; null where the answer is to hold for a run of any name.</param>
    public static int LongestGeneratedAgentName(long mostAgents, string? orchestrator = null)
    {
        var most = Math.Max(mostAgents, 1);
        var passes = orchestrator is null || (NumberOf(orchestrator) is { } own && own <= most);

        return GeneratedAgentPrefix.Length + (passes ? most + 1 : most).ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
    }

    /// <summary>
    /// The names a run has given its agents or holds - the names its steps' records hold, those the session gave and its
    /// agent directories - as what decides the next: <see cref="GeneratedAgentPrefix"/> and one past the highest number any
    /// of them carries, so a name is never given twice, a deleted agent's included. Names of another shape are no number, and
    /// count for none, a number too large to give among them. The orchestrator's own name is no agent's
    /// (<see cref="AgentNameProblem"/>), so where it is one of these it is passed over and the number after it given - it alone,
    /// raising nothing, so a run named <c>a900</c> begins at <c>a1</c> all the same, in every session alike. One step for each
    /// name taken, however many were before it.
    /// </summary>
    /// <param name="orchestrator">The orchestrator's name; null for a run held in memory with none.</param>
    public sealed class AgentNames(string? orchestrator)
    {
        private readonly long? _own = orchestrator is null ? null : NumberOf(orchestrator);
        private long _highest;

        /// <summary>The name that follows every one taken, the orchestrator's own passed over.</summary>
        public string Following => GeneratedAgentPrefix + (_highest + 1 == _own ? _highest + 2 : _highest + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Takes <paramref name="name"/>, one the run gave or holds.</summary>
        /// <param name="name">The name.</param>
        public void Take(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            Work.Step();

            if (NumberOf(name) is { } number and < long.MaxValue)
            {
                _highest = Math.Max(_highest, number);
            }
        }

        /// <summary>Gives the name that follows every one taken, which is taken with them.</summary>
        public string Give()
        {
            var name = Following;
            Take(name);
            return name;
        }
    }

    /// <summary>
    /// The order agents' names go in where a run takes its agents in turn: the names it gives, <see cref="GeneratedAgentPrefix"/>
    /// and a number, by that number - <c>a2</c> before <c>a10</c> - and every other name after them, as ordinal text orders it.
    /// </summary>
    public static IComparer<string> AgentNameOrder { get; } = Comparer<string>.Create((one, other) =>
        (NumberOf(one), NumberOf(other)) switch
        {
            ({ } first, { } second) when first != second => first.CompareTo(second),
            ({ }, null) => -1,
            (null, { }) => 1,
            _ => string.CompareOrdinal(one, other),
        });

    /// <summary>The number a name the run gave carries after <see cref="GeneratedAgentPrefix"/>; null for a name of another shape.</summary>
    private static long? NumberOf(string name)
        => name.Length > GeneratedAgentPrefix.Length
            && name.StartsWith(GeneratedAgentPrefix, StringComparison.Ordinal)
            && name[GeneratedAgentPrefix.Length] != '0'
            && name.Skip(GeneratedAgentPrefix.Length).All(char.IsAsciiDigit)
            && long.TryParse(name.AsSpan(GeneratedAgentPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? number
                : null;

    /// <summary>What is wrong with an agent's name beside its orchestrator's: never the same, since the two would share a log and a plans directory.</summary>
    /// <param name="orchestrator">The orchestrator's name.</param>
    /// <param name="agent">The agent's name.</param>
    public static string? AgentNameProblem(string orchestrator, string agent)
        => string.Equals(orchestrator, agent, StringComparison.Ordinal)
            ? $"'{agent}' names the orchestrator itself: an agent is never named as its orchestrator, whose log and plans it would share"
            : null;

    /// <summary>
    /// The agents of <paramref name="orchestrator"/> that count against its limit, by name: every one not deleted - a closed
    /// agent's worktree may still be there, and one whose record does not read may have one - and every one whose worktree git
    /// lists, record or not. A folder that holds no record names no agent and counts as none
    /// (<see cref="AgentEntry.Unrecorded"/>). An agent that only
    /// reads is none of these, its tree listed or not: the limit is a limit on the worktrees whose work is folded, and its
    /// tree is scratch the engine makes and discards as it needs.
    /// </summary>
    /// <param name="orchestrator">The orchestrator's name.</param>
    /// <param name="agents">Its agents' directories, each with its record where it reads.</param>
    /// <param name="worktrees">The worktrees git lists, by address.</param>
    public static IReadOnlyList<string> OpenAgents(string orchestrator, IEnumerable<AgentEntry> agents, IEnumerable<string> worktrees)
        => OpenAgents(agents, worktrees.Select(worktree => WorktreeAddress.AgentOf(orchestrator, worktree)).OfType<string>());

    /// <summary>
    /// <see cref="OpenAgents(string, IEnumerable{AgentEntry}, IEnumerable{string})"/> over the agents the orchestrator's
    /// listed worktrees name, read already (<see cref="WorktreeAddress.AgentsByOrchestrator"/>), so a reader of many
    /// orchestrators reads each address once.
    /// </summary>
    /// <param name="agents">Its agents' directories, each with its record where it reads.</param>
    /// <param name="worktreeAgents">The agents of the orchestrator whose worktrees git lists, by name.</param>
    public static IReadOnlyList<string> OpenAgents(IEnumerable<AgentEntry> agents, IEnumerable<string> worktreeAgents)
    {
        var entries = agents.ToList();
        var reading = entries.Where(entry => entry.Record is { Reads: true }).Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);

        return [.. entries
            .Where(entry => entry is { Unrecorded: false, Record: not { State: AgentStates.Deleted } } && !reading.Contains(entry.Name))
            .Select(entry => entry.Name)
            .Concat(worktreeAgents.Where(agent => !reading.Contains(agent)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The worktrees git lists for an orchestrator's agents that name no agent directory of it, each as it was listed: its
    /// agents' names made a set once, and its worktrees gone over once, so a listing costs its agents and its worktrees,
    /// never their product.
    /// </summary>
    /// <typeparam name="T">How each worktree was listed.</typeparam>
    /// <param name="agents">Its agents' directories, each with its record where it reads.</param>
    /// <param name="trees">Its listed worktrees, each with the agent its address names.</param>
    public static IReadOnlyList<T> WithNoAgent<T>(IEnumerable<AgentEntry> agents, IEnumerable<(string Agent, T Listed)> trees)
    {
        var named = agents.Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        return [.. trees.Where(tree => !named.Contains(tree.Agent)).Select(tree => tree.Listed)];
    }

    /// <summary>
    /// Whose trees <paramref name="orchestrator"/>'s deletion takes, and which worktrees below its directory stand in its way:
    /// every live agent that only reads, as the records name it, its tree below or gone already - a host may keep a copy of one
    /// gone, which the deletion takes too - and every tree below that is none of theirs is left. The agents are gone over once,
    /// each live reader's tree address made as it is met, and the worktrees below once, each told a reader's or left as it
    /// comes, so the deletion costs its agents and its worktrees, never their product.
    /// </summary>
    /// <param name="orchestrator">The orchestrator's name.</param>
    /// <param name="agents">Its agents' directories, each with its record where it reads.</param>
    /// <param name="below">The worktrees git records below its directory, by address.</param>
    public static (IReadOnlyList<AgentRecord> Readers, IReadOnlyList<string> Left) TreesBelow(string orchestrator, IEnumerable<AgentEntry> agents, IReadOnlyList<string> below)
    {
        List<AgentRecord> readers = [.. agents.Select(agent => agent.Record).OfType<AgentRecord>().Where(record => record is { Reads: true, State: AgentStates.Live })];
        var theirs = readers.Select(reader => WorktreeAddress.Nested(orchestrator, reader.Name).Name).ToHashSet(StringComparer.Ordinal);

        return (readers, [.. below.Where(worktree => !theirs.Contains(worktree))]);
    }

    /// <summary>What is wrong with the most agents an orchestrator allows with a worktree at once: at least one.</summary>
    /// <param name="parallel">The number, or null where none is given.</param>
    public static string? ParallelProblem(int? parallel)
        => parallel is < 1 ? $"parallel is {parallel}: at least one agent must be allowed at once" : null;

    /// <summary>
    /// What is wrong with a model's name: at least one character, each printable and none a space, as a model's id is
    /// written. A provider's ids are its own, so a name of any length is taken and kept whole: no count of characters is
    /// what makes one a model's name.
    /// </summary>
    /// <param name="model">The model.</param>
    public static string? ModelProblem(string? model)
        => model is not null && ModelPattern.IsMatch(model)
            ? null
            : $"'{model}' is not a model's name: printable characters with no space";

    /// <summary>
    /// What is wrong with a Claude session's id - a session's, or a subagent's: letters, digits, hyphens and underscores,
    /// never beginning with a hyphen or an underscore, of any length. It names a transcript's file, so it can never name a
    /// path; how long that file's name may be is the file system's that holds the file Claude made, never the record's.
    /// </summary>
    /// <param name="session">The id, or null where none is recorded.</param>
    public static string? SessionProblem(string? session)
        => session is null || SessionPattern.IsMatch(session)
            ? null
            : $"'{session}' is not a Claude session's id: letters, digits, hyphens and underscores, beginning with a letter or a digit";

    /// <summary>
    /// Whether <paramref name="id"/> is an id git gives an object - a commit's, a blob's - whole, as the one owner of its
    /// shape tells one (<see cref="Git.GitObjectId.IsWhole"/>).
    /// </summary>
    /// <param name="id">The id.</param>
    public static bool IsObjectId(string? id) => Git.GitObjectId.IsWhole(id);

    /// <summary>Whether <paramref name="digest"/> is a SHA-256 digest, as the one owner of its shape spells one (<see cref="FileContentHash.Spells"/>).</summary>
    /// <param name="digest">The digest.</param>
    public static bool IsDigest(string? digest) => digest is not null && FileContentHash.Spells(digest);

    /// <summary>
    /// The place, from 1, a record's id a run numbers says - what its kind's ids begin with, then the place written plain: 3
    /// of a question's <c>q3</c>, a fold's <c>f3</c> and a pre-existing issue's <c>pe-3</c>; null where
    /// <paramref name="id"/> is no id of that kind.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="prefix">What the kind's ids begin with.</param>
    public static int? PlaceOf(string? id, string prefix)
        => id is not null
            && id.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(id.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n > 0
            && string.Equals(id, Numbered(prefix, n), StringComparison.Ordinal)
                ? n
                : null;

    /// <summary>Whether <paramref name="id"/> is a record's id a run numbers, of the kind whose ids begin with <paramref name="prefix"/> (<see cref="PlaceOf"/>).</summary>
    /// <param name="id">The id.</param>
    /// <param name="prefix">What the kind's ids begin with.</param>
    public static bool IsNumbered(string? id, string prefix) => PlaceOf(id, prefix) is not null;

    /// <summary>The <paramref name="n"/>-th id of the kind whose ids begin with <paramref name="prefix"/>, as <see cref="PlaceOf"/> reads one.</summary>
    /// <param name="prefix">What the kind's ids begin with.</param>
    /// <param name="n">Its place, from 1.</param>
    public static string Numbered(string prefix, int n) => $"{prefix}{n.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>What is wrong with a commit's id; null where it is one, or where none is recorded.</summary>
    /// <param name="commit">The id.</param>
    /// <param name="what">What it is, for the reason.</param>
    public static string? CommitProblem(string? commit, string what)
        => commit is null || IsObjectId(commit) ? null : $"its {what}, '{commit}', is not a commit's id";

    /// <summary>What is wrong with a SHA-256 digest; null where it is one, or, where <paramref name="allowNone"/>, where it is null.</summary>
    /// <param name="digest">The digest.</param>
    /// <param name="path">The path it is of, for the reason.</param>
    /// <param name="allowNone">Whether null - no file there - is allowed.</param>
    public static string? DigestProblem(string? digest, string path, bool allowNone)
        => digest is null ? (allowNone ? null : $"'{path}' has no digest")
            : IsDigest(digest) ? null
            : $"'{path}' has '{digest}', which is not a SHA-256 digest";

    /// <summary>
    /// What is wrong with a path relative to a tree, as records keep one - a name git gave, spelt with forward slashes:
    /// never rooted on any platform (<see cref="PlatformPaths.IsRootedOnAnyPlatform"/>), and no empty, <c>.</c> or
    /// <c>..</c> part, whichever slash parts it. Anything else a name on Linux may hold, a colon or a backslash among it,
    /// is kept. Asked of the path as given, before anything tidies it.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="what">What it is, for the reason.</param>
    public static string? RelativePathProblem(string path, string what)
        => string.IsNullOrEmpty(path) || path.Contains('\0', StringComparison.Ordinal) || PlatformPaths.IsRootedOnAnyPlatform(path)
            || PlatformPaths.ClimbsOut(path)
            || path.Split('/', '\\').Any(part => part is "" or ".")
            ? $"{what}, '{path}', is not a path relative to the tree, spelt with forward slashes"
            : null;

    /// <summary>A model's name: printable characters, none a space, as many as it has.</summary>
    private static readonly Regex ModelPattern = LinearRegex.Compile(@"^[\x21-\x7E]+\z");

    /// <summary>A Claude session's id: a letter or a digit, then letters, digits, hyphens and underscores, as many as it has.</summary>
    private static readonly Regex SessionPattern = LinearRegex.Compile(@"^[A-Za-z0-9][A-Za-z0-9_-]*\z");
}
