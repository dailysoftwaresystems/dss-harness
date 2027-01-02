using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>The numbers an agent's calls are answered with, and the citations by them an answer's schema asks (<see cref="AgentCallLog"/>, <see cref="AgentCitations"/>).</summary>
public sealed class AgentCallLogTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// The agent's calls are counted from 1 and on: over its steps, over two steps at work beside each other, and over a later
    /// start of a step, for the count is the log's. A later page of an answer carries the first's number, however the ask's page
    /// is written, and the same ask made anew counts anew. Red where a step starts its own count, or a page counts as a call.
    /// </summary>
    [Fact]
    public void TheCount_GoesOnOverTheAgentsSteps_AndAPageCarriesTheFirstsNumber()
    {
        var one = Log("one");
        var two = Log("two");

        Assert.Equal(1, one.Take("a", "graph", """{"op":"sites","text":"x"}""", "page 1 of 3 · 210 results · ask again with page: 2 for the next\nsrc/a.cs:1", ok: true, Token));
        Assert.Equal(2, two.Take("b", "search_files", """{"pattern":"x"}""", "none", ok: true, Token));
        Assert.Equal(1, one.Take("c", "graph", """{"op":"sites","text":"x","page":2}""", "page 2 of 3 · 210 results", ok: true, Token));
        Assert.Equal(3, one.Take("d", "graph", """{"op":"sites","text":"x"}""", "a\nb", ok: true, Token));
        Assert.Equal(4, Log("one").Take("e", "measure", """{"cell":"x"}""", """{"cell":"x","result":"failed"}""", ok: false, Token));

        Assert.Equal((1, 3, 2, "zz"), (one.NumberOf("c"), one.NumberOf("d"), one.NumberOf("b"), one.IdOf("zz")));
        Assert.Equal(("d", "d"), (one.IdOf("3"), one.IdOf("call 3")));
        Assert.Equal(
            [
                "call 1: graph {\"op\":\"sites\",\"text\":\"x\"} - page 1 of 3, 210 results",
                "call 2: search_files {\"pattern\":\"x\"} - none",
                "call 3: graph {\"op\":\"sites\",\"text\":\"x\"} - 2 lines",
                "call 4: measure {\"cell\":\"x\"} - failed",
            ],
            AgentCallLog.Read(_harness.FileSystem, _temp.Path).Select(call => call.Said));
        Assert.Equal(["one", "two", "one", "one"], AgentCallLog.Read(_harness.FileSystem, _temp.Path).Select(call => call.Step));
        Assert.Equal([4], two.OfKind(AgentCallLog.Measure).Select(call => call.Call));
        Assert.Equal([1, 2, 3], two.OfKind(AgentCallLog.Search).Select(call => call.Call));
    }

    /// <summary>A number stands on the answer's first line, or first inside an answer that is a JSON object. Red where a JSON answer stops being one.</summary>
    [Theory]
    [InlineData("src/a.cs:1", false, "call 7\nsrc/a.cs:1")]
    [InlineData("{\"passed\":true}", true, "{\"call\":7,\"passed\":true}")]
    [InlineData("{}", true, "{\"call\":7}")]
    [InlineData("the leg is not declared", true, "call 7\nthe leg is not declared")]
    public void AnAnswer_SaysItsNumberFirst(string answer, bool json, string numbered)
        => Assert.Equal(numbered, AgentCallLog.Numbered(answer, 7, json));

    /// <summary>Counting a call costs the same however many came before it. Red where each reads the log again whole.</summary>
    [Fact]
    public void EveryCall_IsCountedInStepsThatDoNotGrowWithTheCallsBeforeIt()
    {
        var at = 0;

        LinearWork.Holds(
            size =>
            {
                var log = new AgentCallLog(_harness.FileSystem, Path.Combine(_temp.Path, $"n{at++}"), "one", TimeProvider.System);

                return () =>
                {
                    for (var call = 1; call <= size; call++)
                    {
                        Assert.Equal(call, log.Take($"id{call}", "graph", "{}", "none", ok: true, Token));
                    }
                };
            },
            100);
    }

    /// <summary>
    /// Every citation of an output - in a list, in one of a place's shapes, behind a reference - is filled in with what the
    /// engine recorded of the call; one that names no call, or one of another kind, is said where it stands, the calls it may be
    /// listed once a kind, and is filled in saying so. What is no citation is left as it is.
    /// </summary>
    [Fact]
    public void ACitation_IsFilledInWhereverItsSchemaSaysIt_AndAWrongOneIsSaidWithTheCallsItMayBe()
    {
        var log = Log("one");
        log.Take("a", "search_files", """{"pattern":"x"}""", "none", ok: true, Token);
        log.Take("b", "measure", """{"cell":"x"}""", """{"result":"passed"}""", ok: true, Token);
        var schema = JsonNode.Parse("""
            {"type":"object","properties":{
              "searches":{"type":"array","items":{"$ref":"#/$defs/search"}},
              "cells":{"type":"array","items":{"anyOf":[{"type":"object","properties":{"call":{"type":"integer","cites":"measure"}}},{"type":"object","properties":{"why":{"type":"string"}}}]}},
              "any":{"type":"integer","cites":"call"},"count":{"type":"integer"}},
             "$defs":{"search":{"type":"integer","cites":"search"}}}
            """)!.AsObject();
        var right = JsonNode.Parse("""{"searches":[1],"cells":[{"call":2},{"why":"none"}],"any":2,"count":1}""")!;

        Assert.Empty(AgentCitations.Fill(schema, right, log, JsonPlace.Root));
        Assert.Equal(
            """{"searches":[{"call":1,"tool":"search_files","asked":"{\"pattern\":\"x\"}","found":"none"}],"cells":[{"call":{"call":2,"tool":"measure","asked":"{\"cell\":\"x\"}","found":"passed"}},{"why":"none"}],"any":{"call":2,"tool":"measure","asked":"{\"cell\":\"x\"}","found":"passed"},"count":1}""",
            right.ToJsonString(AgentEnvelope.Written));

        // Filled in already, nothing of it is a number to fill in again.
        var once = right.ToJsonString();
        Assert.Empty(AgentCitations.Fill(schema, right, log, JsonPlace.Root));
        Assert.Equal(once, right.ToJsonString());

        var wrong = JsonNode.Parse("""{"searches":[2,9],"cells":[{"call":1}],"any":1,"count":1}""")!;

        Assert.Equal(
            [
                "$.searches[0]: call 2 is a call of measure, no search",
                "$.searches[1]: 9 is the number of no call of this work",
                "$.cells[0].call: call 1 is a call of search_files, no measure",
                "the searches of this work, each cited by its number alone:\n  call 1: search_files {\"pattern\":\"x\"} - none",
                "the measures of this work, each cited by its number alone:\n  call 2: measure {\"cell\":\"x\"} - passed",
            ],
            AgentCitations.Fill(schema, wrong, log, JsonPlace.Root));
        Assert.Equal("""{"call":9,"tool":"","asked":"","found":"9 is the number of no call of this work"}""", wrong["searches"]![1]!.ToJsonString(AgentEnvelope.Written));
        Assert.Equal(["$.any: 1 is the number of no call of this work", "this work made no call a record can cite"], AgentCitations.Fill(schema, JsonNode.Parse("""{"any":1}""")!, new AgentCallLog(_harness.FileSystem, Path.Combine(_temp.Path, "none"), "one", TimeProvider.System), JsonPlace.Root));
    }

    /// <summary>
    /// An issue an answer reports is shown by the calls it cites, each said with what it asked and found, and by its own words
    /// where no call showed it; one of 0.7.2, whose evidence is a text, reads as it did. Red where a cited call reads as nothing.
    /// </summary>
    [Fact]
    public void AnIssuesEvidence_SaysEachCallItCites_AndItsWords()
    {
        static string Read(string evidence)
            => Assert.Single(DssHarness.Core.Orchestration.Flow.FlowPreExistingReport.In(JsonNode.Parse($$"""{"preExisting":[{"title":"t","description":"d","where":["a"],"evidence":{{evidence}},"blocks":false}]}"""))).Evidence;

        Assert.Equal(
            "call 7: view_file {\"path\":\"a.cs\"} - 12 lines, the baseline's red leg",
            Read("""[{"call":7,"tool":"view_file","asked":"{\"path\":\"a.cs\"}","found":"12 lines"},"the baseline's red leg"]"""));
        Assert.Equal("read the file and saw it", Read("\"read the file and saw it\""));
        Assert.Null(AgentCitations.SaidOf(JsonNode.Parse("""{"why":"none"}""")));
    }

    /// <summary>
    /// <c>cites</c> says an integer's kind of call: any other kind, and any other type, is refused where the schema is checked;
    /// a client is sent the integer without it; and a reader of the output kept reads an object there, never the integer.
    /// </summary>
    [Fact]
    public void TheKeyword_IsAnIntegersAlone_IsSentToNoClient_AndTypesTheOutputKeptAsWhatIsFilledIn()
    {
        var schema = JsonNode.Parse("""{"type":"object","additionalProperties":false,"required":["at"],"properties":{"at":{"type":"integer","cites":"search"}}}""")!;

        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema));
        Assert.Equal(["$.cites: is not one of call, search, measure"], JsonSchemaSubset.SubsetProblems(JsonNode.Parse("""{"type":"integer","cites":"web"}""")!));
        Assert.Equal(["$.cites: only an integer cites a call, by its number"], JsonSchemaSubset.SubsetProblems(JsonNode.Parse("""{"type":"string","cites":"search"}""")!));
        Assert.Equal(["object"], JsonSchemaSubset.Read(schema).Member("at")!.Kinds!);
        Assert.DoesNotContain("cites", AgentEnvelope.Schema(new AgentOutput("o", schema.ToJsonString())), StringComparison.Ordinal);
        Assert.All(
            WorkflowTemplates.Files.Where(file => file.EndsWith(".schema.json", StringComparison.Ordinal)),
            file => Assert.DoesNotContain("\"cites\"", AgentEnvelope.Schema(new AgentOutput("o", WorkflowTemplates.TextOf(file)!)), StringComparison.Ordinal));
    }

    /// <summary>
    /// An answer that cites a call its work never made, sent back for it and given again, ends the run as one that does not read, naming the citation,
    /// where no step after it judges the member it stands in: nobody else would refuse it. One a check judges is that check's, and is
    /// taken as given. What is sent back says which of the two it is: an empty output is the way out of what a check judges, never of the other. Red where either is taken as given.
    /// </summary>
    /// <param name="judged">Whether a check after the answer reads the member.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACitationOfNoCall_GivenAgain_EndsTheRunInvalid_SaveWhereACheckJudgesIt(bool judged)
    {
        var log = Log("one");
        log.Take("a", "search_files", """{"pattern":"x"}""", "none", ok: true, Token);
        const string Schema = """{"type":"object","additionalProperties":false,"required":["evidence","kept"],"properties":{"evidence":{"type":"array","items":{"type":"integer","cites":"call"}},"kept":{"type":"array","items":{"type":"integer","cites":"call"}}}}""";
        var gate = new StructuredOutputGate(new AgentOutput("o", Schema) { Calls = log, JudgedAfter = (_, member) => judged && member == "evidence" }, new Masking());
        var sentBack = new List<string>();

        Task<AgentRunResult?> Given() => gate.CheckedAsync(Envelopes.Of(JsonNode.Parse("""{"evidence":[1,9],"kept":[1]}""")!), "t", new Quiet(), said =>
        {
            sentBack.Add(said);
            return Task.CompletedTask;
        });

        Assert.Null(await Given());
        const string Wrong = "$.output.evidence[1]: 9 is the number of no call of this work";
        const string Give = "Give $.output.evidence[1] the number of a call of your work that its schema takes, or give the member that holds it again without it: where one stands as it does now, your answer ends as one that does not read, an empty output too.";
        const string WayOut = " cannot be put right in your answer, answer with an empty output, {}, and say why in your notes: the check then records what is still wrong.";
        Assert.Contains(Wrong, Assert.Single(sentBack), StringComparison.Ordinal);
        Assert.EndsWith(judged ? $" Where one{WayOut}" : Give, sentBack[0], StringComparison.Ordinal);
        Assert.Equal(judged, !sentBack[0].Contains(Give, StringComparison.Ordinal));
        Assert.EndsWith($" {Give} Where any other{WayOut}", StructuredOutputGate.Correction([Wrong, "$.output.kept: is short"], cited: [Wrong]), StringComparison.Ordinal);

        var ended = (await Given())!;
        Assert.Single(sentBack);
        Assert.Equal(
            judged
                ? (AgentRunStatus.Completed, null)
                : (AgentRunStatus.InvalidOutput, "the answer, sent back for it, still cites what its work never did: $.output.evidence[1]: 9 is the number of no call of this work"),
            (ended.Status, ended.Error));
        Assert.Equal(judged, ended.StructuredOutput is not null);
    }

    private sealed class Quiet : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent happened) => ValueTask.CompletedTask;
    }

    private AgentCallLog Log(string step) => new(_harness.FileSystem, _temp.Path, step, TimeProvider.System);
}
