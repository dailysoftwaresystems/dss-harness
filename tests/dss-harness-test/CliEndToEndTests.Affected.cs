using System.Text.Json;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Configuration;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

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

        await CalculatorAsync(harness, temp.Path, compiler, token);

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
        temp.WriteFile("src/calc.h", "#define TOP 9\nint clamp(int value);\nint divide(int a, int b);\n");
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

            // A macro its header holds is met by what uses it, and not by all that include the header.
            temp.WriteFile("src/calc.c", "#include \"calc.h\"\nint clamp(int value) { return value >= TOP ? TOP : value; }\nint divide(int a, int b) { return a / b; }\n");
            await harness.CommitAllAsync(temp.Path, "names the top", token);
            temp.WriteFile("src/calc.h", "#define TOP (8 + 1)\nint clamp(int value);\nint divide(int a, int b);\n");

            Assert.Equal(["clamp", "suite", "entry"], Names((await TestedAsync()).Leg.GetProperty("affected")));

            await harness.CommitAllAsync(temp.Path, "adds the top up", token);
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

    /// <summary>What generates makefiles for this system's own make, and that make.</summary>
    private static string MakeGenerator => OperatingSystem.IsWindows() ? "MinGW Makefiles" : "Unix Makefiles";

    private static string MakeProgram => OperatingSystem.IsWindows() ? "mingw32-make" : "make";

    /// <summary>A repository of one CMake project in C, made by what <paramref name="generator"/> writes with <paramref name="compiler"/>, its tests ctest's.</summary>
    private static Task CalculatorAsync(HarnessFactory harness, string path, string compiler, CancellationToken token, string generator = "Ninja")
    {
        var platform = harness.Platform;

        return harness.InitializeHarnessAsync(path, token, new HarnessConfig
        {
            DeveloperEnvironments = { ["vs"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio } },
            Toolchains = { ["cc"] = new ToolchainConfig { Platforms = [platform.PlatformKey], Generator = generator, Env = { ["CC"] = compiler }, DeveloperEnvironment = compiler == "cl" ? "vs" : null } },
            BuildConfigs = { ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug" } },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "calc",
                    Type = "cmake",
                    Path = ".",

                    // What Ninja's own files say a build makes.
                    BuildOutputs = generator == "Ninja" ? [] : ["libcalc.a"],
                    Test = new TestConfig { All = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}", "--output-on-failure", "--no-tests=error"], SuccessPattern = "100% tests passed" } },
                },
            },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Toolchain = "cc" } },
        });
    }

    /// <summary>
    /// A change of how a build is made alone, in a real build by CMake and by Ninja or make, chooses what the build itself says of it before and after: nothing where it makes nothing otherwise; a test it
    /// registers, or registers otherwise, itself or by its framework's code; the program whose compile, or whose own library's object's, it changes, and no other that links the library; what includes a header it
    /// configures or a command of its makes; and every
    /// test, saying why, where the tree does not configure as it was before.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TestAffected_OfHowABuildIsMade_RunsWhatTheBuildSaysItChanges(bool isMakes)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", isMakes ? MakeProgram : "ninja", "ctest", compiler);
        await CalculatorAsync(harness, temp.Path, compiler, token, isMakes ? MakeGenerator : "Ninja");

        const string Made = "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\nconfigure_file(src/config.h.in config.h)\n"
            + "add_library(calc STATIC src/clamp.c src/divide.c)\n"
            + "foreach(name clamp divide config)\n  add_executable(test_${name} tests/test_${name}.c)\n  target_link_libraries(test_${name} PRIVATE calc)\n"
            + "  target_include_directories(test_${name} PRIVATE ${CMAKE_BINARY_DIR})\n  add_test(NAME ${name} COMMAND test_${name})\nendforeach()\n"
            + "add_test(NAME script COMMAND ${CMAKE_COMMAND} -E echo said)\n"
            + "add_custom_command(OUTPUT made.h COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/src/one.h made.h)\n"
            + "add_executable(test_made tests/test_made.c ${CMAKE_BINARY_DIR}/made.h)\ntarget_include_directories(test_made PRIVATE ${CMAKE_BINARY_DIR})\nadd_test(NAME made COMMAND test_made)\n"
            + "add_test(NAME sets_up COMMAND ${CMAKE_COMMAND} -E echo up)\nadd_test(NAME needs_it COMMAND ${CMAKE_COMMAND} -E echo it)\n"
            + "set_tests_properties(sets_up PROPERTIES FIXTURES_SETUP data)\nset_tests_properties(needs_it PROPERTIES FIXTURES_REQUIRED data)\n"
            + "include(GoogleTest)\nadd_executable(listed tests/listed.c)\ngtest_discover_tests(listed)\n";

        temp.WriteFile("CMakeLists.txt", Made);
        temp.WriteFile("src/config.h.in", "#define TOP 9\n");
        temp.WriteFile("src/clamp.c", "int clamp(int value) { return value > 9 ? 9 : value; }\n");
        temp.WriteFile("src/divide.c", "int divide(int a, int b) { return a / b; }\n");
        temp.WriteFile("src/scale.c", "int scale(int value) { return value * 2; }\n");
        temp.WriteFile("tests/test_clamp.c", "int clamp(int value);\nint main(void) { return clamp(12) == 9 ? 0 : 1; }\n");
        temp.WriteFile("tests/test_divide.c", "int divide(int a, int b);\nint main(void) { return divide(4, 2) == 2 ? 0 : 1; }\n");
        temp.WriteFile("tests/test_config.c", "#include \"config.h\"\nint main(void) { return TOP > 8 ? 0 : 1; }\n");
        temp.WriteFile("src/one.h", "#define MADE 1\n");
        temp.WriteFile("src/two.h", "#define MADE 2\n");
        temp.WriteFile("tests/test_made.c", "#include \"made.h\"\nint main(void) { return MADE > 0 ? 0 : 1; }\n");

        // What GoogleTest's own CMake code asks a program for once it is built, and registers its tests by.
        temp.WriteFile("tests/listed.c", "#include <stdio.h>\n#include <string.h>\nint main(int count, char **words) {\n  if (count > 1 && strcmp(words[1], \"--gtest_list_tests\") == 0) printf(\"Shop.\\n  Adds\\n  Takes\\n\");\n  return 0;\n}\n");
        temp.WriteFile("tests/test_scale.c", "int scale(int value);\nint main(void) { return scale(2) == 4 ? 0 : 1; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);

        try
        {
            const string Scaled = "add_executable(test_scale tests/test_scale.c)\ntarget_link_libraries(test_scale PRIVATE calc)\nadd_test(NAME scale COMMAND test_scale)\n";

            var made = Made;

            await ChoosesAsync("CMakeLists.txt", made += "# It is a calculator.\n");
            await ChoosesAsync("CMakeLists.txt", made = made.Replace("src/divide.c)", "src/divide.c src/scale.c)", StringComparison.Ordinal) + Scaled, "scale");
            await ChoosesAsync("CMakeLists.txt", made += "target_compile_definitions(test_clamp PRIVATE ASKED=1)\n", "clamp");
            await ChoosesAsync("CMakeLists.txt", made += "set_source_files_properties(src/divide.c PROPERTIES COMPILE_DEFINITIONS ASKED=1)\n", "divide");
            await ChoosesAsync("CMakeLists.txt", made += "set_tests_properties(script PROPERTIES TIMEOUT 30)\n", "script");
            await ChoosesAsync("CMakeLists.txt", made = made.Replace("src/one.h", "src/two.h", StringComparison.Ordinal), "made");
            await ChoosesAsync("CMakeLists.txt", made = made.Replace("gtest_discover_tests(listed)", "gtest_discover_tests(listed PROPERTIES TIMEOUT 30)", StringComparison.Ordinal), "Shop.Adds", "Shop.Takes");
            await ChoosesAsync("src/config.h.in", "#define TOP 10\n", "config");
            await ChoosesAsync("CMakeLists.txt", made = made.Replace("-E echo up", "-E echo set up", StringComparison.Ordinal), "sets_up", "needs_it");

            // As a leg on another host is asked: by what the command there is given, with nothing of the tree before the change there but that.
            temp.WriteFile("CMakeLists.txt", made + "set_tests_properties(script PROPERTIES TIMEOUT 40)\n");

            var ask = (await new CheckoutAffected(harness.ContextLoader, harness.CodebaseGraph, harness.GitClient, harness.FileSystem, harness.FilePermissions, harness.Platform, harness.Output)
                .AskAsync(temp.Path, new AffectedSince("HEAD"), programs: true, token)).Ask;
            await harness.CommitAllAsync(temp.Path, "as a host holds it", token);

            var there = await ChoiceAsync(AffectedAsk.Option, Convert.ToBase64String(ask.Carried()));

            Assert.True(!there.GetProperty("whole").GetBoolean(), there.GetRawText());
            Assert.Equal("script", Assert.Single(there.GetProperty("units").EnumerateArray()).GetProperty("name").GetString());

            temp.WriteFile("CMakeLists.txt", made + "message(FATAL_ERROR \"unmade\")\n");
            await harness.CommitAllAsync(temp.Path, "unmade", token);
            temp.WriteFile("CMakeLists.txt", made);

            var whole = await ChoiceAsync();

            Assert.True(whole.GetProperty("whole").GetBoolean(), whole.GetRawText());
            Assert.Contains("the tree as it was before the change does not configure", whole.GetProperty("wholeBecause").GetString(), StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        async Task ChoosesAsync(string file, string text, params string[] tests)
        {
            temp.WriteFile(file, text);

            var chose = await ChoiceAsync();

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(tests.SequenceEqual(chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString())), $"{string.Join(", ", tests)}: {chose.GetRawText()}");

            await harness.CommitAllAsync(temp.Path, $"changes {file}", token);
        }

        async Task<JsonElement> ChoiceAsync(string option = "--affected", string value = "HEAD")
        {
            var ran = await CliRunner.RunAsync(["test", option, value, "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            return Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected").Clone();
        }
    }

    /// <summary>
    /// A library's new source, in a real build, counts for a program that links the library whole and for none that refers to nothing of it, though what the compiler links by itself is on its command: by
    /// the compiler of the system, and by Microsoft's where the machine has it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TestAffected_OfASourceALibraryGains_RunsWhatLinksItWhole(bool isMicrosofts)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = isMicrosofts ? "cl" : OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", isMicrosofts ? ["cmake", "ninja", "ctest"] : ["cmake", "ninja", "ctest", compiler]);

        if (isMicrosofts && await new DeveloperEnvironmentProbe(harness.Platform, harness.ProcessRunner, harness.FileSystem)
            .CheckAsync(new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio }, token) is { CanSetUp: false } lacked)
        {
            BuildTools.Lacks($"This machine has no Visual Studio with the C++ build tools: {lacked.Reason}", couldHold: OperatingSystem.IsWindows());
        }

        await CalculatorAsync(harness, temp.Path, compiler, token);

        const string Made = "cmake_minimum_required(VERSION 3.24)\nproject(calc C)\nenable_testing()\nadd_library(calc STATIC src/clamp.c)\n"
            + "add_executable(some tests/some.c)\ntarget_link_libraries(some PRIVATE calc)\nadd_test(NAME some COMMAND some)\n"
            + "add_executable(every tests/some.c)\ntarget_link_libraries(every PRIVATE $<LINK_LIBRARY:WHOLE_ARCHIVE,calc>)\nadd_test(NAME every COMMAND every)\n";

        temp.WriteFile("CMakeLists.txt", Made);
        temp.WriteFile("src/clamp.c", "int clamp(int value) { return value > 9 ? 9 : value; }\n");
        temp.WriteFile("src/scale.c", "int scale(int value) { return value * 2; }\n");
        temp.WriteFile("tests/some.c", "int clamp(int value);\nint main(void) { return clamp(12) == 9 ? 0 : 1; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);
        temp.WriteFile("CMakeLists.txt", Made.Replace("src/clamp.c)", "src/clamp.c src/scale.c)", StringComparison.Ordinal));

        try
        {
            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()).SequenceEqual(["every"]), chose.GetRawText());
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its build did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// What a build is made by besides CMake's own files counts as they do, and what no build tells is said: a template of any name, filled in to the tree itself; a list a project reads by itself, though a compile reads it too, held to what
    /// it was at the commit asked about and never to what an earlier ask found; a <c>main</c> that stands in a library; and by name a program no test starts, and a script a test's own script includes.
    /// </summary>
    [Fact]
    public async Task TestAffected_OfWhatABuildIsMadeBy_ChoosesWhatItChanges_AndSaysWhatNoBuildTells()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", "ninja", "ctest", compiler);
        await CalculatorAsync(harness, temp.Path, compiler, token);

        const string Made = "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\nconfigure_file(src/version.h.tmpl ${CMAKE_SOURCE_DIR}/include/version.h)\n"
            + "file(STRINGS sources.h listed)\nstring(REPLACE \"//\" \"\" sources \"${listed}\")\nadd_library(calc STATIC ${sources})\n"
            + "add_executable(version tests/version.c)\ntarget_include_directories(version PRIVATE include)\nadd_test(NAME version COMMAND version)\n"
            + "add_library(testmain STATIC tests/main.c)\nadd_executable(cart tests/cart.c)\ntarget_link_libraries(cart PRIVATE testmain calc)\nadd_test(NAME cart COMMAND cart)\n"
            + "add_executable(app src/app.c)\nadd_test(NAME script COMMAND ${CMAKE_COMMAND} -P ${CMAKE_SOURCE_DIR}/tests/pack.cmake)\n";

        temp.WriteFile("CMakeLists.txt", Made);
        temp.WriteFile("sources.h", "//src/clamp.c\n");
        temp.WriteFile("src/version.h.tmpl", "#define VERSION 1\n");
        temp.WriteFile("src/clamp.c", "int clamp(int value) { return value > 9 ? 9 : value; }\n");
        temp.WriteFile("src/scale.c", "int scale(int value) { return value * 2; }\n");
        temp.WriteFile("src/app.c", "int main(void) { return 0; }\n");
        temp.WriteFile("tests/version.c", "#include \"version.h\"\n#include \"../sources.h\"\nint main(void) { return VERSION > 0 ? 0 : 1; }\n");
        temp.WriteFile("tests/main.c", "int run_tests(void);\nint main(void) { return run_tests(); }\n");
        temp.WriteFile("tests/cart.c", "int clamp(int value);\nint run_tests(void) { return clamp(12) == 9 ? 0 : 1; }\n");
        temp.WriteFile("tests/pack.cmake", "include(${CMAKE_CURRENT_LIST_DIR}/helpers.cmake)\n");
        temp.WriteFile("tests/helpers.cmake", "message(STATUS packed)\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\ninclude/version.h\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);

        try
        {
            await ChoosesAsync("src/version.h.tmpl", "#define VERSION 2\n", said: null, "version");
            await ChoosesAsync("tests/helpers.cmake", "message(STATUS \"packed again\")\n", "what reads 'tests/helpers.cmake' is not told");
            await ChoosesAsync("CMakeLists.txt", Made + "target_compile_definitions(testmain PRIVATE SLOW=1)\n", said: null, "cart");
            await ChoosesAsync("CMakeLists.txt", Made + "target_compile_definitions(testmain PRIVATE SLOW=1)\ntarget_compile_definitions(app PRIVATE SLOW=1)\n", $"which test runs or reads 'app{(OperatingSystem.IsWindows() ? ".exe" : string.Empty)}'");

            // The list as the last ask's side before held it, and not as the commit does.
            temp.WriteFile("sources.h", "//src/clamp.c\n//src/scale.c\n");
            await harness.CommitAllAsync(temp.Path, "scales", token);
            temp.WriteFile("sources.h", "//src/clamp.c\n");
            await ChoosesAsync("CMakeLists.txt", Made + "target_compile_definitions(testmain PRIVATE SLOW=1)\ntarget_compile_definitions(app PRIVATE SLOW=1)\n# Again.\n", said: null, "cart");
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        async Task ChoosesAsync(string file, string text, string? said, params string[] tests)
        {
            temp.WriteFile(file, text);

            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var document = JsonDocument.Parse(ran.StandardOutput);

            var chose = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(tests.SequenceEqual(chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString())), $"{file}: {string.Join(", ", tests)}: {chose.GetRawText()}");
            Assert.True(said is null || chose.GetProperty("doubts").EnumerateArray().Any(doubt => doubt.GetProperty("why").GetString()!.Contains(said, StringComparison.Ordinal)), $"{said}: {chose.GetRawText()}");

            await harness.CommitAllAsync(temp.Path, $"changes {file}", token);
        }
    }

    /// <summary>
    /// A changed schema, in a real build by Ninja or by make, runs the tests of what the build's own step makes of it, told by the build after the change alone, and no other that links the same library: one the step names, one it
    /// says it read only as it ran, and data a test's command names; both of two changed files count, so neither is said to reach no test. One whose step names no file it makes is said by name.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TestAffected_OfWhatAStepOfTheBuildTakesIn_RunsTheTestsOfWhatItMakes(bool isMakes)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", isMakes ? MakeProgram : "ninja", "ctest", compiler);
        await CalculatorAsync(harness, temp.Path, compiler, token, isMakes ? MakeGenerator : "Ninja");

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\n"
            + "add_custom_command(OUTPUT table.h COMMAND ${CMAKE_COMMAND} -DFROM=${CMAKE_SOURCE_DIR}/schema -P ${CMAKE_SOURCE_DIR}/tools/generate.cmake DEPENDS schema/table.schema DEPFILE table.d)\n"
            + "add_custom_command(OUTPUT cases.txt COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/schema/cases.schema cases.txt DEPENDS schema/cases.schema)\nadd_custom_target(cases ALL DEPENDS cases.txt)\n"
            + "add_custom_target(hides ALL COMMAND ${CMAKE_COMMAND} -E echo hides DEPENDS schema/hidden.schema)\n"
            + "add_library(calc STATIC src/table.c src/other.c ${CMAKE_BINARY_DIR}/table.h)\ntarget_include_directories(calc PRIVATE ${CMAKE_BINARY_DIR})\n"
            + "foreach(name table other)\n  add_executable(${name} tests/${name}.c)\n  target_link_libraries(${name} PRIVATE calc)\n  add_test(NAME ${name} COMMAND ${name})\nendforeach()\n"
            + "add_test(NAME cases COMMAND ${CMAKE_COMMAND} -E cat ${CMAKE_BINARY_DIR}/cases.txt)\n");
        temp.WriteFile(
            "tools/generate.cmake",
            "file(READ ${FROM}/table.schema table)\nfile(READ ${FROM}/more.schema more)\nstring(STRIP \"${table}${more}\" sum)\nstring(REPLACE \"\\n\" \" + \" sum \"${sum}\")\n"
            + "file(WRITE table.h \"#define TABLE (${sum})\\n\")\nfile(WRITE table.d \"table.h: ${FROM}/table.schema ${FROM}/more.schema\\n\")\n");
        temp.WriteFile("schema/table.schema", "1\n");
        temp.WriteFile("schema/more.schema", "2\n");
        temp.WriteFile("schema/cases.schema", "one\n");
        temp.WriteFile("schema/hidden.schema", "one\n");
        temp.WriteFile("src/table.c", "#include \"table.h\"\nint table(void) { return TABLE; }\n");
        temp.WriteFile("src/other.c", "int other(void) { return 1; }\n");
        temp.WriteFile("tests/table.c", "int table(void);\nint main(void) { return table() > 0 ? 0 : 1; }\n");
        temp.WriteFile("tests/other.c", "int other(void);\nint main(void) { return other() == 1 ? 0 : 1; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);

        try
        {
            var table = await ChoiceAsync(["schema/table.schema"], "table");

            Assert.StartsWith("schema/table.schema changed; table.h is made of schema/table.schema; ", WayOf(table), StringComparison.Ordinal);

            var more = await ChoiceAsync(["schema/more.schema"], "table");

            Assert.StartsWith("schema/more.schema changed; table.h is made of schema/more.schema; ", WayOf(more), StringComparison.Ordinal);

            var both = await ChoiceAsync(["schema/table.schema", "schema/more.schema"], "table");

            Assert.Equal(
                ["schema/more.schema", "schema/table.schema"],
                Assert.Single(both.GetProperty("units").EnumerateArray()).GetProperty("changes").EnumerateArray().Select(change => change.GetProperty("path").GetString()).Order(StringComparer.Ordinal));

            _ = await ChoiceAsync(["schema/cases.schema"], "cases");

            var hidden = await ChoiceAsync(["schema/hidden.schema"]);

            Assert.Contains(hidden.GetProperty("doubts").EnumerateArray(), doubt => doubt.GetProperty("why").GetString()!.Contains("hides' makes of it is not told", StringComparison.Ordinal));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        static string WayOf(JsonElement chose)
            => string.Join("; ", Assert.Single(chose.GetProperty("units").EnumerateArray()).GetProperty("path").EnumerateArray().Select(step => $"{step.GetProperty("name").GetString()} {step.GetProperty("said").GetString()}"));

        async Task<JsonElement> ChoiceAsync(string[] files, params string[] tests)
        {
            foreach (var file in files)
            {
                File.AppendAllText(temp.Combine(file), "3\n");
            }

            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected").Clone();

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(tests.SequenceEqual(chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString())), $"{string.Join(", ", files)}: {string.Join(", ", tests)}: {chose.GetRawText()}");
            Assert.Empty(Directory.GetDirectories(temp.Combine("build"), ".harness-before", SearchOption.AllDirectories));

            await harness.CommitAllAsync(temp.Path, "changes a schema", token);
            return chose;
        }
    }

    /// <summary>
    /// A change a program of the project's own runs, that the build runs to write a source, runs the tests of what is made of that, beside the test that starts the program itself, and no other; and what a step
    /// makes by it that names no file is said.
    /// </summary>
    [Fact]
    public async Task TestAffected_OfAGeneratorOfTheProjectsOwn_RunsTheTestsOfWhatItWrites()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", "ninja", "ctest", compiler);

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.NeedClang(unserved);
        await CalculatorAsync(harness, temp.Path, compiler, token);

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\nadd_executable(gen tools/gen.c)\nadd_custom_command(OUTPUT table.h COMMAND gen table.h)\n"
            + "add_custom_target(checks ALL COMMAND gen)\n"
            + "add_executable(table tests/table.c ${CMAKE_BINARY_DIR}/table.h)\ntarget_include_directories(table PRIVATE ${CMAKE_BINARY_DIR})\nadd_executable(other tests/other.c)\n"
            + "add_test(NAME table COMMAND table)\nadd_test(NAME other COMMAND other)\nadd_test(NAME gen COMMAND gen)\n");
        temp.WriteFile(
            "tools/gen.c",
            "#include <stdio.h>\nint size(void) { return 1; }\nint main(int count, char **words) {\n  if (count > 1) { FILE *to = fopen(words[1], \"w\"); fprintf(to, \"#define TABLE %d\\n\", size()); fclose(to); }\n  return 0;\n}\n");
        temp.WriteFile("tests/table.c", "#include \"table.h\"\nint main(void) { return TABLE > 0 ? 0 : 1; }\n");
        temp.WriteFile("tests/other.c", "int main(void) { return 0; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a generator", token);

        try
        {
            // Built once, so that what its files call is known.
            var built = await CliRunner.RunAsync(["test", "--json", "-C", temp.Path], token);
            Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);

            temp.WriteFile("tools/gen.c", File.ReadAllText(temp.Combine("tools/gen.c")).Replace("return 1;", "return 2;", StringComparison.Ordinal));

            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");

            // With no clang nothing says what calls what: every test runs.
            if (clang is null)
            {
                Assert.True(chose.GetProperty("whole").GetBoolean());
                return;
            }

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(
                chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()).Order(StringComparer.Ordinal).SequenceEqual(["gen", "table"]),
                chose.GetRawText());

            var program = OperatingSystem.IsWindows() ? "gen.exe" : "gen";
            var way = chose.GetProperty("units").EnumerateArray().Single(unit => unit.GetProperty("name").GetString() == "table").GetProperty("path").EnumerateArray()
                .Select(step => $"{step.GetProperty("name").GetString()} {step.GetProperty("said").GetString()}").ToList();

            Assert.Contains($"table.h is made by {program}", way);
            Assert.StartsWith("size changed", way[0], StringComparison.Ordinal);
            Assert.Contains(chose.GetProperty("doubts").EnumerateArray(), doubt => doubt.GetProperty("why").GetString()!.Contains($"makes by the program '{program}', which runs what changed, is not told", StringComparison.Ordinal));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// What is chosen by a step of the build is told by what brought it: a test that needs a fixture by the way of the test that sets it up, a chain of generators by the change of each; and a program that only a
    /// target a person asks for runs is said to have no test, never to make files.
    /// </summary>
    [Fact]
    public async Task TestAffected_OfWhatStepsMake_SaysWhatBroughtEach()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", "ninja", "ctest", compiler);

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.NeedClang(unserved);
        await CalculatorAsync(harness, temp.Path, compiler, token);

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\n"
            + "add_custom_command(OUTPUT cases.txt COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/schema/cases.schema cases.txt DEPENDS schema/cases.schema)\nadd_custom_target(cases ALL DEPENDS cases.txt)\n"
            + "add_executable(app src/app.c)\nadd_custom_target(run COMMAND app)\n"
            + "add_executable(one tools/one.c)\nadd_custom_command(OUTPUT b.c COMMAND one b.c)\n"
            + "add_executable(two tools/two.c ${CMAKE_BINARY_DIR}/b.c)\nadd_custom_command(OUTPUT table.h COMMAND two table.h)\n"
            + "add_executable(table tests/table.c ${CMAKE_BINARY_DIR}/table.h)\ntarget_include_directories(table PRIVATE ${CMAKE_BINARY_DIR})\nadd_test(NAME table COMMAND table)\n"
            + "foreach(name query deeper other)\n  add_test(NAME ${name} COMMAND ${CMAKE_COMMAND} -E echo ${name})\nendforeach()\n"
            + "add_test(NAME reads COMMAND ${CMAKE_COMMAND} -E cat ${CMAKE_BINARY_DIR}/cases.txt)\n"
            + "set_tests_properties(reads PROPERTIES FIXTURES_SETUP db)\nset_tests_properties(query PROPERTIES FIXTURES_REQUIRED db FIXTURES_SETUP rows)\nset_tests_properties(deeper PROPERTIES FIXTURES_REQUIRED rows)\n");
        temp.WriteFile("schema/cases.schema", "one\n");
        temp.WriteFile("src/app.c", "int size(void) { return 0; }\nint main(void) { return size(); }\n");
        temp.WriteFile("tools/one.c", Writes("first", "int b(void) { return %d; }"));
        temp.WriteFile("tools/two.c", "int b(void);\n" + Writes("second", "#define TABLE %d"));
        temp.WriteFile("tests/table.c", "#include \"table.h\"\nint main(void) { return TABLE > 0 ? 0 : 1; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "generators", token);

        try
        {
            // Built once, so that what its files call is known.
            var built = await CliRunner.RunAsync(["test", "--json", "-C", temp.Path], token);
            Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);

            File.AppendAllText(temp.Combine("schema/cases.schema"), "two\n");
            Change("src/app.c", "return 0;", "return 1 - 1;");

            var app = await ChoiceAsync();

            // With no clang nothing says what calls what: every test runs.
            if (clang is null)
            {
                Assert.True(app.GetProperty("whole").GetBoolean());
                return;
            }

            Assert.Equal(["deeper", "query", "reads"], NamesOf(app));
            Assert.Equal(
                "schema/cases.schema changed; cases.txt is made of schema/cases.schema; ctest's 'reads' runs cases.txt; ctest's 'query' needs the fixture that 'reads' sets up; ctest's 'deeper' needs the fixture that 'query' sets up",
                WayOf(app, "deeper"));
            Assert.Equal(["schema/cases.schema"], PathsOf(app, "query"));

            var program = OperatingSystem.IsWindows() ? "app.exe" : "app";
            var said = app.GetProperty("doubts").EnumerateArray().Select(doubt => doubt.GetProperty("why").GetString()!).ToList();

            Assert.True(said.Exists(why => why.Contains($"'{program}' runs what changed, and no test of ctest's is said to start it", StringComparison.Ordinal)), app.GetRawText());
            Assert.DoesNotContain(said, why => why.Contains("makes files by it", StringComparison.Ordinal));

            await harness.CommitAllAsync(temp.Path, "changes", token);
            Change("tools/one.c", "return 1;", "return 2;");
            Change("tools/two.c", "return 1;", "return 2;");

            var chain = await ChoiceAsync();

            Assert.Equal(["table"], NamesOf(chain));
            Assert.Equal(["tools/one.c", "tools/two.c"], PathsOf(chain, "table"));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        static string Writes(string function, string line)
            => $"#include <stdio.h>\nint {function}(void) {{ return 1; }}\nint main(int count, char **words) {{\n  FILE *to = fopen(words[count - 1], \"w\"); fprintf(to, \"{line}\\n\", {function}()); fclose(to);\n  return 0;\n}}\n";

        void Change(string file, string was, string now)
        {
            var text = File.ReadAllText(temp.Combine(file));

            Assert.Contains(was, text, StringComparison.Ordinal);
            temp.WriteFile(file, text.Replace(was, now, StringComparison.Ordinal));
        }

        static JsonElement UnitOf(JsonElement chose, string name) => chose.GetProperty("units").EnumerateArray().Single(unit => unit.GetProperty("name").GetString() == name);

        static IEnumerable<string?> NamesOf(JsonElement chose) => chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()).Order(StringComparer.Ordinal);

        static IEnumerable<string?> PathsOf(JsonElement chose, string name) => UnitOf(chose, name).GetProperty("changes").EnumerateArray().Select(change => change.GetProperty("path").GetString()).Order(StringComparer.Ordinal);

        static string WayOf(JsonElement chose, string name) => string.Join("; ", UnitOf(chose, name).GetProperty("path").EnumerateArray().Select(step => $"{step.GetProperty("name").GetString()} {step.GetProperty("said").GetString()}"));

        async Task<JsonElement> ChoiceAsync()
        {
            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            return Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected").Clone();
        }
    }

    /// <summary>
    /// A change of the program that sets a fixture up runs each test that needs the fixture and the one that cleans it up, though no code of theirs changed: ctest's tests of one fixture are one group, chosen whole
    /// whatever chose the first of them; and no other test.
    /// </summary>
    [Fact]
    public async Task TestAffected_OfTheProgramThatSetsAFixtureUp_RunsTheTestsThatNeedIt()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", "ninja", "ctest", compiler);

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.NeedClang(unserved);
        await CalculatorAsync(harness, temp.Path, compiler, token);

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\n"
            + "foreach(name load query deeper tidy other)\n  add_executable(${name} tests/${name}.c)\n  add_test(NAME ${name} COMMAND ${name})\nendforeach()\n"
            + "set_tests_properties(load PROPERTIES FIXTURES_SETUP db)\nset_tests_properties(query PROPERTIES FIXTURES_REQUIRED db FIXTURES_SETUP rows)\n"
            + "set_tests_properties(deeper PROPERTIES FIXTURES_REQUIRED rows)\nset_tests_properties(tidy PROPERTIES FIXTURES_CLEANUP db)\n");

        foreach (var name in new[] { "load", "query", "deeper", "tidy", "other" })
        {
            temp.WriteFile($"tests/{name}.c", $"int {name}(void) {{ return 0; }}\nint main(void) {{ return {name}(); }}\n");
        }

        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a fixture", token);

        try
        {
            // Built once, so that what its files call is known.
            var built = await CliRunner.RunAsync(["test", "--json", "-C", temp.Path], token);
            Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);

            temp.WriteFile("tests/load.c", File.ReadAllText(temp.Combine("tests/load.c")).Replace("return 0;", "return 1 - 1;", StringComparison.Ordinal));

            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");

            // With no clang nothing says what calls what: every test runs.
            if (clang is null)
            {
                Assert.True(chose.GetProperty("whole").GetBoolean());
                return;
            }

            Assert.True(!chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(
                chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()).Order(StringComparer.Ordinal).SequenceEqual(["deeper", "load", "query", "tidy"]),
                chose.GetRawText());

            // Each says what brought it, and by which fixture.
            Assert.Equal(["deeper needs the fixture that 'query' sets up", "load runs", "query needs the fixture that 'load' sets up", "tidy cleans up the fixture that 'load' sets up"],
                chose.GetProperty("units").EnumerateArray().Select(unit => $"{unit.GetProperty("name").GetString()} {unit.GetProperty("path").EnumerateArray().Last().GetProperty("said").GetString()!.Replace(OperatingSystem.IsWindows() ? "runs load.exe" : "runs load", "runs", StringComparison.Ordinal)}").Order(StringComparer.Ordinal));
            Assert.All(chose.GetProperty("units").EnumerateArray(), unit => Assert.Equal("tests/load.c", Assert.Single(unit.GetProperty("changes").EnumerateArray()).GetProperty("path").GetString()));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }
}
