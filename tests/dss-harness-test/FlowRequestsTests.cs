using System.Text.Json;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// <c>questions.jsonl</c> and the run's two request files, <c>stop.json</c> and <c>inbox.json</c>: each reads strictly,
/// refuses what it does not recognise, and takes its own shape alone.
/// </summary>
public sealed class FlowRequestsTests
{
    private static FlowQuestionsFile Questions(params FlowQuestionEntry[] entries)
        => new(1, "r1", DateTimeOffset.Parse("2026-10-20T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture), entries);

    private static FlowQuestionEntry Entry(string id = "q1", string state = "open", string kind = "loopBound", IReadOnlyList<FlowQuestionOption>? options = null)
        => new(
            id,
            state,
            kind,
            DateTimeOffset.Parse("2026-10-20T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            [],
            options ?? [new FlowQuestionOption("more", "one more"), new FlowQuestionOption("abort", "the run ends")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"),
            ProblemShown: new FlowQuestionProblem("what happened"),
            Recommendation: FlowRecommendation.NotSought);

    /// <summary>The questions file refuses an id that is not q&lt;n&gt;, a state no question stands in, one answer alone, and one id held by two questions.</summary>
    [Fact]
    public void TheQuestionsFileRefusesWhatItCannotRead()
    {
        Assert.Contains("not a question's id", Questions(Entry(id: "1")).Problem(), StringComparison.Ordinal);
        Assert.Contains("not a state a question stands in", Questions(Entry(state: "gone")).Problem(), StringComparison.Ordinal);
        Assert.Contains("takes at least two", Questions(Entry(options: [new FlowQuestionOption("alone", "the only answer")])).Problem(), StringComparison.Ordinal);

        var both = Questions(Entry(id: "q2"), Entry(id: "q2"));

        Assert.Contains("one id holds two questions", both.Problem(), StringComparison.Ordinal);
        Assert.Null(Questions(Entry(), Entry(id: "q2", state: "answered")).Problem());
    }

    /// <summary>A question's times are in the one form every record of a run holds, and the file round-trips through its own serialization.</summary>
    [Fact]
    public void AQuestionsFileRoundTrips_InTheOneTimeForm()
    {
        var questions = Questions(
            Entry(),
            new FlowQuestionEntry(
                "q2",
                "answered",
                "pause",
                DateTimeOffset.Parse("2026-10-20T11:30:00Z", System.Globalization.CultureInfo.InvariantCulture),
                [],
                [new FlowQuestionOption("stay", "stay here"), new FlowQuestionOption("go", "go on", Text: true)],
                [new FlowAnswerRecord(
                    "go",
                    DateTimeOffset.Parse("2026-10-20T11:31:00Z", System.Globalization.CultureInfo.InvariantCulture),
                    "split it",
                    new FlowAnswerBy("person", Through: "answer-orchestrator"),
                    "the step ended done")],
                RaisedBy: new FlowQuestionRaisedBy("step", "holding"),
                ProblemShown: new FlowQuestionProblem("what now?", "asked once already", "the rest of the flow waits"),
                Recommendation: FlowRecommendation.NotSought));

        var read = JsonSerializer.Deserialize<FlowQuestionsFile>(JsonSerializer.Serialize(questions, DssHarness.Core.FileSystem.JsonStateFile.Options), DssHarness.Core.FileSystem.JsonStateFile.Options);

        Assert.NotNull(read);
        Assert.Null(read.Problem());
        Assert.Equal(["q1"], read.Open.Select(question => question.Id));
        Assert.Equal("go", read.Of("q2")!.Answers[0].Answer);
        Assert.Equal("answer-orchestrator", read.Of("q2")!.Answers[0].By!.Through);
        var written = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(questions, DssHarness.Core.FileSystem.JsonStateFile.Options))!;

        Assert.Equal("2026-10-20 11:30:00", written["questions"]![1]!["raisedAt"]!.GetValue<string>());
        Assert.Equal("2026-10-20 11:31:00", written["questions"]![1]!["answers"]![0]!["at"]!.GetValue<string>());
        Assert.Equal("2026-10-20 10:00:00", written["updatedAt"]!.GetValue<string>());
    }

    /// <summary>
    /// The questions file keeps what the run did with each inbox entry under the entry's id - an answer taken carries it
    /// in who gave it, a refusal stands in the file's own list - and refuses a file that holds one entry twice, for the run
    /// weighs an entry once. A file written before either was kept reads as it did, and one that refused nothing writes
    /// no list.
    /// </summary>
    [Fact]
    public void TheQuestionsFileKeepsEachInboxEntryOnce_AndReadsOneWrittenBefore()
    {
        var at = DateTimeOffset.Parse("2026-10-20T11:31:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var answered = Entry(id: "q2", state: "answered") with
        {
            Answers = [new FlowAnswerRecord("more", at, By: new FlowAnswerBy("person", Through: "answer-orchestrator", Inbox: "e1"))],
        };
        var refusal = new FlowRefusedAnswer("e2", "q2", "abort", at, "'q2' is not a question this run leaves open");
        var file = Questions(Entry(), answered) with { Refused = [refusal] };
        var options = DssHarness.Core.FileSystem.JsonStateFile.Options;

        var read = JsonSerializer.Deserialize<FlowQuestionsFile>(JsonSerializer.Serialize(file, options), options)!;
        var written = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(file, options))!;

        Assert.Null(read.Problem());
        Assert.Equal("e1", read.Of("q2")!.Answers[0].By!.Inbox);
        Assert.Equal(refusal, Assert.Single(read.Refused!));
        Assert.Equal("e2", written["refused"]![0]!["inbox"]!.GetValue<string>());
        Assert.Equal("2026-10-20 11:31:00", written["refused"]![0]!["at"]!.GetValue<string>());

        Assert.Equal("inbox entry 'e1' is recorded twice, and the run weighs an entry once", (file with { Refused = [refusal with { Inbox = "e1" }] }).Problem());
        Assert.Equal("inbox entry 'e2' is recorded twice, and the run weighs an entry once", (file with { Refused = [refusal, refusal] }).Problem());
        Assert.Equal("its refused answer 'e2': it says not why it was refused", (file with { Refused = [refusal with { Why = " " }] }).Problem());
        Assert.Equal("its refused answer 'e2': 'q0' is not a question's id", (file with { Refused = [refusal with { Question = "q0" }] }).Problem());

        var before = JsonSerializer.Deserialize<FlowQuestionsFile>(
            """{"schema":1,"run":"r1","updatedAt":"2026-10-20 10:00:00","questions":[]}""",
            options)!;
        var none = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(Questions(Entry()), options))!;

        Assert.Null(before.Problem());
        Assert.Null(before.Refused);
        Assert.False(none.ContainsKey("refused"));
    }

    /// <summary>
    /// A change of the questions may follow what they hold where each question and each refusal is right by itself and each
    /// inbox entry is what the run did with once: one it names twice, one refused before, and one another question's answer
    /// took are refused; a question said again with the answer it took already is not.
    /// </summary>
    [Fact]
    public void AChangeOfTheQuestions_IsRefusedWhereItMayNotFollowWhatTheyHold()
    {
        var at = DateTimeOffset.Parse("2026-10-20T11:31:00Z", System.Globalization.CultureInfo.InvariantCulture);
        FlowQuestionEntry Took(string id, params string[] inboxes)
            => Entry(id, "answered") with { Answers = [.. inboxes.Select(inbox => new FlowAnswerRecord("more", at, By: new FlowAnswerBy("person", Inbox: inbox)))] };
        FlowRefusedAnswer Refusal(string inbox, string why = "it is not open") => new(inbox, "q1", "more", at, why);
        var held = FlowQuestionsFile.Begun("r1").With(new FlowQuestionsChange(at, [Took("q1", "e1"), Entry("q2")], [Refusal("e2")]));

        Assert.Equal("it makes and changes nothing", new FlowQuestionsChange(at).Problem(held));
        Assert.Equal("it makes and changes nothing", new FlowQuestionsChange(at, [], []).Problem(held));
        Assert.Equal("its question 'q3': 'gone' is not a state a question stands in", new FlowQuestionsChange(at, [Entry("q3", "gone")]).Problem(held));
        Assert.Equal("one id holds two questions", new FlowQuestionsChange(at, [Entry("q3"), Entry("q3")]).Problem(held));
        Assert.Equal("its refused answer 'e3': it says not why it was refused", new FlowQuestionsChange(at, Refused: [Refusal("e3", " ")]).Problem(held));

        foreach (var (change, twice) in new[]
        {
            (new FlowQuestionsChange(at, [Took("q2", "e3", "e3")]), "e3"),
            (new FlowQuestionsChange(at, [Took("q2", "e3")], [Refusal("e3")]), "e3"),
            (new FlowQuestionsChange(at, Refused: [Refusal("e3"), Refusal("e3")]), "e3"),
            (new FlowQuestionsChange(at, [Took("q2", "e1")]), "e1"),
            (new FlowQuestionsChange(at, [Took("q2", "e2")]), "e2"),
            (new FlowQuestionsChange(at, Refused: [Refusal("e1")]), "e1"),
            (new FlowQuestionsChange(at, Refused: [Refusal("e2")]), "e2"),
        })
        {
            Assert.Equal($"inbox entry '{twice}' is recorded twice, and the run weighs an entry once", change.Problem(held));
        }

        Assert.Null(new FlowQuestionsChange(at, [Took("q1", "e1", "e3")], [Refusal("e4")]).Problem(held));
        Assert.Null(new FlowQuestionsChange(at, Refused: [Refusal("e3")]).Problem(held));
    }

    /// <summary>
    /// What the run did with an inbox entry is found by the entry: after the first such ask of a record, one more change of
    /// it and one more ask cost as many steps at a thousand questions, each answered through the inbox, as at ten.
    /// </summary>
    [Fact]
    public void WhatTheRunDidWithAnInboxEntry_IsFound_HoweverManyQuestionsItHolds()
    {
        var at = DateTimeOffset.Parse("2026-10-20T11:31:00Z", System.Globalization.CultureInfo.InvariantCulture);
        FlowQuestionEntry Took(int n)
            => Entry(FlowQuestionIds.Of(n), "answered") with { Answers = [new FlowAnswerRecord("more", at, By: new FlowAnswerBy("person", Inbox: $"e{n}"))] };
        var costs = new List<long>();

        foreach (var held in new[] { 10, 1_000 })
        {
            var file = FlowQuestionsFile.Begun("r1").With(new FlowQuestionsChange(at, [.. Enumerable.Range(1, held).Select(Took)], [new FlowRefusedAnswer("no", "q1", "more", at, "it is not open")]));

            Assert.Equal("q7", file.Weighed("e7").Took?.Id);
            Assert.Equal(("no", (FlowQuestionEntry?)null), (file.Weighed("no").Refused?.Inbox, file.Weighed("no").Took));
            Assert.Equal((null, null), file.Weighed("e0"));

            costs.Add(DssHarness.Core.Work.Counted(() =>
            {
                var change = new FlowQuestionsChange(at, [Took(held + 1)]);

                Assert.Null(change.Problem(file));
                file = file.With(change);
                Assert.Equal(FlowQuestionIds.Of(held + 1), file.Weighed($"e{held + 1}").Took?.Id);
            }));
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0] > 0);
    }

    /// <summary>The stop file asks for one thing at a time: a pause and a stop together is refused, and so is nothing.</summary>
    [Fact]
    public void TheStopFileAsksForOneThingAtATime()
    {
        var at = DateTimeOffset.Parse("2026-10-20T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Null(new FlowStopFile(1, new FlowStopPause(false, at)).Problem());
        Assert.Null(new FlowStopFile(1, Stop: new FlowStopStop(at)).Problem());
        Assert.Contains("asks for a pause and a stop at once", new FlowStopFile(1, new FlowStopPause(false, at), new FlowStopStop(at)).Problem(), StringComparison.Ordinal);
        Assert.Contains("asks for nothing", new FlowStopFile(1).Problem(), StringComparison.Ordinal);
        Assert.Contains("schema is 2", new FlowStopFile(2, new FlowStopPause(false, at)).Problem(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The inbox holds answers on their way to the engine, each under an id of its own and naming a question and an
    /// answer - two given in the same second are two entries - and anything else is refused.
    /// </summary>
    [Fact]
    public void TheInboxHoldsAnswersOnTheirWayToTheEngine()
    {
        var at = DateTimeOffset.Parse("2026-10-20T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var inbox = new FlowInboxFile(1, [new FlowInboxAnswer("a", "q1", "more", at), new FlowInboxAnswer("b", "q2", "more", at)]);

        Assert.Null(inbox.Problem());
        Assert.Equal("its answer 'one': 'one' is not a question's id", new FlowInboxFile(1, [new FlowInboxAnswer("a", "one", "more", at)]).Problem());
        Assert.Equal("its answer 'q1': its answer is empty", new FlowInboxFile(1, [new FlowInboxAnswer("a", "q1", "", at)]).Problem());
        Assert.Equal("its answer 'q1': it names no id", new FlowInboxFile(1, [new FlowInboxAnswer(" ", "q1", "more", at)]).Problem());
        Assert.Equal("one id holds two answers", new FlowInboxFile(1, [new FlowInboxAnswer("a", "q1", "more", at), new FlowInboxAnswer("a", "q2", "more", at)]).Problem());
        Assert.Equal("its schema is 3, and this build reads 1", new FlowInboxFile(3, []).Problem());
        Assert.NotEqual(FlowInboxAnswer.NewId(), FlowInboxAnswer.NewId());
    }

    /// <summary>
    /// An answer is emptied from the inbox by its own id, under the run's section: an answer given in the same second as
    /// another is kept until its own turn, and one added while another is removed is never lost.
    /// </summary>
    [Fact]
    public void AnAnswerIsEmptiedFromTheInboxByItsId_NeverByItsSecond()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var at = DateTimeOffset.Parse("2026-10-20T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

        harness.RunStands(layout);
        store.AddToInbox(layout, new FlowInboxAnswer("first", "q1", "more", at));
        store.AddToInbox(layout, new FlowInboxAnswer("second", "q2", "more", at));

        Assert.True(store.RemoveFromInbox(layout, "first"));
        Assert.Equal(["second"], store.ReadInbox(layout)!.Answers.Select(answer => answer.Id));
        Assert.False(store.RemoveFromInbox(layout, "first"));
        Assert.True(store.RemoveFromInbox(layout, "second"));
        Assert.False(File.Exists(layout.InboxFile));
    }
}
