using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Core.Agents;

/// <summary>
/// Where an agent says its work stands, as it last kept it (<c>keep_standing</c>): its own claim, carried to the
/// conversation that goes on with its work and never read as a fact. The one owner of the call's fields and of how a
/// record says them; the step's stream is where it is kept, so it is the attempt's own and stands however the attempt ended:
/// given by the compaction of the conversation, by the engine's account of an attempt that wrote no handoff
/// (<see cref="AgentStreamAccount"/>), and by the first message of a launch the run begins anew after another
/// (<see cref="AgentRun.StandingBefore"/>).
/// </summary>
public static class AgentStanding
{
    /// <summary>The field that may be left out: what was decided.</summary>
    public const string Decided = "decided";

    /// <summary>The call's fields, in the order a record says them.</summary>
    public static IReadOnlyList<string> Fields { get; } = ["done", "left", "next", Decided];

    /// <summary>
    /// What the last <c>keep_standing</c> call of the attempt that was answered as kept says, as a record gives it; null
    /// where there is none. Read from the attempt's end.
    /// </summary>
    /// <param name="read">The attempt's items.</param>
    public static string? Of(AgentAttemptItems read)
        => Last(read) is { } last ? Said(last.Kept, $"Where your work stood, as you kept it at iteration {Number(last.Turn)}:") : null;

    /// <summary>
    /// What the newest <c>keep_standing</c> call the last handoff does not cover says, for the attempt after
    /// <paramref name="work"/>, with the attempt it was kept in; null where there is none: one kept before a handoff is older
    /// than it, and the handoff says where the work stands.
    /// </summary>
    /// <param name="work">The attempts the next one is told of.</param>
    internal static string? Of(AgentAttemptsSince work)
    {
        ArgumentNullException.ThrowIfNull(work);

        var after = work.After.OfType<ToolCallFinished>().Select(call => call.Id).ToHashSet(StringComparer.Ordinal);

        for (var at = work.Attempts.Count - 1; at >= Math.Max(0, work.Covered - 1); at--)
        {
            if (Last(AgentAttempt.Items(work.Attempts[at].Events), after) is { } last)
            {
                return Said(last.Kept, $"Where the work stood, as the agent kept it at iteration {Number(last.Turn)} of attempt {Number(work.Attempts[at].Attempt)}:");
            }
        }

        return null;
    }

    /// <summary>What the launches of a run before one it begins anew kept last, as that one's first message says it (<see cref="AgentRun.StandingBefore"/>); null where they kept none.</summary>
    /// <param name="read">The items of those launches.</param>
    internal static string? BeforeALaunch(AgentAttemptItems read)
        => Last(read) is { } last ? Said(last.Kept, $"An earlier conversation began this work and ended before it was done. Where the work stood, as its agent kept it at iteration {Number(last.Turn)}:") : null;

    /// <summary>
    /// The last call of <paramref name="read"/> that was answered as kept, with the iteration it was made in: the one rule of
    /// whose words stand. Read from the end.
    /// </summary>
    /// <param name="read">The items.</param>
    /// <param name="among">The calls that count, by their ids; null where every one does.</param>
    private static (JsonObject Kept, int Turn)? Last(AgentAttemptItems read, HashSet<string>? among = null)
    {
        ArgumentNullException.ThrowIfNull(read);

        for (var at = read.Items.Count - 1; at >= 0; at--)
        {
            Work.Step();

            if (read.Items[at].Agent is not { } agent)
            {
                continue;
            }

            foreach (var call in agent.Calls.Reverse())
            {
                if (Keeps(call)
                    && among?.Contains(call.Id) != false
                    && read.Answers.TryGetValue(call.Id, out var answer)
                    && answer.Ok
                    && AgentStreamCalls.InputOf(answer.Input) is { } kept)
                {
                    return (kept, read.Items[at].Turn);
                }
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="call"/> is one of <c>keep_standing</c>, by whichever client's name.</summary>
    /// <param name="call">The call.</param>
    internal static bool Keeps(AgentToolCall call) => AgentStreamCalls.ToolOf(call.Name) == AgentTools.KeepStanding;

    /// <summary>A number as a record writes it.</summary>
    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>What was kept, a field a part, after the line that says whose it is and when it was kept.</summary>
    private static string Said(JsonObject kept, string lead)
    {
        var said = new StringBuilder(lead);

        foreach (var field in Fields)
        {
            if (kept[field] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
            {
                said.AppendLine().Append(CultureInfo.InvariantCulture, $"- {char.ToUpperInvariant(field[0])}{field[1..]}: {text.Trim()}");
            }
        }

        return said.ToString();
    }
}
