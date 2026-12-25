using System.Text;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Core.Agents;

/// <summary>One call of an attempt whose answer whoever goes on with the work would otherwise ask for again.</summary>
/// <param name="Id">The call's id, as the stream holds it.</param>
/// <param name="Number">The number its answer carries (<see cref="AgentCallLog"/>); null where it was given none.</param>
/// <param name="Tool">The tool, as the runtime names it.</param>
/// <param name="Asked">What it asked, without the page: its typed input, or an earlier release's command.</param>
/// <param name="Found">What it came to, in a few words.</param>
/// <param name="Ran">Whether its tool ran something - a build, a listing, a measurement, a runner - and did not only read.</param>
/// <param name="Holds">Whether nothing was written after it, so the files still answer what it asked as they did.</param>
/// <param name="Web">Whether the web answered it, which no write takes back.</param>
/// <param name="Answer">Its answer, as the stream holds it.</param>
internal sealed record AgentWorkCall(string Id, int? Number, string Tool, string Asked, string Found, bool Ran, bool Holds, bool Web, ToolCallFinished Answer)
{
    /// <summary>When its tool began to run (<see cref="AgentWorkRead.At"/>).</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>
    /// The call <paramref name="call"/> as whoever goes on with the work is told of it; null for one it would not ask again: what
    /// neither runs, reads nor asks the web, and a later page of an answer, which is no question of its own.
    /// </summary>
    /// <param name="call">The call, one whose tool ran.</param>
    /// <param name="answer">Its answer, as the stream holds it.</param>
    /// <param name="numbers">The numbers the agent's calls were answered with; null where none are told.</param>
    public static AgentWorkCall? Of(AgentStreamCall call, ToolCallFinished answer, AgentCallLog? numbers)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(answer);

        if (!AgentTools.Needs.TryGetValue(call.Tool, out var needs) || (needs is not (AgentCapability.Run or AgentCapability.Web) && !AgentCallLog.Tools.Contains(call.Tool)))
        {
            return null;
        }

        var (asked, page) = AgentCallLog.AskedIn(answer.Input);

        if (page > 1)
        {
            return null;
        }

        var retired = AgentTools.Retired(call.Tool);
        var numbered = numbers?.NumberOf(call.Id) is { } number ? numbers.Of(number) : null;

        return new AgentWorkCall(
            call.Id,
            numbered?.Call,
            retired is null ? call.Tool : "ran",
            retired is null ? asked : AgentStreamAccount.Said(answer.Input, retired.SaidBy),
            numbered?.Found ?? AgentCallLog.FoundIn(call.Tool, answer.Result, answer.Ok),
            needs == AgentCapability.Run,
            Holds: true,
            needs == AgentCapability.Web,
            answer);
    }

    /// <summary>The call as a line says it: its number - its id where it has none - its tool, what it asked and what it came to.</summary>
    public string Said => $"- {(Number is { } call ? $"call {AgentCallLog.Number(call)}" : Id)}: {Tool} {Asked} - {Found}";
}

/// <summary>
/// The calls of an agent's work, as whoever goes on with it is told of them - the next attempt of a step that was cut off,
/// and a step that goes on with another's - in one form: each question once, by its newest answer, on a line with what it
/// came to; those since the last write apart from those before it, which must be asked anew. Nothing is left out for its
/// length. The one owner of which calls those are and of their words.
/// </summary>
internal sealed class AgentWorkCalls
{
    /// <summary>Every call, each asking of a question asked again among them.</summary>
    private readonly IReadOnlyList<AgentWorkCall> _all;

    private AgentWorkCalls(IReadOnlyList<AgentWorkCall> all, IReadOnlyList<AgentWorkCall> calls, IReadOnlyList<string> written, IReadOnlyList<(string Id, string Tool)> begun, bool wrote)
        => (_all, Calls, Written, Begun, Wrote) = (all, calls, written, begun, wrote);

    /// <summary>The calls, in the order their answers came, each question once by its newest answer.</summary>
    public IReadOnlyList<AgentWorkCall> Calls { get; }

    /// <summary>Each path a tool wrote, once, in the order first written, with the tools that wrote it - or that failed part way, for what is there then is not told.</summary>
    public IReadOnlyList<string> Written { get; }

    /// <summary>Each call that may have written and was cut off before it was answered: its id and its tool.</summary>
    public IReadOnlyList<(string Id, string Tool)> Begun { get; }

    /// <summary>Whether anything may have been written: a file, or whatever a runner did.</summary>
    public bool Wrote { get; }

    /// <summary>
    /// The calls of <paramref name="work"/> whose tool ran. A later page of an answer is no question of its own. What may write
    /// (<see cref="AgentTools.MayWrite"/>) is a write however it ended - one that failed may have done part of it, and one no
    /// answer came for too - so what ran before it is asked anew (<see cref="AgentWorkReading"/>); what the web answered stands
    /// whatever was written. Linear in the events.
    /// </summary>
    /// <param name="work">The events of the work's attempts, in order.</param>
    /// <param name="numbers">The numbers the agent's calls were answered with; null where none are told.</param>
    public static AgentWorkCalls Of(IReadOnlyList<AgentEvent> work, AgentCallLog? numbers)
    {
        ArgumentNullException.ThrowIfNull(work);

        var reading = new AgentWorkReading();
        var made = new List<(AgentWorkCall Call, int Writes)>();
        var newest = new Dictionary<(string Tool, string Asked), int>();
        var written = new List<string>();
        var wroteBy = new Dictionary<string, (List<string> Wrote, List<string> Failed)>(StringComparer.Ordinal);

        foreach (var (call, answer, writes, at) in reading.Read(work))
        {
            var tool = call.Tool;

            if (AgentTools.Writes(tool, answer.Input))
            {
                var paths = tool == AgentGraphSupport.ToolName
                    ? CodebaseGraphTool.PathEdited(answer.Result) is { } edited ? [edited] : []
                    : AgentStreamAccount.Paths(answer.Input);

                foreach (var path in paths)
                {
                    if (!wroteBy.TryGetValue(path, out var by))
                    {
                        wroteBy[path] = by = ([], []);
                        written.Add(path);
                    }

                    var to = call.Ok ? by.Wrote : by.Failed;

                    if (!to.Contains(tool))
                    {
                        to.Add(tool);
                    }
                }

                continue;
            }

            if (AgentWorkCall.Of(call, answer, numbers) is { } one)
            {
                newest[(one.Tool, one.Asked)] = made.Count;
                made.Add((one with { At = at }, writes));
            }
        }

        // A question asked again is told once, by its newest answer.
        List<AgentWorkCall> all = [.. made.Select(one => one.Call with { Holds = one.Call.Web || one.Writes == reading.Writes })];

        return new(all, [.. newest.Values.Order().Select(at => all[at])], [.. written.Select(path => $"{path} ({By(wroteBy[path])})")], [.. reading.Begun], reading.Writes > 0);

        static string By((List<string> Wrote, List<string> Failed) by)
            => by.Wrote.Count > 0 ? string.Join(", ", by.Wrote) : $"{string.Join(", ", by.Failed)} failed: it may have changed";
    }

    /// <summary>These, where another wrote in their tree too, last at <paramref name="wrote"/>: what was asked before that holds no more, but what the web answered.</summary>
    /// <param name="wrote">When another last wrote there, or may have; null where none did.</param>
    public AgentWorkCalls After(DateTimeOffset? wrote)
    {
        return wrote is not { } last ? this : new([.. _all.Select(Passed)], [.. Calls.Select(Passed)], Written, Begun, wrote: true);

        AgentWorkCall Passed(AgentWorkCall call) => call with { Holds = call.Holds && (call.Web || call.At > last) };
    }

    /// <summary>
    /// Of a work that answered, the calls its answer does not tell already: each that ran something and that neither its answer
    /// nor its notes cite, and each build and listing the files still answer as it did, cited or not - a citation says that it
    /// was made, never that it still holds. None the work's handoff names.
    /// </summary>
    /// <param name="told">Its answer and its notes; null where it left neither, when every call is told, what it read too.</param>
    /// <param name="handoff">Its handoff, which tells its own calls; null where it wrote none.</param>
    public IReadOnlyList<AgentWorkCall> Untold(string? told, string? handoff)
    {
        if (told is null && handoff is null)
        {
            return Calls;
        }

        var cited = AgentCited.In(told);
        var named = AgentCited.In(handoff);

        return [.. Calls.Where(call => call.Ran && !named.Cites(call) && (!cited.Cites(call) || (call.Holds && call.Tool is AgentLegCalls.BuildToolName or AgentLegCalls.ListTestsToolName)))];
    }

    /// <summary>Every call <paramref name="cited"/> cites.</summary>
    /// <param name="cited">What a text cites.</param>
    public IEnumerable<AgentWorkCall> Of(AgentCited cited) => _all.Where(cited.Cites);

    /// <summary>
    /// <paramref name="calls"/> as the one who goes on reads them: those since the last write, then those before it, to be
    /// asked anew - what only read among these counted, for what a file held before it was written tells nothing. Null where
    /// there are none.
    /// </summary>
    /// <param name="calls">The calls to tell.</param>
    /// <param name="kept">Whether <c>read_result</c> gives each answer whole (<see cref="Keep"/>).</param>
    /// <param name="wrote">Whether anything was written before those that hold.</param>
    public static string? Said(IReadOnlyList<AgentWorkCall> calls, bool kept, bool wrote)
    {
        ArgumentNullException.ThrowIfNull(calls);

        var nl = Environment.NewLine;
        var said = new StringBuilder();
        var holding = calls.Where(call => call.Holds).ToList();
        var before = calls.Where(call => !call.Holds).ToList();

        if (holding.Count > 0)
        {
            said.Append("What it ran").Append(holding.Any(call => !call.Ran) ? " and read" : string.Empty).Append(wrote ? " since the last write" : string.Empty)
                .Append(", and what each call came to").Append(kept ? $" - {AgentTools.ReadResult} gives an answer whole by the call's number, or its id" : string.Empty).Append(':')
                .Append(string.Concat(holding.Select(call => nl + call.Said)));
        }

        if (before.Count > 0)
        {
            var read = before.Count(call => !call.Ran);

            said.Append(holding.Count > 0 ? nl : string.Empty)
                .Append("What it ran").Append(read > 0 ? " and read" : string.Empty).Append(" before the last write: the files may have changed since, so ask anew what you need of it:")
                .Append(string.Concat(before.Where(call => call.Ran).Select(call => nl + call.Said)))
                .Append(read > 0 ? $"{nl}- {AgentCallLog.Number(read)} read(s) and search(es)" : string.Empty);
        }

        return said.Length == 0 ? null : said.ToString();
    }

    /// <summary>What was begun and never answered (<see cref="Begun"/>), as the one who goes on reads it; null where nothing was.</summary>
    /// <param name="handoff">The handoff told beside it, which tells what it names; null where none is.</param>
    public string? BegunSaid(string? handoff)
    {
        var named = AgentCited.In(handoff);
        var begun = Begun.Where(call => !named.Names(call.Id)).Select(call => $"- {call.Tool} ({call.Id}): begun, no answer: check it").ToList();

        return begun.Count == 0 ? null : $"What was cut off before it answered:{Environment.NewLine}{string.Join(Environment.NewLine, begun)}";
    }

    /// <summary>
    /// Keeps the answer of each of <paramref name="calls"/> whole among <paramref name="results"/>, so the conversation they are
    /// of reads it by the call's id, or its number (<see cref="KeptResults.KeepAnswer"/>).
    /// </summary>
    /// <param name="calls">The calls.</param>
    /// <param name="results">The results of the conversation that goes on with the work.</param>
    public static void Keep(IEnumerable<AgentWorkCall> calls, KeptResults results)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(results);

        foreach (var call in calls)
        {
            results.KeepAnswer(call.Id, call.Answer.Result, call.Answer.ResultFile);
        }
    }
}

/// <summary>
/// The calls a text cites: by id, or by the number an answer says - <c>call 7</c> - or a filled-in citation holds,
/// <c>"call":7</c>. The text is read once, whatever is asked of it.
/// </summary>
internal sealed class AgentCited
{
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<int> _numbers = [];

    /// <summary>The numbers it cites, each once, in the text's order.</summary>
    public List<int> Numbers { get; } = [];

    /// <summary>What <paramref name="text"/> cites.</summary>
    /// <param name="text">The text; null where there is none, which cites nothing.</param>
    public static AgentCited In(string? text)
    {
        var cited = new AgentCited();
        var after = -1;

        for (var at = 0; text is not null && at < text.Length;)
        {
            var from = at;

            while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_' or '-'))
            {
                at++;
            }

            if (at == from)
            {
                at++;
                continue;
            }

            var word = text[from..at];

            // The number of a call stands right after the word, or after the word as a member's name: "call 7", "call":7.
            if (after >= 0 && text[after..from] is " " or "\":" or "\": " && AgentCallLog.NumberIn(word) is { } number && cited._numbers.Add(number))
            {
                cited.Numbers.Add(number);
            }

            cited._words.Add(word);
            after = string.Equals(word, "call", StringComparison.OrdinalIgnoreCase) ? at : -1;
        }

        return cited;
    }

    /// <summary>Whether it cites <paramref name="call"/>.</summary>
    /// <param name="call">The call.</param>
    public bool Cites(AgentWorkCall call) => Names(call.Id) || (call.Number is { } number && _numbers.Contains(number));

    /// <summary>Whether it names the call <paramref name="id"/>.</summary>
    /// <param name="id">The call's id, as the stream holds it.</param>
    public bool Names(string id) => _words.Contains(id);
}
