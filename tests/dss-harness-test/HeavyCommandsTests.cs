using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>
/// Which programs are heavy is told by the two recognitions there are - the shard strategies' of a test runner, then the
/// build adapters' of a build - and by nothing else; a command is read as the agent policy reads it, so no shell or wrapper
/// hides one, and this tool is told apart however it is spelt.
/// </summary>
public sealed class HeavyCommandsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public HeavyCommandsTests()
    {
        // dotnet test runs on VSTest here, whatever a directory above the test's says.
        _temp.WriteFile("global.json", "{}");
        _temp.WriteFile(Path.Combine("platform", "global.json"), """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
    }

    /// <summary>
    /// A program is heavy where a shard strategy would split its tests - named for that strategy's runner - or else where a
    /// build adapter says it is a build of its kind - named for that adapter's type; one that only asks its version or its
    /// help is not. dotnet run and watch, and dart run, build first, so they are builds - but dotnet's with --no-build, an
    /// option of its own and not of the program it runs, where the program it runs is the project's own.
    /// </summary>
    [Theory]
    [InlineData(new[] { "dotnet", "build" }, "dotnet")]
    [InlineData(new[] { "C:/sdk/dotnet.exe", "publish", "-c", "Release" }, "dotnet")]
    [InlineData(new[] { "dotnet", "test" }, "dotnet test on VSTest")]
    [InlineData(new[] { "dotnet", "run" }, "dotnet")]
    [InlineData(new[] { "dotnet", "run", "--project", "app", "--no-build" }, null)]
    [InlineData(new[] { "dotnet", "run", "--", "--no-build" }, "dotnet")]
    [InlineData(new[] { "dotnet", "watch" }, "dotnet")]
    [InlineData(new[] { "dotnet", "--info" }, null)]
    [InlineData(new[] { "cmake", "--build", "build" }, "cmake")]
    [InlineData(new[] { "cmake", "-S", ".", "-B", "build" }, "cmake")]
    [InlineData(new[] { "cmake", "-E", "copy", "a", "b" }, null)]
    [InlineData(new[] { "cmake", "--version" }, null)]
    [InlineData(new[] { "cmake" }, null)]
    [InlineData(new[] { "ninja", "-C", "build" }, "cmake")]
    [InlineData(new[] { "ninja", "--version" }, null)]
    [InlineData(new[] { "MSBuild.exe", "app.sln" }, "cmake")]
    [InlineData(new[] { "make" }, "cmake")]
    [InlineData(new[] { "ctest", "--test-dir", "build" }, "ctest")]
    [InlineData(new[] { "dart", "compile", "exe", "bin/app.dart" }, "dart")]
    [InlineData(new[] { "dart", "pub", "get" }, "dart")]
    [InlineData(new[] { "dart", "run" }, "dart")]
    [InlineData(new[] { "git", "status" }, null)]
    [InlineData(new[] { "dssharness", "build" }, null)]
    public void AProgram_IsHeavy_ByTheStrategiesThenTheAdapters(string[] command, string? heavy)
        => Assert.Equal(heavy, HeavyCommands.Of(command, Place(_temp.Path)));

    /// <summary>The runner a strategy is told by is the one the tree's files say: dotnet test on the testing platform where its global.json says so.</summary>
    [Fact]
    public void DotnetTest_IsNamedForThePlatformItsTreeRunsTestsOn()
        => Assert.Equal("dotnet test on Microsoft.Testing.Platform", HeavyCommands.Of(["dotnet", "test"], Place(_temp.Combine("platform"))));

    /// <summary>
    /// A command is read as the policy reads it - through sh -c, pwsh -c, cmd /c, env and timeout - so the first heavy program
    /// it runs is found wherever it stands; this tool is told apart, never heavy, as spelt - by its command or its package's
    /// name, with a version after @, run by dotnet tool run, dotnet tool exec or dnx, or as dotnet runs a local tool; words a
    /// program is merely given are no program, and another tool a tool runner runs is judged as any program is.
    /// </summary>
    [Theory]
    [InlineData(new[] { "sh", "-c", "cd sub && dotnet build" }, "dotnet", null)]
    [InlineData(new[] { "pwsh", "-c", "dotnet test" }, "dotnet test on VSTest", null)]
    [InlineData(new[] { "cmd", "/c", "ninja -C build" }, "cmake", null)]
    [InlineData(new[] { "env", "X=1", "timeout", "60", "dotnet", "build" }, "dotnet", null)]
    [InlineData(new[] { "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "C:/tools/DssHarness.exe", "help" }, null, "C:/tools/DssHarness.exe")]
    [InlineData(new[] { "sh", "-c", "dssharness help && dotnet build" }, "dotnet", "dssharness")]
    [InlineData(new[] { "dotnet", "tool", "run", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dotnet", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dnx", "DssHarness@0.7.2", "help" }, null, "DssHarness@0.7.2")]
    [InlineData(new[] { "dotnet", "tool", "exec", "--version", "0.7.2", "-y", "DssHarness", "help" }, null, "DssHarness")]
    [InlineData(new[] { "sh", "-c", "dotnet tool run dssharness help && dotnet test" }, "dotnet test on VSTest", "dssharness")]
    [InlineData(new[] { "dotnet", "tool", "run", "dotnet-ef", "migrations", "add", "First" }, null, null)]
    [InlineData(new[] { "echo", "dotnet", "build" }, null, null)]
    [InlineData(new[] { "git", "status" }, null, null)]
    public void ACommand_IsReadAsThePolicyReadsIt(string[] argv, string? heavy, string? tool)
        => Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>Each build adapter says what is a build of its kind, by its program's name in any case, and none of another's.</summary>
    [Theory]
    [InlineData("cmake", "ninja", new[] { "-j", "8" }, true)]
    [InlineData("cmake", "samu", new[] { "-C", "build" }, true)]
    [InlineData("cmake", "nmake", new[] { "/?" }, false)]
    [InlineData("cmake", "dotnet", new[] { "build" }, false)]
    [InlineData("dotnet", "DOTNET", new[] { "pack" }, true)]
    [InlineData("dotnet", "dotnet", new[] { "watch" }, true)]
    [InlineData("dotnet", "dotnet", new[] { "run", "--no-build" }, false)]
    [InlineData("dotnet", "dotnet", new[] { "run", "--", "--no-build" }, true)]
    [InlineData("dart", "dart", new[] { "run", "bin/app.dart" }, true)]
    [InlineData("dotnet", "dotnet", new[] { "exec", "app.dll" }, false)]
    [InlineData("dart", "dart", new[] { "test" }, false)]
    [InlineData("dart", "dart", new[] { "pub", "upgrade" }, false)]
    public void EachAdapter_SaysWhatIsABuildOfItsKind(string type, string program, string[] arguments, bool builds)
        => Assert.Equal(builds, BuildAdapters.For(type).Builds(program, arguments));

    /// <summary>
    /// What a command runs says the one slot it holds - its heavy program, where it runs no command of this tool's own, which
    /// takes its own slots and is never run in one - and, where it runs both, why it is refused, naming both.
    /// </summary>
    [Theory]
    [InlineData("dotnet", null, "dotnet", null)]
    [InlineData(null, "dssharness", null, null)]
    [InlineData(null, null, null, null)]
    [InlineData(
        "dotnet",
        "dssharness",
        null,
        "runs 'dssharness', which takes its own slots and is never run in one, beside 'dotnet', which runs in one of this machine's process slots")]
    public void WhatACommandRuns_SaysTheSlotItHolds_OrWhyItIsRefused(string? heavy, string? tool, string? slotted, string? mixed)
    {
        var runs = new CommandsRun(heavy, tool);

        Assert.Equal((slotted, mixed), (runs.Slotted, runs.Mixed));
    }

    /// <summary>
    /// A step's or a line's slot is asked of its work by its phase's name, as a heavy program's unit - only where its command
    /// holds one: never for a light one, nor for one that runs this tool.
    /// </summary>
    [Fact]
    public async Task ASlot_IsAskedByItsPhasesName_OnlyWhereTheCommandHoldsOne()
    {
        var asked = new List<UnitAdmission>();
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit = (unit, _) =>
        {
            asked.Add(unit);
            return Task.FromResult<Admission?>(null);
        };

        Assert.Null(HeavyCommands.SlotOf(["git", "status"], Place(_temp.Path), "fetch", admit));
        Assert.Null(HeavyCommands.SlotOf(["dotnet", "tool", "run", "dssharness", "help"], Place(_temp.Path), "ask", admit));
        Assert.Null(HeavyCommands.SlotOf(["sh", "-c", "dssharness help && dotnet build"], Place(_temp.Path), "both", admit));
        Assert.Empty(asked);

        var take = HeavyCommands.SlotOf(["dotnet", "build"], Place(_temp.Path), "compile", admit);

        Assert.NotNull(take);
        Assert.Null(await take(TestContext.Current.CancellationToken));
        Assert.Equal([UnitAdmission.HeavyProgram("compile")], asked);
    }

    public void Dispose() => _temp.Dispose();

    private CommandPlace Place(string start) => new(start, _temp.Path, _harness.Platform.PlatformKey, _harness.FileSystem, _ => null);
}
