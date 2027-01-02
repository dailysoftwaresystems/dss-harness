using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <content>
/// A problem reported as part of one the run holds open: the step that reports it is shown the open ones and names one or none, and it joins that one unasked, or is taken or given back by its agent.
/// </content>
public sealed partial class FlowPreExistingTests
{
    private static readonly string ReportsLater = MendsSmallOnes.Replace("  - name: triage\n", "  - name: later\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n  - name: triage\n", StringComparison.Ordinal);

    private static string PartOfFiles(string? owner, string named) => named == "triage.md" ? "{issue.title}\n{issue.beside}\n{issue.partOf}" : "Do the work.";

    /// <summary>What a step answers that reports <paramref name="title"/> and says of it <paramref name="belongsTo"/>; nothing said where that is null, as by a schema that asks for none.</summary>
    private static JsonObject Reports(string title, string? belongsTo)
    {
        var issue = new JsonObject { ["title"] = title, ["where"] = new JsonArray("src/z.cs") };

        if (belongsTo is not null)
        {
            issue["belongsTo"] = belongsTo;
        }

        return new JsonObject { ["preExisting"] = new JsonArray(issue) };
    }

    /// <summary>
    /// A step that reports a problem is shown each open one, with its id, its title and its place, as it answers: once, and never where it named one, where its schema asks for none, or where none is open. An id that names no open problem is
    /// sent back each time. Red where the first answer is taken unshown, where the second is refused again, or where a name nobody holds is taken.
    /// </summary>
    [Fact]
    public async Task AStepThatReportsAProblem_IsShownTheOpenOnesOnce_AndNamesOneOrNone()
    {
        IReadOnlyList<string> early = ["not asked"], unsaid = ["not asked"], named = ["not asked"], first = [], astray = [], again = [], second = ["not asked"];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .OnAsync("think", async (run, over) =>
            {
                early = await run.AnswerRefused!(Reports("a", FlowPreExistingReport.BelongsToNone), over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]);
            })
            .On("triage", (FlowStepRun run) => Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Medium)))
            .OnAsync("later", async (run, over) =>
            {
                _ = await flow!.AfterAsync(over, "triage", FlowInstanceState.Paused, FlowStepResult.Ended(passed: true, HarnessExit.Success));
                unsaid = await run.AnswerRefused!(Reports("b", null), over);
                named = await run.AnswerRefused!(Reports("b", "triage"), over);
                first = await run.AnswerRefused!(Reports("b", FlowPreExistingReport.BelongsToNone), over);
                second = await run.AnswerRefused!(Reports("b", FlowPreExistingReport.BelongsToNone), over);
                astray = await run.AnswerRefused!(Reports("b", "triage+7"), over);
                again = await run.AnswerRefused!(Reports("b", "triage+7"), over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        flow = new OverSessions(Parse(ReportsLater), runner, files: PartOfFiles);
        using var held = flow;

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal([[], [], [], []], new[] { early, unsaid, named, second });
        Assert.Contains("\ntriage: a (src/Parser.cs, src/a.cs)\n", Assert.Single(first), StringComparison.Ordinal);
        Assert.All([Assert.Single(astray), Assert.Single(again)], refused => Assert.StartsWith("$.output.preExisting: 'b' belongs to 'triage+7', which is no open problem of this run. ", refused, StringComparison.Ordinal));
    }

    /// <summary>
    /// A problem reported as part of an open one that stands at the same place joins it: no agent is asked of it, its record says why, and it is mended with that one. One at another place is asked of the agent that triaged
    /// the open one, in that agent's own conversation, which is told so: it takes it, or gives it back, and the course it gives is then the problem's own. Red where a new agent is asked, where one is asked of a problem at the same place, or where one given back joins all the same.
    /// </summary>
    /// <param name="place">Where the second problem stands.</param>
    /// <param name="takes">Whether the agent takes it; null where none is to be asked.</param>
    /// <param name="resumed">Whether another session answers the question and mends.</param>
    [Theory]
    [InlineData("src/a.cs", null, false)]
    [InlineData("src/a.cs", null, true)]
    [InlineData("src/z.cs", true, false)]
    [InlineData("src/z.cs", false, false)]
    public async Task AProblemPartOfAnOpenOne_JoinsItAtItsPlace_OrIsAskedOfItsAgent(string place, bool? takes, bool resumed)
    {
        List<(string Asked, IReadOnlyList<string> GoesOnWith, string Prompt)> asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]))
            .On("triage", (FlowStepRun run) =>
            {
                lock (asked)
                {
                    asked.Add((run.Spelling, [.. SpeltRun.Spelt(run.GoesOnWith, run.Ids).Select(before => before.Instance)], FlowTemplate.Joined(run.Prompts!["prompt"])));
                }

                return run.Issue!.Title == "b" && takes == true ? Naming("join", "b", "joins", "triage", "src/z.cs") : Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Medium));
            })
            .OnAsync("later", async (_, over) => await flow!.AfterAsync(
                over,
                "triage",
                FlowInstanceState.Paused,
                FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("b") with { Where = place, BelongsTo = "triage" }])));
        flow = new OverSessions(Parse(ReportsLater), runner, files: PartOfFiles);
        using var held = flow;

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal(takes is null ? ["triage"] : ["triage", "triage+2"], asked.Select(each => each.Asked));
        Assert.Empty(asked[0].GoesOnWith);
        Assert.DoesNotContain("You triaged", asked[0].Prompt, StringComparison.Ordinal);

        if (takes is not null)
        {
            Assert.Equal(["triage"], asked[1].GoesOnWith);
            Assert.Contains("You triaged 'triage' before: a (src/Parser.cs, src/a.cs).", asked[1].Prompt, StringComparison.Ordinal);
        }

        if (resumed)
        {
            flow.Resume();
        }

        Assert.Equal(takes == false ? 2 : 1, flow.Engine.OpenQuestions.Count);
        var second = flow.Engine.Instances["triage+2"];
        Assert.Equal(takes == false ? ("ask", null) : ("join", "triage"), (second.Output!["course"]!.GetValue<string>(), second.Output["joins"] is { } joins && joins.GetValue<string>() is { Length: > 0 } id ? id : null));

        if (takes == false)
        {
            return;
        }

        if (takes is null)
        {
            Assert.Contains("both are at one place", second.Output["why"]!.GetValue<string>(), StringComparison.Ordinal);
        }

        // One yes, one visit of the recovery: it settles both.
        _ = flow.Answer(FlowQuestions.OlderIssue, "triage", "fix");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// The first triage of a kind says every place of it: its answer is sent back while it names no kind, no place or no search, and its question says the places. A problem met later at one of them joins it, though it
    /// was not seen there first, and no agent is asked. Red where a kind met place by place is triaged and asked about place by place.
    /// </summary>
    [Fact]
    public async Task TheFirstTriageOfAKind_SaysEveryPlaceOfIt_AndALaterOneAtAPlaceJoins()
    {
        static JsonNode OfAKind(string says, string[] sites, params int[] searches)
        {
            var verdict = Sized("a", OlderIssueSize.Medium);
            verdict["kind"] = new JsonObject
            {
                ["says"] = says,
                ["sites"] = new JsonArray([.. sites.Select(path => (JsonNode)new JsonObject { ["path"] = path, ["symbol"] = "Read", ["decides"] = "it says nothing of a part it did not read" })]),
                ["searches"] = new JsonArray([.. searches.Select(call => (JsonNode)call)]),
                ["others"] = new JsonArray(),
            };
            return verdict;
        }

        List<string> refused = [], asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]))
            .OnAsync("triage", async (run, over) =>
            {
                lock (asked)
                {
                    asked.Add(run.Spelling);
                }

                foreach (var lacking in new[] { OfAKind("", ["src/a.cs"], 3), OfAKind("an answer leaves a part out", [], 3), OfAKind("an answer leaves a part out", ["src/a.cs"]) })
                {
                    refused.Add(string.Join('\n', await run.AnswerRefused!(lacking, over)));
                }

                var whole = OfAKind("an answer leaves a part out", ["src/a.cs", "src/z.cs"], 3);
                refused.AddRange(await run.AnswerRefused!(whole, over));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: whole);
            })
            .OnAsync("later", async (_, over) => await flow!.AfterAsync(
                over,
                "triage",
                FlowInstanceState.Paused,
                FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("b") with { Where = "src/z.cs", BelongsTo = "triage" }])));
        flow = new OverSessions(Parse(ReportsLater), runner, files: PartOfFiles);
        using var held = flow;

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal(3, refused.Count);
        Assert.Contains("kind.says names no kind", refused[0], StringComparison.Ordinal);
        Assert.Contains("kind.sites is empty", refused[1], StringComparison.Ordinal);
        Assert.Contains("kind.searches names no search", refused[2], StringComparison.Ordinal);
        Assert.Equal(["triage"], asked);
        Assert.Equal("triage", flow.Engine.Instances["triage+2"].Output!["joins"]!.GetValue<string>());
        Assert.Contains("Every place of its kind, 2 in all, which one answer settles: src/a.cs (Read); src/z.cs (Read).", Assert.Single(flow.Engine.OpenQuestions).Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A problem part of one a person then ignores is that one's no more: it is triaged by itself, by an agent of its own, and never joins it again. Red where it is lost with the other, or is given that one's answer once more.
    /// </summary>
    [Fact]
    public async Task AProblemPartOfOneThatIsIgnored_IsTriagedByItself()
    {
        List<string> asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]))
            .On("triage", (FlowStepRun run) =>
            {
                lock (asked)
                {
                    asked.Add(run.Issue!.Title);
                }

                return Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Medium));
            })
            .OnAsync("later", async (_, over) => await flow!.AfterAsync(
                over,
                "triage",
                FlowInstanceState.Paused,
                FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("b") with { Where = "src/a.cs", BelongsTo = "triage" }])));
        flow = new OverSessions(Parse(ReportsLater), runner, files: PartOfFiles);
        using var held = flow;

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer(FlowQuestions.OlderIssue, "triage", "ignore");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal(["a", "b"], asked);
        Assert.StartsWith("An older problem was found", Assert.Single(flow.Engine.OpenQuestions).Problem, StringComparison.Ordinal);

        // Its own triage was never given the join, which its answer's check would have sent back to a visit of its own.
        Assert.DoesNotContain(flow.Engine.Instances.Values, each => each.CheckedAlone);
    }

    /// <summary>
    /// A problem its agent said is no part of the open one, whose small mend was left after, is triaged again by an agent of its own, though that one is open still: whether it is part of it was answered. Red where the
    /// agent of the open one is asked of it once more.
    /// </summary>
    [Fact]
    public async Task AProblemGivenBack_WhoseSmallMendIsLeft_IsNoMoreAskedOfTheOpenOnesAgent()
    {
        List<(string Asked, int GoesOnWith, bool Told)> asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]))
            .On("triage", (FlowStepRun run) =>
            {
                lock (asked)
                {
                    asked.Add((run.Issue!.Title, run.GoesOnWith.Count, FlowTemplate.Joined(run.Prompts!["prompt"]).Contains("You triaged", StringComparison.Ordinal)));
                }

                var isLeft = run.Issue.Evidence.Contains("was to mend it", StringComparison.Ordinal);
                return Sizes(run, ["a"], title => Sized(title, title == "b" && !isLeft ? OlderIssueSize.Small : OlderIssueSize.Medium));
            })
            .On("mend", (FlowStepRun run) => Mended(run, left: ["triage+2"]))
            .OnAsync("later", async (_, over) => await flow!.AfterAsync(
                over,
                "triage",
                FlowInstanceState.Paused,
                FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("b") with { Where = "src/z.cs", BelongsTo = "triage" }])));
        flow = new OverSessions(Parse(ReportsLater), runner, files: PartOfFiles);
        using var held = flow;

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal([("a", 0, false), ("b", 1, true), ("b", 0, false)], asked);
        Assert.Equal(2, flow.Engine.OpenQuestions.Count);
    }
}
