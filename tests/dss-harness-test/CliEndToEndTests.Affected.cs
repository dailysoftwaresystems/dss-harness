using System.Text.Json;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary><c>test --affected</c> by the built CLI, over a real build of a real test program.</summary>
public sealed partial class CliEndToEndTests
{
    /// <summary>
    /// A person's <c>test --affected</c> runs, of the four test classes the leg's own runner lists, the one what is not
    /// committed reaches; its document says how many were listed, which was chosen and by what change, and the run keeps the
    /// ask and the leg's choice where the document says. The list of the tests chosen is read back
    /// from the run, the test with the changed member that brought it. With the change committed, compared with HEAD nothing is left to
    /// test: the leg is skipped, unbuilt, and the command ends 0. Red where the option chooses nothing, or everything.
    /// </summary>
    [Fact]
    public async Task TestAffected_RunsWhatTheCheckoutsChangesReach_OfWhatTheLegsRunnerLists()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of a test program", "dotnet");
        await harness.InitializeHarnessAsync(temp.Path, token, AffectedProofTests.Config(harness));

        foreach (var (path, text) in AffectedProofTests.Files)
        {
            temp.WriteFile(path, text + "\n");
        }

        File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
        await harness.CommitAllAsync(temp.Path, "a shop", token);
        temp.WriteFile("src/Report.cs", AffectedProofTests.Files["src/Report.cs"].Replace("$\"total {Sum(cents)}\"", "\"total \" + Sum(cents)", StringComparison.Ordinal) + "\n");

        var tested = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

        Assert.True(tested.ExitCode == HarnessExit.Success, tested.StandardError + tested.StandardOutput);

        using var document = JsonDocument.Parse(tested.StandardOutput);
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        var chose = leg.GetProperty("affected");
        var unit = Assert.Single(chose.GetProperty("units").EnumerateArray());
        var run = document.RootElement.GetProperty("runDirectory").GetString()!;

        Assert.Equal(("passed", 1), (leg.GetProperty("verdict").GetString(), leg.GetProperty("testCount").GetInt32()));
        Assert.Equal((4, false), (chose.GetProperty("listed").GetInt32(), chose.GetProperty("whole").GetBoolean()));
        Assert.Equal("Shop.ReportTests", unit.GetProperty("name").GetString());
        Assert.Contains(unit.GetProperty("changes").EnumerateArray(), change => change.GetProperty("path").GetString() == "src/Report.cs");
        Assert.True(File.Exists(Path.Combine(run, "affected-ask.json")), run);
        Assert.True(File.Exists(Path.Combine(run, "debug", "affected.json")), run);

        var listed = await CliRunner.RunAsync(["read-run-state", Path.GetFileName(run), "--raw", "affected", "-C", temp.Path], token);

        Assert.True(listed.ExitCode == HarnessExit.Success, listed.StandardError + listed.StandardOutput);
        Assert.Contains("debug  its changes chose 1 of its 4 unit(s)", listed.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("debug  Shop.ReportTests.ALine_SaysTheTotal: Shop.Report.Line changed in 'src/Report.cs'; ", listed.StandardOutput, StringComparison.Ordinal);

        await harness.CommitAllAsync(temp.Path, "the line", token);

        var nothing = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

        Assert.True(nothing.ExitCode == HarnessExit.Success, nothing.StandardError + nothing.StandardOutput);

        using var after = JsonDocument.Parse(nothing.StandardOutput);

        Assert.Equal("skipped-not-selected", Assert.Single(after.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("verdict").GetString());
    }

    /// <summary>
    /// A real build by CMake and Ninja, its tests by ctest, of a C repository whose tests are programs of their own that a
    /// loop adds, one that begins in a library's <c>main</c> and one that begins in a header its source includes: a change of
    /// one function runs each entry whose program calls it, and no other - told by CMake's own answer of what each program is
    /// compiled from and links and by what ninja kept of each compile, and why a short line a step. A change of a document
    /// chooses none, and one of a script an entry's command names runs that. On a machine with no clang installed, or one too old, whose calls
    /// nothing says, every test runs and the reason is said.
    /// Skipped where this machine lacks one of the tools - and failed there instead, where it says it is meant to hold every
    /// build tool (<see cref="BuildTools"/>); and failed where its image is meant to hold a clang that is served and none is (<see cref="BuildTools.NeedClang(string)"/>).
    /// </summary>
    [Fact]
    public async Task TestAffected_OfCProgramsALoopAdds_RunsTheOneThatCallsWhatChanged()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", "ninja", "ctest", compiler);

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        // Which half of this row a runner of continuous integration held stands in its job's log, passed or failed.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is { Length: > 0 })
        {
            Console.WriteLine($"::notice title=Installed clang::{Environment.GetEnvironmentVariable("RUNS_ON")}: {(clang is null ? unserved : $"{clang.Library}, headers of {Path.GetFileName(clang.Resources)}")}");
        }

        BuildTools.NeedClang(unserved);

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig
        {
            Toolchains = { ["cc"] = new ToolchainConfig { Platforms = [platform.PlatformKey], Generator = "Ninja", Env = { ["CC"] = compiler } } },
            BuildConfigs = { ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug" } },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "calc",
                    Type = "cmake",
                    Path = ".",
                    Test = new TestConfig { All = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}", "--output-on-failure", "--no-tests=error"], SuccessPattern = "100% tests passed" } },
                },
            },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Toolchain = "cc" } },
        });

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\nadd_library(calc STATIC src/calc.c)\n"
            + "foreach(name clamp divide)\n  add_executable(test_${name} tests/test_${name}.c)\n  target_link_libraries(test_${name} PRIVATE calc)\n"
            + "  add_test(NAME ${name} COMMAND test_${name})\nendforeach()\n"
            + "add_library(testmain STATIC tests/support/main.c)\nadd_executable(suite tests/suite.c)\ntarget_link_libraries(suite PRIVATE calc testmain)\nadd_test(NAME suite COMMAND suite)\n"
            + "add_executable(entry tests/entry.c)\ntarget_link_libraries(entry PRIVATE calc)\nadd_test(NAME entry COMMAND entry)\n"
            + "add_test(NAME script COMMAND ${CMAKE_COMMAND} -P ${CMAKE_SOURCE_DIR}/tests/check.cmake)\n");
        temp.WriteFile("tests/support/main.c", "int run_suite(void);\nint main(void) { return run_suite(); }\n");
        temp.WriteFile("tests/suite.c", "#include \"../src/calc.h\"\nint run_suite(void) { return clamp(12) == 9 ? 0 : 1; }\n");
        temp.WriteFile("tests/entry.h", "#include \"../src/calc.h\"\nint main(void) { return clamp(3) == 3 ? 0 : 1; }\n");
        temp.WriteFile("tests/entry.c", "#include \"entry.h\"\n");
        temp.WriteFile("tests/check.cmake", "message(STATUS checked)\n");
        temp.WriteFile("src/calc.h", "int clamp(int value);\nint divide(int a, int b);\n");
        temp.WriteFile("src/calc.c", "#include \"calc.h\"\nint clamp(int value) { return value > 9 ? 9 : value; }\nint divide(int a, int b) { return a / b; }\n");
        temp.WriteFile("tests/test_clamp.c", "#include \"../src/calc.h\"\nint main(void) { return clamp(12) == 9 ? 0 : 1; }\n");
        temp.WriteFile("tests/test_divide.c", "#include \"../src/calc.h\"\nint main(void) { return divide(4, 2) == 2 ? 0 : 1; }\n");
        temp.WriteFile("README.md", "# Calc\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);

        try
        {
            temp.WriteFile("README.md", "# Calc\n\nIt clamps.\n");

            var document = await TestedAsync();

            Assert.Equal("skipped-not-selected", document.Leg.GetProperty("verdict").GetString());
            Assert.Empty(document.Leg.GetProperty("affected").GetProperty("units").EnumerateArray());

            temp.WriteFile("src/calc.c", "#include \"calc.h\"\nint clamp(int value) { return value >= 9 ? 9 : value; }\nint divide(int a, int b) { return a / b; }\n");

            var tested = await TestedAsync();
            var chose = tested.Leg.GetProperty("affected");

            Assert.Equal("passed", tested.Leg.GetProperty("verdict").GetString());

            // With no clang installed, or one too old to tell all it is asked, nothing says what calls what: every test runs, and why is said.
            if (clang is null)
            {
                Assert.True(chose.GetProperty("whole").GetBoolean());
                Assert.EndsWith(unserved!, chose.GetProperty("wholeBecause").GetString(), StringComparison.Ordinal);
                return;
            }

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.Equal((5, false), (chose.GetProperty("listed").GetInt32(), chose.GetProperty("whole").GetBoolean()));
            Assert.Equal(["clamp", "suite", "entry"], Names(chose));

            var listed = await CliRunner.RunAsync(["read-run-state", Path.GetFileName(tested.Run), "--raw", "affected", "-C", temp.Path], token);
            var program = OperatingSystem.IsWindows() ? "test_clamp.exe" : "test_clamp";

            Assert.True(listed.ExitCode == HarnessExit.Success, listed.StandardError + listed.StandardOutput);
            Assert.Contains(
                $"native  clamp: clamp changed in 'src/calc.c'; main calls clamp; tests/test_clamp.c is a source of 'test_clamp'; 'test_clamp' makes {program}; ctest's 'clamp' runs {program}",
                listed.StandardOutput,
                StringComparison.Ordinal);

            await harness.CommitAllAsync(temp.Path, "clamps nine", token);
            temp.WriteFile("tests/check.cmake", "message(STATUS \"checked again\")\n");

            Assert.Equal(["script"], Names((await TestedAsync()).Leg.GetProperty("affected")));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        static IEnumerable<string?> Names(JsonElement chose) => chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString());

        async Task<(JsonElement Leg, string Run)> TestedAsync()
        {
            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            return (Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).Clone(), said.RootElement.GetProperty("runDirectory").GetString()!);
        }
    }
}
