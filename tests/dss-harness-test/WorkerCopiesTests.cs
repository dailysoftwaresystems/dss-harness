using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// The copies a leg's sweep keeps its workers in, against a real tree and real copies kept in it: made and synced again by
/// the sync that makes a host's copy, listed as a family of their own, claimed for one sweep at a time without being
/// made, and removed only where a sync made them, their claims with them.
/// </summary>
public sealed class WorkerCopiesTests
{
    private static readonly VariantKey Variant = new("x86_64", "gcc", "debug", null);

    /// <summary>
    /// What git keeps of the tree's history in a worker made new is counted from the pack that worker is then sent, so
    /// the room a sweep's workers are counted against holds it, where it held the tree's files alone.
    /// </summary>
    [Fact]
    public async Task WhatGitKeepsOfTheTreesHistoryInANewWorker_IsCountedFromThePackItIsSent()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        using var reading = await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken);

        var counted = await Copies(harness).HistoryBytesAsync(reading, cancellationToken);
        var kept = Assert.Single(Directory.GetDirectories(Path.Combine(tree, ".git"), "dssharness-history-*"));
        var pack = Assert.Single(Directory.GetFiles(kept, "*.pack"));

        Assert.True(counted > 0);
        Assert.Equal(new FileInfo(pack).Length, counted);
    }

    /// <summary>
    /// A worker is made the tree as the sweep read it, a repository of its own; synced again from a later reading, it puts
    /// back a site a sweep killed part way left mutated, and keeps its build directory warm.
    /// </summary>
    [Fact]
    public async Task AWorker_IsMadeTheTreeAsRead_AndSyncedAgainPutsBackAMutatedSite_KeepingItsBuild()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var service = SyncKit.Service(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(worker, "src", "a.c"), cancellationToken));
        Assert.True(Directory.Exists(Path.Combine(worker, ".git")), "The worker is not a repository of its own.");

        // And its HEAD the tree's, as any copy's is: a test that asks git about HEAD is answered in a worker as in the tree.
        Assert.Equal(
            await harness.GitClient.ResolveCommitAsync(tree, "HEAD", cancellationToken),
            await harness.GitClient.ResolveCommitAsync(worker, "HEAD", cancellationToken));

        var built = Path.Combine(MutationWorkers.BuildDirectoryOf(worker), "a.o");

        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        await File.WriteAllTextAsync(built, "object", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(worker, "src", "a.c"), "mutant\n", cancellationToken);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(worker, "src", "a.c"), cancellationToken));
        Assert.Equal("object", await File.ReadAllTextAsync(built, cancellationToken));
    }

    /// <summary>
    /// A worker kept in its tree is a repository of its own, a self-test's as a sweep's: git and the harness asked there
    /// answer for the worker - the files it tracks are those the copy was given, never what the tree around it tracks -
    /// and the tree, whose init ignores the slot, sees nothing of it.
    /// </summary>
    [Fact]
    public async Task AWorkerInItsTree_IsARepositoryOfItsOwn_ASelfTestsToo_AndTheTreeSeesNothingOfIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var selfTest = MutationWorkers.Of(tree, Variant, selfTest: true).PathOf(1);
        var fixture = temp.Combine("fixture");

        new MutationFixtureStore(harness.FileSystem, fixture).Write();

        await copies.SyncAsync(await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);
        await copies.SyncAsync(MutationFixture.Reading(fixture), selfTest, cancellationToken);

        Assert.Equal(Path.Combine(tree, HarnessLayout.MutationsDirectoryName), Path.GetDirectoryName(worker));
        Assert.Equal(string.Empty, (await harness.GitClient.GetLocationAsync(worker, cancellationToken))!.Prefix);
        Assert.Equal(string.Empty, (await harness.GitClient.GetLocationAsync(selfTest, cancellationToken))!.Prefix);
        Assert.Contains("src/a.c", (await harness.GitClient.ListIndexAsync(worker, cancellationToken)).Select(entry => entry.Path));
        Assert.Equal(
            [.. MutationFixture.Files().Keys.Append(HarnessLayout.ConfigFileRelative.Replace('\\', '/')).Order(StringComparer.Ordinal)],
            (await harness.GitClient.ListIndexAsync(selfTest, cancellationToken)).Select(entry => entry.Path).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            (await harness.GitClient.ReadStatusAsync(tree, cancellationToken)).SelectMany(entry => entry.Paths),
            path => path.Text.StartsWith(HarnessLayout.MutationsDirectoryName, StringComparison.Ordinal));
    }

    /// <summary>
    /// A second sweep over a worker the first built syncs again and refuses nothing, whatever neverTransfer says: the
    /// worker's own build directory is the sweep's, withheld by the sync itself and never counted by the delete bound.
    /// Measured on a consumer, where a neverTransfer of its own replaced the shipped build entry and every sweep after
    /// the first was refused (13) over the worker's own build outputs.
    /// </summary>
    [Fact]
    public async Task ASecondSweepOverABuiltWorker_SyncsAgainAndRefusesNothing_WhateverNeverTransferSays()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(
            temp,
            cancellationToken,
            new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["**/.secrets"] } });
        var copies = Copies(harness);
        var service = SyncKit.Service(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        // The worker's build, as the first sweep left it: more of the copy than the tree itself holds.
        foreach (var built in Enumerable.Range(0, 10).Select(index => Path.Combine(MutationWorkers.BuildDirectoryOf(worker), $"a{index}.o")))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(built)!);
            await File.WriteAllTextAsync(built, "object", cancellationToken);
        }

        await File.WriteAllTextAsync(Path.Combine(worker, "src", "a.c"), "mutant\n", cancellationToken);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(worker, "src", "a.c"), cancellationToken));
        Assert.Equal(10, Directory.GetFiles(MutationWorkers.BuildDirectoryOf(worker)).Length);
    }

    /// <summary>
    /// A file the tree tracks beside the worker's build directory - a toolchain file under build/, which a neverTransfer
    /// without build carries - is carried into the worker and verified there, on its first sync and on a second over a
    /// built worker: the sync withholds the directory the sweep builds in and no more. Withholding the whole build root,
    /// the file was written into the worker, never seen by the verification, and every sweep failed (20).
    /// </summary>
    [Fact]
    public async Task AFileTheTreeTracksBesideTheWorkersBuildDirectory_IsCarriedAndVerified_OnEverySweep()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(
            temp,
            cancellationToken,
            new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["**/.secrets"] } });
        var copies = Copies(harness);
        var service = SyncKit.Service(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        await TrackAsync(harness, tree, Path.Combine("build", "toolchain.cmake"), "set(CMAKE_C_COMPILER gcc)\n", cancellationToken);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("set(CMAKE_C_COMPILER gcc)\n", await File.ReadAllTextAsync(Path.Combine(worker, "build", "toolchain.cmake"), cancellationToken));
        Assert.Contains("build/toolchain.cmake", (await harness.GitClient.ListIndexAsync(worker, cancellationToken)).Select(entry => entry.Path));

        foreach (var built in Enumerable.Range(0, 10).Select(index => Path.Combine(MutationWorkers.BuildDirectoryOf(worker), $"a{index}.o")))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(built)!);
            await File.WriteAllTextAsync(built, "object", cancellationToken);
        }

        await File.WriteAllTextAsync(Path.Combine(worker, "src", "a.c"), "mutant\n", cancellationToken);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(worker, "src", "a.c"), cancellationToken));
        Assert.Equal("set(CMAKE_C_COMPILER gcc)\n", await File.ReadAllTextAsync(Path.Combine(worker, "build", "toolchain.cmake"), cancellationToken));
        Assert.Equal(10, Directory.GetFiles(MutationWorkers.BuildDirectoryOf(worker)).Length);
    }

    /// <summary>
    /// What the sync withholds of its own it withholds from the reading too: a file the tree tracks inside the directory
    /// the sweep builds in is not carried into the worker, and the sync verifies. Carried, it was written into the
    /// worker and then never seen by the verification, which reads the copy without walking what is withheld.
    /// </summary>
    [Fact]
    public async Task AFileTheTreeTracksInsideTheWorkersBuildDirectory_IsNotCarried_AndTheSyncVerifies()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(
            temp,
            cancellationToken,
            new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["**/.secrets"] } });
        var copies = Copies(harness);
        var service = SyncKit.Service(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var inside = Path.Combine(Path.GetRelativePath(worker, MutationWorkers.BuildDirectoryOf(worker)), "kept.txt");

        await TrackAsync(harness, tree, inside, "kept\n", cancellationToken);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(worker, "src", "a.c"), cancellationToken));
        Assert.False(File.Exists(Path.Combine(worker, inside)), "a file inside the worker's build directory was carried");
        Assert.DoesNotContain(inside.Replace('\\', '/'), (await harness.GitClient.ListIndexAsync(worker, cancellationToken)).Select(entry => entry.Path));
    }

    /// <summary>
    /// The delete bound still judges what mirrors the tree: a worker holding many files the tree lacks outside its
    /// build directory is refused (13), changing nothing, and its refusal names what a reader who typed
    /// check-mutations can take - never --dry-run, which that command does not have.
    /// </summary>
    [Fact]
    public async Task AWorkerHoldingMoreThanTheTreeMirrors_IsRefused_NamingWhatCheckMutationsCanTake()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(
            temp,
            cancellationToken,
            new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["**/.secrets"] } });
        var copies = Copies(harness);
        var service = SyncKit.Service(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        foreach (var index in Enumerable.Range(0, 10))
        {
            temp.WriteFile(Path.Combine(Path.GetRelativePath(temp.Path, worker), "extra", $"i{index}.txt"), "x");
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            async () => await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("sync.maxDeleteFraction allows", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("clean --legs <leg>", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("--dry-run", refusal.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(worker, "extra", "i0.txt")), "the refusal changed something");
    }

    /// <summary>
    /// The reading of a tree a sweep's workers are synced from takes nothing of the tree's slots - neither a worker
    /// kept in it nor a copy its legs work in - so no copy carries them, and the room a worker's copy is reckoned to need,
    /// which is what that reading counts, is the tree's own files alone.
    /// </summary>
    [Fact]
    public async Task AReadingOfATree_TakesNothingOfItsSlots_SoNoCopyCarriesThemNorCountsThem()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        using var first = await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken);

        await Copies(harness).SyncAsync(first, worker, cancellationToken);
        temp.WriteFile(Path.GetRelativePath(temp.Path, Path.Combine(worker, "build", "a.o")), new string('o', 4096));
        temp.WriteFile(Path.GetRelativePath(temp.Path, Path.Combine(tree, HarnessLayout.LegsDirectoryName, "357e24c", "src", "a.c")), "a leg's copy\n");

        using var reading = await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken);
        var read = reading.Files.Entries;

        Assert.Contains("src/a.c", read.Keys);
        Assert.DoesNotContain(read.Keys, path => path.StartsWith(HarnessLayout.MutationsDirectoryName + "/", StringComparison.Ordinal));
        Assert.DoesNotContain(read.Keys, path => path.StartsWith(HarnessLayout.LegsDirectoryName + "/", StringComparison.Ordinal));
        Assert.Equal(first.Files.Entries.Keys.Order(StringComparer.Ordinal), read.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(first.Files.Entries.Values.Sum(entry => entry.Size), read.Values.Sum(entry => entry.Size));
    }

    /// <summary>A directory where a worker would be that no sync made is somebody's: the sync refuses to make a worker of it.</summary>
    [Fact]
    public async Task ADirectoryNoSyncMade_IsNeverMadeAWorker()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        Directory.CreateDirectory(worker);
        await File.WriteAllTextAsync(Path.Combine(worker, "notes.txt"), "mine", cancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            async () => await Copies(harness).SyncAsync(await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken), worker, cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(worker, "notes.txt"), cancellationToken));
    }

    /// <summary>
    /// The workers of a family are listed by number, each saying what it holds and whether a sync made it: another
    /// variant's, the variant's self-test's, a name that is no worker's, and the tree's other copies are none of them -
    /// and the self-test's family lists its own alone.
    /// </summary>
    [Fact]
    public async Task TheWorkersOfAFamily_AreListedByNumber_SayingWhetherASyncMadeEach()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var reading = await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken);
        var selfTest = MutationWorkers.Of(tree, Variant, selfTest: true);

        await copies.SyncAsync(reading, MutationWorkers.PathOf(tree, Variant, 2), cancellationToken);
        await copies.SyncAsync(reading, MutationWorkers.PathOf(tree, Variant, 1), cancellationToken);
        await copies.SyncAsync(reading, MutationWorkers.PathOf(tree, Variant with { Sanitizer = "asan" }, 1), cancellationToken);
        await copies.SyncAsync(reading, selfTest.PathOf(1), cancellationToken);
        temp.WriteFile(Path.GetRelativePath(temp.Path, Path.Combine(MutationWorkers.PathOf(tree, Variant, 3), "notes.txt")), "mine");
        Directory.CreateDirectory(MutationWorkers.PathOf(tree, Variant, 10));
        Directory.CreateDirectory(MutationWorkers.Of(tree, Variant).Root + "-spare");
        Directory.CreateDirectory(tree + ".worktree-other");

        var workers = await copies.ListAsync(MutationWorkers.Of(tree, Variant), cancellationToken);

        // By number, as it counts: the tenth after the third, where its name sorts it after the first.
        Assert.Equal([1, 2, 3, 10], workers.Select(worker => worker.Number));
        Assert.All(workers, worker => Assert.Equal(MutationWorkers.Of(tree, Variant), worker.Family));
        Assert.Equal([true, true, false, false], workers.Select(worker => worker.Made));
        Assert.Equal(MutationWorkers.PathOf(tree, Variant, 1), workers[0].Path);
        Assert.True(workers[0].Found.Bytes > 0);
        Assert.Equal(4, workers[2].Found.Bytes);

        var own = Assert.Single(await copies.ListAsync(selfTest, cancellationToken));

        Assert.Equal((selfTest, 1, selfTest.PathOf(1)), (own.Family, own.Number, own.Path));
    }

    /// <summary>
    /// Every worker kept in a tree is listed by its family and then its number, of whichever variant and a self-test's
    /// among them - or those of the families asked for alone, no other weighed; a name spelt as no worker's is none, and
    /// a worker an earlier version of this tool kept beside the tree is not looked at.
    /// </summary>
    [Fact]
    public async Task TheWorkersInATree_AreListedByFamilyThenNumber_OfTheFamiliesAskedFor()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var weighed = new Weighs(harness.FileSystem);
        var copies = new WorkerCopies(SyncKit.Service(harness), SyncKit.Transport(harness, weighed), harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName);
        var reading = await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken);
        var sanitized = Variant with { Sanitizer = "asan" };
        var selfTest = MutationWorkers.Of(tree, Variant, selfTest: true);

        await copies.SyncAsync(reading, MutationWorkers.PathOf(tree, Variant, 2), cancellationToken);
        await copies.SyncAsync(reading, MutationWorkers.PathOf(tree, Variant, 1), cancellationToken);
        await copies.SyncAsync(reading, MutationWorkers.PathOf(tree, sanitized, 1), cancellationToken);
        await copies.SyncAsync(reading, selfTest.PathOf(1), cancellationToken);
        Directory.CreateDirectory(MutationWorkers.Of(tree, Variant).Root + "-spare");
        Directory.CreateDirectory(MutationWorkers.Of(tree, Variant).Root + "-01");
        Directory.CreateDirectory(tree + ".mutation-" + MutationWorkers.Of(tree, Variant).Name + "-3");
        weighed.Weighed.Clear();

        var every = await copies.ListInTreeAsync(tree, _ => true, cancellationToken);
        var own = MutationWorkers.Of(tree, Variant).Name;
        var others = MutationWorkers.Of(tree, sanitized).Name;

        // By the name each family's workers are kept under, as the disk sorts them, and then by number.
        Assert.Equal(
            new[] { (selfTest.Name, 1), (own, 2), (own, 1), (others, 1) }.OrderBy(worker => worker.Item1, StringComparer.Ordinal).ThenBy(worker => worker.Item2),
            every.Select(worker => (worker.Family.Name, worker.Number)));
        Assert.Equal(3, every.Select(worker => worker.Family).Distinct().Count());
        Assert.Equal(4, weighed.Weighed.Count);

        weighed.Weighed.Clear();

        var asked = await copies.ListInTreeAsync(tree, family => family == others, cancellationToken);

        Assert.Equal([MutationWorkers.PathOf(tree, sanitized, 1)], asked.Select(worker => worker.Path));
        Assert.Equal([Path.GetFileName(MutationWorkers.PathOf(tree, sanitized, 1))], weighed.Weighed.Select(Path.GetFileName));
    }

    /// <summary>
    /// A claim that does not read as a claim is raised as the refusal it is (13), naming its file - never read as a hold:
    /// whether a sweep holds the worker cannot be told, so whatever asks - a clean of the leg, a deletion, a sweep removing
    /// a worker it no longer runs - leaves that worker in that code, failed, never refused-locked, which waiting would end
    /// (<see cref="WorkerLeft.Untold"/>). Red where the claims read a claim that does not read as a hold.
    /// </summary>
    [Fact]
    public async Task AClaimThatDoesNotRead_IsRaisedAsItsRefusal_NamingItsFile_NeverAHold()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var claim = worker + MutationWorkers.ClaimSuffix;

        await File.WriteAllTextAsync(claim, "{ this is no claim", cancellationToken);

        var raised = Assert.Throws<HarnessException>(() => copies.HeldBy(worker));

        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.StartsWith($"The mutation worker's claim file '{claim}' could not be read: ", raised.Message, StringComparison.Ordinal);
        Assert.EndsWith("Remove it once no sweep is using that worker.", raised.Message, StringComparison.Ordinal);

        var left = WorkerLeft.Untold(worker, raised);

        Assert.Equal((LegVerdict.Failed, HarnessExit.Refused, WorkerLeftAs.NotRemoved), (left.Verdict, left.ExitCode, left.As));
    }

    /// <summary>
    /// What a worker left adds to the end of a removal is its verdict and its code, one part every removal weighs it by
    /// (<see cref="WorkerLeft.Ranked"/>): held, refused-locked in 13; not removed, the verdict its code maps to, in that code;
    /// somebody's, passed in success, which keeps nothing - so a removal that leaves one of each ends where the file failure
    /// ranks it, and a removal of workers that are all somebody's passes. Red where a part is read otherwise than its verdict
    /// and code, or somebody's is weighed as anything that keeps a tree.
    /// </summary>
    [Fact]
    public void AWorkerLeft_AddsItsVerdictAndItsCodeToTheEndOfItsRemoval_SomebodysNothing()
    {
        var held = new WorkerLeft("/w/1", "a sweep holds it", WorkerLeftAs.Held);
        var unremoved = new WorkerLeft("/w/2", "the disk would not let it go", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed);
        var somebodys = new WorkerLeft("/w/3", "nothing says the harness made it", WorkerLeftAs.Somebodys);

        Assert.Equal(
            [(LegVerdict.RefusedLocked, HarnessExit.Refused), (LegVerdict.FileFailed, HarnessExit.FileFailed), (LegVerdict.Passed, HarnessExit.Success)],
            new[] { held, unremoved, somebodys }.Select(left => left.Ranked()));
        Assert.Equal(
            new RemovalEnd(LegVerdict.FileFailed, HarnessExit.FileFailed, 1),
            new WorkersRemoval([], [held, unremoved, somebodys]).EndBeside([]));
        Assert.Equal(new RemovalEnd(LegVerdict.Passed, null, null), new WorkersRemoval([], [somebodys]).EndBeside([]));
    }

    /// <summary>
    /// A claim the disk would not give - this user denied it - leaves its worker for the file failure the harness met (16),
    /// naming its file, never read as a hold: whatever asks leaves the worker file-failed in 16, never refused-locked; and once its
    /// worker's copy is gone it is forgotten with it. Red where the claims read a claim the disk would not give as a hold.
    /// </summary>
    [Fact]
    public async Task AClaimTheDiskWouldNotGive_LeavesItsWorkerForAFileFailure_AndIsForgottenWithItsCopy()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var claim = worker + MutationWorkers.ClaimSuffix;
        var claims = MutationWorkers.CopyClaims(new DeniesReading(harness.FileSystem, claim), harness.Output, harness.Identity);

        await File.WriteAllTextAsync(claim, "{}", cancellationToken);

        var untold = claims.Keeping(new HostCopyFound("w", worker, CopyOrigin.Made, 0));

        Assert.NotNull(untold);
        Assert.Equal(
            (worker, $"The mutation worker's claim file '{claim}' could not be read: Access to the path '{claim}' is denied."),
            (untold.Path, untold.Why));
        Assert.Equal((LegVerdict.FileFailed, HarnessExit.FileFailed), (untold.Verdict, untold.ExitCode));

        claims.Forget(worker);

        Assert.False(File.Exists(claim));
    }

    /// <summary>
    /// A worker is claimed for one sweep at a time, without being made: another sweep is refused while the first holds it,
    /// naming it, and takes it once the first gives it up.
    /// </summary>
    [Fact]
    public async Task AWorker_IsClaimedForOneSweepAtATime_WithoutBeingMade()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var first = RunId.New();
        var second = RunId.New();

        Assert.True(copies.Claim(worker, first).Taken);
        Assert.False(Directory.Exists(worker));
        Assert.Contains(first.Value, copies.HeldBy(worker), StringComparison.Ordinal);

        var refused = copies.Claim(worker, second);

        Assert.False(refused.Taken);
        Assert.Contains(first.Value, refused.HeldBy, StringComparison.Ordinal);

        copies.Release(worker, first);

        Assert.Null(copies.HeldBy(worker));
        Assert.True(copies.Claim(worker, second).Taken);
    }

    /// <summary>
    /// A sweep's copies carry its <c>--force-lock</c> once, as they were made with it: given, a worker another sweep still
    /// holds is taken; not given, it is refused - the one value the claim and the holder it names both read, never a second
    /// one handed to each claim that could say otherwise.
    /// </summary>
    [Fact]
    public async Task ASweepsCopies_ClaimAWorkerAnotherSweepHolds_AsTheForceTheyWereMadeWith()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        WorkerCopies Made(LockForce asking)
            => new(SyncKit.Service(harness), SyncKit.Transport(harness), harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName, LockForceKit.Now(asking, Owned));
        IEnumerable<(string File, LogOwner Owner)> Owned() => new WorkerClaims(harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName).Claims.StoodBeside(worker);

        var before = Made(LockForce.Given);

        Assert.True(Copies(harness).Claim(worker, RunId.New()).Taken);

        var refused = Made(LockForce.Offered).Claim(worker, RunId.New());
        var forced = RunId.New();

        Assert.False(refused.Taken);

        // Taken since the command began, it is refused with the option as without it.
        Assert.False(before.Claim(worker, RunId.New()).Taken);
        Assert.True(Made(LockForce.Given).Claim(worker, forced).Taken);
        Assert.Contains(forced.Value, Copies(harness).HeldBy(worker), StringComparison.Ordinal);
    }

    /// <summary>
    /// Workers that cannot be listed as a sweep given <c>--force-lock</c> begins are said, and none is told as standing, so
    /// none is taken; a tree with no directory of workers tells none and says nothing.
    /// </summary>
    [Fact]
    public async Task WorkersThatCannotBeListed_AreSaid_AndNoneStands_AndATreeWithNoneSaysNothing()
    {
        using var temp = new TempDirectory();
        var (harness, tree) = await PrepareAsync(temp, TestContext.Current.CancellationToken);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var within = Path.GetDirectoryName(worker)!;
        DirectoryClaims Claims(IFileSystem files) => new WorkerClaims(files, harness.Output, harness.Identity, MutationService.CommandName).Claims;

        Assert.Empty(Claims(harness.FileSystem).StoodBeside(MutationWorkers.PathOf(temp.Combine("never-swept"), Variant, 1)));
        Assert.DoesNotContain("could not be listed", harness.StandardError.ToString(), StringComparison.Ordinal);

        Assert.True(Copies(harness).Claim(worker, RunId.New()).Taken);
        Assert.Single(Claims(harness.FileSystem).StoodBeside(worker));

        Assert.Empty(Claims(new UnlistableDirectory(harness.FileSystem, within, () => new UnauthorizedAccessException("Access is denied."))).StoodBeside(worker));
        Assert.Contains(
            $"WARN - '{within}' could not be listed: Access is denied. Nothing another run claimed there is taken by --force-lock.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>A worker a sweep on this machine died holding is released and said; one nobody claimed releases nothing.</summary>
    [Fact]
    public async Task AWorkerASweepDiedHolding_IsReleased_AndOneNobodyClaimedReleasesNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);

        File.WriteAllText(
            worker + MutationWorkers.ClaimSuffix,
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + (int.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"gone\", \"runId\": \"20250101-120000-deadbeef\", \"takenUtc\": \"2025-01-01T12:00:00Z\" }");

        // A claim whose sweep is gone holds the worker from nobody, released or not.
        Assert.Null(copies.HeldBy(worker));
        Assert.Equal("20250101-120000-deadbeef", copies.ReleaseAbandoned(worker)?.RunId);
        Assert.False(File.Exists(worker + MutationWorkers.ClaimSuffix));
        Assert.Null(copies.ReleaseAbandoned(MutationWorkers.PathOf(tree, Variant, 2)));
        Assert.Contains("An earlier run was abandoned", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a removal left aside is told by its name alone, as nothing else is left of it: one spelt as a worker - its
    /// family's key and mark, a hyphen and its number - is a worker's, and a directory named any other way is nobody's.
    /// </summary>
    [Theory]
    [InlineData("357e24cw-1", true)]
    [InlineData("357e24cs-12", true)]
    [InlineData("notes", false)]
    [InlineData("357e24cw", false)]
    [InlineData("357e24cw-01", false)]
    [InlineData("", false)]
    public void OnlyWhatIsSpeltAsAWorker_IsOneARemovalLeftAside(string name, bool worker)
    {
        var harness = new HarnessFactory();

        Assert.Equal(worker, MutationWorkers.CopyClaims(harness.FileSystem, harness.Output, harness.Identity).Names(name));
    }

    /// <summary>
    /// A claim a sweep took while its worker was being removed - a sweep claims before it makes the copy again - is that
    /// sweep's, and stays when whatever removed the copy forgets the claim on it; a claim nobody still running holds
    /// goes, as does one that cannot be read, which says nothing of anybody.
    /// </summary>
    [Fact]
    public async Task AClaimTakenWhileItsWorkerWasRemoved_IsKept_WhereItsSweepStillRuns()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var claims = MutationWorkers.CopyClaims(harness.FileSystem, harness.Output, harness.Identity);
        var taken = MutationWorkers.PathOf(tree, Variant, 1);
        var abandoned = MutationWorkers.PathOf(tree, Variant, 2);
        var unread = MutationWorkers.PathOf(tree, Variant, 3);
        var sweep = RunId.New();

        Assert.True(copies.Claim(taken, sweep).Taken);
        File.WriteAllText(
            abandoned + MutationWorkers.ClaimSuffix,
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + (int.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"gone\", \"runId\": \"20250101-120000-deadbeef\", \"takenUtc\": \"2025-01-01T12:00:00Z\" }");
        File.WriteAllText(unread + MutationWorkers.ClaimSuffix, "{}");

        foreach (var worker in new[] { taken, abandoned, unread })
        {
            claims.Forget(worker);
        }

        Assert.True(File.Exists(taken + MutationWorkers.ClaimSuffix));

        var keeping = claims.Keeping(new HostCopyFound("w", taken, CopyOrigin.Made, 0))!;

        Assert.Contains(sweep.Value, keeping.Why, StringComparison.Ordinal);
        Assert.Equal((WorkerLeftAs.Held, sweep.Value), (keeping.As, keeping.Claim?.RunId));
        Assert.False(File.Exists(abandoned + MutationWorkers.ClaimSuffix));
        Assert.False(File.Exists(unread + MutationWorkers.ClaimSuffix));
    }

    /// <summary>
    /// A worker a sync made is removed with its claim; one gone already is absent, its claim removed with it; a directory
    /// no sync made is no copy, and is left with any claim beside it.
    /// </summary>
    [Fact]
    public async Task AWorkerIsRemovedWithItsClaim_OnlyWhereASyncMadeIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var made = MutationWorkers.PathOf(tree, Variant, 1);
        var gone = MutationWorkers.PathOf(tree, Variant, 2);
        var somebodys = MutationWorkers.PathOf(tree, Variant, 3);

        await copies.SyncAsync(await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken), made, cancellationToken);
        Directory.CreateDirectory(somebodys);
        await File.WriteAllTextAsync(Path.Combine(somebodys, "notes.txt"), "mine", cancellationToken);

        foreach (var worker in new[] { made, gone, somebodys })
        {
            await File.WriteAllTextAsync(worker + MutationWorkers.ClaimSuffix, "{}", cancellationToken);
        }

        Assert.Equal(CopyRemoval.Removed, await copies.RemoveAsync(made, cancellationToken));
        Assert.Equal(CopyRemoval.Absent, await copies.RemoveAsync(gone, cancellationToken));
        Assert.Equal(CopyRemoval.NotACopy, await copies.RemoveAsync(somebodys, cancellationToken));

        Assert.False(Directory.Exists(made));
        Assert.False(File.Exists(made + MutationWorkers.ClaimSuffix));
        Assert.False(File.Exists(gone + MutationWorkers.ClaimSuffix));
        Assert.True(File.Exists(Path.Combine(somebodys, "notes.txt")));
        Assert.True(File.Exists(somebodys + MutationWorkers.ClaimSuffix));
    }

    /// <summary>
    /// A worker is given the dependency sources the sweep read, each by content under its dependency's name and never
    /// the clone's own .git, so the leg's own going - cleaned from under it - takes nothing of the worker's. A sync of
    /// the tree into the worker neither carries nor deletes them; what it keeps of a dependency no longer given is
    /// removed, down to none, while one given again is left as it is; and sources holding no file a copy carries are
    /// still a directory the worker is configured with.
    /// </summary>
    [Fact]
    public async Task AWorkerIsGivenTheDependencySourcesRead_ByContent_AndKeepsNoneNoLongerGiven()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var service = SyncKit.Service(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var googletest = temp.Combine("legs-build", "_deps", "googletest-src");
        var json = temp.Combine("opt", "json");

        temp.WriteFile(Path.Combine("legs-build", "_deps", "googletest-src", "CMakeLists.txt"), "project(googletest)\n");
        temp.WriteFile(Path.Combine("legs-build", "_deps", "googletest-src", "src", "gtest.cc"), "int gtest;\n");
        temp.WriteFile(Path.Combine("legs-build", "_deps", "googletest-src", ".git", "HEAD"), "ref: refs/heads/main\n");
        temp.WriteFile(Path.Combine("opt", "json", "json.hpp"), "#pragma once\n");

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        IReadOnlyList<FetchedReading> read =
        [
            new(new FetchedSource("GOOGLETEST", googletest), await copies.ReadFetchedAsync(googletest, cancellationToken)),
            new(new FetchedSource("JSON", json), await copies.ReadFetchedAsync(json, cancellationToken)),
        ];

        Assert.Equal(["CMakeLists.txt", "src/gtest.cc"], read[0].Files.Paths);
        Assert.Equal("project(googletest)\n".Length + "int gtest;\n".Length, read[0].Bytes);

        await copies.SyncFetchedAsync(read, worker, cancellationToken);

        var kept = FetchedSources.KeptIn(worker, "GOOGLETEST");

        Assert.Equal("project(googletest)\n", File.ReadAllText(Path.Combine(kept, "CMakeLists.txt")));
        Assert.Equal("int gtest;\n", File.ReadAllText(Path.Combine(kept, "src", "gtest.cc")));
        Assert.False(Directory.Exists(Path.Combine(kept, ".git")));
        Assert.Equal("#pragma once\n", File.ReadAllText(Path.Combine(FetchedSources.KeptIn(worker, "JSON"), "json.hpp")));

        // The leg's own are gone, as a clean of the leg takes them: the worker's stay, and a sync of the tree leaves them.
        Directory.Delete(googletest, recursive: true);
        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        Assert.Equal("int gtest;\n", File.ReadAllText(Path.Combine(kept, "src", "gtest.cc")));

        // Given one of the two again: what it keeps of the other goes, and what it keeps of this one is left as it
        // is, never removed to be made again.
        var header = Path.Combine(FetchedSources.KeptIn(worker, "JSON"), "json.hpp");
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        File.SetLastWriteTimeUtc(header, written);
        await copies.SyncFetchedAsync([read[1]], worker, cancellationToken);

        Assert.False(Directory.Exists(kept));
        Assert.Equal(written, File.GetLastWriteTimeUtc(header));

        // Given none, it keeps none: the directory it kept them in goes with them.
        await copies.SyncFetchedAsync([], worker, cancellationToken);

        Assert.False(Directory.Exists(FetchedSources.KeptIn(worker)));

        // A worker that keeps none is given none, and nothing is made in it.
        var other = MutationWorkers.PathOf(tree, Variant, 2);

        await copies.SyncAsync(await service.ReadSourceAsync(tree, cancellationToken), other, cancellationToken);
        await copies.SyncFetchedAsync([], other, cancellationToken);

        Assert.False(Directory.Exists(FetchedSources.KeptIn(other)));

        // Sources that hold no file a copy carries - a clone's own .git alone - are a directory the leg's build has all
        // the same, and the worker is configured with its own: so it is made, empty.
        var bare = temp.Combine("opt", "bare");

        temp.WriteFile(Path.Combine("opt", "bare", ".git", "HEAD"), "ref: refs/heads/main\n");
        await copies.SyncFetchedAsync([new(new FetchedSource("BARE", bare), await copies.ReadFetchedAsync(bare, cancellationToken))], other, cancellationToken);

        Assert.Empty(Directory.EnumerateFileSystemEntries(FetchedSources.KeptIn(other, "BARE")));
    }

    /// <summary>
    /// Dependency sources that moved since the sweep read them stop the worker being given them, as a tree that moved
    /// stops its copy; and ones that are gone are never read as none.
    /// </summary>
    [Fact]
    public async Task DependencySourcesThatMovedSinceTheyWereRead_AreNotGiven_AndOnesGoneAreNotReadAsNone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var json = temp.Combine("opt", "json");
        var header = temp.WriteFile(Path.Combine("opt", "json", "json.hpp"), "#pragma once\n");

        await copies.SyncAsync(await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        var read = new FetchedReading(new FetchedSource("JSON", json), await copies.ReadFetchedAsync(json, cancellationToken));

        File.WriteAllText(header, "#pragma twice\n");

        var moved = await Assert.ThrowsAsync<HarnessException>(() => copies.SyncFetchedAsync([read], worker, cancellationToken));

        Assert.Equal(LegExit.InputsMoved, moved.ExitCode);
        Assert.Contains($"'json.hpp' changed after '{json}' was read for this command", moved.Message, StringComparison.Ordinal);

        Directory.Delete(json, recursive: true);

        Assert.Equal(LegExit.InputsMoved, (await Assert.ThrowsAsync<HarnessException>(() => copies.ReadFetchedAsync(json, cancellationToken))).ExitCode);
    }

    /// <summary>
    /// A sweep stopped stops the reading of a dependency's sources, and the giving of them to a worker - before any is
    /// carried, and before anything the worker kept of one no longer given is removed. Each is asked with the token a
    /// stop cancels, never left to run on.
    /// </summary>
    [Fact]
    public async Task ASweepStopped_StopsTheReadingAndTheGivingOfDependencySources()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var copies = Copies(harness);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var json = temp.Combine("opt", "json");
        var kept = Path.Combine(FetchedSources.KeptIn(worker, "JSON"), "json.hpp");
        var stopped = new CancellationToken(canceled: true);

        temp.WriteFile(Path.Combine("opt", "json", "json.hpp"), "#pragma once\n");
        await copies.SyncAsync(await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);

        var read = new FetchedReading(new FetchedSource("JSON", json), await copies.ReadFetchedAsync(json, cancellationToken));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copies.ReadFetchedAsync(json, stopped));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copies.SyncFetchedAsync([read], worker, stopped));
        Assert.False(File.Exists(kept), "the worker was given them though the sweep was stopped");

        await copies.SyncFetchedAsync([read], worker, cancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copies.SyncFetchedAsync([], worker, stopped));
        Assert.True(File.Exists(kept), "what the worker kept was removed though the sweep was stopped");
    }

    /// <summary>
    /// A claim that cannot be removed with its worker claims nothing once the worker is gone: it is said, with its
    /// file, and the removal that went through is still the answer.
    /// </summary>
    [Fact]
    public async Task AClaimThatCannotBeRemovedWithItsWorker_IsSaid_AndTheWorkerIsStillRemoved()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, tree) = await PrepareAsync(temp, cancellationToken);
        var worker = MutationWorkers.PathOf(tree, Variant, 1);
        var claim = worker + MutationWorkers.ClaimSuffix;

        await Copies(harness).SyncAsync(await SyncKit.Service(harness).ReadSourceAsync(tree, cancellationToken), worker, cancellationToken);
        await File.WriteAllTextAsync(claim, "{}", cancellationToken);

        var stuck = new KeepsFile(harness.FileSystem, claim);
        var copies = new WorkerCopies(SyncKit.Service(harness), SyncKit.Transport(harness), stuck, harness.Output, harness.Identity, MutationService.CommandName);

        Assert.Equal(CopyRemoval.Removed, await copies.RemoveAsync(worker, cancellationToken));
        Assert.False(Directory.Exists(worker));
        Assert.Contains(
            $"check-mutations: WARN - The claim file '{claim}' of a mutation worker that was removed could not be removed, and is yours to remove: it is held.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>A disk that will not delete one file.</summary>
    private sealed class KeepsFile(IFileSystem inner, string kept) : PassThroughFileSystem(inner)
    {
        public override void DeleteFile(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("it is held.");
            }

            base.DeleteFile(path);
        }
    }

    private static WorkerCopies Copies(HarnessFactory harness)
        => new(SyncKit.Service(harness), SyncKit.Transport(harness), harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName);

    /// <summary>The real file system, except that the file at <paramref name="denied"/> cannot be read, as one this user may not read.</summary>
    private sealed class DeniesReading(IFileSystem inner, string denied) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.")
                : base.OpenRead(path);
    }

    /// <summary>A disk that keeps which directories were weighed.</summary>
    private sealed class Weighs(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Weighed { get; } = [];

        public override long DirectorySize(string path)
        {
            Weighed.Add(path);
            return base.DirectorySize(path);
        }
    }

    /// <summary>
    /// Writes <paramref name="relative"/> into <paramref name="tree"/> and commits it, tracked though the tree's ignore
    /// rules cover build/: a file git tracks is one no ignore rule withholds from a sync.
    /// </summary>
    private static async Task TrackAsync(HarnessFactory harness, string tree, string relative, string text, CancellationToken cancellationToken)
    {
        var file = Path.Combine(tree, relative);

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, text, cancellationToken);

        Assert.True((await harness.GitClient.RunAsync(tree, ["add", "--force", "--", relative.Replace('\\', '/')], cancellationToken: cancellationToken)).Succeeded);
        await harness.CommitAllAsync(tree, $"track {relative}", cancellationToken);
    }

    /// <summary>A tree in a repository of its own, in <paramref name="temp"/>, so the workers beside it are in it too.</summary>
    private static async Task<(HarnessFactory Harness, string Tree)> PrepareAsync(
        TempDirectory temp,
        CancellationToken cancellationToken,
        HarnessConfig? config = null)
    {
        var harness = new HarnessFactory();
        var tree = temp.Combine("tree");

        temp.WriteFile(Path.Combine("tree", "src", "a.c"), "a\n");
        temp.WriteFile(Path.Combine("tree", "src", "b.c"), "b\n");
        temp.WriteFile(Path.Combine("tree", ".gitignore"), "build/\n");

        await harness.InitializeHarnessAsync(tree, cancellationToken, config ?? new HarnessConfig());
        await harness.CommitAllAsync(tree, "initial", cancellationToken);

        return (harness, tree);
    }
}
