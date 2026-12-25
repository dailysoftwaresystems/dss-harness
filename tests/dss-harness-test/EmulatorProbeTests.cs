using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// An emulator counts only once its witness proves it runs programs for its processor. The launcher
/// here is this test assembly started as a child, standing in for qemu: it prints its argument, so
/// each test decides exactly what the witness prints.
/// </summary>
public sealed class EmulatorProbeTests
{
    /// <summary>
    /// What a stop of an emulator's witness could not reach or end is said under the tool, naming the witness's program,
    /// once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfTheWitnessCouldNotReachOrEnd_IsSaidNamingIt(bool stopped)
    {
        var harness = new HarnessFactory();
        var emulator = Emulator(prints: "aarch64", pattern: @"^\[aarch64\]$");
        UnreachingRunner? runner = null;

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => new EmulatorProbe(Platform("linux", "x86_64"), runner = UnreachingRunner.For(stop, _ => HostResults.Ok("[aarch64]\n")), FileSystem(), harness.Output)
                .CheckAsync(emulator, Found(emulator), token));

        Assert.Equal([UnreachedSaid.Warned(ToolPackage.Command, $"the witness '{Assert.Single(runner!.Requests).FileName}'")], said);
    }

    [Fact]
    public async Task CheckAsync_Passes_WhenTheWitnessPrintsWhatOnlyTheEmulatedProcessorWould()
    {
        var emulator = Emulator(prints: "aarch64", pattern: @"^\[aarch64\]$");
        var check = await Probe().CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
        Assert.Equal("[aarch64]", check.Witnessed);
    }

    /// <summary>A witness pattern ending in $ matches a line its witness ended with CRLF, as a Windows program ends one.</summary>
    [Fact]
    public async Task CheckAsync_MatchesAWitnessLineEndedWithCrlf()
    {
        var emulator = Emulator(prints: "aarch64", pattern: "^aarch64$");
        emulator.Env[TestHost.ChildModeVariable] = "echo-crlf";
        emulator.Witness.Command.Add("witnessed");

        var check = await Probe().CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
    }

    [Fact]
    public async Task CheckAsync_Refuses_AWitnessWhoseOutputDoesNotMatch()
    {
        // A launcher that quietly ran the program natively would print the host's own processor.
        var emulator = Emulator(prints: "x86_64", pattern: @"^\[aarch64\]$");
        var check = await Probe().CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.Contains("does not match", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_Refuses_AnEmulatorForAnotherKindOfHost_WithoutRunningAnything()
    {
        var runner = Substitute.For<IProcessRunner>();
        var probe = new EmulatorProbe(Platform("macos", "arm64"), runner, FileSystem());

        var emulator = Emulator(prints: "aarch64", pattern: "x");
        var check = await probe.CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.Contains("it runs on linux x86_64 hosts, and this one is macos arm64", check.Reason, StringComparison.Ordinal);
        _ = runner.DidNotReceiveWithAnyArgs().RunAsync(null!, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("definitely-not-a-real-tool-xyzzy")]
    [InlineData("/definitely/not/a/sysroot")]
    public async Task CheckAsync_NamesARequirementThatIsMissing(string requirement)
    {
        var emulator = Emulator(prints: "aarch64", pattern: "x", requires: [requirement]);
        var check = await Probe().CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.Equal($"{requirement} is missing", check.Reason);
    }

    [Fact]
    public async Task CheckAsync_ReportsAWitnessThatCannotStart_AsThisEmulatorBeingUnavailable()
    {
        // What a host without the emulation installed does with a program for another processor: the file
        // is there, and the system refuses to run it. That rules out the emulator, not the whole host.
        using var temp = new TempDirectory();
        var witness = temp.WriteFile(OperatingSystem.IsWindows() ? "foreign.exe" : "foreign", "not a program for this machine\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(witness, File.GetUnixFileMode(witness) | UnixFileMode.UserExecute);
        }

        var emulator = new EmulatorConfig
        {
            HostOs = "linux",
            HostProcessor = "x86_64",
            Processor = "arm64",
            Witness = new EmulatorWitness { Command = [witness], Pattern = "x" },
        };

        var check = await Probe().CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.StartsWith("its witness could not start: ", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_ReportsAWitnessThatFails()
    {
        var emulator = new EmulatorConfig
        {
            HostOs = "linux",
            HostProcessor = "x86_64",
            Processor = "arm64",
            Launcher = [TestHost.DotnetExecutable, "exec", TestHost.AssemblyPath],
            Env = { [TestHost.ChildModeVariable] = "exit" },
            Witness = new EmulatorWitness { Command = ["7"], Pattern = "x" },
        };

        var check = await Probe().CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.Contains("exited 7", check.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARequirementInstalledOffThePath_IsPresent_WhereTheSearchFoundIt()
    {
        // Homebrew's qemu over ssh on macOS: in a searched directory, and on no PATH a command there sees.
        using var temp = new TempDirectory();
        temp.WriteProgram("searched", "qemu-probe");
        var searched = temp.Combine("searched");

        var emulator = Emulator(prints: "aarch64", pattern: @"^\[aarch64\]$", requires: ["qemu-probe"]);
        var found = Resolver().Resolve(EmulatorProbe.ProgramsOf(emulator), [searched]);

        var check = await Probe().CheckAsync(emulator, found, TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
        Assert.Equal(ProgramFound.OffPath, found.Found["qemu-probe"].Found);
    }

    [Fact]
    public async Task TheWitness_IsStartedWithTheDirectoriesALegsRunIsGiven()
    {
        var runner = Substitute.For<IProcessRunner>();
        ProcessRequest? started = null;

        runner.RunAsync(Arg.Do<ProcessRequest>(request => started = request), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "[aarch64]", string.Empty, TimeSpan.Zero, TimedOut: false));

        var emulator = Emulator(prints: "aarch64", pattern: @"^\[aarch64\]$");
        var found = new ProgramSearch(Found(emulator).Found, ProgramDirectories.After([Path.Combine(TestHost.TemporaryRoot, "tools")]));

        var check = await new EmulatorProbe(Platform("linux", "x86_64"), runner, FileSystem())
            .CheckAsync(emulator, found, TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
        Assert.Equal(found.Directories, started?.ProgramDirectories);
    }

    /// <summary>
    /// A witness that takes four minutes - an emulator's first start, a sysroot read cold - is waited for and told, and
    /// read as any other: held to a minute of the code's own, it was said not to have finished.
    /// </summary>
    [Fact]
    public async Task AFourMinuteWitness_IsWaitedAndTold()
    {
        var clock = new TimerClock();
        var output = Substitute.For<DssHarness.Core.Output.IHarnessOutput>();
        var runner = Substitute.For<IProcessRunner>();
        var ends = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<ProcessRequest>();

        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(_ => ends.Task);

        var emulator = Emulator(prints: "aarch64", pattern: @"^\[aarch64\]$");
        var check = await FourMinutes.WaitedAndToldAsync(
            clock,
            new EmulatorProbe(Platform("linux", "x86_64"), runner, FileSystem(), output, clock).CheckAsync(emulator, Found(emulator), TestContext.Current.CancellationToken),
            () => ends.SetResult(new ProcessResult(0, "[aarch64]", string.Empty, TimeSpan.FromMinutes(4), TimedOut: false)),
            TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
        Assert.Null(Assert.Single(requests).Timeout);
        output.Received().Info(ToolPackage.Command, Arg.Is<string>(line => line.StartsWith("has waited 5m00s for the witness ", StringComparison.Ordinal)));
    }
    [Fact]
    public async Task ARequirementNobodyCouldLookFor_IsSaidToBeUnknown_NotMissing()
    {
        var emulator = Emulator(prints: "aarch64", pattern: "x", requires: ["qemu-x86_64"]);
        var found = new ProgramSearch(
            new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
            {
                ["qemu-x86_64"] = new("qemu-x86_64", ProgramFound.Unreadable, Reason: "the home directory is not known here"),
            },
            ProgramDirectories.None);

        var check = await Probe().CheckAsync(emulator, found, TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.Equal("whether 'qemu-x86_64' is there could not be established: the home directory is not known here", check.Reason);
    }

    /// <summary>
    /// The program a witness starts, named by name, is read from the search as a requirement is: one
    /// nobody could look for everywhere, or nobody asked about, is unknown, and one looked for everywhere
    /// and not found is missing (<see cref="ProgramLocation.Unstarted"/>). Neither is started: started anyway, one nobody could look for everywhere would be
    /// reported as not found.
    /// </summary>
    [Theory]
    [InlineData(ProgramFound.Unreadable, "whether 'qemu-aarch64' is there could not be established: the home directory is not known here")]
    [InlineData(ProgramFound.Nowhere, "qemu-aarch64 is missing")]
    public async Task AWitnessProgramTheSearchDidNotFind_IsNeverStarted(ProgramFound found, string reason)
    {
        var runner = Substitute.For<IProcessRunner>();
        var emulator = new EmulatorConfig
        {
            HostOs = "linux",
            HostProcessor = "x86_64",
            Processor = "arm64",
            Witness = new EmulatorWitness { Command = ["qemu-aarch64", "./witness"], Pattern = "x" },
        };
        var search = new ProgramSearch(
            new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
            {
                ["qemu-aarch64"] = new("qemu-aarch64", found, Reason: found == ProgramFound.Nowhere ? null : "the home directory is not known here"),
            },
            ProgramDirectories.None);

        var check = await new EmulatorProbe(Platform("linux", "x86_64"), runner, FileSystem())
            .CheckAsync(emulator, search, TestContext.Current.CancellationToken);

        Assert.False(check.Available);
        Assert.Equal(reason, check.Reason);
        await runner.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A requirement, and the program a witness starts, held to a declared tool's minimum version are there: the copy a leg
    /// through the emulator starts, which the witness is started with. Whether the minimum turns a leg away is the tool's
    /// scope, which only the leg can say (see <see cref="LegPlacementTests"/>), so no leg the tool is not declared for is
    /// turned away from an emulator over it.
    /// </summary>
    [Theory]
    [InlineData(ProgramFound.BelowFloor)]
    [InlineData(ProgramFound.FloorShadowed)]
    [InlineData(ProgramFound.FloorUnknown)]
    public async Task AProgramHeldToAMinimumVersion_LeavesTheEmulatorAbleToRun_AndIsWhatItsWitnessStarts(ProgramFound found)
    {
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "aarch64", string.Empty, TimeSpan.Zero, TimedOut: false));
        var emulator = new EmulatorConfig
        {
            HostOs = "linux",
            HostProcessor = "x86_64",
            Processor = "arm64",
            Requires = ["qemu-aarch64-static"],
            Witness = new EmulatorWitness { Command = ["qemu-aarch64", "./witness"], Pattern = "aarch64" },
        };
        var search = new ProgramSearch(
            new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
            {
                ["qemu-aarch64"] = new("qemu-aarch64", found, "/usr/bin/qemu-aarch64", "below its minimum"),
                ["qemu-aarch64-static"] = new("qemu-aarch64-static", found, "/usr/bin/qemu-aarch64-static", "below its minimum"),
            },
            ProgramDirectories.None);

        var check = await new EmulatorProbe(Platform("linux", "x86_64"), runner, FileSystem())
            .CheckAsync(emulator, search, TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
        await runner.Received(1).RunAsync(Arg.Is<ProcessRequest>(request => request.FileName == "qemu-aarch64"), Arg.Any<CancellationToken>());
        Assert.Equal(["qemu-aarch64", "qemu-aarch64-static"], EmulatorProbe.ProgramsRead(emulator));
        Assert.Empty(EmulatorProbe.ProgramsRead(new EmulatorConfig
        {
            HostOs = emulator.HostOs,
            HostProcessor = emulator.HostProcessor,
            Processor = emulator.Processor,
            Requires = emulator.Requires,
            Env = new() { ["PATH"] = "/opt/qemu/bin" },
            Witness = emulator.Witness,
        }));
    }

    /// <summary>
    /// An emulator whose environment sets PATH finds its programs on that PATH, which no search sees:
    /// a name the search missed is no missing one, and the witness is started to find out.
    /// </summary>
    [Fact]
    public async Task AnEmulatorWhoseEnvironmentSetsPath_IsNotTurnedAwayForWhatTheSearchMissed()
    {
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "aarch64", string.Empty, TimeSpan.Zero, TimedOut: false));

        var emulator = new EmulatorConfig
        {
            HostOs = "linux",
            HostProcessor = "x86_64",
            Processor = "arm64",
            Requires = ["qemu-aarch64"],
            Env = { ["PATH"] = "/opt/qemu-8/bin:/usr/bin:/bin" },
            Witness = new EmulatorWitness { Command = ["qemu-aarch64", "./witness"], Pattern = "aarch64" },
        };
        var search = new ProgramSearch(
            new Dictionary<string, ProgramLocation>(StringComparer.Ordinal) { ["qemu-aarch64"] = new("qemu-aarch64", ProgramFound.Nowhere) },
            ProgramDirectories.None);

        var check = await new EmulatorProbe(Platform("linux", "x86_64"), runner, FileSystem())
            .CheckAsync(emulator, search, TestContext.Current.CancellationToken);

        Assert.True(check.Available, check.Reason);
        await runner.Received(1).RunAsync(Arg.Is<ProcessRequest>(request => request.FileName == "qemu-aarch64"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARequirementTheSearchWasNotGiven_IsADefect_NotAMissingProgram()
    {
        var emulator = Emulator(prints: "aarch64", pattern: "x", requires: ["qemu-x86_64"]);
        var nothing = new ProgramSearch(new Dictionary<string, ProgramLocation>(StringComparer.Ordinal), ProgramDirectories.None);

        await Assert.ThrowsAsync<ArgumentException>(
            () => Probe().CheckAsync(emulator, nothing, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AnEmulatorsPrograms_AreItsNamedRequirementsAndWhatItsWitnessStarts_NeverAPath()
    {
        var emulator = new EmulatorConfig
        {
            HostOs = "linux",
            HostProcessor = "x86_64",
            Processor = "arm64",
            Launcher = ["qemu-aarch64", "-L", "/usr/aarch64-linux-gnu"],
            Requires = ["qemu-aarch64", "/usr/aarch64-linux-gnu", "binfmt-probe"],
            Witness = new EmulatorWitness { Command = ["./witness"], Pattern = "x" },
        };

        Assert.Equal(["qemu-aarch64", "qemu-aarch64", "binfmt-probe"], EmulatorProbe.ProgramsOf(emulator));
    }

    private static EmulatorConfig Emulator(string prints, string pattern, List<string>? requires = null) => new()
    {
        HostOs = "linux",
        HostProcessor = "x86_64",
        Processor = "arm64",
        Launcher = [TestHost.DotnetExecutable, "exec", TestHost.AssemblyPath],
        Env = { [TestHost.ChildModeVariable] = "echo-args" },
        Requires = requires ?? [],
        Witness = new EmulatorWitness { Command = [prints], Pattern = pattern },
    };

    /// <summary>What the search a leg on this machine uses finds of <paramref name="emulator"/>'s programs.</summary>
    private static ProgramSearch Found(EmulatorConfig emulator) => Resolver().Resolve(EmulatorProbe.ProgramsOf(emulator), []);

    /// <summary>The search a leg on this machine uses: its own PATH, then the directories given.</summary>
    private static LocalProgramResolver Resolver() => new(new HostPlatform(), FilePermissionsFactory.Create());

    private static EmulatorProbe Probe()
        => new(Platform("linux", "x86_64"), new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram), FileSystem());

    private static IHostPlatform Platform(string os, string processor)
    {
        var platform = Substitute.For<IHostPlatform>();
        platform.PlatformKey.Returns(os);
        platform.Processor.Returns(processor);
        return platform;
    }

    private static PhysicalFileSystem FileSystem() => new(FilePermissionsFactory.Create());
}
