using System.Globalization;
using NSubstitute;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// Carrying one run's kept artifacts to a host, which is the half of a round trip that crosses a
/// machine. What it must never do is report a transfer for a run that kept nothing, because the
/// step that would have read the payload is on the other side of it.
/// </summary>
public sealed class ArtifactCarryTests
{
    private const string RunId = "20260917-100000-0a1b2c3d";

    /// <summary>A grouped action, because a grouped one is the case the walk has to reach.</summary>
    private const string Action = "real-examples/sqlite/roundtrip";

    /// <summary>The leg that produced what is carried.</summary>
    private const string Leg = "lin-gcc-release";

    /// <summary>
    /// The refusal has to come before the hosts are measured. Placed after, a repository whose legs
    /// all run on this machine answers "no host needs a copy" and a mistyped run id reads as a
    /// transfer that simply had nothing to do.
    /// </summary>
    [Fact]
    public async Task ARunThatKeptNothing_IsRefusedByName_EvenWithNoHostToCarryItTo()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        var outcome = await service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = "20200101-000000-deadbeef" },
            [],
            cancellationToken);

        Assert.Equal(HarnessExit.UsageError, outcome.ExitCode);
        Assert.Contains("20200101-000000-deadbeef", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("has kept anything", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And a run that did keep something is not refused, so the rule above is about the run rather
    /// than about the option. This is the positive half: the walk finds a grouped action's
    /// artifacts at whatever depth the author put them.
    /// </summary>
    [Fact]
    public async Task ARunThatKeptSomething_InAGroupedAction_IsFound()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        var kept = Path.Combine(
            temp.Path,
            HarnessLayout.ActionArtifactsRelative(Action, RunId, Leg),
            "pack");

        Directory.CreateDirectory(kept);
        await File.WriteAllTextAsync(Path.Combine(kept, "payload.txt"), "carried", cancellationToken);

        var outcome = await service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            cancellationToken);

        // No host to carry it to here, which is the honest answer once the run itself is found.
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.DoesNotContain("has kept anything", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An action grouped sixty directories deep keeps its run's artifacts where they are found: the walk goes each
    /// directory once, on a stack of its own, with no depth it stops at. Held to thirty two, a run whose action was
    /// grouped deeper was refused as one that kept nothing.
    /// </summary>
    [Fact]
    public async Task ArtifactsSixtyDeep_AreFound()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);
        var action = string.Join('/', [.. Enumerable.Repeat("g", 59), "probe"]);
        var kept = Path.Combine(temp.Path, HarnessLayout.ActionArtifactsRelative(action, RunId, Leg), "pack");

        Directory.CreateDirectory(kept);
        await File.WriteAllTextAsync(Path.Combine(kept, "payload.txt"), "carried", cancellationToken);

        var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.DoesNotContain("has kept anything", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// One direction or the other. Asked for both, which one this runs in is undecided, and picking
    /// either would be picking for the reader.
    /// </summary>
    [Fact]
    public async Task CarryingAndPullingAtOnce_IsRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            ["some/file"],
            cancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("--artifact", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("--pull", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An ordinary sync is unaffected: the option is absent, so nothing about artifacts is asked or
    /// answered.
    /// </summary>
    [Fact]
    public async Task AnOrdinarySync_IsUnchangedByAnyOfThis()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
    }

    /// <summary>
    /// A consuming step names the producer through the run's artifacts, which hold one directory per
    /// leg. This leg's own is the wrong half of the question for a round trip, whose whole point is
    /// that what was built on one machine runs on another.
    /// </summary>
    [Fact]
    public void AStepCanNameAnotherLegsArtifacts_ThroughTheRunsOwn()
    {
        var paths = new LegPaths("/tree", "/tree/build/v")
        {
            ActionBuild = "/tree/a/build/run1/lin",
            ActionArtifacts = "/tree/a/artifacts/run1/lin",
            RunArtifacts = "/tree/a/artifacts/run1",
        };

        Assert.Equal(
            "/tree/a/artifacts/run1/win-msvc-release/pack/payload.txt",
            LegPathNames.Expand("{runArtifacts}/win-msvc-release/pack/payload.txt", paths, "step"));

        // And this leg's own is still reachable, and is not the same directory.
        Assert.Equal("/tree/a/artifacts/run1/lin", LegPathNames.Expand("{actionArtifacts}", paths, "step"));
    }

    /// <summary>
    /// An empty name is the option asked for, not the option absent. Read as absent it would fall
    /// through to an ordinary sync, which deletes on every host whatever this tree does not have -
    /// so a script whose run id variable is unset would ask to carry one run's files and overwrite
    /// each host's checkout instead.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CarryingARunWithNoName_IsRefused_RatherThanReadAsNoArtifactAtAll(string unset)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = unset },
            [],
            cancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("--artifact", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("empty name", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the same empty name does not slip past the two-directions refusal either, which is the
    /// other way that value turns one command into a different one.
    /// </summary>
    [Fact]
    public async Task CarryingARunWithNoName_WhilePulling_IsStillRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = string.Empty },
            ["some/file"],
            cancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("empty name", refusal.Message, StringComparison.Ordinal);

        // And on its own the two-directions refusal answers for it too, because what decides that
        // one is whether --artifact was given at all rather than what it was given.
        var both = Assert.Throws<HarnessException>(
            () => new SyncOptions { Artifact = string.Empty }.RefuseWhenPullingAndCarrying(["some/file"]));

        Assert.Contains("--pull", both.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What is under an action's build directory is the working space of a run in flight, or of one
    /// that was killed before it could clear its own. It can hold anything a build holds, a
    /// directory called artifacts among them, and none of it is what a run kept.
    /// </summary>
    [Fact]
    public async Task WhatSitsInsideAnActionsWorkingSpace_IsNotWhatTheRunKept()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        // A build tree left behind by a killed run, which happens to hold this shape inside it.
        var inside = Path.Combine(
            temp.Path,
            HarnessLayout.ActionBuildRelative(Action, RunId, Leg),
            "pack",
            HarnessLayout.ActionArtifactsDirectoryName,
            RunId,
            Leg);

        Directory.CreateDirectory(inside);
        await File.WriteAllTextAsync(Path.Combine(inside, "payload.txt"), "scratch", cancellationToken);

        var outcome = await service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            cancellationToken);

        Assert.Equal(HarnessExit.UsageError, outcome.ExitCode);
        Assert.Contains("has kept anything", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A kept file standing on a copy that holds the same, and otherwise only in whether it can be run, is carried again; and
    /// a carry stopped before it wrote says of it that this is what differs, never that it holds what was kept. Red where the
    /// two were told alike by content alone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeptFileThatStandsThereAndCannotBeRunAsKept_IsCarriedAgain_OrSaidSo(bool stopped)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var running = new Dictionary<string, bool>(StringComparer.Ordinal);
        var again = false;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 2,
            whileWriting: () => again && stopped ? Task.FromException(SyncRefusals.Unmade("'pack' is a link, which a sync never goes through.")) : Task.CompletedTask,
            running: running,
            runningHere: new Dictionary<string, bool>(StringComparer.Ordinal) { [KeptAt(0)] = true, [KeptAt(1)] = false });

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);
        Assert.Equal((true, false), (running[KeptAt(0)], running[KeptAt(1)]));

        running[KeptAt(0)] = false;
        carriage.Transport.Written.Clear();
        again = true;

        var outcome = await CarryAsync();

        if (!stopped)
        {
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal([KeptAt(0)], carriage.Transport.Written);
            Assert.True(running[KeptAt(0)]);

            return;
        }

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.EndsWith(
            "artifacts are not there as they were kept and a step reading them would measure something else. Carry the run again, or remove them before "
            + $"running anything that reads them: {KeptAt(0)} (holding what the run kept, and otherwise in whether it can be run), {KeptAt(1)}",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A file pulled from a copy lands as one that can be run where the copy says so; and as what stands here is, where what
    /// the copy says means nothing - a mount that shows every file as one that can. Red where the pull took each file's own
    /// word whatever the copy's file system keeps.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFilePulled_IsMadeOneThatCanBeRun_OnlyWhereTheCopySayingSoMeansIt(bool meansNothing)
    {
        const string Tool = "out/tool";

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var here = new Dictionary<string, bool>(StringComparer.Ordinal) { [Tool] = false };
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            running: new Dictionary<string, bool>(StringComparer.Ordinal) { [Tool] = true },
            runningMeansNothing: meansNothing,
            runningHere: here);

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, Tool), "built", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [Tool], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("built", await File.ReadAllTextAsync(temp.Combine(Tool), cancellationToken));
        Assert.Equal(!meansNothing, here[Tool]);
    }

    /// <summary>
    /// A dry run changes nothing. The carry was the one write to a host with no such branch, so a
    /// preview wrote the whole artifact set to every host and then reported that nothing had been
    /// changed - the one command whose contract is to change nothing, denying what it just did.
    /// </summary>
    [Fact]
    public async Task ADryRunCarriesNothing_AndSaysWhatItWouldHaveCarried()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions(DryRun: true) { Artifact = RunId },
            [],
            cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Empty(carriage.Transport.Written);
        Assert.False(File.Exists(Path.Combine(carriage.Copy, KeptAt(0))));

        var said = Assert.Single(
            outcome.Details ?? [],
            line => line.Contains("would carry", StringComparison.Ordinal));

        Assert.Contains(RunId, said, StringComparison.Ordinal);
    }

    /// <summary>
    /// The return leg of the same trip, and the same branch: a pull is the other one-way direction,
    /// and it had no dry-run branch either, so a preview read files off every host and wrote them
    /// into this tree before reporting that nothing had been changed.
    /// </summary>
    [Fact]
    public async Task ADryRunBringsNothingBack_AndSaysWhatItWouldHaveBrought()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        // Something a real pull would find, so what is asserted below is that it did not run rather
        // than that it could not.
        const string There = "out/report.txt";
        var over = Path.Combine(carriage.Copy, "out");
        Directory.CreateDirectory(over);
        await File.WriteAllTextAsync(Path.Combine(over, "report.txt"), "measured", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions(DryRun: true),
            [There],
            cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(File.Exists(Path.Combine(temp.Path, "out", "report.txt")));

        Assert.Contains(
            outcome.Details ?? [],
            line => line.Contains("would bring back", StringComparison.Ordinal));
    }

    /// <summary>
    /// A pull naming a directory says, host by host, each file it brought back - the path a later command takes - and how
    /// many in all, since nobody counted what the directory held; its dry run asks the host what the directory holds and
    /// names the same files, bringing none.
    /// </summary>
    [Fact]
    public async Task APullOfADirectory_NamesEachFileItBroughtBack_AndItsDryRunNamesThemAndBringsNone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);
        var over = Path.Combine(carriage.Copy, "out", "deep");
        Directory.CreateDirectory(over);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out", "report.txt"), "measured", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(over, "b.txt"), "b", cancellationToken);

        var dry = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: true), ["out/"], cancellationToken);

        Assert.Equal(HarnessExit.Success, dry.ExitCode);
        Assert.Equal("1 host(s) inspected; nothing was changed", dry.Message);
        Assert.Equal(2, dry.Details!.Count(line => line is "  out/deep/b.txt" or "  out/report.txt"));
        Assert.Contains(dry.Details!, line => line.Contains(": would bring back 2 file(s) from '", StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")));

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("2 file(s) brought back from 1 host(s)", outcome.Message);
        Assert.Contains(outcome.Details!, line => line.EndsWith(": brought back 2 file(s)", StringComparison.Ordinal));
        Assert.Equal(["  out/deep/b.txt", "  out/report.txt"], outcome.Details!.Where(line => line.StartsWith("  ", StringComparison.Ordinal)));
        Assert.Equal("measured", await File.ReadAllTextAsync(Path.Combine(temp.Path, "out", "report.txt"), cancellationToken));
        Assert.Equal("b", await File.ReadAllTextAsync(Path.Combine(temp.Path, "out", "deep", "b.txt"), cancellationToken));
    }

    /// <summary>
    /// With --pull-by-host a pull from one host lands its files under the host's kind and name too ('ssh/vps/'), each named
    /// where it landed; and one that stops part way names each file it had brought back, and each it had not, where it
    /// lands so. Red where one host's pull landed at its own paths, or a stopped pull's files were named at their own.
    /// </summary>
    /// <param name="failsAt">The read that fails, counting from one, or zero for none.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task APullByHostFromOneHost_LandsUnderItsKindAndName_AStoppedOneNamingItsFilesSo(int failsAt)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, failsRead: failsAt);
        string[] kept = ["out/a.txt", "out/b.txt", "out/c.txt"];

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out"));

        foreach (var file in kept)
        {
            await File.WriteAllTextAsync(Path.Combine(carriage.Copy, file), file, cancellationToken);
        }

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { PullByHost = true }, ["out/"], cancellationToken);
        var brought = failsAt == 0 ? kept : kept[..(failsAt - 1)];

        string[] said = failsAt == 0
            ? ["ssh vps: brought back 3 file(s)", .. kept.Select(file => $"  ssh/vps/{file}")]
            : [
                $"ssh vps: brought back {brought.Length} of 3 file(s) before the pull stopped, each left where it was written:",
                .. brought.Select(file => $"  ssh/vps/{file}"),
                "ssh vps: not brought back:",
                .. kept[(failsAt - 1)..].Select(file => $"  ssh/vps/{file}"),
            ];

        Assert.Equal(failsAt == 0 ? HarnessExit.Success : HarnessExit.HostUnavailable, outcome.ExitCode);
        Assert.Equal(said, outcome.Details);
        Assert.Equal(brought, kept.Where(file => File.Exists(Path.Combine(temp.Path, "ssh", "vps", file))));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")), "A file landed at its own path.");
    }

    /// <summary>
    /// A pull that stops part way says so, with each file it had brought back by then - left where it was written - and
    /// each it had not, and fails as what stopped it does. Raised as the one failure it stopped at, a directory here was
    /// left holding part of what the host kept, and nothing said which part.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task APullThatStopsPartWay_NamesEachFileItBroughtBack_AndEachItDidNot(int failsAt)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, failsRead: failsAt);
        string[] kept = ["out/a.txt", "out/b.txt", "out/c.txt"];

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out"));

        foreach (var file in kept)
        {
            await File.WriteAllTextAsync(Path.Combine(carriage.Copy, file), file, cancellationToken);
        }

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);
        var brought = kept[..(failsAt - 1)];
        var stoppedAt = $"the link dropped reading '{kept[failsAt - 1]}'";

        Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);
        Assert.Equal(failsAt == 1 ? stoppedAt : $"the pull from ssh vps stopped part way: {stoppedAt}", outcome.Message);
        Assert.Equal(
            [
                $"ssh vps: brought back {brought.Length} of 3 file(s) before the pull stopped{(failsAt == 1 ? string.Empty : ", each left where it was written:")}",
                .. brought.Select(file => $"  {file}"),
                "ssh vps: not brought back:",
                .. kept[(failsAt - 1)..].Select(file => $"  {file}"),
            ],
            outcome.Details);
        Assert.Equal(brought, kept.Where(file => File.Exists(Path.Combine(temp.Path, file))));
    }

    /// <summary>
    /// A pull a host's agent could not read what it names for ends in the code of a file that could not be read (3), the
    /// host's words said, whichever request met it: the read of a file named, or the listing of a directory named, asked
    /// before any file crosses. Red where the listing's end went out as the agent's own 16, a file failure of this machine's.
    /// </summary>
    /// <param name="named">What the pull names, which the host cannot read.</param>
    /// <param name="operation">The request that meets it.</param>
    [Theory]
    [InlineData("out/a.txt", "pull")]
    [InlineData("out/", "list")]
    public async Task APullOfWhatTheHostCannotRead_EndsAsAFileUnread_WhicheverRequestMetIt(string named, string operation)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, unread: named);

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out", "a.txt"), "a", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [named], cancellationToken);

        Assert.Equal(
            (LegExit.InputsMoved, $"ssh vps: '{operation}' exited {HarnessExit.FileFailed}: '{named}' could not be read: it is held."),
            (outcome.ExitCode, outcome.Message));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")), "A file crossed.");
    }

    /// <summary>
    /// A kept artifact this machine cannot read to carry it ends the carry as a file of the tree a sync cannot read does (3),
    /// naming it and what to wait for, the file before it taken back. Red where it ended as a file failure the harness met (16).
    /// </summary>
    [Fact]
    public async Task ACarryOfAnArtifactThisMachineCannotRead_EndsAsAFileUnread()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var held = Path.Combine(temp.Path, KeptAt(1).Replace('/', Path.DirectorySeparatorChar));
        var files = new HeldThrough(new HarnessFactory().FileSystem, new RefusingRead(path => path == held, "the artifact is held"));
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 2, fileSystem: files);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(
            (LegExit.InputsMoved, $"'{KeptAt(1)}' could not be read on {HostId.Local} to be copied to ssh vps: the artifact is held. Run again once it can be read."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([KeptAt(0)], carriage.Transport.Deleted);
    }

    /// <summary>
    /// A directory of what a run kept that this machine cannot list - the run's own, the one every action is in, or a group's on
    /// the way to a grouped action - ends the carry
    /// as a kept file it cannot read does (3), naming it and what to wait for, before any host is asked anything. Red where the
    /// listing's failure went out as a file failure of the harness's own (16), in the system's words alone, or named another
    /// directory than the one shut.
    /// </summary>
    /// <param name="which">The directory shut: the run's own, the actions' root, or a group's below it.</param>
    [Theory]
    [InlineData("run")]
    [InlineData("actions")]
    [InlineData("group")]
    public async Task ACarryOfArtifactsThisMachineCannotList_EndsAsAFileUnread_NamingTheDirectory(string which)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var shut = which switch
        {
            "run" => PathPatterns.Normalize(Path.GetDirectoryName(HarnessLayout.ActionArtifactsRelative(Action, RunId, Leg))!),
            "actions" => PathPatterns.Normalize(HarnessLayout.RunnerActionsDirectoryRelative),
            _ => PathPatterns.Normalize(Path.Combine(HarnessLayout.RunnerActionsDirectoryRelative, "group", "inner")),
        };

        Directory.CreateDirectory(temp.Combine(Path.Combine(HarnessLayout.RunnerActionsDirectoryRelative, "group", "inner", "action")));

        var files = new UnlistedAt(new HarnessFactory().FileSystem, Path.Combine(temp.Path, shut.Replace('/', Path.DirectorySeparatorChar)));
        var carriage = await WithAHostAsync(temp, cancellationToken, fileSystem: files);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(
            (LegExit.InputsMoved, $"'{shut}' could not be listed for what run '{RunId}' kept: the directory is shut. Run again once it can be read."),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(outcome.Details ?? []);
        Assert.Equal(0, carriage.Transport.Inspections);
        Assert.Empty(carriage.Transport.HeldAsked);

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "so a file a machine could not read ends `3` whichever request met it, a kept artifact this machine cannot read to carry it, "
                + "and a directory of kept artifacts it cannot list, among them (`SyncRefusals.Unread`),"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The real file system, save that it lists nothing of <paramref name="directory"/>: one this process may not read.</summary>
    private sealed class UnlistedAt(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => path == directory ? throw new UnauthorizedAccessException("the directory is shut") : base.EnumerateFiles(path, recursive);

        public override IEnumerable<string> EnumerateDirectories(string path)
            => path == directory ? throw new UnauthorizedAccessException("the directory is shut") : base.EnumerateDirectories(path);
    }

    /// <summary>
    /// A file named that is not there stops the pull in its own words alone, refused (13) as what stands in the pull's way -
    /// no command failed, and pulling again meets it again: there is nothing else to account for. Red where it stopped as a
    /// leg's failure (20).
    /// </summary>
    [Fact]
    public async Task APullOfOneFileThatIsNotThere_IsRefusedInThatFilesWordsAlone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/absent.txt"], cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.StartsWith("'out/absent.txt' is not in '", outcome.Message, StringComparison.Ordinal);
        Assert.Empty(outcome.Details ?? []);
    }

    /// <summary>
    /// A pull from a host that holds no copy - never synced, or removed since - is refused (13) saying nothing is at the path
    /// there, whether it names a file or a directory, on a dry run that lists one too, and through a host's agent as here.
    /// Red where git was started in the copy first, which failed as a program that could not start (14).
    /// </summary>
    [Theory]
    [InlineData("out/absent.txt", false, false)]
    [InlineData("out/", false, false)]
    [InlineData("out/", true, false)]
    [InlineData("out/absent.txt", false, true)]
    [InlineData("out/", false, true)]
    public async Task APullFromAHostThatHoldsNoCopy_IsRefusedSayingNothingIsThere(string named, bool dryRun, bool throughAnAgent)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, throughAnAgent: throughAnAgent);

        carriage.Harness.FileSystem.DeleteDirectory(carriage.Copy);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), [named], cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);

        // A host spells its copy from its own home; what it says of it is one sentence, here as there.
        Assert.Contains($"'{named}' is not in '", outcome.Message, StringComparison.Ordinal);
        Assert.Contains($"{Path.GetFileName(carriage.Copy)}': nothing is at that path there.", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run's program carried from a linked worktree, whose '.git' is a file, lands on the host's copy as one that can be run,
    /// over the transports a carry really goes by; and one that lost it there is mended by the next carry. Red where the tree
    /// carried from was asked through the door to a copy's git, which refuses that file, and every program landed as none.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProgramCarriedFromALinkedWorktree_LandsAsOneThatCanBeRun(bool throughAnAgent)
    {
        const UnixFileMode Plain = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, throughAnAgent: throughAnAgent);
        var worktrees = temp.Combine(".harness-config", "worktrees");
        var worktree = Path.Combine(worktrees, "aside");
        var copy = HostCopies.ForWorktree(carriage.Copy, HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), worktrees, worktree, StringComparison.Ordinal));

        await carriage.Harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "-b", "aside", worktree], cancellationToken);
        Assert.True(File.Exists(Path.Combine(worktree, ".git")));

        var kept = Path.Combine(worktree, KeptAt(0));
        var landed = Path.Combine(copy, KeptAt(0));

        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        await File.WriteAllTextAsync(kept, "carried", cancellationToken);
        Set(kept, Plain | UnixFileMode.UserExecute);

        try
        {
            await SyncKit.Transport(carriage.Harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            await CarriedAsync();

            Set(landed, Plain);
            await CarriedAsync();
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }

        async Task CarriedAsync()
        {
            var outcome = await carriage.Service.SyncHostsAsync(worktree, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

            Assert.Equal((HarnessExit.Success, string.Empty), (outcome.ExitCode, outcome.Succeeded ? string.Empty : outcome.Message));
            Assert.Equal("carried", await File.ReadAllTextAsync(landed, cancellationToken));

            // Windows keeps no such thing: the carry from such a tree is all it can show.
            Assert.Equal(!OperatingSystem.IsWindows(), carriage.Harness.FilePermissions.IsRecordedExecutable(landed));
        }

        static void Set(string path, UnixFileMode mode)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, mode);
            }
        }
    }

    /// <summary>
    /// A link below a directory a pull names is said in the command's own report, by name, on a dry run as on a real
    /// one; and a directory holding nothing but links is refused (13) as what stands in the pull's way, saying how many it
    /// passed over, where "holds no file" alone would have sent whoever read it to look for files that are there, behind a link.
    /// </summary>
    [Fact]
    public async Task ALinkBelowAPulledDirectory_IsSaidInTheReport_AndADirectoryOfNothingButLinksIsRefusedSayingSo()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out"));
        Directory.CreateDirectory(Path.Combine(carriage.Copy, "only"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out", "report.txt"), "measured", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(elsewhere.Path, "secret.txt"), "not the copy's", cancellationToken);
        TestLinks.DirectoryLink(Path.Combine(carriage.Copy, "out", "linked"), elsewhere.Path);
        TestLinks.DirectoryLink(Path.Combine(carriage.Copy, "only", "linked"), elsewhere.Path);

        const string Said = "ssh vps: 'out/linked/' is a link, never followed, so nothing was brought back for it";

        var dry = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: true), ["out/"], cancellationToken);
        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

        Assert.Equal((HarnessExit.Success, HarnessExit.Success), (dry.ExitCode, outcome.ExitCode));
        Assert.Contains(Said, dry.Details!);
        Assert.Contains(Said, outcome.Details!);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out", "linked")), "What a link leads to was brought back.");

        var failure = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["only/"], cancellationToken);

        Assert.Equal(HarnessExit.Refused, failure.ExitCode);
        Assert.Equal(
            $"'only/' holds no file in '{carriage.Copy}' on ssh vps, only 1 link(s), which are never followed: nothing to bring back from it.",
            failure.Message);
    }

    /// <summary>
    /// A directory a pull names is asked of the host with forward separators the whole way along, however this machine's
    /// separators typed it: a shell on Windows completes each part of a path with a backslash, and a host that is not
    /// Windows read 'out\deep' as one name, of a directory that is not there. A backslash is typed as a separator only on a
    /// machine whose separator it is; elsewhere it is a character of a name (the next row).
    /// </summary>
    [Theory]
    [InlineData("out\\deep\\")]
    [InlineData("out/deep\\")]
    [InlineData("out\\deep/")]
    [InlineData("out/deep/")]
    public async Task ADirectoryThePullNames_IsAskedOfTheHostWithForwardSeparators_HoweverItWasTyped(string typed)
    {
        Assert.SkipWhen(typed.Contains('\\', StringComparison.Ordinal) && !PathContainment.IsSeparator('\\'), "A backslash parts names only where it is the system's separator.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out", "deep"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out", "deep", "b.txt"), "b", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [typed], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["out/deep"], carriage.Transport.Listed);
        Assert.Contains("  out/deep/b.txt", outcome.Details!);
        Assert.Equal("b", await File.ReadAllTextAsync(Path.Combine(temp.Path, "out", "deep", "b.txt"), cancellationToken));
    }

    /// <summary>
    /// The architecture says how a pull's directory is asked of the host as the code asks it: with this machine's separators
    /// written '/' by their one owner, a directory named by one of them at its end - never with every backslash turned,
    /// however it was typed, which on Linux and macOS would part a name. Red where the account said the old reading.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysAPullsDirectoryIsAskedWithThisMachinesSeparators()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            Prose.Words(
                $"It is asked of the host with this machine's separators written `/` (`{nameof(PathContainment)}.{nameof(PathContainment.Forward)}`), "
                + $"and it names a directory by one of them at its end (`{nameof(SyncPull)}.{nameof(SyncPull.NamesADirectory)}`)"),
            architecture,
            StringComparison.Ordinal);
        Assert.DoesNotContain("however it was typed", architecture, StringComparison.Ordinal);
    }

    /// <summary>
    /// The README says what names a pull's directory as the code reads it: a '/' at its end, and on Windows a '\' too
    /// (<see cref="SyncPull.NamesADirectory"/>, by this machine's separators). Red where it said the '/' alone.
    /// </summary>
    [Fact]
    public void TheReadme_SaysAPullsDirectoryIsNamedByASeparatorAtItsEnd_OnWindowsABackslashToo()
    {
        Assert.Contains(
            Prose.Words("or every file below a directory named with a `/` at its end (on Windows a `\\` too)"),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture says what names a pull's directory as the code reads it, as the README does: a '/' at its end, and
    /// on Windows a '\' too (<see cref="SyncPull.NamesADirectory"/>). Red where it said the '/' alone.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysAPullsDirectoryIsNamedByASeparatorAtItsEnd_OnWindowsABackslashToo()
    {
        Assert.Contains(
            Prose.Words("A path ending with `/` (on Windows a `\\` too) names a directory instead"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// On Linux and macOS a backslash a pull names is a character of a name, as their shells spell it: 'out\deep/' names
    /// the one directory 'out\deep', asked of the host as it is and brought back as one name, never 'out' and 'deep' -
    /// the one owner of a path's separators (PathContainment.Forward) turns only this system's, and a name ending with a
    /// backslash names a file. Red where a backslash was turned to '/' on every system: the pull asked for 'out/deep', which
    /// is not there. Windows reads the backslash as a separator (the row above).
    /// </summary>
    [Fact]
    public async Task ADirectoryThePullNamesHoldingABackslash_IsOneNameWhereTheSystemReadsItSo()
    {
        Assert.SkipWhen(PathContainment.IsSeparator('\\'), "Only a system whose separator is '/' alone holds a backslash in a name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out\\deep"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out\\deep", "b.txt"), "b", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out\\deep/"], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["out\\deep"], carriage.Transport.Listed);
        Assert.Contains("  out\\deep/b.txt", outcome.Details!);
        Assert.Equal("b", await File.ReadAllTextAsync(Path.Combine(temp.Path, "out\\deep", "b.txt"), cancellationToken));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")), "A backslash was read as a separator.");

        // A name ending with a backslash is a file's here, never a directory's.
        Assert.False(SyncPull.NamesADirectory("out\\deep\\"));
    }

    /// <summary>
    /// A directory a pull names is walked as it is spelt: a link along its path, or the directory itself being one, is
    /// followed as it is for a file named - a build directory pointed at another volume is ordinary - and what comes
    /// back lands at the path that was named, where the link leads into no place the isolation hides. Only a link below
    /// the directory named is passed over.
    /// </summary>
    [Theory]
    [InlineData("out/", new[] { "out/deep/b.txt", "out/report.txt" })]
    [InlineData("out/deep/", new[] { "out/deep/b.txt" })]
    public async Task ADirectoryThePullNames_ThatIsALink_OrLiesBelowOne_IsWalkedAsItIsSpelt(string named, string[] brought)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        Directory.CreateDirectory(Path.Combine(elsewhere.Path, "deep"));
        await File.WriteAllTextAsync(Path.Combine(elsewhere.Path, "report.txt"), "measured", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(elsewhere.Path, "deep", "b.txt"), "b", cancellationToken);
        TestLinks.DirectoryLink(Path.Combine(carriage.Copy, "out"), elsewhere.Path);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [named], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(brought.Select(file => $"  {file}"), outcome.Details!.Where(line => line.StartsWith("  ", StringComparison.Ordinal)));
        Assert.DoesNotContain(outcome.Details!, line => line.Contains("is a link", StringComparison.Ordinal));
        Assert.All(brought, file => Assert.True(File.Exists(Path.Combine(temp.Path, file)), $"'{file}' was not brought back."));
    }

    /// <summary>
    /// A pull naming a file a link on its way leads into a place the host's isolation hides from every command - a
    /// credential slot, a Claude Code directory - is refused (13) naming that place and brings nothing back: the copy is a place a
    /// leg's work writes, and the link would carry what that place holds to where the agents read.
    /// </summary>
    [Fact]
    public async Task APullNamingAFileALinkLeadsIntoAHiddenPlace_IsRefused_AndBringsNothingBack()
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var place = hidden.Path;
        await File.WriteAllTextAsync(Path.Combine(place, "key.txt"), "secret", cancellationToken);
        var carriage = await WithAHostAsync(temp, cancellationToken, hostHidden: [new IsolatedPath(place, Directory: true)]);
        TestLinks.DirectoryLink(Path.Combine(carriage.Copy, "out"), place);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/key.txt"], cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal($"'out/key.txt' leads to '{Path.Combine(place, "key.txt")}' from '{carriage.Copy}', inside '{place}', which the isolation hides from every command and no pull reaches; nothing was read from it.", outcome.Message);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")));
        Assert.All(carriage.Transport.PulledHidden, given => Assert.Equal([new IsolatedPath(place, Directory: true)], given));
    }

    /// <summary>
    /// A pull out of a host that reaches this machine's files - a WSL distribution, through its mounts of the drives - where
    /// a place the user keeps credentials in on this machine is one no reader can tell - a variable naming no whole path -
    /// is refused before the host's copy is written or read, or the host asked anything, naming the host that reaches this
    /// machine's files and why its pull reads this machine's places, then the isolation's words: no read there could be kept
    /// from that place, and nothing crosses either way. A host over ssh reaches none of this machine's files, so this
    /// machine's places are never read for its pull, and the pull brings the file back.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlaceNoReaderCanTellOnThisMachine_RefusesAPullOfAHostReachingItsFiles_AndNoPullOverSsh(bool wsl)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var machine = new HarnessFactory();
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            machine.GitClient,
            machine.FileSystem,
            new HomedPlatform(home.Path),
            name => name == "GNUPGHOME" ? "gnupg" : null);
        var carriage = await WithAHostAsync(temp, cancellationToken, isolation: isolation, host: wsl ? HostId.Wsl("Ubuntu") : null);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out.txt"), "made", cancellationToken);

        if (!wsl)
        {
            var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out.txt"], cancellationToken);

            Assert.Equal((HarnessExit.Success, "made"), (outcome.ExitCode, await File.ReadAllTextAsync(Path.Combine(temp.Path, "out.txt"), cancellationToken)));
            Assert.Empty(Assert.Single(carriage.Transport.AskedHidden));
            return;
        }

        var refusal = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out.txt"], cancellationToken);

        Assert.Equal(
            (HarnessExit.Refused, "No host is pulled from: wsl Ubuntu (through its mounts of the drives) reaches this machine's files, so this pull reads the places "
                + "this machine's isolation hides. Nothing is read out of what isolated work wrote: GNUPGHOME names 'gnupg', which is no whole path, read from wherever each program "
                + "reading it starts, so GnuPG's private keys there cannot be hidden, and no read may reach a place the isolation hides; set GNUPGHOME to "
                + $"{(OperatingSystem.IsWindows() ? "a whole path on a drive or a share whose names Windows keeps as they are spelt" : "a whole path")} before this tool starts, or unset it."),
            (refusal.ExitCode, refusal.Message));
        Assert.Equal((0, 0, 0), (carriage.Transport.Written.Count, carriage.Transport.AskedHidden.Count, carriage.Transport.PulledHidden.Count));
        Assert.False(File.Exists(Path.Combine(temp.Path, "out.txt")));
    }

    /// <summary>
    /// A place this machine's isolation hides is kept from a pull out of a host that reaches this machine's files - a WSL
    /// distribution - as that host reaches it: this machine reads the host's mount table, judges which place of it each mount
    /// really opens, and hands the host the place below each mount that holds it, so a link in the copy into it fails the
    /// pull, naming it, and nothing is brought back; for a host over ssh, which reaches none of them, this machine's places
    /// are never read, nor its mounts, and the host is handed none.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlaceThisMachineHides_IsKeptFromAPullOfAHostReachingItsFiles_AndNeverReadForOneOverSsh(bool wsl)
    {
        using var temp = new TempDirectory();
        using var drive = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var isolation = new TestIsolation { HiddenPlaces = [new IsolatedPath(@"C:\Users\u\.ssh", Directory: true)] };
        var reached = Path.Combine(drive.Path, "Users", "u", ".ssh");
        const string handed = "/mnt/c/Users/u/.ssh";
        Directory.CreateDirectory(reached);
        await File.WriteAllTextAsync(Path.Combine(reached, "key.txt"), "secret", cancellationToken);
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            isolation: isolation,
            host: wsl ? HostId.Wsl("Ubuntu") : null,
            mounts: "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n",
            mounted: [("/mnt/c", drive.Path)]);
        TestLinks.DirectoryLink(Path.Combine(carriage.Copy, "out"), reached);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/key.txt"], cancellationToken);

        if (!wsl)
        {
            Assert.Equal((HarnessExit.Success, 0, 0), (outcome.ExitCode, isolation.HiddenAsked, carriage.Transport.AskedMounts));
            Assert.Empty(Assert.Single(carriage.Transport.AskedHidden));
            return;
        }

        Assert.Equal(
            (HarnessExit.Refused, $"'out/key.txt' leads to '{handed}/key.txt' from '{carriage.Spelt}', inside '{handed}', which the isolation hides from every command and no pull reaches; nothing was read from it.", 1, 1),
            (outcome.ExitCode, outcome.Message, isolation.HiddenAsked, carriage.Transport.AskedMounts));
        Assert.Equal([new IsolatedPath(handed, Directory: true)], Assert.Single(carriage.Transport.AskedHidden));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")));
    }

    /// <summary>
    /// A dry run of a pull naming only files reads nothing on any host, so it asks no host what it hides and reads none of
    /// this machine's places, even for a host that reaches this machine's files: the host says what it would bring back,
    /// and nothing crosses.
    /// </summary>
    [Fact]
    public async Task ADryRunNamingOnlyFiles_ReadsNoHiddenPlace_AndAsksNoHost()
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var isolation = new TestIsolation { HiddenPlaces = [new IsolatedPath(hidden.Path, Directory: true)] };
        var carriage = await WithAHostAsync(temp, cancellationToken, isolation: isolation, host: HostId.Wsl("Ubuntu"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out.txt"), "made", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: true), ["out.txt"], cancellationToken);

        Assert.Equal((HarnessExit.Success, 0, 0, 0), (outcome.ExitCode, isolation.HiddenAsked, carriage.Transport.AskedHidden.Count, carriage.Transport.AskedMounts));
        Assert.Contains($"wsl Ubuntu: would bring back 1 named file(s) from '{carriage.Spelt}'", outcome.Details ?? []);
        Assert.False(File.Exists(Path.Combine(temp.Path, "out.txt")));
    }

    /// <summary>
    /// A place this machine's isolation hides in a WSL distribution's own files is handed to that distribution as it names
    /// it, so no read there reaches it by its own path; another distribution reaches it only through a mount of the share
    /// Windows serves those files under, so it is handed the place below such a mount, and nothing where it has none - the
    /// mount judged against the spellings the isolation handed back, by both names Windows serves those files under, never
    /// spelt again for the pull. No test reaches WSL's share: nothing is asked of it, and the host's mount table is the
    /// test's.
    /// </summary>
    [Theory]
    [InlineData("Ubuntu", "", "/home/u/.ssh")]
    [InlineData("Debian", "", null)]
    [InlineData("Debian", "50 25 0:50 / /mnt/ubuntu rw - 9p \\134\\134wsl.localhost\\134Ubuntu rw,aname=drvfs;path=\\\\wsl.localhost\\Ubuntu;uid=1000\n", "/mnt/ubuntu/home/u/.ssh")]
    public async Task APlaceInADistributionsOwnFiles_IsHandedToItAsItNamesIt_AndToAnotherBelowItsMountsOfTheShare(string distribution, string mounts, string? handed)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var isolation = new TestIsolation
        {
            HiddenPlaces = [new IsolatedPath(@"\\wsl$\Ubuntu\home\u\.ssh", Directory: true), new IsolatedPath(@"\\wsl.localhost\Ubuntu\home\u\.ssh", Directory: true)],
        };
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            isolation: isolation,
            host: HostId.Wsl(distribution),
            fileSystem: new NoShareReached(new HarnessFactory().FileSystem),
            mounts: mounts,
            keepsHandedAsSpelt: true);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "out.txt"), "made", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out.txt"], cancellationToken);

        Assert.Equal((HarnessExit.Success, "made"), (outcome.ExitCode, await File.ReadAllTextAsync(Path.Combine(temp.Path, "out.txt"), cancellationToken)));
        Assert.Equal(
            handed is null ? [] : [new IsolatedPath(handed, Directory: true)],
            Assert.Single(carriage.Transport.AskedHidden));
    }

    /// <summary>
    /// A pull out of a host that reaches this machine's files - a WSL distribution, through its mounts of the drives - spells
    /// each place this machine's isolation hides once, however many files it brings back: the isolation hands back the
    /// spellings it judged the places by, and the host's mounts are judged against those and the host handed them, none
    /// spelt again. Spelling a place that is there asks the system once what it opens, so that count is the spellings'.
    /// </summary>
    [Fact]
    public async Task APullThroughAHostsMounts_SpellsEachPlaceThisMachineHidesOnce()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var kept = new TempDirectory();
        using var drive = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var machine = new HarnessFactory();
        var credentials = Path.Combine(kept.Path, "credentials");
        await File.WriteAllTextAsync(credentials, "secret", cancellationToken);
        var spelt = new SyncServiceTests.OpenedCounted(machine.FileSystem, credentials);
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            machine.GitClient,
            spelt,
            new HomedPlatform(home.Path),
            name => name == "AWS_SHARED_CREDENTIALS_FILE" ? credentials : null);

        // The isolation and the mounts' judge read alike, every letter a disk, wherever the test's places are.
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            isolation: isolation,
            host: HostId.Wsl("Ubuntu"),
            fileSystem: spelt,
            mounts: "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n",
            windows: WindowsDouble.Disks(),
            mounted: [("/mnt/c", drive.Path)]);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "a.txt"), "a", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, "b.txt"), "b", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["a.txt", "b.txt"], cancellationToken);

        Assert.Equal(
            (HarnessExit.Success, 1, 1, 1, "a", "b"),
            (outcome.ExitCode, spelt.TimesOpened, carriage.Transport.AskedMounts, carriage.Transport.AskedHidden.Count,
                await File.ReadAllTextAsync(Path.Combine(temp.Path, "a.txt"), cancellationToken), await File.ReadAllTextAsync(Path.Combine(temp.Path, "b.txt"), cancellationToken)));
    }

    /// <summary>
    /// A pull naming a directory a link on its way leads into a hidden place is refused (13) before any file crosses,
    /// naming that place, and brings nothing back.
    /// </summary>
    [Fact]
    public async Task APullNamingADirectoryALinkLeadsIntoAHiddenPlace_IsRefused_AndBringsNothingBack()
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var place = hidden.Path;
        await File.WriteAllTextAsync(Path.Combine(place, "key.txt"), "secret", cancellationToken);
        var carriage = await WithAHostAsync(temp, cancellationToken, hostHidden: [new IsolatedPath(place, Directory: true)]);
        TestLinks.DirectoryLink(Path.Combine(carriage.Copy, "out"), place);

        var refusal = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal($"'out/' leads to '{place}' from '{carriage.Copy}', inside '{place}', which the isolation hides from every command and no pull reaches; nothing was read from it.", refusal.Message);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")));
        Assert.All(carriage.Transport.PulledHidden, given => Assert.Equal([new IsolatedPath(place, Directory: true)], given));
    }

    /// <summary>
    /// A carry writes an existing copy's own files and makes no copy of its own. Left to create
    /// one it would fill in a mistyped repositoryPath rather than let anybody notice it, and the
    /// directory it made would carry no marker - so the next ordinary sync would refuse, as a
    /// directory the harness did not create, a directory this tool made itself minutes earlier.
    /// </summary>
    [Theory]
    [InlineData(false, CopyMark.None, "is not there")]
    [InlineData(true, CopyMark.None, "did not create")]
    [InlineData(true, CopyMark.AdoptionStopped, "stopped before it finished")]
    [InlineData(true, CopyMark.Unfinished, "is a copy whose sync began and did not finish, so it holds part of one tree and part of another: sync it, then carry")]
    public async Task AHostWithNoCopyThisHarnessMade_IsRefused_AndNothingIsWrittenToIt(
        bool exists,
        CopyMark mark,
        string expected)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var carriage = await WithAHostAsync(temp, cancellationToken, answers: new SyncInspectAnswer(exists, mark));

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains("carried nowhere", outcome.Message, StringComparison.Ordinal);
        Assert.Contains(expected, string.Join(" ", outcome.Details ?? []), StringComparison.Ordinal);

        // The whole point of asking before the loop: nothing reached the host at all.
        Assert.Empty(carriage.Transport.Written);
    }

    /// <summary>
    /// A run that kept two files whose names differ in case alone is refused a copy that finds names in any case, as a tree
    /// that spells one place two ways is, before anything is written and on a dry run alike - the copy empty of the run or
    /// holding that place from before - for one would land over the other, the copy holding fewer files than the run kept;
    /// a copy that tells the two apart is carried both. Red where the carry wrote both onto one place and said it had carried
    /// two.
    /// </summary>
    /// <param name="folds">Whether the copy's file system finds names in any case.</param>
    /// <param name="stands">Whether the copy holds a file at that place from before.</param>
    /// <param name="dryRun">Whether only asked what it would do.</param>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task ARunKeepingOneNameInTwoCases_IsRefusedByACopyThatFindsNamesInAnyCase_BeforeAnythingIsWritten(bool folds, bool stands, bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var upper = KeptAt(0).Replace("payload-0", "Payload-0", StringComparison.Ordinal);
        var carriage = await WithAHostAsync(temp, cancellationToken, fileSystem: new KeptInTwoCases(new HarnessFactory().FileSystem, folds));

        // A second file where this machine's file system tells the two names apart, and the same one where it does not.
        await File.WriteAllTextAsync(Path.Combine(temp.Path, upper), "carried", cancellationToken);

        if (stands)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(carriage.Copy, KeptAt(0)))!);
            await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(0)), "carried", cancellationToken);
        }

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun) { Artifact = RunId }, [], cancellationToken);

        if (!folds)
        {
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal([upper, KeptAt(0)], carriage.Transport.Written);
            return;
        }

        Assert.Equal(
            (HarnessExit.Refused,
                $"ssh vps: what that run kept spells one name two ways, '{upper}' and '{KeptAt(0)}', and the file system of '{carriage.Copy}' finds names in any "
                + "case, so the copy holds them as one and would hold less than the run kept; nothing was carried. Keep one of the two names in what the run keeps, "
                + "then run it and carry that run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(carriage.Transport.Written);
        Assert.Empty(carriage.Transport.DeleteAsked);

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "A run's kept artifacts carried (`sync --artifact`) are held to the same rule by the same owners: each host's copy says how it finds names "
                + "as it is looked at (`SyncInspectAnswer.NamesIgnoreCase`), and a run that kept one place in two cases is refused so (`13`) before "
                + "anything is written on any host, by a dry run too - and so is one that kept two names a host's copy takes for one"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run that kept the two Unicode forms of one name is refused a copy whose file system takes them for one, as macOS' does,
    /// before anything is written and on a dry run alike, naming both and the characters they differ in; one that keeps them
    /// apart is carried both. The host is asked after those two names and no other. Red where the carry compared by case alone:
    /// it wrote both onto one place and said it had carried them.
    /// </summary>
    /// <param name="takes">Whether the copy's file system takes the two forms for one.</param>
    /// <param name="dryRun">Whether only asked what it would do.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ARunKeepingOneNameInTwoForms_IsRefusedByACopyThatTakesThemForOne_BeforeAnythingIsWritten(bool takes, bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var kept = KeptAt(0)[..(KeptAt(0).LastIndexOf('/') + 1)];
        var carriage = await WithAHostAsync(temp, cancellationToken, fileSystem: new KeptInTwoForms(new HarnessFactory().FileSystem, takes));

        // A second file where this machine's file system tells the two names apart, and the same one where it does not.
        await File.WriteAllTextAsync(Path.Combine(temp.Path, kept + FormsOf.Composed), "carried", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, kept + FormsOf.Decomposed), "carried", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun) { Artifact = RunId }, [], cancellationToken);

        Assert.Equal([FormsOf.Decomposed, FormsOf.Composed], Assert.Single(carriage.Transport.NamesAsked));

        if (!takes)
        {
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal([kept + FormsOf.Decomposed, kept + FormsOf.Composed, KeptAt(0)], carriage.Transport.Written);
            return;
        }

        Assert.Equal(
            (HarnessExit.Refused,
                $"ssh vps: what that run kept spells one name two ways, '{kept}{FormsOf.Decomposed}' and '{kept}{FormsOf.Composed}' - U+0065 U+0301 in the first, "
                + $"U+00E9 in the second - and the file system of '{carriage.Copy}' takes the two for one, so the copy holds them as one and would hold less than the "
                + "run kept; nothing was carried. Keep one of the two names in what the run keeps, then run it and carry that run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(carriage.Transport.Written);
        Assert.DoesNotContain(Directory.GetFileSystemEntries(carriage.Copy), entry => Path.GetFileName(entry).StartsWith(ScratchDirectory.Prefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// A run that kept a file and a directory whose names are one in case alone is refused a copy that finds names in any case
    /// as that, the cause said to be case. Red where the '/' a directory's way ends in was read as a character the two differ in.
    /// </summary>
    [Fact]
    public async Task ARunKeepingAFileBesideADirectoryOfItsNameInAnotherCase_IsRefusedSayingSo()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var upper = KeptAt(0).Replace("payload-0", "Payload-0", StringComparison.Ordinal);
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            fileSystem: new KeptInTwoCases(new HarnessFactory().FileSystem, folds: true, file => [file, KeptInTwoCases.Beside(file, Path.Combine("Payload-0.txt", "y.bin"))]));

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(
            (HarnessExit.Refused,
                $"ssh vps: what that run kept spells one name two ways, '{upper}/' and '{KeptAt(0)}', and the file system of '{carriage.Copy}' finds names in any "
                + "case, so the copy holds them as one and would hold less than the run kept; nothing was carried. Keep one of the two names in what the run keeps, "
                + "then run it and carry that run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(carriage.Transport.Written);
    }

    /// <summary>
    /// A run that kept a file and a directory whose names are one name's two Unicode forms is refused a copy that takes them for
    /// one, naming the characters the two names differ in and no other. Red where the '/' a directory's way ends in was said to
    /// be one of them.
    /// </summary>
    [Fact]
    public async Task ARunKeepingAFileBesideADirectoryOfItsNameInAnotherForm_IsRefusedNamingTheCharactersOfTheNamesAlone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var kept = KeptAt(0)[..(KeptAt(0).LastIndexOf('/') + 1)];
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            fileSystem: new KeptInTwoForms(
                new HarnessFactory().FileSystem,
                takes: true,
                file => Path.GetFileName(file) == "payload-0.txt"
                    ? [file, KeptInTwoCases.Beside(file, FormsOf.Composed), KeptInTwoCases.Beside(file, Path.Combine(FormsOf.Decomposed, "y.bin"))]
                    : [file]));

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(
            (HarnessExit.Refused,
                $"ssh vps: what that run kept spells one name two ways, '{kept}{FormsOf.Decomposed}/' and '{kept}{FormsOf.Composed}' - U+0065 U+0301 in the first, "
                + $"U+00E9 in the second - and the file system of '{carriage.Copy}' takes the two for one, so the copy holds them as one and would hold less than the "
                + "run kept; nothing was carried. Keep one of the two names in what the run keeps, then run it and carry that run."),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(carriage.Transport.Written);
    }

    /// <summary>
    /// A copy another run works in is refused a carry, and its dry run, before anything is asked of it that writes there: the
    /// look at which names it takes for one, of a run that kept two such, makes a directory in the copy. Once the run lets the
    /// copy go it is asked. Red where the names were looked at before the copy was held.
    /// </summary>
    /// <param name="dryRun">Whether only asked what it would do.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACarryIntoACopyARunWorksIn_IsRefused_BeforeItsNamesAreLookedAtThere(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var kept = KeptAt(0)[..(KeptAt(0).LastIndexOf('/') + 1)];
        var carriage = await WithAHostAsync(temp, cancellationToken, fileSystem: new KeptInTwoForms(new HarnessFactory().FileSystem, takes: false));
        var (harness, host) = (carriage.Harness, HostId.Ssh("vps"));
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = HostCopies.Of(context, host, context.Layout.RepositoryRoot, harness.Platform.PathComparison);

        // A second file where this machine's file system tells the two names apart, and the same one where it does not.
        await File.WriteAllTextAsync(Path.Combine(temp.Path, kept + FormsOf.Composed), "carried", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, kept + FormsOf.Decomposed), "carried", cancellationToken);

        var run = await harness.RunLock.TryAcquireAsync(
            context.Layout,
            DssHarness.Core.Runs.PlacedLeg.BuildLock(host, copy, "debug", DssHarness.Core.Execution.RunId.New(), "test"),
            cancellationToken);
        var holder = harness.RunLock.HeldBy(context.Layout, LegCopies.Whole(copy, SyncService.CommandName, host));

        Assert.NotNull(run.Handle);
        Assert.NotNull(holder);

        Task<CommandOutcome> CarryAsync()
            => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun) { Artifact = RunId }, [], cancellationToken);

        await using (HeldLock.Of(run))
        {
            var refused = await CarryAsync();

            Assert.Equal(
                (HarnessExit.Refused, $"A sync writes a host's copy only while no run works in it and no other sync writes it: {holder} Nothing was changed."),
                (refused.ExitCode, refused.Message));
            Assert.Empty(carriage.Transport.NamesAsked);
            Assert.Empty(carriage.Transport.Admitted);
        }

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);
        Assert.Single(carriage.Transport.NamesAsked);

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "every host's before any is written, or looked at for which names it takes for one, which makes and removes a directory in the copy "
                + "(`SyncService.AdmitCarriedAsync`) - and gives them back as it ends:"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run that kept different files below two spellings of one directory, `Out/a.bin` and `out/b.bin` - listed so here
    /// whatever this machine's file system makes of the two - is carried whole to a copy that finds names in any case, each file
    /// read back by the name the run kept it under: no file lands over another. Red where the carry was refused for the
    /// directory alone, the two files named as one.
    /// </summary>
    [Fact]
    public async Task ARunKeepingDifferentFilesBelowTwoSpellingsOfADirectory_IsCarriedWhole_ToACopyThatFindsNamesInAnyCase()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var kept = KeptAt(0)[..(KeptAt(0).LastIndexOf('/') + 1)];
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            fileSystem: new KeptInTwoCases(
                new HarnessFactory().FileSystem,
                folds: true,
                file => [Path.GetFileName(file) == "b.bin" ? KeptInTwoCases.Beside(Path.GetDirectoryName(file)!, Path.Combine("out", "b.bin")) : file]));

        foreach (var (directory, file) in new[] { ("Out", "a.bin"), ("out", "b.bin") })
        {
            Directory.CreateDirectory(Path.Combine(temp.Path, kept + directory));
            await File.WriteAllTextAsync(Path.Combine(temp.Path, kept + directory, file), file, cancellationToken);
        }

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal((HarnessExit.Success, 3), (outcome.ExitCode, carriage.Transport.Written.Count));
        Assert.Equal("a.bin", await File.ReadAllTextAsync(Path.Combine(carriage.Copy, kept + "Out", "a.bin"), cancellationToken));
        Assert.Equal("b.bin", await File.ReadAllTextAsync(Path.Combine(carriage.Copy, kept + "out", "b.bin"), cancellationToken));
    }

    /// <summary>
    /// The file system of <see cref="FormsOf"/>, save that a run's kept file of the one form is listed in both, as one that
    /// tells them apart holds it, whatever this machine's does - or each of its files as <paramref name="listed"/> answers for
    /// one, where given.
    /// </summary>
    private sealed class KeptInTwoForms(IFileSystem inner, bool takes, Func<string, IEnumerable<string>>? listed = null) : FormsOf(inner, takes)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => base.EnumerateFiles(path, recursive)
                .SelectMany(file => listed is not null ? listed(file)
                    : Path.GetFileName(file) is Composed or Decomposed
                    ? [Path.Combine(Path.GetDirectoryName(file)!, Composed), Path.Combine(Path.GetDirectoryName(file)!, Decomposed)]
                    : new[] { file })
                .Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// The real file system, save that a run's kept 'payload-0.txt' is listed in two cases, as one that tells them apart holds
    /// it - or each of its files is, as <paramref name="listed"/> answers for one, where given - and a name of a copy's root is
    /// found in another case only where <paramref name="folds"/> says so, whatever this machine's does.
    /// </summary>
    private sealed class KeptInTwoCases(IFileSystem inner, bool folds, Func<string, IEnumerable<string>>? listed = null) : PassThroughFileSystem(inner)
    {
        /// <summary>The place <paramref name="name"/> has beside <paramref name="file"/>.</summary>
        public static string Beside(string file, string name) => Path.Combine(Path.GetDirectoryName(file)!, name);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => base.EnumerateFiles(path, recursive)
                .SelectMany(file => !file.Contains(RunId, StringComparison.Ordinal) ? [file]
                    : listed is not null ? listed(file)
                    : Path.GetFileName(file) == "payload-0.txt" ? [file, Beside(file, "Payload-0.txt")]
                    : new[] { file })
                .Distinct(StringComparer.Ordinal);

        public override PathKind KindOf(string path)
        {
            if (Path.GetDirectoryName(path) is not { } parent || !Path.GetFileName(parent).StartsWith("copy-", StringComparison.Ordinal))
            {
                return base.KindOf(path);
            }

            var names = base.EnumerateDirectories(parent).Concat(base.EnumerateFiles(parent, recursive: false)).Select(Path.GetFileName).ToList();
            var name = Path.GetFileName(path);

            return names.Contains(name, StringComparer.Ordinal) ? base.KindOf(path)
                : folds && names.Find(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase)) is { } held ? base.KindOf(Path.Combine(parent, held))
                : PathKind.None;
        }
    }

    /// <summary>
    /// A copy this harness made is carried into, so the rule above is about the copy rather than
    /// about the option, and this is the round trip itself: the file lands at the same relative
    /// place, which is what makes a consuming step's path work unchanged over there.
    /// </summary>
    [Fact]
    public async Task ARunIsCarriedToAHost_AtTheSameRelativePlace()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        Assert.Equal(
            "carried",
            await File.ReadAllTextAsync(Path.Combine(carriage.Copy, KeptAt(0)), cancellationToken));
    }

    /// <summary>
    /// A carry lands whole or not at all. Two thirds of what the producer kept is the same
    /// directory holding fewer files: a step reading it measures less than was built and passes,
    /// and nothing anywhere says which of the two happened. The transfer stops loudly on this
    /// side either way; taking the part back is what stops it being quiet on the other. The file whose
    /// write the link dropped under is asked removed too, as nothing says whether the host wrote it.
    /// </summary>
    [Fact]
    public async Task ACarryThatStoppedPartWay_TakesBackWhatItHadAlreadyWritten()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;

        // Three files, and the link drops on the third.
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3, failsWrite: 3);

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            cancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);

        Assert.Equal([KeptAt(0), KeptAt(1)], carriage.Transport.Written);
        Assert.Equal([KeptAt(0), KeptAt(1), KeptAt(2)], carriage.Transport.Deleted);
        Assert.Equal([3], carriage.Transport.DeletionRequests);

        foreach (var written in carriage.Transport.Written)
        {
            Assert.False(
                File.Exists(Path.Combine(carriage.Copy, written)),
                $"'{written}' was carried before the link dropped and should have been taken back");
        }
    }

    /// <summary>
    /// A file the host put in place whose answer never came - the connection ended first - is counted as one that may be
    /// there: taken back with the files before it, and said. So is the first file alone, and so is one placed from its
    /// pieces. Red where a file was counted only once its request returned: it stayed in the copy, "That run has nothing
    /// there" said over it, and where it was the first nothing was said at all.
    /// </summary>
    /// <param name="lost">The write whose answer is lost, counting from one.</param>
    /// <param name="pieces">The most bytes a piece holds, where the files cross in pieces; null where each crosses whole.</param>
    [Theory]
    [InlineData(1, null)]
    [InlineData(3, null)]
    [InlineData(1, 4)]
    [InlineData(3, 4)]
    public async Task ACarryWhoseAnswerIsLostAfterItsFileWasPutInPlace_TakesThatFileBackToo_AndSaysSo(int lost, int? pieces)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3, losesAnswerOfWrite: lost, pieces: pieces);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        string[] written = [.. Enumerable.Range(0, lost).Select(KeptAt)];
        var maybe = $"'{written[^1]}', which may have been put in place before it stopped, was";

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                "ssh vps: the host was lost 4 times - the connection ended; tried again after 5s: the connection ended; tried again after 10s: the connection "
                + "ended; tried again after 30s: the connection ended"),
            (outcome.ExitCode, outcome.Message));

        // The write whose answer was lost is made three times more, as the schedule waits, its answer lost each time.
        Assert.Equal([.. written, .. Enumerable.Repeat(written[^1], 3)], carriage.Transport.Written);
        Assert.Equal(written, carriage.Transport.Deleted);
        Assert.All(written, file => Assert.False(File.Exists(Path.Combine(carriage.Copy, file)), $"'{file}' stayed in the copy"));
        Assert.EndsWith(
            "ssh vps: the carry stopped part way, so "
                + (lost == 1 ? $"{maybe} taken back" : $"the 2 file(s) it had already written were taken back, and {maybe} too")
                + ". That run has nothing there.",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped part way", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A file put in place whose answer was lost stays counted as one that may be there, whatever the next try of it ends with -
    /// here a refusal that proves only that this try put nothing there - so it is taken back and said. Red where the last try
    /// alone told: the file stayed in the copy, unsaid.
    /// </summary>
    [Fact]
    public async Task AFileWhoseAnswerWasLost_AndWhoseNextTryIsRefused_IsTakenBack_AndSaid()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var writes = 0;
        var carriage = await WithAHostAsync(
            temp,
            token,
            losesAnswerOfWrite: 1,
            whileWriting: () => ++writes == 1 ? Task.CompletedTask
                : Task.FromException(SyncRefusals.Unwritten("a file could not be written", new IOException("There is not enough space on the disk."))));

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], token);

        Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal((2, 1), (writes, carriage.Transport.Written.Count));
        Assert.Equal([KeptAt(0)], carriage.Transport.Deleted);
        Assert.False(File.Exists(Path.Combine(carriage.Copy, KeptAt(0))), "the file whose answer was lost stayed in the copy");
        Assert.Contains($"'{KeptAt(0)}', which may have been put in place before it stopped, was taken back", carriage.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A carry made again over the run an earlier one landed writes nothing and takes nothing back: each file there holding
    /// the same is left, and said, what the host holds asked of it once. Red where each was sent again, so that a stop of the
    /// second carry took back what the first had landed.
    /// </summary>
    [Fact]
    public async Task ACarryOfARunAlreadyThereWhole_LeavesEachFileAsItIs_AndSaysSo()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3);

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        var first = await CarryAsync();
        var again = await CarryAsync();

        Assert.Equal((HarnessExit.Success, HarnessExit.Success), (first.ExitCode, again.ExitCode));
        Assert.Equal([$"ssh vps: carried 3 artifact file(s) of run '{RunId}'"], first.Details ?? []);
        Assert.Equal([$"ssh vps: carried 3 artifact file(s) of run '{RunId}', 3 of them there already, holding the same"], again.Details ?? []);
        Assert.Equal([KeptAt(0), KeptAt(1), KeptAt(2)], carriage.Transport.Written);
        Assert.Equal(2, carriage.Transport.HeldAsked.Count);
        Assert.Empty(carriage.Transport.DeleteAsked);
    }

    /// <summary>
    /// A second carry of a run, stopped part way, takes back what it made or replaced and nothing else: what stood there
    /// before it holding the same stays, is named, and the run is said to be there in part - never that nothing is. Red where
    /// every file it passed was counted as its own: part of the first carry's whole set was deleted, and the rest left under
    /// "That run has nothing there".
    /// </summary>
    /// <param name="gone">The files gone from the copy since the first carry landed them, each by its number.</param>
    /// <param name="altered">The files holding something else there since.</param>
    /// <param name="stopsAt">The write of the second carry that stops it, counting from one.</param>
    /// <param name="refused">Whether the host refuses that write, rather than being lost under it.</param>
    /// <param name="deleted">The files asked removed.</param>
    /// <param name="stood">The files left as they stood.</param>
    /// <param name="said">What is said of what was taken back.</param>
    [Theory]
    [InlineData(new[] { 1 }, new int[0], 1, false, new[] { 1 }, new[] { 0, 2 }, "part way, so '1', which may have been put in place before it stopped, was taken back")]
    [InlineData(new[] { 1 }, new[] { 0 }, 2, false, new[] { 0, 1 }, new[] { 2 }, "part way, so the 1 file(s) it had already written were taken back, and '1', which may have been put in place before it stopped, was too")]
    [InlineData(new[] { 1, 2 }, new int[0], 2, true, new[] { 1 }, new[] { 0 }, "part way, so the 1 file(s) it had already written were taken back")]
    [InlineData(new[] { 1 }, new int[0], 1, true, new int[0], new[] { 0, 2 }, "before it had written a file")]
    public async Task ASecondCarryStoppedPartWay_TakesBackOnlyWhatItWrote_AndNamesWhatStoodThere(
        int[] gone, int[] altered, int stopsAt, bool refused, int[] deleted, int[] stood, string said)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var writes = 0;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            whileWriting: () => ++writes < 3 + stopsAt ? Task.CompletedTask
                : Task.FromException(refused
                    ? SyncRefusals.Unmade("'pack' is a link, which a sync never goes through.")
                    : HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false))));

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);

        foreach (var index in gone)
        {
            File.Delete(Path.Combine(carriage.Copy, KeptAt(index)));
        }

        foreach (var index in altered)
        {
            await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(index)), "altered", cancellationToken);
        }

        var outcome = await CarryAsync();

        Assert.Equal(refused ? HarnessExit.Refused : HarnessExit.HostUnavailable, outcome.ExitCode);
        Assert.Equal(deleted.Select(index => (KeptAt(index), true)), carriage.Transport.DeleteAsked);
        Assert.Equal(stood, Enumerable.Range(0, 3).Where(index => File.Exists(Path.Combine(carriage.Copy, KeptAt(index)))));
        Assert.EndsWith(
            $"ssh vps: the carry stopped {said.Replace("'1'", $"'{KeptAt(1)}'", StringComparison.Ordinal)}. {stood.Length} of that run's 3 file(s) stood there before "
                + "this carry and were left, so its artifacts are there in part and a step reading them would measure less than was kept. Carry the "
                + $"run again, or remove them before running anything that reads them: {string.Join(", ", stood.Select(KeptAt))}",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A second carry lost under the one file it wrote, on a host that then answers no removal, names that file as one that may
    /// not be there and, beside it, each file that stood there before and was left: every file of the run the copy may hold.
    /// Red where those that stood were left unsaid.
    /// </summary>
    [Fact]
    public async Task ASecondCarryThatCannotTakeItsFileBack_NamesWhatStoodThereBesideIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3, losesAnswerOfWrite: 4, answersNoDeletion: true);

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);
        File.Delete(Path.Combine(carriage.Copy, KeptAt(1)));

        Assert.Equal(HarnessExit.HostUnavailable, (await CarryAsync()).ExitCode);
        Assert.EndsWith(
            "ssh vps: the carry stopped part way and 1 of the 1 file(s) it had written, or may have, may not have been taken back (the removal of "
                + $"'{KeptAt(1)}' was not answered: '{KeptAt(1)}' could not be removed: the host did not answer, so none after it was asked), so that run's "
                + "artifacts may be there in part and a step reading them would measure less than was kept. Remove them before running anything that "
                + $"reads them: {KeptAt(1)} (which may not be there) - and, standing there before this carry and left: {KeptAt(0)}, {KeptAt(2)}",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A host whose agent met a file it could not read as it was asked whether its copy can be carried into ends the carry as
    /// any request that met one does (3), in the host's words, with nothing written there. Red where that question was asked
    /// outside the one reading of a host's end: the command ended in the harness's own file failure (16).
    /// </summary>
    [Fact]
    public async Task AHostThatCannotReadItsCopyAsItIsLookedAt_EndsTheCarryAsAFileUnread()
    {
        const string said = "ssh vps: 'inspect' exited 16: the copy's marker could not be read: it is held.";

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            failsInspecting: new HarnessException(HarnessExit.FileFailed, said) { Unmeasured = LegExit.UnmeasuredAtAHost(HarnessExit.FileFailed) });

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal((LegExit.InputsMoved, said), (outcome.ExitCode, outcome.Message));
        Assert.Empty(carriage.Transport.Written);
    }

    /// <summary>
    /// A second carry stopped before it wrote anything, where a file of each of the run's names stands there, is told by what
    /// the files hold: where one was altered since, it says the run is not there as it was kept, naming that file - whether
    /// the host refused its write or a kept file before it could not be read here - never nothing, for a step reading it would
    /// measure something else; where none was told altered and one could not be compared, it says the run is not told to be
    /// there as it was kept, naming that one as not compared, altered or not. Red where the names there were counted - the first two said
    /// nothing - and where a file never compared was taken for one told alike.
    /// </summary>
    /// <param name="altered">The copy's file altered since the first carry, by its number; none where below nothing.</param>
    /// <param name="unread">Whether the second kept file cannot be read here, rather than the host refusing the first write asked of it.</param>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task ASecondCarryStoppedOverEveryNameOfTheRun_SaysWhatWasToldOfEachFile(int altered, bool unread)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var again = false;
        var held = Path.Combine(temp.Path, KeptAt(1).Replace('/', Path.DirectorySeparatorChar));
        var files = new HeldThrough(new HarnessFactory().FileSystem, new RefusingRead(path => again && unread && path == held, "the artifact is held"));
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            fileSystem: files,
            whileWriting: () => again ? Task.FromException(SyncRefusals.Unmade("'pack' is a link, which a sync never goes through.")) : Task.CompletedTask);

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);

        if (altered >= 0)
        {
            await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(altered)), "altered", cancellationToken);
        }

        again = true;

        var outcome = await CarryAsync();
        var said = ErrorLines(carriage).Where(line => line.Contains("the carry stopped", StringComparison.Ordinal)).ToList();

        Assert.Equal(
            unread
                ? (LegExit.InputsMoved, $"'{KeptAt(1)}' could not be read on {HostId.Local} to be copied to ssh vps: the artifact is held. Run again once it can be read.")
                : (HarnessExit.Refused, "'pack' is a link, which a sync never goes through."),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(carriage.Transport.DeleteAsked);

        // The second file altered is told nothing of where its kept original cannot be read here.
        var told = altered >= 0 && !(unread && altered == 1);

        Assert.EndsWith(
            "ssh vps: the carry stopped before it had written a file. 3 of that run's 3 file(s) stood there before this carry and were left, so its "
                + $"artifacts are {(!told ? "not told to be there as they were kept and a step reading them may" : "not there as they were kept and a step reading them would")} "
                + "measure something else. Carry the run again, or remove them before running anything that reads them: "
                + string.Join(", ", Enumerable.Range(0, 3).Select(index => told && index == altered ? $"{KeptAt(index)} (holding something else than the run kept)"
                    : index == 1 && unread ? $"{KeptAt(index)} (not compared with what the run kept)"
                    : KeptAt(index))),
            Assert.Single(said),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A second carry stopped while the first file that stands there is compared names each file there as not compared - the
    /// altered one among them, never as one that holds what was kept - whether every name of the run is there or one is
    /// gone. Red where a file never compared was named bare, as one told alike, and where nothing was said of a copy every
    /// name of the run stands in.
    /// </summary>
    /// <param name="gone">Whether the third file is gone from the copy since the first carry.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondCarryStoppedWhileItCompares_NamesEachFileThereAsNotCompared(bool gone)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;
        var again = false;
        var first = Path.Combine(temp.Path, KeptAt(0).Replace('/', Path.DirectorySeparatorChar));
        var files = new HeldThrough(new HarnessFactory().FileSystem, new StoppingRead(path => again && path == first, stop));
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3, fileSystem: files);

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], stop.Token);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(1)), "altered", cancellationToken);

        if (gone)
        {
            File.Delete(Path.Combine(carriage.Copy, KeptAt(2)));
        }

        again = true;

        Assert.Equal(HarnessExit.Cancelled, (await CarryAsync()).ExitCode);
        Assert.Empty(carriage.Transport.DeleteAsked);
        Assert.EndsWith(
            $"ssh vps: the carry stopped before it had written a file. {(gone ? 2 : 3)} of that run's 3 file(s) stood there before this carry and were left, so its "
                + $"artifacts are {(gone ? "there in part and a step reading them would measure less than was kept" : "not told to be there as they were kept and a step reading them may measure something else")}. "
                + "Carry the run again, or remove them before running anything that reads them: "
                + string.Join(", ", Enumerable.Range(0, gone ? 2 : 3).Select(index => $"{KeptAt(index)} (not compared with what the run kept)")),
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A second carry that ends while the host is asked what it holds - a file there that cannot be read, or a stop - names
    /// every file of the run as untold there, as an earlier carry's may stand there altered, and ends as what ended it did.
    /// Red where it said nothing of them.
    /// </summary>
    /// <param name="stopped">Whether a stop ends the question, rather than a file that cannot be read.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondCarryThatEndsAsTheHostIsAskedWhatItHolds_NamesEveryFileOfTheRunAsUntold(bool stopped)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3);

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], stop.Token);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(1)), "altered", cancellationToken);

        carriage.Transport.FailsHeld = () =>
        {
            if (!stopped)
            {
                return SyncRefusals.Unread($"'{KeptAt(1)}' could not be read", new IOException("it is held there"));
            }

            stop.Cancel();
            return new OperationCanceledException(stop.Token);
        };

        Assert.Equal(stopped ? HarnessExit.Cancelled : LegExit.InputsMoved, (await CarryAsync()).ExitCode);
        Assert.Empty(carriage.Transport.DeleteAsked);
        Assert.EndsWith(
            "ssh vps: the carry stopped before it had written a file, and before the copy had said what it holds of that run's 3 file(s), so what stands "
                + "there of them is untold and a step reading them may measure something else than was kept. Carry the run again, or remove them before "
                + $"running anything that reads them: {string.Join(", ", Enumerable.Range(0, 3).Select(KeptAt))}",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Whichever question a carry asks of a host before it writes there ends otherwise than in an answer - its host lost, a
    /// stop, a defect of this tool's - every file of the run is named as untold there, once, and the carry ends as what ended
    /// it did, a defect raised as it is: the look at its copy, at which names it takes for one, at whether it holds each, at
    /// what it holds of them. A refusal says itself what it refused and a dry run carries nothing, so neither says more. Red
    /// where the last question alone spoke, and where a defect was raised before the copies were named.
    /// </summary>
    /// <param name="question">The question that ends so, by the method that asks it.</param>
    /// <param name="end">What it ends with.</param>
    /// <param name="dryRun">Whether only asked what it would carry.</param>
    /// <param name="exitCode">What the carry ends with.</param>
    [Theory]
    [InlineData(nameof(ISyncTransport.InspectAsync), "lost", false, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.InspectAsync), "stopped", false, HarnessExit.Cancelled)]
    [InlineData(nameof(ISyncTransport.InspectAsync), "refused", false, HarnessExit.Refused)]
    [InlineData(nameof(ISyncTransport.InspectAsync), "lost", true, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.TakenForOneAsync), "lost", false, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.TakenForOneAsync), "stopped", false, HarnessExit.Cancelled)]
    [InlineData(nameof(ISyncTransport.TakenForOneAsync), "refused", false, HarnessExit.Refused)]
    [InlineData(nameof(ISyncTransport.TakenForOneAsync), "lost", true, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.AdmitAsync), "lost", false, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.AdmitAsync), "stopped", false, HarnessExit.Cancelled)]
    [InlineData(nameof(ISyncTransport.AdmitAsync), "refused", false, HarnessExit.Refused)]
    [InlineData(nameof(ISyncTransport.AdmitAsync), "lost", true, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.ReadHeldAsync), "lost", false, HarnessExit.HostUnavailable)]
    [InlineData(nameof(ISyncTransport.ReadHeldAsync), "refused", false, HarnessExit.Refused)]
    [InlineData(nameof(ISyncTransport.ReadHeldAsync), "defect", false, HarnessExit.InternalError)]
    public async Task ACarryThatEndsAsAnyQuestionIsAsked_NamesEveryFileOfTheRunAsUntold_Once(string question, string end, bool dryRun, int exitCode)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;
        var kept = KeptAt(0)[..(KeptAt(0).LastIndexOf('/') + 1)];

        // Two names one of which a copy may take for the other, so which it does is asked of it.
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            fileSystem: new KeptInTwoForms(
                new HarnessFactory().FileSystem,
                takes: false,
                file => Path.GetFileName(file) == "payload-0.txt"
                    ? [file, KeptInTwoCases.Beside(file, FormsOf.Composed), KeptInTwoCases.Beside(file, FormsOf.Decomposed)]
                    : [file]));

        carriage.Transport.EndsQuestion = asked =>
        {
            if (asked != question)
            {
                return null;
            }

            switch (end)
            {
                case "lost":
                    return new HarnessException(HarnessExit.HostUnavailable, "ssh vps: the host could not be reached");
                case "refused":
                    return SyncRefusals.Unmade("'pack' is a link, which a sync never goes through.");
                case "defect":
                    return new InvalidOperationException("the defect");
                default:
                    stop.Cancel();
                    return new OperationCanceledException(stop.Token);
            }
        };

        var sync = carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun) { Artifact = RunId }, [], stop.Token);

        // A defect of this tool's is raised as it is, once the copies are named: the command's session reads it as 70.
        if (end == "defect")
        {
            Assert.Equal(("the defect", HarnessExit.InternalError), ((await Assert.ThrowsAsync<InvalidOperationException>(() => sync)).Message, exitCode));
        }
        else
        {
            Assert.Equal(exitCode, (await sync).ExitCode);
        }

        Assert.Empty(carriage.Transport.Written);

        var said = ErrorLines(carriage).Where(line => line.Contains("the carry stopped", StringComparison.Ordinal)).ToList();

        if (dryRun || end == "refused")
        {
            Assert.Empty(said);
        }
        else
        {
            Assert.EndsWith(
                "ssh vps: the carry stopped before it had written a file, and before the copy had said what it holds of that run's 3 file(s), so what stands "
                    + "there of them is untold and a step reading them may measure something else than was kept. Carry the run again, or remove them before "
                    + $"running anything that reads them: {kept}{FormsOf.Decomposed}, {kept}{FormsOf.Composed}, {KeptAt(0)}",
                Assert.Single(said),
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A carry to two hosts whose second is lost as its copy is looked at names every file of the run as untold at both, once
    /// each, in the order they were asked: the first was asked too, and never said what it holds of the run. Red where only the
    /// copy whose question ended the carry was named.
    /// </summary>
    [Fact]
    public async Task ACarryEndedAtAnotherHostsQuestion_NamesTheRunAsUntoldAtEveryCopyItAsked_Once()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var inspected = new List<HostId>();
        HarnessFactory? services = null;

        await OverTwoHostsAsync(
            temp,
            (harness, host) =>
            {
                services = harness;

                return new RecordingTransport(SyncKit.Transport(harness), reports: host)
                {
                    EndsQuestion = asked =>
                    {
                        if (asked != nameof(ISyncTransport.InspectAsync))
                        {
                            return null;
                        }

                        inspected.Add(host);

                        return inspected.Count == 2 ? new HarnessException(HarnessExit.HostUnavailable, $"{host}: the host could not be reached") : null;
                    },
                };
            },
            async (service, copies) =>
            {
                var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

                Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);
                Assert.All(copies.Values, copy => Assert.False(File.Exists(Path.Combine(copy, KeptAt(0)))));
            },
            cancellationToken);

        var said = services!.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Contains("the carry stopped", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, inspected.Count);
        Assert.Equal(2, said.Count);
        Assert.All(inspected.Zip(said), pair => Assert.EndsWith(UntoldAt(pair.First, [KeptAt(0)]), pair.Second, StringComparison.Ordinal));
    }

    /// <summary>
    /// A carry to two hosts whose first answers that its copy is not there and whose second is lost as its copy is looked at
    /// names every file of the run as untold at the second alone: the first said its copy holds nothing of the run. Red where
    /// a copy asked was named whatever it answered: the first was said to hold files of the run it could not.
    /// </summary>
    [Fact]
    public async Task ACarryEndedAtAnotherHostsQuestion_NamesNoCopyWhoseHostSaidItIsNotThere()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var inspected = new List<HostId>();
        IReadOnlyDictionary<string, string>? held = null;
        HarnessFactory? services = null;

        await OverTwoHostsAsync(
            temp,
            (harness, host) =>
            {
                services = harness;

                return new RecordingTransport(SyncKit.Transport(harness), reports: host)
                {
                    EndsQuestion = asked =>
                    {
                        if (asked != nameof(ISyncTransport.InspectAsync))
                        {
                            return null;
                        }

                        inspected.Add(host);

                        // The first copy asked is gone by the time it is looked at; the second's host is lost.
                        if (inspected.Count == 1)
                        {
                            SyncKit.DeleteIfPresent(held![host.Name]);
                            return null;
                        }

                        return new HarnessException(HarnessExit.HostUnavailable, $"{host}: the host could not be reached");
                    },
                };
            },
            async (service, copies) =>
            {
                held = copies;

                var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

                Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);
            },
            cancellationToken);

        var said = services!.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Contains("the carry stopped", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, inspected.Count);
        Assert.EndsWith(UntoldAt(inspected[1], [KeptAt(0)]), Assert.Single(said), StringComparison.Ordinal);
    }

    /// <summary>
    /// A carry that ends between the questions it asks a copy and the first it writes there - stopped once its last question
    /// was answered, at the head of the hosts' carries, or as the copies are held, the run lock unreadable - names every file
    /// of the run as untold there, once, and ends as what ended it did. Red where only a question's own end named them.
    /// </summary>
    /// <param name="stopped">Whether a stop ends it, rather than the run lock this machine may not read.</param>
    /// <param name="exitCode">What the carry ends with.</param>
    [Theory]
    [InlineData(true, HarnessExit.Cancelled)]
    [InlineData(false, HarnessExit.FileFailed)]
    public async Task ACarryEndedBetweenItsQuestionsAndItsFirstWrite_NamesTheRunAsUntold(bool stopped, int exitCode)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 3, lockDenied: !stopped);

        if (stopped)
        {
            carriage.Transport.AfterAdmitted = stop.Cancel;
        }

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], stop.Token);

        Assert.Equal(exitCode, outcome.ExitCode);
        Assert.Equal(stopped ? 1 : 0, carriage.Transport.Admitted.Count);
        Assert.Empty(carriage.Transport.HeldAsked);
        Assert.Empty(carriage.Transport.Written);
        Assert.EndsWith(
            UntoldAt(carriage.Transport.Host, [.. Enumerable.Range(0, 3).Select(KeptAt)]),
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>What a carry says of <paramref name="host"/>'s copy that never said what it holds of the run's <paramref name="files"/>.</summary>
    private static string UntoldAt(HostId host, IReadOnlyList<string> files)
        => $"{host}: the carry stopped before it had written a file, and before the copy had said what it holds of that run's {files.Count} file(s), "
            + "so what stands there of them is untold and a step reading them may measure something else than was kept. Carry the run again, or "
            + $"remove them before running anything that reads them: {string.Join(", ", files)}";

    /// <summary>This system's way of acting on held directories, <paramref name="stop"/> coming as the file <paramref name="at"/> answers for is opened.</summary>
    /// <param name="at">Whether the file at a path is the one the stop comes at.</param>
    /// <param name="stop">The command's stop.</param>
    private sealed class StoppingRead(Func<string, bool> at, CancellationTokenSource stop) : PassThroughNative
    {
        public override Microsoft.Win32.SafeHandles.SafeFileHandle OpenFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path)
        {
            if (at(path))
            {
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            }

            return base.OpenFile(parent, name, path);
        }
    }

    /// <summary>
    /// A file the host refused to write was not put there, and is not asked removed: only what was written before it is, and
    /// it alone is said. Red where every file being written as a carry stopped was asked removed, whatever its end proved.
    /// </summary>
    [Fact]
    public async Task ACarryWhoseHostRefusesAFile_TakesBackWhatItHadWritten_AndNeverAsksForThatOne()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var writes = 0;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            whileWriting: () => ++writes == 3 ? Task.FromException(SyncRefusals.Unmade("'pack' is a link, which a sync never goes through.")) : Task.CompletedTask);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal((HarnessExit.Refused, "'pack' is a link, which a sync never goes through."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([(KeptAt(0), true), (KeptAt(1), true)], carriage.Transport.DeleteAsked);
        Assert.EndsWith(
            "ssh vps: the carry stopped part way, so the 2 file(s) it had already written were taken back. That run has nothing there.",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped part way", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What ends a request that puts a file in place proves nothing was put there only where the landing refused it, what was
    /// sent arrived otherwise, or the request never reached the host: a connection lost, an answer this build cannot read, a
    /// file the agent met itself, a stop and a defect may each have come after. Red where any of them was read the other way.
    /// </summary>
    /// <param name="ended">What ended it.</param>
    /// <param name="nothing">Whether it proves nothing was put in place.</param>
    [Theory]
    [InlineData("refused", true)]
    [InlineData("unwritten", true)]
    [InlineData("arrived otherwise", true)]
    [InlineData("arrived otherwise over WSL", true)]
    [InlineData("unreached", true)]
    [InlineData("lost", false)]
    [InlineData("different builds", false)]
    [InlineData("the agent's file", false)]
    [InlineData("stopped", false)]
    [InlineData("defect", false)]
    public void AnEndOfAPlacing_ProvesNothingWasPutInPlace_OnlyWhereNothingCouldHaveBeen(string ended, bool nothing)
    {
        HostConnection Through(HostId host) => new() { Host = host };

        Exception raised = ended switch
        {
            "refused" => SyncRefusals.Unmade("'.git' is a link, which a sync never goes through."),
            "unwritten" => SyncRefusals.Unwritten("'a' could not be written to '/copy'", new IOException("There is not enough space on the disk.")),
            "arrived otherwise" => HostOutages.ArrivedOtherwise("'a' changed on the way.", HostAgentProtocol.NewNonce(), Through(HostId.Ssh("vps"))),
            "arrived otherwise over WSL" => HostOutages.ArrivedOtherwise("'a' changed on the way.", HostAgentProtocol.NewNonce(), Through(HostId.Wsl("Ubuntu"))),
            "unreached" => HostOutages.Unreported("ssh vps: no route.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("no route", Unreached: true)),
            "lost" => HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false)),
            "different builds" => SyncServe.DifferentBuilds("The far side answered in a shape this build cannot read."),
            "the agent's file" => new HarnessException(HarnessExit.FileFailed, "ssh vps: 'place-pieces' exited 16"),
            "stopped" => new OperationCanceledException(),
            "defect" => new InvalidOperationException("a defect"),
            _ => throw new ArgumentOutOfRangeException(nameof(ended), ended, "no such end"),
        };

        if (ended == "unreached")
        {
            // Told by whoever asked, never by what the end is called.
            Assert.False(SyncPieces.PutNothing(raised));
            HostOutages.MarkNeverServed(raised);
        }

        Assert.Equal(nothing, SyncPieces.PutNothing(raised));
    }

    /// <summary>
    /// A file put in place from its pieces is there whatever becomes of the pieces: where they cannot be removed, a carry goes
    /// on and lands it, a pull lists it as brought back, and each says once that they stayed and what clears them. Red where
    /// that failed the placing: the carry ended part way, saying its run had nothing there over a file that was, and the
    /// pull listed under "not brought back" a file in place.
    /// </summary>
    /// <param name="pull">Whether the file is pulled rather than carried.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileInPlaceWhosePiecesCannotBeRemoved_IsCarriedOrBroughtBack_AndSaysThePiecesStayed(bool pull)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var files = new HeldThrough(new HarnessFactory().FileSystem, new RefusingRemoval(name => name.Length == 19 && name.All(char.IsAsciiDigit), "the piece is held"));
        var carriage = await WithAHostAsync(temp, cancellationToken, fileSystem: files, pieces: 4);
        const string Pulled = "out/big.bin";

        Directory.CreateDirectory(Path.Combine(carriage.Copy, "out"));
        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, Pulled), "carried", cancellationToken);

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path, null, pull ? new SyncOptions() : new SyncOptions { Artifact = RunId }, pull ? [Pulled] : [], cancellationToken);
        var (file, root, host) = pull ? (Pulled, temp.Path, $"{HostId.Local}") : (KeptAt(0), carriage.Copy, "ssh vps");

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([pull ? "ssh vps: brought back 1 file(s)" : $"ssh vps: carried 1 artifact file(s) of run '{RunId}'"], outcome.Details ?? []);
        Assert.Equal("carried", await File.ReadAllTextAsync(Path.Combine(root, file), cancellationToken));
        Assert.Empty(carriage.Transport.DeleteAsked);
        Assert.Empty(carriage.Transport.Dropped);
        Assert.EndsWith(
            $"{host}: '{file}' was put in place in '{root}', and the pieces it was made from could not be removed: the piece is held. "
                + "The next carrying of it clears them.",
            Assert.Single(ErrorLines(carriage), line => line.Contains("was put in place", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>The lines said on the standard error of <paramref name="carriage"/>'s services.</summary>
    private static IEnumerable<string> ErrorLines(Carriage carriage)
        => carriage.Harness.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r'));

    /// <summary>
    /// A carry to two hosts whose second ends it - the host lost (15), its copy refused (13), the command stopped (130) or a
    /// place the walk could not see past met (13) - ends in that end's own code and words, as the sync of a tree does, and
    /// keeps the first host's line: what was carried there is said. The place is carried on the answer. Red where a carry
    /// ran outside the one end of a host's work (SyncService.SyncHostsAsync), whose second host's end then left the first
    /// host's carry unsaid.
    /// </summary>
    /// <param name="end">What the second host's carry ends with.</param>
    /// <param name="code">The code the command ends in.</param>
    [Theory]
    [InlineData("lost", HarnessExit.HostUnavailable)]
    [InlineData("refused", HarnessExit.Refused)]
    [InlineData("stopped", HarnessExit.Cancelled)]
    [InlineData("untold", HarnessExit.Refused)]
    public async Task ACarryWhoseSecondHostEndsIt_EndsInThatCode_KeepingWhatTheFirstWasCarried(string end, int code)
    {
        using var temp = new TempDirectory();
        using var stopping = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;

        await stopping.CancelAsync();

        Exception failure = end switch
        {
            "lost" => new HarnessException(HarnessExit.HostUnavailable, "ssh: the link dropped writing it"),
            "refused" => SyncRefusals.Unmade("'.git' is a link, which a sync never goes through."),
            "stopped" => new OperationCanceledException(stopping.Token),
            _ => new UntoldPathException("/tree/x", "/tree", "is shut"),
        };

        // The second host written ends the carry as its one file is about to be.
        var reached = new List<HostId>();

        await OverTwoHostsAsync(
            temp,
            (harness, host) => new RecordingTransport(SyncKit.Transport(harness), reports: host)
            {
                WhileWriting = () =>
                {
                    reached.Add(host);
                    return reached.Count == 2 ? Task.FromException(failure) : Task.CompletedTask;
                },
            },
            async (service, copies) =>
            {
                var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

                Assert.Equal(2, reached.Count);
                Assert.Equal((code, KnownCauses.Meaning(failure).Message), (outcome.ExitCode, outcome.Message));
                Assert.Equal([$"{reached[0]}: carried 1 artifact file(s) of run '{RunId}'"], outcome.Details ?? []);
                Assert.Same(failure as UntoldPathException, outcome.Untold);
                Assert.True(File.Exists(Path.Combine(copies[reached[0].Name], KeptAt(0))));
                Assert.False(File.Exists(Path.Combine(copies[reached[1].Name], KeptAt(0))));
            },
            cancellationToken);
    }

    /// <summary>
    /// A carry asks every host's machine to admit each path it carries before anything is written on any host, on a dry run
    /// too: where the second asked refuses one, the command is refused in its words, with nothing written on the first. Red
    /// where the admission was not asked - on Windows a Linux run's 'a\b.txt' landed over its 'a/b.txt', and one whose '..'
    /// parts reached the copy's source replaced it - or asked of a host only as its own files were about to be written, and
    /// where a dry run passed what the carry refuses.
    /// </summary>
    /// <param name="dryRun">Whether only asked what it would do.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACarry_IsAdmittedByEveryHost_BeforeAnythingIsWrittenOnAny_ItsDryRunAlike(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var refusal = new HarnessException(HarnessExit.Refused, SyncServiceTests.TakenForAnother(KeptAt(0), "payload-0.txt"));
        var admitting = new List<HostId>();
        var transports = new List<RecordingTransport>();

        await OverTwoHostsAsync(
            temp,
            (harness, host) =>
            {
                var transport = new RecordingTransport(SyncKit.Transport(harness), reports: host)
                {
                    WhileAdmitting = () =>
                    {
                        admitting.Add(host);
                        return admitting.Count == 2 ? Task.FromException(refusal) : Task.CompletedTask;
                    },
                };

                transports.Add(transport);

                return transport;
            },
            async (service, copies) =>
            {
                var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun) { Artifact = RunId }, [], cancellationToken);

                Assert.Equal((HarnessExit.Refused, refusal.Message), (outcome.ExitCode, outcome.Message));
                Assert.Empty(outcome.Details ?? []);
                Assert.Equal(["pi", "pj"], admitting.Select(host => host.Name).Order(StringComparer.Ordinal));
                Assert.Equal([KeptAt(0), KeptAt(0)], transports.SelectMany(transport => transport.Admitted).SelectMany(paths => paths));
                Assert.Empty(transports.SelectMany(transport => transport.Written));
                Assert.Empty(transports.SelectMany(transport => transport.DeleteAsked));
                Assert.All(copies.Values, copy => Assert.False(File.Exists(Path.Combine(copy, KeptAt(0)))));
            },
            cancellationToken);

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "Each host's machine then admits every path the carry names, one `admit` request a host, before anything is written on any and by a dry "
                + "run too (`SyncService.AdmitCarriedAsync`, through `ISyncTransport.AdmitAsync`): on a Windows host a Linux run's `a\\b.txt`, which "
                + "would land over its `a/b.txt`, or whose `..` parts would reach a file of the copy's own, is refused (`13`) naming it."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run that kept one name in two cases, carried to two hosts of which the second asked alone finds names in any case, is
    /// refused naming that one before anything is written on either. Red where only the first host's answer was read, or where
    /// the first was written before the second was asked.
    /// </summary>
    [Fact]
    public async Task ARunKeepingOneNameInTwoCases_IsRefusedForTheSecondHostThatFindsItSo_NothingWrittenOnEither()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var upper = KeptAt(0).Replace("payload-0", "Payload-0", StringComparison.Ordinal);
        var transports = new List<RecordingTransport>();
        var inspected = new List<HostId>();

        await OverTwoHostsAsync(
            temp,
            (harness, host) =>
            {
                var transport = new RecordingTransport(SyncKit.Transport(harness), reports: host)
                {
                    InspectedAs = answer =>
                    {
                        inspected.Add(host);
                        return answer with { NamesIgnoreCase = inspected.Count == 2 };
                    },
                };

                transports.Add(transport);

                return transport;
            },
            async (service, copies) =>
            {
                var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

                Assert.Equal((HarnessExit.Refused, 2), (outcome.ExitCode, inspected.Count));
                Assert.StartsWith(
                    $"{inspected[1]}: what that run kept spells one name two ways, '{upper}' and '{KeptAt(0)}', and the file system of '",
                    outcome.Message,
                    StringComparison.Ordinal);
                Assert.Empty(outcome.Details ?? []);
                Assert.Empty(transports.SelectMany(transport => transport.Written));
            },
            cancellationToken,
            files => new KeptInTwoCases(files, folds: false));
    }

    /// <summary>
    /// A copy on Windows admits none of the names a run on Linux keeps that Windows reads as another place: one holding a
    /// '\' beside the file its parts name or alone, one whose parts climb to the copy's own source, and one ending in a dot. Each is
    /// refused naming it. Red where a carried name was read as a path given as written.
    /// </summary>
    /// <param name="kept">The file the run kept, below its step's directory.</param>
    /// <param name="name">The name of it Windows takes for another.</param>
    /// <param name="alone">Whether the run kept that file alone, with none at the place its parts name.</param>
    [Theory]
    [InlineData(@"a\b.txt", @"a\b.txt", false)]
    [InlineData(@"a\b.bin", @"a\b.bin", true)]
    [InlineData(@"x\..\..\..\..\..\..\..\..\src\a.c", @"x\..\..\..\..\..\..\..\..\src\a.c", false)]
    [InlineData("a.txt.", "a.txt.", false)]
    public async Task OnWindows_ANameARunKeptThatWouldLandElsewhere_IsNotAdmitted(string kept, string name, bool alone)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a '\\' in a name as a separator and drops a name's last dot.");

        using var temp = new TempDirectory();
        var below = PathPatterns.Normalize(HarnessLayout.ActionArtifactsRelative(Action, RunId, Leg));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => SyncKit.Transport(new HarnessFactory())
            .AdmitAsync(temp.Path, alone ? [$"{below}/{kept}"] : [$"{below}/a/b.txt", $"{below}/{kept}"], TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.Refused, SyncServiceTests.TakenForAnother($"{below}/{kept}", name)), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A tree whose run kept one file, and two ssh hosts a leg of it runs on, each holding a copy the harness made and reached
    /// through what <paramref name="reach"/> makes of it: what <paramref name="act"/> does with the sync and the copies, each
    /// by its host's name; <paramref name="over"/>, where given, is what this machine reads its files through.
    /// </summary>
    private static async Task OverTwoHostsAsync(
        TempDirectory temp,
        Func<HarnessFactory, HostId, ISyncTransport> reach,
        Func<ISyncService, IReadOnlyDictionary<string, string>, Task> act,
        CancellationToken cancellationToken,
        Func<IFileSystem, IFileSystem>? over = null)
    {
        var harness = new HarnessFactory();
        var copies = new Dictionary<string, string>(StringComparer.Ordinal) { ["pi"] = SyncKit.CopyPath(temp), ["pj"] = SyncKit.CopyPath(temp) };

        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "a\n", cancellationToken);
        await harness.InitializeHarnessAsync(
            temp.Path,
            cancellationToken,
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Hosts = new HostsConfig
                {
                    Ssh =
                    {
                        ["pi"] = new SshHostConfig { RepositoryPath = copies["pi"] },
                        ["pj"] = new SshHostConfig { RepositoryPath = copies["pj"] },
                    },
                },
                SshItems = ["pi", "pj"],
                Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64"), ["risc"] = HostDoubles.Leg("linux", "riscv64") },
            });
        await harness.CommitAllAsync(temp.Path, "initial", cancellationToken);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(temp.Path, KeptAt(0)))!);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, KeptAt(0)), "carried", cancellationToken);

        var factory = Substitute.For<ISyncTransportFactory>();
        factory.For(Arg.Any<HostReport>()).Returns(call => reach(harness, call.Arg<HostReport>().Host));

        try
        {
            foreach (var copy in copies.Values)
            {
                await SyncKit.Transport(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            }

            var service = SyncKit.Service(
                harness,
                inspector: new RecordingInspector(host => host.Kind == HostKind.Local
                    ? new HostReport { Host = host, Os = "windows", Processor = "x86_64" }
                    : new HostReport { Host = host, Os = "linux", Processor = host.Name == "pi" ? "arm64" : "riscv64" }),
                transports: factory,
                fileSystem: over?.Invoke(harness.FileSystem));

            await act(service, copies);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// And when the cleanup cannot finish either - the host refusing a removal as it answers it - what stayed is named, and
    /// every file after it is still asked: a host that answers may remove the next. This is the one outcome where a later
    /// step can read a run's artifacts and be measuring less than the producer kept, so it is the one that must not be quiet.
    /// </summary>
    [Fact]
    public async Task ACarryThatCouldNotBeTakenBack_NamesWhatIsStillThere()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            failsWrite: 3,
            refusesDeletion: 1);

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            cancellationToken);

        var (first, second) = (carriage.Transport.Written[0], carriage.Transport.Written[1]);
        var said = Assert.Single(ErrorLines(carriage), line => line.Contains("could not be taken back", StringComparison.Ordinal));

        Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);
        Assert.Equal([(first, true), (second, true), (KeptAt(2), true)], carriage.Transport.DeleteAsked);
        Assert.Equal([second, KeptAt(2)], carriage.Transport.Deleted);
        Assert.EndsWith(
            "ssh vps: the carry stopped part way and 1 of the 3 file(s) it had written, or may have, could not be taken back, so that run's artifacts are "
            + "there in part and a step reading them would measure less than was kept. Remove them before running anything that reads "
            + $"them: {first}",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A carry whose host answers no removal, stopped as its first file was being written, names that file as one that may be
    /// there, and says the run's artifacts may be there in part, never that they are. Where a file stood there before the
    /// carry, one is there still only where the removal never reached the host: it is named so, which of the two it holds
    /// untold, and the artifacts are there in part; where the removal may have been served and its answer lost, the file is
    /// one that may have been removed, as one that was. Red where a file that certainly stands there was named as one that
    /// may not, and where one the host had removed was said to be there.
    /// </summary>
    /// <param name="stands">Whether the copy held that file before the carry, holding something else.</param>
    /// <param name="removal">What became of the removal: lost, with nothing done; lost once the file was removed; or never at the host.</param>
    [Theory]
    [InlineData(false, "lost")]
    [InlineData(false, "unreached")]
    [InlineData(true, "lost")]
    [InlineData(true, "removed")]
    [InlineData(true, "unreached")]
    public async Task ACarryWhoseOnlyFileMayHaveLanded_OverAHostThatAnswersNoRemoval_NamesItAsWhatIsKnownOfIt(bool stands, string removal)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var unreached = removal == "unreached";
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            failsWrite: 1,
            answersNoDeletion: true,
            unreachedByDeletion: unreached,
            losesAnswerOfDeletion: removal == "removed");

        if (stands)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(carriage.Copy, KeptAt(0)))!);
            await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(0)), "altered", cancellationToken);
        }

        await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        var known = !stands ? "which may not be there"
            : unreached ? "which is there, holding what stood there before or what was carried"
            : "which may have been removed, and else holds what stood there before or what was carried";

        Assert.Equal(stands && removal != "removed", File.Exists(Path.Combine(carriage.Copy, KeptAt(0))));
        Assert.EndsWith(
            $"ssh vps: the carry stopped part way and 1 of the 1 file(s) it had written, or may have, {(unreached ? "could not be" : "may not have been")} taken back "
            + $"(the removal of '{KeptAt(0)}' was not answered: '{KeptAt(0)}' could not be removed: the host did not answer, so none after it was asked), so that run's "
            + $"artifacts {(stands && unreached ? "are" : "may be")} there in part and a step reading them would measure less than was kept. Remove them before running "
            + $"anything that reads them: {KeptAt(0)} ({known})",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped part way", StringComparison.Ordinal)),
            StringComparison.Ordinal);

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "a file is said to be there only where its removal was not asked, or what it ended with proves it was not made "
                + "(`SyncPieces.RemovedNothing`) - the host refused it, or never served it: told by the request, not sent as the wait for an earlier one "
                + "ended first or ended before its agent started (`HostOutages.NeverServed`), never by what its end is called - and one whose removal may "
                + "have been made, its answer lost or its output read here no more, is said to be one that may have been removed, each such file of them;"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A carry whose host does not answer the removal of what it had written, asked in one request, asks it no more: it would
    /// wait for the host again, so every file is named as stayed, and why - the host waited for once, never once a file -
    /// each the host may have come to before it was lost as one that may have been removed.
    /// Each removal is asked under the command's stop, which had not come - and one that comes while the first waits for the
    /// host ends it so too: the host may have made it. Red where a removal a stop ended was read as one never made.
    /// </summary>
    /// <param name="stopped">Whether the command's stop comes while the removal waits for the host, rather than the host being lost under it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACarryWhoseHostDoesNotAnswerItsTakingBack_AsksOnce_AndNamesEveryFileStayed(bool stopped)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;

        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            failsWrite: 3,
            answersNoDeletion: true,
            whileDeleting: () =>
            {
                if (stopped)
                {
                    stop.Cancel();
                    throw new OperationCanceledException(stop.Token);
                }
            });

        var outcome = await carriage.Service.SyncHostsAsync(
            temp.Path,
            null,
            new SyncOptions { Artifact = RunId },
            [],
            stop.Token);

        var (first, second) = (carriage.Transport.Written[0], carriage.Transport.Written[1]);

        Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);
        Assert.Equal([(first, true)], carriage.Transport.DeleteAsked);
        Assert.Equal([3], carriage.Transport.DeletionRequests);
        Assert.Contains(
            $"the carry stopped part way and 3 of the 3 file(s) it had written, or may have, may not have been taken back (the removal of '{first}' and the 2 file(s) after it was "
            + (stopped ? "stopped while it waited for the host" : $"not answered: '{first}' could not be removed: the host did not answer")
            + ", so none after them was asked), so that run's artifacts may be there in part and a "
            + "step reading them would measure less than was kept. Remove them before running anything that reads them: "
            + $"{first} (which may have been removed), {second} (which may have been removed), {KeptAt(2)} (which may not be there)",
            carriage.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A host lost once it had answered every removal of a request says nothing more of those files: one it refused is named
    /// as there, with no word of a file not asked where none was left to ask; where a later request was to ask more, the first
    /// of those is named, and each as stayed. Red where the file refused was said never to have been asked.
    /// </summary>
    /// <param name="more">Whether the last file was left for a request of its own.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostLostOnceItAnsweredEveryRemovalAsked_LeavesOnlyThoseAfterThemUnasked(bool more)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            failsWrite: 3,
            refusesDeletion: 2,
            pieces: more ? KeptAt(0).Length * 2 : null,
            endsDeletionRequest: HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false)));

        await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(more ? [2] : [3], carriage.Transport.DeletionRequests);
        Assert.EndsWith(
            $"ssh vps: the carry stopped part way and {(more ? 2 : 1)} of the 3 file(s) it had written, or may have, could not be taken back"
                + (more ? $" (the end of the request for the files before '{KeptAt(2)}' was not answered: ssh vps: the connection ended, so neither it nor any after it was asked)" : string.Empty)
                + ", so that run's artifacts are there in part and a step reading them would measure less than was kept. Remove them before running "
                + $"anything that reads them: {KeptAt(1)}{(more ? $", {KeptAt(2)} (which may not be there)" : string.Empty)}",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped part way", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A taking back whose first removals a host's agent ends in a defect's code (70) asks every removal after them, and names
    /// each such file as one that may have been removed: a defect there may have come after the file went. The command ends in
    /// what stopped the carry. Red where a host's 70 is read as a defect of this process's own: it ended the taking back at the
    /// first file, in the place of what stopped the carry, and named none.
    /// </summary>
    [Fact]
    public async Task EachRemovalAHostsAgentMeetsADefectIn_LeavesItsFileUntold_AndTheNextIsAsked()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;

        // What the transport to a host makes of an agent that ends so.
        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => OneHostsAgentMeetsADefect.To(HostId.Ssh("vps")).DeleteFileAsync("/home/dev/repo", KeptAt(0), cancellationToken));
        var carriage = await WithAHostAsync(temp, cancellationToken, count: 4, failsWrite: 4, endsDeletion: asked => asked <= 2 ? ended : null);

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);

        // All in one request, and then, one having ended at a file, no more than were served.
        Assert.Equal([4, 1, 1, 1], carriage.Transport.DeletionRequests);
        Assert.Equal([KeptAt(0), KeptAt(1), KeptAt(2), KeptAt(3)], carriage.Transport.DeleteAsked.Select(asked => asked.Item1));
        Assert.EndsWith(
            "ssh vps: the carry stopped part way and 2 of the 4 file(s) it had written, or may have, may not have been taken back, so that run's artifacts "
            + "may be there in part and a step reading them would measure less than was kept. Remove them before running anything that reads them: "
            + $"{KeptAt(0)} (which may have been removed), {KeptAt(1)} (which may have been removed)",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped part way", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A removal the host made and whose output could be read here no more leaves its file untold, as one whose answer was
    /// lost does, and the next removals are still asked: each such file is named as one that may have been removed, and only
    /// one whose removal the host refused as one that is there. Red where such an end was read as the host's refusal: files
    /// that were gone were said to be there.
    /// </summary>
    [Fact]
    public async Task EachRemovalMadeThereAndReadNoMoreHere_LeavesItsFileUntold_AndTheNextIsAsked()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 4,
            failsWrite: 4,
            refusesDeletion: 3,
            endsDeletion: asked => asked <= 2 ? new ChildOutputUnreadException("ssh", new IOException("The pipe has been ended."), uncontained: null) : null);

        await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal([KeptAt(0), KeptAt(1), KeptAt(2), KeptAt(3)], carriage.Transport.DeleteAsked.Select(asked => asked.Item1));
        Assert.Equal(
            (false, false, true),
            (File.Exists(Path.Combine(carriage.Copy, KeptAt(0))), File.Exists(Path.Combine(carriage.Copy, KeptAt(1))), File.Exists(Path.Combine(carriage.Copy, KeptAt(2)))));
        Assert.EndsWith(
            "ssh vps: the carry stopped part way and 3 of the 4 file(s) it had written, or may have, may not have been taken back, so that run's artifacts are "
            + "there in part and a step reading them would measure less than was kept. Remove them before running anything that reads them: "
            + $"{KeptAt(0)} (which may have been removed), {KeptAt(1)} (which may have been removed), {KeptAt(2)}",
            Assert.Single(ErrorLines(carriage), line => line.Contains("the carry stopped part way", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What a carry may leave on a host were the process ended where it stands (LeftByAHardStop), read as each file is written
    /// and as each is asked removed: every file from the request that can put it in place until it is seen removed - the one
    /// whose request's end proves nothing was put there no more - and nothing before the first or after the last. Red where a
    /// second interrupt during the removals left part of the run on the host with no line naming it.
    /// </summary>
    /// <param name="refused">Whether the host refuses the third file, rather than being lost under it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachFileACarryMayLeave_IsToldTheHardStop_UntilItIsSeenRemoved(bool refused)
    {
        using var temp = new TempDirectory();
        using var hardStop = new LeftByAHardStop();
        var cancellationToken = TestContext.Current.CancellationToken;
        var told = new List<string>();
        var writes = 0;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            whileWriting: () =>
            {
                told.Add(string.Join(" | ", hardStop.Lines));

                return ++writes < 3 ? Task.CompletedTask
                    : Task.FromException(refused
                        ? SyncRefusals.Unmade("'pack' is a link, which a sync never goes through.")
                        : HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false)));
            },
            whileDeleting: () => told.Add(string.Join(" | ", hardStop.Lines)));

        string Left(params int[] files)
            => $"ssh vps may hold in '{carriage.Copy}' part of the run's artifacts, which a step reading them would measure less by - carry the run again, "
                + $"or remove them before running anything that reads them: {string.Join(", ", files.Select(KeptAt))}";

        Assert.Empty(hardStop.Lines);

        await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(
            refused
                ? [Left(0), Left(0, 1), Left(0, 1, 2), Left(0, 1), Left(1)]

                // The write the host was lost at is made three times more, as the schedule waits.
                : [Left(0), Left(0, 1), Left(0, 1, 2), Left(0, 1, 2), Left(0, 1, 2), Left(0, 1, 2), Left(0, 1, 2), Left(1, 2), Left(2)],
            told);
        Assert.Empty(hardStop.Lines);
    }

    /// <summary>
    /// What a hard stop is told of a second carry names, beside each file of its own the host may hold, each file of the run
    /// that stood there and it did not write over, as it was told of it: one alike bare, one altered as holding something
    /// else - and one it writes over as its own from then on, until the host refuses that write; one it wrote over and then saw
    /// removed is named no more. Red where only the carry's own files were named: the rest of the run, the altered file among
    /// it, was left there unsaid; and where the altered file it had taken away was named as standing there again.
    /// </summary>
    /// <param name="lands">Whether the altered file is written over, a later one refused, rather than refused itself.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondCarrysHardStop_NamesWhatStoodThereBesideItsOwn_AsItWasTold(bool lands)
    {
        using var temp = new TempDirectory();
        using var hardStop = new LeftByAHardStop();
        var cancellationToken = TestContext.Current.CancellationToken;
        var told = new List<string>();
        var again = false;
        var carriage = await WithAHostAsync(
            temp,
            cancellationToken,
            count: 3,
            whileWriting: () =>
            {
                if (!again)
                {
                    return Task.CompletedTask;
                }

                told.Add(string.Join(" | ", hardStop.Lines));

                return told.Count < (lands ? 3 : 2) ? Task.CompletedTask : Task.FromException(SyncRefusals.Unmade("'pack' is a link, which a sync never goes through."));
            },
            whileDeleting: () => told.Add(string.Join(" | ", hardStop.Lines)));

        Task<CommandOutcome> CarryAsync() => carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], cancellationToken);

        Assert.Equal(HarnessExit.Success, (await CarryAsync()).ExitCode);

        // Of the first carry's three, one stands alike, one is gone, one is altered - or the first is altered and the rest gone.
        File.Delete(Path.Combine(carriage.Copy, KeptAt(1)));

        if (lands)
        {
            File.Delete(Path.Combine(carriage.Copy, KeptAt(2)));
        }

        await File.WriteAllTextAsync(Path.Combine(carriage.Copy, KeptAt(lands ? 0 : 2)), "altered", cancellationToken);
        again = true;

        Assert.Equal(HarnessExit.Refused, (await CarryAsync()).ExitCode);

        string Left(string mine, string? others = null)
            => $"ssh vps may hold in '{carriage.Copy}' part of the run's artifacts, which a step reading them would measure less by - carry the run again, "
                + $"or remove them before running anything that reads them: {mine}"
                + (others is null ? string.Empty : $" - and, standing there before this carry and left: {others}");

        var whereRefused = Left(KeptAt(1), $"{KeptAt(0)}, {KeptAt(2)} (holding something else than the run kept)");
        var firstTwo = Left($"{KeptAt(0)}, {KeptAt(1)}");

        Assert.Equal(
            lands
                ? [Left(KeptAt(0)), firstTwo, Left($"{KeptAt(0)}, {KeptAt(1)}, {KeptAt(2)}"), firstTwo, Left(KeptAt(1))]
                : [whereRefused, Left($"{KeptAt(1)}, {KeptAt(2)}", KeptAt(0)), whereRefused],
            told);
        Assert.Empty(hardStop.Lines);
    }

    /// <summary>
    /// A clean-up after a stop runs under the command's stop only where that stop had not come as it began: the stop that ended
    /// the carrying is what the clean-up answers, and never cuts it short.
    /// </summary>
    [Fact]
    public void ACleanUpAfterAStop_RunsUnderTheCommandsStop_OnlyWhereItHadNotCome()
    {
        using var live = new CancellationTokenSource();
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();

        Assert.Equal(
            (live.Token, false),
            (SyncPieces.CleanUpUnder(live.Token), SyncPieces.CleanUpUnder(stopped.Token).CanBeCanceled));
    }

    /// <summary>
    /// A clean-up's request leaves nothing more worth asking only where the host did not answer it - it came to no report - or a
    /// stop came while it waited for the host; a request the host answered by refusing it, or in a shape this build cannot
    /// read, which ends in the same code as no answer - or a stop that had not come - leaves the next to ask.
    /// </summary>
    [Theory]
    [InlineData("unanswered", true, "was not answered: ssh vps: the connection ended.")]
    [InlineData("different builds", true, null)]
    [InlineData("stopped", true, "was stopped while it waited for the host")]
    [InlineData("stopped", false, null)]
    [InlineData("refused", true, null)]
    [InlineData("unreadable", true, null)]
    public void ACleanUpsRequest_LeavesNothingMoreToAsk_OnlyWhereItsHostDidNotAnswerOrAStopCame(string ended, bool stop, string? why)
    {
        using var source = new CancellationTokenSource();

        if (stop)
        {
            source.Cancel();
        }

        Exception exception = ended switch
        {
            "unanswered" => HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false)),
            "different builds" => SyncServe.DifferentBuilds("The far side answered in a shape this build cannot read: it holds null."),
            "stopped" => new OperationCanceledException(source.Token),
            "refused" => new HarnessException(HarnessExit.CommandFailed, "'a.txt' could not be removed"),
            "unreadable" => new IOException("the disk is full"),
            _ => throw new ArgumentOutOfRangeException(nameof(ended), ended, "no such end"),
        };

        Assert.Equal(why, SyncPieces.Unanswered(exception, source.Token));
    }

    /// <summary>
    /// A stopped carrying's pieces are removed under the command's stop: one that comes while their removal waits for the host
    /// ends it, and is said, and the carrying's own failure is what is raised, never the stop.
    /// </summary>
    [Fact]
    public async Task APiecesRemovalStoppedWhileItWaitsForTheHost_IsSaid_AndTheCarryingsOwnFailureRaised()
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var root = temp.Combine("copy");
        Directory.CreateDirectory(root);

        var transport = new RecordingTransport(SyncKit.Transport(new HarnessFactory()), reports: HostId.Ssh("vps")) { StopsDropping = stop };
        var changed = new HarnessException(HarnessExit.CommandFailed, "'big.bin' changed while it was read");
        var told = new List<string>();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => SyncPieces.SendAsync(
            SyncFilePiece.Starting(new FileContent(3, SyncKit.AnyContent), [1, 2, 3]),
            (_, _) => throw new InvalidOperationException("the file is one piece"),
            (_, _) => throw new InvalidOperationException("no piece of the file was held"),
            transport,
            root,
            "big.bin",
            () => changed,
            told.Add,
            executable: null,
            placing: null,
            stop.Token));

        Assert.Same(changed, raised);
        Assert.Equal(
            [
                $"ssh vps: the pieces of 'big.bin' sent to '{root}' before carrying it stopped could not be removed there: their removal was "
                + "stopped while it waited for the host. The next carrying of it clears them.",
            ],
            told);
    }

    /// <summary>
    /// A stopped carrying's pieces whose removal the host did not answer, or refused, are said by the one reading of a
    /// clean-up's request (<see cref="SyncPieces.Unanswered"/>) - a host that did not answer, of the removal; a refusal, in
    /// its own words - and the carrying's own failure is what is raised.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.HostUnavailable, "ssh vps: the connection ended.", "their removal was not answered: ssh vps: the connection ended")]
    [InlineData(HarnessExit.CommandFailed, "'big.bin' could not be removed: it is in use there.", "'big.bin' could not be removed: it is in use there")]
    public async Task APiecesRemovalTheHostDidNotAnswerOrRefused_IsSaidAsAnyCleanUpsRequestIs_AndTheCarryingsOwnFailureRaised(int exit, string failure, string said)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        Directory.CreateDirectory(root);

        var transport = new RecordingTransport(SyncKit.Transport(new HarnessFactory()), reports: HostId.Ssh("vps"))
        {
            // A host that did not answer: a request that came to no report.
            FailsDropping = exit == HarnessExit.HostUnavailable
                ? HostOutages.Unreported(failure, HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false))
                : new HarnessException(exit, failure),
        };
        var changed = new HarnessException(HarnessExit.CommandFailed, "'big.bin' changed while it was read");
        var told = new List<string>();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => SyncPieces.SendAsync(
            SyncFilePiece.Starting(new FileContent(3, SyncKit.AnyContent), [1, 2, 3]),
            (_, _) => throw new InvalidOperationException("the file is one piece"),
            (_, _) => throw new InvalidOperationException("no piece of the file was held"),
            transport,
            root,
            "big.bin",
            () => changed,
            told.Add,
            executable: null,
            placing: null,
            TestContext.Current.CancellationToken));

        Assert.Same(changed, raised);
        Assert.Equal(["big.bin"], transport.Dropped);
        Assert.Equal(
            [$"ssh vps: the pieces of 'big.bin' sent to '{root}' before carrying it stopped could not be removed there: {said}. The next carrying of it clears them."],
            told);
    }

    /// <summary>
    /// A file whose path the copy refuses to join to its root - one leaving the tree, and on Windows one naming a name it
    /// takes for another - is refused as its first piece is written, and no piece of it was ever kept there: nothing is
    /// dropped and nothing is warned of, the refusal raised alone and the copy left holding nothing. Red where the drop
    /// that follows a stopped carrying was refused by the same path, and warned that pieces "sent before carrying it
    /// stopped" stayed, which none had.
    /// </summary>
    /// <param name="path">The file's path, as a plan carries it.</param>
    [Theory]
    [InlineData("../big.bin")]
    [InlineData("big.bin ")]
    public async Task AFileWhosePathTheCopyRefuses_IsRefusedAtItsFirstPiece_NothingDroppedNorWarnedOf(string path)
    {
        Assert.SkipWhen(path.EndsWith(' ') && !OperatingSystem.IsWindows(), "Only Windows takes a name ending in a space for another.");

        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        Directory.CreateDirectory(root);

        var told = new List<string>();
        var raised = await Assert.ThrowsAsync<HarnessException>(() => SyncPieces.SendAsync(
            SyncFilePiece.Starting(new FileContent(3, SyncKit.AnyContent), [1, 2, 3]),
            (_, _) => throw new InvalidOperationException("the file is one piece"),
            (_, _) => throw new InvalidOperationException("no piece of the file was held"),
            SyncKit.Transport(new HarnessFactory()),
            root,
            path,
            () => new InvalidOperationException("the file did not change"),
            told.Add,
            executable: null,
            placing: null,
            TestContext.Current.CancellationToken));

        var refusal = path.EndsWith(' ')
            ? $"'{path}' names '{path}', which this machine would take for another name - Windows drops the spaces and dots a name ends with, "
                + "takes a device's name for the device, reads a '\\' in a name as a separator and a ':' as a drive or a stream, and "
                + "holds no '*', '?', '\"', '<', '>', '|' or control character in a name - so a sync will not touch it."
            : $"'{path}' resolves outside '{root}', so a sync will not touch it.";

        Assert.Equal((HarnessExit.Refused, refusal), (raised.ExitCode, raised.Message));
        Assert.Empty(told);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    /// <summary>A run's artifacts here, a host holding a copy of this tree, and what joins them.</summary>
    /// <param name="Harness">The services, and the streams a warning is written to.</param>
    /// <param name="Service">The sync under test.</param>
    /// <param name="Transport">What the host was asked, and what it was given.</param>
    /// <param name="Copy">Where the host's copy is here, which a test writes the host's files at.</param>
    /// <param name="Spelt">Where the host keeps its copy, as it names it: its repositoryPath, which is what it says of the copy.</param>
    private sealed record Carriage(
        HarnessFactory Harness,
        ISyncService Service,
        RecordingTransport Transport,
        string Copy,
        string Spelt);

    /// <summary>Where the run kept its <paramref name="index"/>th file, relative to the tree root.</summary>
    /// <param name="index">Which of the kept files.</param>
    private static string KeptAt(int index) => PathPatterns.Normalize(Path.Combine(
        HarnessLayout.ActionArtifactsRelative(Action, RunId, Leg),
        "pack",
        $"payload-{index.ToString(CultureInfo.InvariantCulture)}.txt"));

    /// <summary>
    /// A tree whose run kept <paramref name="count"/> files, and one ssh host a leg of it runs on.
    /// </summary>
    /// <param name="temp">The tree.</param>
    /// <param name="cancellationToken">Stops the setup.</param>
    /// <param name="answers">What the host should say about its copy, or null to let it look.</param>
    /// <param name="count">How many files the run kept.</param>
    /// <param name="failsWrite">Which write the link drops on, counting from one, or zero for none.</param>
    /// <param name="answersNoDeletion">Whether the host answers no removal of the cleanup after a dropped link.</param>
    /// <param name="failsRead">Which read the link drops on, counting from one, or zero for none.</param>
    /// <param name="isolation">This machine's isolation, whose hidden places a pull of a host reaching them is held to; null for the double that hides none.</param>
    /// <param name="refusesDeletion">Which removal of that cleanup the host refuses as it answers it, counting from one, or zero for none.</param>
    /// <param name="host">The host the copy is kept on: the ssh host <c>vps</c> where left out.</param>
    /// <param name="hostHidden">The places the host's own isolation hides: none where left out.</param>
    /// <param name="fileSystem">What this machine and the host's side both read through: the real file system where left out.</param>
    /// <param name="mounts">What the host's mount table holds: no mount where left out.</param>
    /// <param name="keepsHandedAsSpelt">Whether the host keeps each place handed as it is spelt, as a host of another system does.</param>
    /// <param name="windows">What Windows says of where a place is, as this machine judges the host's mounts: a machine of a C: and a D: disk where left out.</param>
    /// <param name="mounted">
    /// The directories here a WSL host names as its mounts of this machine's drives, each by the name it gives it: none where
    /// left out, the rest of its files being a directory of their own here.
    /// </param>
    /// <param name="losesAnswerOfWrite">Which write the host makes and its answer is then lost, counting from one, or zero for none.</param>
    /// <param name="pieces">The most bytes a piece of a file holds over the connection, or null for the transport's own.</param>
    /// <param name="whileWriting">What happens as each whole file is about to be written, where given.</param>
    /// <param name="unread">The file or the directory a pull names that the host's agent cannot read, if any.</param>
    /// <remarks>
    /// The host's side is a real transport against a directory here, so what these tests assert
    /// about a copy is what a copy actually became rather than what a stand-in was told to say. A WSL distribution names its
    /// files as Linux does, on every system these tests run on: its copy is kept in its own files, as a distribution's is, by a
    /// name the configuration takes for one (<see cref="RecordingTransport.Spelling"/>).
    /// </remarks>
    /// <param name="failsInspecting">What the host's look at its copy ends with, where it fails.</param>
    /// <param name="unreachedByDeletion">Whether a removal the host answers none of never reached it.</param>
    /// <param name="losesAnswerOfDeletion">Whether a removal the host answers none of was made there before its answer was lost.</param>
    /// <param name="whileDeleting">What happens as each removal is asked.</param>
    /// <param name="endsDeletionRequest">What each request for deletions ends with once the host answered every file of it.</param>
    /// <param name="endsDeletion">What each removal, counting from one, ends with once it was made there, where it ends so.</param>
    /// <param name="lockDenied">Whether the tree's run lock, which the carry holds the copy in, is one this user may not read.</param>
    /// <param name="running">Which files of the host's copy can be run, where it keeps that whatever this machine does (<see cref="RecordingTransport.Running"/>).</param>
    /// <param name="runningMeansNothing">Whether what it says of that means nothing (<see cref="RecordingTransport.RunningMeansNothing"/>).</param>
    /// <param name="runningHere">Which files of this tree can be run, likewise.</param>
    /// <param name="throughAnAgent">Whether the copy is reached through this build's own agent, as a host's is, never as a directory here.</param>
    private static async Task<Carriage> WithAHostAsync(
        TempDirectory temp,
        CancellationToken cancellationToken,
        SyncInspectAnswer? answers = null,
        int count = 1,
        int failsWrite = 0,
        bool answersNoDeletion = false,
        int failsRead = 0,
        IAgentIsolation? isolation = null,
        int refusesDeletion = 0,
        HostId? host = null,
        IReadOnlyList<IsolatedPath>? hostHidden = null,
        IFileSystem? fileSystem = null,
        string? mounts = null,
        bool keepsHandedAsSpelt = false,
        IWindowsPlaces? windows = null,
        IReadOnlyList<(string Spelt, string Here)>? mounted = null,
        int losesAnswerOfWrite = 0,
        int? pieces = null,
        Func<Task>? whileWriting = null,
        string? unread = null,
        HarnessException? failsInspecting = null,
        bool unreachedByDeletion = false,
        bool losesAnswerOfDeletion = false,
        Action? whileDeleting = null,
        Func<int, Exception?>? endsDeletion = null,
        Exception? endsDeletionRequest = null,
        bool lockDenied = false,
        Dictionary<string, bool>? running = null,
        bool runningMeansNothing = false,
        Dictionary<string, bool>? runningHere = null,
        bool throughAnAgent = false)
    {
        var harness = new HarnessFactory();
        var onHost = host ?? HostId.Ssh("vps");

        // Beside the tree rather than inside it, as a host's copy is, and spelled without the
        // '..' the configuration refuses in a repositoryPath. A WSL distribution's files are a directory of their own here,
        // its copy in its home there.
        var beside = temp.Beside(onHost.Kind == HostKind.Wsl ? "wsl-" : "copy-");
        IReadOnlyList<(string Spelt, string Here)> spelling = onHost.Kind == HostKind.Wsl ? [("/", beside), .. mounted ?? []] : [];
        var spelt = onHost.Kind == HostKind.Wsl ? "/home/u/copy" : beside;

        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "a\n", cancellationToken);

        await harness.InitializeHarnessAsync(
            temp.Path,
            cancellationToken,
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Hosts = onHost.Kind == HostKind.Wsl
                    ? new HostsConfig { Wsl = { [onHost.Name] = new WslHostConfig { RepositoryPath = spelt } } }
                    : new HostsConfig { Ssh = { [onHost.Name] = new SshHostConfig { RepositoryPath = spelt } } },
                SshItems = onHost.Kind == HostKind.Ssh ? [onHost.Name] : [],
                WslDistros = onHost.Kind == HostKind.Wsl ? [onHost.Name] : [],
                Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
            });

        await harness.CommitAllAsync(temp.Path, "initial", cancellationToken);

        var kept = Path.Combine(temp.Path, HarnessLayout.ActionArtifactsRelative(Action, RunId, Leg), "pack");
        Directory.CreateDirectory(kept);

        for (var index = 0; index < count; index++)
        {
            await File.WriteAllTextAsync(Path.Combine(kept, $"payload-{index.ToString(CultureInfo.InvariantCulture)}.txt"), "carried", cancellationToken);
        }

        var local = SyncKit.Transport(harness, fileSystem);

        await using var transport = new RecordingTransport(throughAnAgent ? SyncKit.AgentHere(harness) : local, reports: onHost)
        {
            Spelling = spelling,
            HostHidden = hostHidden ?? [],
            MountTable = mounts ?? string.Empty,
            KeepsHandedAsSpelt = keepsHandedAsSpelt,
            Answers = answers,
            FailsWrite = failsWrite,
            AnswersNoDeletion = answersNoDeletion,
            UnreachedByDeletion = unreachedByDeletion,
            LosesAnswerOfDeletion = losesAnswerOfDeletion,
            WhileDeleting = whileDeleting,
            EndsDeletion = endsDeletion,
            EndsDeletionRequest = endsDeletionRequest,
            RefusesDeletion = [refusesDeletion],
            FailsRead = failsRead,
            LosesAnswerOfWrite = losesAnswerOfWrite,
            Pieces = pieces,
            WhileWriting = whileWriting,
            Unread = unread,
            FailsInspecting = failsInspecting,
            Running = running,
            RunningMeansNothing = runningMeansNothing,
        };

        var factory = Substitute.For<ISyncTransportFactory>();
        factory.For(Arg.Any<HostReport>()).Returns(transport);
        var copy = transport.Here(spelt);

        // A copy this harness made, which is what a carry requires, unless a test says otherwise.
        await local.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);

        var locks = new HarnessLayout(temp.Path, temp.Path).LockFile;

        if (lockDenied)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(locks)!);
            await File.WriteAllTextAsync(locks, "[]", cancellationToken);
        }

        var service = SyncKit.Service(
            harness,
            inspector: new RecordingInspector(host => host.Kind == HostKind.Local
                ? new HostReport { Host = host, Os = "windows", Processor = "x86_64" }
                : new HostReport { Host = host, Os = "linux", Processor = "arm64" }),
            transports: factory,
            local: runningHere is null ? local : new RecordingTransport(local) { Running = runningHere },
            fileSystem: new DriveRoots(fileSystem ?? harness.FileSystem),
            git: runningHere is null ? null : new InterceptingGitClient(harness.GitClient) { Trusts = true },
            isolation: isolation,
            windows: windows ?? WindowsDriveMountsTests.Machine(),
            runLock: lockDenied ? new RunLock(new Held(harness.FileSystem, locks, denied: true), harness.Output, harness.Identity, harness.HostCopyRecord) : null);

        return new Carriage(harness, service, transport, copy, spelt);
    }

    /// <summary>
    /// A carry a person typed whose host is lost within a file goes on, once the host is back, at the first piece not there -
    /// nothing before it is sent again, and the file is there whole - and says the wait and where it goes on from. Red where the
    /// carry ended as the host was lost.
    /// </summary>
    [Fact]
    public async Task ACarryWhoseHostIsLostWithinAFile_GoesOnWhereItStood()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var carriage = await WithAHostAsync(temp, token, pieces: 2);
        var lost = false;

        carriage.Transport.AfterPiece = (_, offset) =>
        {
            if (offset == 4 && !lost)
            {
                lost = true;
                throw HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false));
            }
        };

        var outcome = await carriage.Service.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = RunId }, [], token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([0L, 2, 4, 6], carriage.Transport.PiecesSent.Select(sent => sent.Offset));
        Assert.Equal([(KeptAt(0), 0), (KeptAt(0), 3)], carriage.Transport.Begun);
        Assert.Equal("carried", await File.ReadAllTextAsync(Path.Combine(carriage.Copy, KeptAt(0).Replace('/', Path.DirectorySeparatorChar)), token));
        Assert.Contains("tries again in 5s", carriage.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains("6 bytes of 7 bytes are there from before", carriage.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A pull a person typed whose host is lost within a file goes on at the first piece not here, and the files after it follow.
    /// Red where the pull ended as the host was lost.
    /// </summary>
    [Fact]
    public async Task APullWhoseHostIsLostWithinAFile_GoesOnWhereItStood()
    {
        using var temp = new TempDirectory();
        using var landing = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile("big.bin", "abcdefg");
        temp.WriteFile("small.txt", "s");

        var read = new List<long>();
        var from = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("vps"))
        {
            Pieces = 2,
            PullingAt = (path, offset) =>
            {
                if (path != "big.bin")
                {
                    return;
                }

                read.Add(offset);

                if (offset == 4 && read.Count(at => at == 4) == 1)
                {
                    throw HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false));
                }
            },
        };
        var pulled = await SyncKit.Service(harness).PullAsync(from, temp.Path, landing.Path, ["big.bin", "small.txt"], [], token);

        Assert.Null(pulled.Stopped);
        Assert.Equal(["big.bin", "small.txt"], pulled.Files);

        // The one lost is read again; none before it is.
        Assert.Equal([0L, 2, 4, 4, 6], read);
        Assert.Equal("abcdefg", await File.ReadAllTextAsync(landing.Combine("big.bin"), token));
        Assert.Equal("s", await File.ReadAllTextAsync(landing.Combine("small.txt"), token));
    }

    /// <summary>The real file system, except that a share's path is asked nothing of: no test reaches WSL's.</summary>
    private sealed class NoShareReached(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path : base.ResolveLinks(path);

        public override bool DirectoryExists(string path) => !path.StartsWith(@"\\", StringComparison.Ordinal) && base.DirectoryExists(path);

        public override bool FileExists(string path) => !path.StartsWith(@"\\", StringComparison.Ordinal) && base.FileExists(path);

    }

    private static async Task<(HarnessFactory Harness, ISyncService Service)> PrepareAsync(
        TempDirectory temp,
        CancellationToken cancellationToken)
    {
        var harness = new HarnessFactory();

        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "a\n", cancellationToken);

        await harness.InitializeHarnessAsync(temp.Path, cancellationToken, new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "initial", cancellationToken);

        var service = SyncKit.Service(harness);

        return (harness, service);
    }
}
