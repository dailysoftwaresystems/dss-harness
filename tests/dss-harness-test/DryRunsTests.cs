using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// The one rule of what a dry run of fold-agent, delete-agent, refresh-agent or rebase-agent exits with: what its --apply,
/// given the same arguments, would exit with at that moment. One function decides it; these hold it to its table.
/// </summary>
public sealed class DryRunsTests
{
    /// <summary>A dry run with nothing in its way is the outcome its verb composed, the same object, exit 0.</summary>
    [Fact]
    public void ASoundDryRunWithNothingInItsWay_IsTheOutcomeItComposed()
    {
        var planned = CommandOutcome.Ok("dry run: folding agent 'ag' of 'o1' writes 2 path(s) into the main tree; pass --apply to write them", ["  a line"]);

        var outcome = DryRuns.Answer(planned, RequestStanding.Sound, holders: null, begins: true).Outcome;

        Assert.Same(planned, outcome);
    }

    /// <summary>
    /// A dry run whose rows need a consent nobody gave is refused - exit 13, as its --apply is - with the same words and
    /// the same lines, the command it names among them: what changes is the code, not anything it printed.
    /// </summary>
    [Fact]
    public void ADryRunThatNeedsAConsent_IsRefusedWithTheSameWordsAndLines()
    {
        var planned = CommandOutcome.Ok(
            "dry run: folding agent 'ag' of 'o1' writes 1 path(s) into the main tree and applies 1 row(s); 1 cell(s) of its rows do not keep their stored text "
            + "word for word: the line 'to write them:' above is the command that does it",
            ["  a line", "to write them: 'dssharness fold-agent o1 ag --apply --accept-lost D-X-Y:closing'"]);

        var outcome = DryRuns.Answer(planned, RequestStanding.NeedsConsent, holders: null, begins: true).Outcome;

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(planned.Message, outcome.Message);
        Assert.Equal(planned.Details, outcome.Details);
    }

    /// <summary>
    /// A dry run whose request is refused, and one whose verb could not read what it weighs, answer as they composed where
    /// nothing its --apply's hold meets comes first: the refusal with its code, the failure with its own - a closed agent's
    /// husk among them, exit 21, as every --apply of it is.
    /// </summary>
    [Fact]
    public void ADryRunRefusedOrUnreadable_IsTheOutcomeItComposed_WithItsOwnCode()
    {
        var refused = CommandOutcome.Refused("the refusal", ["  a line"]);
        var unreadable = CommandOutcome.Failed(HarnessExit.CommandFailed, "the failure");
        var husk = CommandOutcome.Failed(HarnessExit.Incomplete, "dry run: ...; --apply keeps its evidence again and cannot finish the removal: ...");

        Assert.Same(refused, DryRuns.Answer(refused, RequestStanding.Refused, holders: null, begins: true).Outcome);
        Assert.Same(unreadable, DryRuns.Answer(unreadable, null, holders: null, begins: true).Outcome);
        Assert.Same(husk, DryRuns.Answer(husk, RequestStanding.Refused, holders: null, begins: true).Outcome);
    }

    /// <summary>
    /// How a request stands whose verb met an outcome rather than a plan - a dry run's measure, or an --apply answered, by
    /// the one rule of both: one that went through is sound; a refusal or a usage error is a request put right; anything a
    /// command meets only by failing is nothing the request could correct. Red where an --apply's standing is a rule of
    /// its own, and a dry run's says nothing of one that went through.
    /// </summary>
    [Fact]
    public void StandingOf_WhatWentThroughIsSound_RefusedAndUsageErrorsAreRefused_AndFailuresAreNothing()
    {
        Assert.Equal(RequestStanding.Sound, DryRuns.StandingOf(CommandOutcome.Ok("done")));
        Assert.Equal(RequestStanding.Refused, DryRuns.StandingOf(CommandOutcome.Refused("no")));
        Assert.Equal(RequestStanding.Refused, DryRuns.StandingOf(CommandOutcome.Usage("no")));
        Assert.Null(DryRuns.StandingOf(CommandOutcome.Failed(HarnessExit.CommandFailed, "no")));
        Assert.Null(DryRuns.StandingOf(CommandOutcome.Failed(HarnessExit.Incomplete, "no")));
    }

    /// <summary>
    /// The refusal a run in the way makes says why it ended as it did, where its code and its lines cannot say: a lock
    /// held, the one kind a caller waits out rather than puts right. No other answer does - not a sound one, not one
    /// that wants a consent, not a holder of copies only, which leaves a deletion unfinished rather than refusing it - save
    /// one that writes nothing before its removal, which that holder refuses, and waiting answers.
    /// </summary>
    [Fact]
    public void TheRefusalARunMakes_CarriesALockHeld_NoOtherAnswerCarriesOne()
    {
        var planned = CommandOutcome.Ok("dry run: folding agent 'ag' of 'o1' writes 2 path(s) into the main tree", ["  a line"]);
        var consent = CommandOutcome.Ok(
            "dry run: folding agent 'ag' of 'o1' writes 1 path(s) into the main tree and applies 1 row(s); 1 cell(s) of its rows do not keep their stored text "
            + "word for word: the line 'to write them:' above is the command that does it",
            ["  a line", "to write them: 'dssharness fold-agent o1 ag --apply --accept-lost D-X-Y:closing'"]);

        Assert.Equal(OutcomeCause.LockHeld, DryRuns.Answer(planned, RequestStanding.Sound, ATreeHeld(), begins: true).Outcome.Cause);
        Assert.Equal(OutcomeCause.None, DryRuns.Answer(planned, RequestStanding.Sound, holders: null, begins: true).Outcome.Cause);
        Assert.Equal(OutcomeCause.None, DryRuns.Answer(consent, RequestStanding.NeedsConsent, holders: null, begins: true).Outcome.Cause);
        Assert.Equal(OutcomeCause.None, DryRuns.Answer(planned, RequestStanding.Sound, ACopyHeld(), begins: true).Outcome.Cause);
        Assert.Equal(OutcomeCause.LockHeld, DryRuns.Answer(planned, RequestStanding.Sound, ACopyHeld(), begins: false).Outcome.Cause);
    }

    /// <summary>A run holding a tree the --apply takes, as the lock names it, with where its leg stands said.</summary>
    private static TreeHeld ATreeHeld()
    {
        var entry = new LockEntry("local", @"C:\src\repo\.worktrees\o\a", LockScope.TreeExclusive, new LockHolder("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture), "test"));

        return new([TreeHolder.Named(copy: false, entry, HolderStanding.NoSlot, ahead: null, said: "said")], null, null, KeptCopiesAsked.None);
    }

    /// <summary>A run holding only a copy a deletion removes, as the lock names it.</summary>
    private static TreeHeld ACopyHeld()
    {
        var entry = new LockEntry("wsl:Ubuntu", "/home/u/repo--wt/o--a", LockScope.TreeExclusive, new LockHolder("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture), "test"));

        return new([TreeHolder.Named(copy: true, entry, HolderStanding.OnHost, ahead: null, said: "said")], null, null, KeptCopiesAsked.None);
    }

    /// <summary>A line saying the copies kept in a worktree could not be looked for: what the removal cannot take as it stands.</summary>
    private static KeptCopyLine Unlooked() => KeptCopyLine.Stopping("the leg copies kept in it could not be removed: the disk would not say", HarnessExit.FileFailed);

    /// <summary>Where the removal of the copies kept in a worktree ends over a disk that would not say what is there: 16, no place.</summary>
    private static KeptCopiesEnd DiskEnd() => KeptCopiesEnd.Coded(HarnessExit.FileFailed);

    /// <summary>
    /// The lines the copies kept in a worktree say decide the code by what each is, never by being said: a directory no
    /// sync made, which goes with the worktree, holds nothing - the dry run is the outcome its verb composed - while a
    /// copy a run or a sweep holds, named on its family's own line, leaves the removal unfinished, exit 21, whose ending
    /// points at that line and at no <c>held now:</c> line.
    /// </summary>
    [Fact]
    public void KeptCopyLinesHoldNothingButACopyARunOrASweepHolds()
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds 12 path(s), removes 0 and applies 3 row(s)", ["  a line"]);
        var somebodys = KeptCopyLine.Said(@"left 'C:\src\repo\.worktrees\o\a\.legs\357e24c', named as a leg copy kept in it: nothing says the harness made it");
        var held = KeptCopyLine.Held(
            @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1",
            @"left the mutation worker 'C:\src\repo\.worktrees\o\a\.m\357e24cw-1' kept in it: a sweep still running holds it: pid 4242");

        var said = new TreeHeld([], null, null, KeptCopiesAsked.Of([somebodys], [], ends: null));
        var holding = new TreeHeld([TreeHolder.OfKeptCopy(held, entry: null, standing: null, ahead: null)], null, null, KeptCopiesAsked.Of([somebodys, held], [], ends: null));

        Assert.False(said.HoldsCopies);
        Assert.False(said.HoldsOnlyCopies);
        Assert.Same(planned, DryRuns.Answer(planned, RequestStanding.Sound, said, begins: true).Outcome);
        Assert.Equal(RequestStanding.Sound, DryRuns.Answer(planned, RequestStanding.Sound, said, begins: true).Standing);
        Assert.True(holding.HoldsOnlyCopies);

        var unfinished = DryRuns.Answer(planned, RequestStanding.Sound, holding, begins: true).Outcome;

        Assert.Equal(HarnessExit.Incomplete, unfinished.ExitCode);
        Assert.Equal($"{planned.Message}, {TreeHolders.RemovalHeld}", unfinished.Message);
        Assert.DoesNotContain("held now:", TreeHolders.RemovalHeld, StringComparison.Ordinal);
        Assert.Contains("named above with what holds it", TreeHolders.RemovalHeld, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a copy was left as is weighed in one place, the removal's verdict on it, and the line a deletion says of it
    /// follows that verdict: held, a copy a run or a sweep holds, with what its claim records of the holder; not removed,
    /// what the removal cannot take as it stands; somebody's, only said. Every value is weighed, and one this build does
    /// not know is refused there and by the line alike - never read as only said.
    /// </summary>
    [Fact]
    public void WhatACopyWasLeftAs_IsWeighedInOnePlace_AndAValueThisBuildDoesNotKnowIsRefused()
    {
        var path = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";
        var claim = new LogOwner("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture));

        foreach (var left in Enum.GetValues<WorkerLeftAs>())
        {
            _ = new WorkerLeft(path, "why", left, Code: left == WorkerLeftAs.NotRemoved ? HarnessExit.FileFailed : null).Verdict;
        }

        const string Again = "'dssharness delete-worktree o/a'";
        var held = KeptCopyLine.Left(new WorkerLeft(path, "why.", WorkerLeftAs.Held, claim), Again);
        var stopping = KeptCopyLine.Left(new WorkerLeft(path, "why.", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed), Again);
        var said = KeptCopyLine.Left(new WorkerLeft(path, "why.", WorkerLeftAs.Somebodys), Again);

        Assert.Equal((path, false, claim), (held.Told.HeldPath, held.Told.Stops, held.Told.Claim));
        Assert.Equal($"left the mutation worker '{path}' kept in it: why; {Again} removes it once nothing holds it", held.Told.Line);
        Assert.Equal((null, true), (stopping.Told.HeldPath, stopping.Told.Stops));
        Assert.Equal($"left the mutation worker '{path}' kept in it: why; {Again} removes it once nothing stops it", stopping.Told.Line);
        Assert.Equal((null, false), (said.Told.HeldPath, said.Told.Stops));
        Assert.Equal($"left '{path}', named as a mutation worker kept in it: why", said.Told.Line);
        Assert.Equal($"the mutation worker '{path}' kept in it went with it, forced: why", held.WentWithIt);
        Assert.Equal($"the mutation worker '{path}' kept in it went with it, forced: why", stopping.WentWithIt);
        Assert.Equal($"'{path}', named as a mutation worker though nothing says the harness made it, went with it", said.WentWithIt);

        var unknown = new WorkerLeft(path, "why", (WorkerLeftAs)99);

        Assert.Throws<ArgumentOutOfRangeException>(() => unknown.Verdict);
        Assert.Throws<ArgumentOutOfRangeException>(() => KeptCopyLine.Left(unknown, Again));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkersRemoval([], [unknown]).Verdict);
    }

    /// <summary>
    /// A copy left not removed is weighed in the verdict the code of what left it so comes to, by the one map of such a code
    /// (<see cref="Verdicts.OfACopyLeft"/>): a file the harness met file-failed (16), a program it ran failed (20), a stop
    /// that left it part way stopped (130, or the stopped verdict's 21), a host it could not reach skipped-unavailable (15),
    /// a refusal - a marker that does not hold what the harness writes (13), a configuration or a command line refused (12,
    /// 10) - failed, which waiting never ends, and a defect's code poisoned; every one of them said by the line that stops the
    /// removal, in its family's words. Among several left, a file-failed one ranks before one held, so it is the one kept,
    /// and its code the removal's; one held ranks before a refusal's. Red where a copy not removed is weighed failed whatever
    /// left it so, or by a map of its own, or where its line is refused for a verdict it was not written for.
    /// </summary>
    [Fact]
    public void ACopyLeftNotRemoved_IsWeighedInTheVerdictItsCodeGives()
    {
        var path = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";
        var heldPath = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-2";
        var claim = new LogOwner("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture));
        const string Again = "'dssharness delete-worktree o/a'";
        WorkerLeft NotRemoved(int code) => new(path, "why.", WorkerLeftAs.NotRemoved, Code: code);
        int[] codes =
        [
            HarnessExit.FileFailed, HarnessExit.CommandFailed, HarnessExit.Cancelled, HarnessExit.Refused, HarnessExit.Incomplete,
            HarnessExit.HostUnavailable, HarnessExit.ConfigInvalid, HarnessExit.UsageError, HarnessExit.InternalError,
        ];

        Assert.Equal(
            [
                LegVerdict.FileFailed, LegVerdict.Failed, LegVerdict.Stopped, LegVerdict.Failed, LegVerdict.Stopped,
                LegVerdict.SkippedUnavailable, LegVerdict.Failed, LegVerdict.Failed, LegVerdict.Poisoned,
            ],
            codes.Select(code => NotRemoved(code).Verdict));

        // Whatever verdict its code comes to, a copy not removed is said as one the removal cannot take: never refused as
        // a verdict no line of it was written for.
        Assert.All(
            codes,
            code =>
            {
                var (told, _) = KeptCopyLine.Left(NotRemoved(code), Again);

                Assert.Equal(($"left the mutation worker '{path}' kept in it: why; {Again} removes it once nothing stops it", true), (told.Line, told.Stops));
                Assert.Equal($"a mutation worker kept in it could not be removed - '{path}': why", KeptCopyLine.Keeping(NotRemoved(code)));
            });

        var held = new WorkerLeft(heldPath, "held.", WorkerLeftAs.Held, claim);
        var fileFailed = new WorkersRemoval([], [held, NotRemoved(HarnessExit.FileFailed)]);
        var refused = new WorkersRemoval([], [NotRemoved(HarnessExit.Refused), held]);

        Assert.Equal((LegVerdict.FileFailed, path, (int?)HarnessExit.FileFailed), (fileFailed.Verdict, fileFailed.Kept!.Path, fileFailed.ExitCode));
        Assert.Equal((LegVerdict.RefusedLocked, heldPath, (int?)HarnessExit.Refused), (refused.Verdict, refused.Kept!.Path, refused.ExitCode));
    }

    /// <summary>
    /// What a claim records of the run holding a copy is carried only by a copy left held, which a claim holds: refused on
    /// one left otherwise, as it is made and as a host's answer is read - never carried, and never silently dropped.
    /// </summary>
    [Fact]
    public void AClaimIsCarriedOnlyByACopyLeftHeld_AsMadeAndAsAHostsAnswerIsRead()
    {
        var path = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";
        var claim = new LogOwner("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(claim, new WorkerLeft(path, "held", WorkerLeftAs.Held, claim).Claim);
        Assert.Throws<ArgumentException>(() => new WorkerLeft(path, "not removed", WorkerLeftAs.NotRemoved, claim));
        Assert.Throws<ArgumentException>(() => new WorkerLeft(path, "somebody's", WorkerLeftAs.Somebodys, claim));

        var answer = SyncServe.Answer(new SyncWorkersAnswer(new WorkersRemoval([], [new WorkerLeft(path, "held", WorkerLeftAs.Held, claim)])));

        Assert.Equal(claim, SyncServe.ReadAnswer<SyncWorkersAnswer>(answer)!.Workers.Left.Single().Claim);
        Assert.Contains("\"Held\"", answer, StringComparison.Ordinal);

        var refusal = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncWorkersAnswer>(answer.Replace("\"Held\"", "\"NotRemoved\"", StringComparison.Ordinal)));

        Assert.StartsWith("The far side answered in a shape this build cannot read: ", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every line said of a copy a removal left only to say - now, and once it went with its tree - calls it what its
    /// family calls one: a leg copy that nothing says the harness made went with its worktree as a leg copy, never as a
    /// mutation worker.
    /// </summary>
    [Fact]
    public void ACopyOnlySaid_IsCalledWhatItsFamilyCallsOne_OnceItWentWithItsTreeToo()
    {
        const string Again = "'dssharness delete-worktree o/a'";
        var legCopy = @"C:\src\repo\.worktrees\o\a\.legs\357e24c";
        var worker = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";

        var leg = KeptCopyLine.Left(new WorkerLeft(legCopy, "nothing says the harness made it.", WorkerLeftAs.Somebodys) { Copy = KeptCopy.Leg }, Again);
        var mutation = KeptCopyLine.Left(new WorkerLeft(worker, "nothing says the harness made it.", WorkerLeftAs.Somebodys), Again);

        Assert.Equal($"left '{legCopy}', named as a leg copy kept in it: nothing says the harness made it", leg.Told.Line);
        Assert.Equal($"'{legCopy}', named as a leg copy though nothing says the harness made it, went with it", leg.WentWithIt);
        Assert.Equal($"left '{worker}', named as a mutation worker kept in it: nothing says the harness made it", mutation.Told.Line);
        Assert.Equal($"'{worker}', named as a mutation worker though nothing says the harness made it, went with it", mutation.WentWithIt);
    }

    /// <summary>
    /// What keeps a tree from going, of a copy left in it, is worded in one place for every family and either tree - a
    /// worktree's refusal and a host's copy's line alike, by the removal's verdict on the copy: held, in use, naming it and
    /// why; not removed, what could not be removed, named; and a copy only said keeps nothing, so nothing is worded of it.
    /// </summary>
    [Fact]
    public void WhatKeepsATreeOfACopyLeftInIt_IsWordedInOnePlace_ForEveryFamily()
    {
        var legCopy = @"C:\src\repo\.worktrees\o\a\.legs\357e24c";
        var worker = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";

        Assert.Equal(
            $"a leg copy kept in it is in use - '{legCopy}': a run still running holds it: pid 7",
            KeptCopyLine.Keeping(new WorkerLeft(legCopy, "a run still running holds it: pid 7.", WorkerLeftAs.Held) { Copy = KeptCopy.Leg }));
        Assert.Equal("a run still running holds it: pid 7", KeptCopyLine.Keeping(new WorkerLeft(legCopy, "a run still running holds it: pid 7.", WorkerLeftAs.Held) { Copy = KeptCopy.Tree }));
        Assert.Equal(
            $"a mutation worker kept in it could not be removed - '{worker}': the disk would not let go",
            KeptCopyLine.Keeping(new WorkerLeft(worker, "the disk would not let go.", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed)));
        Assert.Equal(
            $"a mutation worker kept in it could not be removed - '{worker}' could not be removed whole",
            KeptCopyLine.Keeping(new WorkerLeft(worker, $"'{worker}' could not be removed whole.", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed)));
        Assert.Throws<ArgumentOutOfRangeException>(() => KeptCopyLine.Keeping(new WorkerLeft(legCopy, "yours", WorkerLeftAs.Somebodys)));
    }

    /// <summary>
    /// A copy left not removed carries the code of what left it so, and no other copy carries one: a file the system would
    /// not let go a file failure the harness met (16), a marker that does not hold what the harness writes refused (13) - so
    /// a removal of them ends a command in the code its kept copy carries (<see cref="WorkersRemoval.ExitCode"/>), never the
    /// failure (20) its verdict alone would give; one held refused - after one left for a file the harness met (16), which
    /// the verdicts rank first, and before a refusal's - a stop with none kept the stop's verdict's, nothing kept none. Among several left not removed, the highest code of them, whatever order they were found in - 16 over 13 -
    /// and the worker said is the one whose code it is. One left not removed with no code, or success, and one left
    /// otherwise with a code, are refused as made and as a host's answer is read; the code crosses from a host whole. Red
    /// where the removal's code is its verdict's, or the first found's.
    /// </summary>
    [Fact]
    public void ACopyLeftNotRemoved_CarriesTheCodeOfWhatLeftItSo_AndTheRemovalEndsInIt()
    {
        var path = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";
        var held = new WorkerLeft(path, "held", WorkerLeftAs.Held);
        var disk = new WorkerLeft(path, "the disk would not let go.", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed);
        var damaged = new WorkerLeft(path, "its marker cannot be read.", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused);
        var somebodys = new WorkerLeft(path, "yours", WorkerLeftAs.Somebodys);

        Assert.Equal(
            ((int?)HarnessExit.FileFailed, (int?)HarnessExit.Refused, (int?)HarnessExit.FileFailed, (int?)HarnessExit.Refused, (int?)null),
            (new WorkersRemoval([], [somebodys, disk]).ExitCode, new WorkersRemoval([], [damaged]).ExitCode, new WorkersRemoval([], [disk, held]).ExitCode, new WorkersRemoval([], [held, damaged]).ExitCode, new WorkersRemoval([], [somebodys]).ExitCode));
        Assert.Equal(
            ((int?)Verdicts.ExitCodeFor(LegVerdict.Stopped), (int?)null),
            (new WorkersRemoval([], [somebodys]) { Interrupted = true }.ExitCode, WorkersRemoval.None.ExitCode));
        Assert.Equal(
            ((int?)HarnessExit.FileFailed, (int?)HarnessExit.FileFailed),
            (new WorkersRemoval([], [damaged, disk]).ExitCode, new WorkersRemoval([], [disk, damaged]).ExitCode));
        Assert.Equal((disk, disk), (new WorkersRemoval([], [damaged, disk]).Kept, new WorkersRemoval([], [disk, damaged]).Kept));
        Assert.Equal(
            $"'{path}' was left not removed with no code of what left it so: one left not removed carries the code of a failure.",
            Assert.Throws<ArgumentException>(() => new WorkerLeft(path, "not removed", WorkerLeftAs.NotRemoved)).Message);
        Assert.Throws<ArgumentException>(() => new WorkerLeft(path, "not removed", WorkerLeftAs.NotRemoved, Code: HarnessExit.Success));
        Assert.Equal(
            $"A code is carried by '{path}', which was not left not removed: only a copy left not removed carries the code of what left it.",
            Assert.Throws<ArgumentException>(() => new WorkerLeft(path, "held", WorkerLeftAs.Held, Code: HarnessExit.FileFailed)).Message);

        var answer = SyncServe.Answer(new SyncWorkersAnswer(new WorkersRemoval([], [disk])));

        Assert.Equal(disk, SyncServe.ReadAnswer<SyncWorkersAnswer>(answer)!.Workers.Left.Single());
        Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncWorkersAnswer>(answer.Replace("\"NotRemoved\"", "\"Somebodys\"", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A copy found is what its own reading says of it - how it came to be, why its marker could not be read, what it holds, or,
    /// the copy itself gone, what is aside of it - and one that says otherwise is refused as made and as a host's answer is
    /// read, so no line says a copy one way and what its clean does with it another. Red where a copy found takes any reading.
    /// </summary>
    [Fact]
    public void ACopyFound_IsWhatItsOwnReadingSaysOfIt_AndOneThatSaysOtherwiseIsRefused()
    {
        const string path = "/home/pi/repo.worktree-lfprobe";

        static CopyMarkerRead Reading(CopyOrigin origin, long bytes) => new(origin) { Holds = new CopyHolding(Bytes: bytes) };

        var made = new HostCopyFound("lfprobe", path, CopyOrigin.Made, 1024);
        var unread = new HostCopyFound("lfprobe", path, CopyOrigin.Unreadable, 1024, HarnessExit.Refused, "it is damaged.");
        var unmeasured = new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.");
        var read = Reading(CopyOrigin.Made, 1000);
        var withAside = read with { Aside = new CopyAside(path + "-aside", Reading(CopyOrigin.Made, 24)) };
        var asideAlone = new CopyMarkerRead(Origin: null) { Aside = new CopyAside(path + "-aside", Reading(CopyOrigin.Made, 1024)) };

        foreach (var says in new[] { Reading(CopyOrigin.Made, 1024), withAside, asideAlone })
        {
            Assert.Same(says, (made with { Read = says }).Read);
        }

        Assert.NotNull((unread with { Read = new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.Refused, "it is damaged.") { Holds = new CopyHolding(Bytes: 1024) } }).Read);

        foreach (var (found, otherwise) in new[]
        {
            (made, read),
            (made, Reading(CopyOrigin.TakenOver, 1024)),
            (made, new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Unmeasured: unmeasured) }),
            (made, new CopyMarkerRead(Origin: null)),
            (unread, new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.FileFailed, "it is damaged.") { Holds = new CopyHolding(Bytes: 1024) }),
            (unread, new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.Refused, "it is held.") { Holds = new CopyHolding(Bytes: 1024) }),
        })
        {
            Assert.Equal(
                $"'{path}' was found as a copy its own reading says otherwise of: what is found of a copy is what its removal reads of it.",
                Assert.Throws<ArgumentException>(() => found with { Read = otherwise }).Message);
        }

        var answer = SyncServe.Answer(new SyncCopiesAnswer([made with { Read = withAside }]));

        Assert.Equal(withAside, SyncServe.ReadAnswer<SyncCopiesAnswer>(answer)!.Copies.Single().Read);
        Assert.StartsWith(
            $"The far side answered in a shape this build cannot read: '{path}' was found as a copy its own reading says otherwise of",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncCopiesAnswer>(answer.Replace("1000", "1001", StringComparison.Ordinal))).Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy found with a marker that cannot be read carries the code and the words of why, and no other copy carries either:
    /// one found so with no code, or success, or no words or empty ones, and one whose marker was read with a code or words,
    /// are refused as made and as a host's answer is read, by the one check of the pair a removal's answer is checked by
    /// too (<see cref="UnreadMarker.Of"/>), and none of what its marker says, the code or the words can be set on a copy of
    /// one - so no reader of a copy found checks it. Red where the copy found takes any code with any marker, or its words
    /// unchecked.
    /// </summary>
    [Fact]
    public void ACopyFoundWithAMarkerThatCannotBeRead_CarriesTheCodeOfWhy_AndNoOtherDoes()
    {
        var path = "/home/pi/repo.worktree-lfprobe";

        const string pair = "Why a copy's marker could not be read is given in the code of what kept it from being read and in words of why, both, the code never success and the words never empty.";
        var found = new HostCopyFound("lfprobe", path, CopyOrigin.Unreadable, 1024, HarnessExit.FileFailed, "held.");

        Assert.Equal((HarnessExit.FileFailed, "held."), (found.ProblemCode, found.Problem));
        Assert.Equal((null, null), (new HostCopyFound("lfprobe", path, CopyOrigin.Made, 1024).ProblemCode, new HostCopyFound("lfprobe", path, CopyOrigin.Made, 1024).Problem));
        Assert.Null(typeof(HostCopyFound).GetProperty(nameof(HostCopyFound.Origin))!.SetMethod);
        Assert.Null(typeof(HostCopyFound).GetProperty(nameof(HostCopyFound.ProblemCode))!.SetMethod);
        Assert.Null(typeof(HostCopyFound).GetProperty(nameof(HostCopyFound.Problem))!.SetMethod);
        Assert.Equal(
            $"'{path}' was found with a marker that cannot be read and no code of why: one found so carries the code of what kept its marker from being read.",
            Assert.Throws<ArgumentException>(() => new HostCopyFound("lfprobe", path, CopyOrigin.Unreadable, 1024)).Message);
        Assert.Equal(pair, Assert.Throws<ArgumentException>(() => new HostCopyFound("lfprobe", path, CopyOrigin.Unreadable, 1024, HarnessExit.Success, "held.")).Message);
        Assert.Equal(pair, Assert.Throws<ArgumentException>(() => new HostCopyFound("lfprobe", path, CopyOrigin.Unreadable, 1024, HarnessExit.FileFailed)).Message);
        Assert.Equal(pair, Assert.Throws<ArgumentException>(() => new HostCopyFound("lfprobe", path, CopyOrigin.Unreadable, 1024, HarnessExit.FileFailed, " ")).Message);
        Assert.Equal(
            $"Why its marker could not be read is carried by '{path}', whose marker was read: only a copy whose marker could not be read carries it.",
            Assert.Throws<ArgumentException>(() => new HostCopyFound("lfprobe", path, CopyOrigin.Made, 1024, HarnessExit.Refused)).Message);
        Assert.Equal(
            $"Why its marker could not be read is carried by '{path}', whose marker was read: only a copy whose marker could not be read carries it.",
            Assert.Throws<ArgumentException>(() => new HostCopyFound("lfprobe", path, CopyOrigin.Made, 1024, Problem: "held.")).Message);

        var unreadable = SyncServe.Answer(new SyncCopiesAnswer([found]));
        var made = SyncServe.Answer(new SyncCopiesAnswer([new HostCopyFound("lfprobe", path, CopyOrigin.Made, 1024)]));

        Assert.Equal((HarnessExit.FileFailed, "held."), (SyncServe.ReadAnswer<SyncCopiesAnswer>(unreadable)!.Copies.Single().ProblemCode, SyncServe.ReadAnswer<SyncCopiesAnswer>(unreadable)!.Copies.Single().Problem));
        Assert.StartsWith(
            $"The far side answered in a shape this build cannot read: {pair}",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncCopiesAnswer>(unreadable.Replace("\"held.\"", "\" \"", StringComparison.Ordinal))).Message,
            StringComparison.Ordinal);
        Assert.StartsWith(
            "The far side answered in a shape this build cannot read: Why its marker could not be read is carried by",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncCopiesAnswer>(unreadable.Replace("\"Unreadable\"", "\"Made\"", StringComparison.Ordinal))).Message,
            StringComparison.Ordinal);
        Assert.StartsWith(
            $"The far side answered in a shape this build cannot read: '{path}' was found with a marker that cannot be read and no code of why",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncCopiesAnswer>(made.Replace("\"Made\"", "\"Unreadable\"", StringComparison.Ordinal))).Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A claim on a copy left otherwise than held is refused however the copy left is made: neither what it was left as nor
    /// its claim can be set on a copy of one, so none ever carries a claim it was not left held with. The refusal says it
    /// in the tool's own words, as made and as a host's answer is read - never a member's name or a parameter's.
    /// </summary>
    [Fact]
    public void AClaimOnACopyNotLeftHeld_IsRefusedHoweverOneIsMade_InTheToolsOwnWords()
    {
        var path = @"C:\src\repo\.worktrees\o\a\.m\357e24cw-1";
        var claim = new LogOwner("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var said = $"A claim is carried by '{path}', which was not left held: only a copy left held is held by a claim.";

        Assert.Null(typeof(WorkerLeft).GetProperty(nameof(WorkerLeft.As))!.SetMethod);
        Assert.Null(typeof(WorkerLeft).GetProperty(nameof(WorkerLeft.Claim))!.SetMethod);
        Assert.Equal(said, Assert.Throws<ArgumentException>(() => new WorkerLeft(path, "not removed", WorkerLeftAs.NotRemoved, claim)).Message);

        var answer = SyncServe.Answer(new SyncWorkersAnswer(new WorkersRemoval([], [new WorkerLeft(path, "held", WorkerLeftAs.Held, claim)])))
            .Replace("\"Held\"", "\"Somebodys\"", StringComparison.Ordinal);

        Assert.Equal(
            $"The far side answered in a shape this build cannot read: {said}",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncWorkersAnswer>(answer)).Message);
    }

    /// <summary>
    /// <c>heldNow</c> says each standing a holder can have, and nothing only where none is known: a standing this build
    /// does not know is refused, never said as unknown.
    /// </summary>
    [Fact]
    public void HeldNowSaysEveryStanding_AndRefusesOneThisBuildDoesNotKnow()
    {
        var entry = new LockEntry("local", @"C:\src\repo\.worktrees\o\a", LockScope.TreeExclusive, new LockHolder("this-machine", 4242, "20261012-151500-ab12cd34", DateTimeOffset.Parse("2026-10-12T15:15:00Z", System.Globalization.CultureInfo.InvariantCulture), "test"));
        var planned = CommandOutcome.Ok("dry run: ...");

        string? Said(HolderStanding? standing)
            => System.Text.Json.Nodes.JsonNode.Parse(OrchestrationReports.Document(planned, new AgentVerbFacts(
                planned.ExitCode,
                planned.Message,
                Applied: false,
                RequestStanding.Sound,
                new TreeHeld([TreeHolder.Named(copy: false, entry, standing, ahead: null, said: "said")], null, null, KeptCopiesAsked.None),
                planned.Details ?? [],
                [],
                [])).Data[0])!["heldNow"]![0]!["standing"]?.GetValue<string>();

        Assert.Equal(["no-slot", "waiting", "holds-slot", "on-host"], Enum.GetValues<HolderStanding>().Select(standing => Said(standing)));
        Assert.Null(Said(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => Said((HolderStanding)99));
    }

    /// <summary>
    /// What is kept in a deletion's worktree that its removal cannot take as it stands decides a sound request only, and
    /// only below the rows that refuse its --apply before it reaches the removal: sound, the dry run is unfinished, exit 21,
    /// its request standing as what keeps them has it - none where the disk would not give them - and its summary ending in the
    /// one sentence that says so - over a copy a run or a sweep holds as well, which waiting would end where this does not; a consent nobody gave keeps its own refusal and its standing; a
    /// refused request is the refusal it met; and a tree a run holds, or a lock file that cannot be read, refuses it as
    /// either always does - never the words that the --apply would go as far as its removal, the one held off saying that the
    /// run is not all that is in the way, its request refused, since no waiting for that run puts the copies right. Red where
    /// a request beside a run is weighed apart from the one rule of a request over what it met (DryRuns.Answer).
    /// </summary>
    [Fact]
    public void WhatTheRemovalCannotTake_DecidesASoundRequestOnly_BelowALockThatCannotBeReadAndATreeHeld()
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds 12 path(s), removes 0 and applies 3 row(s)", ["  a line"]);
        var consent = CommandOutcome.Ok("dry run: ... 1 cell(s) of its rows do not keep their stored text word for word ...", ["to do it: '...'"]);
        var refused = CommandOutcome.Refused("the refusal", ["  a line"]);
        var stops = new TreeHeld([], null, null, KeptCopiesAsked.Of([Unlooked()], [], DiskEnd()));
        var held = KeptCopyLine.Held(@"C:\src\repo\.worktrees\o\a\.m\357e24cw-1", "left the mutation worker ... a sweep still running holds it: pid 4242");

        var sound = DryRuns.Answer(planned, RequestStanding.Sound, stops, begins: true);

        Assert.Equal(HarnessExit.Incomplete, sound.Outcome.ExitCode);
        Assert.Equal($"{planned.Message}{DryRuns.Unremovable}", sound.Outcome.Message);
        Assert.Equal(planned.Details, sound.Outcome.Details);
        Assert.Null(sound.Standing);

        var heldToo = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([TreeHolder.OfKeptCopy(held, null, null, null)], null, null, KeptCopiesAsked.Of([held, Unlooked()], [], DiskEnd())), begins: true);

        Assert.Equal(HarnessExit.Incomplete, heldToo.Outcome.ExitCode);
        Assert.Equal($"{planned.Message}{DryRuns.Unremovable}", heldToo.Outcome.Message);
        Assert.Null(heldToo.Standing);

        var needsConsent = DryRuns.Answer(consent, RequestStanding.NeedsConsent, stops, begins: true);

        Assert.Equal(HarnessExit.Refused, needsConsent.Outcome.ExitCode);
        Assert.Equal(consent.Message, needsConsent.Outcome.Message);
        Assert.Equal(RequestStanding.NeedsConsent, needsConsent.Standing);
        Assert.Same(refused, DryRuns.Answer(refused, RequestStanding.Refused, stops, begins: true).Outcome);

        var treeHeld = DryRuns.Answer(planned, RequestStanding.Sound, ATreeHeld() with { Kept = KeptCopiesAsked.Of([Unlooked()], [], DiskEnd()) }, begins: true);

        Assert.Equal(HarnessExit.Refused, treeHeld.Outcome.ExitCode);
        Assert.Equal($"{planned.Message}{DryRuns.HeldAndStops}", treeHeld.Outcome.Message);
        Assert.Equal(RequestStanding.Refused, treeHeld.Standing);

        var unread = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([], new HarnessException(HarnessExit.Refused, "The run lock 'C:\\src\\.harness-config\\lock.json' could not be read."), null, KeptCopiesAsked.Of([Unlooked()], [], DiskEnd())), begins: true);

        Assert.Equal(HarnessExit.Refused, unread.Outcome.ExitCode);
        Assert.EndsWith("; --apply is refused until the lock file can be read", unread.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(RequestStanding.Refused, unread.Standing);

        foreach (var before in new[] { needsConsent, treeHeld, unread })
        {
            Assert.DoesNotContain("could not finish it", before.Outcome.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The end of the removal of the copies kept in a worktree, as that removal's own measure gives it, ends the dry run of its
    /// deletion: a place the look could not see past ends it naming that place (13), carried on the answer, whatever the deletion
    /// had written by then, its request refused. Red where the place is left off the answer, or the end is weighed again from the
    /// lines rather than read as the removal gives it (DryRuns.Answer).
    /// </summary>
    [Fact]
    public void APlaceTheLookAtTheCopiesCannotSeePast_EndsTheDryRunAsItEndsTheRemoval()
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o'", ["  a line"]);
        var place = new UntoldPathException("/tree/.legs/w1", "/tree/.legs", "is a directory this process may not look in");
        var past = KeptCopyLine.PastSeeing(place);

        foreach (var begins in new[] { false, true })
        {
            var answer = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([], null, null, KeptCopiesAsked.Of([past], [], KeptCopiesEnd.At(place))), begins);

            Assert.Equal(
                (HarnessExit.Refused, planned.Message + (begins ? DryRuns.Unremovable : DryRuns.UnremovableFirst), (RequestStanding?)RequestStanding.Refused),
                (answer.Outcome.ExitCode, answer.Outcome.Message, answer.Standing));
            Assert.Same(place, answer.Outcome.Untold);
            Assert.Equal(planned.Details, answer.Outcome.Details);
        }
    }

    /// <summary>
    /// Where removing the copies kept in a worktree ends is a place, in the code its end means, or a plain code (KeptCopiesEnd):
    /// an end built from what was met keeps the place it names - the worktree's own lock that does not read for a place on its
    /// way among them - and a dry run over it ends naming that place, 13; and what asking found gives that end only where a line
    /// it meets stops the removal (KeptCopiesAsked.Of), never beside held copies alone - and one that stops it with no end given
    /// is refused, so the lines and the end never disagree. Red where the place is dropped (KeptCopiesEnd.Of), the end is given
    /// whatever the lines say (KeptCopiesAsked.StopOf), or a line that stops the removal is taken with it ending nowhere
    /// (KeptCopiesAsked.Of).
    /// </summary>
    [Fact]
    public void AnEndOfTheKeptCopies_IsAPlaceInItsOwnCode_OrAPlainCode_GivenOnlyWhereALineStops()
    {
        var place = new UntoldPathException("/tree/.harness-config/lock.json", "/tree/.harness-config", "is a directory this process may not look in");
        var met = KnownCauses.Refusal(place);
        var end = KeptCopiesEnd.Of(met);
        var held = KeptCopyLine.Held("/tree/.m/w1", "left the mutation worker '/tree/.m/w1' kept in it: a sweep holds it");
        var stopping = KeptCopyLine.Stopping($"whether a run is at work in the worktree cannot be told: {met.Message.TrimEnd('.')}", met.ExitCode, met.Message.TrimEnd('.'));

        Assert.Equal((KnownCauses.MeaningAmong(place).ExitCode, (UntoldPathException?)place), (end.ExitCode, end.Place));
        Assert.Equal(KeptCopiesEnd.Coded(HarnessExit.FileFailed), KeptCopiesEnd.Of(new HarnessException(HarnessExit.FileFailed, "the disk is full.")));
        Assert.Null(KeptCopiesAsked.Of([held], [], end).Stop);
        Assert.Same(end, KeptCopiesAsked.Of([held, stopping], [], end).Stop);
        Assert.Null(KeptCopiesAsked.Of([held], [], ends: null).Stop);

        var endless = Assert.Throws<ArgumentException>(() => KeptCopiesAsked.Of([held, stopping], [], ends: null));

        Assert.Equal(
            ($"A line the removal meets stops it, so the removal ends somewhere: {stopping.Line} (Parameter 'ends')", "ends"),
            (endless.Message, endless.ParamName));

        var answer = DryRuns.Answer(CommandOutcome.Ok("dry run: deleting agent 'a' of 'o'"), RequestStanding.Sound, new TreeHeld([], null, null, KeptCopiesAsked.Of([stopping], [], end)), begins: true);

        Assert.Equal((HarnessExit.Refused, (RequestStanding?)RequestStanding.Refused), (answer.Outcome.ExitCode, answer.Standing));
        Assert.Same(place, answer.Outcome.Untold);
        Assert.Contains(
            $"(`{nameof(KeptCopiesAsked)}.{nameof(KeptCopiesAsked.Stop)}`, made by `{nameof(KeptCopiesAsked)}.{nameof(KeptCopiesAsked.Of)}` alone, the end given "
                + "only where a line it meets stops the removal, and such a line given no end refused, so the two never disagree; a place in the code its end means, or a plain "
                + $"code, `{nameof(KeptCopiesEnd)}.{nameof(KeptCopiesEnd.At)}` and `{nameof(KeptCopiesEnd)}.{nameof(KeptCopiesEnd.Coded)}`, the worktree's own "
                + $"lock that does not read keeping the place it names, `{nameof(KeptCopiesEnd)}.{nameof(KeptCopiesEnd.Of)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A reading of who holds says nobody only where all of it was asked and told: one of the trees alone is never the same as
    /// nobody, nor is one where the lock, the record of the copies hosts keep or a copy kept in the worktree could not be told,
    /// each said once, in this order, whichever of them met it - a family of copies over the same lock says it no second time,
    /// and a line that only says what goes with the worktree says nothing of it. Red where a part nobody asked of or could tell
    /// reads as nobody holding (TreeHeld.Whole), or one reason is said twice (TreeHeld.Untold).
    /// </summary>
    [Fact]
    public void AReadingOfWhoHolds_SaysNobody_OnlyWhereAllOfItWasAskedAndTold()
    {
        const string Again = "'dssharness delete-worktree o/a'";
        var locked = new HarnessException(HarnessExit.Refused, "The run lock could not be read.");
        var record = new HarnessException(HarnessExit.FileFailed, "the record would not be given.");
        var legs = KeptCopyLine.Unlooked("the leg copies kept in it could not be removed: The run lock could not be read", locked);
        var worker = KeptCopyLine.Left(new WorkerLeft("/tree/.m/w1", "its marker does not read.", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused), Again).Told;
        var other = KeptCopyLine.Left(new WorkerLeft("/tree/.m/w2", "its marker does not read.", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused), Again).Told;
        var goes = KeptCopyLine.Said("left '/tree/.m/w3', named as a mutation worker kept in it: nothing says the harness made it");

        Assert.True(TreeHeld.Nobody.Whole);
        Assert.True(new TreeHeld([], null, null, KeptCopiesAsked.Of([goes], [], ends: null)).Whole);
        Assert.False((TreeHeld.Nobody with { CopiesUnasked = true }).Whole);
        Assert.Empty((TreeHeld.Nobody with { CopiesUnasked = true }).Untold);
        Assert.NotEqual(TreeHeld.Nobody, TreeHeld.Nobody with { CopiesUnasked = true });
        Assert.All(
            new[] { new TreeHeld([], locked, null, KeptCopiesAsked.None), TreeHeld.Nobody with { HostCopiesUnread = record }, new TreeHeld([], null, null, KeptCopiesAsked.Of([worker], [], KeptCopiesEnd.Coded(HarnessExit.Refused))) },
            held => Assert.False(held.Whole));
        Assert.Equal(
            ["The run lock could not be read", "which copies hosts keep of it cannot be told: the record would not be given", worker.Line, other.Line],
            (new TreeHeld([], locked, null, KeptCopiesAsked.Of([worker, other, goes, legs], [], KeptCopiesEnd.Coded(HarnessExit.Refused))) with { HostCopiesUnread = record }).Untold.Select(untold => untold.Said));
    }

    /// <summary>
    /// What a removal cannot take as it stands ends the dry run of a deletion that writes nothing before that removal in the
    /// removal's own code, as that removal's measure gives it (TreeHeld.CopiesStop, ranked by the one rule of a removal that
    /// leaves copies): the file failure's (16) alone and beside a copy a sweep holds, and the held copy's (13) beside a failure
    /// of git's - no cause to wait on, saying the agent would be left live. Its request stands as that end has it, told before
    /// how far a deletion that writes before its removal had gone makes the code 21: none over a file failure, which no request
    /// corrects, refused over a copy that cannot be told, whichever of the two deletions is asked. Red where the code is written
    /// by hand, weighed again from the lines, or the request is refused whatever stops the removal (DryRuns.Answer).
    /// </summary>
    [Fact]
    public void WhatTheRemovalCannotTake_EndsADeletionWhoseFirstWriteIsItsRemoval_InTheRemovalsOwnCode()
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds nothing", ["  a line"]);
        var held = KeptCopyLine.Held(@"C:\src\repo\.worktrees\o\a\.m\357e24cw-1", "left the mutation worker ... a sweep still running holds it: pid 4242");
        var git = KeptCopyLine.Stopping("the leg copies kept in it could not be removed: git would not say", HarnessExit.CommandFailed);

        var untold = KeptCopyLine.Stopping("left the mutation worker ... its marker does not read", HarnessExit.Refused);

        (int, string, OutcomeCause, RequestStanding?) Of(bool begins, int end, params KeptCopyLine[] kept)
        {
            var holders = kept.Where(line => line.HeldPath is not null).Select(line => TreeHolder.OfKeptCopy(line, null, null, null));
            var answer = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([.. holders], null, null, KeptCopiesAsked.Of(kept, [], KeptCopiesEnd.Coded(end))), begins);

            return (answer.Outcome.ExitCode, answer.Outcome.Message, answer.Outcome.Cause, answer.Standing);
        }

        foreach (var begins in new[] { false, true })
        {
            var said = planned.Message + (begins ? DryRuns.Unremovable : DryRuns.UnremovableFirst);
            int Ends(int code) => begins ? HarnessExit.Incomplete : code;

            Assert.Equal((Ends(HarnessExit.FileFailed), said, OutcomeCause.None, null), Of(begins, HarnessExit.FileFailed, Unlooked()));
            Assert.Equal((Ends(HarnessExit.FileFailed), said, OutcomeCause.None, null), Of(begins, HarnessExit.FileFailed, held, Unlooked()));
            Assert.Equal((Ends(HarnessExit.Refused), said, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused), Of(begins, HarnessExit.Refused, untold));
            Assert.Equal((Ends(HarnessExit.Refused), said, OutcomeCause.None, (RequestStanding?)RequestStanding.Refused), Of(begins, HarnessExit.Refused, git, held));
        }
    }

    /// <summary>
    /// What else would stop a deletion's removal - a check of it that refuses, a copy a host keeps that cannot be told -
    /// decides a sound request alone, above a copy a run holds: in the code and the standing that stop carries, saying how far
    /// the --apply would go, whether it writes before its removal or not. A tree a run took as the dry run asked refuses the
    /// --apply before it goes anywhere near the removal, and is no wait for a caller to make, since the stop is there once that
    /// run has ended - its summary says both, never that only the run refuses it, and its request is refused, never sound; and
    /// a consent nobody gave is what is wanted first. Red where the stop is passed over, or the tree held beside it is said, or
    /// weighed, as all that is in the way (DryRuns.Answer, DryRuns.OnlyTheRun).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatElseWouldStopTheRemoval_DecidesASoundRequestOnly_BelowATreeHeld_AndIsNoWait(bool begins)
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds nothing", ["its removal could not finish now: it is locked"]);
        var stop = new RemovalStop(new KnownCauses.PartWayOf(begins ? HarnessExit.Incomplete : HarnessExit.Refused, "it is locked"), RequestStanding.Refused);

        var sound = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([], null, null, KeptCopiesAsked.None), begins, stop);
        var copyHeld = DryRuns.Answer(planned, RequestStanding.Sound, ACopyHeld(), begins, stop);

        foreach (var answer in new[] { sound, copyHeld })
        {
            Assert.Equal(
                (stop.End.ExitCode, $"{planned.Message}{(begins ? DryRuns.RemovalStops : DryRuns.RemovalStopsFirst)}", OutcomeCause.None, (RequestStanding?)RequestStanding.Refused),
                (answer.Outcome.ExitCode, answer.Outcome.Message, answer.Outcome.Cause, answer.Standing));
            Assert.Equal(planned.Details, answer.Outcome.Details);
        }

        var treeHeld = DryRuns.Answer(planned, RequestStanding.Sound, ATreeHeld(), begins, stop);

        Assert.Equal(
            (HarnessExit.Refused, $"{planned.Message}{DryRuns.HeldAndStops}", OutcomeCause.None, (RequestStanding?)RequestStanding.Refused),
            (treeHeld.Outcome.ExitCode, treeHeld.Outcome.Message, treeHeld.Outcome.Cause, treeHeld.Standing));

        var consent = DryRuns.Answer(planned, RequestStanding.NeedsConsent, new TreeHeld([], null, null, KeptCopiesAsked.None), begins, stop);

        Assert.Equal((HarnessExit.Refused, planned.Message, (RequestStanding?)RequestStanding.NeedsConsent), (consent.Outcome.ExitCode, consent.Outcome.Message, consent.Standing));
    }

    /// <summary>
    /// A stop that ends by itself - files of the worktree another program holds open - leaves the request sound and says so,
    /// with how far the --apply would go, in the code and the cause it ends in: nothing to correct, waiting is all there is to
    /// do. Beside a tree a run holds, that run is all that is waited for. Red where such a stop is said as one to put right
    /// (DryRuns.Answer, RemovalStop.Waited).
    /// </summary>
    /// <param name="begins">Whether the --apply writes of its own before its removal.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStopThatEndsByItself_LeavesTheRequestSound_AndSaysNothingNeedsCorrecting(bool begins)
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds nothing", ["its removal could not finish now: something holds a file"]);
        var cause = begins ? OutcomeCause.None : OutcomeCause.FilesHeld;
        var met = CommandOutcome.Refused("something holds a file") with { Cause = OutcomeCause.FilesHeld };
        var end = new KnownCauses.PartWayOf(begins ? HarnessExit.Incomplete : HarnessExit.Refused, met.Message) { Cause = cause };
        var stop = new RemovalStop(end, DryRuns.StandingOf(met));

        var alone = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([], null, null, KeptCopiesAsked.None), begins, stop);

        Assert.Equal(
            (end.ExitCode, $"{planned.Message}{(begins ? DryRuns.RemovalWaits : DryRuns.RemovalWaitsFirst)}", cause, (RequestStanding?)RequestStanding.Sound),
            (alone.Outcome.ExitCode, alone.Outcome.Message, alone.Outcome.Cause, alone.Standing));

        var treeHeld = DryRuns.Answer(planned, RequestStanding.Sound, ATreeHeld(), begins, stop);

        Assert.Equal(
            (HarnessExit.Refused, $"{planned.Message}, {TreeHolders.Blocked}", OutcomeCause.LockHeld, (RequestStanding?)RequestStanding.Sound),
            (treeHeld.Outcome.ExitCode, treeHeld.Outcome.Message, treeHeld.Outcome.Cause, treeHeld.Standing));
    }

    /// <summary>
    /// A sound dry run that a run holds off is refused, exit 13, its summary ending in the one sentence that says nothing
    /// in the request needs correcting and waiting is all there is to do - and a husk's outcome (21) held the same way is
    /// 13 too, as every ordering of the apply has it.
    /// </summary>
    [Fact]
    public void ASoundDryRunThatARunHoldsOff_IsRefused_SayingNothingNeedsCorrecting()
    {
        var planned = CommandOutcome.Ok("dry run: folding agent 'a' of 'o' would write 192 path(s) into the main tree, remove 0 and apply 3 row(s)", ["  a line"]);
        var husk = CommandOutcome.Failed(HarnessExit.Incomplete, "dry run: <what closing it recorded>; --apply keeps its evidence again and cannot finish the removal: ...");

        var held = DryRuns.Answer(planned, RequestStanding.Sound, ATreeHeld(), begins: true).Outcome;
        var heldHusk = DryRuns.Answer(husk, RequestStanding.Refused, ATreeHeld(), begins: true).Outcome;

        Assert.Equal(HarnessExit.Refused, held.ExitCode);
        Assert.Equal($"{planned.Message}, {TreeHolders.Blocked}", held.Message);
        Assert.Equal(planned.Details, held.Details);
        Assert.Equal(HarnessExit.Refused, heldHusk.ExitCode);
        Assert.Equal($"{husk.Message.TrimEnd('.')}. {TreeHolders.AlsoHeld}", heldHusk.Message);
    }

    /// <summary>
    /// A dry run whose verb could not read what it weighs before its --apply's hold keeps its failure's code where a run also
    /// holds what its --apply takes: what that --apply meets before it takes anything stands above a holder, and the holder is
    /// named on the dry run's lines as ever.
    /// </summary>
    [Fact]
    public void AFailingDryRunThatARunAlsoHolds_KeepsItsOwnCode_AndNamesTheHolderOnItsLines()
    {
        var failed = CommandOutcome.Failed(
            HarnessExit.CommandFailed,
            "the failure",
            ["  a line", $"held now: 'C:\\src\\repo\\.worktrees\\o\\a' on local is held by pid 4242, run 20261012-151500-ab12cd34, since then, running 'test'."]);

        var outcome = DryRuns.Answer(failed, null, ATreeHeld(), begins: true, meets: ApplyMeets.BeforeItsHold).Outcome;

        Assert.Same(failed, outcome);
        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.Equal("the failure", outcome.Message);
    }

    /// <summary>
    /// A dry run that is refused for its own request, or needs a consent, and that a run also holds, keeps its own words
    /// and ends in the one sentence that says so - never the words "nothing in this request needs correcting".
    /// </summary>
    [Fact]
    public void ADryRunRefusedOrNeedingAConsentThatARunAlsoHolds_EndsInTheOneClause()
    {
        var refused = CommandOutcome.Refused("the refusal", ["  a line"]);
        var consent = CommandOutcome.Ok("dry run: ... 1 cell(s) of its rows do not keep their stored text word for word ...", ["to write them: '...'"]);

        var heldRefused = DryRuns.Answer(refused, RequestStanding.Refused, ATreeHeld(), begins: true).Outcome;
        var heldConsent = DryRuns.Answer(consent, RequestStanding.NeedsConsent, ATreeHeld(), begins: true).Outcome;

        Assert.Equal(HarnessExit.Refused, heldRefused.ExitCode);
        Assert.Equal($"{refused.Message.TrimEnd('.')}. {TreeHolders.AlsoHeld}", heldRefused.Message);
        Assert.Equal(HarnessExit.Refused, heldConsent.ExitCode);
        Assert.Equal($"{consent.Message.TrimEnd('.')}. {TreeHolders.AlsoHeld}", heldConsent.Message);
        Assert.DoesNotContain("nothing in this request needs correcting", heldConsent.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A sound dry run of a deletion that only a copy holds is unfinished, exit 21, as its --apply is; a tree held beside
    /// the copy is 13, whatever the copies make of it.
    /// </summary>
    [Fact]
    public void ASoundDryRunOfADeletionThatOnlyACopyHolds_IsUnfinished_AndATreeHeldBesideItRefuses()
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds 12 path(s), removes 0 and applies 3 row(s), keeps its transcripts and 2 evidence file(s)", ["  a line"]);

        var copyHeld = DryRuns.Answer(planned, RequestStanding.Sound, ACopyHeld(), begins: true).Outcome;
        var bothHeld = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([.. ATreeHeld().Holders, .. ACopyHeld().Holders], null, null, KeptCopiesAsked.None), begins: true).Outcome;

        Assert.Equal(HarnessExit.Incomplete, copyHeld.ExitCode);
        Assert.Equal($"{planned.Message}, {TreeHolders.RemovalHeld}", copyHeld.Message);
        Assert.Equal(planned.Details, copyHeld.Details);
        Assert.Equal(HarnessExit.Refused, bothHeld.ExitCode);
        Assert.Equal($"{planned.Message}, {TreeHolders.Blocked}", bothHeld.Message);
    }

    /// <summary>
    /// A sound dry run of a deletion that writes nothing before its removal - of an agent that only reads - ends, where only a
    /// copy is held, as that removal does: refused (13), the request still sound, saying the agent would be left live; a tree
    /// held beside the copy refuses it as it refuses any. Red where every deletion's dry run ends incomplete over a copy held.
    /// </summary>
    [Fact]
    public void ASoundDryRunOfADeletionWhoseFirstWriteIsItsRemoval_EndsAsTheRemovalDoes_WhereOnlyACopyIsHeld()
    {
        var planned = CommandOutcome.Ok("dry run: deleting agent 'a' of 'o' folds nothing", ["  a line"]);

        var copyHeld = DryRuns.Answer(planned, RequestStanding.Sound, ACopyHeld(), begins: false);
        var bothHeld = DryRuns.Answer(planned, RequestStanding.Sound, new TreeHeld([.. ATreeHeld().Holders, .. ACopyHeld().Holders], null, null, KeptCopiesAsked.None), begins: false).Outcome;

        Assert.Equal((HarnessExit.Refused, $"{planned.Message}, {TreeHolders.RemovalFirstHeld}"), (copyHeld.Outcome.ExitCode, copyHeld.Outcome.Message));
        Assert.Equal(RequestStanding.Sound, copyHeld.Standing);
        Assert.Equal((HarnessExit.Refused, $"{planned.Message}, {TreeHolders.Blocked}"), (bothHeld.ExitCode, bothHeld.Message));
    }

    /// <summary>
    /// A usage error keeps its code above a tree a run holds and above a lock file that cannot be read: its --apply answers
    /// it before it takes anything, so the dry run exits as that --apply does, 10, its words and lines unchanged - save
    /// the one line that says why nobody could be named, as a failing dry run gains it - and its request refused.
    /// </summary>
    [Fact]
    public void AUsageErrorKeepsItsCode_AboveATreeHeldAndALockThatCannotBeRead()
    {
        var usage = CommandOutcome.Usage("'.orchestrators' is never handed to an agent: .orchestrators stay in their own tree.", ["held now: 'C:\\src\\repo\\.worktrees\\o\\a' on local is held by pid 4242."]);
        var unreadable = new TreeHeld([], new HarnessException(HarnessExit.Refused, "The run lock 'C:\\src\\.harness-config\\lock.json' could not be read: the disk is full."), null, KeptCopiesAsked.None);

        var held = DryRuns.Answer(usage, RequestStanding.Refused, ATreeHeld(), begins: true);
        var unread = DryRuns.Answer(usage, RequestStanding.Refused, unreadable, begins: true);

        Assert.Same(usage, held.Outcome);
        Assert.Equal(RequestStanding.Refused, held.Standing);
        Assert.Equal(HarnessExit.UsageError, unread.Outcome.ExitCode);
        Assert.Equal(usage.Message, unread.Outcome.Message);
        Assert.Equal([.. usage.Details!, "whether a run holds what --apply needs cannot be told: The run lock 'C:\\src\\.harness-config\\lock.json' could not be read: "
            + "the disk is full; --apply is refused until the lock file can be read"], unread.Outcome.Details);
        Assert.Equal(RequestStanding.Refused, unread.Standing);
    }

    /// <summary>
    /// A lock file that cannot be read refuses a sound dry run, exit 13, saying why; so does it one whose verb could not read
    /// what it weighs under its --apply's hold, which that --apply never reaches - its request refused as the lock's failure has
    /// it - and a run holding a tree refuses that one too, 13, its request refused as that refusal has it, since what could not
    /// be read is there once the run has ended; only a failure its --apply meets before it takes anything keeps its own code,
    /// with why the holders cannot be named among its lines, or the holder named. Red where a failure read under the hold keeps
    /// its code over the lock or the holder (DryRuns.Answer), or stands as it was over the lock (DryRuns.StandingOver) or
    /// beside the holder (DryRuns.Answer).
    /// </summary>
    [Fact]
    public void ALockThatCannotBeRead_RefusesASoundDryRunAndOneThatFailedUnderTheHold_AndAddsALineToOneThatFailedBeforeIt()
    {
        const string Said = "whether a run holds what --apply needs cannot be told: The run lock 'C:\\src\\.harness-config\\lock.json' could not be read: the disk is "
            + "full; --apply is refused until the lock file can be read";
        var planned = CommandOutcome.Ok("dry run: ...", ["  a line"]);
        var failed = CommandOutcome.Failed(HarnessExit.FileFailed, "the failure", ["  a line"]);
        var unread = new TreeHeld([], new HarnessException(HarnessExit.Refused, "The run lock 'C:\\src\\.harness-config\\lock.json' could not be read: the disk is full."), null, KeptCopiesAsked.None);

        var held = DryRuns.Answer(planned, RequestStanding.Sound, unread, begins: true).Outcome;
        var underIt = DryRuns.Answer(failed, null, unread, begins: true);
        var beforeIt = DryRuns.Answer(failed, null, unread, begins: true, meets: ApplyMeets.BeforeItsHold);
        var heldUnderIt = DryRuns.Answer(failed, null, ATreeHeld(), begins: true);

        Assert.Equal((HarnessExit.Refused, $"dry run: ...; {Said}"), (held.ExitCode, held.Message));
        Assert.Equal(
            (HarnessExit.Refused, $"the failure; {Said}", (RequestStanding?)RequestStanding.Refused),
            (underIt.Outcome.ExitCode, underIt.Outcome.Message, underIt.Standing));
        Assert.Equal(["  a line"], underIt.Outcome.Details ?? []);
        Assert.Equal(
            (HarnessExit.FileFailed, "the failure", (RequestStanding?)null),
            (beforeIt.Outcome.ExitCode, beforeIt.Outcome.Message, beforeIt.Standing));
        Assert.Equal(["  a line", Said], beforeIt.Outcome.Details ?? []);
        Assert.Equal(
            (HarnessExit.Refused, $"the failure. {TreeHolders.AlsoHeld}", OutcomeCause.None, (RequestStanding?)RequestStanding.Refused),
            (heldUnderIt.Outcome.ExitCode, heldUnderIt.Outcome.Message, heldUnderIt.Outcome.Cause, heldUnderIt.Standing));
        Assert.Same(failed, DryRuns.Answer(failed, null, ATreeHeld(), begins: true, meets: ApplyMeets.BeforeItsHold).Outcome);
    }

    /// <summary>
    /// A lock that cannot be read ends a sound dry run in the code its own failure carries, as orient and the --apply end in
    /// it - a mutex the system would not open or a disk that would not give the file, 16; a host's that did not answer, 15 -
    /// never a refusal made by hand, its lines kept, and its request standing as that failure has it: none, as nothing in the
    /// request is to be corrected. Red where the request stays sound whatever the lock's failure (DryRuns.StandingOver).
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.HostUnavailable)]
    [InlineData(HarnessExit.FileFailed)]
    public void ALockThatCannotBeRead_EndsASoundDryRunInTheCodeItsFailureCarries(int code)
    {
        var planned = CommandOutcome.Ok("dry run: ...", ["  a line"]);
        var unread = new TreeHeld([], new HarnessException(code, "The run lock 'C:\\src\\.harness-config\\lock.json' could not be read: the disk is full."), null, KeptCopiesAsked.None);

        var answer = DryRuns.Answer(planned, RequestStanding.Sound, unread, begins: true);
        var held = answer.Outcome;

        Assert.Equal(
            (code, "dry run: ...; whether a run holds what --apply needs cannot be told: The run lock 'C:\\src\\.harness-config\\lock.json' could not be read: the disk is "
                + "full; --apply is refused until the lock file can be read"),
            (held.ExitCode, held.Message));
        Assert.Equal(["  a line"], held.Details ?? []);
        Assert.Null(answer.Standing);
        Assert.Equal(RequestStanding.NeedsConsent, DryRuns.Answer(planned, RequestStanding.NeedsConsent, unread, begins: true).Standing);
    }

    /// <summary>
    /// What the reading of who holds met though the lock file reads (TreeHeld.Failed) - a tree an entry of it names whose way
    /// cannot be walked - ends a dry run whose --apply meets it at its hold in that failure's own code and words, its lines
    /// kept and its request as that failure has it - none for a file failure (16), refused for a refusal (13) - and is a line
    /// of one whose --apply answers the request before its hold, which keeps its own code, summary and request. Red where it
    /// is left unanswered under the hold, or ends a dry run whose --apply refuses before its hold (DryRuns.Answer).
    /// </summary>
    /// <param name="code">The code the failure carries.</param>
    [Theory]
    [InlineData(HarnessExit.FileFailed)]
    [InlineData(HarnessExit.Refused)]
    public void WhatElseTheReadingOfWhoHoldsMet_EndsADryRunInItsOwnCode_UnderTheHold_AndIsALineBeforeIt(int code)
    {
        const string Told = "who holds what --apply needs cannot be told: The run lock keys 'C:\\elsewhere' by where it leads, and that cannot be told: "
            + "the disk would not say";
        var planned = CommandOutcome.Ok("dry run: ...", ["  a line"]);
        var refused = CommandOutcome.Refused("refused for itself", ["  a line"]);
        var failed = TreeHeld.Nobody with
        {
            Failed =
            [
                HeldFailure.Of(
                    new HarnessException(code, "The run lock keys 'C:\\elsewhere' by where it leads, and that cannot be told: the disk would not say."),
                    HeldFailureMet.Hold),
            ],
        };

        var underIt = DryRuns.Answer(planned, RequestStanding.Sound, failed, begins: true);
        var beforeIt = DryRuns.Answer(refused, RequestStanding.Refused, failed, begins: true, meets: ApplyMeets.BeforeItsHold);

        Assert.Equal((code, $"dry run: ...; {Told}"), (underIt.Outcome.ExitCode, underIt.Outcome.Message));
        Assert.Equal(["  a line"], underIt.Outcome.Details ?? []);
        Assert.Equal(code == HarnessExit.Refused ? RequestStanding.Refused : null, underIt.Standing);
        Assert.Equal(
            (HarnessExit.Refused, "refused for itself", (RequestStanding?)RequestStanding.Refused),
            (beforeIt.Outcome.ExitCode, beforeIt.Outcome.Message, beforeIt.Standing));
        Assert.Equal(["  a line", Told], beforeIt.Outcome.Details ?? []);
    }

    /// <summary>
    /// What the reading of who holds met in a lock its --apply takes only at its removal - a copy's own, or the record
    /// of the places of hosts' copies - is said on a line that names that removal (HeldFailure.Said), and stops it as anything
    /// else known now would: a sound request ends in the code that removal ends the deletion in - incomplete (21) where the
    /// deletion writes before it, the failure's own (16) where it does not - its request as that failure has it; a run holding a
    /// tree beside it is no wait, the removal stopping once that run has ended; one refused before its hold keeps its own code,
    /// the line said. Red where it is answered as met at the hold (DryRuns.Answer, HeldFailureMet).
    /// </summary>
    /// <param name="begins">Whether the deletion writes anything of its own before its removal.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatTheReadingOfWhoHoldsMetInALockReadApart_StopsTheRemoval_SaidAsMetThere(bool begins)
    {
        var met = HeldFailure.Of(
            new HarnessException(HarnessExit.FileFailed, "The run lock keys 'C:\\elsewhere' by where it leads, and that cannot be told: the disk would not say."),
            HeldFailureMet.ApartAtRemoval);
        const string Said = "who holds a copy kept in the worktree cannot be told, which --apply meets at its removal: The run lock keys 'C:\\elsewhere' by "
            + "where it leads, and that cannot be told: the disk would not say";
        var planned = CommandOutcome.Ok("dry run: ...", ["  a line"]);

        var sound = DryRuns.Answer(planned, RequestStanding.Sound, TreeHeld.Nobody with { Failed = [met] }, begins);
        var held = DryRuns.Answer(planned, RequestStanding.Sound, ATreeHeld() with { Failed = [met] }, begins);
        var refused = DryRuns.Answer(CommandOutcome.Refused("refused for itself"), RequestStanding.Refused, TreeHeld.Nobody with { Failed = [met] }, begins, meets: ApplyMeets.BeforeItsHold);

        Assert.Equal(Said, met.Said);
        Assert.Equal(
            (begins ? HarnessExit.Incomplete : HarnessExit.FileFailed, $"dry run: ...{(begins ? DryRuns.RemovalStops : DryRuns.RemovalStopsFirst)}", (RequestStanding?)null),
            (sound.Outcome.ExitCode, sound.Outcome.Message, sound.Standing));
        Assert.Equal(["  a line", Said], sound.Outcome.Details ?? []);
        Assert.Equal(
            (HarnessExit.Refused, $"dry run: ...{DryRuns.HeldAndStops}", OutcomeCause.None),
            (held.Outcome.ExitCode, held.Outcome.Message, held.Outcome.Cause));
        Assert.Equal((HarnessExit.Refused, "refused for itself", (RequestStanding?)RequestStanding.Refused), (refused.Outcome.ExitCode, refused.Outcome.Message, refused.Standing));
        Assert.Equal([Said], refused.Outcome.Details ?? []);
    }

    /// <summary>
    /// A removal stopped by what ends by itself - files another program holds - beside what kept who holds a copy from being told,
    /// which no waiting changes, is no wait: unfinished where the deletion writes before it, its request as the failure has it, and
    /// where it does not refused (13) in the code the removal ends in, with no cause, the request refused - whether the failure is a
    /// refusal or the disk's. One stopped by what no waiting changes keeps its own code and request. Red where the wait decides
    /// (RemovalStop.Beside): a script is told to wait for the files, and the deletion then stops over the record.
    /// </summary>
    /// <param name="begins">Whether the deletion writes anything of its own before its removal.</param>
    /// <param name="code">The failure's own code.</param>
    [Theory]
    [InlineData(true, HarnessExit.Refused)]
    [InlineData(true, HarnessExit.FileFailed)]
    [InlineData(false, HarnessExit.Refused)]
    [InlineData(false, HarnessExit.FileFailed)]
    public void AWaitedStopBesideAFailureMetAtTheRemoval_IsNoWait_AndAnyOtherKeepsItsOwn(bool begins, int code)
    {
        var failed = HeldFailure.Of(new HarnessException(code, "The record of the holds on hosts' copies does not read."), HeldFailureMet.RepositoryAtRemoval);
        var holders = TreeHeld.Nobody with { Failed = [failed] };
        var planned = CommandOutcome.Ok("dry run: ...", ["  a line"]);
        var files = CommandOutcome.Refused("something holds a file") with { Cause = OutcomeCause.FilesHeld };
        var waited = new RemovalStop(
            new KnownCauses.PartWayOf(begins ? HarnessExit.Incomplete : HarnessExit.Refused, files.Message) { Cause = begins ? OutcomeCause.None : files.Cause },
            DryRuns.StandingOf(files));

        var answer = DryRuns.Answer(planned, RequestStanding.Sound, holders, begins, waited);

        Assert.True(waited.Waited);
        Assert.Equal(
            (
                begins ? HarnessExit.Incomplete : HarnessExit.Refused,
                $"dry run: ...{(begins ? DryRuns.RemovalStops : DryRuns.RemovalStopsFirst)}",
                OutcomeCause.None,
                begins && code == HarnessExit.FileFailed ? null : (RequestStanding?)RequestStanding.Refused),
            (answer.Outcome.ExitCode, answer.Outcome.Message, answer.Outcome.Cause, answer.Standing));
        Assert.Equal(["  a line", failed.Said], answer.Outcome.Details ?? []);

        foreach (var (own, standing) in new[] { (HarnessExit.Refused, (RequestStanding?)RequestStanding.Refused), (HarnessExit.FileFailed, null) })
        {
            var stop = new RemovalStop(new KnownCauses.PartWayOf(begins ? HarnessExit.Incomplete : own, "its own"), standing);
            var kept = DryRuns.Answer(planned, RequestStanding.Sound, holders, begins, stop);

            Assert.Equal((stop.End.ExitCode, standing), (kept.Outcome.ExitCode, kept.Standing));
        }
    }

    /// <summary>
    /// Where the reading of who holds met a failure in a lock read apart and then one in the repository's lock, the one met at
    /// the hold decides - its code, its words in the summary, its request - and the one met at the removal is a line beside it:
    /// never the first read deciding, nor either left unsaid. A dry run whose --apply refuses before its hold keeps that
    /// refusal's code, summary and request, and says each failure on a line of its own, in the order read. Red where the answer
    /// is decided by the first read (TreeHeld.FirstFailed, DryRuns.Answer), or the refusal met before the hold says only the
    /// failure met at the hold.
    /// </summary>
    [Fact]
    public void AFailureMetAtTheHold_DecidesOverOneMetAtTheRemovalReadBeforeIt_EachSaid()
    {
        var atRemoval = HeldFailure.Of(
            new HarnessException(HarnessExit.FileFailed, "The run lock keys 'C:\\copy' by where it leads, and that cannot be told: the disk would not say."),
            HeldFailureMet.ApartAtRemoval);
        var atHold = HeldFailure.Of(
            new HarnessException(HarnessExit.Refused, "The run lock keys 'C:\\elsewhere' by where it leads, and that cannot be told: its links lead round."),
            HeldFailureMet.Hold);
        var held = TreeHeld.Nobody with { Failed = [atRemoval, atHold] };

        var answered = DryRuns.Answer(CommandOutcome.Ok("dry run: ...", ["  a line"]), RequestStanding.Sound, held, begins: true);
        var refused = DryRuns.Answer(
            CommandOutcome.Refused("refused for itself", ["  a line"]),
            RequestStanding.Refused,
            held,
            begins: true,
            meets: ApplyMeets.BeforeItsHold);

        Assert.Same(atHold, held.FirstFailed);
        Assert.Equal(
            (HarnessExit.Refused, $"dry run: ...; {atHold.Said}", (RequestStanding?)RequestStanding.Refused),
            (answered.Outcome.ExitCode, answered.Outcome.Message, answered.Standing));
        Assert.Equal(["  a line", atRemoval.Said], answered.Outcome.Details ?? []);
        Assert.Equal(
            (HarnessExit.Refused, "refused for itself", (RequestStanding?)RequestStanding.Refused),
            (refused.Outcome.ExitCode, refused.Outcome.Message, refused.Standing));
        Assert.Equal(["  a line", atRemoval.Said, atHold.Said], refused.Outcome.Details ?? []);
    }
}
