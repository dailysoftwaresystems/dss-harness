using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents;

/// <summary>
/// One call an agent's work may cite: the number its answer gave it, and what the harness recorded of it - what a citation
/// of the number is filled in with, so an answer never repeats it.
/// </summary>
/// <param name="Call">Its number, counted from 1 over all the agent's steps.</param>
/// <param name="Id">The id its client gave it, as the stored stream records it.</param>
/// <param name="Step">The name of the directory of the step that made it, among the agent's steps.</param>
/// <param name="Tool">The tool, as the runtime names it.</param>
/// <param name="Asked">Its input as JSON, masked, without the page it asked for.</param>
/// <param name="Found">What it answered, in a few words: a measurement's result, an answer of one line as it is, else how many lines.</param>
public sealed record AgentCitedCall(int Call, string Id, string Step, string Tool, string Asked, string Found)
{
    /// <summary>The call as a refusal lists it: its number, its tool, what it asked and what it found.</summary>
    public string Said => $"call {AgentCallLog.Number(Call)}: {Tool} {Asked} - {Found}";
}

/// <summary>
/// The numbers the answers of one agent's calls carry - <c>call 7</c>, their first line, or the first member of an answer
/// that is a JSON object - and the one record of them, <c>calls.jsonl</c> beside the agent's steps, a line each, written
/// before the answer is given. A step that goes on with the agent's work counts on from the last, so a number names one
/// call however many steps the work takes; a later page of an answer carries the number of the call that asked first.
/// </summary>
/// <remarks>
/// Only a call whose tool ran is numbered, and only of a tool that reads, searches, builds or measures
/// (<see cref="Tools"/>): a write, a refusal and an input that did not read are nothing to cite. The log is opened anew for
/// each line, so a second step of the agent's that works beside this one counts on from it too, and is read on from where
/// the last look ended, never again whole.
/// </remarks>
public sealed class AgentCallLog
{
    /// <summary>The log's name, in the agent's own directory.</summary>
    public const string FileName = "calls.jsonl";

    /// <summary>The kind of citation any numbered call answers.</summary>
    public const string AnyCall = "call";

    /// <summary>The kind of citation a call that looked for something, or read it, answers.</summary>
    public const string Search = "search";

    /// <summary>The kind of citation a measurement answers.</summary>
    public const string Measure = "measure";

    private const string Page = "page";

    private static readonly IReadOnlySet<string> Searching = new HashSet<string>(StringComparer.Ordinal)
    {
        AgentTools.ViewFile, AgentTools.FindFiles, AgentTools.SearchFiles, AgentTools.GitHistory, AgentGraphSupport.ToolName,
    };

    private readonly IFileSystem _fileSystem;
    private readonly string _file;
    private readonly string _step;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, AgentCitedCall> _calls = [];

    /// <summary>Of each ask this step made, its newest call: what a later page of its answer is a page of.</summary>
    private readonly Dictionary<(string Tool, string Asked), int> _asks = [];
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private LogPlace _read;
    private int _last;

    /// <summary>The log of the agent whose directory is <paramref name="agentDirectory"/>, as the step <paramref name="step"/> counts on in it.</summary>
    /// <param name="fileSystem">Where it is kept.</param>
    /// <param name="agentDirectory">The agent's own directory.</param>
    /// <param name="step">The name of the step's directory among the agent's steps.</param>
    /// <param name="clock">Times a wait for another step's line.</param>
    public AgentCallLog(IFileSystem fileSystem, string agentDirectory, string step, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(agentDirectory);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(clock);

        _fileSystem = fileSystem;
        _file = Path.Combine(agentDirectory, FileName);
        _step = step;
        _clock = clock;
    }

    /// <summary>The kinds of citation a schema may say (<c>cites</c>).</summary>
    public static IReadOnlyList<string> Kinds => Schemas.JsonSchemaSubset.CitedKinds;

    /// <summary>The tools whose answers carry a number.</summary>
    public static IReadOnlySet<string> Tools { get; } = new HashSet<string>(
        [.. Searching, AgentMeasureSupport.ToolName, AgentLegCalls.ListTestsToolName, AgentLegCalls.BuildToolName, AgentLegCalls.RunRunnerToolName],
        StringComparer.Ordinal);

    /// <summary>Whether a call of <paramref name="tool"/> answers a citation of <paramref name="kind"/>.</summary>
    /// <param name="kind">One of <see cref="Kinds"/>.</param>
    /// <param name="tool">The tool, as the runtime names it.</param>
    public static bool Answers(string kind, string tool) => kind switch
    {
        Search => Searching.Contains(tool),
        Measure => tool == AgentMeasureSupport.ToolName,
        _ => Tools.Contains(tool),
    };

    /// <summary>
    /// What <paramref name="call"/> looked for, each text whole: the members by which a tool that searches is told the thing it
    /// seeks - a pattern, a query, a symbol, the data - never one that says where, how or of what kind; of a file read, its path.
    /// </summary>
    /// <param name="call">The call, as its stream holds it.</param>
    public static IEnumerable<string> LookedFor(AgentStreamCall call)
    {
        ArgumentNullException.ThrowIfNull(call);

        string[] members = call.Tool == AgentTools.ViewFile ? ["path"] : ["pattern", "query", "symbol", "symbols", "data"];

        return members
            .SelectMany(member => call.Input[member] is JsonArray several ? several.AsEnumerable() : new JsonNode?[] { call.Input[member] })
            .Select(asked => asked is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty)
            .Where(text => text.Length > 0);
    }

    /// <summary>A number as every answer, record and refusal writes it.</summary>
    /// <param name="call">The number.</param>
    public static string Number(int call) => call.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The number <paramref name="cited"/> names, written alone (<c>7</c>) or as an answer says it (<c>call 7</c>); null where
    /// it is no number - an id, as a workflow of an earlier release has an agent cite.
    /// </summary>
    /// <param name="cited">What a record cites.</param>
    public static int? NumberIn(string cited)
    {
        ArgumentNullException.ThrowIfNull(cited);

        var text = cited.AsSpan().Trim();

        if (text.StartsWith("call ", StringComparison.OrdinalIgnoreCase))
        {
            text = text["call ".Length..].Trim();
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var call) ? call : null;
    }

    /// <summary><paramref name="answer"/> with its number: inside it, its first member, where it is a JSON object, else its first line.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="call">Its number.</param>
    /// <param name="json">Whether the answer is a tool's whose answers are JSON.</param>
    public static string Numbered(string answer, int call, bool json)
    {
        ArgumentNullException.ThrowIfNull(answer);

        if (!json || answer is not ['{', ..])
        {
            return $"call {Number(call)}\n{answer}";
        }

        var empty = answer.AsSpan(1).TrimStart() is ['}', ..];

        return $"{{\"call\":{Number(call)}{(empty ? string.Empty : ",")}{answer[1..]}";
    }

    /// <summary>Every call the log of the agent at <paramref name="agentDirectory"/> holds, in order; none where it holds no log.</summary>
    /// <param name="fileSystem">Where it is kept.</param>
    /// <param name="agentDirectory">The agent's own directory.</param>
    /// <exception cref="HarnessException">A whole line of it does not read.</exception>
    public static IReadOnlyList<AgentCitedCall> Read(IFileSystem fileSystem, string agentDirectory)
        => [.. ReadFrom(fileSystem, Path.Combine(agentDirectory, FileName), default).Select(read => read.Record!)];

    /// <summary>
    /// The number of the answer to the call <paramref name="id"/> of <paramref name="tool"/>: the number of the call that asked
    /// first, where this one asks a later page of its answer; else the next, its line kept before it is given.
    /// </summary>
    /// <param name="id">The call's id.</param>
    /// <param name="tool">The tool, one of <see cref="Tools"/>.</param>
    /// <param name="input">Its input, as the model wrote it, masked.</param>
    /// <param name="answer">What it answered, masked; for an answer paged already, its page.</param>
    /// <param name="ok">Whether it did what it was asked.</param>
    /// <param name="cancellationToken">Stops a wait for another step's line.</param>
    public int Take(string id, string tool, string input, string answer, bool ok, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(answer);

        var (asked, page) = AskedIn(input);

        lock (_gate)
        {
            _fileSystem.CreateDirectory(Path.GetDirectoryName(_file)!);
            using var log = AppendLog.OpenOnceFree(_fileSystem, _file, Waits.Told, _clock, cancellationToken);

            // What another step of the agent's wrote since: the count goes on from the log's last line, whoever wrote it.
            ReadOn();

            if (page > 1 && _asks.TryGetValue((tool, asked), out var first))
            {
                _ids[id] = first;
                return first;
            }

            var call = new AgentCitedCall(_last + 1, id, _step, tool, asked, FoundIn(tool, answer, ok));
            log.Append(JsonSerializer.Serialize(call, JsonStateFile.LineOptions));
            ReadOn();

            return call.Call;
        }
    }

    /// <summary>The number the call <paramref name="id"/> of this step's conversation was answered with; null where it was given none.</summary>
    /// <param name="id">The call's id.</param>
    public int? NumberOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        lock (_gate)
        {
            ReadOn();
            return _ids.TryGetValue(id, out var call) ? call : null;
        }
    }

    /// <summary>The id of the call <paramref name="cited"/> names by its number (<see cref="NumberIn"/>); what is cited, as it is, where it names none.</summary>
    /// <param name="cited">A number, or an id.</param>
    public string IdOf(string cited) => NumberIn(cited) is { } call && Of(call) is { } numbered ? numbered.Id : cited;

    /// <summary>The call numbered <paramref name="call"/>; null where the agent's work holds none.</summary>
    /// <param name="call">The number.</param>
    public AgentCitedCall? Of(int call)
    {
        lock (_gate)
        {
            ReadOn();
            return _calls.GetValueOrDefault(call);
        }
    }

    /// <summary>Every call that answers a citation of <paramref name="kind"/>, in order.</summary>
    /// <param name="kind">One of <see cref="Kinds"/>.</param>
    public IReadOnlyList<AgentCitedCall> OfKind(string kind)
    {
        lock (_gate)
        {
            ReadOn();
            return [.. _calls.Values.Where(call => Answers(kind, call.Tool)).OrderBy(call => call.Call)];
        }
    }

    /// <summary>Reads the lines the log gained since the last look.</summary>
    private void ReadOn()
    {
        foreach (var read in ReadFrom(_fileSystem, _file, _read))
        {
            var call = read.Record!;

            Work.Step();
            _calls[call.Call] = call;
            _ids[call.Id] = call.Call;
            _last = call.Call;
            _read = read.Whole;

            if (string.Equals(call.Step, _step, StringComparison.Ordinal))
            {
                _asks[(call.Tool, call.Asked)] = call.Call;
            }
        }
    }

    private static IEnumerable<LogRecord<AgentCitedCall>> ReadFrom(IFileSystem fileSystem, string file, LogPlace from)
        => JsonStateFile.EachOfLog<AgentCitedCall>(
                fileSystem,
                file,
                (line, why) => new HarnessException(HarnessExit.Refused, $"line {Number(line)} of '{file}', the calls an agent's work may cite, does not read: {why}"),
                from)
            .TakeWhile(read => read.Torn is null);

    /// <summary>An input without the page it asks for, and that page; the input as it is where it is no JSON object.</summary>
    internal static (string Asked, int Page) AskedIn(string input)
    {
        try
        {
            if (JsonDepth.ParseNode(input) is JsonObject members)
            {
                var page = members[Page] is JsonValue asked && asked.TryGetValue<int>(out var number) ? number : 1;
                members.Remove(Page);

                return (members.ToText(AgentEnvelope.Written), page);
            }
        }
        catch (JsonException)
        {
            // An input that does not read ran no tool, and is given no number: nothing asks for one.
        }

        return (input, 1);
    }

    /// <summary>
    /// What an answer found, in a few words: a measurement's own result, what a build's or a runner's legs came to
    /// (<c>passed: unit, tools</c>), how many units and tests a listing holds, or why there is none; a text's one line, or its
    /// lines counted.
    /// </summary>
    internal static string FoundIn(string tool, string answer, bool ok)
    {
        // How a program came out - each of a list's its own line - is said before what it printed.
        if (AgentProgramCalls.IsOne(tool))
        {
            return ReportText.Printable(string.Join("; ", answer.Split('\n').Take(tool == AgentProgramCalls.ToolName ? 1 : int.MaxValue).TakeWhile(line => line != AgentProgramCalls.WhatEachPrinted)).TrimEnd(':'));
        }

        if (!Searching.Contains(tool) && tool is not (AgentTools.WebSearch or AgentTools.WebFetch))
        {
            return LegsFoundIn(tool, answer) ?? (ok ? "done" : "failed");
        }

        // The heading of an answer paged already says its pages and its results; what follows it asks for the next.
        if (answer.StartsWith("page ", StringComparison.Ordinal) && answer.Split('\n', 2)[0].Split(" · ") is [var pages, var results, ..])
        {
            return $"{pages}, {results}";
        }

        var lines = answer.AsSpan().TrimEnd('\n').Count('\n') + 1;

        return lines == 1 ? ReportText.Printable(answer.TrimEnd('\n')) : $"{Number(lines)} lines";
    }

    /// <summary>What a leg tool's answer says it came to; null where it is none that says it - an earlier release's command, a page of one.</summary>
    private static string? LegsFoundIn(string tool, string answer)
    {
        JsonObject? said;

        try
        {
            said = JsonDepth.ParseNode(answer) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (tool == AgentMeasureSupport.ToolName)
        {
            return Text("result");
        }

        if (tool == AgentLegCalls.ListTestsToolName)
        {
            return said?["units"] is JsonArray units
                ? $"units: {Number(units.Count)}, tests: {Number(units.Sum(unit => (unit?["tests"] as JsonArray)?.Count ?? 0))}"
                : (Text("reason") ?? Text("detail")) is { } why ? $"not listed: {why}" : null;
        }

        return said?["verdicts"] is JsonArray { Count: > 0 } verdicts
            ? string.Join("; ", verdicts.OfType<JsonObject>().GroupBy(one => one["verdict"]?.ToWords(), StringComparer.Ordinal).Select(ended => $"{ended.Key}: {string.Join(", ", ended.Select(one => one["leg"]?.ToWords()))}"))
            : Text("refused") is { } refused ? $"refused: {refused}" : null;

        string? Text(string member) => said?[member] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? ReportText.Printable(text) : null;
    }
}
