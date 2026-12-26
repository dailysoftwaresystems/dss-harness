using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Agents.Runtime;

/// <content><c>note_slice</c>: a note to the agent at work on another work item of the run.</content>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>note_slice</c>: the note, its path decided as a read of it is, handed to the run (<see cref="AgentRun.Notes"/>) with
    /// every secret of the run's masked.
    /// </summary>
    private async Task<Answer> NoteSliceAsync(JsonObject input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Text(input, "note")))
        {
            return Answer.Failed("'note' is blank: say what the other agent has to know; nothing was sent");
        }

        if (Text(input, "name") is { } blank && string.IsNullOrWhiteSpace(blank))
        {
            return Answer.Failed("'name' is blank: name the declaration, or leave it out where the note is about the whole file; nothing was sent");
        }

        var path = Text(input, "path")!;
        var place = _reach.Read(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var note = new AgentNote(
            Text(input, "slice")!,
            Text(input, "kind")!,
            _run.Mask.Redact(PathContainment.Forward(Path.GetRelativePath(_run.Workspace.WorkingDirectory, place.Full!))),
            Text(input, "name") is { } name ? _run.Mask.Redact(name) : null,
            _run.Mask.Redact(Text(input, "note")!));
        var answer = await _run.Notes!.SendAsync(note, cancellationToken).ConfigureAwait(false);

        return answer.Ok ? Answer.Done(_run.Mask.Redact(answer.Text)) : Answer.Failed(_run.Mask.Redact(answer.Text));
    }
}
