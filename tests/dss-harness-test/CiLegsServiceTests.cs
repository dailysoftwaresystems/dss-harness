using System.Text.Json;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// check-ci-legs over job metadata a test supplies. The separation these tests pin is the point of
/// the command: a leg that ran out of its budget and a leg whose tests actually failed have opposite
/// remedies -- re-derive the first, fix the second -- and a check that reports them as one number
/// sends a reader to debug code that never ran.
/// </summary>
public sealed class CiLegsServiceTests
{
    private const string Workflow =
        """
        name: Pipeline
        on: [push]
        """;

    /// <summary>
    /// How these tests' workflow names a leg's job: <c>unit (leg, ..., budget, attempt)</c>, the budget the
    /// second-to-last matrix value, where the job carries one. Declared, as a repository declares its own.
    /// </summary>
    private const string LegJobPattern = @"^unit \((?<leg>[^,)]+)(?:.*,\s*(?<budget>[0-9]+)\s*,\s*[0-9]+\s*\)\s*$)?";

    [Fact]
    public async Task ALegThatOverranItsBudget_IsReportedAsAnOverrun_AndNotAsAFailure()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var run = Run(
            Leg("linux-clang-asan", budgetMinutes: 45, testSeconds: 2900, testFailed: true),
            Leg("windows-msvc-release", budgetMinutes: 45, testSeconds: 829, testFailed: true));

        var report = await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken);

        var overran = Assert.Single(report.Overran);
        Assert.Equal("linux-clang-asan", overran.Leg);
        Assert.False(overran.Success);
        Assert.Contains("possible budget overrun", Assert.Single(overran.Errors), StringComparison.Ordinal);
        Assert.DoesNotContain("real test failure", Assert.Single(overran.Errors), StringComparison.Ordinal);

        var real = Assert.Single(report.RealFailures);
        Assert.Equal("windows-msvc-release", real.Leg);
        Assert.False(real.Overran);
        Assert.Contains("real test failure", Assert.Single(real.Errors), StringComparison.Ordinal);

        var outcome = CiLegsReports.Render(report, json: false);
        Assert.Equal(CiExit.LegRed, outcome.ExitCode);
        Assert.Contains("1 real failure(s)", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("1 possible budget overrun(s)", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run's commit is shown as every message of the tool's shows a commit, by the one rule that says how
    /// (<see cref="ReportText.Commit"/>), never cut by a length of the command's own; and --json carries it whole, so a
    /// reader who needs the commit never has only its start.
    /// </summary>
    [Fact]
    public async Task CheckCiLegs_ShowsTheFullShaInJson()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        const string Sha = "0123456789abcdef0123456789abcdef01234567";
        var run = Run(Leg("linux-clang-asan", budgetMinutes: 45, testSeconds: 60, testFailed: false)) with { HeadSha = Sha, Workflow = "Pipeline" };

        var report = await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken);
        var text = CiLegsReports.Render(report, json: false).Data;
        using var document = JsonDocument.Parse(Assert.Single(CiLegsReports.Render(report, json: true).Data));

        Assert.Equal($"run 4242  {Assert.Single(report.Runs).Workflow}  work  {ReportText.Commit(Sha)}  2026-09-16T00:00:00Z", text[0]);
        Assert.Equal(Sha, document.RootElement.GetProperty("runs")[0].GetProperty("headSha").GetString());
    }

    [Fact]
    public void ItsCodes_StayInsideThePerCommandRange()
    {
        // Codes 1-9 belong to a command's own contract; a shared code lives at 10 or above. A code
        // that strayed out of the range would collide with a cross-cutting one and be read as it.
        Assert.InRange(CiExit.LegRed, 1, 9);
        Assert.InRange(CiExit.MatrixDidNotRun, 1, 9);
        Assert.NotEqual(CiExit.LegRed, CiExit.MatrixDidNotRun);
    }

    [Fact]
    public async Task ABuildFailure_IsNeverClassifiedAsAnOverrun()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var job = new CiJob(
            "unit (linux-gcc-debug, ubuntu-latest, gcc, g++, Debug, none, 45, 1)",
            CiConclusions.Failure,
            [
                new CiStep("Build", CiConclusions.Failure, Moment(0), Moment(9000)),
                new CiStep("Test", CiConclusions.Skipped, null, null),
            ]);

        var report = await Service(harness, Run(job)).CheckAsync(temp.Path, Request(), cancellationToken);

        var leg = Assert.Single(report.Red);
        Assert.False(leg.Overran);
        Assert.Contains("Build step failed", Assert.Single(leg.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALegWithNoBudgetFromAnySource_IsNotClassified()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, budgetMinutes: 0);

        var job = new CiJob(
            "unit (linux-gcc-debug)",
            CiConclusions.Failure,
            [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(120))]);

        var report = await Service(harness, Run(job)).CheckAsync(temp.Path, Request(), cancellationToken);

        var leg = Assert.Single(report.Red);
        Assert.False(leg.Overran);
        Assert.True(leg.Unclassified);
        Assert.Null(leg.BudgetSeconds);
        Assert.Contains("invents its denominator", Assert.Single(leg.Errors), StringComparison.Ordinal);

        // Counted as what it is: its own line calls it neither, and neither does the summary.
        Assert.Empty(report.RealFailures);
        Assert.Contains(
            "0 real failure(s) and 0 possible budget overrun(s), besides 1 whose test step failed with no budget to measure it against",
            CiLegsReports.Render(report, json: false).Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A budget group that captures something other than a whole number of minutes is refused, never read as no
    /// budget: the next source would answer for it without a word, and a pattern that reads every budget wrong would
    /// pass unnoticed.
    /// </summary>
    [Fact]
    public async Task ABudgetThatIsNoWholeNumberOfMinutes_IsRefused_NeverReadAsNone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, ci: new CiSettings
        {
            LegJobPattern = @"^unit \((?<leg>[^,)]+), (?<budget>[^)]+)\)",
            BuildStep = "Build",
            TestStep = "Test",
            LegBudgetMinutes = 2,
        });

        var run = Run(new CiJob("unit (linux-gcc-debug, 15m)", CiConclusions.Failure, []));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("ci.legJobPattern's budget group captured '15m' from job 'unit (linux-gcc-debug, 15m)'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDeclaredBudget_AnswersWhenTheJobNameDoesNot()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, budgetMinutes: 2);

        var job = new CiJob(
            "unit (linux-gcc-debug)",
            CiConclusions.Failure,
            [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(180))]);

        var report = await Service(harness, Run(job)).CheckAsync(temp.Path, Request(), cancellationToken);

        var leg = Assert.Single(report.Red);
        Assert.Equal(120, leg.BudgetSeconds);
        Assert.Equal("ci.legBudgetMinutes", leg.BudgetSource);
        Assert.True(leg.Overran);
    }

    /// <summary>
    /// Only a failure is red, and only a leg that ended green is a pass: one still to end, cancelled or timed out is said as
    /// that, and with none red the answer is incomplete - never every leg green.
    /// </summary>
    [Theory]
    [InlineData("cancelled", HarnessExit.Incomplete, "cancelled", "unsettled")]
    [InlineData("timed_out", HarnessExit.Incomplete, "timed_out", "unsettled")]
    [InlineData(null, HarnessExit.Incomplete, "still to end", "pending")]
    [InlineData("neutral", HarnessExit.Success, "green", "green")]
    [InlineData("skipped", HarnessExit.Success, "green", "green")]
    public async Task OnlyFailureIsRed_AndOnlyALegThatEndedGreenIsAPass(string? conclusion, int exitCode, string said, string state)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var job = new CiJob("unit (linux-gcc-debug, ubuntu-latest, gcc, g++, Debug, none, 45, 1)", conclusion, []);

        var report = await Service(harness, Run(job)).CheckAsync(temp.Path, Request(), cancellationToken);

        Assert.Empty(report.Red);
        var outcome = CiLegsReports.Render(report, json: false);
        Assert.Equal((exitCode, exitCode == HarnessExit.Success), (outcome.ExitCode, report.Passed));
        Assert.Contains($"linux-gcc-debug            {said} ", outcome.Data[1], StringComparison.Ordinal);
        Assert.Equal(conclusion == "skipped", outcome.Message.EndsWith(", 1 of them skipped, which ran nothing", StringComparison.Ordinal));

        var document = CiLegsReports.LegDocument(report.Legs[0]);
        Assert.Equal((state, state == "green"), (document["state"]!.GetValue<string>(), document["success"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task AGreenLegNearItsCap_IsWarnedAboutWithoutBeingRed()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var job = new CiJob(
            "unit (linux-clang-asan, ubuntu-latest, clang, clang++, Debug, address, 45, 1)",
            CiConclusions.Success,
            [new CiStep("Test", CiConclusions.Success, Moment(0), Moment(2600))]);

        var report = await Service(harness, Run(job)).CheckAsync(temp.Path, Request(), cancellationToken);

        var leg = Assert.Single(report.Legs);
        Assert.True(leg.Success);
        Assert.Contains("re-derive the budget", Assert.Single(leg.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunWithNoLegAtAll_IsItsOwnAnswer_AndNeverAPass()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var run = Run(new CiJob("label-check", CiConclusions.Skipped, []));

        var report = await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken);
        var outcome = CiLegsReports.Render(report, json: false);

        Assert.True(report.MatrixNeverRan);
        Assert.Equal(CiExit.MatrixDidNotRun, outcome.ExitCode);
        Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);
    }

    /// <summary>
    /// A leg is whatever job the declared pattern matches, named by its leg group, and read through the
    /// steps the settings name: nothing about a workflow is assumed. A job the pattern does not match, or
    /// whose leg it captures empty, is no leg.
    /// </summary>
    [Fact]
    public async Task ALegIsWhatTheDeclaredPatternMatches_ReadThroughTheStepsItNames()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, ci: new CiSettings
        {
            LegJobPattern = @"^(?:.* / )?check \[(?<leg>[a-z-]*)\]$",
            BuildStep = "Compile",
            TestStep = "Verify",
            LegBudgetMinutes = 2,
        });

        var run = Run(
            new CiJob(
                "ci / check [mac-arm]",
                CiConclusions.Failure,
                [
                    new CiStep("Compile", CiConclusions.Success, Moment(0), Moment(60)),
                    new CiStep("Verify", CiConclusions.Failure, Moment(60), Moment(240)),
                ]),
            new CiJob("check []", CiConclusions.Failure, []),
            new CiJob("lint", CiConclusions.Failure, []));

        var report = await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken);

        var leg = Assert.Single(report.Legs);
        Assert.Equal("mac-arm", leg.Leg);
        Assert.True(leg.Overran);
        Assert.StartsWith("the Verify step failed at 180s of a 120s budget", Assert.Single(leg.Errors), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose job name gave no budget takes it from its workflow, where the declared pattern finds it
    /// with the leg's own name, as itself - a name with regular-expression characters in it among them - and
    /// never another leg's whose name begins the same.
    /// </summary>
    [Fact]
    public async Task TheWorkflowGivesALegItsBudget_WhereItsJobNameDoesNot()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(
            temp,
            budgetMinutes: 0,
            workflow: "    - { leg: mac-arm-x, minutes: 9 }\n    - { leg: mac-arm, minutes: 3 }\n    - { leg: clang++-asan, minutes: 2 }\n",
            workflowBudget: "leg: {leg}, minutes: (?<budget>[0-9]+)");

        var run = Run(
            new CiJob("unit (mac-arm)", CiConclusions.Failure, [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(200))]),
            new CiJob("unit (clang++-asan)", CiConclusions.Failure, [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(30))]));

        var report = await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken);

        var mac = Assert.Single(report.Legs, leg => leg.Leg == "mac-arm");
        Assert.Equal(180, mac.BudgetSeconds);
        Assert.Equal("workflow", mac.BudgetSource);
        Assert.True(mac.Overran);

        var clang = Assert.Single(report.Legs, leg => leg.Leg == "clang++-asan");
        Assert.Equal(120, clang.BudgetSeconds);
        Assert.False(clang.Overran);
    }

    /// <summary>
    /// A workflow a checkout wrote with CRLF gives a leg its budget from a pattern ending in $, as one written
    /// with LF does: each line is read without the carriage return that ends it.
    /// </summary>
    [Fact]
    public async Task AWorkflowWrittenWithCrlf_GivesALegItsBudget_ToAPatternEndingInADollar()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(
            temp,
            budgetMinutes: 0,
            workflow: "    - { leg: mac-arm, minutes: 3 }\r\n",
            workflowBudget: "leg: {leg}, minutes: (?<budget>[0-9]+) }$");

        var run = Run(new CiJob("unit (mac-arm)", CiConclusions.Failure, [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(200))]));

        var report = await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken);

        Assert.Equal(180, Assert.Single(report.Legs, leg => leg.Leg == "mac-arm").BudgetSeconds);
    }

    /// <summary>
    /// A repository whose settings do not say how its workflows name legs and steps is refused, naming what
    /// to set, and never read by names this tool made up: those are some other workflow's, and would find
    /// no leg here, or the wrong ones.
    /// </summary>
    [Theory]
    [InlineData(null, null, null, "ci.legJobPattern, ci.buildStep, ci.testStep are not set")]
    [InlineData("^unit \\((?<leg>[^,)]+)", "Build", null, "ci.testStep is not set")]
    [InlineData("^unit \\((?<leg>[^,)]+)", null, "Test", "ci.buildStep is not set")]
    public async Task AWorkflowWhoseLegsAreNotDeclared_IsRefused_NamingWhatToSet(string? pattern, string? build, string? test, string expected)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, ci: new CiSettings { LegJobPattern = pattern, BuildStep = build, TestStep = test });

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(harness, Run(Leg("linux-gcc-debug", budgetMinutes: 45, testSeconds: 60, testFailed: true)))
                .CheckAsync(temp.Path, Request(), cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains(expected, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("This is not a pass.", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'dssharness help ci'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pattern is matched in time linear in the job's name however it nests, so one written to backtrack - which a match
    /// timeout once refused - answers, here that the job is no leg; and a pattern the linear engine cannot match is
    /// refused naming what it lacks, never read as no match: the job it could not read would be missing from the report,
    /// and a red leg with it.
    /// </summary>
    [Fact]
    public async Task APatternIsMatchedLinearly_AndOneTheLinearEngineLacks_IsRefused_NeverReadAsNoMatch()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await PrepareAsync(temp, ci: new CiSettings
        {
            LegJobPattern = "^(?<leg>(?:a|aa)+)$",
            BuildStep = "Build",
            TestStep = "Test",
            LegBudgetMinutes = 2,
        });
        var run = Run(new CiJob(new string('a', 4_000) + "!", CiConclusions.Failure, []));

        var answered = await Service(nested, run).CheckAsync(temp.Path, Request(), cancellationToken);

        Assert.Empty(answered.Legs);
        Assert.Equal([$"{new string('a', 4_000)}!=failure"], Assert.Single(answered.Runs).JobsPresent);

        using var other = new TempDirectory();
        var backreference = await PrepareAsync(other, ci: new CiSettings
        {
            LegJobPattern = @"^(?<leg>(a)\2)$",
            BuildStep = "Build",
            TestStep = "Test",
            LegBudgetMinutes = 2,
        });

        // The refusal comes from the one check a pattern a file declares is held to, at the configuration's own
        // door: the pattern never reaches a job, so no job is read as no match.
        var refused = await Assert.ThrowsAsync<ConfigException>(() => Service(backreference, run).CheckAsync(other.Path, Request(), cancellationToken));

        Assert.Contains(
            "ci.legJobPattern is not a valid regular expression: The pattern '^(?<leg>(a)\\2)$' holds a backreference, which .NET's linear-time matcher lacks",
            refused.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunThatAnsweredNoJobRows_IsFatal_AndNeverAPass()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(harness, new CiRun(1, "sha", "main", "now", null, [])).CheckAsync(temp.Path, Request(), cancellationToken));

        Assert.Contains("not a pass", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoRunForTheBranch_IsRefused_RatherThanReportedAsGreen()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var service = new CiLegsService(harness.ContextLoader, new StubCiJobSource([]), harness.GitClient, harness.FileSystem);

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => service.CheckAsync(temp.Path, Request(), cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("not a pass", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// CI is read on the branch checked out where none is named and on the one named where one is, each read given the
    /// caller's limit where it gives one; a detached HEAD, on no branch, is refused - not a pass.
    /// </summary>
    [Fact]
    public async Task CiIsReadOnTheBranchCheckedOut_OrTheOneNamed()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        temp.WriteFile("file.txt", "content\n");
        await harness.CommitAllAsync(temp.Path, "initial", cancellationToken);
        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "-b", "work"], cancellationToken);
        var source = new StubCiJobSource([Run(Leg("linux-clang-asan", budgetMinutes: 45, testSeconds: 10, testFailed: false))]);
        var service = new CiLegsService(harness.ContextLoader, source, harness.GitClient, harness.FileSystem);

        _ = await service.CheckAsync(temp.Path, Request(), cancellationToken);
        var unlimited = source.Limits.Count;
        _ = await service.CheckAsync(temp.Path, Request() with { Branch = "release", ReadTimeLimit = TimeSpan.FromMinutes(7) }, cancellationToken);

        Assert.Equal(["work", "release"], source.Branches);
        Assert.Equal(source.Limits.Count, unlimited * 2);
        Assert.All(source.Limits.Take(unlimited), limit => Assert.Null(limit));
        Assert.All(source.Limits.Skip(unlimited), limit => Assert.Equal(TimeSpan.FromMinutes(7), limit));

        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "--detach"], cancellationToken);
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.CheckAsync(temp.Path, Request(), cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.StartsWith("There is no branch to ask about (a detached HEAD?), so CI was NOT read.", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// One run a check of a commit is a job of is classified as every run the command reads is: its legs, each budget from
    /// the run's own workflow file where it is among the repository's - and from the other sources where it is not - and
    /// every read given the caller's limit.
    /// </summary>
    [Theory]
    [InlineData(".github/workflows/pipeline.yml", 180.0, "workflow")]
    [InlineData(".github/workflows/elsewhere.yml", 3000.0, "ci.legBudgetMinutes")]
    public async Task ARunACheckIsAJobOf_IsClassified_ItsBudgetFromItsOwnWorkflow(string workflowPath, double budget, string source)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, workflow: "    - { leg: mac-arm, minutes: 3 }\n", workflowBudget: "leg: {leg}, minutes: (?<budget>[0-9]+)");
        var jobs = new StubCiJobSource([Run(new CiJob("unit (mac-arm)", CiConclusions.Failure, [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(200))]) { Id = 9 }) with { Workflow = "Pipeline", WorkflowPath = workflowPath }]);

        var report = await new CiLegsService(harness.ContextLoader, jobs, harness.GitClient, harness.FileSystem)
            .ClassifyRunAsync(temp.Path, 4242, TimeSpan.FromMinutes(9), cancellationToken);

        var leg = Assert.Single(report.Legs);
        Assert.Equal(("mac-arm", budget, source), (leg.Leg, leg.BudgetSeconds, leg.BudgetSource));
        Assert.Equal([4242L], jobs.RunsRead);
        Assert.Equal([TimeSpan.FromMinutes(9)], jobs.Limits);
    }

    /// <summary>
    /// On Linux and macOS a workflow <c>ci.workflows</c> names with a backslash is the file its check at load reads - either
    /// slash parting the names of every configured path - and gives a leg its budget: never refused as not a file. Red where
    /// it was joined to the tree as this machine spells a path, its backslash a character of one name.
    /// </summary>
    [Fact]
    public async Task OnLinuxAndMacOs_AWorkflowNamedWithABackslash_IsReadAsItsCheckAtLoadReadsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a backslash parts the names of every path.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(
            temp,
            workflow: "    - { leg: mac-arm, minutes: 3 }\n",
            ci: new CiSettings
            {
                LegBudgetMinutes = 0,
                LegJobPattern = LegJobPattern,
                BuildStep = "Build",
                TestStep = "Test",
                WorkflowBudgetPattern = "leg: {leg}, minutes: (?<budget>[0-9]+)",
                Workflows = [@".github\workflows\pipeline.yml"],
            });
        var run = Run(new CiJob("unit (mac-arm)", CiConclusions.Failure, [new CiStep("Test", CiConclusions.Failure, Moment(0), Moment(200))]));

        var leg = Assert.Single((await Service(harness, run).CheckAsync(temp.Path, Request(), cancellationToken)).Legs);

        Assert.Equal(("mac-arm", 180.0, "workflow"), (leg.Leg, leg.BudgetSeconds, leg.BudgetSource));
    }

    /// <summary>A repository whose ci settings do not say which jobs are legs has none to classify: the run's jobs are all there is, and nothing is refused.</summary>
    [Fact]
    public async Task ARunOfARepositoryWithNoLegConventions_HasNoLegs()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, ci: new CiSettings());
        var jobs = new StubCiJobSource([Run(new CiJob("unit (mac-arm)", CiConclusions.Failure, []))]);

        var report = await new CiLegsService(harness.ContextLoader, jobs, harness.GitClient, harness.FileSystem)
            .ClassifyRunAsync(temp.Path, 4242, null, cancellationToken);

        Assert.Empty(report.Legs);
        Assert.False(report.MatrixRan);
        Assert.Equal(["unit (mac-arm)=failure"], report.JobsPresent);
        Assert.Equal("run 4242", report.Workflow);
    }

    private static CiLegsService Service(HarnessFactory harness, CiRun run)
        => new(harness.ContextLoader, new StubCiJobSource([run]), harness.GitClient, harness.FileSystem);

    private static CiLegsRequest Request() => new(Branch: null, CiLegsRequest.DefaultLimit, []);

    private static CiRun Run(params CiJob[] jobs)
        => new(4242, "deadbeefcafe", "work", "2026-09-16T00:00:00Z", CiConclusions.Failure, jobs);

    private static CiJob Leg(string leg, int budgetMinutes, double testSeconds, bool testFailed) => new(
        $"unit ({leg}, ubuntu-latest, clang, clang++, Debug, none, {budgetMinutes}, 1)",
        testFailed ? CiConclusions.Failure : CiConclusions.Success,
        [
            new CiStep("Build", CiConclusions.Success, Moment(0), Moment(60)),
            new CiStep(
                "Test",
                testFailed ? CiConclusions.Failure : CiConclusions.Success,
                Moment(60),
                Moment(60 + testSeconds)),
        ]);

    private static DateTimeOffset Moment(double seconds)
        => new DateTimeOffset(2026, 9, 16, 0, 0, 0, TimeSpan.Zero).AddSeconds(seconds);

    /// <summary>A repository whose one workflow is <see cref="Workflow"/> and <paramref name="workflow"/>, with ci settings as given.</summary>
    /// <param name="temp">Where the repository is.</param>
    /// <param name="budgetMinutes">ci.legBudgetMinutes.</param>
    /// <param name="workflow">What the workflow holds besides its name.</param>
    /// <param name="workflowBudget">ci.workflowBudgetPattern.</param>
    /// <param name="ci">The ci settings, where a test declares its own: in place of the conventions above, budgetMinutes and workflowBudget; the workflow is written all the same.</param>
    private static async Task<HarnessFactory> PrepareAsync(
        TempDirectory temp,
        int budgetMinutes = 50,
        string workflow = "",
        string? workflowBudget = null,
        CiSettings? ci = null)
    {
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        await harness.InitializeHarnessAsync(
            temp.Path,
            cancellationToken,
            new HarnessConfig
            {
                Ci = ci ?? new CiSettings
                {
                    LegBudgetMinutes = budgetMinutes,
                    LegJobPattern = LegJobPattern,
                    BuildStep = "Build",
                    TestStep = "Test",
                    WorkflowBudgetPattern = workflowBudget,
                },
            });

        var workflows = temp.Combine(".github", "workflows");
        Directory.CreateDirectory(workflows);
        File.WriteAllText(Path.Combine(workflows, "pipeline.yml"), Workflow + "\n" + workflow);

        return harness;
    }
}
