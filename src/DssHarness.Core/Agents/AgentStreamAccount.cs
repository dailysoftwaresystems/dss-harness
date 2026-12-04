using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;

namespace DssHarness.Core.Agents;

/// <summary>
/// The engine's account of a stored stream, written where an agent could not answer for itself: the handoff a safe
/// pause, a limit or a cut-off leaves holds what the stream shows and no more - the files the newest attempt wrote
/// over every run of it, every call it ran - a leg tool's, or an earlier release's command - and how each ended, in the
/// order it ran them, and its last messages word for word, as many as its caller keeps - beside the steps before it that
/// left notes, named by step and never by path.
/// The account is the handoff's, which the continuation record holds whole, a page at a time. Nothing in it is written or
/// shortened by a model, and nothing the engine wrote is given out as the model's own account: the first line says
/// the engine wrote it.
/// </summary>
public static class AgentStreamAccount
{
    /// <summary>
    /// The capability of each tool a stream may name, as the one registry says it: every tool of the registry, and every one
    /// an earlier release gave and this one retired (<see cref="Runtime.AgentTools.RetiredTools"/>), which a stream it
    /// stored still holds. A call of a tool of the write capability wrote a file or a directory, one of the run capability
    /// ran something - a build, a test, a runner, an earlier release's command.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, AgentCapability> Needs =
        Runtime.AgentTools.Registry.Select(tool => (tool.Name, tool.Needs))
            .Concat(Runtime.AgentTools.RetiredTools.Select(tool => (tool.Name, tool.Needs)))
            .ToDictionary(tool => tool.Name, tool => tool.Needs, StringComparer.Ordinal);

    /// <summary>
    /// The account of <paramref name="stream"/> - its newest attempt's events alone - for the engine's own handoff:
    /// the files that attempt wrote, every call it ran and how each ended, its last messages word for word, and
    /// the steps named in <paramref name="before"/> that left notes. Null where the stream holds nothing to say, for
    /// the handoff then stands on its first line alone.
    /// </summary>
    /// <param name="stream">The step's stored stream, every attempt's events in order.</param>
    /// <param name="before">The steps before this one that left notes, oldest first; each named by step and not by path.</param>
    /// <param name="keepMessages">How many of the agent's last messages the account keeps word for word.</param>
    public static string? Of(IReadOnlyList<AgentEvent> stream, IReadOnlyList<AgentContinuedStep> before, int keepMessages)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(before);

        // The newest attempt's events, every run of it, as the continuation record reads them.
        var window = AgentAttempt.Newest(stream);

        if (window.Count == 0)
        {
            return null;
        }

        // Each call's answer, joined to the call the stream made it for - the same joining the continuation record's
        // iterations do.
        var answers = new Dictionary<string, (bool Ok, string Input)>(StringComparer.Ordinal);

        foreach (var @event in window)
        {
            if (@event is ToolCallFinished finished)
            {
                answers[finished.Id] = (finished.Ok, finished.Input);
            }
        }

        var written = new List<string>();
        var ran = new List<(string Said, bool Ok)>();

        foreach (var @event in window)
        {
            if (@event is not ToolCallStarted started || !answers.TryGetValue(started.Id, out var answered))
            {
                continue;
            }

            // A tool of the engine's tool server Claude Code called is the runtime's tool it is, by the one reading of a
            // stored tool's name.
            var tool = AgentStreamCalls.ToolOf(started.Tool);

            if (!Needs.TryGetValue(tool, out var needs))
            {
                continue;
            }

            // A retired tool's call is said by the members of its input its row names, as the release that gave it said it;
            // every other by its tool and its typed input.
            if (needs == AgentCapability.Run)
            {
                ran.Add((Runtime.AgentTools.Retired(tool) is { } retired ? Said(answered.Input, retired.SaidBy) : $"{tool} {Typed(answered.Input)}", answered.Ok));
            }
            else if (needs == AgentCapability.Write && Paths(answered.Input) is [_, ..] paths)
            {
                written.AddRange(paths.Select(path => $"{path} ({tool})"));
            }
        }

        var messages = window.OfType<AssistantMessage>().TakeLast(Math.Max(1, keepMessages)).Select(message => message.Text.TrimEnd()).ToList();

        // Every part says what it holds, or that it holds nothing: the next attempt reads the whole account as one
        // truth of where the work stood, and a part left out would read as a part unknown.
        var told = new StringBuilder();
        told.AppendLine(written.Count == 0
            ? "The files the attempt wrote: none."
            : $"The files the attempt wrote:{Environment.NewLine}{string.Join(Environment.NewLine, written.Select(path => $"- {path}"))}");
        told.AppendLine(ran.Count == 0
            ? "What it ran: none."
            : $"What it ran and how each ended, in order:{Environment.NewLine}"
                + string.Join(Environment.NewLine, ran.Select(call => $"- {call.Said} ({(call.Ok ? "ended ok" : "failed")})")));
        told.AppendLine(messages.Count == 0
            ? "The agent's last messages: the attempt wrote none."
            : $"The agent's last messages, word for word:{Environment.NewLine}{string.Join($"{Environment.NewLine}{Environment.NewLine}", messages)}");

        if (before is [_, ..] noted)
        {
            told.AppendLine($"The steps before it that left notes: {string.Join(", ", noted.Select(step => $"'{step.Instance}'"))}.");
        }

        return told.ToString().TrimEnd();
    }

    /// <summary>
    /// A retired tool's call as a line says it: the members <paramref name="saidBy"/> names, in order - a string as it
    /// stands, a list as its strings - never its input whole: an earlier release's command, its program and its arguments.
    /// As it stands where its first member is no string, or it does not read.
    /// </summary>
    /// <param name="input">The call's input, as the stream holds it masked.</param>
    /// <param name="saidBy">The members of its input the line says it by (<see cref="Runtime.AgentRetiredTool.SaidBy"/>).</param>
    private static string Said(string input, IReadOnlyList<string> saidBy)
    {
        try
        {
            if (Json.JsonDepth.ParseNode(input) is JsonObject { } call && saidBy is [var first, ..] && Text(call[first]) is not null)
            {
                return string.Join(" ", saidBy.SelectMany(member => call[member] switch
                {
                    JsonArray list => list.Select(Text).OfType<string>(),
                    var value => Text(value) is { } text ? new[] { text } : [],
                })).TrimEnd();
            }
        }
        catch (JsonException)
        {
            // An input that does not read is said as it stands.
        }

        return input;
    }

    /// <summary>The string <paramref name="node"/> is; null where it is none.</summary>
    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>A leg tool's call as a line says it: its typed input, on one line; as it stands where it does not read.</summary>
    /// <param name="input">The call's input, as the stream holds it masked.</param>
    private static string Typed(string input)
    {
        try
        {
            return Json.JsonDepth.ParseNode(input) is JsonObject call ? call.ToJsonString(AgentEnvelope.Written) : input;
        }
        catch (JsonException)
        {
            return input;
        }
    }

    /// <summary>The paths a write's call names: its <c>path</c>, or both ends of a move; none where the input reads no path.</summary>
    /// <param name="input">The call's input, as the stream holds it masked.</param>
    internal static IReadOnlyList<string> Paths(string input)
    {
        try
        {
            if (Json.JsonDepth.ParseNode(input) is not JsonObject call)
            {
                return [];
            }

            var named = new List<string>();

            foreach (var member in new[] { "path", "from", "to" })
            {
                if (call[member] is JsonValue path && path.GetValueKind() == JsonValueKind.String)
                {
                    named.Add(path!.GetValue<string>());
                }
            }

            return named.Count == 0 ? [] : [.. named.Distinct(StringComparer.Ordinal)];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
