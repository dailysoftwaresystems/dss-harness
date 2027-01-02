using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.SetUps;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// The ledger is what a gate is read from, so its columns, its arithmetic and its marks are pinned
/// here. The rule that outranks the rest: a timing mark never changes a verdict, because a host
/// that slept makes a duration meaningless and says nothing about whether the code passed.
/// </summary>
public sealed class LedgerReportTests
{
    /// <summary>
    /// A leg whose host's DssHarness failed at two starts before one answered says so on its line by the count's word, in the
    /// words the failure that ends a leg says it in (<see cref="DssHarness.Core.Runs.HostRestarts.Retried"/>): retried twice,
    /// then what each start said. Red where the line says the count in digits, or words it apart from the failure.
    /// </summary>
    [Fact]
    public void ALegRetriedTwice_SaysItOnItsLineByTheCountsWord()
        => Assert.Equal(
            "passed; retried twice: the host's DssHarness exited 70; the host's DssHarness exited 71",
            LedgerReport.Marked("passed", null, [], [], null, [], null, null, retried: ["the host's DssHarness exited 70", "the host's DssHarness exited 71"]));

    /// <summary>
    /// A command stopped before any leg had a line answers with a ledger holding none - and one it
    /// was interrupted in says so, from the code it ends with, so a script never reads it as red.
    /// </summary>
    [Fact]
    public void AStoppedLedger_SaysWhetherItWasInterrupted()
    {
        using var interrupted = System.Text.Json.JsonDocument.Parse(LedgerReport.Stopped(HarnessExit.Cancelled, "Interrupted before completion."));
        using var refused = System.Text.Json.JsonDocument.Parse(LedgerReport.Stopped(HarnessExit.Refused, "refused"));

        Assert.True(interrupted.RootElement.GetProperty("cancelled").GetBoolean());
        Assert.False(interrupted.RootElement.GetProperty("passed").GetBoolean());
        Assert.False(refused.RootElement.GetProperty("cancelled").GetBoolean());
        Assert.Empty(refused.RootElement.GetProperty("legs").EnumerateArray());
    }

    /// <summary>
    /// A run that left a leg with no line did not pass, whatever the legs with one came to: its document says no verdict, but for
    /// a failure one of them reached; and one that left none says its own. Red where a run some leg of which was never judged says passed.
    /// </summary>
    /// <param name="reached">What the one leg with a line came to; <see langword="null"/> where none has one.</param>
    /// <param name="left">Whether another leg was left with none.</param>
    /// <param name="said">The verdict the document says; <see langword="null"/> where it says none.</param>
    [Theory]
    [InlineData(null, true, null)]
    [InlineData(LegVerdict.Passed, true, null)]
    [InlineData(LegVerdict.Failed, true, "failed")]
    [InlineData(LegVerdict.Passed, false, "passed")]
    public void ARunThatLeftALeg_HasNoVerdict_ButAFailure(LegVerdict? reached, bool left, string? said)
    {
        var report = LedgerReport.From(reached is { } verdict ? [new LegEntry { Leg = "one", Verdict = verdict, Detail = "so" }] : [], durationWarningFactor: 0);
        using var document = JsonDocument.Parse(report.ToJson(cancelled: left, unfinished: left ? ["two"] : []));

        Assert.Equal(said, document.RootElement.TryGetProperty("verdict", out var told) ? told.GetString() : null);
    }

    /// <summary>
    /// A run is a lock to wait on only where every leg that did not pass met a lock another run holds: one where a leg
    /// failed beside a leg refused-locked exits 13 all the same - refused-locked ranks above a failure - and would fail
    /// again once the lock was let go, so it is no lock to wait on; nor is one with a leg unreached, or still running.
    /// </summary>
    [Theory]
    [InlineData(LegVerdict.Passed, null, OutcomeCause.LockHeld)]
    [InlineData(LegVerdict.SkippedNotSelected, null, OutcomeCause.LockHeld)]
    [InlineData(LegVerdict.RefusedLocked, null, OutcomeCause.LockHeld)]
    [InlineData(LegVerdict.Failed, null, OutcomeCause.None)]
    [InlineData(LegVerdict.Violated, null, OutcomeCause.None)]
    [InlineData(LegVerdict.SkippedUnavailable, null, OutcomeCause.None)]
    [InlineData(LegVerdict.Passed, "c", OutcomeCause.None)]
    public void ARunIsALockToWaitOn_OnlyWhereEveryLegThatDidNotPassMetAHeldLock(LegVerdict other, string? unfinished, OutcomeCause cause)
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.RefusedLocked, TimeSpan.FromSeconds(1), "held by run r1"),
            Entry("b", other, TimeSpan.FromSeconds(1), string.Empty),
        ],
        durationWarningFactor: 0);
        IReadOnlyList<string> left = unfinished is null ? [] : [unfinished];

        Assert.Equal(HarnessExit.Refused, report.ExitCodeGiven(cancelled: false, left));
        Assert.Equal(cause, report.CauseGiven(cancelled: false, left));
    }

    /// <summary>
    /// A leg refused at a held lock beside one that passed but left a set-up up is no lock to wait on: waited out, the run
    /// would meet what that set-up still holds.
    /// </summary>
    [Fact]
    public void ARunThatLeftASetUpUp_IsNoLockToWaitOn_ThoughItsOtherLegMetAHeldLock()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.RefusedLocked, TimeSpan.FromSeconds(1), "held by run r1"),
            Entry("b", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with
            {
                SetUps = [new SetUpFact("e2e", SetUpFact.BroughtUp, SetUpFact.Failed, "'down.cmd' exited 1")],
            },
        ],
        durationWarningFactor: 0);

        Assert.Equal(HarnessExit.Refused, report.ExitCodeGiven(cancelled: false, []));
        Assert.Equal(OutcomeCause.None, report.CauseGiven(cancelled: false, []));
    }

    /// <summary>
    /// The document names where the run keeps its records, and a leg another host ran names that
    /// host's own; a run that kept none, and a leg this machine ran, name nothing.
    /// </summary>
    [Fact]
    public void TheDocument_NamesWhereTheRecordsAre()
    {
        var report = LedgerReport.From(
        [
            Entry("here", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("there", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { RunDirectory = "/home/pi/repo/.harness-config/runs/r2" },
        ],
        durationWarningFactor: 0);

        using var ran = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], runDirectory: "/repo/.harness-config/runs/r1"));
        using var stopped = JsonDocument.Parse(report.ToJson(HarnessExit.Refused, "refused", runDirectory: "/repo/.harness-config/runs/r1"));
        using var none = JsonDocument.Parse(LedgerReport.Stopped(HarnessExit.Refused, "refused"));

        Assert.Equal("/repo/.harness-config/runs/r1", ran.RootElement.GetProperty("runDirectory").GetString());
        Assert.Equal("/repo/.harness-config/runs/r1", stopped.RootElement.GetProperty("runDirectory").GetString());
        Assert.False(none.RootElement.TryGetProperty("runDirectory", out _));

        var legs = ran.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("runDirectory", out _));
        Assert.Equal("/home/pi/repo/.harness-config/runs/r2", legs[1].GetProperty("runDirectory").GetString());
    }

    /// <summary>
    /// The document tells every path and every line of the harness's own as its reader is told them - on a
    /// host answering another machine, with the host's home as <c>~</c> - what a timing pattern matched among
    /// them, as the text form's table does; and leaves a program's own lines, the last lines a phase printed, as
    /// the program printed them. A path a leg kept is relative already.
    /// </summary>
    [Fact]
    public void TheDocument_TellsTheHarnesssOwnWordsAsTheReaderIsTold_AndAProgramsAsItPrintedThem()
    {
        var home = HomeShorthand.For(["/home/alice"], PlatformNames.Linux);
        var report = LedgerReport.From(
        [
            Entry("arm", LegVerdict.Failed, TimeSpan.FromSeconds(1), "another run owns '/home/alice/repo/build/arm'") with
            {
                TimingNotes = ["the clock stepped during /home/alice/repo"],
                Timings = [new TimingMark("test", "/home/alice/repo/tests took 3.2 s", "/home/alice/3.2")],
                LogTail = ["/home/alice/repo/main.c:4: error"],
                KeptOutputs = ["out/report.txt"],
                Space = new BuildSpace("/home/alice/repo/build/arm", 1, Removed: true, new DiskSpace(1, 2, "/home/alice")),
                DeveloperEnvironment = new DeveloperEnvironmentFact("vs", "/home/alice/vs", "17.14", "14.44", "amd64"),
            },
            Entry("there", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { RunDirectory = "/home/alice/other/.harness-config/runs/r2" },
        ],
        durationWarningFactor: 0);

        using var ran = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], runDirectory: "/home/alice/repo/.harness-config/runs/r1", home.Shown));
        using var stopped = JsonDocument.Parse(LedgerReport.Stopped(HarnessExit.Refused, "'/home/alice/repo' is not inside a git repository.", home.Shown));

        Assert.Equal("~/repo/.harness-config/runs/r1", ran.RootElement.GetProperty("runDirectory").GetString());
        Assert.Equal("'~/repo' is not inside a git repository.", stopped.RootElement.GetProperty("summary").GetString());

        var legs = ran.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.Equal("another run owns '~/repo/build/arm'", legs[0].GetProperty("detail").GetString());
        Assert.Equal("the clock stepped during ~/repo", Assert.Single(legs[0].GetProperty("timingNotes").EnumerateArray()).GetString());
        var timing = Assert.Single(legs[0].GetProperty("timings").EnumerateArray());
        Assert.Equal("~/repo/tests took 3.2 s", timing.GetProperty("text").GetString());
        Assert.Equal("~/3.2", timing.GetProperty("value").GetString());
        Assert.Equal("~/repo/build/arm", legs[0].GetProperty("space").GetProperty("directory").GetString());
        Assert.Equal("~", legs[0].GetProperty("space").GetProperty("disk").GetProperty("filesystem").GetString());
        Assert.Equal("~/vs", legs[0].GetProperty("developerEnvironment").GetProperty("installationPath").GetString());
        Assert.Equal("/home/alice/repo/main.c:4: error", Assert.Single(legs[0].GetProperty("logTail").EnumerateArray()).GetString());
        Assert.Equal("out/report.txt", Assert.Single(legs[0].GetProperty("keptOutputs").EnumerateArray()).GetString());
        Assert.Equal("~/other/.harness-config/runs/r2", legs[1].GetProperty("runDirectory").GetString());

        // Asked for nothing to be told otherwise, the document writes each as it is.
        using var asWritten = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], runDirectory: "/home/alice/repo/.harness-config/runs/r1"));
        Assert.Equal("/home/alice/repo/.harness-config/runs/r1", asWritten.RootElement.GetProperty("runDirectory").GetString());
    }

    /// <summary>
    /// A leg's admission travels in the document as the reader is told it - the holders' and the record's paths from the
    /// home as <c>~</c>, why the memory could not be read - and a leg not admitted says only why, never "admitted" beside it.
    /// </summary>
    [Fact]
    public void ALegsAdmission_IsTheDocumentsAsTheReaderIsTold()
    {
        var home = HomeShorthand.For(["/home/alice"], PlatformNames.Linux);
        var report = LedgerReport.From(
        [
            Entry("refused", LegVerdict.NotAdmitted, TimeSpan.FromSeconds(1), "not admitted after 1h00m waiting for one of this machine's 1 heavy-leg slot(s)") with
            {
                Admission = new AdmissionFact(
                    false,
                    3600,
                    Holders: ["'/home/alice/repo' on local (leg 'x', build, pid 7, run r, since 2026-09-30 16:29:42Z)"],
                    Record: "/home/alice/.local/share/dssharness/admission-x.json",
                    Room: "this leg needs ~8 GiB, as its buildSpaceGiB, 8, declares; 40 GiB free on '/home/alice'"),
            },
            Entry("unread", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with
            {
                Admission = new AdmissionFact(true, 0, Unmeasured: "the gauge gave no reading", Record: "/home/alice/.local/share/dssharness/admission-x.json"),
            },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], runDirectory: "/home/alice/repo/.harness-config/runs/r1", home.Shown));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();
        var refused = legs[0].GetProperty("admission");

        Assert.False(refused.GetProperty("admitted").GetBoolean());
        Assert.Equal(
            "'~/repo' on local (leg 'x', build, pid 7, run r, since 2026-09-30 16:29:42Z)",
            Assert.Single(refused.GetProperty("holders").EnumerateArray()).GetString());
        Assert.Equal("~/.local/share/dssharness/admission-x.json", refused.GetProperty("record").GetString());
        Assert.Equal("this leg needs ~8 GiB, as its buildSpaceGiB, 8, declares; 40 GiB free on '~'", refused.GetProperty("room").GetString());
        Assert.Equal("the gauge gave no reading", legs[1].GetProperty("admission").GetProperty("unmeasured").GetString());

        var rows = report.Render();

        Assert.DoesNotContain("; admitted", Assert.Single(rows, row => row.StartsWith("refused", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains(
            "admitted at once without the memory in use, which could not be read: the gauge gave no reading",
            Assert.Single(rows, row => row.StartsWith("unread", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every leg's line names the compilers CMake configured its build with, beside whatever it
    /// said - a failure's reason included - and the document carries them as data; a leg that built
    /// nothing with CMake names none.
    /// </summary>
    [Fact]
    public void EveryLine_NamesTheCompilersItsBuildWasConfiguredWith()
    {
        IReadOnlyList<DssHarness.Core.Build.CompilerFact> msvc = [new("C", "MSVC", "19.51.36231"), new("CXX", "MSVC", "19.51.36231")];

        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Failed, TimeSpan.FromSeconds(1), "3 tests failed") with { Compilers = msvc },
            Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
        ],
        durationWarningFactor: 0);

        var rows = report.Render();

        Assert.EndsWith("3 tests failed; compiler: MSVC 19.51.36231 (C, CXX)", rows[1], StringComparison.Ordinal);
        Assert.DoesNotContain("compiler", rows[2], StringComparison.Ordinal);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.Equal(
            ["C MSVC 19.51.36231", "CXX MSVC 19.51.36231"],
            legs[0].GetProperty("compilers").EnumerateArray().Select(compiler =>
                $"{compiler.GetProperty("language").GetString()} {compiler.GetProperty("id").GetString()} {compiler.GetProperty("version").GetString()}"));
        Assert.False(legs[1].TryGetProperty("compilers", out _));
    }

    /// <summary>
    /// Every leg's line names the developer environment its processes started in, after the compilers
    /// and whatever the leg said, and the document carries it as data; a leg that needed none names none.
    /// </summary>
    [Fact]
    public void EveryLine_NamesTheDeveloperEnvironmentItStartedIn()
    {
        var visualStudio = new DssHarness.Core.Hosts.DeveloperEnvironmentFact("vs", @"C:\VS", "18.0.1", "14.50.35717", "amd64");

        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Failed, TimeSpan.FromSeconds(1), "3 tests failed") with
            {
                Compilers = [new("C", "MSVC", "19.51.36231")],
                DeveloperEnvironment = visualStudio,
            },
            Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
        ],
        durationWarningFactor: 0);

        var rows = report.Render();

        Assert.EndsWith(
            "3 tests failed; compiler: MSVC 19.51.36231 (C); developer environment: vs (Visual Studio 18.0.1, MSVC 14.50.35717, amd64)",
            rows[1],
            StringComparison.Ordinal);
        Assert.DoesNotContain("developer environment", rows[2], StringComparison.Ordinal);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();
        var environment = legs[0].GetProperty("developerEnvironment");

        Assert.Equal(
            ["vs", @"C:\VS", "18.0.1", "14.50.35717", "amd64"],
            new[] { "name", "installationPath", "installationVersion", "toolsVersion", "architecture" }.Select(name => environment.GetProperty(name).GetString()));
        Assert.False(legs[1].TryGetProperty("developerEnvironment", out _));
    }

    /// <summary>
    /// The document names its run where the command keeps runs, whatever ended it - a refused run that had no
    /// directory included, whose id is all there is to cite it by - and names none where the command keeps none.
    /// </summary>
    [Fact]
    public void TheDocument_NamesItsRun_WhereTheCommandKeepsRuns()
    {
        const string run = "20260101-000000-0a1b2c3d";
        var report = LedgerReport.From([Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty)], durationWarningFactor: 0);

        using var ran = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], runDirectory: Path.Combine("runs", run), run: RunId.Parse(run)));
        using var refused = JsonDocument.Parse(LedgerReport.Stopped(HarnessExit.Refused, "no selected leg can run", run: RunId.Parse(run)));
        using var keepsNone = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));

        Assert.Equal(run, ran.RootElement.GetProperty("runId").GetString());
        Assert.Equal(run, refused.RootElement.GetProperty("runId").GetString());
        Assert.False(refused.RootElement.TryGetProperty("runDirectory", out _));
        Assert.False(keepsNone.RootElement.TryGetProperty("runId", out _));
    }

    /// <summary>The line said the moment a leg reaches its verdict names the developer environment too.</summary>
    [Fact]
    public void TheVerdictsOwnLine_NamesTheDeveloperEnvironment()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "build");

        ledger.Record(Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with
        {
            DeveloperEnvironment = new("vs", @"C:\VS", "18.0.1", "14.50.35717", "amd64"),
        });

        Assert.Contains(
            "build: win: passed (developer environment: vs (Visual Studio 18.0.1, MSVC 14.50.35717, amd64))",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>The line said the moment a leg reaches its verdict names them too.</summary>
    [Fact]
    public void TheVerdictsOwnLine_NamesTheCompilers()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "build");

        ledger.Record(Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { Compilers = [new("C", "GNU", "13.2.0")] });

        Assert.Contains("build: win: passed (compiler: GNU 13.2.0 (C))", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step a leg's operating system does not run is named on that leg's line, in the order the
    /// file declares it, so it is left out on purpose rather than simply absent; a leg that ran
    /// every step names none.
    /// </summary>
    [Fact]
    public void TheDocument_NamesTheStepsALegsSystemLeftOut()
    {
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { SkippedSteps = ["msvc", "sign"] },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("skippedSteps", out _));
        Assert.Equal(["msvc", "sign"], legs[1].GetProperty("skippedSteps").EnumerateArray().Select(step => step.GetString()));
    }

    /// <summary>
    /// A leg's line names the manual steps it ran and the steps the run did not select, each in the order
    /// declared: a plain run lists the manual steps it left out, so it is never read as having run them,
    /// and a line that ran one says so. A leg whose run left nothing out and ran nothing manual names none.
    /// </summary>
    [Fact]
    public void TheDocument_NamesTheManualStepsRun_AndTheStepsLeftOut()
    {
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { UnselectedSteps = ["bench"] },
            Entry("mac", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { RanSteps = ["prepare", "bench"], ManualSteps = ["bench"], UnselectedSteps = ["build"] },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("ranSteps", out _));
        Assert.False(legs[0].TryGetProperty("manualSteps", out _));
        Assert.False(legs[0].TryGetProperty("unselectedSteps", out _));

        Assert.False(legs[1].TryGetProperty("manualSteps", out _));
        Assert.Equal(["bench"], legs[1].GetProperty("unselectedSteps").EnumerateArray().Select(step => step.GetString()));

        Assert.Equal(["prepare", "bench"], legs[2].GetProperty("ranSteps").EnumerateArray().Select(step => step.GetString()));
        Assert.Equal(["bench"], legs[2].GetProperty("manualSteps").EnumerateArray().Select(step => step.GetString()));
        Assert.Equal(["build"], legs[2].GetProperty("unselectedSteps").EnumerateArray().Select(step => step.GetString()));
    }

    /// <summary>
    /// A leg's line keeps every item its detail stands for, whole, as the leg's named in the document - where a detail
    /// names as many as fit and says the rest are there - and a leg whose detail names no list has none.
    /// </summary>
    [Fact]
    public void TheDocument_KeepsEveryItemALegsDetailStandsFor()
    {
        var named = Enumerable.Range(0, 300).Select(index => $"in/{index:000}.txt").ToList();
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("lin", LegVerdict.InputsMoved, TimeSpan.FromSeconds(1), "300 inputs changed") with { Named = named },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("named", out _));
        Assert.Equal(named, legs[1].GetProperty("named").EnumerateArray().Select(item => item.GetString()));
    }

    /// <summary>
    /// A leg's line names each file its steps kept, as sync --pull takes it; a leg that kept nothing names none.
    /// </summary>
    [Fact]
    public void TheDocument_NamesWhatEachLegKept()
    {
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty) with { KeptOutputs = ["a/artifacts/r/lin/pack/payload.txt"] },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("keptOutputs", out _));
        Assert.Equal(["a/artifacts/r/lin/pack/payload.txt"], legs[1].GetProperty("keptOutputs").EnumerateArray().Select(path => path.GetString()));
    }

    /// <summary>
    /// What a leg's test invocation kept as failure evidence is its own line below the table - the directory, how
    /// many files were kept and their size, and how many were refused over the cap, could not be read, were left as
    /// links, named nothing or were left uncopied by a stop, how many directories a walk could not read, and how many
    /// files left a part-copy that could not be removed - and the same facts as data, each file and directory named.
    /// </summary>
    [Fact]
    public void TheReport_NamesWhatALegKeptOnFailure_TextAndData()
    {
        var kept = new DssHarness.Core.Testing.KeptOnFailure(
            "/home/dev/repo/.harness-config/runs/r/lin/kept-on-failure",
            Bytes: 5 * 1024 * 1024,
            Kept: ["corpus-out/report-N2-r0.json", "corpus-out/stdout.txt"],
            RefusedOverCap: ["corpus-out/huge.bin"],
            Unreadable: ["corpus-out/held.dat"],
            NamedNothing: ["absent"])
        {
            Links = ["lib/libfoo.so", "lib/far.bin"],
            UnreadableDirectories = ["corpus-out/locked"],
            Unnamed = [new("corpus-out/   ", "it holds a name of white space alone")],
            LeftAtStop = ["corpus-out/zz.json"],
            PartCopiesLeft = ["corpus-out/huge.bin"],
        };
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("lin", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty) with { KeptOnFailure = kept },
        ],
        durationWarningFactor: 0);

        // The text line: the counts a reader needs before opening anything, beside the verdict they belong to.
        var table = string.Join(Environment.NewLine, report.Render());

        Assert.Contains(
            "lin: kept 2 file(s) (5 MiB) as failure evidence in '/home/dev/repo/.harness-config/runs/r/lin/kept-on-failure', "
            + "1 file(s) refused over the cap, 1 file(s) could not be read, 1 directory(ies) could not be read, "
            + "1 path(s) no pattern reads (it holds a name of white space alone), 2 link(s) left as links, "
            + "1 path(s) named nothing, 1 file(s) left uncopied by the stop, 1 file(s) left a part-copy that could not be removed",
            table,
            StringComparison.Ordinal);

        // A leg that kept nothing has no line, and a leg that passed no field.
        Assert.DoesNotContain("win: kept", table, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], shown: text => "~" + text));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("keptOnFailure", out _));

        var evidence = legs[1].GetProperty("keptOnFailure");

        Assert.Equal(
            ("~/home/dev/repo/.harness-config/runs/r/lin/kept-on-failure", 2, 5242880),
            (evidence.GetProperty("directory").GetString(), evidence.GetProperty("files").GetInt32(), evidence.GetProperty("bytes").GetInt64()));
        Assert.Equal(["corpus-out/report-N2-r0.json", "corpus-out/stdout.txt"], evidence.GetProperty("kept").EnumerateArray().Select(file => file.GetString()));
        Assert.Equal(["corpus-out/huge.bin"], evidence.GetProperty("refusedOverCap").EnumerateArray().Select(file => file.GetString()));
        Assert.Equal(["corpus-out/held.dat"], evidence.GetProperty("unreadable").EnumerateArray().Select(file => file.GetString()));
        Assert.Equal(["corpus-out/locked"], evidence.GetProperty("unreadableDirectories").EnumerateArray().Select(directory => directory.GetString()));
        Assert.Equal(
            [("corpus-out/   ", "it holds a name of white space alone")],
            evidence.GetProperty("unnamed").EnumerateArray().Select(name => (name.GetProperty("path").GetString(), name.GetProperty("cause").GetString())));
        Assert.Equal(["absent"], evidence.GetProperty("namedNothing").EnumerateArray().Select(path => path.GetString()));
        Assert.Equal(["lib/libfoo.so", "lib/far.bin"], evidence.GetProperty("links").EnumerateArray().Select(file => file.GetString()));
        Assert.Equal(["corpus-out/zz.json"], evidence.GetProperty("leftAtStop").EnumerateArray().Select(file => file.GetString()));
        Assert.Equal(["corpus-out/huge.bin"], evidence.GetProperty("partCopiesLeft").EnumerateArray().Select(file => file.GetString()));
    }

    /// <summary>
    /// The document carries each control of a leg's sweep that did not pass - its runner, verdict, detail and red cases,
    /// where its records are as the reader is told them, and what ctest registered for its red cases: how they were
    /// matched, or why ctest could not say, and what of each test it names a sweep does not apply; a leg no control
    /// stopped carries none.
    /// </summary>
    [Fact]
    public void TheDocument_CarriesEachControlThatDidNotPass_WithWhatCtestRegistered()
    {
        var registered = new CtestTestLine(
            "lex.CacheTest.ReadsWarm",
            ["CacheTest.ReadsWarm"],
            [new NotApplied("FIXTURES_REQUIRED", ["warm_cache"], ["lex.cache_warm"]), new NotApplied("ENVIRONMENT", ["LEX_CACHE_DIR"])]);
        var stopped = new ControlEntry(
            "lex_tests",
            "failed",
            "the unmutated lex_tests has 1 red: CacheTest.ReadsWarm",
            ["CacheTest.ReadsWarm"],
            "/home/dev/repo/.harness-config/runs/r/lin/controls/lex_tests",
            new CtestControl(Matched: "by-name", Unread: null, Tests: [registered]));
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            Entry("lin", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty) with { Controls = [stopped] },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], shown: text => "~" + text));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        Assert.False(legs[0].TryGetProperty("controls", out _));

        var control = legs[1].GetProperty("controls")[0];

        Assert.Equal(
            ("lex_tests", "failed", "~the unmutated lex_tests has 1 red: CacheTest.ReadsWarm", "CacheTest.ReadsWarm", "~/home/dev/repo/.harness-config/runs/r/lin/controls/lex_tests"),
            (control.GetProperty("runner").GetString(), control.GetProperty("verdict").GetString(), control.GetProperty("detail").GetString(),
                control.GetProperty("reds")[0].GetString(), control.GetProperty("records").GetString()));

        var ctest = control.GetProperty("ctest");

        Assert.Equal("by-name", ctest.GetProperty("matched").GetString());
        Assert.False(ctest.TryGetProperty("unread", out _));

        var test = ctest.GetProperty("tests")[0];

        Assert.Equal(("lex.CacheTest.ReadsWarm", "CacheTest.ReadsWarm"), (test.GetProperty("test").GetString(), test.GetProperty("cases")[0].GetString()));

        var notApplied = test.GetProperty("notApplied").EnumerateArray().ToList();
        string? SetUpBy(JsonElement element)
            => element.TryGetProperty("setUpBy", out var setUp) && setUp.GetArrayLength() > 0 ? setUp[0].GetString() : null;

        var expected = new List<(string? Name, string? Value, string? SetUpBy)>
        {
            ("FIXTURES_REQUIRED", "warm_cache", "lex.cache_warm"),
            ("ENVIRONMENT", "LEX_CACHE_DIR", null),
        };

        Assert.Equal(
            expected,
            notApplied.Select(each => (each.GetProperty("name").GetString(), each.GetProperty("value")[0].GetString(), SetUpBy(each))));
    }

    /// <summary>
    /// The document says why ctest could not say what it registered for a control's red cases, in the ctest
    /// object's own member: a control ctest answered nothing for carries the reason beside no match, so the
    /// reader is told which of the two it holds.
    /// </summary>
    [Fact]
    public void TheDocument_SaysWhyCtestCouldNotSay_AControlAsked()
    {
        var stopped = new ControlEntry(
            "lex_tests",
            "failed",
            "the unmutated lex_tests has 1 red: CacheTest.ReadsWarm",
            ["CacheTest.ReadsWarm"],
            "/home/dev/repo/.harness-config/runs/r/lin/controls/lex_tests",
            new CtestControl(Matched: null, Unread: "ctest did not answer within 120s", Tests: []));
        var report = LedgerReport.From(
        [
            Entry("lin", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty) with { Controls = [stopped] },
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var ctest = document.RootElement.GetProperty("legs")[0].GetProperty("controls")[0].GetProperty("ctest");

        Assert.Equal("ctest did not answer within 120s", ctest.GetProperty("unread").GetString());
        Assert.False(ctest.TryGetProperty("matched", out _));
        Assert.Empty(ctest.GetProperty("tests").EnumerateArray());
    }

    [Fact]
    public void TheTable_HasTheFourColumnsInOrder()
    {
        var report = LedgerReport.From(
        [
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests"),
            Entry("wsl-clang-asan", LegVerdict.Failed, TimeSpan.FromSeconds(362), "3 of 412 tests failed"),
            Entry("vps-arm64-gcc-rel", LegVerdict.SkippedUnavailable, TimeSpan.Zero, "ssh vps: ssh could not connect"),
        ],
        durationWarningFactor: 0);

        var rows = report.Render();

        Assert.Equal(["LEG", "VERDICT", "DURATION", "DETAIL"], LedgerReport.Headings);
        Assert.StartsWith("LEG", rows[0], StringComparison.Ordinal);
        Assert.Contains("VERDICT", rows[0], StringComparison.Ordinal);
        Assert.Contains("DURATION", rows[0], StringComparison.Ordinal);
        Assert.EndsWith("DETAIL", rows[0], StringComparison.Ordinal);

        Assert.Contains("win-msvc-release", rows[1], StringComparison.Ordinal);
        Assert.Contains("passed", rows[1], StringComparison.Ordinal);
        Assert.Contains("2m14s", rows[1], StringComparison.Ordinal);
        Assert.EndsWith("412 tests", rows[1], StringComparison.Ordinal);

        // A leg that never ran has no duration, and the column is left blank rather than showing 0s.
        Assert.Contains("skipped-unavailable", rows[3], StringComparison.Ordinal);
        Assert.DoesNotContain("0s", rows[3], StringComparison.Ordinal);

        // Every row lines up: the verdict starts at the same column on each.
        var verdictColumn = rows[0].IndexOf("VERDICT", StringComparison.Ordinal);
        Assert.Equal(verdictColumn, rows[1].IndexOf("passed", StringComparison.Ordinal));
        Assert.Equal(verdictColumn, rows[2].IndexOf("failed", StringComparison.Ordinal));
        Assert.Equal(verdictColumn, rows[3].IndexOf("skipped-unavailable", StringComparison.Ordinal));
    }

    /// <summary>
    /// A ledger no leg has a row in renders nothing: the heading alone, above the line saying why the
    /// command stopped, read as a table whose rows had gone missing.
    /// </summary>
    [Fact]
    public void ALedgerWithNoRows_RendersNoTable()
        => Assert.Empty(LedgerReport.From([], durationWarningFactor: 0).Render());

    [Theory]
    [InlineData(134, "2m14s")]
    [InlineData(362, "6m02s")]
    [InlineData(760, "12m40s")]
    [InlineData(42, "42s")]
    [InlineData(3840, "1h04m")]
    [InlineData(0, "")]
    public void Durations_AreWrittenAsTheTableWritesThem(int seconds, string expected)
        => Assert.Equal(expected, LedgerReport.FormatDuration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void APhaseSlowerThanItsSiblings_IsMarkedSuspect_WithoutChangingItsVerdict()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(60), "412 tests", Phase("build", 60)),
            Entry("b", LegVerdict.Passed, TimeSpan.FromSeconds(62), "412 tests", Phase("build", 62)),
            Entry("slow", LegVerdict.Passed, TimeSpan.FromSeconds(400), "412 tests", Phase("build", 400)),
        ],
        durationWarningFactor: 3.0);

        var slow = report.Lines.Single(line => line.Leg == "slow");

        Assert.True(slow.TimingsSuspect);

        // The note travels beside the detail, not inside it, so a ledger reported onward composes
        // the mark once rather than once per machine it passed through.
        Assert.Contains(slow.TimingNotes, note => note.Contains("build took", StringComparison.Ordinal));
        Assert.Equal("412 tests", slow.Detail);

        // And the reader still sees both, in the one column they look at.
        var row = Assert.Single(report.Render(), line => line.StartsWith("slow", StringComparison.Ordinal));

        Assert.Contains("build took", row, StringComparison.Ordinal);
        Assert.Contains("412 tests", row, StringComparison.Ordinal);

        // The mark is about the clock, not about the code.
        Assert.Equal(LegVerdict.Passed, slow.Verdict);
        Assert.True(report.Passed);
        Assert.Equal(HarnessExit.Success, report.ExitCode);

        Assert.False(report.Lines.Single(line => line.Leg == "a").TimingsSuspect);
    }

    [Fact]
    public void AnEmulatedLeg_IsNeverComparedWithANativeOne()
    {
        // Emulation is slower by a factor nobody chose, so comparing the two marks every emulated
        // leg suspect forever and the mark stops meaning anything.
        var report = LedgerReport.From(
        [
            Entry("native", LegVerdict.Passed, TimeSpan.FromSeconds(60), string.Empty, Phase("test", 60)),
            Entry("emulated", LegVerdict.Passed, TimeSpan.FromSeconds(900), string.Empty, Phase("test", 900)) with { Emulated = true },
        ],
        durationWarningFactor: 3.0);

        Assert.All(report.Lines, line => Assert.False(line.TimingsSuspect));
    }

    [Fact]
    public void AFactorOfZero_MarksNothing()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty, Phase("build", 1)),
            Entry("slow", LegVerdict.Passed, TimeSpan.FromSeconds(500), string.Empty, Phase("build", 500)),
        ],
        durationWarningFactor: 0);

        Assert.All(report.Lines, line => Assert.False(line.TimingsSuspect));
    }

    [Fact]
    public void APhaseThatSpannedAClockStep_SaysSo()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(60), "412 tests", new PhaseRecord("test", TimeSpan.FromSeconds(60), ClockStepped: true)),
        ],
        durationWarningFactor: 3.0);

        var line = report.Lines.Single();

        Assert.True(line.TimingsSuspect);
        Assert.Contains("the clock stepped during test", line.TimingNotes, StringComparer.Ordinal);
        Assert.Equal("412 tests", line.Detail);
        Assert.Equal(LegVerdict.Passed, line.Verdict);

        Assert.Contains(
            report.Render(),
            row => row.Contains("the clock stepped during test", StringComparison.Ordinal));
    }

    /// <summary>
    /// A ledger is reported onward: every remote leg runs this same code on its own host, answers
    /// with --json, and the asking machine builds its own ledger from those lines. Measured on a
    /// consumer's two-leg run, the whole explanation arrived twice, concatenated, in the one column
    /// a reader actually looks at.
    /// </summary>
    [Fact]
    public void ALedgerReportedOnward_ComposesTheMarkOnce_NotOncePerMachine()
    {
        var first = LedgerReport.From(
            [Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(60), "412 tests", new PhaseRecord("test", TimeSpan.FromSeconds(60), ClockStepped: true))],
            durationWarningFactor: 3.0);

        var arrived = first.Lines.Single();

        // Exactly what a host's --json hands back, and what the asking machine makes of it.
        var again = LedgerReport.From(
            [
                new LegEntry
                {
                    Leg = arrived.Leg,
                    Verdict = arrived.Verdict,
                    Detail = arrived.Detail,
                    Duration = arrived.Duration,
                    CommandTime = arrived.CommandTime,
                    TestCount = arrived.TestCount,
                    TimingNotes = arrived.TimingNotes,
                },
            ],
            durationWarningFactor: 3.0);

        var row = Assert.Single(again.Render(), line => line.StartsWith("a ", StringComparison.Ordinal));
        var mark = "timings suspect:";

        Assert.Equal(row.IndexOf(mark, StringComparison.Ordinal), row.LastIndexOf(mark, StringComparison.Ordinal));
    }

    [Fact]
    public void CommandTimeAndHarnessOverhead_AreReportedApart()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(100), string.Empty) with { CommandTime = TimeSpan.FromSeconds(70) },
        ],
        durationWarningFactor: 0);

        var line = report.Lines.Single();

        // A leg that looks slow because of sync, fingerprints and sampling is a different problem
        // from one whose build is slow.
        Assert.Equal(TimeSpan.FromSeconds(70), line.CommandTime);
        Assert.Equal(TimeSpan.FromSeconds(30), line.Overhead);
    }

    [Fact]
    public void TheRunsVerdict_IsTheMostFundamentalOneAnyLegReached()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Failed, TimeSpan.FromSeconds(1), "3 of 412 tests failed"),
            Entry("b", LegVerdict.InputsMoved, TimeSpan.FromSeconds(1), "2 inputs changed"),
            Entry("c", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
        ],
        durationWarningFactor: 0);

        Assert.Equal(LegVerdict.InputsMoved, report.Verdict);
        Assert.Equal(LegExit.InputsMoved, report.ExitCode);
        Assert.False(report.Passed);
    }

    [Fact]
    public void TheJsonLedger_CarriesTheSameFacts()
    {
        var report = LedgerReport.From(
        [
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests") with { TestCount = 412 },
            Entry("lin-gcc-release", LegVerdict.InputsMoved, TimeSpan.FromSeconds(231), "2 inputs changed"),
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var root = document.RootElement;

        Assert.Equal("inputs-moved", root.GetProperty("verdict").GetString());
        Assert.Equal(LegExit.InputsMoved, root.GetProperty("exitCode").GetInt32());
        Assert.False(root.GetProperty("passed").GetBoolean());

        var legs = root.GetProperty("legs").EnumerateArray().ToList();
        Assert.Equal(2, legs.Count);
        Assert.Equal("win-msvc-release", legs[0].GetProperty("leg").GetString());
        Assert.Equal("passed", legs[0].GetProperty("verdict").GetString());
        Assert.Equal(412, legs[0].GetProperty("testCount").GetInt32());
        Assert.Equal(134d, legs[0].GetProperty("durationSeconds").GetDouble());
        Assert.True(legs[1].GetProperty("failure").GetBoolean());
    }

    [Fact]
    public void ALegRecordedTwice_IsADefect()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        ledger.Record(Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty));

        // One leg, one verdict. A second line for the same leg would make the table say two things.
        Assert.Throws<InvalidOperationException>(() => ledger.Record(Entry("a", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty)));
    }

    [Fact]
    public void TheLedgerReportsOneLinePerTransition()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        ledger.Transition("win-msvc-release", "building");
        ledger.Record(Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(1), "412 tests"));

        var lines = factory.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.StartsWith("test: win-msvc-release: ", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// The line says how the run ended in every case where the code does not, so a FAIL line can
    /// never be the three characters after it and nothing else. Asserted over every shape a run
    /// can end in rather than over one, because a message composed per branch is exactly how one
    /// branch came to compose none.
    /// </summary>
    [Theory]
    [InlineData(LegVerdict.Failed, false, "", "failed: 1 of 2 leg(s); 1 passed")]
    [InlineData(LegVerdict.InputsMoved, false, "", "inputs-moved: 1 of 2 leg(s); 1 passed")]
    [InlineData(LegVerdict.Poisoned, false, "", "poisoned: 1 of 2 leg(s); 1 passed")]
    [InlineData(LegVerdict.SkippedToolMissing, false, "", "1 of 2 leg(s) passed; 1 did no work: b")]
    [InlineData(LegVerdict.SkippedUnavailable, false, "", "1 of 2 leg(s) passed; 1 did no work: b")]
    [InlineData(LegVerdict.Passed, false, "c", "2 of 2 leg(s) passed; 1 did no work: c")]
    [InlineData(LegVerdict.Stopped, false, "", "1 of 2 leg(s) passed; 1 stopped before finishing: b")]
    [InlineData(LegVerdict.Stopped, false, "c", "1 of 2 leg(s) passed; 1 did no work: c; 1 stopped before finishing: b")]
    [InlineData(LegVerdict.Passed, true, "", "interrupted after 2 leg(s)")]
    [InlineData(LegVerdict.Passed, false, "", "2 leg(s) passed")]
    public void Summarize_SaysHowTheRunEnded_WhateverItsShape(
        LegVerdict second,
        bool cancelled,
        string unfinished,
        string expected)
    {
        var report = LedgerReport.From(
            [
                Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
                Entry("b", second, TimeSpan.FromSeconds(1), string.Empty),
            ],
            durationWarningFactor: 0);

        IReadOnlyList<string> left = unfinished.Length == 0 ? [] : [unfinished];

        Assert.Equal(expected, report.Summarize(cancelled, left));

        // And a run that did not succeed always has something to say for itself.
        if (report.ExitCodeGiven(cancelled, left) != HarnessExit.Success)
        {
            Assert.NotEqual(string.Empty, report.Summarize(cancelled, left));
        }
    }

    /// <summary>
    /// The line a consumer's eight-leg gate ended on said "poisoned: 8 leg(s) reported" - read as eight
    /// poisoned legs, when two were, three had failed and three had passed. The run's verdict comes
    /// with the count that reached it, and the rest follow, worst first.
    /// </summary>
    [Fact]
    public void Summarize_CountsTheWorstVerdictsOwnLegs_AndNamesTheRest()
    {
        var report = LedgerReport.From(
            [
                Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
                Entry("b", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty),
                Entry("c", LegVerdict.Poisoned, TimeSpan.FromSeconds(1), string.Empty),
                Entry("d", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
                Entry("e", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty),
                Entry("f", LegVerdict.Poisoned, TimeSpan.FromSeconds(1), string.Empty),
                Entry("g", LegVerdict.Failed, TimeSpan.FromSeconds(1), string.Empty),
                Entry("h", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
            ],
            durationWarningFactor: 0);

        Assert.Equal("poisoned: 2 of 8 leg(s); 3 failed, 3 passed", report.Summarize(cancelled: false, []));
    }

    private static LegEntry Entry(string leg, LegVerdict verdict, TimeSpan duration, string detail, params PhaseRecord[] phases) => new()
    {
        Leg = leg,
        Verdict = verdict,
        Duration = duration,
        Detail = detail,
        Phases = phases,
    };

    private static PhaseRecord Phase(string name, int seconds) => new(name, TimeSpan.FromSeconds(seconds), ClockStepped: false);

    /// <summary>An arm's line: the verdict it reached on its leg, and why.</summary>
    private static ArmEntry Arm(string arm, LegVerdict verdict, string detail) => new() { Arm = arm, Verdict = verdict, Detail = detail };

    /// <summary>
    /// A leg that brought a set-up up and did not bring it down leaves the run incomplete whatever its verdict - what it
    /// started may still run - and the run's last line names the leg, the set-up and how to bring it down; the leg's line
    /// says what it did with each set-up, and the document carries it. A set-up another leg went on using, or one brought
    /// down, leaves nothing to finish.
    /// </summary>
    [Fact]
    public void ALegThatLeftASetUpRunning_LeavesTheRunIncomplete_NamingHowToBringItDown()
    {
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Passed, TimeSpan.FromSeconds(1), "4 tests") with
            {
                SetUps = [new SetUpFact("e2e", SetUpFact.BroughtUp, SetUpFact.Failed, "'down.cmd' exited 1", new Dictionary<string, string> { ["region"] = "eu west", ["profile"] = "ci" })],
            },
            Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), "4 tests") with
            {
                SetUps = [new SetUpFact("db", SetUpFact.Joined, SetUpFact.LeftUp), new SetUpFact("cache", SetUpFact.BroughtUp, SetUpFact.BroughtDown)],
            },
        ],
        durationWarningFactor: 0);

        Assert.True(report.Passed, "nothing failed, so this is not a red run");
        Assert.False(report.Complete);
        Assert.Empty(report.WithoutVerdict);
        Assert.Equal(HarnessExit.Incomplete, report.ExitCode);
        Assert.Equal(
            "2 of 2 leg(s) passed; win did not bring set-up 'e2e' down; 'dssharness down e2e --input profile=ci --input \"region=eu west\"', "
                + "run in the tree the leg worked in, brings it down",
            report.Summarize(cancelled: false, []));

        var rows = report.Render();

        Assert.EndsWith("4 tests; set-up 'e2e' (profile=ci, region=eu west) brought up, not brought down: 'down.cmd' exited 1", rows[1], StringComparison.Ordinal);
        Assert.EndsWith("4 tests; set-up 'db' joined, left for other legs; set-up 'cache' brought up, brought down", rows[2], StringComparison.Ordinal);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();
        var left = Assert.Single(legs[0].GetProperty("setUps").EnumerateArray());

        Assert.False(document.RootElement.GetProperty("complete").GetBoolean());
        Assert.Equal(
            ["e2e", "brought-up", "failed", "'down.cmd' exited 1"],
            new[] { "name", "up", "down", "detail" }.Select(name => left.GetProperty(name).GetString()));
        Assert.Equal(["db", "cache"], legs[1].GetProperty("setUps").EnumerateArray().Select(setUp => setUp.GetProperty("name").GetString()));

        var leftRunning = Assert.Single(document.RootElement.GetProperty("setUpsLeftRunning").EnumerateArray());

        Assert.Equal(
            ["win", "e2e", "'down.cmd' exited 1", "'dssharness down e2e --input profile=ci --input \"region=eu west\"', run in the tree the leg worked in, brings it down"],
            new[] { "leg", "setUp", "detail", "remedy" }.Select(name => leftRunning.GetProperty(name).GetString()));
        Assert.Equal("eu west", leftRunning.GetProperty("inputs").GetProperty("region").GetString());

        using var finished = JsonDocument.Parse(LedgerReport.From([Entry("lin", LegVerdict.Passed, TimeSpan.FromSeconds(1), "4 tests") with
        {
            SetUps = [new SetUpFact("cache", SetUpFact.BroughtUp, SetUpFact.BroughtDown)],
        }], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []));

        Assert.False(finished.RootElement.TryGetProperty("setUpsLeftRunning", out _), "a run that left no set-up running names none");
    }

    /// <summary>
    /// A line that carries the code its verdict was reached in (<see cref="LegEntry.ExitCode"/>) ends the run in it where its
    /// verdict ranks first - of the lines of that verdict, the highest code, by the one rule of a removal that leaves copies
    /// (<see cref="Verdicts.OfARemoval"/>) - never in the verdict's own code read back: a failed line carrying 13 alone ends
    /// it 13, its cause no wait; beside a failed line carrying none, the failed verdict's 20; beside a file-failed line, that
    /// line's 16. Lines that carry none end it as they always did. Red where the run's code is read back from its verdict.
    /// </summary>
    [Fact]
    public void ALineCarryingTheCodeItsVerdictWasReachedIn_EndsTheRunInIt_WhereItRanksFirst()
    {
        LegEntry Failed(string leg, int? code) => Entry(leg, LegVerdict.Failed, TimeSpan.FromSeconds(1), "a copy stays") with { ExitCode = code };

        var alone = LedgerReport.From([Failed("ssh pi", HarnessExit.Refused)], durationWarningFactor: 0);

        Assert.Equal(
            [HarnessExit.Refused, HarnessExit.CommandFailed, HarnessExit.FileFailed, HarnessExit.CommandFailed],
            new[]
            {
                alone,
                LedgerReport.From([Failed("ssh pi", HarnessExit.Refused), Failed("ssh mac", null)], durationWarningFactor: 0),
                LedgerReport.From(
                    [Failed("ssh pi", HarnessExit.Refused), Entry("ssh mac", LegVerdict.FileFailed, TimeSpan.FromSeconds(1), "the disk is full")],
                    durationWarningFactor: 0),
                LedgerReport.From([Failed("ssh pi", null)], durationWarningFactor: 0),
            }.Select(report => report.ExitCode));
        Assert.Equal(OutcomeCause.None, alone.CauseGiven(cancelled: false, []));
        Assert.Equal(HarnessExit.Cancelled, alone.ExitCodeGiven(cancelled: true, []));
    }

    /// <summary>
    /// The code a line's verdict was reached in travels in the line's <c>--json</c> as <c>exitCode</c> where its verdict
    /// does not give it - what a host answers the machine that dispatched the leg in - and is read back beside that verdict,
    /// so the run that reads it ends in it; a line whose code is its verdict's own writes none. A line read back carrying a
    /// code beside a pass, the code of success, or its verdict's own is one no build writes, refused as it is read naming
    /// the leg; one whose verdict this build does not know is poisoned and keeps no code, which would rank it below its
    /// own. Red where the line drops the code on the way, or reads back one no line is written with.
    /// </summary>
    [Fact]
    public void ALinesCode_TravelsInItsJson_WhereItsVerdictDoesNotGiveIt_AndOneNoLineIsWrittenWithIsRefused()
    {
        var report = LedgerReport.From(
            [
                Entry("arm", LegVerdict.Failed, TimeSpan.FromSeconds(1), "a worker was left") with { ExitCode = HarnessExit.Refused },
                Entry("mac", LegVerdict.FileFailed, TimeSpan.FromSeconds(1), "the disk is full") with { ExitCode = HarnessExit.FileFailed },
            ],
            durationWarningFactor: 0);
        var written = report.ToJson(cancelled: false, unfinished: []);

        using (var document = JsonDocument.Parse(written))
        {
            var lines = document.RootElement.GetProperty("legs").EnumerateArray().ToDictionary(line => line.GetProperty("leg").GetString()!, StringComparer.Ordinal);

            Assert.Equal(HarnessExit.Refused, lines["arm"].GetProperty("exitCode").GetInt32());
            Assert.False(lines["mac"].TryGetProperty("exitCode", out _));
        }

        var read = LedgerDocument.Read(written)!.Report(said => said, durationWarningFactor: 0);

        Assert.Equal(
            new[] { ("arm", (int?)HarnessExit.Refused), ("mac", (int?)null) },
            read.Lines.Select(line => (line.Leg, line.ExitCode)).OrderBy(line => line.Leg, StringComparer.Ordinal));
        Assert.Equal(HarnessExit.FileFailed, read.ExitCode);
        Assert.Equal(HarnessExit.Refused, LedgerReport.From([Assert.Single(LedgerDocument.Read(Line("failed", HarnessExit.Refused))!.Legs!).Entry(said => said)], 0).ExitCode);
        Assert.Null(Assert.Single(LedgerDocument.Read(Line("no-such-verdict", HarnessExit.Refused))!.Legs!).Entry(said => said).ExitCode);

        Assert.Equal(
            [
                "its code of leg 'arm': 13 beside its verdict, passed, which no line carries: a line carries the code its verdict was reached in only where that verdict is not passed and does not give it",
                "its code of leg 'arm': 0 beside its verdict, failed, which no line carries: a line carries the code its verdict was reached in only where that verdict is not passed and does not give it",
                "its code of leg 'arm': 20 beside its verdict, failed, which no line carries: a line carries the code its verdict was reached in only where that verdict is not passed and does not give it",
            ],
            new[] { Line("passed", HarnessExit.Refused), Line("failed", HarnessExit.Success), Line("failed", HarnessExit.CommandFailed) }
                .Select(line => Assert.Throws<JsonException>(() => Assert.Single(LedgerDocument.Read(line)!.Legs!).Entry(said => said)).Message));

        static string Line(string verdict, int code)
            => $$"""{"legs":[{"leg":"arm","verdict":"{{verdict}}","detail":"","durationSeconds":1,"commandSeconds":0,"exitCode":{{code}}}]}""";
    }

    /// <summary>
    /// A line whose space gives one kind of the copies both a number and how many could not be counted is one no build of this
    /// tool writes, refused as it is read naming the two; each alone reads. Red where a reader takes both.
    /// </summary>
    [Theory]
    [InlineData("workerBytes", "workersUncounted")]
    [InlineData("copyBytes", "copiesUncounted")]
    public void ALineWhoseSpaceGivesANumberBesideACountOfTheUncounted_IsRefused(string bytes, string uncounted)
    {
        Assert.Equal(
            $"its space of leg 'arm': '{bytes}' beside '{uncounted}', which no line carries: a number is given only where every one was counted",
            Assert.Throws<JsonException>(() => Read($"\"{bytes}\":7,\"{uncounted}\":1")).Message);
        Assert.NotNull(Read($"\"{bytes}\":7").Space);
        Assert.NotNull(Read($"\"{uncounted}\":1").Space);

        static LegEntry Read(string members)
            => Assert.Single(LedgerDocument.Read(
                $$$"""{"legs":[{"leg":"arm","verdict":"passed","detail":"","durationSeconds":1,"commandSeconds":0,"space":{"directory":"/b","buildBytes":0,"removed":false,{{{members}}}}}]}""")!.Legs!)
                .Entry(said => said);
    }

    /// <summary>
    /// The line writes of its entry's code only what the one rule of a line's code gives: an entry holding a code beside a
    /// pass, the code of success, or its verdict's own writes no <c>exitCode</c>, and the line written reads back as the
    /// line it was - for its reader refuses exactly the codes that rule gives none for, so a host never writes what the
    /// machine that dispatched its leg refuses. Red where the writer keeps a code its reader would refuse.
    /// </summary>
    [Theory]
    [InlineData(LegVerdict.Passed, HarnessExit.Refused)]
    [InlineData(LegVerdict.Failed, HarnessExit.Success)]
    [InlineData(LegVerdict.Failed, HarnessExit.CommandFailed)]
    [InlineData(LegVerdict.FileFailed, HarnessExit.FileFailed)]
    public void AnEntrysCodeNoLineCarries_IsWrittenAsNone_AndTheLineReadsBack(LegVerdict verdict, int code)
    {
        var report = LedgerReport.From([Entry("arm", verdict, TimeSpan.FromSeconds(1), "a worker was left") with { ExitCode = code }], durationWarningFactor: 0);
        var written = report.ToJson(cancelled: false, unfinished: []);

        Assert.Null(Assert.Single(report.Lines).ExitCode);

        using (var document = JsonDocument.Parse(written))
        {
            Assert.False(Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).TryGetProperty("exitCode", out _));
        }

        var read = Assert.Single(LedgerDocument.Read(written)!.Legs!).Entry(said => said);

        Assert.Equal((verdict, (int?)null), (read.Verdict, read.ExitCode));
    }

    /// <summary>
    /// A set-up left running is named whatever else ended the run - a leg failing, or the run interrupted - since what
    /// it started runs on after the run either way; the code stays the failure's, or the interruption's.
    /// </summary>
    [Fact]
    public void ASetUpLeftRunning_IsNamed_WhenALegFailed_OrTheRunWasInterrupted()
    {
        var report = LedgerReport.From(
        [
            Entry("win", LegVerdict.Failed, TimeSpan.FromSeconds(1), "1 test failed") with
            {
                SetUps = [new SetUpFact("e2e", SetUpFact.BroughtUp, SetUpFact.Failed, "stopped before it came down")],
            },
        ],
        durationWarningFactor: 0);

        const string Left = "win did not bring set-up 'e2e' down; 'dssharness down e2e', run in the tree the leg worked in, brings it down";

        Assert.Equal(HarnessExit.CommandFailed, report.ExitCode);
        Assert.Equal($"failed: 1 of 1 leg(s); {Left}", report.Summarize(cancelled: false, []));
        Assert.Equal(HarnessExit.Cancelled, report.ExitCodeGiven(cancelled: true, []));
        Assert.Equal($"interrupted after 1 leg(s); {Left}", report.Summarize(cancelled: true, []));
    }

    /// <summary>
    /// A leg that did no work is not a leg that passed. The verdict table already ranks a skip
    /// above a pass so that a run carrying one summarises as the warning; the exit code has to
    /// agree, or a gate reading it is told eight legs passed when none of them ran.
    /// </summary>
    [Fact]
    public void ARunWhereALegReachedNoVerdict_IsIncomplete_NotSuccess()
    {
        var report = LedgerReport.From(
        [
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests"),
            Entry("wsl-clang-asan", LegVerdict.SkippedUnavailable, TimeSpan.Zero, "wsl Ubuntu could not be reached"),
        ],
        durationWarningFactor: 0);

        Assert.True(report.Passed, "nothing failed, so this is not a red run");
        Assert.False(report.Complete);
        Assert.Equal(HarnessExit.Incomplete, report.ExitCode);
        Assert.Equal(1, report.Reported);
        Assert.Equal("wsl-clang-asan", Assert.Single(report.WithoutVerdict).Leg);
    }

    /// <summary>
    /// A leg whose build something stopped from outside reached no verdict either: nothing failed, so the run is not red,
    /// but it is incomplete, and the document says so - the leg's verdict, not a failure, and the run not complete.
    /// </summary>
    [Fact]
    public void ARunWhereABuildWasStopped_IsIncomplete_AndTheDocumentSaysSo()
    {
        var report = LedgerReport.From(
        [
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests"),
            Entry("windows-x86_64-debug", LegVerdict.Stopped, TimeSpan.FromSeconds(139), "build exited 1 without ninja saying why"),
        ],
        durationWarningFactor: 0);

        Assert.True(report.Passed, "nothing failed, so this is not a red run");
        Assert.False(report.Complete);
        Assert.Equal(HarnessExit.Incomplete, report.ExitCode);
        Assert.Equal(1, report.Reported);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var root = document.RootElement;
        var stopped = root.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "windows-x86_64-debug");

        Assert.Equal(HarnessExit.Incomplete, root.GetProperty("exitCode").GetInt32());
        Assert.False(root.GetProperty("complete").GetBoolean());
        Assert.Equal(("stopped", false), (stopped.GetProperty("verdict").GetString(), stopped.GetProperty("failure").GetBoolean()));
    }

    [Fact]
    public void ARunWhereEveryLegWasSkipped_IsNeverSuccess()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.SkippedUnavailable, TimeSpan.Zero, "no host"),
            Entry("b", LegVerdict.SkippedToolMissing, TimeSpan.Zero, "cmake is missing"),
        ],
        durationWarningFactor: 0);

        Assert.Equal(HarnessExit.Incomplete, report.ExitCode);
        Assert.Equal(0, report.Reported);
    }

    /// <summary>
    /// An interrupted run is built from the legs that finished, so left to itself the ledger would
    /// describe a run stopped after its first leg as a clean pass of one leg — while the process
    /// exited 130. A script reading the document instead of the shell's status would take that for
    /// a green run.
    /// </summary>
    [Fact]
    public void TheJsonLedger_SaysARunWasInterrupted_RatherThanReportingThePartAsAWhole()
    {
        var report = LedgerReport.From(
            [Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(10), "412 tests")],
            durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: true, unfinished: ["b"]));
        var root = document.RootElement;

        Assert.Equal(HarnessExit.Cancelled, root.GetProperty("exitCode").GetInt32());
        Assert.False(root.GetProperty("passed").GetBoolean());
        Assert.False(root.GetProperty("complete").GetBoolean());
        Assert.True(root.GetProperty("cancelled").GetBoolean());
        Assert.Equal("b", Assert.Single(root.GetProperty("unfinished").EnumerateArray()).GetString());
    }

    /// <summary>
    /// The document of a run stopped beside a refusal says the stop's code, the legs left without a verdict, and the refusal
    /// apart with its own code, each told as the reader is told a path - and the reader of it reads the refusal back. A run
    /// that met none has no such member. Red where the refusal is said in the summary alone.
    /// </summary>
    [Fact]
    public void TheJsonLedger_OfARunStoppedBesideARefusal_SaysTheRefusalApart_AndTheLegsLeft()
    {
        var report = LedgerReport.From([Entry("a", LegVerdict.Stopped, TimeSpan.FromSeconds(1), "what went")], durationWarningFactor: 0);
        var refusal = new HarnessException(HarnessExit.FileFailed, "/home/me/lock could not be read");

        var json = report.ToJson(
            HarnessExit.Cancelled,
            "stopped",
            shown: said => said.Replace("/home/me", "~", StringComparison.Ordinal),
            unfinished: ["b"],
            metBesideTheStop: refusal);

        using var document = JsonDocument.Parse(json);
        using var without = JsonDocument.Parse(report.ToJson(HarnessExit.Cancelled, "stopped"));

        Assert.Equal(HarnessExit.Cancelled, document.RootElement.GetProperty("exitCode").GetInt32());
        Assert.True(document.RootElement.GetProperty("cancelled").GetBoolean());
        Assert.Equal("b", Assert.Single(document.RootElement.GetProperty("unfinished").EnumerateArray()).GetString());
        Assert.Equal(new LedgerDocumentMet(HarnessExit.FileFailed, "~/lock could not be read"), LedgerDocument.Read(json)!.MetBesideTheStop);
        Assert.False(without.RootElement.TryGetProperty("metBesideTheStop", out _));
    }

    /// <summary>
    /// A leg still running when the rest finished is the same fact by another route: the run
    /// reported on fewer legs than it was asked about, whatever its rows say.
    /// </summary>
    [Fact]
    public void TheJsonLedger_IsNotComplete_WhenALegWasLeftUnfinished()
    {
        var report = LedgerReport.From(
            [Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(10), "412 tests")],
            durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: ["b"]));

        Assert.False(document.RootElement.GetProperty("complete").GetBoolean());
        Assert.True(document.RootElement.GetProperty("passed").GetBoolean());
    }

    [Fact]
    public void TheJsonLedger_OfAnUninterruptedRun_SaysSo()
    {
        var report = LedgerReport.From(
            [Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(10), "412 tests")],
            durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var root = document.RootElement;

        Assert.Equal(HarnessExit.Success, root.GetProperty("exitCode").GetInt32());
        Assert.True(root.GetProperty("complete").GetBoolean());
        Assert.False(root.GetProperty("cancelled").GetBoolean());
        Assert.Empty(root.GetProperty("unfinished").EnumerateArray());
    }

    [Fact]
    public void AnAllGreenRun_IsUnchanged()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(10), "412 tests"),
            Entry("b", LegVerdict.Passed, TimeSpan.FromSeconds(12), "412 tests"),
        ],
        durationWarningFactor: 0);

        Assert.True(report.Complete);
        Assert.Equal(HarnessExit.Success, report.ExitCode);
        Assert.Empty(report.WithoutVerdict);
    }

    /// <summary>
    /// A failure still decides the run. An incomplete result is what a run reports when nothing
    /// failed; where something did, that is the more fundamental fact and it keeps its own code.
    /// </summary>
    [Fact]
    public void AFailingLeg_StillDecidesTheRun_EvenBesideASkippedOne()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Failed, TimeSpan.FromSeconds(10), "3 tests failed"),
            Entry("b", LegVerdict.SkippedUnavailable, TimeSpan.Zero, "no host"),
        ],
        durationWarningFactor: 0);

        Assert.False(report.Passed);
        Assert.Equal(HarnessExit.CommandFailed, report.ExitCode);
    }

    /// <summary>
    /// What a phase reported about its own timing is shown, and shown with the leg and phase that
    /// reported it. Collected under <c>--time</c> and, before this, never printed anywhere: the
    /// flag extracted the marks and discarded them, so it had no observable effect at all.
    /// </summary>
    [Fact]
    public void TimingsAPhaseReported_AreShownBelowTheTable_NamingTheLegAndPhase()
    {
        var report = LedgerReport.From(
        [
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests") with
            {
                Timings = [new TimingMark("build", "took 1.5s", "1.5"), new TimingMark("test", "took 12.25s", "12.25")],
            },
            Entry("wsl-clang-asan", LegVerdict.Passed, TimeSpan.FromSeconds(200), "412 tests") with
            {
                Timings = [new TimingMark("build", "took 9s", "9")],
            },
        ],
        durationWarningFactor: 0);

        var rows = report.Render();
        var timings = string.Join("\n", rows);

        Assert.Contains("TIMINGS", timings, StringComparison.Ordinal);
        Assert.Contains("win-msvc-release", timings, StringComparison.Ordinal);
        Assert.Contains("took 12.25s", timings, StringComparison.Ordinal);
        Assert.Contains("12.25", timings, StringComparison.Ordinal);

        // Each mark names the phase that printed it: a leg runs several, and a bare number with
        // nothing saying which phase produced it measures nothing.
        var line = Assert.Single(rows, row => row.Contains("took 9s", StringComparison.Ordinal));
        Assert.Contains("wsl-clang-asan", line, StringComparison.Ordinal);
        Assert.Contains("build", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each arm beneath a leg that reached anything but passed is shown below the table, under its leg - the arm, its
    /// verdict and why - so a sweep of a hundred arms shows the ones to act on; an arm that passed, or that the sweep did
    /// not select, is not, and a sweep whose arms all passed shows no block.
    /// </summary>
    [Fact]
    public void EachArmThatDidNotPass_IsShownBelowTheTable_UnderItsLeg()
    {
        var report = LedgerReport.From(
        [
            Entry("linux-gcc", LegVerdict.Survived, TimeSpan.FromSeconds(90), "3 arm(s): 1 survived, 1 passed, 1 skipped-not-selected") with
            {
                Arms =
                [
                    Arm("charge-bound", LegVerdict.Survived, "ran 3 case(s), and none failed"),
                    Arm("depth-type", LegVerdict.Passed, "the mutation stops the build, and its paired control builds"),
                    Arm("floor", LegVerdict.SkippedNotSelected, "--arms does not name it"),
                ],
            },
            Entry("win-msvc", LegVerdict.Stopped, TimeSpan.FromSeconds(60), "1 arm(s): 1 stopped") with
            {
                Arms = [Arm("charge-bound", LegVerdict.Stopped, "the sweep was stopped before a worker drove it")],
            },
        ],
        durationWarningFactor: 0);

        var rows = report.Render().ToList();
        var heading = rows.IndexOf("ARMS");

        Assert.Equal(
            [
                string.Empty,
                "ARMS",
                "  LEG        ARM           VERDICT   DETAIL",
                "  linux-gcc  charge-bound  survived  ran 3 case(s), and none failed",
                "  win-msvc   charge-bound  stopped   the sweep was stopped before a worker drove it",
            ],
            rows.Skip(heading - 1).Take(5));
        Assert.DoesNotContain(rows, line => line.Contains("depth-type", StringComparison.Ordinal) || line.Contains("floor", StringComparison.Ordinal));

        var passed = LedgerReport.From(
            [Entry("linux-gcc", LegVerdict.Passed, TimeSpan.FromSeconds(1), "2 arm(s)") with { Arms = [Arm("depth-type", LegVerdict.Passed, "built"), Arm("floor", LegVerdict.SkippedNotSelected, "not named")] }],
            durationWarningFactor: 0);

        Assert.DoesNotContain("ARMS", passed.Render());
    }

    /// <summary>
    /// Each arm a leg was asked about is in the document beneath it, whatever it reached - one the sweep did not select
    /// among them - with what its run measured beside what it declares, the key of what it was judged on, where its
    /// records are, told as the reader is told every path, and why --pending swept it or which passed held it; what an
    /// arm no worker drove has none of is left out, and a leg asked about no arm has none. A leg --pending swept says how
    /// many of its arms held and how many it swept.
    /// </summary>
    [Fact]
    public void EachArmALegWasAskedAbout_IsInTheDocumentBeneathIt()
    {
        var home = HomeShorthand.For(["/home/alice"], PlatformNames.Linux);
        var report = LedgerReport.From(
        [
            Entry("linux-gcc", LegVerdict.Survived, TimeSpan.FromSeconds(90), "2 arm(s): 1 survived, 1 skipped-not-selected") with
            {
                Arms =
                [
                    new ArmEntry
                    {
                        Arm = "charge-bound",
                        Verdict = LegVerdict.Survived,
                        Detail = "ran 3 case(s) in '/home/alice/repo', and none failed",
                        Duration = TimeSpan.FromMilliseconds(12_345.6),
                        Worker = 2,
                        Cases = 3,
                        DeclaredCases = 3,
                        Reds = [],
                        DeclaredReds = ["Fixture.Charge"],
                        Records = "/home/alice/repo/.harness-config/runs/r1/linux-gcc/arms/charge-bound",
                        Key = "9f2c0e",
                        Pending = new ArmPending("files-moved", "what 'lib' is built from moved: /home/alice/repo/src/a.cpp"),
                    },
                    new ArmEntry { Arm = "floor", Verdict = LegVerdict.SkippedNotSelected, Detail = "--arms does not name it", DeclaredCases = 3, DeclaredReds = ["Fixture.Floor"] },
                    new ArmEntry
                    {
                        Arm = "depth",
                        Verdict = LegVerdict.SkippedNotSelected,
                        Detail = "--pending left it out: its passed of run 20261012-145059-ba433418 (2026-10-12 14:58Z) holds",
                        Key = "77a0",
                        Held = new ArmHeld("20261012-145059-ba433418", new DateTimeOffset(2026, 10, 12, 14, 58, 11, TimeSpan.Zero)),
                    },
                ],
                PendingSweep = new PendingSweep(1, 1),
            },
            Entry("win-msvc", LegVerdict.Passed, TimeSpan.FromSeconds(1), string.Empty),
        ],
        durationWarningFactor: 0);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: [], shown: home.Shown));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();
        var arms = legs[0].GetProperty("arms").EnumerateArray().ToList();
        var charge = arms[0];
        var floor = arms[1];

        Assert.False(legs[1].TryGetProperty("arms", out _));
        Assert.False(legs[1].TryGetProperty("pendingSweep", out _));
        Assert.Equal((1, 1), (legs[0].GetProperty("pendingSweep").GetProperty("held").GetInt32(), legs[0].GetProperty("pendingSweep").GetProperty("swept").GetInt32()));
        Assert.Equal(3, arms.Count);
        Assert.Equal("charge-bound", charge.GetProperty("arm").GetString());
        Assert.Equal("survived", charge.GetProperty("verdict").GetString());
        Assert.True(charge.GetProperty("failure").GetBoolean());
        Assert.Equal("ran 3 case(s) in '~/repo', and none failed", charge.GetProperty("detail").GetString());
        Assert.Equal(12.346, charge.GetProperty("durationSeconds").GetDouble());
        Assert.Equal(2, charge.GetProperty("worker").GetInt32());
        Assert.Equal(3, charge.GetProperty("cases").GetInt32());
        Assert.Equal(3, charge.GetProperty("declaredCases").GetInt32());
        Assert.Empty(charge.GetProperty("reds").EnumerateArray());
        Assert.Equal(["Fixture.Charge"], charge.GetProperty("declaredReds").EnumerateArray().Select(red => red.GetString()));
        Assert.Equal("~/repo/.harness-config/runs/r1/linux-gcc/arms/charge-bound", charge.GetProperty("records").GetString());
        Assert.Equal("9f2c0e", charge.GetProperty("key").GetString());
        Assert.Equal(
            ("files-moved", "what 'lib' is built from moved: ~/repo/src/a.cpp"),
            (charge.GetProperty("pending").GetProperty("code").GetString(), charge.GetProperty("pending").GetProperty("said").GetString()));
        Assert.False(charge.TryGetProperty("held", out _));

        var depth = arms[2];

        Assert.Equal(
            ("20261012-145059-ba433418", new DateTimeOffset(2026, 10, 12, 14, 58, 11, TimeSpan.Zero)),
            (depth.GetProperty("held").GetProperty("run").GetString(), depth.GetProperty("held").GetProperty("at").GetDateTimeOffset()));
        Assert.Equal("77a0", depth.GetProperty("key").GetString());
        Assert.False(depth.TryGetProperty("pending", out _));

        Assert.Equal(("floor", "skipped-not-selected", false), (floor.GetProperty("arm").GetString(), floor.GetProperty("verdict").GetString(), floor.GetProperty("failure").GetBoolean()));
        Assert.Equal(["Fixture.Floor"], floor.GetProperty("declaredReds").EnumerateArray().Select(red => red.GetString()));

        foreach (var absent in new[] { "worker", "cases", "reds", "records", "key", "held", "pending" })
        {
            Assert.False(floor.TryGetProperty(absent, out _), $"an arm no worker drove has no {absent}");
        }
    }

    /// <summary>The record an arm leaves among its records is its line in the very shape the document holds it, every path as written.</summary>
    [Fact]
    public void AnArmsRecord_IsItsLineAsTheDocumentHoldsIt()
    {
        var arm = new ArmEntry
        {
            Arm = "charge-bound",
            Verdict = LegVerdict.Passed,
            Detail = "ran 3 case(s), 1 red as declared, and said its diagnostic",
            Duration = TimeSpan.FromSeconds(4),
            Worker = 1,
            Cases = 3,
            DeclaredCases = 3,
            Reds = ["Fixture.Charge"],
            DeclaredReds = ["Fixture.Charge"],
            Records = "/home/alice/repo/.harness-config/runs/r1/linux-gcc/arms/charge-bound",
            Key = "9f2c0e",
        };

        using var record = JsonDocument.Parse(LedgerReport.ArmJson(arm));
        using var ledger = JsonDocument.Parse(LedgerReport.From([Entry("linux-gcc", LegVerdict.Passed, TimeSpan.FromSeconds(4), "1 arm(s): 1 passed") with { Arms = [arm] }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []));

        var beneath = ledger.RootElement.GetProperty("legs")[0].GetProperty("arms")[0];

        Assert.True(
            System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(beneath.GetRawText()), System.Text.Json.Nodes.JsonNode.Parse(record.RootElement.GetRawText())),
            $"the record holds {record.RootElement.GetRawText()}, and the ledger {beneath.GetRawText()}");
        Assert.Equal("/home/alice/repo/.harness-config/runs/r1/linux-gcc/arms/charge-bound", record.RootElement.GetProperty("records").GetString());
        Assert.Equal("9f2c0e", record.RootElement.GetProperty("key").GetString());
    }

    /// <summary>
    /// Without <c>--time</c>, or with it where nothing matched, the block is absent rather than
    /// printed empty: a heading over nothing reads as a run that reported no timings.
    /// </summary>
    [Fact]
    public void WithNoTimings_TheBlockIsAbsent()
    {
        var report = LedgerReport.From(
            [Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests")],
            durationWarningFactor: 0);

        Assert.DoesNotContain("TIMINGS", string.Join("\n", report.Render()), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg that did not pass shows the last lines its deciding phase printed, below the table and named
    /// by the leg, in the text and in the JSON alike; a leg that passed shows none, and the JSON leaves
    /// the field out for it.
    /// </summary>
    [Fact]
    public void TheLastLinesAFailedLegPrinted_AreShown_ForItAlone()
    {
        var report = LedgerReport.From(
        [
            Entry("mac-release", LegVerdict.Failed, TimeSpan.FromSeconds(80), "test exited 8") with
            {
                LogTail = ["1 test failed out of 412", "The following tests FAILED: 17 - git_state"],
                TailPhase = "test",
            },
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests"),
        ],
        durationWarningFactor: 0);

        var rows = report.Render();
        var heading = Assert.Single(rows, row => row.Contains("line(s) its phase printed", StringComparison.Ordinal));

        Assert.StartsWith("mac-release: the last 2 line(s)", heading, StringComparison.Ordinal);
        Assert.Equal("  | The following tests FAILED: 17 - git_state", rows[^1]);

        using var json = System.Text.Json.JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = json.RootElement.GetProperty("legs");

        Assert.Equal(2, legs[0].GetProperty("logTail").GetArrayLength());
        Assert.Equal("test", legs[0].GetProperty("tailPhase").GetString());
        Assert.False(legs[1].TryGetProperty("logTail", out var none) && none.ValueKind != System.Text.Json.JsonValueKind.Null);
        Assert.False(legs[1].TryGetProperty("tailPhase", out var noPhase) && noPhase.ValueKind != System.Text.Json.JsonValueKind.Null);
    }

    /// <summary>
    /// Where the whole of a failed phase's log is, the tails block says as the log is kept: a runner's step
    /// <c>step (2/2)</c> under the name its log is written by, <c>step (2-2)</c>; and a leg another machine ran by the
    /// log its run brought back to this one - its own records' log, spelled on that host, is not this machine's to read.
    /// </summary>
    [Fact]
    public void TheWholeOfAFailedPhasesLog_IsNamedWhereItIsKeptOnThisMachine()
    {
        var records = Path.Combine("runs", "r1", "local");
        var here = Path.Combine(records, "step (2-2).log");
        const string brought = "runs/r1/remote/test.log";
        var report = LedgerReport.From(
        [
            Entry("local", LegVerdict.Failed, TimeSpan.FromSeconds(8), "step (2/2) exited 1") with
            {
                LogTail = ["assertion failed"],
                TailPhase = "step (2/2)",
                Records = records,
                Logs = [new PhaseLogFile("step (2-2)", here)],
            },
            Entry("remote", LegVerdict.Failed, TimeSpan.FromSeconds(9), "test exited 8") with
            {
                LogTail = ["1 test failed out of 3"],
                TailPhase = "test",
                Logs = [new PhaseLogFile("test", "~/repo/.harness-config/runs/r9/remote/test.log")],
                HostRunId = RunId.Parse("20260101-000000-0a1b2c3d"),
                LogBroughtBack = brought,
            },
        ],
        durationWarningFactor: 0);

        var rows = report.Render();

        Assert.Contains($"local: the last 1 line(s) its phase printed, the whole in its step (2-2).log", rows);
        Assert.Contains($"remote: the last 1 line(s) its phase printed, the whole in '{brought}'", rows);
    }

    /// <summary>
    /// A leg another machine ran is never compared with the legs this one ran, however its phases' times read: it ran on
    /// another clock at another speed, and its own machine compared it among the legs it ran.
    /// </summary>
    [Fact]
    public void ALegAnotherMachineRan_IsNeverComparedWithThisMachines()
    {
        var report = LedgerReport.From(
        [
            Entry("a", LegVerdict.Passed, TimeSpan.FromSeconds(60), string.Empty, Phase("build", 60)),
            Entry("b", LegVerdict.Passed, TimeSpan.FromSeconds(62), string.Empty, Phase("build", 62)),
            Entry("pi", LegVerdict.Passed, TimeSpan.FromSeconds(900), string.Empty, Phase("build", 900)) with
            {
                HostRunId = RunId.Parse("20260101-000000-0a1b2c3d"),
            },
        ],
        durationWarningFactor: 3.0);

        Assert.All(report.Lines, line => Assert.False(line.TimingsSuspect));
    }

    /// <summary>
    /// The first error of each red leg that holds one is printed under its verdict, as a block below the table, before
    /// the units and the tails - the place a reader starts - every other item of its digest under it, one line each by
    /// its id, none left out, the rest of a message of several lines below it; and the JSON ledger carries the digest whole: every diagnostic and failure typed, for a
    /// reader that asks. A leg that digested nothing says neither.
    /// </summary>
    [Fact]
    public void TheFirstErrorOfARedLeg_IsSaidUnderItsVerdict_AndTheJsonCarriesTheDigestWhole()
    {
        var report = LedgerReport.From(
        [
            Entry("mac-release", LegVerdict.Failed, TimeSpan.FromSeconds(80), "test exited 8") with
            {
                LogTail = ["1 test failed out of 412"],
                TailPhase = "test",
                Digest = ResultDigest.Of(
                    [],
                    [
                        new TestFailure("ctest", "git_state", "git_state", Message: "state mismatch\n\n  expected: clean\n  got: dirty"),
                        .. Enumerable.Range(2, 299).Select(at => new TestFailure("ctest", $"t{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", Outcome: "timedOut")),
                    ],
                    ["Errors while running CTest"]),
            },
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests"),
        ],
        durationWarningFactor: 0);

        var rows = report.Render().ToList();
        var first = Assert.Single(rows, row => row.StartsWith("  f1 ", StringComparison.Ordinal));

        Assert.Equal("  f1 git_state: state mismatch", first);
        Assert.Equal("mac-release:", rows[rows.IndexOf(first) - 1]);
        Assert.Equal(
            [
                "  |   expected: clean",
                "  |   got: dirty",
                .. Enumerable.Range(2, 299).Select(at => $"  f{at.ToString(System.Globalization.CultureInfo.InvariantCulture)} timedOut t{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}"),
                "  u1 unparsed: Errors while running CTest",
            ],
            rows.Skip(rows.IndexOf(first) + 1).Take(302));

        Assert.DoesNotContain(rows, row => row.StartsWith("win-msvc-release:", StringComparison.Ordinal));

        using var json = System.Text.Json.JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = json.RootElement.GetProperty("legs");
        var digest = legs[0].GetProperty("digest");

        Assert.Equal(1, digest.GetProperty("failed").GetInt32());
        Assert.Equal("git_state", digest.GetProperty("failures")[0].GetProperty("id").GetString());
        Assert.Equal(1, legs[0].GetProperty("logTail").GetArrayLength());
        Assert.Equal("state mismatch\n\n  expected: clean\n  got: dirty", digest.GetProperty("failures")[0].GetProperty("message").GetString());
        Assert.False(legs[1].TryGetProperty("digest", out var none) && none.ValueKind != System.Text.Json.JsonValueKind.Null);
    }

    /// <summary>
    /// The last lines of a red leg are those its digest does not say: none where its phase ended itself with its failures
    /// named, or where nothing was printed after the last of them; those after it where the run went on and hung, or was ended;
    /// and every one where which line is the last is not known, or the digest holds no error.
    /// </summary>
    [Theory]
    [InlineData(12L, 12, true, true, new[] { "native: its log is 'runs/r1/native/test.log'" })]
    [InlineData(14L, 12, true, false, new[] { "native: its log is 'runs/r1/native/test.log'" })]
    [InlineData(14L, 12, true, true, new[] { "native: the last 2 line(s) its phase printed, the whole in 'runs/r1/native/test.log'", "  | running removes_all", "  | still running" })]
    [InlineData(null, 12, true, true, new[] { "native: the last 3 line(s) its phase printed, the whole in 'runs/r1/native/test.log'", "  | FAILED cart removes", "  | running removes_all", "  | still running" })]
    [InlineData(12L, 12, false, false, new[] { "native: the last 3 line(s) its phase printed, the whole in 'runs/r1/native/test.log'", "  | FAILED cart removes", "  | running removes_all", "  | still running" })]
    public void TheLastLinesOfARedLeg_AreThoseItsDigestDoesNotSay(long? ends, int said, bool problem, bool cut, string[] expected)
    {
        var digest = ResultDigest.Of(problem ? [] : [new Diagnostic("gcc", "warning", null, "unused x")], problem ? [new TestFailure("suite", "cart removes")] : [], []).Document();
        digest["saidTo"] = said;

        var report = LedgerReport.From(
        [
            Entry("native", LegVerdict.Failed, TimeSpan.FromSeconds(80), "test timed out") with
            {
                LogTail = ["FAILED cart removes", "running removes_all", "still running"],
                LogTailEnds = ends,
                CutShort = cut,
                TailPhase = "test",
                Logs = [new PhaseLogFile("test", "runs/r1/native/test.log")],
                Digest = ResultDigest.Read(digest),
            },
        ],
        durationWarningFactor: 0);

        Assert.Equal(expected, report.Render().SkipWhile(row => !row.StartsWith("native: ", StringComparison.Ordinal)).Take(expected.Length));
        Assert.Equal((ends, cut), LedgerDocument.Read(report.ToJson(cancelled: false, unfinished: []))!.Legs![0]! is var read ? (read.LogTailEnds, read.CutShort) : default);
    }

    /// <summary>
    /// A red leg whose digest holds no error and no failure - warnings and lines no parser held alone - says what it holds
    /// under its verdict all the same, each item by its id. Red where the block is made of a leg with a first error alone
    /// (LedgerReport.RenderDigests).
    /// </summary>
    [Fact]
    public void ARedLegWhoseDigestHoldsNoError_SaysWhatItHolds_EachByItsId()
    {
        var report = LedgerReport.From(
        [
            Entry("native", LegVerdict.Failed, TimeSpan.FromSeconds(80), "build exited 1") with
            {
                TailPhase = "build",
                Digest = ResultDigest.Of([new Diagnostic("gcc", "warning", "-Wunused", "unused x", "a.c", 3)], [], ["make: *** [all] Error 1"]),
            },
        ],
        durationWarningFactor: 0);

        var rows = report.Render().ToList();

        Assert.Equal(
            ["native:", "  d1 warning a.c(3) -Wunused: unused x", "  u1 unparsed: make: *** [all] Error 1"],
            rows.Skip(rows.IndexOf("native:")).Take(3));
    }

    [Fact]
    public void TheJsonLedger_CarriesEveryTimingMark()
    {
        var report = LedgerReport.From(
        [
            Entry("win-msvc-release", LegVerdict.Passed, TimeSpan.FromSeconds(134), "412 tests") with
            {
                Timings = [new TimingMark("build", "took 1.5s", "1.5")],
            },
        ],
        durationWarningFactor: 0);

        var json = report.ToJson(cancelled: false, unfinished: []);

        Assert.Contains("\"build\"", json, StringComparison.Ordinal);
        Assert.Contains("took 1.5s", json, StringComparison.Ordinal);
        Assert.Contains("\"1.5\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// Legs running the same suite are meant to run the same tests. A leg reporting three where its
    /// siblings report 412 is green on both the exit code and the success pattern; the count is the
    /// only thing in the ledger that can see the difference, and it is marked as that - never as a
    /// timing, since a count says nothing about the clock.
    /// </summary>
    [Fact]
    public void ALegRunningFewerTestsThanItsSiblings_IsMarked_AsItsOwnNote_NeverATimingOne()
    {
        var report = LedgerReport.From(
        [
            Counted("win-msvc-release", 412),
            Counted("linux-gcc-release", 412),
            Counted("wsl-clang-asan", 3),
        ],
        durationWarningFactor: 0);

        var marked = report.Lines.Single(line => line.Leg == "wsl-clang-asan");

        Assert.True(marked.TestCountDiffers);
        Assert.Equal("it ran 3 test(s), where 2 other leg(s) ran 412", marked.TestCountNote);
        Assert.False(marked.TimingsSuspect);
        Assert.Empty(marked.TimingNotes);
        Assert.All(report.Lines.Where(line => line.Leg != "wsl-clang-asan"), line => Assert.False(line.TestCountDiffers));
    }

    /// <summary>With two, "which one is wrong" has no answer, and marking both says nothing anyone can act on.</summary>
    [Fact]
    public void TwoLegsDisagreeingAboutTheirCount_AreNotMarked()
    {
        var report = LedgerReport.From([Counted("win-msvc-release", 412), Counted("wsl-clang-asan", 3)], durationWarningFactor: 0);

        Assert.All(report.Lines, line => Assert.False(line.TestCountDiffers));
    }

    /// <summary>
    /// A leg of another project runs another suite, so its count is never held against this one's:
    /// pooled with them, a monorepo's small tool project was marked beside a large application.
    /// </summary>
    [Fact]
    public void LegsOfDifferentProjects_AreNeverComparedByTheirCounts()
    {
        var report = LedgerReport.From(
        [
            Counted("app-debug", 2237),
            Counted("app-release", 2237),
            Counted("app-asan", 2237),
            Counted("tools-debug", 5, project: "tools"),
        ],
        durationWarningFactor: 0);

        Assert.All(report.Lines, line => Assert.False(line.TestCountDiffers));
    }

    /// <summary>
    /// A leg whose test settings name a set of their own - a platform's own tests - is compared only
    /// with the legs naming that set, and the rest only with the project's shared set: a Windows-only
    /// test marks nothing, and a Windows leg that dropped tests from the Windows set still is. Names
    /// compare ignoring case, as configuration keys do.
    /// </summary>
    [Fact]
    public void ALegNamingItsOwnTestSet_IsComparedOnlyWithTheLegsNamingIt()
    {
        var report = LedgerReport.From(
        [
            Counted("linux-debug", 2237),
            Counted("linux-release", 2237),
            Counted("macos-debug", 2237, project: "App"),
            Counted("windows-debug", 2238, testSet: "windows"),
            Counted("windows-release", 2238, testSet: "Windows"),
            Counted("windows-asan", 5, testSet: "windows"),
        ],
        durationWarningFactor: 0);

        var marked = Assert.Single(report.Lines, line => line.TestCountDiffers);

        Assert.Equal("windows-asan", marked.Leg);
        Assert.Equal("it ran 5 test(s), where 2 other leg(s) ran 2238", marked.TestCountNote);
    }

    /// <summary>A count whose leg resolves no project belongs to no suite, and is compared with nothing.</summary>
    [Fact]
    public void ALegWithNoProject_IsComparedWithNothing()
    {
        var report = LedgerReport.From(
            [Counted("a", 412, project: null), Counted("b", 412, project: null), Counted("c", 3, project: null)],
            durationWarningFactor: 0);

        Assert.All(report.Lines, line => Assert.False(line.TestCountDiffers));
    }

    /// <summary>
    /// A count that stands apart is its own part of the leg's line, labelled as that, beside a timing
    /// mark rather than under it; and its own fields in --json, with what it belongs to, so a script
    /// never has to pick it out of the timing notes.
    /// </summary>
    [Fact]
    public void ACountThatStandsApart_IsItsOwnPartOfTheLine_AndItsOwnFieldsInJson()
    {
        var report = LedgerReport.From(
        [
            Counted("win-msvc-release", 412) with { Phases = [Phase("test", 10)] },
            Counted("linux-gcc-release", 412) with { Phases = [Phase("test", 10)] },
            Counted("wsl-clang-asan", 3, testSet: null) with { Phases = [Phase("test", 100)] },
        ],
        durationWarningFactor: 3.0);

        var row = Assert.Single(report.Render(), line => line.StartsWith("wsl-clang-asan", StringComparison.Ordinal));

        Assert.EndsWith(
            "3 tests; test count differs: it ran 3 test(s), where 2 other leg(s) ran 412; timings suspect: test took 1m40s against 10s on sibling legs",
            row,
            StringComparison.Ordinal);

        using var document = JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToDictionary(leg => leg.GetProperty("leg").GetString()!);
        var marked = legs["wsl-clang-asan"];

        Assert.True(marked.GetProperty("testCountDiffers").GetBoolean());
        Assert.Equal("it ran 3 test(s), where 2 other leg(s) ran 412", marked.GetProperty("testCountNote").GetString());
        Assert.Equal("app", marked.GetProperty("project").GetString());
        Assert.False(marked.TryGetProperty("testSet", out _));
        Assert.Equal(["test took 1m40s against 10s on sibling legs"], marked.GetProperty("timingNotes").EnumerateArray().Select(note => note.GetString()));
        Assert.False(legs["win-msvc-release"].GetProperty("testCountDiffers").GetBoolean());
        Assert.False(legs["win-msvc-release"].TryGetProperty("testCountNote", out _));
    }

    /// <summary>A passing leg of <paramref name="project"/> that ran <paramref name="count"/> tests of <paramref name="testSet"/>.</summary>
    private static LegEntry Counted(string leg, int count, string? project = "app", string? testSet = null)
        => Entry(leg, LegVerdict.Passed, TimeSpan.FromSeconds(10), string.Empty) with { TestCount = count, Project = project, TestSet = testSet };
}
