using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Schemas;

namespace DssHarness.Core.Agents;

/// <summary>
/// The one owner of an answer held to its envelope, on every client: whether it reads -
/// its members as the envelope says them (<see cref="AgentEnvelope"/>), its output against the step's own schema, and
/// what no schema can say - how the run ends on one that reads, and the message that sends one back with what did not.
/// A client's own enforcement comes first where it has one; this says what the harness's validator still refuses after
/// it, and holds the answer to the whole of the definition's schema whatever the client was sent.
/// </summary>
/// <remarks>
/// <para>
/// One gate is made for each run that names an output, and counts its repairs. The notes are not empty. The output is
/// null only where the answer asks the person, and an answer with both an output and questions is sent back. Questions
/// are taken only where the envelope offers them - an answer that asks where the step may not, or has asked as often as
/// it may, is sent back told so - and each assumption and question is held to its record's own rules
/// (<see cref="AgentAssumption.Problems"/>, <see cref="AgentQuestion.Problems"/>): every text written, and a question's
/// options no two alike, one of them recommended word for word. A text an <c>enum</c> or a <c>const</c> of the step's
/// schema holds in another case reads as the schema spells it. An output that reads against the schema is held to the
/// step's own rules too, where it has any (<see cref="AgentOutput.Holds"/>): each problem is sent back as a schema's is,
/// under the same count of repairs. The steps that judge the answer are asked of an output that does not read too, by the
/// members that do, so what they find goes back in the same message and costs no answer of its own.
/// </para>
/// <para>
/// An answer that reads ends the run: <see cref="AgentRunStatus.Asked"/> where it asks, with its questions, and
/// <see cref="AgentRunStatus.Completed"/> otherwise, with its output; either way with its notes and what it assumed,
/// every text masked - save an output that reads and that a step which reads it finds wrong
/// (<see cref="AgentOutput.Corrections"/>): that is handed back to be put right, said by an
/// <see cref="OutputCorrection"/> and counted with no repair, until the agent answers with an output those steps find
/// nothing wrong with, or with one it gave already in this run - its word that it cannot put right what is left -, or with one that has no
/// fewer problems than the best before it where the step has no try left (<see cref="AgentTries"/>), and
/// the run then completes with that output as given, the step that reads it to record what is still wrong - or, where it still cites a call
/// that was never made in a member no step judges (<see cref="AgentOutput.JudgedAfter"/>), ends <see cref="AgentRunStatus.InvalidOutput"/>. Each output
/// handed back is kept, so an agent that goes back to any of them, however it goes round, ends the run there.
/// </para>
/// <para>
/// An answer to one sent back gives only what changes: a member of the output it leaves out keeps the value the agent gave it
/// last, one it gives replaces that whole, and the whole is what is read, held and kept (<see cref="AgentOutput.Given"/>). The
/// message that sends an answer back says so, and which members the answer before it kept. No member the step's schema does
/// not name is kept, nor one it does not require that read wrong, for leaving either out is how it is taken away. What is kept
/// is held masked, so all that comes of it - the output, the events, a run that takes the step up - reads it so.
/// </para>
/// <para>
/// Each call the output cites by its number is filled in from the harness's own record (<see cref="AgentOutput.Calls"/>,
/// <see cref="AgentCitations"/>) before any step reads it, so the output kept says what the call asked and found; a number of
/// no such call is handed back as a wrong output is, with the calls that may be cited.
/// </para>
/// </remarks>
public sealed class StructuredOutputGate
{
    /// <summary>Why an answer that is no JSON object does not read.</summary>
    public const string NoObject = "$: the answer holds no JSON object; answer with one, as the schema says";

    /// <summary>Why an answer that asks does not read where the step may not ask.</summary>
    public const string NobodyAnswers = "$.questions: nobody can answer this step's questions; leave them out, answer with the output, and write what you would have asked under assumptions";

    /// <summary>Why an answer that asks does not read where the step has asked as often as it may.</summary>
    public const string AskedAsOftenAsItMay = "$.questions: the step has asked the person as often as it may; leave them out, answer with the output, and write what you would have asked under assumptions";

    /// <summary>Why an answer with both an output and questions does not read.</summary>
    public const string AskOrAnswer = "$.questions: ask, or answer; an answer with questions has a null output";

    /// <summary>Why an answer whose notes are empty does not read.</summary>
    public const string NotesEmpty = "$.notes: is empty; say what you leave for whoever goes on with this work";

    /// <summary>The shape an assumption has as the envelope says it, which its record's own rule is read on.</summary>
    private static readonly JsonObject AssumptionShape = AgentEnvelope.Assumption();

    /// <summary>The shape a question has as the envelope says it, which its record's own rule is read on.</summary>
    private static readonly JsonObject QuestionShape = AgentEnvelope.Question();

    private readonly AgentOutput _output;
    private readonly JsonObject _step;
    private readonly JsonObject _members;
    private readonly ILineMask _mask;
    private int _repairs;

    /// <summary>Each output handed back to be put right in this run, as it was given: one given again is the agent's word that it cannot put right what is left.</summary>
    private readonly List<JsonNode> _handedBack = [];

    /// <summary>The fewest problems an output handed back was found to have; null before the first.</summary>
    private int? _fewest;

    /// <summary>The gate of one run's answers.</summary>
    /// <param name="output">The output the run is to produce.</param>
    /// <param name="mask">The run's mask.</param>
    public StructuredOutputGate(AgentOutput output, ILineMask mask)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _mask = mask ?? throw new ArgumentNullException(nameof(mask));
        _step = DssHarness.Core.Json.JsonDepth.ParseNode(output.Schema) as JsonObject ?? throw new ArgumentException("The output's schema is no JSON object.", nameof(output));
        _members = AgentEnvelope.Members(output);
        Envelope = AgentEnvelope.Schema(output);
    }

    /// <summary>The envelope the run's answer is asked in, as JSON (<see cref="AgentEnvelope.Schema"/>).</summary>
    public string Envelope { get; }

    /// <summary>The message that sends an answer back, naming each problem by its path in the answer.</summary>
    /// <param name="problems">What does not read, each one a path and what is wrong there.</param>
    /// <param name="keeps">Whether the agent gave an output, whose members its next answer may leave out.</param>
    /// <param name="kept">The members the answer left out, which kept their last values.</param>
    /// <param name="found">What the steps that judge the answer find wrong with the members that read; null for nothing.</param>
    public static string Repair(IReadOnlyList<string> problems, bool keeps = false, IReadOnlyList<string>? kept = null, IReadOnlyList<string>? found = null)
    {
        ArgumentNullException.ThrowIfNull(problems);

        return "Your answer does not read against the schema it was asked for:\n"
            + string.Concat(problems.Select(problem => $"- {problem}\n"))
            + (found is [_, ..] ? $"The check that reads it next finds this wrong with what does read:\n{string.Concat(found.Select(problem => $"- {problem}\n"))}" : string.Empty)
            + (keeps ? $"Answer again, as the schema says. {OnlyWhatChanges}{KeptSaid(kept)}" : "Answer again, whole, as the schema says.");
    }

    /// <summary>What an agent whose output was sent back may leave out of its next answer.</summary>
    private const string OnlyWhatChanges = "Under output, give only the members that change, each whole: one you leave out keeps its last value.";

    /// <summary>Which members the answer sent back left out, as a sentence after the rule; nothing where it left out none.</summary>
    private static string KeptSaid(IReadOnlyList<string>? kept) => kept is [_, ..] ? $" Kept so in this answer: {string.Join(", ", kept)}." : string.Empty;

    /// <summary>
    /// The message that hands an output that reads back to be put right, naming each thing the step that reads it finds
    /// wrong, and how the agent says it cannot put one right.
    /// </summary>
    /// <param name="problems">What the step that reads the output finds wrong with it, each as that step words it.</param>
    /// <param name="kept">The members the answer left out, which kept their last values.</param>
    /// <param name="cited">Those of <paramref name="problems"/> no step after the answer reads: a citation of no call, which ends the run where it stays.</param>
    /// <param name="judged">Whether a step after the answer reads any of the others.</param>
    public static string Correction(IReadOnlyList<string> problems, IReadOnlyList<string>? kept = null, IReadOnlyList<string>? cited = null, bool judged = true)
    {
        ArgumentNullException.ThrowIfNull(problems);

        return "Your answer reads against its schema, and the check that reads it next finds this wrong with it:\n"
            + string.Concat(problems.Select(problem => $"- {problem}\n"))
            + $"Answer again, with each put right. {OnlyWhatChanges}{KeptSaid(kept)}"
            + (cited is { Count: > 0 }
                ? $" Give {string.Join(", ", cited.Select(PlaceOf))} the number of a call of your work that its schema takes, or give the member that holds it again without it: where one stands as it does now, your answer ends as one that does not read, an empty output too."
                : string.Empty)
            + (judged
                ? $" Where {(cited is { Count: > 0 } ? "any other" : "one")} cannot be put right in your answer, answer with an empty output, {{}}, and say why in your notes: the check then records what is still wrong."
                : string.Empty);
    }

    /// <summary>Why <paramref name="answer"/> does not read; empty where it does.</summary>
    /// <param name="answer">The answer, as the client received it; null where it gave none.</param>
    public IReadOnlyList<string> Problems(JsonNode? answer) => Read(answer, string.Empty).Problems;

    /// <summary>Whether <paramref name="answer"/> reads, the members its output leaves out as the agent gave them last: asked alone, it sends nothing back and counts nothing.</summary>
    /// <param name="answer">The answer, as the client received it; null where it gave none.</param>
    public bool Reads(JsonNode? answer) => Problems(Whole(answer).Answer).Count == 0;

    private const string NullOutput = "$.output: is null; answer with the output, as its schema says";
    private const string NullAskingNothing = "$.output: is null, and the answer asks nothing; answer with the output, as its schema says, or ask the person under questions";

    /// <summary>
    /// Whether <paramref name="answer"/> is a handoff but for the word that it has no output: its output is null or left out, and
    /// all else of it reads. One that holds any output is the step's answer in part, and one that asks the person is a question.
    /// </summary>
    /// <param name="answer">The answer, as the client received it.</param>
    public bool IsHandoff(JsonNode? answer)
    {
        if (answer is not JsonObject given || given[AgentEnvelope.Output] is not null)
        {
            return false;
        }

        var said = (JsonObject)given.Copy();
        said[AgentEnvelope.Output] = null;

        return Problems(said) is [NullOutput or NullAskingNothing];
    }

    /// <summary>
    /// The run's end on <paramref name="answer"/>: <see cref="AgentRunStatus.Completed"/> or
    /// <see cref="AgentRunStatus.Asked"/> where it reads - the person asked said by a <see cref="PersonAsked"/> - and
    /// <see cref="AgentRunStatus.InvalidOutput"/> where it does not and its repairs are spent; else null, the answer sent
    /// back with its problems by <paramref name="sendBack"/>, the repair said by an <see cref="OutputRepair"/> - or, where
    /// it reads and a step that reads it finds it wrong (<see cref="AgentOutput.Corrections"/>), handed back to be put
    /// right, said by an <see cref="OutputCorrection"/>, unless the output is one this run handed back already.
    /// </summary>
    /// <param name="answer">The answer, as the client received it; null where it gave none.</param>
    /// <param name="text">The answer's text.</param>
    /// <param name="events">Where the run's events go.</param>
    /// <param name="sendBack">Sends the agent the message a repair or a correction is, in the same conversation.</param>
    public async Task<AgentRunResult?> CheckedAsync(JsonNode? answer, string text, IAgentEventSink events, Func<string, Task> sendBack)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(sendBack);

        var asGiven = answer;
        (answer, var kept) = Whole(answer);
        var (problems, ended, partly) = Read(answer, text);

        if (ended is not null)
        {
            if (ended.Status == AgentRunStatus.Asked)
            {
                await events.EmitAsync(new PersonAsked(ended.Questions)).ConfigureAwait(false);
            }
            else if ((_output.Calls is not null || _output.Corrections is not null)
                && ended.StructuredOutput is { } written
                && DssHarness.Core.Json.JsonDepth.ParseNode(written) is { } output)
            {
                var given = DssHarness.Core.Json.JsonWalk.Copy(output)!;
                List<string> wrong = [];
                List<string> none = [];
                var judged = false;

                // What the answer cites is filled in from the harness's own record before anything reads the output.
                if (_output.Calls is { } calls)
                {
                    wrong.AddRange(AgentCitations.Fill(_step, output, calls, DssHarness.Core.Json.JsonPlace.Root.Member(AgentEnvelope.Output)));
                    none = CitedNoCall(output, wrong);
                    judged = wrong.Count(static problem => problem.StartsWith("$.", StringComparison.Ordinal)) > none.Count;
                    ended = ended with { StructuredOutput = output.ToText() };
                }

                // What a step that reads the output judges is that step's to refuse; what it cites wrong anywhere else nobody would.
                AgentRunResult AsGiven() => none.Count > 0 ? AgentEndings.CitedNoCall(none, _mask) with { FinalText = Given(answer) } : ended;

                if (_handedBack.Any(earlier => DssHarness.Core.Json.JsonWalk.Same(earlier, given)))
                {
                    return AsGiven();
                }

                if (_output.Corrections is { } corrections)
                {
                    var refused = await corrections(new(output)).ConfigureAwait(false);
                    wrong.AddRange(refused);
                    judged |= refused.Count > 0;
                }

                if (wrong.Count == 0)
                {
                    return ended;
                }

                // An agent that puts right one after another is asked for as long as it does; one that comes no further, though it is found
                // wrong for something else each time, is asked while the model has a try left, and ends then as one that says it cannot.
                if (!(wrong.Count < _fewest) && !_output.Tries.Take())
                {
                    return AsGiven();
                }

                _fewest = Math.Min(_fewest ?? int.MaxValue, wrong.Count);

                // An output a step that reads it finds wrong - read as the step's record will hold it, and the step that
                // reads it will - is the agent's to put right, in its own conversation and counted with no repair; one it
                // gave already ends the run as given, for that is its word that it cannot.
                _handedBack.Add(given);
                _output.Given.Output = given as JsonObject;
                await events.EmitAsync(new OutputCorrection(_handedBack.Count, [.. wrong.Select(_mask.Redact)]) { Output = Said() }).ConfigureAwait(false);
                await sendBack(Correction(wrong, kept, none, judged)).ConfigureAwait(false);

                return null;
            }

            return ended;
        }

        if (!_output.Tries.Take())
        {
            // The answer its end refuses is kept in the end itself, as each one sent back is in the repair's event.
            return AgentEndings.InvalidOutput(_repairs, problems, _mask) with { FinalText = Given(answer) };
        }

        _repairs++;

        if ((answer as JsonObject)?[AgentEnvelope.Output] is JsonObject wanting)
        {
            _output.Given.Output = (JsonObject)StoredStream.Masked(KeptOf(wanting, problems), _mask)!;
        }

        var found = partly is null ? [] : await FoundOfAsync(partly, problems).ConfigureAwait(false);
        await events.EmitAsync(new OutputRepair(_repairs, [.. problems.Concat(found).Select(_mask.Redact)], Given(asGiven)) { Output = Said() }).ConfigureAwait(false);
        await sendBack(Repair(problems, keeps: _output.Given.Output is not null, kept, found)).ConfigureAwait(false);

        return null;
    }

    /// <summary>
    /// What is wrong with the members of <paramref name="output"/> that read, where <paramref name="problems"/> say others do not: each citation of no such call, and what the steps that
    /// judge the answer find by those members alone. Nothing where a problem is of the output whole, for then no member is known to stand.
    /// </summary>
    private async Task<IReadOnlyList<string>> FoundOfAsync(JsonObject output, IReadOnlyList<string> problems)
    {
        if (_output.Calls is null && _output.Corrections is null)
        {
            return [];
        }

        // One the schema requires and the answer leaves out reads no more than one that is wrong: each is a problem of the output itself, and the only ones of it that say which member.
        var absent = (_step["required"] as JsonArray ?? []).Select(name => name!.GetValue<string>()).Where(name => !output.ContainsKey(name)).ToList();
        var unread = output.Select(member => member.Key).Where(name => problems.Any(problem => IsOf(problem, name))).Concat(absent).ToHashSet(StringComparer.Ordinal);

        if (problems.Count(problem => problem.StartsWith($"$.{AgentEnvelope.Output}", StringComparison.Ordinal) && !unread.Any(name => IsOf(problem, name))) > absent.Count)
        {
            return [];
        }

        // Its own copy, masked as an output that reads is, less what does not read: a citation there is none to fill in.
        var read = (JsonObject)DssHarness.Core.Json.JsonDepth.ParseNode(Masked(DssHarness.Core.Json.JsonWalk.Copy(output)!))!;

        foreach (var name in unread)
        {
            read.Remove(name);
        }

        List<string> found = [];

        if (_output.Calls is { } calls)
        {
            found.AddRange(AgentCitations.Fill(_step, read, calls, DssHarness.Core.Json.JsonPlace.Root.Member(AgentEnvelope.Output)));
        }

        if (_output.Corrections is { } corrections)
        {
            found.AddRange(await corrections(new(read) { Unread = unread }).ConfigureAwait(false));
        }

        return found;
    }

    /// <summary>Those of <paramref name="wrong"/>, what the citations of <paramref name="output"/> get wrong, that stand in a member no step after it judges (<see cref="AgentOutput.JudgedAfter"/>).</summary>
    private List<string> CitedNoCall(JsonNode output, List<string> wrong)
        =>
        [
            .. (output as JsonObject ?? [])
                .Select(member => (member.Key, Wrong: wrong.Where(problem => IsOf(problem, member.Key)).ToList()))
                .Where(member => member.Wrong.Count > 0 && _output.JudgedAfter?.Invoke(output, member.Key) != true)
                .SelectMany(member => member.Wrong),
        ];

    /// <summary>The place <paramref name="problem"/> says first: what stands before its colon.</summary>
    private static string PlaceOf(string problem) => problem.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at ? problem[..at] : problem;

    /// <summary>Whether <paramref name="problem"/> is of the output's member <paramref name="name"/>, or of something in it: each says its place first.</summary>
    private static bool IsOf(string problem, string name)
    {
        var at = $"$.{AgentEnvelope.Output}.{name}";

        return problem.StartsWith(at, StringComparison.Ordinal) && problem.Length > at.Length && problem[at.Length] is ':' or '.' or '[';
    }

    /// <summary>
    /// <paramref name="answer"/> with each member its output leaves out as the agent gave it last, and those members; as it is
    /// where no output was sent back before it, or it holds none.
    /// </summary>
    private (JsonNode? Answer, IReadOnlyList<string> Kept) Whole(JsonNode? answer)
    {
        if (_output.Given.Output is not { } last || (answer as JsonObject)?[AgentEnvelope.Output] is not JsonObject given)
        {
            return (answer, []);
        }

        List<string> kept = [.. last.Select(member => member.Key).Where(name => !given.ContainsKey(name))];

        if (kept.Count == 0)
        {
            return (answer, []);
        }

        var whole = (JsonObject)DssHarness.Core.Json.JsonWalk.Copy(answer)!;

        foreach (var name in kept)
        {
            whole[AgentEnvelope.Output]![name] = DssHarness.Core.Json.JsonWalk.Copy(last[name]);
        }

        return (whole, kept);
    }

    /// <summary>What an answer after <paramref name="output"/>, which read as <paramref name="problems"/> say, may leave out: each member the schema names, but one it does not require that read wrong.</summary>
    private JsonObject KeptOf(JsonObject output, IReadOnlyList<string> problems)
    {
        var named = _step["properties"] as JsonObject;
        var required = (_step["required"] as JsonArray ?? []).Select(name => name!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var kept = new JsonObject();

        foreach (var (name, value) in output)
        {
            if (named?.ContainsKey(name) == true && (required.Contains(name) || !problems.Any(problem => IsOf(problem, name))))
            {
                kept[name] = DssHarness.Core.Json.JsonWalk.Copy(value);
            }
        }

        return kept;
    }

    /// <summary>The output sent back as its event holds it: a copy of its own of what is kept, which is held masked.</summary>
    private JsonObject? Said() => (JsonObject?)DssHarness.Core.Json.JsonWalk.Copy(_output.Given.Output);

    /// <summary>An answer that did not read, as the agent gave it, masked; null where it gave none.</summary>
    private string? Given(JsonNode? answer) => answer is null ? null : Masked(DssHarness.Core.Json.JsonWalk.Copy(answer)!);

    /// <summary>What is wrong with <paramref name="text"/> where it would be an answer but that an object of it writes a name twice; null otherwise.</summary>
    private static string? NameTwice(string text)
    {
        try
        {
            _ = DssHarness.Core.Json.JsonDepth.ParseNode(text);
            return null;
        }
        catch (DssHarness.Core.Json.JsonNameTwiceException twice)
        {
            return $"$: {twice.Message}";
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>What does not read of <paramref name="answer"/>, with the output it gave where it gave one, as the schema spells it; or the run's end where it all does.</summary>
    private (IReadOnlyList<string> Problems, AgentRunResult? Ended, JsonObject? Output) Read(JsonNode? answer, string text)
    {
        if (answer is not JsonObject envelope)
        {
            return ([NameTwice(text) ?? NoObject], null, null);
        }

        var problems = new List<string>();
        var offered = AgentEnvelope.Offers(_output);
        var members = envelope;

        if (!offered && envelope.ContainsKey(AgentEnvelope.Questions))
        {
            // Told why, rather than that the schema says no such member: the agent is to write them down instead.
            problems.Add(_output.AskRounds is null ? NobodyAnswers : AskedAsOftenAsItMay);
            members = (JsonObject)envelope.Copy();
            members.Remove(AgentEnvelope.Questions);
        }

        problems.AddRange(JsonSchemaSubset.Problems(_members, members));

        if (envelope[AgentEnvelope.Notes] is JsonValue notes && notes.GetValueKind() == JsonValueKind.String && string.IsNullOrWhiteSpace(notes.GetValue<string>()))
        {
            problems.Add(NotesEmpty);
        }

        var questions = offered ? envelope[AgentEnvelope.Questions] as JsonArray : null;
        var asks = questions is { Count: > 0 };

        // Each assumption and question is held to its record's own rules - those no schema says - once it has the record's
        // shape: one that has not has its problems from the envelope's check already.
        problems.AddRange(RecordProblems(envelope[AgentEnvelope.Assumptions] as JsonArray, AgentEnvelope.Assumptions, AssumptionShape, (AgentAssumption assumption) => assumption.Problems()));
        problems.AddRange(RecordProblems(questions, AgentEnvelope.Questions, QuestionShape, (AgentQuestion question) => question.Problems()));

        JsonNode? output = null;

        if (envelope.TryGetPropertyValue(AgentEnvelope.Output, out var given))
        {
            if (given is null)
            {
                if (!asks)
                {
                    problems.Add(offered ? NullAskingNothing : NullOutput);
                }
            }
            else if (asks)
            {
                problems.Add(AskOrAnswer);
            }
            else
            {
                output = JsonSchemaSubset.Respelled(_step, given);
                var schema = JsonSchemaSubset.Problems(_step, output, $"$.{AgentEnvelope.Output}");
                problems.AddRange(schema);

                // The step's own rules read an output the schema holds, so they are asked only of one that reads against it.
                if (schema.Count == 0 && _output.Holds is { } holds && output is not null)
                {
                    problems.AddRange(holds(output).Select(problem => $"$.{AgentEnvelope.Output}.{problem}"));
                }
            }
        }

        if (problems.Count > 0)
        {
            return (problems, null, output as JsonObject);
        }

        var said = _mask.Redact(envelope[AgentEnvelope.Notes]!.GetValue<string>());
        IReadOnlyList<AgentAssumption> assumed = [.. envelope[AgentEnvelope.Assumptions]!.AsArray().Select(item => Record<AgentAssumption>(item).MaskedBy(_mask))];

        return ([], asks
            ? new AgentRunResult(AgentRunStatus.Asked, FinalText: StoredStream.MaskedJson(text, _mask), Notes: said)
            {
                Assumptions = assumed,
                Questions = [.. questions!.Select(item => Record<AgentQuestion>(item).MaskedBy(_mask))],
            }
            : new AgentRunResult(AgentRunStatus.Completed, FinalText: StoredStream.MaskedJson(text, _mask), StructuredOutput: Masked(output!), Notes: said)
            {
                Assumptions = assumed,
            },
            null);
    }

    /// <summary>
    /// <paramref name="output"/> as JSON, masked: each string where it stands before it is written - for JSON escapes a
    /// secret written in it, past a mask that reads the written text - then the written text, for the names of its members.
    /// </summary>
    /// <param name="output">The output, the gate's own copy; masked in place.</param>
    private string Masked(JsonNode output) => _mask.Redact(StoredStream.Masked(output, _mask)!.ToText());

    /// <summary>An item the envelope's check passed, read as the record it is: its members are the record's (<see cref="AgentEnvelope.Member"/>).</summary>
    private static T Record<T>(JsonNode? item) => DssHarness.Core.Json.JsonDepth.ReadAs<T>(item, JsonStateFile.Options)!;

    /// <summary>
    /// What is wrong with each item of the envelope's <paramref name="list"/> that has its record's <paramref name="shape"/>,
    /// by the record's own rule, each problem named by its path in the answer.
    /// </summary>
    private static IEnumerable<string> RecordProblems<T>(JsonArray? items, string list, JsonObject shape, Func<T, IReadOnlyList<string>> problems)
        => (items ?? []).SelectMany((item, at) => JsonSchemaSubset.Problems(shape, item).Count > 0
            ? []
            : problems(Record<T>(item)).Select(problem => $"$.{list}[{at}].{problem}"));
}
