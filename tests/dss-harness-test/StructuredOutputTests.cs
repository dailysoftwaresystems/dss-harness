using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeApi;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>
/// The envelope every client asks for where a step names an output (<see cref="AgentEnvelope"/>), the gate that reads
/// every answer of it on all three clients (<see cref="StructuredOutputGate"/>), and the copy of it the Claude API is
/// sent (<see cref="ClaudeApiRequest.Sent"/>): check here, strip on send.
/// </summary>
public sealed class StructuredOutputTests
{
    private const string Step = """
        {
          "type": "object", "additionalProperties": false, "required": ["severity", "findings"],
          "properties": {
            "severity": { "type": "string", "enum": ["high", "low", "High-ish"] },
            "kind": { "const": "review" },
            "findings": { "type": "array", "minItems": 2, "maxItems": 4, "description": "What was found.", "items": { "$ref": "#/$defs/finding" } }
          },
          "$defs": { "finding": { "type": "object", "additionalProperties": false, "required": ["at"], "properties": { "at": { "type": "string" } } } }
        }
        """;

    private static readonly JsonObject Output = JsonNode.Parse("""{"severity":"high","findings":[{"at":"a.cs"},{"at":"b.cs"}]}""")!.AsObject();

    private readonly List<AgentEvent> _events = [];
    private readonly List<string> _sentBack = [];

    /// <summary>The shipped workflow's schemas, each by its file, those of the workflows it uses among them.</summary>
    public static TheoryData<string> ShippedSchemas() => [.. WorkflowTemplates.Files.Where(file => file.EndsWith(".schema.json", StringComparison.Ordinal))];

    /// <summary>
    /// A shipped schema read whole, as the engine reads one where a step names it: the definitions its references
    /// share with the schema files beside it taken in, and the references made local.
    /// </summary>
    private static string Whole(string file)
        => JsonSchemaSubset.Shared(
            (JsonObject)JsonNode.Parse(WorkflowTemplates.TextOf(file)!)!,
            beside => JsonNode.Parse(WorkflowTemplates.TextOf(DssHarness.Core.Orchestration.Flow.WorkflowFiles.Beside(file, beside)) ?? "null") as JsonObject).ToJsonString();

    /// <summary>
    /// The envelope holds the step's schema whole as its output, null beside it, the step's definitions at its root where
    /// its references find them - the shared ones taken in, as the engine reads the schema; its notes and assumptions are
    /// required, and questions offered only while the step may ask and has rounds left. Every envelope of every shipped
    /// schema is one the subset reads.
    /// </summary>
    [Theory]
    [MemberData(nameof(ShippedSchemas))]
    public void TheEnvelope_HoldsTheStepsSchemaWhole_AndIsOneTheSubsetReads(string file)
    {
        var schema = Whole(file);

        foreach (var rounds in new int?[] { null, 0, 2 })
        {
            var envelope = JsonNode.Parse(AgentEnvelope.Schema(new AgentOutput("o", schema, AskRounds: rounds)))!.AsObject();
            var step = JsonNode.Parse(schema)!.AsObject();

            // What the engine alone reads of a schema - which member cites a call - is sent to no client.
            AgentCitations.Without(step);
            var definitions = step["$defs"]?.DeepClone();
            step.Remove("$defs");

            // An answer to one sent back gives only what changes, so no client requires a top member of every answer: the words say
            // which the first holds, and the gate holds the whole.
            var required = step["required"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
            step.Remove("required");

            Assert.EndsWith(
                $" Your first answer holds each of {DssHarness.Core.Output.ReportText.Listed(required, "and")}; one that puts right what was sent back holds only those that change.",
                envelope["properties"]!["output"]!["description"]!.GetValue<string>(),
                StringComparison.Ordinal);
            Assert.Empty(JsonSchemaSubset.SubsetProblems(envelope));
            Assert.Equal(["notes", "output", "assumptions"], envelope["required"]!.AsArray().Select(name => name!.GetValue<string>()));
            Assert.True(JsonNode.DeepEquals(new JsonArray(step, new JsonObject { ["type"] = "null" }), envelope["properties"]!["output"]!["anyOf"]));
            Assert.True(JsonNode.DeepEquals(definitions, envelope["$defs"]));
            Assert.Equal(rounds > 0, envelope["properties"]!.AsObject().ContainsKey("questions"));
        }
    }

    /// <summary>An answer that reads completes the run: its output, its notes and what it assumed, each masked; no repair is sent.</summary>
    [Fact]
    public async Task AnAnswerThatReads_CompletesTheRun_WithItsNotesAndAssumptions()
    {
        var answer = Envelopes.Of(Output, "kept sk-1 out of it", [Envelopes.Assumption("the key sk-1", "unused", "nothing reads it")]);

        var ended = await Checked(Gate(), answer, "the text sk-1");

        Assert.NotNull(ended);
        Assert.Equal((AgentRunStatus.Completed, """{"severity":"high","findings":[{"at":"a.cs"},{"at":"b.cs"}]}""", "kept *** out of it", "the text ***"), (ended.Status, ended.StructuredOutput, ended.Notes, ended.FinalText));
        Assert.Equal([new AgentAssumption("the key ***", "unused", "nothing reads it")], ended.Assumptions);
        Assert.Null(ended.Problem());
        Assert.Empty(_events);
        Assert.Empty(_sentBack);
    }

    /// <summary>
    /// What does not read is said by its path in the envelope: no object at all, a member the envelope does not have, the
    /// notes empty or missing, an assumption out of its shape, and the output's own problems under <c>$.output</c> - a bound
    /// of the definition's among them, whatever a client was sent.
    /// </summary>
    [Theory]
    [InlineData("\"text\"", new[] { StructuredOutputGate.NoObject })]
    [InlineData("""{"notes":"n","output":{"severity":"high","findings":[{"at":"a"},{"at":"b"}]},"assumptions":[],"extra":1}""", new[] { "$.extra: is said by no property of the schema" })]
    [InlineData("""{"notes":" ","output":{"severity":"high","findings":[{"at":"a"},{"at":"b"}]},"assumptions":[]}""", new[] { StructuredOutputGate.NotesEmpty })]
    [InlineData("""{"output":{"severity":"high","findings":[{"at":"a"},{"at":"b"}]},"assumptions":[]}""", new[] { "$: 'notes' is required and missing" })]
    [InlineData("""{"notes":"n","output":{"severity":"high","findings":[{"at":"a"},{"at":"b"}]},"assumptions":[{"about":"x"}]}""", new[] { "$.assumptions[0]: 'assumed' is required and missing", "$.assumptions[0]: 'why' is required and missing" })]
    [InlineData("""{"notes":"n","output":{"severity":"urgent","findings":[{"at":"a"}]},"assumptions":[]}""", new[] { "$.output.severity: \"urgent\" is not one of \"high\", \"low\", \"High-ish\"", "$.output.findings: holds 1 item and at least 2 are asked" })]
    [InlineData("""{"notes":"n","output":{"severity":"high","findings":[{"at":"a"},{"at":"b"},{"at":"c"},{"at":"d"},{"at":"e"}]},"assumptions":[]}""", new[] { "$.output.findings: holds 5 items and at most 4 are taken" })]
    [InlineData("""{"notes":"n","output":{"severity":"high","findings":[{"at":"a"},{"nope":1}]},"assumptions":[]}""", new[] { "$.output.findings[1]: 'at' is required and missing", "$.output.findings[1].nope: is said by no property of the schema" })]
    public void WhatDoesNotRead_IsSaidByItsPathInTheEnvelope(string answer, string[] problems)
        => Assert.Equal(problems, Gate().Problems(JsonNode.Parse(answer)));

    /// <summary>
    /// The output is null only where the answer asks: one that asks nothing is sent back, told whether it could have
    /// asked; and an answer with both an output and questions is sent back too.
    /// </summary>
    [Fact]
    public void ANullOutput_IsAnAnswerThatAsks_AndNoOther()
    {
        Assert.Equal(["$.output: is null; answer with the output, as its schema says"], Gate().Problems(Envelopes.Of(null)));
        Assert.Equal(
            ["$.output: is null, and the answer asks nothing; answer with the output, as its schema says, or ask the person under questions"],
            Gate(rounds: 1).Problems(Envelopes.Of(null, questions: [])));
        Assert.Equal([StructuredOutputGate.AskOrAnswer], Gate(rounds: 1).Problems(Envelopes.Of(Output, questions: [Envelopes.Question()])));
        Assert.Empty(Gate(rounds: 1).Problems(Envelopes.Of(Output, questions: [])));
    }

    /// <summary>
    /// An answer that asks where the step may not, or has asked as often as it may, is told so - to write what it would
    /// have asked under its assumptions - and its questions are never read.
    /// </summary>
    [Fact]
    public void AnAnswerThatAsks_WhereNoneCanBeAsked_IsToldSo()
    {
        var asking = Envelopes.Of(null, questions: [new JsonObject { ["question"] = 1 }]);

        Assert.Equal([StructuredOutputGate.NobodyAnswers, "$.output: is null; answer with the output, as its schema says"], Gate().Problems(asking));
        Assert.Equal([StructuredOutputGate.AskedAsOftenAsItMay, "$.output: is null; answer with the output, as its schema says"], Gate(rounds: 0).Problems(asking));
        Assert.Equal([StructuredOutputGate.NobodyAnswers], Gate().Problems(Envelopes.Of(Output, questions: [])));
    }

    /// <summary>
    /// A question is held to its shape: every member, at least two options, and a recommendation that is one of them,
    /// word for word.
    /// </summary>
    [Fact]
    public void AQuestion_IsHeldToItsShape()
    {
        var gate = Gate(rounds: 2);

        Assert.Equal(
            ["$.questions[1].recommended: \"use the cache\" is none of the 2 options; recommend one of them, word for word"],
            gate.Problems(Envelopes.Of(null, questions: [Envelopes.Question(), Envelopes.Question(recommended: "use the cache", options: ["Use the cache", "build again"])])));
        Assert.Equal(
            ["$.questions[0].options: holds 1 item and at least 2 are asked"],
            gate.Problems(Envelopes.Of(null, questions: [Envelopes.Question(options: ["only"])])));
        Assert.Equal(
            ["$.questions[0]: 'why' is required and missing"],
            gate.Problems(Envelopes.Of(null, questions: [new JsonObject(Envelopes.Question().Where(member => member.Key != "why").Select(member => KeyValuePair.Create(member.Key, member.Value?.DeepClone())))])));
        Assert.Equal(
            ["$.questions[0]: \"Which cache?\" is not an object"],
            gate.Problems(Envelopes.Of(null, questions: [JsonValue.Create("Which cache?")])));
    }

    /// <summary>
    /// A question and an assumption that have their shape are held to what no schema says of them, by their records' own
    /// rules, each problem named by its path: every text written - a question's options among them - its options no two
    /// alike, and its recommendation among them. One out of its shape has its shape's problems alone.
    /// </summary>
    [Fact]
    public void AQuestionAndAnAssumption_AreHeldToTheirRecordsOwnRules()
    {
        const string Empty = "is empty; say it, as the schema describes it";
        var gate = Gate(rounds: 2);
        var blank = Envelopes.Question();
        blank["problem"] = " ";
        blank["why"] = string.Empty;

        Assert.Equal([$"$.questions[0].problem: {Empty}", $"$.questions[0].why: {Empty}"], gate.Problems(Envelopes.Of(null, questions: [blank])));
        Assert.Equal(
            ["$.questions[1].options[1]: \"Do X\" stands at options[0] already; each option is a choice of its own"],
            gate.Problems(Envelopes.Of(null, questions: [Envelopes.Question(), Envelopes.Question(recommended: "Do X", options: ["Do X", "Do X"])])));
        Assert.Equal(
            [
                "$.questions[0].options[0]: is empty; each option is a sentence that says what it leads to",
                "$.questions[0].options[1]: is empty; each option is a sentence that says what it leads to",
                $"$.questions[0].recommended: {Empty}",
            ],
            gate.Problems(Envelopes.Of(null, questions: [Envelopes.Question(recommended: string.Empty, options: [string.Empty, string.Empty])])));
        Assert.Equal(
            [$"$.assumptions[1].about: {Empty}", $"$.assumptions[1].why: {Empty}"],
            gate.Problems(Envelopes.Of(Output, assumptions: [Envelopes.Assumption(), Envelopes.Assumption(about: " ", why: string.Empty)])));

        var unshaped = Envelopes.Question();
        unshaped["problem"] = " ";
        unshaped.Remove("why");

        Assert.Equal(["$.questions[0]: 'why' is required and missing"], gate.Problems(Envelopes.Of(null, questions: [unshaped])));
    }

    /// <summary>An output's repairs and the rounds it may ask in are never below naught, given or changed: a count below it would read as spent.</summary>
    [Fact]
    public void AnOutputsRepairsAndRounds_AreNeverBelowNaught()
    {
        var output = new AgentOutput("o", Step, MaxRepairs: 0, AskRounds: 0);

        Assert.Equal(nameof(AgentOutput.MaxRepairs), Assert.Throws<ArgumentOutOfRangeException>(() => new AgentOutput("o", Step, MaxRepairs: -1)).ParamName);
        Assert.Equal(nameof(AgentOutput.AskRounds), Assert.Throws<ArgumentOutOfRangeException>(() => new AgentOutput("o", Step, AskRounds: -1)).ParamName);
        Assert.Equal(nameof(AgentOutput.MaxRepairs), Assert.Throws<ArgumentOutOfRangeException>(() => output with { MaxRepairs = -1 }).ParamName);
        Assert.Equal(nameof(AgentOutput.AskRounds), Assert.Throws<ArgumentOutOfRangeException>(() => output with { AskRounds = -2 }).ParamName);
        Assert.Equal((0, 0, null), (output.MaxRepairs, output.AskRounds, (output with { AskRounds = null }).AskRounds));
    }

    /// <summary>
    /// An assumption's members and a question's are their records' as every record that keeps them is written, in order:
    /// an answer reads as the record it becomes.
    /// </summary>
    [Fact]
    public void TheMembersOfAnAssumptionAndAQuestion_AreTheirRecordsAsWritten()
    {
        static string[] Members(JsonObject shape) => [.. shape["properties"]!.AsObject().Select(member => member.Key)];
        static string[] Written(object record) => [.. JsonSerializer.SerializeToNode(record, record.GetType(), JsonStateFile.Options)!.AsObject().Select(member => member.Key)];

        Assert.Equal(["about", "assumed", "why"], Members(AgentEnvelope.Assumption()));
        Assert.Equal(Written(new AgentAssumption("a", "b", "c")), Members(AgentEnvelope.Assumption()));
        Assert.Equal(["question", "problem", "tried", "means", "options", "recommended", "why", "type", "days", "workaround"], Members(AgentEnvelope.Question()));
        Assert.Equal(Written(new AgentQuestion("q", "p", "t", "m", ["a", "b"], "a", "w", "how", 1, new AgentWorkaround("d", 1, "l"))), Members(AgentEnvelope.Question()));
        Assert.Equal(Written(new AgentWorkaround("d", 1, "l")), Members(AgentEnvelope.Question()["properties"]!["workaround"]!["anyOf"]![0]!.AsObject()));
    }

    /// <summary>An answer that asks ends the run <see cref="AgentRunStatus.Asked"/>, with its questions masked, its notes and its assumptions, said by a <see cref="PersonAsked"/>.</summary>
    [Fact]
    public async Task AnAnswerThatAsks_EndsTheRunAsked_AndSaysItAsksThePerson()
    {
        var answer = Envelopes.Of(null, "stopped before the build sk-1", [Envelopes.Assumption()], [Envelopes.Question("Which cache, sk-1?")]);

        var ended = await Checked(Gate(rounds: 1), answer, "asked");

        Assert.NotNull(ended);
        Assert.Equal((AgentRunStatus.Asked, null, "stopped before the build ***"), (ended.Status, ended.StructuredOutput, ended.Notes));
        var question = Assert.Single(ended.Questions);
        Assert.Equal(("Which cache, ***?", "use the cache"), (question.Question, question.Recommended));
        Assert.Equal(["use the cache", "build again"], question.Options);
        Assert.Single(ended.Assumptions);
        Assert.Null(ended.Problem());
        Assert.Equal(ended.Questions, Assert.IsType<PersonAsked>(Assert.Single(_events)).Questions);
    }

    /// <summary>
    /// A secret the output holds is masked where it stands, before the output is written as JSON: written first, a secret
    /// JSON escapes - a plus, a quote, a letter past ASCII - would pass a mask that reads the written text.
    /// </summary>
    [Fact]
    public async Task ASecretTheOutputHolds_IsMasked_HoweverJsonWritesIt()
    {
        var gate = new StructuredOutputGate(new AgentOutput("o", Step), new Masking("p+ss\"wörd"));

        var ended = await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"p+ss\"wörd"},{"at":"b"}]}""")), "t");

        Assert.Equal("""{"severity":"high","findings":[{"at":"***"},{"at":"b"}]}""", ended!.StructuredOutput);
    }

    /// <summary>
    /// A problem that quotes a secret the answer holds is masked in the repair the run records, and in the error of the
    /// run that ends invalid; the agent, which wrote it, is told it as it was.
    /// </summary>
    [Fact]
    public async Task AProblemThatQuotesASecret_IsMaskedInWhatTheRunRecords()
    {
        var gate = new StructuredOutputGate(new AgentOutput("o", Step, MaxRepairs: 1), new Masking("sk-1"));
        var answer = Envelopes.Of(JsonNode.Parse("""{"severity":"sk-1","findings":[{"at":"a"},{"at":"b"}]}"""));

        Assert.Null(await Checked(gate, answer, "t"));
        var ended = await Checked(gate, answer, "t");

        Assert.Equal(["$.output.severity: \"***\" is not one of \"high\", \"low\", \"High-ish\""], Assert.IsType<OutputRepair>(Assert.Single(_events)).Problems);
        Assert.Equal("the answer did not read against its schema after 1 repairs: $.output.severity: \"***\" is not one of \"high\", \"low\", \"High-ish\"", ended!.Error);
        Assert.Contains("\"sk-1\"", Assert.Single(_sentBack), StringComparison.Ordinal);

        // The answer itself, paid for, is kept with the repair and with the end that refuses it, masked too.
        var kept = Assert.IsType<OutputRepair>(_events[0]).Answer!;
        Assert.Equal("***", (string)JsonNode.Parse(kept)!["output"]!["severity"]!);
        Assert.Equal(kept, ended.FinalText);
    }

    /// <summary>A text an enum or a const holds in another case reads as the schema spells it; one two values match alike is left to the check.</summary>
    [Fact]
    public async Task AValueInAnotherCase_ReadsAsTheSchemaSpellsIt()
    {
        var spelled = await Checked(Gate(), Envelopes.Of(JsonNode.Parse("""{"severity":"HIGH-ISH","kind":"Review","findings":[{"at":"a"},{"at":"b"}]}""")), "t");

        Assert.Equal("""{"severity":"High-ish","kind":"review","findings":[{"at":"a"},{"at":"b"}]}""", spelled!.StructuredOutput);

        const string Alike = """{"type":"object","additionalProperties":false,"required":["a"],"properties":{"a":{"enum":["x","X"]}}}""";
        Assert.Equal(["$.output.a: \"x \" is not one of \"x\", \"X\""], new StructuredOutputGate(new AgentOutput("o", Alike), new Masking()).Problems(Envelopes.Of(JsonNode.Parse("""{"a":"x "}"""))));
        Assert.Equal(JsonNode.Parse("""{"a":"x"}"""), JsonSchemaSubset.Respelled(JsonNode.Parse(Alike)!, JsonNode.Parse("""{"a":"x"}""")), JsonNode.DeepEquals);
    }

    /// <summary>An answer that does not read is sent back with its problems, at most as often as the output says, and the run then ends InvalidOutput.</summary>
    [Fact]
    public async Task AnAnswerThatDoesNotRead_IsSentBack_ThenTheOutputIsInvalid()
    {
        var gate = new StructuredOutputGate(new AgentOutput("o", Step, MaxRepairs: 1), new Masking());

        Assert.Null(await Checked(gate, JsonNode.Parse("[]"), "t"));
        var ended = await Checked(gate, JsonNode.Parse("[]"), "t");

        Assert.Equal((AgentRunStatus.InvalidOutput, $"the answer did not read against its schema after 1 repairs: {StructuredOutputGate.NoObject}"), (ended!.Status, ended.Error));
        Assert.Equal([StructuredOutputGate.Repair([StructuredOutputGate.NoObject])], _sentBack);
        Assert.Equal(1, Assert.IsType<OutputRepair>(Assert.Single(_events)).Attempt);
    }

    /// <summary>
    /// An output that reads against its schema is held to the step's own rules too, where it has any: each problem the
    /// rules find is sent back under <c>$.output</c> as a schema's is, under the same count of repairs - a reviewer naming
    /// a class the item does not have is asked again in its own conversation, never passed on - and an answer the rules
    /// hold completes the run. The rules are asked only of an output the schema holds.
    /// </summary>
    [Fact]
    public async Task AnOutputTheStepsOwnRulesRefuse_IsSentBack_AsASchemasProblemIs()
    {
        var asked = new List<JsonNode>();
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step, MaxRepairs: 1) { Holds = output => { asked.Add(output.DeepClone()); return output["findings"]![1]!["at"]!.GetValue<string>() == "b.cs" ? ["findings[1].at: 'b.cs' is no file of the item's"] : []; } },
            new Masking());

        Assert.Null(await Checked(gate, Envelopes.Of(Output), "t"));
        Assert.Equal([StructuredOutputGate.Repair(["$.output.findings[1].at: 'b.cs' is no file of the item's"], keeps: true)], _sentBack);
        Assert.Equal(["$.output.findings[1].at: 'b.cs' is no file of the item's"], Assert.IsType<OutputRepair>(Assert.Single(_events)).Problems);

        // What the schema refuses is said alone: the rules read only an output the schema holds.
        Assert.Equal(["$.output.findings: holds 1 item and at least 2 are asked"], gate.Problems(Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"b.cs"}]}"""))));
        Assert.Single(asked);

        var ended = await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"a.cs"},{"at":"c.cs"}]}""")), "t");

        Assert.Equal((AgentRunStatus.Completed, """{"severity":"high","findings":[{"at":"a.cs"},{"at":"c.cs"}]}"""), (ended!.Status, ended.StructuredOutput));
        Assert.Equal(2, asked.Count);
    }

    /// <summary>
    /// An output that reads, which a step that judges it finds wrong - a plan its check refuses - is handed back to be put
    /// right in the same conversation, said by an <see cref="OutputCorrection"/>, and counted with the repairs, one try for each that is no
    /// better than the best before it: a corrected one completes the run. One the schema refuses is repaired
    /// as ever, the step asked of the members that read (<see cref="AnOutputThatDoesNotReadWhole_IsJudgedByTheMembersThatDo"/>).
    /// </summary>
    [Fact]
    public async Task AnOutputAStepThatJudgesItFindsWrong_IsHandedBackToBePutRight_InTheOneCountOfItsRepairs()
    {
        var asked = new List<JsonNode>();
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step, MaxRepairs: 2) { Corrections = given => { if (given.Unread.Count > 0) { return Task.FromResult<IReadOnlyList<string>>([]); } asked.Add(given.Output.DeepClone()); return Task.FromResult<IReadOnlyList<string>>(given.Output["findings"]![1]!["at"]!.GetValue<string>() == "b.cs" ? ["work item 'one' owns 'b.cs' and must not touch it"] : []); } },
            new Masking());

        // The schema refuses the first answer: repaired, one of its two tries taken, and the check asked of none of its findings.
        Assert.Null(await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"b.cs"}]}""")), "t"));
        Assert.Empty(asked);

        // The second reads and the check finds it wrong: handed back by the last of them, said as a correction.
        Assert.Null(await Checked(gate, Envelopes.Of(Output), "t"));
        Assert.Equal(
            [
                StructuredOutputGate.Repair(["$.output.findings: holds 1 item and at least 2 are asked"], keeps: true),
                StructuredOutputGate.Correction(["work item 'one' owns 'b.cs' and must not touch it"]),
            ],
            _sentBack);
        Assert.Equal(
            "Your answer reads against its schema, and the check that reads it next finds this wrong with it:\n- work item 'one' owns 'b.cs' and must not touch it\nAnswer again, with each put right. Under output, give only the members that change, each whole: one you leave out keeps its last value. Where one cannot be put right in your answer, answer with an empty output, {}, and say why in your notes: the check then records what is still wrong.",
            _sentBack[1]);
        var correction = Assert.IsType<OutputCorrection>(_events[1]);
        Assert.Equal(1, correction.Round);
        Assert.Equal(["work item 'one' owns 'b.cs' and must not touch it"], correction.Problems);

        // The corrected answer completes the run, its output as given.
        var ended = await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"a.cs"},{"at":"c.cs"}]}""")), "t");

        Assert.Equal((AgentRunStatus.Completed, """{"severity":"high","findings":[{"at":"a.cs"},{"at":"c.cs"}]}"""), (ended!.Status, ended.StructuredOutput));
        Assert.Equal(2, asked.Count);
        Assert.Equal(2, _events.Count);
    }

    /// <summary>
    /// An output that does not read whole is judged by its members that do, and what is found is told in the message that sends it back, so it costs no answer of its own: a member that is wrong, one that is
    /// wanting and none are named to who judges it, never handed over. Nothing is judged where a problem is of no one member, nor once the repairs are spent. Red where a finding waits for the next answer, and
    /// where a member that does not read is judged.
    /// </summary>
    [Fact]
    public async Task AnOutputThatDoesNotReadWhole_IsJudgedByTheMembersThatDo()
    {
        var asked = new List<(string Output, string Unread)>();
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step, MaxRepairs: 4)
            {
                Corrections = given =>
                {
                    asked.Add((given.Output.ToJsonString(), string.Join(',', given.Unread)));
                    return Task.FromResult<IReadOnlyList<string>>(["too high"]);
                },
            },
            new Masking("sk-1"));

        Assert.Null(await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"b.cs"}]}""")), "t"));
        Assert.Equal([("""{"severity":"high"}""", "findings")], asked);
        Assert.Equal(
            "Your answer does not read against the schema it was asked for:\n- $.output.findings: holds 1 item and at least 2 are asked\nThe check that reads it next finds this wrong with what does read:\n- too high\n"
                + "Answer again, as the schema says. Under output, give only the members that change, each whole: one you leave out keeps its last value.",
            Assert.Single(_sentBack));
        Assert.Equal(["$.output.findings: holds 1 item and at least 2 are asked", "too high"], Assert.IsType<OutputRepair>(Assert.Single(_events)).Problems);

        // Its output reads, and what else the answer says does not: judged whole, a secret of it masked.
        var noNotes = Envelopes.Of(JsonNode.Parse("""{"severity":"high","findings":[{"at":"sk-1"},{"at":"b.cs"}]}"""));
        noNotes["notes"] = " ";
        Assert.Null(await Checked(gate, noNotes, "t"));
        Assert.Equal(("""{"severity":"high","findings":[{"at":"***"},{"at":"b.cs"}]}""", string.Empty), asked[^1]);

        // One wanting, of a run no answer came before.
        var first = new StructuredOutputGate(
            new AgentOutput("o", Step, MaxRepairs: 1) { Corrections = given => { asked.Add((given.Output.ToJsonString(), string.Join(',', given.Unread))); return Task.FromResult<IReadOnlyList<string>>([]); } }, new Masking());
        Assert.Null(await Checked(first, Envelopes.Of(JsonNode.Parse("""{"severity":"high"}""")), "t"));
        Assert.Equal((3, ("""{"severity":"high"}""", "findings")), (asked.Count, asked[^1]));
        Assert.Equal(StructuredOutputGate.Repair(["$.output: 'findings' is required and missing"], keeps: true), _sentBack[^1]);

        // The repairs spent, the run ends and nobody is asked.
        Assert.Equal(AgentRunStatus.InvalidOutput, (await Checked(first, Envelopes.Of(JsonNode.Parse("""{"severity":"none"}""")), "t"))!.Status);
        Assert.Equal(3, asked.Count);
    }

    /// <summary>
    /// An agent that cannot put an output right says so by answering an output it gave already: the run then completes
    /// with that output as given, never invalid, for the step that judges it records what is still wrong - and the step is
    /// not asked again of an output it was asked of. Every output handed back is kept, so an agent that goes back to an
    /// earlier one, however it went round, ends the run there; a new wrong output is handed back again.
    /// </summary>
    [Fact]
    public async Task AnOutputGivenAgainAfterItWasHandedBack_CompletesTheRunAsGiven()
    {
        var asked = 0;
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step) { Corrections = _ => { asked++; return Task.FromResult<IReadOnlyList<string>>(["two items own 'a.cs'"]); } },
            new Masking());
        var other = JsonNode.Parse("""{"severity":"low","findings":[{"at":"a.cs"},{"at":"b.cs"}]}""")!;

        Assert.Null(await Checked(gate, Envelopes.Of(Output), "t"));
        Assert.Null(await Checked(gate, Envelopes.Of(other), "t"));

        // The first output again, its members in another order: the same output, and the agent's word that it cannot.
        var ended = await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"findings":[{"at":"a.cs"},{"at":"b.cs"}],"severity":"high"}""")), "t");

        Assert.Equal((AgentRunStatus.Completed, """{"findings":[{"at":"a.cs"},{"at":"b.cs"}],"severity":"high"}"""), (ended!.Status, ended.StructuredOutput));
        Assert.Equal(2, asked);
        Assert.Equal([1, 2], _events.OfType<OutputCorrection>().Select(correction => correction.Round));
        Assert.Equal([StructuredOutputGate.Correction(["two items own 'a.cs'"]), StructuredOutputGate.Correction(["two items own 'a.cs'"])], _sentBack);
    }

    /// <summary>
    /// An agent whose every new output is found wrong for something else is not asked without end: each with no fewer problems than the
    /// best before it takes one of the model's tries, and once none is left the next ends the run as given, for the step that reads it to say what is
    /// wrong. One with fewer each time is asked for as long as that lasts. Red where only an output given again ends it.
    /// </summary>
    /// <param name="fewer">Whether each output has one problem fewer than the last.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOutputWrongForSomethingElseEachTime_IsHandedBackWhileItGetsBetter_AndAsOftenAsItsTriesSay(bool fewer)
    {
        const int Outputs = 12;
        const int Retries = 3;
        var asked = 0;
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step, MaxRepairs: Retries)
            {
                Corrections = _ =>
                {
                    asked++;
                    return Task.FromResult<IReadOnlyList<string>>([.. Enumerable.Range(0, fewer ? Outputs - asked : 1).Select(at => $"problem {at} of answer {asked}")]);
                },
            },
            new Masking());
        AgentRunResult? ended = null;

        while (ended is null)
        {
            Assert.True(asked < Outputs, "the agent is asked without end");
            ended = await Checked(gate, Envelopes.Of(JsonNode.Parse($$"""{"severity":"high","findings":[{"at":"a.cs"},{"at":"{{asked}}.cs"}]}""")), "t");
        }

        Assert.Equal((AgentRunStatus.Completed, fewer ? Outputs : 1 + Retries), (ended.Status, asked));
        Assert.Contains($"{asked - 1}.cs", ended.StructuredOutput, StringComparison.Ordinal);
        Assert.Equal(asked - 1, _sentBack.Count);
    }

    /// <summary>
    /// An answer to one sent back gives only what changes: a member left out keeps its last value, one given replaces it whole,
    /// and the message says which were kept - after a repair and after a correction alike, over every answer sent back. A member
    /// the schema does not name, and one it does not require that read wrong, is taken away by leaving it out. An empty output is
    /// the last one given again, which ends the run as given. Red where an answer has to say again what it said, or where a
    /// value kept hides the one given.
    /// </summary>
    [Fact]
    public async Task AMemberLeftOutOfAnAnswerToOneSentBack_KeepsItsLastValue()
    {
        var read = new List<string>();
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step) { Corrections = given => { if (given.Unread.Count > 0) { return Task.FromResult<IReadOnlyList<string>>([]); } read.Add(given.Output.ToJsonString()); return Task.FromResult<IReadOnlyList<string>>(given.Output["severity"]!.GetValue<string>() == "high" ? ["too high"] : []); } },
            new Masking("sk-1"));

        Assert.Null(await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high","kind":"other","findings":[{"at":"sk-1"}],"extra":1}""")), "t"));
        Assert.EndsWith("Answer again, as the schema says. Under output, give only the members that change, each whole: one you leave out keeps its last value.", _sentBack[0], StringComparison.Ordinal);
        Assert.Equal("""{"severity":"high","findings":[{"at":"***"}]}""", Assert.IsType<OutputRepair>(_events[0]).Output!.ToJsonString());

        // Only the findings, whole: the severity is kept, the two members that may be left out are gone.
        Assert.Null(await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"findings":[{"at":"c.cs"},{"at":"d.cs"}]}""")), "t"));
        Assert.Equal(["""{"findings":[{"at":"c.cs"},{"at":"d.cs"}],"severity":"high"}"""], read);
        Assert.Contains("keeps its last value. Kept so in this answer: severity. Where one cannot", _sentBack[1], StringComparison.Ordinal);
        Assert.Equal("""{"findings":[{"at":"c.cs"},{"at":"d.cs"}],"severity":"high"}""", Assert.IsType<OutputCorrection>(_events[1]).Output!.ToJsonString());

        // An empty output gives the last one again, the agent's word that it cannot put it right.
        var given = await Checked(gate, Envelopes.Of(new JsonObject()), "t");

        Assert.Equal((AgentRunStatus.Completed, """{"findings":[{"at":"c.cs"},{"at":"d.cs"}],"severity":"high"}"""), (given!.Status, given.StructuredOutput));

        // What the first answer leaves out is wanting: nothing was given before it.
        Assert.Equal(["$.output: 'findings' is required and missing"], Gate().Problems(Envelopes.Of(JsonNode.Parse("""{"severity":"low"}"""))));

        // A run that takes the step up between two answers is handed what was sent back.
        var again = new StructuredOutputGate(new AgentOutput("o", Step) { Given = new AgentAnswerGiven(Assert.IsType<OutputCorrection>(_events[1]).Output) }, new Masking());
        var ended = await Checked(again, Envelopes.Of(JsonNode.Parse("""{"severity":"low"}""")), "t");

        Assert.Equal((AgentRunStatus.Completed, """{"severity":"low","findings":[{"at":"c.cs"},{"at":"d.cs"}]}"""), (ended!.Status, ended.StructuredOutput));
    }

    /// <summary>
    /// A secret in an output sent back is masked in all that comes of the value kept: what is held for the next answer, both
    /// events, the output the next answer completes with, and the one a run that takes the step up completes with. Red where any
    /// of them holds it.
    /// </summary>
    [Fact]
    public async Task ASecretInAMemberKept_IsMaskedInAllThatComesOfIt()
    {
        var held = new AgentAnswerGiven();
        var correct = 0;
        var gate = new StructuredOutputGate(
            new AgentOutput("o", Step) { Given = held, Corrections = given => Task.FromResult<IReadOnlyList<string>>(given.Unread.Count == 0 && correct++ == 0 ? ["again"] : []) },
            new Masking("sk-1"));
        const string Kept = """{"severity":"low","findings":[{"at":"***"},{"at":"b"}]}""";

        // Sent back for its schema, then for the step that reads it, its findings left out from there on.
        Assert.Null(await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"none","findings":[{"at":"sk-1"},{"at":"b"}]}""")), "t"));
        Assert.Equal("""{"severity":"none","findings":[{"at":"***"},{"at":"b"}]}""", held.Output!.ToJsonString());
        Assert.Null(await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"low"}""")), "t"));
        Assert.Equal("""{"findings":[{"at":"***"},{"at":"b"}],"severity":"low"}""", Ordered(held.Output));

        var ended = await Checked(gate, Envelopes.Of(JsonNode.Parse("""{"severity":"high"}""")), "t");
        Assert.Equal("""{"findings":[{"at":"***"},{"at":"b"}],"severity":"high"}""", Ordered(JsonNode.Parse(ended!.StructuredOutput!)!.AsObject()));

        var again = new StructuredOutputGate(new AgentOutput("o", Step) { Given = new AgentAnswerGiven(Assert.IsType<OutputCorrection>(_events[1]).Output) }, new Masking("sk-1"));
        Assert.Equal(Kept, (await Checked(again, Envelopes.Of(new JsonObject()), "t"))!.StructuredOutput);

        Assert.Equal([typeof(OutputRepair), typeof(OutputCorrection)], _events.Select(happened => happened.GetType()));
        Assert.DoesNotContain(_events, happened => System.Text.Json.JsonSerializer.Serialize(happened, happened.GetType()).Contains("sk-1", StringComparison.Ordinal));
        Assert.DoesNotContain(_sentBack, said => said.Contains("sk-1", StringComparison.Ordinal));

        static string Ordered(JsonObject output) => new JsonObject(output.OrderBy(member => member.Key, StringComparer.Ordinal).Select(member => KeyValuePair.Create(member.Key, member.Value?.DeepClone()))).ToJsonString();
    }

    /// <summary>
    /// The copy the Claude API is sent moves each bound structured outputs do not take - an array's minItems above one and
    /// every maxItems, and a number's minimum and maximum, as each is written - into that schema's description in words,
    /// keeping a minItems of one; every other word stays.
    /// </summary>
    [Theory]
    [InlineData("""{"type":"array","minItems":2,"description":"What was found."}""", """{"type":"array","description":"What was found. At least 2 items."}""")]
    [InlineData("""{"type":"array","maxItems":1}""", """{"type":"array","description":"At most 1 item."}""")]
    [InlineData("""{"type":"array","minItems":2,"maxItems":4,"description":""}""", """{"type":"array","description":"At least 2 and at most 4 items."}""")]
    [InlineData("""{"type":"array","minItems":1,"maxItems":3}""", """{"type":"array","minItems":1,"description":"At most 3 items."}""")]
    [InlineData("""{"type":"array","minItems":0}""", """{"type":"array","minItems":0}""")]
    [InlineData("""{"type":"integer","minimum":1,"maximum":9,"description":"The size."}""", """{"type":"integer","description":"The size. From 1 to 9."}""")]
    [InlineData("""{"type":"number","minimum":-0.5}""", """{"type":"number","description":"At least -0.5."}""")]
    [InlineData("""{"type":["integer","null"],"maximum":1000,"description":""}""", """{"type":["integer","null"],"description":"At most 1000."}""")]
    [InlineData(
        """{"type":"object","additionalProperties":false,"properties":{"a":{"anyOf":[{"type":"array","minItems":3},{"type":"null"}]},"b":{"$ref":"#/$defs/b"}},"$defs":{"b":{"type":"array","items":{"type":"array","maxItems":2}}}}""",
        """{"type":"object","additionalProperties":false,"properties":{"a":{"anyOf":[{"type":"array","description":"At least 3 items."},{"type":"null"}]},"b":{"$ref":"#/$defs/b"}},"$defs":{"b":{"type":"array","items":{"type":"array","description":"At most 2 items."}}}}""")]
    public void TheCopySentToTheClaudeApi_MovesEveryBoundItDoesNotTake_IntoTheDescription(string schema, string sent)
        => Assert.Equal(sent, ClaudeApiRequest.Sent(schema).ToJsonString());

    /// <summary>
    /// Pinned for every shipped schema: the copy of its envelope the Claude API is sent holds no bound the API refuses,
    /// and differs from the envelope by the bounds it moved alone - each said in its array's description - so the gate
    /// still holds the answer to the whole.
    /// </summary>
    [Theory]
    [MemberData(nameof(ShippedSchemas))]
    public void TheCopySentOfEachShippedSchema_DiffersByTheBoundsItMoved(string file)
    {
        var envelope = JsonNode.Parse(AgentEnvelope.Schema(new AgentOutput("o", Whole(file), AskRounds: 2)))!.AsObject();
        var sent = ClaudeApiRequest.Sent(envelope.ToJsonString());

        Assert.Empty(JsonSchemaSubset.SubsetProblems(sent));

        foreach (var (whole, copy) in JsonSchemaSubset.SchemasIn(envelope).Zip(JsonSchemaSubset.SchemasIn(sent)))
        {
            var least = JsonSchemaSubset.Count(whole["minItems"]);
            var most = JsonSchemaSubset.Count(whole["maxItems"]);
            var moved = least > ClaudeApiRequest.MostLeastItems || most is not null;

            Assert.False(copy.ContainsKey("maxItems"));
            Assert.False(copy.ContainsKey("minimum") || copy.ContainsKey("maximum"));
            Assert.False(JsonSchemaSubset.Count(copy["minItems"]) > ClaudeApiRequest.MostLeastItems);

            if (moved)
            {
                Assert.EndsWith(" items.", copy["description"]!.GetValue<string>(), StringComparison.Ordinal);
                Assert.StartsWith(whole["description"]?.GetValue<string>() ?? string.Empty, copy["description"]!.GetValue<string>(), StringComparison.Ordinal);
            }

            var (bare, bareCopy) = (Bare(whole), Bare(copy));
            Assert.True(JsonNode.DeepEquals(bare, bareCopy), $"{file}: {bare.ToJsonString()} was sent as {bareCopy.ToJsonString()}");
        }
    }

    /// <summary>
    /// The bounds the shipped schemas say, which structured outputs do not take, are each moved: the triage's and the
    /// priority's two options of a stop, the diagnosis's four causes - each in an envelope that offers no question, so the
    /// bound moved is the schema's own - and the two options of a question the envelope asks.
    /// </summary>
    [Fact]
    public void TheShippedBounds_AreEachMovedIntoWords()
    {
        static string Sent(string file, int? rounds = null) => ClaudeApiRequest.Sent(AgentEnvelope.Schema(new AgentOutput("o", Whole($"schemas/{file}.schema.json"), AskRounds: rounds))).ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        Assert.Contains("The choices the person has, at least two, each a sentence that says what it leads to. At least 2 items.", Sent("triage"), StringComparison.Ordinal);
        Assert.Contains("The choices the person has, at least two, each a sentence that says what it leads to. At least 2 items.", Sent("priority"), StringComparison.Ordinal);
        Assert.Contains("Each is shaped as a plan's item - the one definition the plan, a self-audit and a diagnosis share - and sized to one builder's cycle, each deciding item with its classes and each that decides none saying why in noClass. At most 4 items.", Sent("diagnosis"), StringComparison.Ordinal);
        Assert.Contains($"The choices the person has, at least {AgentEnvelope.FewestOptions}, each a sentence that says what it leads to. The person may always answer in their own words instead, so offer no choice for that. At least 2 items.", Sent("summary", rounds: 1), StringComparison.Ordinal);
        Assert.DoesNotContain("maxItems", Sent("diagnosis"), StringComparison.Ordinal);
        Assert.DoesNotContain("\"minItems\":2", Sent("triage"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The plan's work item is said once, as the definition its items and a scope piece's item both refer to: said twice
    /// inline, it made a grammar the Claude API refused as too large (live, 2026-10-26), and the two copies had drifted.
    /// </summary>
    [Fact]
    public void ThePlansWorkItem_IsOneDefinition_ItsTwoPlacesReferTo()
    {
        var plan = JsonNode.Parse(WorkflowTemplates.TextOf("schemas/plan.schema.json")!)!;
        var reference = new JsonObject { ["$ref"] = "#/$defs/workItem" };

        Assert.True(JsonNode.DeepEquals(reference, plan["properties"]!["items"]!["items"]));
        Assert.True(JsonNode.DeepEquals(new JsonArray(reference.DeepClone(), new JsonObject { ["type"] = "null" }), plan["properties"]!["scope"]!["items"]!["properties"]!["item"]!["anyOf"]));
        Assert.Equal("object", plan["$defs"]!["workItem"]!["type"]!.GetValue<string>());
    }

    /// <summary>The envelope said in words, for a client whose wire holds no schema, holds the schema whole.</summary>
    [Fact]
    public void TheEnvelopeInWords_HoldsTheSchemaWhole()
    {
        var schema = AgentEnvelope.Schema(new AgentOutput("o", Step));

        Assert.Equal(
            $"When your work is done, answer with one JSON object and nothing else - no text around it, no code fence - that reads against this JSON schema:\n{schema}",
            AgentEnvelope.InWords(schema));
    }

    /// <summary>A schema with the bounds and the descriptions taken off, and the schemas it holds left out: what the copy sent keeps of it.</summary>
    private static JsonObject Bare(JsonObject schema)
    {
        var bare = new JsonObject();

        foreach (var (name, value) in schema)
        {
            if (name is not ("minItems" or "maxItems" or "minimum" or "maximum" or "description" or "properties" or "items" or "anyOf" or "$defs"))
            {
                bare[name] = value?.DeepClone();
            }
        }

        return bare;
    }

    private static StructuredOutputGate Gate(int? rounds = null) => new(new AgentOutput("o", Step, AskRounds: rounds), new Masking("sk-1"));

    private async Task<AgentRunResult?> Checked(StructuredOutputGate gate, JsonNode? answer, string text)
        => await gate.CheckedAsync(answer, text, new Listening(_events), repair =>
        {
            _sentBack.Add(repair);
            return Task.CompletedTask;
        });

    private sealed class Listening(List<AgentEvent> events) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            events.Add(@event);
            return ValueTask.CompletedTask;
        }
    }
}
