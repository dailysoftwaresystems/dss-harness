using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <content>
/// Small issues checked together: up to five in one visit of the triage, each settled by itself of the one answer, wherever the
/// run is cut, and none left waiting on a visit that ended.
/// </content>
public sealed partial class FlowPreExistingTests
{
    private const string ChecksTogether = """
        name: flow
        maxReasoningAgents: 9
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: mend
              type: orient
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
            onFailure: continue
        """;

    private static string TogetherFiles(string? owner, string named) => named == "triage.md" ? "{issue.title}\n{issue.beside}" : "Do the work.";

    private static FlowPreExistingReport Small(string title, string? reaches = FlowPreExistingReport.Nothing, bool blocks = false)
        => Issue(title) with { Reaches = reaches, Blocks = blocks };

    /// <summary>The answer of a visit of the triage: the verdict of its issue, or, where it checks several, of each under its member; those <paramref name="larger"/> names left out and named so.</summary>
    /// <param name="run">The visit.</param>
    /// <param name="titles">The title of the issue each visit was raised for, in their order.</param>
    /// <param name="larger">The titles found larger where they are checked beside another.</param>
    /// <param name="course">The course of each title.</param>
    private static FlowStepResult Checked(FlowStepRun run, IReadOnlyList<string> titles, string[]? larger = null, Func<string, string>? course = null)
    {
        JsonNode Verdict(string title) => Course(course?.Invoke(title) ?? "list", title, $"src/{title}.cs").Output!;

        if (run.Checks.Count == 0)
        {
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Verdict(run.Issue!.Title));
        }

        var answer = new JsonObject();
        var left = new JsonArray();

        foreach (var member in run.Checks)
        {
            var title = titles[int.Parse(member["issue-".Length..], System.Globalization.CultureInfo.InvariantCulture) - 1];

            if (larger?.Contains(title) == true)
            {
                left.Add((JsonNode)member);
            }
            else
            {
                answer[member] = Verdict(title);
            }
        }

        answer[FlowIssueGroup.Larger] = left;
        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer);
    }

    /// <summary>
    /// Small issues that may be triaged at one moment are checked five to a visit, in the order they were met; one said to reach
    /// more, one of which nothing is said and one that stops its reporter have each a visit of its own. Each issue is listed by
    /// itself, of its own verdict; what the visits spent is counted once; each triage's record says the visit that checked it, and
    /// so does the event of its start. Red where a sixth goes with five, where one waits for a fifth, and where an issue is left out.
    /// </summary>
    [Fact]
    public async Task SmallIssues_AreCheckedFiveToAVisit_AndEachIsSettledByItself()
    {
        string[] titles = ["a", "b", "c", "large", "d", "e", "f", "unsaid", "stops"];
        List<FlowStepRun> asked = [];
        var runner = new FakeRunner()
            .On("think", attempt => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: attempt > 1 ? [] :
            [
                .. titles.Select(title => Small(title, title switch { "large" => "more", "unsaid" => null, "b" => FlowPreExistingReport.Rare, _ => FlowPreExistingReport.Nothing }, blocks: title == "stops")),
            ]))
            .On("triage", (FlowStepRun run) =>
            {
                lock (asked)
                {
                    asked.Add(run);
                }

                run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
                return Checked(run, titles);
            });
        using var flow = new OverSessions(Parse(ChecksTogether), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Equal(["a", "f", "large", "stops", "unsaid"], asked.Select(run => run.Issue!.Title).Order(StringComparer.Ordinal));
        Assert.Equal(["issue-1", "issue-2", "issue-3", "issue-5", "issue-6"], Assert.Single(asked, run => run.Checks.Count > 0).Checks);
        Assert.Equal(titles.Order(StringComparer.Ordinal), flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));
        Assert.All(flow.Listed, issue => Assert.Equal([$"src/{issue.Title}.cs"], issue.Where));

        var steps = flow.Flow.Steps.Where(step => step.Issue is not null).ToDictionary(step => step.Issue!.Title);
        Assert.All(steps.Values, step => Assert.Equal(nameof(FlowInstanceState.Done), step.State));
        Assert.All(new[] { "b", "c", "d", "e" }, title => Assert.Equal("triage", steps[title].CheckedIn));
        Assert.All(new[] { "a", "f", "large", "stops", "unsaid" }, title => Assert.Null(steps[title].CheckedIn));
        Assert.Equal(5 * 0.125, (double)flow.Flow.Spent.Dollars.Counted);
        Assert.Null(steps["b"].Measure!.Totals?.Usd);
    }

    /// <summary>A triage whose prompt does not name the others a visit checks is given its own issue alone, however small.</summary>
    [Fact]
    public async Task ATriageWhosePromptNamesNoOthers_ChecksItsOwnIssueAlone()
    {
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a"), Small("b")]))
            .On("triage", (FlowStepRun run) => Checked(run, ["a", "b"]));
        using var flow = new OverSessions(Parse(ChecksTogether), runner, files: (_, named) => named == "triage.md" ? "{issue.title}" : "Do the work.");

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(3, runner.Started.Count);
    }

    /// <summary>
    /// The visit is told every issue it checks, each by the member its verdict stands under, its id, its reporter and what was seen,
    /// and that each is looked for as if it were alone, with a call of its own that shows its file and lines; and what it looks up
    /// it finds for each: a line that stands for one of them alone says for which.
    /// </summary>
    [Fact]
    public async Task AVisitThatChecksSeveral_IsToldEachOfThem()
    {
        var prompt = string.Empty;
        IReadOnlyList<string> lines = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a"), Small("b")]))
            .OnAsync("triage", async (run, over) =>
            {
                prompt = string.Concat(run.Prompts!["prompt"].Select(piece => piece.Text));
                lines = await run.Issues!(null, over);
                return Checked(run, ["a", "b"]);
            });
        using var flow = new OverSessions(Parse(ChecksTogether), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Contains("Check each as if it were the only one", prompt, StringComparison.Ordinal);
        Assert.Contains("prove it by a call of its own that shows that very issue, its file and its lines", prompt, StringComparison.Ordinal);
        Assert.Contains("`issue-1` for the issue above, whose id is `triage`", prompt, StringComparison.Ordinal);
        Assert.Contains("`issue-2`, whose id is `triage+2`, reported by `think`:\n\n- Title: b\n- What is wrong: what it is\n- Where: src/Parser.cs\n- What the step saw: read the file and saw it\n", prompt, StringComparison.Ordinal);
        Assert.Contains(FlowPreExistingReport.Known(triage: true), prompt, StringComparison.Ordinal);
        Assert.Equal(["triage: being triaged - a (src/Parser.cs) [may join] [for issue-2]"], lines);
    }

    /// <summary>
    /// An issue the visit names larger, one whose verdict cannot be acted on, and every one that waited on a visit that failed have
    /// each a visit of its own then, asked of it alone, and none waits on: every one is settled.
    /// </summary>
    [Theory]
    [InlineData("larger")]
    [InlineData("refused")]
    [InlineData("failed")]
    public async Task AnIssueItsVisitDidNotSettle_HasAVisitOfItsOwn(string how)
    {
        string[] titles = ["a", "b", "c"];
        List<(string Title, int Checks)> asked = [];
        List<string> told = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
            .OnAsync("triage", async (run, over) =>
            {
                lock (asked)
                {
                    asked.Add((run.Issue!.Title, run.Checks.Count));
                }

                var answer = how == "failed" && run.Checks.Count > 0
                    ? FlowStepResult.Ended(passed: false, HarnessExit.Refused, "it could not")
                    : Checked(run, titles, how == "larger" ? ["b"] : null, title => how == "refused" && title == "b" && run.Checks.Count > 0 ? "nowhere" : "list");

                if (answer.Output is { } output)
                {
                    var refused = await run.AnswerRefused!(output, over);

                    lock (told)
                    {
                        told.AddRange(refused);
                    }
                }

                return answer;
            });
        using var flow = new OverSessions(Parse(ChecksTogether), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(how == "failed" ? [("a", 3), ("b", 0), ("c", 0)] : [("a", 3), ("b", 0)], asked);
        Assert.Equal(how == "failed" ? ["b", "c"] : titles, flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));
        Assert.True(flow.Flow.Steps.Single(step => step.Issue?.Title == "b").CheckedAlone);

        // The visit's agent was told which verdict it was, by the member that holds it, and of no other.
        Assert.Equal(how == "refused" ? ["$.output.issue-2: its answer's course 'nowhere' is none of fix, ask, list, next, duplicate, unproven, join"] : [], told);
    }

    /// <summary>
    /// However a visit that checks several ends without an answer - its agent refused, its answer never read, its runner raising,
    /// a person ending it at a limit - each of the others is settled by a visit of its own at once, whatever the triage's
    /// <c>onFailure</c>: where that asks a person, while the question stands; and the answer to it is read, one that
    /// has the visit begin anew asking its own issue alone, and one that gives the solution asking no agent of it again. Red where one waits on the visit that stands on its question, or the run goes round for ever.
    /// </summary>
    /// <param name="how">How the visit ends.</param>
    /// <param name="policy">The triage's <c>onFailure</c>.</param>
    /// <param name="answer">What a person answers to the failure; null where nobody is asked.</param>
    [Theory]
    [InlineData("refused", "pause", "retry")]
    [InlineData("refused", "pause", "fix")]
    [InlineData("refused", "pause", "abort")]
    [InlineData("refused", "continue", null)]
    [InlineData("invalid", "pause", "retry")]
    [InlineData("invalid", "continue", null)]
    [InlineData("raised", "pause", "retry")]
    [InlineData("raised", "continue", null)]
    [InlineData("cancelled", "pause", "retry")]
    [InlineData("cancelled", "continue", null)]
    [InlineData("limit", "pause", "retry")]
    [InlineData("limit", "continue", null)]
    public async Task AVisitThatEndsWithoutAnAnswer_LetsTheOthersGoAtOnce(string how, string policy, string? answer)
    {
        string[] titles = ["a", "b", "c"];
        List<(string Title, int Checks)> asked = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
            .On("triage", (FlowStepRun run) =>
            {
                lock (asked)
                {
                    asked.Add((run.Issue!.Title, run.Checks.Count));
                }

                return run.Checks.Count == 0 ? Checked(run, titles) : how switch
                {
                    "refused" => FlowStepResult.Ended(passed: false, HarnessExit.Refused, "it could not"),
                    "invalid" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the answer did not read against its schema after 2 repairs"),
                    "raised" => throw new HarnessException(HarnessExit.CommandFailed, "it broke"),
                    "cancelled" => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "it was stopped"),
                    _ => FlowStepResult.AtLimit("turns", "12 turns"),
                };
            });
        using var flow = new OverSessions(Parse(ChecksTogether.Replace("onFailure: continue", $"onFailure: {policy}", StringComparison.Ordinal)), runner, files: TogetherFiles);

        if (how == "limit")
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Equal([("a", 3), ("b", 0), ("c", 0)], asked.Order());
            _ = flow.Answer("turnLimit", "triage", "fail");
        }

        var status = await flow.SessionAsync();

        Assert.Equal([("a", 3), ("b", 0), ("c", 0)], asked.OrderBy(one => one.Title, StringComparer.Ordinal));
        Assert.Equal(["b", "c"], flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));

        if (answer is null)
        {
            Assert.Equal(FlowRunStatus.Done, status);
            return;
        }

        Assert.Equal(FlowRunStatus.Paused, status);
        _ = flow.Answer("failure", "triage", answer, answer == "fix" ? "write the last line too" : null);
        status = await flow.SessionAsync();
        Assert.Equal(answer == "abort" ? FlowRunStatus.Stopped : FlowRunStatus.Done, status);
        Assert.Equal(answer == "retry" ? [("a", 0), ("a", 3), ("b", 0), ("c", 0)] : [("a", 3), ("b", 0), ("c", 0)], asked.Order());
        Assert.Equal(answer == "fix" ? 1 : 0, flow.Flow.Steps.Count(step => step.Instance == "recover.mend"));
        Assert.Equal(answer == "retry" ? titles : ["b", "c"], flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A visit whose limit a person raises goes on with the same issues, and one that never began is tried again with them: neither
    /// ended, so nobody was let go.
    /// </summary>
    [Theory]
    [InlineData("limit", "pause")]
    [InlineData("limit", "continue")]
    [InlineData("unbegun", "pause")]
    [InlineData("unbegun", "continue")]
    public async Task AVisitThatGoesOn_KeepsTheIssuesItChecks(string how, string policy)
    {
        string[] titles = ["a", "b", "c"];
        List<int> asked = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
            .On("triage", (FlowStepRun run) =>
            {
                asked.Add(run.Checks.Count);
                return asked.Count > 1 ? Checked(run, titles)
                    : how == "limit" ? FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true }
                    : FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "git did not answer") with { NothingBegan = true };
            });
        using var flow = new OverSessions(Parse(ChecksTogether.Replace("onFailure: continue", $"onFailure: {policy}\n    retries: 2", StringComparison.Ordinal)), runner, files: TogetherFiles);

        if (how == "limit")
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Equal([3], asked);
            _ = flow.Answer("turnLimit", "triage", "more");
        }

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal([3, 3], asked);
        Assert.Equal(titles, flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A person who has a visit begin anew at its limit, or a session that runs one again whose failure ended the run, asks it its
    /// own issue alone: what five together could not end is not asked together again.
    /// </summary>
    [Theory]
    [InlineData("limit", "pause")]
    [InlineData("limit", "continue")]
    [InlineData("stored", "pause")]
    [InlineData("stored", "continue")]
    [InlineData("refused", "stop")]
    public async Task AVisitBegunAnew_ChecksItsOwnIssueAlone(string how, string policy)
    {
        string[] titles = ["a", "b", "c"];
        List<(string Title, int Checks)> asked = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
            .On("triage", (FlowStepRun run) =>
            {
                lock (asked)
                {
                    asked.Add((run.Issue!.Title, run.Checks.Count));
                }

                return run.Checks.Count == 0 ? Checked(run, titles)
                    : how == "refused" ? FlowStepResult.Ended(passed: false, HarnessExit.Refused, "it could not")
                    : FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = how == "stored" };
            });
        using var flow = new OverSessions(Parse(ChecksTogether.Replace("onFailure: continue", $"onFailure: {policy}", StringComparison.Ordinal)), runner, files: TogetherFiles);
        var status = await flow.SessionAsync();

        if (how == "refused")
        {
            Assert.Equal(FlowRunStatus.Failed, status);
            flow.Resume();
        }
        else
        {
            Assert.Equal(FlowRunStatus.Paused, status);
            Assert.Equal(how == "stored" ? [("a", 3)] : [("a", 3), ("b", 0), ("c", 0)], asked.Order());
            _ = flow.Answer("turnLimit", "triage", "retry");
        }

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal([("a", 0), ("a", 3), ("b", 0), ("c", 0)], asked.Order());
        Assert.Equal(titles, flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A visit that failed lets the others go for good, wherever the process that holds the run ends: the session that takes it up
    /// gives each a visit of its own, once, while the question of the failure stands.
    /// </summary>
    [Fact]
    public async Task AVisitThatFailed_LetsTheOthersGoForGood_WhereverACrashCutsTheRunsWrites()
    {
        string[] titles = ["a", "b", "c"];
        var definition = Parse(ChecksTogether.Replace("onFailure: continue", "onFailure: pause", StringComparison.Ordinal));

        for (var cut = 0; ; cut++)
        {
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
                .On("triage", (FlowStepRun run) => run.Checks.Count > 0 ? FlowStepResult.Ended(passed: false, HarnessExit.Refused, "it could not") : Checked(run, titles));
            using var flow = new OverSessions(definition, runner, files: TogetherFiles);
            flow.CutAt(cut, questionsToo: true);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                status = await flow.SessionAsync();
            }

            Assert.True(
                status == FlowRunStatus.Paused && flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal).SequenceEqual(["b", "c"]),
                $"cut at write {cut}: {status}, listed {string.Join(", ", flow.Listed.Select(issue => issue.Title))}, {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");
            flow.CutAt(0);
            _ = flow.Answer("failure", "triage", "retry");
            status = await flow.SessionAsync();
            Assert.True(
                status == FlowRunStatus.Done && flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal).SequenceEqual(titles),
                $"cut at write {cut}, then answered: {status}, listed {string.Join(", ", flow.Listed.Select(issue => issue.Title))}, {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Wherever the process that holds the run ends - before the visit, during it, between its answer and the last issue's record -
    /// the session that takes it up settles every issue once: those that waited are asked again with their visit, and an answer the
    /// records hold is parted again, never paid again. Red where the answer is kept nowhere before the first issue ends.
    /// </summary>
    [Fact]
    public async Task IssuesCheckedTogether_AreEachSettledOnce_WhereverACrashCutsTheRunsWrites()
    {
        string[] titles = ["a", "b", "c"];
        var definition = Parse(ChecksTogether);

        for (var cut = 0; ; cut++)
        {
            var visits = 0;
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
                .On("triage", (FlowStepRun run) =>
                {
                    _ = Interlocked.Increment(ref visits);
                    return Checked(run, titles);
                });
            using var flow = new OverSessions(definition, runner, files: TogetherFiles);
            flow.CutAt(cut);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.LetGo();
                var answered = flow.Flow.Steps.Any(step => step.Verdicts is not null);
                visits = answered ? 1 : 0;
                flow.Resume();
                status = await flow.SessionAsync();
            }

            Assert.True(
                status == FlowRunStatus.Done && visits == 1 && flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal).SequenceEqual(titles),
                $"cut at write {cut}: {status}, {visits} visits, listed {string.Join(", ", flow.Listed.Select(issue => issue.Title))}, {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>A pause taken while the visit works ends it and leaves those it checks waiting, as its status says; the session that goes on asks it of the same issues again, and every one is settled.</summary>
    [Fact]
    public async Task APausedVisit_IsAskedOfTheSameIssuesAgain()
    {
        string[] titles = ["a", "b", "c"];
        List<IReadOnlyList<string>> asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner();
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
            .OnAsync("triage", async (run, over) =>
            {
                asked.Add(run.Checks);

                if (asked.Count == 1)
                {
                    flow!.Engine.RequestPause("interrupt");
                    await new StepStarts.Gate(runner.Starts).Hand(over);
                }

                return Checked(run, titles);
            });

        using (flow = new OverSessions(Parse(ChecksTogether), runner, files: TogetherFiles))
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            flow.Resume();
            Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
            Assert.Equal([["issue-1", "issue-2", "issue-3"], ["issue-1", "issue-2", "issue-3"]], asked);
            Assert.Equal(titles, flow.Listed.Select(issue => issue.Title).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>The report says of each issue checked in another's visit which visit that was, in its document and in its text; a run without one says nothing of it.</summary>
    [Fact]
    public void TheReport_SaysTheVisitThatCheckedAnIssue()
    {
        var source = FlowRunReportTests.Source();
        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [.. source.Flow.Steps.Select(step => step.Instance == "b" ? step with { CheckedIn = "a" } : step)] } });

        Assert.Equal([null, "a", null], report["steps"]!.AsArray().Select(step => step!["checkedIn"]?.GetValue<string>()));
        Assert.Contains("b: in the visit of a, whose cost is its own", FlowRunReport.Text(report), StringComparison.Ordinal);
        Assert.DoesNotContain("checked in another's visit", FlowRunReport.Text(FlowRunReport.Of(source)), StringComparison.Ordinal);
    }

    /// <summary>
    /// The answer of a visit that checks several is held to exactly the issues asked: one missing, one that does not read, one the
    /// step's own rules refuse, one no visit was asked of and one both answered and named larger are each sent back, named by its
    /// member, and the next answer gives that one alone, the others keeping their verdicts.
    /// </summary>
    [Fact]
    public async Task AnAnswerAboutSeveralIssues_IsSentBackForTheOneThatFails_Alone()
    {
        const string One = """{"type":"object","additionalProperties":false,"required":["course"],"properties":{"course":{"$ref":"#/$defs/course"}},"$defs":{"course":{"type":"string","enum":["list","fix"]}}}""";
        IReadOnlyList<string> members = ["issue-1", "issue-2", "issue-3"];
        List<string> sent = [];
        var output = new AgentOutput("triage", FlowIssueGroup.SchemaOf(One, members), MaxRepairs: 9)
        {
            Holds = answer => FlowIssueGroup.Problems(answer, members, verdict => verdict["course"]!.GetValue<string>() == "fix" ? ["course: not here"] : []),
        };
        Assert.Empty(output.SchemaProblems());
        var gate = new StructuredOutputGate(output, new Masking());

        Assert.Null(await Given("""{"issue-1":{"course":"list"},"issue-3":{"course":"list"}}"""));
        Assert.Contains("- $.output.issue-2: has no verdict; give it, or name it in larger\n", sent[^1], StringComparison.Ordinal);
        Assert.Null(await Given("""{"issue-2":{"course":"nowhere"}}"""));
        Assert.Contains("issue-2", sent[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("- $.output.issue-3", sent[^1], StringComparison.Ordinal);
        Assert.Null(await Given("""{"issue-2":{"course":"fix"}}"""));
        Assert.Contains("- $.output.issue-2.course: not here\n", sent[^1], StringComparison.Ordinal);
        Assert.Null(await Given("""{"issue-2":{"course":"list"},"issue-9":{"course":"list"}}"""));
        Assert.Contains("issue-9", sent[^1], StringComparison.Ordinal);
        Assert.Null(await Given("""{"issue-2":{"course":"list"},"larger":["issue-2"]}"""));
        Assert.Contains("- $.output.issue-2: is named in larger too", sent[^1], StringComparison.Ordinal);
        Assert.Null(await Given("""{"larger":["issue-1"]}"""));
        Assert.Contains("larger", sent[^1], StringComparison.Ordinal);

        var ended = await Given("""{"issue-2":{"course":"list"},"larger":[]}""");
        Assert.Equal(members, ((JsonObject)JsonNode.Parse(ended!.StructuredOutput!)!).Where(member => member.Key != "larger").Select(member => member.Key).Order(StringComparer.Ordinal));

        Task<AgentRunResult?> Given(string answer)
            => gate.CheckedAsync(Envelopes.Of(JsonNode.Parse(answer)), "t", new NoEvents(), message =>
            {
                sent.Add(message);
                return Task.CompletedTask;
            });
    }

    private sealed class NoEvents : IAgentEventSink
    {
        /// <inheritdoc/>
        public ValueTask EmitAsync(AgentEvent @event) => ValueTask.CompletedTask;
    }
}
