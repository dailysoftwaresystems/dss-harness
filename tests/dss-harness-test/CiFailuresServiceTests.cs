using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// read-ci-failures says what a commit's red checks failed by, as they stand when it is typed: each thing that failed once,
/// however many rows of it and jobs it failed, never a job's log - which it keeps whole - and one failure whole by the name it gave it.
/// </summary>
public sealed class CiFailuresServiceTests : IDisposable
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private readonly TempDirectory _repository = new();
    private readonly HarnessFactory _harness = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose() => _repository.Dispose();

    /// <summary>
    /// A test that failed alike in two jobs is said once with both, one that failed in one of them with that one, and one
    /// whose message differs is said with each message; each with its place, relative to the repository on either runner. The
    /// last line counts what is still to end, the exit is a red check's, and no line of the log that says no failure is there.
    /// </summary>
    [Fact]
    public async Task ATestRedInTwoJobs_IsSaidOnceWithBoth_AndWhatIsStillToEndIsCounted()
    {
        var service = await ServiceAsync(
            [Job(11, "test (linux)"), Job(12, "test (windows)"), Job(13, "test (mac)", "in_progress", null), Job(14, "build", conclusion: "success")],
            new Dictionary<long, string>
            {
                [11] = Log("/home/runner/work/app/app/", ("App.Tests.RatesTests.Holds", "Assert.Equal() Failure: Values differ\nExpected: 1\nActual:   2", 45), ("App.Tests.Paths.Keeps", "of linux", 7)),
                [12] = Log(@"D:\a\app\app\", ("App.Tests.RatesTests.Holds", "Assert.Equal() Failure: Values differ\nExpected: 1\nActual:   2", 45), ("App.Tests.Paths.Keeps", "of windows", 7)),
            });

        var outcome = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path) { Commit = "HEAD" }, Token), json: false);

        Assert.Equal((CiExit.LegRed, $"{Commit}: 2 cause(s) in 2 red check(s)"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                $"{Commit}: 4 check(s), 2 red, 1 green, 1 still to end",
                "",
                "App.Tests.RatesTests.Holds failed at tests/Rates.cs:45",
                "  Assert.Equal() Failure: Values differ",
                "  Expected: 1",
                "  Actual:   2",
                "  in test (linux | windows) [11/f1]",
                "",
                "App.Tests.Paths.Keeps failed at tests/Rates.cs:7",
                "  of linux",
                "  in test (linux) [11/f2]",
                "  in test (windows) [12/f2] also:",
                "    of windows",
                "",
                $"logs, whole, each by its job's number: {Kept()}",
                "one item whole: dssharness read-ci-failures --item 11/f1",
            ],
            outcome.Data);
        Assert.Contains("running... 684 completed", File.ReadAllText(Path.Combine(Kept(), "test (linux).11.log")), StringComparison.Ordinal);
        Assert.Equal("*\n", File.ReadAllText(_repository.Combine(".harness-config", "runs", ".gitignore")));
    }

    /// <summary>
    /// A test with no place that failed on four machines is one cause, though each names its own folders, run and times: its
    /// message once, with every job. The two that say something else are told together with that alone, and a row of the test
    /// that failed otherwise is a cause of its own. Red where messages are one only as they are written.
    /// </summary>
    [Fact]
    public async Task ATestThatFailedAlikeOnEveryMachine_IsSaidOnce_AndWhatOneAloneSaysIsKept()
    {
        var service = await ServiceAsync(
            [Job(11, "test (linux)"), Job(12, "test (mac)"), Job(13, "test (windows)"), Job(14, "test (arm)")],
            new Dictionary<long, string>
            {
                [11] = Placeless(("App.Tests.Started.Holds(at: 1)", "/home/runner/_temp/dht/c49/e9210ab19056", "/", "2s", "20261229-065253-527e8c0f", "No such file"), ("App.Tests.Started.Holds(at: 2)", "/home/runner/_temp/dht/c49/e9210ab19057", "/", "2s", "20261229-065253-527e8c0e", "It is held")),
                [12] = Placeless(("App.Tests.Started.Holds(at: 1)", "/Users/runner/_temp/dht/613/b5ed928d117d", "/", "7s 038ms", "20261229-065112-91adb55d", "No such file")),
                [13] = Placeless(("App.Tests.Started.Holds(at: 1)", @"D:\a\_temp\dht\227c\71e3514dfac4", @"\", "49ms", "20261229-070002-be83d489", "The file is not found")),
                [14] = Placeless(("App.Tests.Started.Holds(at: 1)", @"D:\b\dht\988\1bac0e958a59", @"\", "3s", "20261229-071021-8cbb2784", "The file is not found")),
            });

        var outcome = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        Assert.Equal(
            [
                "App.Tests.Started.Holds(at: 1) failed",
                "  the leg failed after 2s: started '/home/runner/_temp/dht/c49/e9210ab19056/other/App' in /home/runner/_temp/dht/c49/e9210ab19056/runs/20261229-065253-527e8c0f",
                "  No such file",
                "  in test (linux | mac) [11/f1, 12/f1]",
                "  in test (windows | arm) [13/f1, 14/f1] also:",
                "    The file is not found",
                "",
                "App.Tests.Started.Holds(at: 2) failed",
                "  the leg failed after 2s: started '/home/runner/_temp/dht/c49/e9210ab19057/other/App' in /home/runner/_temp/dht/c49/e9210ab19057/runs/20261229-065253-527e8c0e",
                "  It is held",
                "  in test (linux) [11/f2]",
                "",
            ],
            outcome.Data.Skip(2).Take(12));
        Assert.EndsWith(": 2 cause(s) in 4 red check(s)", outcome.Message, StringComparison.Ordinal);

        static string Placeless(params (string Test, string Root, string Slash, string Took, string Run, string Why)[] failures) => Lines(
        [
            .. failures.SelectMany(failure => (string[])
            [
                $"failed {failure.Test} (1s 2ms)",
                $"  the leg failed after {failure.Took}: started '{failure.Root}{failure.Slash}other{failure.Slash}App' in {failure.Root}{failure.Slash}runs{failure.Slash}{failure.Run}",
                $"  {failure.Why}",
            ]),
            "Test run summary: Failed!",
            "##[error]Process completed with exit code 2.",
        ]);
    }

    /// <summary>
    /// Two members of one document are one machine's: what they differ by is told though it is a path or a time, and only a
    /// message told before is compared with it as another machine's. Red where one rule compares both.
    /// </summary>
    [Fact]
    public void TwoMembersOfOneDocument_AreComparedAsTheyAreWritten()
    {
        var words = new FailureWords();

        Assert.Equal(
            ["expected: the file was written to '/r/main/src/app/A.cs'", "actual: the file was written to '/r/tree/src/app/A.cs'", "first: the run of all its tests had ended after 2s", "second: the run of all its tests had ended after 9s", "\u2026"],
            words.Of("""{ "expected": "the file was written to '/r/main/src/app/A.cs'", "actual": "the file was written to '/r/tree/src/app/A.cs'", "first": "the run of all its tests had ended after 2s", "second": "the run of all its tests had ended after 9s" }"""));
        Assert.Empty(words.More("""{ "expected": "the file was written to 'D:/w/main/src/app/A.cs'", "actual": "the file was written to 'D:/w/tree/src/app/A.cs'", "first": "the run of all its tests had ended after 3s", "second": "the run of all its tests had ended after 4s" }"""));
    }

    /// <summary>What two machines' messages are compared by leaves out what a machine alone gives, and nothing else.</summary>
    /// <param name="one">What one machine wrote.</param>
    /// <param name="other">What another did.</param>
    /// <param name="alike">Whether they say the same.</param>
    [Theory]
    [InlineData("in /home/a/t/e9210ab19056/x/App", @"in D:\b\71e3514dfac4\x\App", true)]
    [InlineData("in '/home/a/app/src/one/A.cs'", @"in 'C:\w\app\src\one\A.cs'", true)]
    [InlineData("in '/home/a/app/src/one/A.cs'", "in '/home/a/app/src/two/A.cs'", false)]
    [InlineData("of 20261229-065253-527e8c0f", "of 20261229-065112-91adb55d", true)]
    [InlineData("failed after 2s: it", "failed after 1m20s: it", true)]
    [InlineData("Actual: 2s", "Actual: 7s", false)]
    [InlineData("see https://one.example/a/b/c/d", "see https://two.example/x/b/c/d", false)]
    [InlineData("Expected: 1", "Expected: 2", false)]
    [InlineData("of /r/src/One.cs;/r/a/b/c.cs", "of /r/src/Two.cs;/r/a/b/c.cs", false)]
    [InlineData("of /r/src/One.cs,/r/a/b/c.cs", "of /r/src/Two.cs,/r/a/b/c.cs", false)]
    [InlineData("of /r/src/One.cs:/r/a/b/c.cs", "of /r/src/Two.cs:/r/a/b/c.cs", false)]
    [InlineData("of /r/app/src/One.cs;/r/a/b/c.cs", @"of D:\w\app\src\One.cs;D:\w\a\b\c.cs", true)]
    public void WhatAMachineAloneGives_IsNoDifference(string one, string other, bool alike)
        => Assert.Equal(alike, FailureWords.AnyMachines(one) == FailureWords.AnyMachines(other));

    /// <summary>
    /// The rows of one theory that failed alike at one place are one cause: the first with its message, how many more, every job,
    /// and the items each is read whole by; a row that failed elsewhere is a cause of its own.
    /// </summary>
    [Fact]
    public async Task TheRowsOfATheoryThatFailedAtOnePlace_AreOneCause_EachReachedByItsItem()
    {
        var service = await ServiceAsync(
            [Job(11, "all / test (linux, 1/2)"), Job(12, "all / test (mac, 2/2)")],
            new Dictionary<long, string>
            {
                [11] = Log("/home/runner/work/app/app/", ("App.Tests.Rates.Holds(at: 1)", "1 is not 2", 45), ("App.Tests.Rates.Holds(at: 2)", "2 is not 3", 45), ("App.Tests.Rates.Holds(at: 3)", "elsewhere", 9), ("App.Tests.Rates.Holds(at: 4)", "4 is not 5", 45)),
                [12] = Log("/Users/runner/work/app/app/", ("App.Tests.Rates.Holds(at: 1)", "1 is not 2", 45), ("App.Tests.Rates.Holds(at: 9)", "9 is not 10", 45)),
            });

        var outcome = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        Assert.Equal(
            [
                "App.Tests.Rates.Holds(at: 1) failed at tests/Rates.cs:45, and so did 3 other row(s) of it",
                "  1 is not 2",
                "  in all / test (linux, 1/2 | mac, 2/2) [11/f1-f2,f4, 12/f2]",
                "",
                "App.Tests.Rates.Holds(at: 3) failed at tests/Rates.cs:9",
                "  elsewhere",
                "  in all / test (linux, 1/2) [11/f3]",
                "",
            ],
            outcome.Data.Skip(2).Take(8));
        Assert.EndsWith(": 2 cause(s) in 2 red check(s)", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A job a signal ended says so first - which, its exit code and the command - and the tests that still ran as it was last
    /// heard of, never the rows of tests that passed or were skipped; one that failed tests before says both. A job whose step
    /// says itself why it failed is said by that alone, and what a runner prints of how it starts a step is none of it.
    /// </summary>
    [Fact]
    public async Task AJobASignalEnded_SaysWhichSignal_AndWhatStillRan_AndOneThatSaysWhyItself_IsSaidByThat()
    {
        const string Died = "/home/runner/work/_temp/a.sh: line 21:  1630 Bus error: 10           \"$suite\" --timeout 70m";
        const string Ran = "[slow] still running after 2m 00s: App.Tests.Slow.Waits(of: 2) (app-test.dll|net11.0|x64)";
        var service = await ServiceAsync(
            [Job(31, "test (mac)"), Job(32, "test (linux)"), Job(33, "result"), Job(34, "tools")],
            new Dictionary<long, string>
            {
                [31] = Lines("##[group]Run set -e", "shell: bash", "##[endgroup]", "[slow] still running after 1m 00s: App.Tests.Rates.Holds (app-test.dll|net11.0|x64)", Ran, "passed App.Tests.Rates.Holds (61s)", "skipped App.Tests.Windows.Only (0ms)", "  Only Windows has it.", Died, "##[error]Process completed with exit code 138."),
                [32] = Log("/home/runner/work/app/app/", ("App.Tests.Rates.Holds", "1 is not 2", 45)).Replace("Test run summary: Failed!", Died, StringComparison.Ordinal).Replace("exit code 2.", "exit code 135.", StringComparison.Ordinal),
                [33] = Lines("##[group]Run ./result", "shell: bash", "env:", "  RUN: 7", "##[endgroup]", "test: failure, so the result is failure", "##[error]the result is failing: test failure", "##[error]Process completed with exit code 1."),
                [34] = Lines("##[group]Run ./fetch", "shell: bash", "##[endgroup]", "passed App.Tests.Rates.Holds (61s)", "skipped App.Tests.Windows.Only (0ms)", "  Only Windows has it.", "no room left", "##[error]Process completed with exit code 3."),
            });

        var outcome = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        Assert.Equal(
            [
                "App.Tests.Rates.Holds failed at tests/Rates.cs:45",
                "  1 is not 2",
                "  in test (linux) [32/f1]",
                "",
                "test (mac):",
                "  shell: a program was ended by SIGBUS (Bus error), exit code 138: \"$suite\" --timeout 70m [31/d2]",
                "  still running after 2m 00s, when last said: App.Tests.Slow.Waits(of: 2) [31/d1]",
                "",
                "test (linux):",
                "  shell: a program was ended by SIGBUS (Bus error), exit code 135: \"$suite\" --timeout 70m [32/d1]",
                "",
                "red: result, no failed test [33]",
                "  the result is failing: test failure",
                "",
                "red: tools, no failed test [34]",
                "  no room left",
                "  Process completed with exit code 3.",
                "",
            ],
            outcome.Data.Skip(2).Take(18));

        using var document = JsonDocument.Parse(CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: true).Data[0]);

        Assert.Equal(["error", "failed", "error"], document.RootElement.GetProperty("failures").EnumerateArray().Select(failure => failure.GetProperty("outcome").GetString()));
        Assert.Equal("still running after 2m 00s, when last said: App.Tests.Slow.Waits(of: 2)", Assert.Single(document.RootElement.GetProperty("running").EnumerateArray()).GetProperty("message").GetString());
    }

    /// <summary>A job cut off at its time limit, or cancelled, is said by the last lines it printed, where it hung - never by the runner's word of the cut alone.</summary>
    /// <param name="cut">What the runner marks an error as it cuts the step off.</param>
    [Theory]
    [InlineData("The operation was canceled.")]
    [InlineData("The action 'Test' has timed out after 60 minutes.")]
    public async Task AJobCutOff_IsSaidByWhereItHung(string cut)
    {
        var service = await ServiceAsync(
            [Job(41, "test (mac)")],
            new Dictionary<long, string> { [41] = Lines("##[group]Run ./suite", "shell: bash", "##[endgroup]", "waits for the lock of 'shop'", $"##[error]{cut}") });

        var outcome = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        Assert.Equal(["red: test (mac), no failed test [41]", "  waits for the lock of 'shop'", $"  {cut}"], outcome.Data.Skip(2).Take(3));
    }

    /// <summary>
    /// A job no test of which failed is said by its errors; one that printed none this tool reads by what the step it failed
    /// in printed, never by the steps before it nor by what its clean-up printed after; and one whose log cannot be read says why.
    /// </summary>
    [Fact]
    public async Task AJobWithNoFailedTest_IsSaidByItsErrors_OrItsLastLines_OrWhyItsLogIsUnread()
    {
        var service = await ServiceAsync(
            [Job(21, "build (linux)"), Job(22, "set-up"), Job(23, "lost")],
            new Dictionary<long, string>
            {
                [21] = Lines("Restoring", "/home/runner/work/app/app/src/Rates.cs(9,5): error CS1002: ; expected [/home/runner/work/app/app/src/App.csproj]", "##[error]Process completed with exit code 1."),
                [22] = Lines("Current runner version", "##[group]Run ./fetch", "##[endgroup]", "fetching the tools", "no room left on the runner", "##[error]Process completed with exit code 3.", "Cleaning up orphan processes"),
            },
            new Dictionary<long, Exception> { [23] = new HarnessException(HarnessExit.CommandFailed, "the log has expired") });

        var report = await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token);

        var error = Assert.Single(report.Failures);
        Assert.Equal((null, "error", "src/Rates.cs:9"), (error.Test, error.Outcome, error.At));
        Assert.Contains("CS1002: ; expected", error.Message, StringComparison.Ordinal);
        Assert.Equal([(0, "d1")], error.In);
        Assert.Equal(["fetching the tools", "no room left on the runner", "Process completed with exit code 3."], report.Jobs[1].LastLines);
        Assert.Equal((null, "the log has expired."), (report.Jobs[2].Log, report.Jobs[2].Check.Unread));
        Assert.Contains("  no room left on the runner", CiFailuresReports.Render(report, json: false).Data);
    }

    /// <summary>
    /// Of one test's messages each reason is told once: a dump of JSON is said by the values in it that hold something, one that
    /// says a reason again without it, and another job's message without the clauses told before - what is left out marked. A
    /// message alone is said as it was written, a clause in it twice among them.
    /// </summary>
    [Fact]
    public void TheMessagesOfOneTest_TellEachReasonOnce_AndMarkWhatTheyLeaveOut()
    {
        const string Why = "the file changed and no project file says what is built on it";
        const string Rule = "every test runs of a leg that builds it, and of no other";
        var words = new FailureWords();

        Assert.Equal(
            ["leg: table", $"doubts[0].why: {Why}: clang 17 is too old; {Rule}", "whole: true", "because: lacking at 'one.cpp': \u2026 clang 17 is too old; \u2026", "\u2026"],
            words.Of($$"""{ "leg": "table", "listed": 0, "units": [], "doubts": [ { "why": "{{Why}}: clang 17 is too old; {{Rule}}" } ], "whole": true, "again": false, "off": null, "because": "lacking at 'one.cpp': {{Why}}: clang 17 is too old; {{Rule}}" }"""));
        Assert.Equal(["doubts[0].why: \u2026 clang 18 is too old; \u2026", "\u2026"], words.Of($$"""{ "doubts": [ { "why": "{{Why}}: clang 18 is too old; {{Rule}}" } ] }"""));
        Assert.Equal([$"Expected: {Why}. a", $"Actual:   {Why}. b", "{ no document"], new FailureWords().Of($"Expected: {Why}. a\n\nActual:   {Why}. b\n{{ no document"));
        Assert.Equal(["never came", "\u2026 2 line(s) of JSON", "pid 7", "{\"seq\":3}"], new FailureWords().Of("never came\n{\"seq\":1}\n{\"seq\":2}\npid 7\n{\"seq\":3}"));
    }

    /// <summary>
    /// A job read whole is read of the forge once: read again, its log and its annotations are asked for no more, and the answer
    /// is the same. One whose log could not be read is asked for again.
    /// </summary>
    [Fact]
    public async Task AJobReadWhole_IsNeverReadOfTheForgeAgain_AndOneThatWasNotIs()
    {
        var read = new List<long>();
        CiCheckRun[] checks = [Job(51, "test (linux)") with { Annotations = 1 }, Job(52, "lost")];
        var service = await ServiceAsync(
            checks,
            new Dictionary<long, string> { [51] = Log("/home/runner/work/app/app/", ("App.Tests.RatesTests.Holds", "of all", 45)) },
            new Dictionary<long, Exception> { [52] = new HarnessException(HarnessExit.CommandFailed, "no answer") },
            job =>
            {
                lock (read)
                {
                    read.Add(job);
                }

                return Task.CompletedTask;
            });

        var first = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);
        var again = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        Assert.Equal(first.Data, again.Data);
        Assert.Equal([51, 52, 52], read.Order());
    }

    /// <summary>
    /// What was kept of a job and no longer reads as it was kept - its digest cut, gone or of no digest's shape, its log changed,
    /// another build's reading - is read of the forge again and kept anew, the answer the same; an item of a digest that does not
    /// read is refused, naming the command that reads the job again.
    /// </summary>
    [Theory]
    [InlineData("61.digest.json", "\0\0\0\0")]
    [InlineData("61.digest.json", "{\"errors\":\"many\"}")]
    [InlineData("61.digest.json", null)]
    [InlineData("test (linux).61.log", "cut")]
    [InlineData("61.kept", "another build\nhash\ntest (linux).61.log")]
    public async Task AJobWhoseKeptFilesDoNotRead_IsReadOfTheForgeAgain(string file, string? holds)
    {
        var read = 0;
        var service = await ServiceAsync([Job(61, "test (linux)")], new Dictionary<long, string> { [61] = Log("/home/runner/work/app/app/", ("App.Tests.RatesTests.Holds", "of all", 45)) }, reading: _ =>
        {
            read++;
            return Task.CompletedTask;
        });
        var first = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        if (holds is null)
        {
            File.Delete(Path.Combine(Kept(), file));
        }
        else
        {
            File.WriteAllText(Path.Combine(Kept(), file), holds);
        }

        if (file.EndsWith("digest.json", StringComparison.Ordinal))
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.ReadItemAsync(new CiFailuresRequest(_repository.Path) { Item = "61/f1" }, Token));
            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains("'dssharness read-ci-failures' of its commit or its run", refused.Message, StringComparison.Ordinal);
        }

        var again = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);
        var kept = CiFailuresReports.Render(await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token), json: false);

        Assert.Equal(first.Data, again.Data);
        Assert.Equal(first.Data, kept.Data);
        Assert.Equal(2, read);
    }

    /// <summary>A commit, a run and an item are three questions: two of them in one call are a usage error that says what each reads.</summary>
    [Theory]
    [InlineData("--commit", "HEAD", "--run", "7", "--commit and --run cannot be combined")]
    [InlineData("--run", "7", "--item", "11/f1", "--run and --item cannot be combined")]
    public async Task TwoQuestionsInOneCall_AreAUsageError(string one, string its, string other, string others, string said)
    {
        var result = await CliRunner.RunAsync(["read-ci-failures", "-C", _repository.Path, one, its, other, others], Token);

        Assert.Equal(HarnessExit.UsageError, result.ExitCode);
        Assert.Contains(said, result.StandardError, StringComparison.Ordinal);
    }

    /// <summary>Telling the messages of one test takes work linear in them, whatever was told before each.</summary>
    [Fact]
    public void TellingManyMessagesOfOneTest_IsLinearInThem()
        => LinearWork.HoldsAtAnySize(size =>
        {
            var messages = Enumerable.Range(0, size).Select(at => $"the reason numbered {at} of all that this one test gave; the reason they all gave, told once and never again").ToList();
            var words = new FailureWords();

            return () => messages.ForEach(message => words.Of(message));
        });

    /// <summary>
    /// One failure is read whole by the name a reading gave it, the forge asked nothing; an item the job does not hold is
    /// refused naming those it holds, a job no reading kept naming the command that keeps it, and a name spelled as none is a
    /// usage error.
    /// </summary>
    [Fact]
    public async Task AnItem_IsReadWholeFromWhatAReadingKept()
    {
        var service = await ServiceAsync([Job(31, "test (linux)")], new Dictionary<long, string> { [31] = Log("/home/runner/work/app/app/", ("App.Tests.RatesTests.Holds", "of all", 45)) });
        await service.ReadAsync(new CiFailuresRequest(_repository.Path), Token);

        var outcome = CiFailuresReports.Render(await service.ReadItemAsync(new CiFailuresRequest(_repository.Path) { Item = "31/f1" }, Token), json: true);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!;
        var none = await Assert.ThrowsAsync<HarnessException>(() => service.ReadItemAsync(new CiFailuresRequest(_repository.Path) { Item = "31/f2" }, Token));
        var unkept = await Assert.ThrowsAsync<HarnessException>(() => service.ReadItemAsync(new CiFailuresRequest(_repository.Path) { Item = "32/f1" }, Token));
        var unspelt = await Assert.ThrowsAsync<HarnessException>(() => service.ReadItemAsync(new CiFailuresRequest(_repository.Path) { Item = "f1" }, Token));

        Assert.Equal((HarnessExit.Success, "App.Tests.RatesTests.Holds", "of all"), (outcome.ExitCode, document["item"]!["id"]!.GetValue<string>(), document["item"]!["message"]!.GetValue<string>()));
        Assert.Equal((HarnessExit.Refused, "Job 31 holds no item 'f2': it holds f1"), (none.ExitCode, none.Message[..38]));
        Assert.Equal((HarnessExit.Refused, "No reading in this tree kept what job 32 failed by: run 'dssharness read-ci-failures' of its commit or its run first."), (unkept.ExitCode, unkept.Message));
        Assert.Equal(HarnessExit.UsageError, unspelt.ExitCode);
    }

    /// <summary>
    /// With none red, every check green alone is a pass: one still to end or cancelled leaves it incomplete, and no check at
    /// all is its own answer. A run asked for is read by its commit, and its own jobs alone are counted.
    /// </summary>
    [Fact]
    public async Task WhereNoneIsRed_OnlyEveryCheckGreenPasses_AndARunIsReadByItsOwnJobs()
    {
        Assert.Equal((HarnessExit.Success, $"{Commit}: 1 check(s), 1 green"), await EndAsync([Job(41, "a", conclusion: "success")]));
        Assert.Equal((HarnessExit.Incomplete, $"{Commit}: 2 check(s), 1 green, 1 still to end"), await EndAsync([Job(41, "a", conclusion: "success"), Job(42, "b", "queued", null)]));
        Assert.Equal((HarnessExit.Incomplete, $"{Commit}: 1 check(s), 1 ended neither green nor red"), await EndAsync([Job(41, "a", conclusion: "cancelled")]));
        Assert.Equal(CiExit.MatrixDidNotRun, (await EndAsync([])).ExitCode);
        Assert.Equal((HarnessExit.Success, $"{Commit}: 1 check(s), 1 green"), await EndAsync([Job(41, "a", conclusion: "success"), Job(42, "b", run: 8)], run: 7));

        async Task<(int ExitCode, string Message)> EndAsync(IReadOnlyList<CiCheckRun> checks, long? run = null)
        {
            var outcome = CiFailuresReports.Render(await (await ServiceAsync(checks, new Dictionary<long, string>())).ReadAsync(new CiFailuresRequest(_repository.Path) { Run = run }, Token), json: false);

            return (outcome.ExitCode, outcome.Message);
        }
    }

    private string Kept() => _repository.Combine(".harness-config", "runs", "ci");

    private static CiCheckRun Job(long id, string name, string status = CiCheckRun.Completed, string? conclusion = "failure", long run = 7)
        => new(name, status, conclusion, $"https://ci/{id}", run, id) { Id = id, Repository = "app" };

    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => $"2026-12-28T20:48:28.7384577Z {line}\n"));

    /// <summary>A job's log as the test program writes it there: colours and all, each failure's stack in the runner's checkout.</summary>
    private static string Log(string checkout, params (string Test, string Message, int Line)[] failures)
        => Lines(
        [
            "running... 684 completed, 0 failed | active: 4 tests running",
            .. failures.SelectMany(failure => (string[])
            [
                $"\u001b[31mfailed\u001b[m {failure.Test} \u001b[90m(1s 2ms)\u001b[m",
                .. failure.Message.Split('\n').Select((line, at) => $"{(at == 0 ? "\u001b[31m" : string.Empty)}  {line}"),
                $"\u001b[m\u001b[90m    at {failure.Test.Split('(')[0]}() in {checkout}tests{(checkout[^1])}Rates.cs:{failure.Line}\u001b[90m",
                "    at System.Reflection.MethodBaseInvoker.InvokeWithNoArgs(Object obj, BindingFlags invokeAttr)",
            ]),
            "\u001b[mTest run summary: Failed!",
            "##[error]Process completed with exit code 2.",
        ]);

    private async Task<CiFailuresService> ServiceAsync(IReadOnlyList<CiCheckRun> checks, IReadOnlyDictionary<long, string> logs, IReadOnlyDictionary<long, Exception>? unread = null, Func<long, Task>? reading = null)
    {
        if (!Directory.Exists(_repository.Combine(".harness-config")))
        {
            await _harness.InitializeHarnessAsync(_repository.Path, Token, new HarnessConfig());
        }

        var source = new StubCiJobSource([new CiRun(7, Commit, "work", "now", null, [])]) { Readings = [(checks, [])], Logs = logs, FailedLogs = unread ?? new Dictionary<long, Exception>(), LogReading = reading };
        var git = Substitute.For<Core.Git.IGitClient>();
        git.ResolveCommitAsync(Arg.Any<string>(), "HEAD", Arg.Any<CancellationToken>()).Returns(Commit);

        var legs = new CiLegsService(_harness.ContextLoader, source, _harness.GitClient, _harness.FileSystem);

        return new CiFailuresService(
            _harness.ContextLoader,
            git,
            legs,
            new CiChecksService(_harness.ContextLoader, source, legs, _harness.Output, new JumpingClock()),
            new ActionValuesReader(_harness.FileSystem, _harness.Output),
            _harness.FileSystem);
    }
}
