using DssHarness.Core.Agents;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One work item of a run as a person looks at it: what it is to do, how far it came and what worked on it.</summary>
/// <param name="Named">The item, by its name, with what it was planned to do.</param>
/// <param name="State">
/// How it stands: the state of the instance that carries it now, by its record's word (<see cref="FlowInstanceState"/>); null for
/// one planned and not begun.
/// </param>
/// <param name="Steps">Its steps that began, each once, in the order they did, then those that have not, in the order the run made them.</param>
/// <param name="Agents">Each agent whose work is the item's: those made for it to write its code, never one a review made to read it.</param>
/// <param name="Folded">Whether a fold of its work ended done, so some of its work at least is in the main tree.</param>
public sealed record ItemView(FlowNamedItem Named, string? State, IReadOnlyList<ItemViewStep> Steps, IReadOnlyList<string> Agents, bool Folded)
{
    /// <summary>Whether it ended: nothing more of it runs unless a round, an update or a person opens it again.</summary>
    public bool Ended { get; init; }
}

/// <summary>One step of a work item.</summary>
/// <param name="Record">Its record.</param>
/// <param name="Spelling">Its instance's whole spelling, as every answer of the run names it.</param>
/// <param name="Writes">Whether an agent that writes the item's code works in it - its builder, a rework, a repair - rather than a review or a machine step.</param>
public sealed record ItemViewStep(FlowStepRecord Record, string Spelling, bool Writes);

/// <summary>What one line of a work item's transcript is.</summary>
public enum ItemToldKind
{
    /// <summary>A step begins, or the transcript goes on with another: what follows is of it.</summary>
    Step,

    /// <summary>A message the harness gave the agent.</summary>
    Asked,

    /// <summary>What the agent said.</summary>
    Said,

    /// <summary>What the agent thought, as far as its client gives it.</summary>
    Thinking,

    /// <summary>A tool call: what it asked, how it ended and how long it took.</summary>
    Call,

    /// <summary>A tool call that wrote files of the item's tree.</summary>
    Edit,

    /// <summary>How far a tool call under way is: told of one with no answer yet, and no part of what a later reading goes on from.</summary>
    Progress,

    /// <summary>Something that happened to the work: a retry, another model, a refusal, an answer sent back.</summary>
    Note,

    /// <summary>A step that began ended: how, and why where its record says so.</summary>
    Ended,
}

/// <summary>One thing a work item's transcript tells.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Step">The step it is of, by its whole spelling.</param>
/// <param name="Text">Its words, whole.</param>
/// <param name="At">When it happened; null where its record does not say.</param>
public sealed record ItemTold(ItemToldKind Kind, string Step, string Text, DateTimeOffset? At)
{
    /// <summary>A call's or an edit's: the call as the stream holds it, its input and its answer whole; null for every other.</summary>
    public ToolCallFinished? Call { get; init; }

    /// <summary>A progress': the newest state of the call; null for every other.</summary>
    public ToolCallProgressed? Progress { get; init; }

    /// <summary>A call's, an edit's or a progress': the tool, as the runtime names it (<see cref="AgentStreamCalls.ToolOf"/>).</summary>
    public string? Tool { get; init; }

    /// <summary>An edit's: the paths it named.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];
}

/// <summary>A part of a work item's transcript.</summary>
/// <param name="Told">What it tells, in order.</param>
/// <param name="Next">Where the next reading goes on from, over every step of the item at once; null for an item that has not begun.</param>
/// <param name="More">Whether more stood there as it was read.</param>
public sealed record ItemTranscriptPart(IReadOnlyList<ItemTold> Told, string? Next, bool More);

/// <summary>One file a work item changed itself.</summary>
/// <param name="Path">The file.</param>
/// <param name="Change">What became of it (<see cref="Codebase.CodeChanges"/>).</param>
/// <param name="Agent">The agent whose change it is.</param>
/// <param name="Fold">The entry of the run's ledger that took the change into the main tree; null where some of it is in the agent's worktree alone.</param>
public sealed record ItemCodeFile(string Path, string Change, string Agent, string? Fold);

/// <summary>The code of a work item so far: what it changed itself, folded and not, never what others did in the tree it works in.</summary>
/// <param name="Files">Each file, once for each stretch of its change: a file a later fold or a rework changed on from where the one before it left it is one.</param>
/// <param name="Doubts">What of it could not be told, each with why.</param>
public sealed record ItemCode(IReadOnlyList<ItemCodeFile> Files, IReadOnlyList<ItemDoubt> Doubts)
{
    /// <summary>
    /// Each agent of the item deleted with nothing more of it folded, as its record says (<see cref="AgentRecord.Abandoned"/>):
    /// whatever it had not folded went with it. No doubt of the change, which stands in no tree any more: said to a person alone.
    /// </summary>
    public IReadOnlyList<string> Dropped { get; init; } = [];
}

/// <summary>A part of the diff of a work item's code.</summary>
/// <param name="File">The one file asked for; null for every one.</param>
/// <param name="Lines">Its lines, as git words a diff, secrets masked.</param>
/// <param name="Next">Where the next reading goes on from.</param>
/// <param name="More">Whether there are lines past them.</param>
public sealed record ItemDiffPart(string? File, IReadOnlyList<string> Lines, string Next, bool More);
