using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;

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
    /// build adapter says it is a build of its kind - named for that adapter's type; one only asked its version or its help -
    /// every option it is given such a question, whatever words name what it is asked of - is not, whichever program it is.
    /// dotnet run and watch, and dart run, build first, so they are builds - but dotnet's with --no-build, an option of its
    /// own and not of the program it runs, where the program it runs is the project's own.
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
    [InlineData(new[] { "dotnet", "build", "--help" }, null)]
    [InlineData(new[] { "dotnet", "publish", "MyApp.csproj", "-h" }, null)]
    [InlineData(new[] { "dotnet", "test", "-?" }, null)]
    [InlineData(new[] { "dotnet", "build", "-c", "Release", "--help" }, "dotnet")]
    [InlineData(new[] { "dart", "compile", "exe", "--help" }, null)]
    [InlineData(new[] { "ctest", "--version" }, null)]
    [InlineData(new[] { "nmake", "/?" }, null)]
    [InlineData(new[] { "cmake", "--help-command", "add_library" }, null)]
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
    [InlineData(new[] { "cmake", "-E", "env", "CTEST_OUTPUT_ON_FAILURE=1", "ctest", "--test-dir", "build" }, "ctest", null)]
    [InlineData(new[] { "cmake", "-E", "env", "--unset=CC", "--", "ctest" }, "ctest", null)]
    [InlineData(new[] { "cmake", "-E", "time", "ninja" }, "cmake", null)]
    [InlineData(new[] { "cmake", "-E", "chdir", "build", "ninja" }, "cmake", null)]
    [InlineData(new[] { "stdbuf", "-o0", "cmake", "-E", "time", "ctest" }, "ctest", null)]
    [InlineData(new[] { "cmake", "-E", "env", "X=1", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "cmake", "-E", "copy", "a", "b" }, null, null)]
    public void ACommand_IsReadAsThePolicyReadsIt(string[] argv, string? heavy, string? tool)
        => Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// What the reading cannot tell is heavy by its program's name, a wait at most: a word the shell fills in among the words
    /// of a program the recognitions read - dotnet's, npm's, so any of its commands - and a command it cannot read at all,
    /// a program named by such a word among them. A program none of them reads is not made heavy by such a word, nor is
    /// this tool, which is never run in a slot.
    /// </summary>
    [Theory]
    [InlineData(new[] { "sh", "-c", "dotnet $VERB" }, "dotnet", null)]
    [InlineData(new[] { "sh", "-c", "dotnet \"$(cat verb)\" app.csproj" }, "dotnet", null)]
    [InlineData(new[] { "pwsh", "-c", "dotnet $env:VERB" }, "dotnet", null)]
    [InlineData(new[] { "sh", "-c", "npm run $SCRIPT" }, "npm", null)]
    [InlineData(new[] { "sh", "-c", "echo $VERB | xargs dotnet" }, "dotnet", null)]
    [InlineData(new[] { "sh", "-c", "${CMAKE:-cmake} --build build" }, "sh", null)]
    [InlineData(new[] { "sh", "-c", "dotnet 'build" }, "sh", null)]
    [InlineData(new[] { "sh", "-c", "echo $HOME && git log -n $N" }, null, null)]
    [InlineData(new[] { "sh", "-c", "dotnet '$VERB'" }, null, null)]
    [InlineData(new[] { "sh", "-c", "dssharness help $TOPIC" }, null, "dssharness")]
    public void WhatTheReadingCannotTell_IsHeavyByItsName(string[] argv, string? heavy, string? tool)
        => Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// A strategy that cannot read what tells how dotnet starts its tests - the global.json above where it starts, which
    /// cannot be read - makes it heavy by its own name: a wait at most, never a test run in no slot.
    /// </summary>
    [Fact]
    public void AStrategyThatCannotReadItsTree_MakesTheProgramHeavyByItsName()
    {
        var unreadable = new Unreadable(_harness.FileSystem, "global.json");
        var place = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, unreadable, _ => null);

        Assert.Equal("dotnet", HeavyCommands.Of(["dotnet", "test"], place));
        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["sh", "-c", "dotnet test"], place));
    }

    /// <summary>
    /// The reading is one walk over a command's words, however many wrappers stand in it: each wrapper's own words read where
    /// it stands, and the program they run in the end asked of the recognitions once - the steps it takes linear in the words.
    /// </summary>
    [Fact]
    public void TheReading_IsLinearInTheWords_HoweverManyWrappersStandInIt()
    {
        var place = Place(_temp.Path);

        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Repeat("setsid", count), "dotnet", "build"], place)), 50);
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("ctest", null), HeavyCommands.Read([.. Enumerable.Range(0, count).SelectMany(_ => new[] { "stdbuf", "-o0" }), "ctest"], place)), 50);
    }

    /// <summary>Each build adapter says what is a build of its kind, by its program's name in any case, and none of another's.</summary>
    [Theory]
    [InlineData("cmake", "ninja", new[] { "-j", "8" }, true)]
    [InlineData("cmake", "samu", new[] { "-C", "build" }, true)]
    [InlineData("cmake", "nmake", new[] { "/nologo" }, true)]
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
    /// Each recognition says, by a program's name in any case, whether it reads that program's words: a build adapter its own
    /// program and the build tools its builds run; a strategy its runner's program and what starts it - never a runner whose
    /// tests are a program of their own, known whatever it is called.
    /// </summary>
    [Fact]
    public void EachRecognition_SaysWhichProgramsItReadsTheWordsOf()
    {
        string[] programs = ["CMake", "ninja", "MSBuild", "dart", "DOTNET", "npm", "git"];

        Assert.Equal(
            ["cmake: CMake ninja MSBuild", "dart: dart", "dotnet: DOTNET"],
            BuildAdapters.All.Select(adapter => $"{adapter.Type}: {string.Join(' ', programs.Where(adapter.Reads))}").Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "Cypress", "PHPUnit", "Pest", "Playwright", "ctest", "dart test", "dotnet test on Microsoft.Testing.Platform", "dotnet test on VSTest",
                "flutter test", "jasmine", "jest", "mocha", "node --test", "pytest", "unittest", "vitest",
            ],
            TestShardStrategies.All
                .Where(strategy => new[] { "ctest", "dotnet", "dart", "flutter", "npm", "npx", "node", "php", "composer", "python3" }.Any(strategy.Reads))
                .Select(strategy => strategy.Runner)
                .Order(StringComparer.Ordinal));
        Assert.DoesNotContain(TestShardStrategies.All, strategy => strategy.Reads("tests") || strategy.Reads("git"));
    }

    /// <summary>
    /// A program whose run lowers its machine's load takes a slot only where one is free at once, never waited for and never
    /// refused: one free is held; a refusal, given back, and a machine whose records cannot be read each run it without one,
    /// saying why; and once its run is stopping nothing is asked at all - what it would ask may have gone with the run.
    /// </summary>
    [Fact]
    public async Task AProgramThatLowersTheLoad_TakesAFreeSlotOrNone_AndAsksNothingOnceItsRunStops()
    {
        var (asked, given) = (0, 0);
        var said = new List<string>();
        using var free = Admission.Lent(new AdmissionFact(true, 0), () => given++);
        using var stopped = new CancellationTokenSource();

        await stopped.CancelAsync();

        Assert.Same(free, await HeavyCommands.FreeSlotAsync(_ => { asked++; return Task.FromResult<Admission?>(free); }, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await HeavyCommands.FreeSlotAsync(_ => { asked++; return Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), "every one is held.")); }, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await HeavyCommands.FreeSlotAsync(_ => { asked++; throw new HarnessException(HarnessExit.CommandFailed, "the machine's records could not be read."); }, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await HeavyCommands.FreeSlotAsync(_ => { asked++; return Task.FromResult<Admission?>(free); }, said.Add, stopped.Token));

        Assert.Equal((3, 0), (asked, given));
        Assert.Equal(["every one is held", "the machine's records could not be read", "its run is stopping, and nothing is asked once it is"], said);
    }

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

    /// <summary>The real file system, but that every file named <paramref name="name"/> cannot be read.</summary>
    private sealed class Unreadable(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => Path.GetFileName(path) == name ? throw new IOException($"'{path}' cannot be read by the test") : base.OpenRead(path);
    }
}
