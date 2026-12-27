namespace DssHarness.Core.Agents;

/// <summary>What a note from one work item's agent to another's is about, as <c>note_slice</c> takes it.</summary>
public static class AgentNoteKinds
{
    /// <summary>Every kind, in the order the tool lists them.</summary>
    public static IReadOnlyList<string> All { get; } = ["renamed", "moved", "changed", "removed", "fault", "needs"];

    /// <summary>What a reader of the note is told the kind says.</summary>
    /// <param name="kind">One of <see cref="All"/>.</param>
    public static string Said(string kind) => kind switch
    {
        "renamed" => "it was renamed",
        "moved" => "it was moved",
        "changed" => "how it behaves was changed",
        "removed" => "it was removed",
        "fault" => "a fault was found in it",
        "needs" => "something is needed of it",
        _ => throw new ArgumentException($"'{kind}' is no kind of note", nameof(kind)),
    };
}

/// <summary>A note as one agent gives it for another work item's.</summary>
/// <param name="Slice">The work item it is for, as <c>list_slices</c> names it.</param>
/// <param name="Kind">What it is about: one of <see cref="AgentNoteKinds.All"/>.</param>
/// <param name="Path">The file it is about, relative to the tree, as the other work item knows it.</param>
/// <param name="Name">The declaration in it, as the other work item knows it; null where the note is about the whole file.</param>
/// <param name="Text">What the other has to know.</param>
public sealed record AgentNote(string Slice, string Kind, string Path, string? Name, string Text);

/// <summary>What sending a note came to.</summary>
/// <param name="Ok">Whether the note is kept for the other work item.</param>
/// <param name="Text">What became of it, or why nothing was sent.</param>
public sealed record AgentNoteAnswer(bool Ok, string Text);

/// <summary>Sends the notes of one step's agent to the other work items of its run (<c>note_slice</c>).</summary>
public interface IAgentNotes
{
    /// <summary>Keeps <paramref name="note"/> for the work item it names, or says why nothing is sent.</summary>
    /// <param name="note">The note, its path one the agent may read.</param>
    /// <param name="cancellationToken">Stops it before anything is written.</param>
    Task<AgentNoteAnswer> SendAsync(AgentNote note, CancellationToken cancellationToken);
}
