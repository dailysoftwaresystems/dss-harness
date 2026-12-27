using DssHarness.Core.Execution;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>How much of a tree a step holds while it runs, as the engine names it.</summary>
/// <remarks>
/// The lattice is the run lock's own: write takes the tree whole and excludes everything on it; run and read are shared,
/// run under the one fixed variant <c>run</c> (leg steps on one tree are serialized) and read under a variant of its own
/// (readers coexist), so a reader and a runner share a tree and a fold waits behind both. The strings the step types'
/// table holds are this class's source: it reads them and never repeats what they say.
/// </remarks>
public enum FlowClaimKind
{
    /// <summary>The tree, taken whole: nothing else runs, reads or writes on it while this stands.</summary>
    Write,

    /// <summary>The tree shared with readers and with the other runners under the same variant: a build, a test, a run or a sweep.</summary>
    Run,

    /// <summary>The tree shared with runners and with the other readers: a reviewer or an orient, which change nothing.</summary>
    Read,
}

/// <summary>One tree a step holds while it runs, and how much of it.</summary>
/// <param name="Tree">Which tree: the main tree, or the agent's a step's <c>in</c> or <c>of</c> names.</param>
/// <param name="Kind">How much of it.</param>
public sealed record FlowClaim(string Tree, FlowClaimKind Kind)
{
    /// <summary>
    /// Whether this claim and <paramref name="other"/> cannot stand at once: the run lock's lattice. Write takes the
    /// tree whole and excludes everything on it; run and read are shared variants - run under the one fixed variant
    /// <c>run</c>, so leg steps on one tree are serialized, and read under a variant of its own, so readers coexist -
    /// and two shares conflict only where they are the same variant, so readers and runners share a tree, and a fold
    /// waits behind both.
    /// </summary>
    /// <param name="other">The other claim.</param>
    public bool Conflicts(FlowClaim other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return string.Equals(Tree, other.Tree, StringComparison.Ordinal) && FlowClaims.Meets(Kind, FlowClaims.LevelOf(other.Kind));
    }
}

/// <summary>
/// How much of one tree is held in all, by everything that holds some of it at once: each level meets every claim the one
/// before it does, and more, so the highest of what the claims on a tree take says all that they keep out
/// (<see cref="FlowClaims.Meets"/>).
/// </summary>
internal enum FlowTreeLevel
{
    /// <summary>Nothing holds any of it.</summary>
    Free,

    /// <summary>Readers hold it, and no runner: a claim to write it meets them.</summary>
    Read,

    /// <summary>A runner holds it, whatever reads it beside: a claim to run on it meets that too.</summary>
    Run,

    /// <summary>It is held whole: every claim meets that.</summary>
    Write,
}

/// <summary>
/// The claims a step holds on trees while it runs, read from the strings the step types' table carries
/// (<see cref="WorkflowStepTypes.StepType.ClaimsOf"/>) - the one place that says what a type holds - and from whether
/// a <c>run</c> step's runner writes the tree, which the runner's own facts say and the definition's check holds to
/// its place.
/// </summary>
public static class FlowClaims
{
    /// <summary>The main tree, as a claim names it.</summary>
    public const string Main = "main";

    /// <summary>How much of its tree a claim of <paramref name="kind"/> takes.</summary>
    /// <param name="kind">The claim's kind.</param>
    internal static FlowTreeLevel LevelOf(FlowClaimKind kind) => kind switch
    {
        FlowClaimKind.Read => FlowTreeLevel.Read,
        FlowClaimKind.Run => FlowTreeLevel.Run,
        _ => FlowTreeLevel.Write,
    };

    /// <summary>
    /// Whether a claim of <paramref name="kind"/> cannot stand beside what is held of its tree at <paramref name="held"/>: the
    /// one rule of which claims share a tree. A read meets what writes alone, a run what runs and what writes, and a write
    /// anything held at all.
    /// </summary>
    /// <param name="kind">The claim's kind.</param>
    /// <param name="held">How much of the tree is held in all.</param>
    internal static bool Meets(FlowClaimKind kind, FlowTreeLevel held) => held >= kind switch
    {
        FlowClaimKind.Read => FlowTreeLevel.Write,
        FlowClaimKind.Run => FlowTreeLevel.Run,
        _ => FlowTreeLevel.Read,
    };

    /// <summary>
    /// The claims <paramref name="step"/> holds while it runs: each string its type's table carries, read for the tree
    /// it names - the main tree, or the tree of the agent the step's <c>in</c> or <c>of</c> names - and the forge's
    /// remote for a push and a pull request. A <c>run</c> step whose runner writes the tree holds <em>write</em> on it
    /// and not run. A reason step that only reads holds read on the main tree - none where its <c>commit</c> names the commit its tree is
    /// brought to, which the main tree never changes, and none where it writes, in the tree its <c>in</c>, or that of the step whose
    /// work it goes on with, names - and write on the tree of the agent it works in, whatever
    /// its access - the agent its <c>in</c> names, the engine's own read-only one it was given, or the one of the step whose
    /// work it goes on with - since its start brings an agent that only reads to the main checkout's HEAD and its work
    /// writes the tree; a reading step that begins work of its own claims nothing of that agent's tree where it is
    /// admitted, for the agent is its own and named only as the step starts, and holds write on it from that moment - the
    /// claims read again for the agent named - so what its attempt holds, and keeps held past its end while its runner
    /// still works, names the tree. A string the cases do not name holds nothing.
    /// </summary>
    /// <param name="step">The step as it was declared.</param>
    /// <param name="runners">What the engine asks of the runners a workflow names.</param>
    /// <param name="agent">
    /// The agent the step works in or acts on, as the run resolved it: the one that step's instance of the create-agent
    /// its <c>in</c> or <c>of</c> names made, so each item of a <c>forEach</c> claims its own agent's tree and never a
    /// sibling's; for a reason step, the engine's own read-only agent it was given, or the agent of the step whose work it
    /// goes on with - where that is a reading step that goes on with its own work, whose every visit works in one agent,
    /// that agent named by the declaration, made yet or not. Null where the step names none, or the run has made or named
    /// none for it yet - the name the step wrote is then the tree, which is one tree for every instance that names it. For
    /// a step of targets (<see cref="WorkflowStep.WorksOnTargets"/>), the target whose turn it is: its tree alone is the
    /// step's, never the main tree for it, and none where no target is left.
    /// </param>
    public static IReadOnlyList<FlowClaim> Of(WorkflowStep step, IFlowRunnerFacts runners, string? agent = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(runners);

        var writesTree = step.Type == "run" && step.Runner is { } runner && runners.WritesTree(runner);
        var tree = step.WorksOnTargets ? agent : step.AgentStep is not { } named ? Main : agent ?? named;
        var claims = new List<FlowClaim>();

        foreach (var held in TypeOf(step)?.ClaimsOf ?? [])
        {
            switch (held)
            {
                case "read main where it only reads and names no commit" when step.Commit is null && step.In is null:
                    // A step that names the commit its tree is reads nothing of the main tree, and one that writes works in a
                    // tree a create-agent step made, which its start brings nothing of the main tree to: a fold goes on beside
                    // each. An agent that only reads, at no commit named, has the main checkout beside its own tree.
                    claims.Add(new(Main, FlowClaimKind.Read));
                    break;
                case "read main":
                    claims.Add(new(Main, FlowClaimKind.Read));
                    break;
                case "read the agent's tree where in names one" when step.In is not null && tree is not null:
                    claims.Add(new(tree, FlowClaimKind.Read));
                    break;
                case "write main":
                    claims.Add(new(Main, FlowClaimKind.Write));
                    break;
                case "run(tree)" when !writesTree && tree is not null:
                    claims.Add(new(tree, FlowClaimKind.Run));
                    break;
                case "run(tree) where base names no commit" when string.IsNullOrEmpty(step.Base) && tree is not null:
                    // A sweep whose base names a commit runs on a copy of its own, made and taken away under the main
                    // tree's lock: it holds nothing of any tree, so no fold and no other sweep waits for it.
                    claims.Add(new(tree, FlowClaimKind.Run));
                    break;
                case "write(tree) where its runner says writesTree" when writesTree && tree is not null:
                    claims.Add(new(tree, FlowClaimKind.Write));
                    break;
                case "write the agent's tree" or "write its target" when tree is not null:
                    claims.Add(new(tree, FlowClaimKind.Write));
                    break;
                case "write the tree of the agent it works in" when (agent ?? step.In) is { } worksIn:
                    // Whatever its access: a writer's work is in that tree, and the start of a step that works as an agent
                    // that only reads brings the agent's tree to the main checkout's HEAD - whatever another step wrote
                    // there discarded - and its work writes it as its scratch. So no two steps ever work in one agent's
                    // tree at once: two that go on with one reading step's work wait for each other.
                    claims.Add(new(worksIn, FlowClaimKind.Write));
                    break;
                case "the remote resource":
                    // A push and a pull request hold the forge's remote between them, one at a time: a claim of its
                    // own, named apart from every tree.
                    claims.Add(new("the remote", FlowClaimKind.Write));
                    break;
                default:
                    // A string the cases above do not name - a conditional one whose condition does not hold - holds
                    // nothing.
                    break;
            }
        }

        return claims;
    }

    /// <summary>
    /// The claims an asking of the run's advisor holds until the loop has read its end (<c>Advising.Ended</c>) or let it go: read on the tree of the agent the asking step
    /// works in, where the advice works and which it only reads - so no step's start brings that tree elsewhere, and no
    /// step writes it, under the advice, while every step that only shares it runs beside - and nothing where the asking
    /// step works in no agent, the advice then reading a copy of the main tree's HEAD (<see cref="AdvisorCopies"/>) - but read on
    /// the main tree where that step is a <c>commit</c> (<see cref="AdvisedOnMain"/>). The asking step holds nothing while it
    /// waits on its question, the advice's claim apart.
    /// </summary>
    /// <param name="tree">
    /// The tree of the agent the asking step works in, as the step's own claims name it - by the declaration, for a reading
    /// step that goes on with its own work; null where it works in none.
    /// </param>
    /// <param name="type">The asking step's type; null for the run's own question.</param>
    public static IReadOnlyList<FlowClaim> OfAdvice(string? tree, string? type)
        => tree is not null ? [new(tree, FlowClaimKind.Read)] : AdvisedOnMain(type) ? [new(Main, FlowClaimKind.Read)] : [];

    /// <summary>
    /// Whether the advisor asked by a step of <paramref name="type"/> that works in no agent's tree reads the live main
    /// checkout: a <c>commit</c> step's question is about the very change that is in no commit yet, and no other's is.
    /// </summary>
    /// <param name="type">The step's type; null for the run's own question.</param>
    internal static bool AdvisedOnMain(string? type) => type == "commit";

    /// <summary>The step's type, where it names one.</summary>
    private static WorkflowStepTypes.StepType? TypeOf(WorkflowStep step)
        => step.Type is null ? null : WorkflowStepTypes.Find(step.Type);
}

/// <summary>
/// What the engine asks of the runners a workflow names, before any step runs: whether a <c>run</c> step's runner
/// writes the tree, which changes the claim the step holds on it. The definition's own check reads the same fact of the
/// configuration; the engine reads it here, at admission, from the one seam a front end can back with the
/// configuration's own runners.
/// </summary>
public interface IFlowRunnerFacts
{
    /// <summary>
    /// Whether a run of the runner <paramref name="runner"/> writes the tree it works in (<c>writesTree</c>): the runner
    /// says so, or a runner its run checks name does.
    /// </summary>
    /// <param name="runner">A runner's name, as a <c>run</c> step names it.</param>
    bool WritesTree(string runner);

    /// <summary>The room on the disk for the worktrees of the run's agents; null where nothing asks for any.</summary>
    Worktrees.IAgentTreeRoom? TreeRoom => null;

    /// <summary>Whether the repository keeps issues for later, where an agent of the run files them (<see cref="FlowIssues"/>).</summary>
    bool KeepsIssues => false;

    /// <summary>The issues earlier runs of the repository kept with what a person, or the configuration, decided of each, as their records stand now.</summary>
    IReadOnlyList<FlowEarlierIssue> EarlierIssues() => [];

    /// <summary>The one of <see cref="EarlierIssues"/> that <paramref name="id"/> names (<see cref="FlowEarlierIssue.Id"/>), of the one run it names; null where none does.</summary>
    /// <param name="id">The id.</param>
    FlowEarlierIssue? EarlierIssue(string id) => EarlierIssues().FirstOrDefault(earlier => earlier.Id == id);
}

/// <summary>
/// The runner facts of one run, read from the configuration it runs under: a run of a runner writes the tree where
/// <see cref="Configuration.HarnessConfig.WritingRunners"/> names any - the one answer the <c>run</c> step's runner works
/// in place by, and the definition's check refuses on the main tree.
/// </summary>
/// <param name="config">The configuration the run runs under.</param>
/// <param name="earlier">Reads what earlier runs decided of the issues they met; null where nothing of them is read.</param>
/// <param name="treeRoom">The room for the run's worktrees; null where nothing asks for any.</param>
public sealed class ConfiguredRunnerFacts(Configuration.HarnessConfig config, FlowEarlierIssues? earlier = null, Worktrees.IAgentTreeRoom? treeRoom = null) : IFlowRunnerFacts
{
    /// <inheritdoc/>
    public Worktrees.IAgentTreeRoom? TreeRoom => treeRoom;

    /// <inheritdoc/>
    public bool WritesTree(string runner) => config.WritingRunners(runner).Count > 0;

    /// <inheritdoc/>
    public bool KeepsIssues => Anchors.AnchorCitationService.RootsOf(config.Anchors).Count > 0;

    /// <inheritdoc/>
    public IReadOnlyList<FlowEarlierIssue> EarlierIssues() => earlier?.All() ?? [];

    /// <inheritdoc/>
    public FlowEarlierIssue? EarlierIssue(string id) => earlier?.Named(id);
}
