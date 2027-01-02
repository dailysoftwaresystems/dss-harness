using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Where a leg that names no host goes: the machine that holds what the command uses of an earlier one, or else the one it
/// ends on first, by what waits on each machine and how long the leg took there before.
/// </summary>
public sealed class LegChoiceTests
{
    private const string Root = "/repo";

    private static readonly HostId Near = HostId.Ssh("near");

    private static readonly HostId Far = HostId.Ssh("far");

    /// <summary>
    /// A leg moves only where it would wait here and another machine ends it sooner, its build from nothing counted; and a
    /// machine is measured for it only then. A time no run of its kind gave is said as a guess, and with none at all it stays,
    /// saying so. Red where a leg is placed on the first machine that takes it whatever waits there.
    /// </summary>
    /// <param name="waits">The minutes of the leg that holds this machine's one slot; none where it is free.</param>
    /// <param name="here">How long the leg took here before.</param>
    /// <param name="near">How long it took on the other machine, with a build there.</param>
    /// <param name="cold">How long it took there from nothing.</param>
    /// <param name="built">Whether a build of it is there.</param>
    /// <param name="on">Where it goes.</param>
    /// <param name="said">What its line says of it.</param>
    [Theory]
    [InlineData(null, 10.0, 1.0, null, true, "local", null)]
    [InlineData(30.0, 10.0, 12.0, null, true, "ssh near", "placed on ssh near, where it ends first (about: ssh near 12m00s; local 40m00s, 30m00s of it waiting)")]
    [InlineData(30.0, 10.0, 12.0, 50.0, false, "local", "placed on local, where it ends first (about: local 40m00s, 30m00s of it waiting; ssh near 50m00s, from nothing)")]
    [InlineData(30.0, 10.0, null, null, true, "ssh near", "placed on ssh near, where it ends first (about: ssh near 10m00s, a guess; local 40m00s, 30m00s of it waiting)")]
    [InlineData(30.0, 10.0, null, null, false, "local", "placed on local, where it ends first (about: local 40m00s, 30m00s of it waiting; ssh near not known)")]
    [InlineData(30.0, null, null, null, true, "local", "placed on local, the first that takes it, for how long it takes there is not known (about: local not known; ssh near not known)")]
    public async Task ALegThatWouldWaitHere_GoesWhereItEndsFirst(double? waits, double? here, double? near, double? cold, bool built, string on, string? said)
    {
        using var scene = new Scene();
        scene.Waits(HostId.Local, waits);
        scene.Took(HostId.Local, here, cold: false);
        scene.Took(Near, near, cold: false);
        scene.Took(Near, cold, cold: true);
        scene.Built = host => host == HostId.Local || built;

        var placement = Assert.Single((await scene.PlaceAsync(new LegPlacing("test"))).Placements);

        Assert.Equal((on, said), (placement.Host?.Host.ToString(), placement.Chosen?.Describe()));
        Assert.Equal(waits is null ? [HostId.Local] : [HostId.Local, Near], scene.Inspector.Inspected);
    }

    /// <summary>
    /// A command's own legs are counted as they are placed, so two that this machine would run one after the other are dealt
    /// over two machines. Red where each is weighed as though it stood alone.
    /// </summary>
    [Fact]
    public async Task ACommandsOwnLegs_AreCountedAsTheyArePlaced()
    {
        using var scene = new Scene("a", "b", "c");

        foreach (var leg in new[] { "a", "b", "c" })
        {
            scene.Took(HostId.Local, 10, cold: false, leg);
            scene.Took(Near, 15, cold: false, leg);
        }

        var report = await scene.PlaceAsync(new LegPlacing("test"));

        // The third ends here after 20 minutes, and there after 30.
        Assert.Equal(["local", "ssh near", "local"], report.Placements.Select(placement => placement.Host!.Host.ToString()));
    }

    /// <summary>
    /// A machine measured only to be weighed ends nothing: one that refuses to be measured, one off, and one without the room
    /// for the build each leave the leg where it was, waiting here. Red where its refusal ends the run, or the leg is moved
    /// and then turned away.
    /// </summary>
    /// <param name="how">What is wrong with it.</param>
    [Theory]
    [InlineData("refuses")]
    [InlineData("off")]
    [InlineData("full")]
    public async Task AMachineThatCannotTakeALeg_LeavesItWhereItWas(string how)
    {
        using var scene = new Scene();
        scene.Waits(HostId.Local, 30);
        scene.Took(HostId.Local, 10, cold: false);
        scene.Took(Near, 1, cold: true);
        scene.Built = host => host == HostId.Local;
        scene.Room = host => host == Near && how == "full" ? 1 : 40;
        scene.Measured = host => host != Near ? null
            : how == "refuses" ? throw new HarnessException(HarnessExit.Refused, "it has a newer DssHarness")
            : how == "off" ? new HostReport { Host = Near, Reason = "it did not answer" }
            : null;

        var report = await scene.PlaceAsync(new LegPlacing("build"));

        Assert.Equal("local", Assert.Single(report.Placements).Host?.Host.ToString());
        Assert.True(report.Passed);
    }

    /// <summary>
    /// A command that uses what an earlier one left goes to the machine that holds it, and asks no other: a test of what is
    /// built to the newest build, whichever machine the tree was put on since, and a run on what is staged to that one. Red
    /// where it is placed on the first machine that takes it, whose build is older or is not there.
    /// </summary>
    /// <param name="uses">What it uses.</param>
    /// <param name="on">Where it goes.</param>
    /// <param name="because">Why, as its line says it.</param>
    [Theory]
    [InlineData(LegUses.Build, "ssh near", "placed on ssh near, which holds its newest build; local holds an older one")]
    [InlineData(LegUses.Tree, "ssh far", "placed on ssh far, which holds the copy last made of its tree")]
    [InlineData(LegUses.Refreshes, "ssh near", "placed on ssh near, which holds its last copy")]
    public async Task ACommandThatUsesWhatIsThere_GoesToTheMachineThatHoldsIt(LegUses uses, string on, string because)
    {
        using var scene = new Scene();
        scene.DeclareFar();
        scene.Left(HostId.Local, builds: true);
        scene.Left(Near, builds: true);
        scene.Left(Far, builds: false);

        var placement = Assert.Single((await scene.PlaceAsync(new LegPlacing("test", uses), LegWorkload.Copy)).Placements);

        Assert.Equal((on, because), (placement.Host?.Host.ToString(), placement.Chosen?.Describe()));
    }

    /// <summary>
    /// Where the machine that holds the build cannot take the leg, the leg is refused naming that machine, why, and what builds
    /// it elsewhere, though this machine holds an older build and could run it; a sync, which makes the copy again, goes to the
    /// next machine, and a clean passes over a host declared no more. Red where the leg tests the older build, and where such a
    /// host holds up every clean.
    /// </summary>
    [Fact]
    public async Task AMachineThatHoldsTheBuildAndCannotTakeTheLeg_IsNamed_AndNoOlderBuildIsTested()
    {
        using var scene = new Scene();
        scene.Left(HostId.Local, builds: true);
        scene.Left(Near, builds: true);
        scene.Measured = host => host == Near ? new HostReport { Host = Near, Reason = "it did not answer" } : null;

        var refused = Assert.Single((await scene.PlaceAsync(new LegPlacing("test", LegUses.Build), LegWorkload.Copy)).Placements);

        Assert.False(refused.Runnable);
        Assert.Equal(
            "it goes to ssh near, which holds its newest build; local holds an older one, and to no other, for nothing there is as new: "
                + "ssh near: it did not answer. 'dssharness build --legs a' builds it on one that takes the leg",
            refused.Reason);

        // A clean has no use for a build elsewhere: its way out is that host.
        var standing = Assert.Single((await scene.PlaceAsync(new LegPlacing("clean", LegUses.Cleans), LegWorkload.Copy)).Placements);
        Assert.False(standing.Runnable);
        Assert.EndsWith(" ssh near: it did not answer. Once ssh near takes the leg, 'dssharness clean --legs a' removes it there", standing.Reason, StringComparison.Ordinal);

        var synced = Assert.Single((await scene.PlaceAsync(new LegPlacing("sync", LegUses.Refreshes), LegWorkload.Copy)).Placements);
        Assert.Equal(("local", null), (synced.Host?.Host.ToString(), synced.Chosen));

        // One the configuration declares no more holds the newest all the same.
        scene.Left(HostId.Ssh("gone"), builds: true);
        var gone = Assert.Single((await scene.PlaceAsync(new LegPlacing("test", LegUses.Build), LegWorkload.Copy)).Placements);
        Assert.Contains("it goes to ssh gone", gone.Reason, StringComparison.Ordinal);
        Assert.Contains("the configuration declares no such host now for it", gone.Reason, StringComparison.Ordinal);

        // A clean passes it over for the newest it can reach, and where none is left goes where any leg goes.
        scene.Measured = null;
        var cleaned = Assert.Single((await scene.PlaceAsync(new LegPlacing("clean", LegUses.Cleans), LegWorkload.Copy)).Placements);
        Assert.Equal(
            ("ssh near", "placed on ssh near, which holds the newest build of it that can be reached; local and ssh gone hold one too"),
            (cleaned.Host?.Host.ToString(), cleaned.Chosen?.Describe()));
    }

    /// <summary>A leg that names its host goes there, whatever waits there and whatever holds a build of it. Red where it is weighed as one that names none.</summary>
    [Fact]
    public async Task ALegThatNamesItsHost_StaysThere()
    {
        using var scene = new Scene();
        scene.DeclareFar();
        scene.Config.Legs["a"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Ssh = "far" };
        scene.Waits(Far, 60);
        scene.Took(Far, 10, cold: false);
        scene.Took(Near, 1, cold: false);
        scene.Left(Near, builds: true);

        foreach (var uses in new[] { LegUses.Nothing, LegUses.Build })
        {
            var placement = Assert.Single((await scene.PlaceAsync(new LegPlacing("test", uses))).Placements);
            Assert.Equal(("ssh far", null), (placement.Host?.Host.ToString(), placement.Chosen));
        }
    }

    /// <summary>
    /// When each slot of a line comes free: a holder by what is left of its cost, nothing where it is past it, and each one
    /// waiting in the first that comes free. Counted, never by a clock: its work grows with the line.
    /// </summary>
    [Fact]
    public void ALinesSlots_ComeFreeAsItsUnitsEnd()
    {
        var line = new HeavyLine([new(true, 30, 10), new(true, 5, 9), new(false, 12, 0), new(false, 4, 0)]);

        Assert.Equal([16, 20], Of(line.Free(2)));
        Assert.Equal([4, 12, 20], Of(line.Free(3)));
        Assert.Equal(0, new HeavyLine([]).Free(2).Peek());

        LinearWork.HoldsAtAnyWidth(size => () => _ = new HeavyLine([.. Enumerable.Range(0, size).Select(_ => new HeavyStanding(false, 1, 0))]).Free(2), "the slots of a line");

        static List<double> Of(PriorityQueue<double, double> free) => [.. free.UnorderedItems.Select(slot => slot.Element).Order()];
    }

    /// <summary>
    /// A leg's time on a machine is the median of its newest runs of that kind there, cold and not kept apart, so many builds
    /// on a warm tree never push out what one from nothing took. Red where the two are one history.
    /// </summary>
    [Fact]
    public void ALegsTimes_KeepBuildsFromNothingApart()
    {
        using var scene = new Scene();
        scene.Took(Near, 60, cold: true);

        for (var run = 0; run < 2 * LegMachines.Kept; run++)
        {
            scene.Took(Near, run < LegMachines.Kept ? 100 : 5, cold: false);
        }

        Assert.Equal((5.0, 60.0), (scene.Machines.MinutesOf(Root, "test", "a", "ssh near", cold: false), scene.Machines.MinutesOf(Root, "test", "a", "ssh near", cold: true)));
        Assert.Null(scene.Machines.MinutesOf(Root, "check", "a", "ssh near", cold: false));
    }

    /// <summary>
    /// A record of which machine holds a build that does not read refuses, naming it and what to do, and is never written over:
    /// forgotten, an older build would be taken for the newest. Red where it begins again.
    /// </summary>
    [Fact]
    public void ARecordOfTheMachinesThatDoesNotRead_Refuses_AndStands()
    {
        using var scene = new Scene();
        scene.Left(Near, builds: true);
        var file = Assert.Single(Directory.GetFiles(scene.Records));
        File.WriteAllText(file, "{");

        Assert.Contains(file, Assert.Throws<HarnessException>(() => scene.Left(HostId.Local, builds: true)).Message, StringComparison.Ordinal);
        Assert.Contains("Remove that file", Assert.Throws<HarnessException>(() => scene.Machines.HomeOf(Root, scene.Variant("a"))).Message, StringComparison.Ordinal);
        Assert.Equal("{", File.ReadAllText(file));
    }

    /// <summary>Legs any of two Linux machines takes - this one, and an ssh host - each machine admitting one heavy leg at a time.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly Dictionary<HostId, HeavyLine> _lines = [];
        private int _ran;

        public Scene(params string[] legs)
        {
            Config = new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Defaults = new HarnessDefaults { Admission = new AdmissionSettings { HeavyLegs = 1 } },
                Hosts = new HostsConfig
                {
                    Ssh = { ["near"] = new SshHostConfig { RepositoryPath = "/home/near/repo" } },
                },
            };

            foreach (var leg in legs.DefaultIfEmpty("a"))
            {
                Config.Legs[leg] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", BuildSpaceGiB = 4 };
            }

            Records = Path.Combine(_temp.Path, "legs");
            Machines = new LegMachines(new HarnessFactory().FileSystem, new ConsoleHarnessOutput(Output, Output, verbose: false), () => Records);

            Inspector = new RecordingInspector(host => (Measured?.Invoke(host) ?? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }) with
            {
                MachineSettings = new MachineSettingsAnswer(null),
                HeavyLine = _lines.GetValueOrDefault(host) ?? new HeavyLine([]),
            })
            {
                BuildRooms = (host, path) => new(path, Built(host), Built(host) ? 4L << 30 : null, new RoomReading.Measured(new DiskSpace(Room(host) << 30, 48L << 30, "/"))),
            };
        }

        public HarnessConfig Config { get; }

        public LegMachines Machines { get; }

        public string Records { get; }

        public StringWriter Output { get; } = new();

        public RecordingInspector Inspector { get; }

        /// <summary>What measuring a host finds, where it is not a machine that takes the legs.</summary>
        public Func<HostId, HostReport?>? Measured { get; set; }

        /// <summary>Whether a build of each leg is on a host.</summary>
        public Func<HostId, bool> Built { get; set; } = _ => true;

        /// <summary>The free room of a host, in GiB.</summary>
        public Func<HostId, long> Room { get; set; } = _ => 40;

        /// <summary>Declares a third machine beside the two.</summary>
        public void DeclareFar() => Config.Hosts.Ssh["far"] = new SshHostConfig { RepositoryPath = "/home/far/repo" };

        public string Variant(string leg) => VariantKey.For(Config, Config.Legs[leg], "linux").DirectoryName;

        /// <summary>Has a leg hold the one slot of <paramref name="host"/> for <paramref name="minutes"/> more.</summary>
        public void Waits(HostId host, double? minutes)
        {
            if (minutes is { } left)
            {
                _lines[host] = new HeavyLine([new HeavyStanding(true, left, 0)]);
            }
        }

        public void Took(HostId host, double? minutes, bool cold, string leg = "a")
        {
            if (minutes is { } took)
            {
                Machines.Ran(Root, "test", leg, host.ToString(), cold, TimeSpan.FromMinutes(took), DateTimeOffset.UnixEpoch.AddMinutes(_ran));
                Machines.Ran(Root, "build", leg, host.ToString(), cold, TimeSpan.FromMinutes(took), DateTimeOffset.UnixEpoch.AddMinutes(_ran++));
            }
        }

        public void Left(HostId host, bool builds) => Machines.Left(Root, Variant("a"), host.ToString(), builds);

        public Task<LegsReport> PlaceAsync(LegPlacing placing, LegWorkload? workload = null)
            => new LegsService(
                HostDoubles.Loader(Config, Root),
                Inspector,
                new KnownTrees(),
                HostDoubles.Platform(),
                new ConsoleHarnessOutput(Output, Output, verbose: false),
                new PhysicalFileSystem(FilePermissionsFactory.Create()),
                machines: Machines).CheckAsync(Root, null, workload ?? LegWorkload.BuildAndTest, placing: placing, cancellationToken: TestContext.Current.CancellationToken);

        public void Dispose() => _temp.Dispose();
    }
}
