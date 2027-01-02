using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// The verdict vocabulary is a promise to whoever reads a gate: one word per outcome, one exit code
/// per word, and a fixed order when legs disagree. All three are pinned here, because a change to
/// any of them changes what a red build means without changing a single test that runs a leg.
/// </summary>
public sealed class LegVerdictTests
{
    [Fact]
    public void EveryVerdict_HasAName_AFailureFlag_AndAnExitCode()
    {
        foreach (var verdict in Enum.GetValues<LegVerdict>())
        {
            var info = Verdicts.Describe(verdict);

            Assert.False(string.IsNullOrWhiteSpace(info.Display), $"{verdict} has no display name");
            Assert.Equal(info.Display, info.Display.ToLowerInvariant());
            Assert.True(info.ExitCode >= 0, $"{verdict} has no exit code");
        }
    }

    [Fact]
    public void DisplayNames_AreTheOnesTheDocumentSpells()
    {
        // The table in docs/architecture.md, word for word. A verdict spelled two ways cannot be
        // grepped out of a gate's output.
        Assert.Equal("passed", Verdicts.Display(LegVerdict.Passed));
        Assert.Equal("failed", Verdicts.Display(LegVerdict.Failed));
        Assert.Equal("unwitnessed", Verdicts.Display(LegVerdict.Unwitnessed));
        Assert.Equal("inputs-moved", Verdicts.Display(LegVerdict.InputsMoved));
        Assert.Equal("unmeasured", Verdicts.Display(LegVerdict.Unmeasured));
        Assert.Equal("contended", Verdicts.Display(LegVerdict.Contended));
        Assert.Equal("skipped-not-selected", Verdicts.Display(LegVerdict.SkippedNotSelected));
        Assert.Equal("skipped-unavailable", Verdicts.Display(LegVerdict.SkippedUnavailable));
        Assert.Equal("skipped-tool-missing", Verdicts.Display(LegVerdict.SkippedToolMissing));
        Assert.Equal("refused-locked", Verdicts.Display(LegVerdict.RefusedLocked));
        Assert.Equal("log-held", Verdicts.Display(LegVerdict.LogHeld));
        Assert.Equal("not-admitted", Verdicts.Display(LegVerdict.NotAdmitted));
        Assert.Equal("poisoned", Verdicts.Display(LegVerdict.Poisoned));
        Assert.Equal("file-failed", Verdicts.Display(LegVerdict.FileFailed));
        Assert.Equal("stopped", Verdicts.Display(LegVerdict.Stopped));
        Assert.Equal("violated", Verdicts.Display(LegVerdict.Violated));
        Assert.Equal("survived", Verdicts.Display(LegVerdict.Survived));
        Assert.Equal("unattributed", Verdicts.Display(LegVerdict.Unattributed));
    }

    [Fact]
    public void Precedence_IsTheOrderTheDocumentGives()
    {
        LegVerdict[] fundamentalFirst =
        [
            LegVerdict.Poisoned,
            LegVerdict.FileFailed,
            LegVerdict.Unmeasured,
            LegVerdict.InputsMoved,
            LegVerdict.Contended,
            LegVerdict.LogHeld,
            LegVerdict.RefusedLocked,
            LegVerdict.NotAdmitted,
            LegVerdict.Failed,
            LegVerdict.Violated,
            LegVerdict.Survived,
            LegVerdict.Unattributed,
            LegVerdict.Unwitnessed,
        ];

        for (var index = 1; index < fundamentalFirst.Length; index++)
        {
            Assert.True(
                Verdicts.Rank(fundamentalFirst[index - 1]) < Verdicts.Rank(fundamentalFirst[index]),
                $"{fundamentalFirst[index - 1]} must outrank {fundamentalFirst[index]}");
        }

        // A stopped build follows every failure, and comes before the legs that did no work, whose work never began, and
        // those that passed, since it reached no verdict of its own.
        Assert.All(fundamentalFirst, verdict => Assert.True(Verdicts.Rank(verdict) < Verdicts.Rank(LegVerdict.Stopped), $"{verdict} must outrank stopped"));
        Assert.All(
            [LegVerdict.SkippedUnavailable, LegVerdict.SkippedToolMissing, LegVerdict.Passed, LegVerdict.SkippedNotSelected],
            verdict => Assert.True(Verdicts.Rank(LegVerdict.Stopped) < Verdicts.Rank(verdict), $"stopped must outrank {verdict}"));
    }

    [Fact]
    public void Worst_ReportsTheMoreFundamentalVerdict()
    {
        // A leg whose inputs moved is not reported as failed even if its tests failed, because what
        // failed was a tree that never existed.
        Assert.Equal(LegVerdict.InputsMoved, Verdicts.Worst([LegVerdict.Passed, LegVerdict.Failed, LegVerdict.InputsMoved]));
        Assert.Equal(LegVerdict.Poisoned, Verdicts.Worst([LegVerdict.Unmeasured, LegVerdict.Poisoned]));

        // The harness that could not carry a leg for a file it met decides the run over every leg whose code it does not say,
        // a failed one among them, and over none that the harness broke on.
        Assert.Equal(LegVerdict.FileFailed, Verdicts.Worst([LegVerdict.Failed, LegVerdict.FileFailed, LegVerdict.Unmeasured]));
        Assert.Equal(LegVerdict.Poisoned, Verdicts.Worst([LegVerdict.FileFailed, LegVerdict.Poisoned]));
        Assert.Equal(LegVerdict.Failed, Verdicts.Worst([LegVerdict.Unwitnessed, LegVerdict.Failed, LegVerdict.Passed]));
        Assert.Equal(LegVerdict.Passed, Verdicts.Worst([LegVerdict.Passed, LegVerdict.SkippedNotSelected]));
    }

    [Fact]
    public void ExitCodes_AreTheContractCommandsPromise()
    {
        Assert.Equal(HarnessExit.Success, Verdicts.ExitCodeFor(LegVerdict.Passed));
        Assert.Equal(HarnessExit.CommandFailed, Verdicts.ExitCodeFor(LegVerdict.Failed));
        Assert.Equal(HarnessExit.Refused, Verdicts.ExitCodeFor(LegVerdict.RefusedLocked));
        Assert.Equal(HarnessExit.InternalError, Verdicts.ExitCodeFor(LegVerdict.Poisoned));
        Assert.Equal(HarnessExit.FileFailed, Verdicts.ExitCodeFor(LegVerdict.FileFailed));

        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(LegVerdict.InputsMoved));
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(LegVerdict.Unmeasured));
        Assert.Equal(LegExit.Contended, Verdicts.ExitCodeFor(LegVerdict.Contended));
        Assert.Equal(LegExit.Unwitnessed, Verdicts.ExitCodeFor(LegVerdict.Unwitnessed));
        Assert.Equal(LegExit.LogHeld, Verdicts.ExitCodeFor(LegVerdict.LogHeld));
        Assert.Equal(LegExit.NotAdmitted, Verdicts.ExitCodeFor(LegVerdict.NotAdmitted));
        Assert.Equal(LegExit.Violated, Verdicts.ExitCodeFor(LegVerdict.Violated));
        Assert.Equal(LegExit.Survived, Verdicts.ExitCodeFor(LegVerdict.Survived));
        Assert.Equal(LegExit.Unattributed, Verdicts.ExitCodeFor(LegVerdict.Unattributed));

        // A warning is not a failure - a switched-off machine is normal - and nor is a stopped build,
        // but a run whose worst verdict is one of them is incomplete, never a pass. A leg nobody asked
        // for is an answer, not a gap.
        Assert.Equal(HarnessExit.Incomplete, Verdicts.ExitCodeFor(LegVerdict.SkippedUnavailable));
        Assert.Equal(HarnessExit.Incomplete, Verdicts.ExitCodeFor(LegVerdict.SkippedToolMissing));
        Assert.Equal(HarnessExit.Incomplete, Verdicts.ExitCodeFor(LegVerdict.Stopped));
        Assert.Equal(HarnessExit.Success, Verdicts.ExitCodeFor(LegVerdict.SkippedNotSelected));
    }

    /// <summary>
    /// The worst verdict decides a run's exit code where something failed, and names it in the run's closing line either
    /// way, so every failure outranks every verdict that is none, and every verdict a leg reaches without one of its own
    /// outranks every one it reaches that is neither: otherwise a run where something failed would exit as a pass, or
    /// close naming a pass when it is incomplete.
    /// </summary>
    [Fact]
    public void EveryFailure_OutranksTheRest_AndEveryLegWithoutAVerdict_OutranksAPass()
    {
        var verdicts = Enum.GetValues<LegVerdict>();
        var failures = verdicts.Where(Verdicts.IsFailure).ToList();
        var reachedNone = verdicts.Where(Verdicts.ReachedNone).ToList();
        var reached = verdicts.Where(verdict => !Verdicts.IsFailure(verdict) && !Verdicts.ReachedNone(verdict)).ToList();

        Assert.All(failures, failure => Assert.All(
            verdicts.Except(failures),
            other => Assert.True(Verdicts.Rank(failure) < Verdicts.Rank(other), $"{failure} must outrank {other}")));
        Assert.All(reachedNone, none => Assert.All(
            reached,
            other => Assert.True(Verdicts.Rank(none) < Verdicts.Rank(other), $"{none} must outrank {other}")));
    }

    /// <summary>
    /// The codes a mutation arm's verdicts exit with are the ones docs/architecture.md and help map a mutation
    /// harness's own exit codes onto, and a repository moving its sweep to check-mutations adapts its callers to them:
    /// renumbered here, every such caller would read another verdict than the one reported.
    /// </summary>
    [Fact]
    public void MutationCodes_AreTheOnesTheDocumentMapsOnto()
    {
        Assert.Equal(1, LegExit.Violated);
        Assert.Equal(2, LegExit.Survived);
        Assert.Equal(8, LegExit.Unattributed);
    }

    [Fact]
    public void LegCodes_StayInsideThePerCommandRange()
    {
        // 1-9 belongs to a command's own contract. A leg code outside it would collide with a
        // shared meaning, and a leg code shared with another command's would mean two things.
        Assert.InRange(LegExit.InputsMoved, 1, 9);
        Assert.InRange(LegExit.Contended, 1, 9);
        Assert.InRange(LegExit.Unwitnessed, 1, 9);
        Assert.InRange(LegExit.LogHeld, 1, 9);
        Assert.InRange(LegExit.NotAdmitted, 1, 9);
        Assert.InRange(LegExit.Violated, 1, 9);
        Assert.InRange(LegExit.Survived, 1, 9);
        Assert.InRange(LegExit.Unattributed, 1, 9);

        int[] codes =
        [
            LegExit.InputsMoved, LegExit.Contended, LegExit.Unwitnessed, LegExit.LogHeld, LegExit.NotAdmitted,
            LegExit.Violated, LegExit.Survived, LegExit.Unattributed,
        ];
        Assert.Equal(codes.Length, codes.Distinct().Count());

        // Each a command's own, but 3, unmeasured, which every command shares.
        foreach (var code in codes.Where(code => code != LegExit.InputsMoved))
        {
            Assert.Null(HarnessExit.Describe(code));
        }

        Assert.Equal(nameof(LegExit.InputsMoved), HarnessExit.Describe(LegExit.InputsMoved)?.Name);
    }

    [Fact]
    public void FailureFlags_MatchTheDocument()
    {
        foreach (var verdict in new[]
                 {
                     LegVerdict.Failed, LegVerdict.Unwitnessed, LegVerdict.InputsMoved, LegVerdict.Unmeasured,
                     LegVerdict.Contended, LegVerdict.RefusedLocked, LegVerdict.NotAdmitted, LegVerdict.LogHeld, LegVerdict.Poisoned,
                     LegVerdict.FileFailed, LegVerdict.Violated, LegVerdict.Survived, LegVerdict.Unattributed,
                 })
        {
            Assert.True(Verdicts.IsFailure(verdict), $"{verdict} counts as a failure");
        }

        foreach (var verdict in new[]
                 {
                     LegVerdict.Passed, LegVerdict.SkippedNotSelected, LegVerdict.SkippedUnavailable, LegVerdict.SkippedToolMissing,
                     LegVerdict.Stopped,
                 })
        {
            Assert.False(Verdicts.IsFailure(verdict), $"{verdict} does not count as a failure");
        }
    }

    /// <summary>
    /// A leg reached no verdict of its own where it did no work or its build was stopped from outside; every other
    /// verdict, a failure or a pass or a leg nobody asked for, is one.
    /// </summary>
    [Fact]
    public void ReachedNone_IsTheSkipsAndAStoppedBuild()
    {
        LegVerdict[] none = [LegVerdict.SkippedUnavailable, LegVerdict.SkippedToolMissing, LegVerdict.Stopped];

        Assert.All(Enum.GetValues<LegVerdict>(), verdict => Assert.Equal(none.Contains(verdict), Verdicts.ReachedNone(verdict)));
    }

    [Fact]
    public void ALegWithNoVerdict_IsPoisonedAndSaysWhich()
    {
        var reached = ReachedVerdict.OrPoisoned(null, "win-msvc-release");

        Assert.Equal(LegVerdict.Poisoned, reached.Verdict);
        Assert.Contains("win-msvc-release", reached.Detail, StringComparison.Ordinal);
        Assert.True(Verdicts.IsFailure(reached.Verdict), "a leg that vanishes must fail the run");
    }

    /// <summary>
    /// The verdict work that ended in a failure comes to is read in one place, for a leg and for every unit of a sweep:
    /// the verdict a refusal names, unmeasured where a phase's output could not be read back from its log, failed where
    /// the cause is one this build can name, a bare failure of a file - a full disk, a denied path, the system's abort of a
    /// call - file-failed in its own words, the verdict what it means (16, KnownCauses.Meaning) gives, exactly as the same
    /// failure said in that code is - and none where nobody named it, which is the caller's to say as poisoned. Red where a
    /// bare file failure is read apart from what it means, as a defect, or as the wrapped command's failure.
    /// </summary>
    [Fact]
    public void AFailure_ComesToTheVerdictItsCauseNames_AndToNoneWhereNobodyNamedIt()
    {
        Assert.Equal(
            ReachedVerdict.Of(LegVerdict.SkippedToolMissing, "ninja was not found"),
            Verdicts.ForFailure(new HarnessException(HarnessExit.ToolMissing, "ninja was not found")));
        Assert.Equal(
            ReachedVerdict.Of(LegVerdict.Unmeasured, PhaseOutputTests.Unread.Said),
            Verdicts.ForFailure(new PhaseOutputUnreadException("build.log", "it was written again since")));
        Assert.Equal(
            ReachedVerdict.Of(LegVerdict.Failed, "'bench' could not be started: Exec format error"),
            Verdicts.ForFailure(new DssHarness.Core.Processes.ProgramStartException("bench", "'bench' could not be started: Exec format error")));
        Assert.Null(Verdicts.ForFailure(new InvalidOperationException("the build directory vanished")));

        // What the harness asked the machine for itself and was not given is no finding about the code, whatever code a
        // command it ends exits with: git's answer, and the start of a program there was no room for. Both go by themselves, and a git not run for nobody was there is a person's.
        var roomless = new DssHarness.Core.Processes.ProgramStartException("git", "'git' could not be started: Resource temporarily unavailable", new System.ComponentModel.Win32Exception(OperatingSystem.IsWindows() ? 1455 : OperatingSystem.IsMacOS() ? 35 : 11));

        Assert.True(roomless.NoRoom);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, "Could not list the tree: fatal: index.lock") with { Mend = new EndMend(EndMendedBy.ItsOwnTime) }, Verdicts.ForFailure(DssHarness.Core.Git.GitFailure.Of("Could not list the tree: fatal: index.lock")));
        Assert.Equal(
            ReachedVerdict.Of(LegVerdict.FileFailed, "Could not list the tree: refused in '/w'") with { Mend = new EndMend(EndMendedBy.Person) },
            Verdicts.ForFailure(DssHarness.Core.Git.GitFailure.Of("Could not list the tree: refused in '/w'", met: new DssHarness.Core.Git.GitCommandResult(128, string.Empty, "refused in '/w'", TimedOut: false) { NotAsked = true })));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, roomless.Message) with { Mend = new EndMend(EndMendedBy.ItsOwnTime) }, Verdicts.ForFailure(roomless));
        Assert.Equal((HarnessExit.FileFailed, HarnessExit.ToolMissing), (KnownCauses.Meaning(DssHarness.Core.Git.GitFailure.Of("no answer")).ExitCode, KnownCauses.Meaning(roomless).ExitCode));

        // A program not for this machine starts no better later: the leg that started it failed.
        Assert.False(new DssHarness.Core.Processes.ProgramStartException("bench", "no", new System.ComponentModel.Win32Exception(OperatingSystem.IsWindows() ? 193 : 8)).NoRoom);

        Exception[] files = [new IOException("the disk went away"), new UnauthorizedAccessException("Access to the path is denied."), new OperationCanceledException("the system ended the read")];

        Assert.Equal(
            files.Select(file => (ReachedVerdict?)ReachedVerdict.Of(LegVerdict.FileFailed, file.Message)),
            files.Select(Verdicts.ForFailure));
        Assert.Equal(
            files.Select(file => Verdicts.ForFailure(new HarnessException(HarnessExit.FileFailed, file.Message))),
            files.Select(Verdicts.ForFailure));
    }

    /// <summary>
    /// Work whose inputs could not be watched comes to unmeasured, in the refusal's own words - that none of it was run,
    /// and why - and exits as a leg whose tree did not hold still does: the remedy is the machine's, never the code's,
    /// and it is no defect of this tool's.
    /// </summary>
    [Fact]
    public void WorkWhoseInputsCouldNotBeWatched_ComesToUnmeasured_SayingNoneOfItWasRun()
    {
        var reached = Verdicts.ForFailure(InputsUnwatchedException.BySystem(new IOException("the user limit on watches was reached")));

        Assert.Equal(
            ReachedVerdict.Of(
                LegVerdict.Unmeasured,
                "the inputs could not be watched, so none of this work was run: the user limit on watches was reached"),
            reached);
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(reached!.Verdict));
        Assert.Equal(3, LegExit.InputsMoved);
    }

    /// <summary>
    /// A leg whose copy could not be made for a file that is there and could not be read comes to unmeasured however its end
    /// is said: after the starts of its host that failed before it (HostRestarts.On), and beside what was met on the way out
    /// of it - never to the inputs-moved whose code it shares. Red where the verdict of an end said in other words is read by
    /// its code (Verdicts.ForFailure, by KnownCauses.FirstEnd).
    /// </summary>
    [Fact]
    public void AFileThatCouldNotBeRead_IsUnmeasured_HoweverTheEndIsSaid()
    {
        var unread = SyncRefusals.Unread("'a.c' could not be read in 'tree'", new UnauthorizedAccessException("Access to the path is denied."));
        var said = HostRestarts.None.Then("the host's DssHarness exited 70").On(unread)!;
        var beside = KnownCauses.BesideFailure(unread, new IOException("the copy's mark could not be taken away"));
        var both = HostRestarts.None.Then("the host's DssHarness exited 70").On(beside)!;

        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, $"{unread.Message} (retried once: the host's DssHarness exited 70)"), Verdicts.ForFailure(said));
        Assert.Equal(LegVerdict.Unmeasured, Verdicts.ForFailure(beside)!.Verdict);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, both.Message), Verdicts.ForFailure(both));
        Assert.Equal(LegVerdict.InputsMoved, Verdicts.ForFailure(HostRestarts.None.Then("the host's DssHarness exited 70").On(SyncRefusals.MovedAsRead("tree", "a.c", "went"))!)!.Verdict);
    }

    /// <summary>
    /// A leg whose child's output could be read no more comes to unmeasured however its end is said: by itself, said in the
    /// words of the work it ended, and beside what was met on the way out of it - never to the inputs-moved whose code it
    /// shares. Red where the verdict of such an end said in other words is read by its code (Verdicts.ForFailure, by
    /// KnownCauses.FirstEnd).
    /// </summary>
    [Fact]
    public void AChildWhoseOutputCouldBeReadNoMore_IsUnmeasured_HoweverTheEndIsSaid()
    {
        var unread = new DssHarness.Core.Processes.ChildOutputUnreadException("cmake", new IOException("the pipe is broken"), uncontained: null);
        var said = KnownCauses.InOtherWords(unread, why => $"the build ended: {why}");
        var beside = KnownCauses.BesideFailure(unread, new IOException("the disk is full"));

        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, unread.Message), Verdicts.ForFailure(unread));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, said.Message), Verdicts.ForFailure(said));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, KnownCauses.Then(unread.Message, "the disk is full")), Verdicts.ForFailure(beside));
        Assert.Equal(LegExit.InputsMoved, said.ExitCode);
    }

    /// <summary>
    /// An end kept beside a place met on the way out of the work, and that kept beside a failure of a file's met after it -
    /// each level an end kept beside what was met, none a defect - comes to what its first end comes to alone, by that end's
    /// own type, each thing met said after it in the order met; and the same kept beside a defect instead comes to none, the
    /// defect among them read as the one reader of several things met together reads it (KnownCauses.MeaningAmong), so the
    /// work is poisoned. Red where a level is read as the type it was raised together as, or where the end alone is read over
    /// a defect beside it (Verdicts.ForFailure).
    /// </summary>
    [Fact]
    public void AnEndKeptBesideAPlaceThenAFailure_ComesToItsFirstEndAlone_AndBesideADefect_ToNone()
    {
        var slot = new ProcessSlotRefusedException("native", "build", "not admitted after 1 minute(s)");
        var untold = new DssHarness.Core.FileSystem.UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var full = new IOException("There is not enough space on the disk.");
        var placed = KnownCauses.BesideFailure(slot, untold);

        Assert.Equal(
            ReachedVerdict.Of(LegVerdict.NotAdmitted, KnownCauses.Then(KnownCauses.Then(slot.Message, KnownCauses.Words(untold)), KnownCauses.Words(full))),
            Verdicts.ForFailure(KnownCauses.BesideFailure(placed, full)));
        Assert.Null(Verdicts.ForFailure(KnownCauses.BesideFailure(placed, new InvalidOperationException("the holds' record was disposed."))));
    }

    /// <summary>
    /// Every end the verdicts name by its type alone (Verdicts.ByTheirType) comes to that verdict, and means the same to the
    /// one reading of what an end means (KnownCauses.Meaning, and the one reader of several met together alone): no defect,
    /// the code its verdict ends a run in, its own words - one table for both, so a leg's end met beside a place is never
    /// read as a defect. Red where Meaning lacks an arm for one of them, or the table names one these samples miss.
    /// </summary>
    [Fact]
    public void EveryEndTheVerdictsNameByItsType_MeansItsVerdictAlone_NeverADefect()
    {
        Exception[] ends =
        [
            new ProcessSlotRefusedException("native", "build", "not admitted after 1 minute(s)"),
            new PhaseOutputUnreadException("build.log", "it was written again since"),
            InputsUnwatchedException.BySystem(new IOException("the system's limit on watches was reached")),
            new DssHarness.Core.Processes.ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null),
        ];

        Assert.Equal(Verdicts.ByTheirType.Select(named => named.End), ends.Select(end => end.GetType()));
        Assert.Equal(
            [LegVerdict.NotAdmitted, LegVerdict.Unmeasured, LegVerdict.Unmeasured, LegVerdict.Unmeasured],
            ends.Select(end => Verdicts.ForFailure(end)!.Verdict));
        Assert.All(ends, end =>
        {
            var meant = new KnownCauses.MeaningOf(Verdicts.ExitCodeFor(Verdicts.ForFailure(end)!.Verdict), end.Message, Defect: false);

            Assert.Equal(meant, KnownCauses.Meaning(end));
            Assert.Equal(meant, KnownCauses.MeaningAmong(end));
        });
    }

    /// <summary>
    /// A failure of a file the harness met as a leg's work ran, said in a file failure's own code (16) - in other words, or a
    /// refusal of this tool's carrying that code - is the leg file-failed, whose code is that code: the run it decides exits
    /// as a command such a failure ends does, never 20, which is the wrapped command's failing alone (failed), nor 70 as a
    /// defect of this tool's (Verdicts.ForRefusal, the one reading of the verdict a code gives). Red where a file failure's
    /// code reads as the wrapped command's failure, or as a defect, on a leg's line.
    /// </summary>
    [Fact]
    public void AFileFailureALegsWorkMet_InItsOwnCode_IsTheLegFileFailed_ItsCodeSixteen()
    {
        var full = new IOException("the disk is full");
        var said = KnownCauses.InOtherWords(full, why => $"the build ended: {why}");
        var together = KnownCauses.Together([full, new IOException("the pipe is broken")]);

        Assert.Equal(HarnessExit.FileFailed, said.ExitCode);
        Assert.Equal(
            (LegVerdict.FileFailed, LegVerdict.Failed),
            (Verdicts.ForRefusal(HarnessExit.FileFailed), Verdicts.ForRefusal(HarnessExit.CommandFailed)));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.FileFailed, said.Message), Verdicts.ForFailure(said));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.FileFailed, together.Message), Verdicts.ForFailure(new HarnessException(HarnessExit.FileFailed, together.Message)));
        Assert.Equal(HarnessExit.FileFailed, Verdicts.ExitCodeFor(Verdicts.ForFailure(full)!.Verdict));
    }

    [Fact]
    public void ARefusal_KeepsTheMeaningItWasRaisedWith()
    {
        // A host that is switched off is not a defect in the harness, and reporting it as poisoned
        // would send the reader looking for one.
        Assert.Equal(LegVerdict.SkippedUnavailable, Verdicts.ForRefusal(HarnessExit.HostUnavailable));
        Assert.Equal(LegVerdict.SkippedToolMissing, Verdicts.ForRefusal(HarnessExit.ToolMissing));
        Assert.Equal(LegVerdict.LogHeld, Verdicts.ForRefusal(LegExit.LogHeld));
        Assert.Equal(LegVerdict.NotAdmitted, Verdicts.ForRefusal(LegExit.NotAdmitted));
        Assert.Equal(LegVerdict.Poisoned, Verdicts.ForRefusal(HarnessExit.InternalError));
    }

    /// <summary>
    /// A refusal never names what only a sweep's judge decides: a program a host ran that exited 1, 2 or 8 - as any
    /// program may - refuses with that code, and is no arm that was violated, survived or went unattributed. Whatever
    /// code a refusal carries, the verdict it gives is one a build, a test or a run can reach.
    /// </summary>
    [Fact]
    public void ARefusal_NeverNamesWhatOnlyASweepsJudgeDecides()
    {
        Assert.All(
            Verdicts.All.Where(info => info.OfASweep),
            info => Assert.Equal(LegVerdict.Poisoned, Verdicts.ForRefusal(info.ExitCode)));
        Assert.All(
            Enumerable.Range(0, 256),
            code => Assert.False(Verdicts.All.Single(info => info.Verdict == Verdicts.ForRefusal(code)).OfASweep, $"a refusal carrying {code} names a sweep's verdict"));
        Assert.Equal(
            ReachedVerdict.Of(LegVerdict.Poisoned, "pi: 'manifest' exited 1"),
            Verdicts.ForFailure(new HarnessException(LegExit.Violated, "pi: 'manifest' exited 1")));
    }

    /// <summary>
    /// What a removal of several copies ends in is one rule (<see cref="Verdicts.OfARemoval"/>): the verdict the verdicts
    /// rank first among each copy left's - and stopped where the removal was interrupted - and of the copies of that kind
    /// the highest code, the first given where two carry it; a stop, by a copy a stop left or by the interruption alone,
    /// ends in the stopped verdict's code (21), never 130; nothing left and nothing stopped passed, with no code and no copy.
    /// Red where the highest code is read across kinds, a tie keeps the later copy, or a stop ends in a code of its own.
    /// </summary>
    [Fact]
    public void ARemovalOfSeveralCopies_EndsInTheCopyOfTheKindRankedFirst_TheHighestCodeAmongThem()
    {
        var stopped = Verdicts.ExitCodeFor(LegVerdict.Stopped);

        Assert.Equal(
            [
                new RemovalEnd(LegVerdict.Passed, null, null),
                new RemovalEnd(LegVerdict.FileFailed, HarnessExit.FileFailed, 1),
                new RemovalEnd(LegVerdict.RefusedLocked, HarnessExit.Refused, 0),
                new RemovalEnd(LegVerdict.Failed, HarnessExit.CommandFailed, 1),
                new RemovalEnd(LegVerdict.FileFailed, HarnessExit.FileFailed, 0),
                new RemovalEnd(LegVerdict.Stopped, stopped, 0),
                new RemovalEnd(LegVerdict.Stopped, stopped, null),
                new RemovalEnd(LegVerdict.Failed, HarnessExit.CommandFailed, 0),
            ],
            new (IReadOnlyList<(LegVerdict Verdict, int ExitCode)> Left, bool Interrupted)[]
            {
                ([], false),
                ([(LegVerdict.Failed, HarnessExit.CommandFailed), (LegVerdict.FileFailed, HarnessExit.FileFailed)], false),
                ([(LegVerdict.RefusedLocked, HarnessExit.Refused), (LegVerdict.SkippedUnavailable, HarnessExit.HostUnavailable)], false),
                ([(LegVerdict.Failed, HarnessExit.Refused), (LegVerdict.Failed, HarnessExit.CommandFailed)], false),
                ([(LegVerdict.FileFailed, HarnessExit.FileFailed), (LegVerdict.FileFailed, HarnessExit.FileFailed)], false),
                ([(LegVerdict.Stopped, HarnessExit.Cancelled)], false),
                ([], true),
                ([(LegVerdict.Failed, HarnessExit.CommandFailed)], true),
            }.Select(removal => Verdicts.OfARemoval(removal.Left, removal.Interrupted)));
    }

    /// <summary>
    /// The code a copy, or a family of copies, was left not removed with comes to one verdict, by one map
    /// (<see cref="Verdicts.OfACopyLeft"/>), every removal's: a stop - 130, or the stopped verdict's 21 - stopped; a refusal
    /// (13, 12, 10) failed, which waiting never ends, never refused-locked - a hold is typed where it is met; a file the
    /// harness met file-failed; a program it ran failed; a host it could not reach skipped-unavailable; a defect's code
    /// poisoned. Red where a refusal's code is read as a hold or a defect, or a stop as a defect.
    /// </summary>
    [Fact]
    public void ACodeACopyWasLeftWith_ComesToOneVerdict_ARefusalFailed_AStopStopped()
    {
        Assert.Equal(
            [
                LegVerdict.Stopped, LegVerdict.Stopped, LegVerdict.Failed, LegVerdict.Failed, LegVerdict.Failed,
                LegVerdict.FileFailed, LegVerdict.Failed, LegVerdict.SkippedUnavailable, LegVerdict.Poisoned,
            ],
            new[]
            {
                HarnessExit.Cancelled, HarnessExit.Incomplete, HarnessExit.Refused, HarnessExit.ConfigInvalid, HarnessExit.UsageError,
                HarnessExit.FileFailed, HarnessExit.CommandFailed, HarnessExit.HostUnavailable, HarnessExit.InternalError,
            }.Select(Verdicts.OfACopyLeft));
    }
}
