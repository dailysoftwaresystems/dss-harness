using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a reason step's runner has read of the step's own stream, kept for the thread of the step's visits as the answers
/// go (<see cref="FlowEarlierVisits.Kept"/>): how far it read, in whole lines, the session the stream names last, and the
/// codebase parts the conversation it last began holds - so each answer reads the events its stream gained since the
/// answer before alone (<see cref="OrchestrationStore.ReadStepStreamFrom"/>), never the stream again whole. Read from the
/// stream's start where nothing is kept, what is kept is another step's, or the stream is not the one read, told by the
/// store's one reading of a stream from a place (<see cref="OrchestrationStore.ReadStepStreamFrom"/>, by <see cref="Last"/>):
/// a stream the harness made again since, whatever its lines, by its id; one made otherwise, by its line at the place.
/// </summary>
/// <param name="Directory">The step's own directory, whose stream was read; empty for <see cref="None"/>.</param>
/// <param name="Place">How far the stream was read: its whole lines.</param>
/// <param name="Session">The last session the stream names by an id; null where it names none.</param>
/// <param name="Told">
/// The codebase parts the conversation the stream last began holds, in order - the pack its first message was given, then
/// each delta a launch that went on with it was told - read from the stream's first messages as they were sent; empty
/// where it was given none. Every launch that begins a conversation of its own begins what a conversation holds of the
/// codebase afresh, whether or not its first message holds a pack - a pack that held nothing, a graph not served, a
/// compaction's record - so nothing an earlier conversation was told counts.
/// </param>
/// <param name="Handed">
/// Whether the last session read was handed the stored conversation and no first message came after it: a first message
/// goes on with the conversation only where the launch it begins said so. The API clients say their session before their
/// first message, and Claude Code, whose every launch begins a conversation of its own, after it.
/// </param>
/// <param name="Last">The mark of the line that ends at <paramref name="Place"/>, naming the stream's id; null where nothing was read.</param>
/// <param name="Given">The output last sent back to the step's agent, which its next answer may leave members out of; null where none was, or an answer after it ended a run.</param>
internal sealed record StepStreamSeen(string Directory, LogPlace Place, SessionStarted? Session, ImmutableList<string> Told, bool Handed, LogLineMark? Last = null, JsonObject? Given = null)
{
    /// <summary>Nothing read yet.</summary>
    public static StepStreamSeen None { get; } = new(string.Empty, default, null, [], false);

    /// <summary>
    /// The reading after the events the stream of the step at <paramref name="directory"/> gained since this one: read
    /// from this one's place where it is of the same step and the stream is still the one read - told by the store's one
    /// reading of a stream from a place alone (<see cref="OrchestrationStore.ReadStepStreamFrom"/>), a stream that ends
    /// before the place among what it tells - else from the stream's start.
    /// </summary>
    /// <param name="store">The store whose one reader of a step's stream reads it.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <exception cref="HarnessException">A whole line of the stream does not read as an event (<see cref="HarnessExit.Refused"/>).</exception>
    public StepStreamSeen Read(OrchestrationStore store, string directory)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var from = string.Equals(Directory, directory, StringComparison.Ordinal) ? this : None with { Directory = directory };
        StepStreamRead read;

        try
        {
            read = store.ReadStepStreamFrom(directory, from.Place, from.Last);
        }
        catch (LogCutException)
        {
            // No line ends where the reading stopped, the one that does is not the line read there, or the stream's id is
            // another: the stream is not the one it read, so it is read from its start.
            from = None with { Directory = directory };
            read = store.ReadStepStreamFrom(directory, from.Place);
        }

        var (session, told, handed, given) = (from.Session, from.Told.ToBuilder(), from.Handed, from.Given);

        foreach (var happened in read.Events)
        {
            switch (happened)
            {
                case OutputRepair { Output: { } sentBack }:
                    given = sentBack;
                    break;

                case OutputCorrection { Output: { } sentBack }:
                    given = sentBack;
                    break;

                case RunFinished { Status: AgentRunStatus.Completed }:
                    given = null;
                    break;

                case SessionStarted started:
                    handed = started.HandedConversation;
                    session = started.SessionId is { Length: > 0 } ? started : session;
                    break;

                case MessageSent { Which: AgentMessageKind.FirstPrompt } sent when handed:
                    if (AgentPromptParts.PartOf(sent.Text, AgentPromptParts.CodebaseChangesTag) is { Length: > 0 } changes)
                    {
                        told.Add(changes);
                    }

                    handed = false;
                    break;

                case MessageSent { Which: AgentMessageKind.FirstPrompt } sent:
                    told.Clear();

                    if (AgentPromptParts.PartOf(sent.Text, AgentPromptParts.CodebaseTag) is { Length: > 0 } pack)
                    {
                        told.Add(pack);
                    }

                    break;
            }
        }

        return new StepStreamSeen(directory, read.Whole, session, told.ToImmutable(), handed, read.Last, given);
    }
}
