using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents;

/// <summary>
/// One tool call a stored stream holds that was answered: the id its client gave it, the tool as the runtime names it, the
/// input the model wrote, the answer it was given, whether that answer says it succeeded and whether its tool ran.
/// </summary>
/// <param name="Id">The call's id, as the stream holds it: what a closing record's search or measurement cites.</param>
/// <param name="Tool">The tool (<see cref="AgentStreamCalls.ToolOf"/>): a tool of the engine's tool server by the runtime's name, any other by its client's.</param>
/// <param name="Input">Its input, the JSON object the model wrote, as the stream holds it masked.</param>
/// <param name="Result">Its answer, masked and capped as the stream holds it.</param>
/// <param name="Ok">
/// Whether its answer says it succeeded - it went through. A measure call whose cell failed or was not measured answers
/// that it did not, though it was made and keeps its record.
/// </param>
/// <param name="Ran">
/// Whether its tool ran, however it ended (<see cref="ToolCallFinished.Ran"/>): a search whose program exited 1, finding
/// nothing, ran; a call refused, or whose input did not read, did nothing. A stream written before its client said so
/// tells it by <paramref name="Ok"/>.
/// </param>
public sealed record AgentStreamCall(string Id, string Tool, JsonObject Input, string Result, bool Ok, bool Ran);

/// <summary>One tool call of an attempt that has not been answered yet.</summary>
/// <param name="Id">The call's id, as the stream holds it.</param>
/// <param name="Tool">The tool, as the runtime names it (<see cref="AgentStreamCalls.ToolOf"/>).</param>
/// <param name="Since">When it started - or, where the stream does not say it started, when the message that made it ended.</param>
public sealed record AgentOpenCall(string Id, string Tool, DateTimeOffset Since);

/// <summary>
/// The one reading of the tool calls a stored stream holds, every client's form of them alike: a call paired with its
/// answer by the id both carry - never by the order they came in, for a turn that makes several calls starts them all
/// before any is answered - its tool told by its start or by the message of the model that made it, and named as the
/// runtime names it.
/// </summary>
public static class AgentStreamCalls
{
    /// <summary>
    /// The tool a stream names <paramref name="stored"/>, as the runtime names it: a tool of the engine's tool server Claude
    /// Code called - stored as Claude Code names it, <c>mcp__dssharness__measure</c> - by the runtime's own name,
    /// <c>measure</c>; every other tool, Claude Code's own and every tool the API clients' loop runs, as it is stored.
    /// </summary>
    /// <param name="stored">The tool's name, as the stream stores it.</param>
    public static string ToolOf(string stored)
    {
        ArgumentNullException.ThrowIfNull(stored);

        return ClaudeCodeTools.ServedAs(stored) ?? stored;
    }

    /// <summary>
    /// Every call of <paramref name="stream"/> that went through, in the order its answers came: each of
    /// <see cref="Answered"/> whose answer says it succeeded.
    /// </summary>
    /// <param name="stream">A stored stream, every attempt's events in order.</param>
    public static IEnumerable<AgentStreamCall> Of(IEnumerable<AgentEvent> stream) => Answered(stream).Where(call => call.Ok);

    /// <summary>
    /// Every call of <paramref name="stream"/> that was answered, in the order its answers came, whether the answer says it
    /// succeeded or not and whether its tool ran or not: each answer paired by its id with the tool the call's start or the
    /// model's message named, whose input reads as a JSON object. A call whose answer never came or names no call the stream
    /// started is not among them.
    /// </summary>
    /// <param name="stream">A stored stream, every attempt's events in order.</param>
    public static IEnumerable<AgentStreamCall> Answered(IEnumerable<AgentEvent> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return Read(stream).Select(call => call.Answered).OfType<AgentStreamCall>();
    }

    /// <summary>
    /// Every call of <paramref name="stream"/> as it began and as it was answered, in the stream's order: one that began and has
    /// no answer after it was cut off, whatever ended the launch that made it. Each is one of the two.
    /// </summary>
    /// <param name="stream">A stored stream's events in order.</param>
    /// <param name="tools">The tool of each call the events before these made, which these go on from and add to; null for a stream's start.</param>
    internal static IEnumerable<(string Id, string Tool, AgentStreamCall? Answered, DateTimeOffset At)> Each(IEnumerable<AgentEvent> stream, Dictionary<string, string>? tools = null) => Read(stream, tools);

    /// <summary>
    /// The calls of <paramref name="attempt"/> in flight, in the order they were made: each its start or the model's message
    /// named that no answer came for yet - several where the model made several at once. A run or a launch that ended, one
    /// that began after it and a turn thrown away leave none: whatever ran a call of theirs has gone. Linear in the events.
    /// </summary>
    /// <param name="attempt">One attempt's events (<see cref="AgentAttempt.Newest"/>), in order.</param>
    public static IReadOnlyList<AgentOpenCall> Open(IEnumerable<AgentEvent> attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        var made = new List<AgentOpenCall>();
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        var answered = new HashSet<string>(StringComparer.Ordinal);

        foreach (var @event in attempt)
        {
            Work.Step();

            switch (@event)
            {
                case ToolCallStarted started when places.TryGetValue(started.Id, out var at):
                    made[at] = made[at] with { Since = started.At };
                    break;

                case ToolCallStarted started:
                    Made(started.Id, started.Tool, started.At);
                    break;

                case AssistantMessage message:
                    foreach (var call in message.Calls.Where(call => !places.ContainsKey(call.Id)))
                    {
                        Made(call.Id, call.Name, message.At);
                    }

                    break;

                case ToolCallFinished { GoesOn: true }:
                    // Its program goes on: the call is in flight until the wait that gives its own answer.
                    break;

                case ToolCallFinished finished:
                    _ = answered.Add(finished.Id);
                    _ = answered.Add(finished.OfItsCall().Id);
                    break;

                case RunStarted or RunFinished or SessionStarted or LaunchLeft or TurnRestarted:
                    // Begun anew, never emptied: emptying a table costs what it once held, each time.
                    (made, places, answered) = ([], new(StringComparer.Ordinal), new(StringComparer.Ordinal));
                    break;
            }
        }

        return [.. made.Where(call => !answered.Contains(call.Id))];

        void Made(string id, string tool, DateTimeOffset since)
        {
            places[id] = made.Count;
            made.Add(new AgentOpenCall(id, ToolOf(tool), since));
        }
    }

    private static IEnumerable<(string Id, string Tool, AgentStreamCall? Answered, DateTimeOffset At)> Read(IEnumerable<AgentEvent> stream, Dictionary<string, string>? tools = null)
    {
        tools ??= new(StringComparer.Ordinal);

        foreach (var @event in stream)
        {
            switch (@event)
            {
                case ToolCallStarted started:
                    var began = !tools.ContainsKey(started.Id);
                    tools[started.Id] = ToolOf(started.Tool);

                    if (began)
                    {
                        yield return (started.Id, tools[started.Id], null, started.At);
                    }

                    break;

                case AssistantMessage message:
                    foreach (var made in message.Calls)
                    {
                        var makes = !tools.ContainsKey(made.Id);
                        tools[made.Id] = ToolOf(made.Name);

                        if (makes)
                        {
                            yield return (made.Id, tools[made.Id], null, message.At);
                        }
                    }

                    break;

                case ToolCallFinished { GoesOn: true }:
                    // No answer of the call's own: the wait that gives it is read as the call's end.
                    break;

                case ToolCallFinished ended when ended.OfItsCall() is var finished && tools.TryGetValue(finished.Id, out var tool) && InputOf(finished.Input) is { } input:
                    yield return (finished.Id, tool, new AgentStreamCall(finished.Id, tool, input, finished.Result, finished.Ok, finished.Ran ?? finished.Ok), finished.At);
                    break;
            }
        }
    }

    /// <summary>A call's input as the JSON object it holds; null where it holds none, or does not read.</summary>
    internal static JsonObject? InputOf(string input)
    {
        try
        {
            return Json.JsonDepth.ParseNode(input) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
