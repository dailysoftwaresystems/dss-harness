using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Configuration;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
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
                RunsAllForNoClang(chose, unserved);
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

    /// <summary>
    /// Holds that every test of a leg runs as a source its machine reads by no clang changed, for that alone: with none installed, or one too old to tell all it is asked
    /// (<see cref="ClangReadersTests.InstalledAsync"/>), nothing says what calls what.
    /// </summary>
    /// <param name="chose">What was chosen of the leg's tests.</param>
    /// <param name="unserved">What a command says of the clang it finds none of, or finds too old.</param>
    private static void RunsAllForNoClang(JsonElement chose, string? unserved)
    {
        Assert.NotNull(unserved);
        Assert.True(chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
        Assert.EndsWith(unserved, chose.GetProperty("wholeBecause").GetString(), StringComparison.Ordinal);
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
    /// What an assembler's source takes in, however it says so, no compiler records, and ninja makes nothing again for it: really built, a leg passes on it, and once such a file changes, its object and all that is made of
    /// that is made again, which is said with the line of CMake's that has ninja see to it; the test that reads it is chosen, and tells the change. With that line ninja does, and the harness makes nothing again. So of a source that is preprocessed too.
    /// </summary>
    /// <param name="name">The source.</param>
    /// <param name="takes">What takes the file in, by its name <c>@</c>.</param>
    /// <param name="flags">What its command is given besides.</param>
    [Theory]
    [InlineData("words.s", ".include \"@\"\n", "-g")]
    [InlineData("words.s", ".incbin \"@\"\n", "")]
    [InlineData("words.s", ".macro taking a b\n.\\a\\b \"@\"\n.endm\ntaking inc lude\n", "")]
    [InlineData("words.S", "#define TAKING .incbin\nTAKING \"@\"\n", "-pipe")]
    [InlineData("words.S", "#define TAKING .include\nTAKING \"@\"\n", "-save-temps=obj")]
    public async Task Test_OfWhatAnAssemblerTakesIn_IsOfWhatThatHolds(string name, string takes, string flags)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;
        const string Project = "cmake_minimum_required(VERSION 3.20)\nproject(calc C ASM)\nenable_testing()\nadd_library(calc STATIC src/calc.c src/@)\nset_source_files_properties(src/@ PROPERTIES COMPILE_OPTIONS \"&\")\n"
            + "foreach(name reads other)\n  add_executable(${name} src/${name}.c)\n  target_link_libraries(${name} PRIVATE calc)\n  add_test(NAME ${name} COMMAND ${name})\nendforeach()\n";

        BuildTools.Need(harness.ProcessRunner, "a real build of C and an assembler's source", "cmake", "ninja", "ctest", compiler);
        await CalculatorAsync(harness, temp.Path, compiler, token);
        temp.WriteFile("CMakeLists.txt", Project.Replace("@", name, StringComparison.Ordinal).Replace("&", flags, StringComparison.Ordinal));
        temp.WriteFile("src/calc.c", "int calc(void) { return 1; }\n");
        temp.WriteFile("src/other.c", "int calc(void);\nint main(void) { return calc() - 1; }\n");

        // Its first byte: 7 or 8 where it is assembled, and what the file's text begins with where it is taken in as it is.
        temp.WriteFile("src/reads.c", "extern unsigned char words;\nint main(void) { return words == 7 || words == '.' ? 0 : 1; }\n");
        var taken = temp.WriteFile("src/words.inc", ".byte 7\n");
        temp.WriteFile($"src/{name}", ".data\n.globl words\n.globl _words\nwords:\n_words:\n" + takes.Replace("@", taken.Replace('\\', '/'), StringComparison.Ordinal));
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "words", token);

        var line = $"set_source_files_properties(src/{name} PROPERTIES OBJECT_DEPENDS \"${{CMAKE_SOURCE_DIR}}/src/words.inc\")";

        try
        {
            var ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);
            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);
            Assert.DoesNotContain("a build tool can miss", ran.StandardError + ran.StandardOutput, StringComparison.Ordinal);

            temp.WriteFile("src/words.inc", "\n.byte 8\n");
            ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            using (var said = JsonDocument.Parse(ran.StandardOutput))
            {
                var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");
                Assert.Equal((false, "reads"), (chose.GetProperty("whole").GetBoolean(), Assert.Single(chose.GetProperty("units").EnumerateArray()).GetProperty("name").GetString()));
            }

            Assert.Equal(HarnessExit.CommandFailed, ran.ExitCode);
            Assert.True(ran.StandardError.Contains($"making 1 output(s) again that a build tool can miss, 'CMakeFiles/calc.dir/src/{name}.o", StringComparison.Ordinal), ran.StandardError);
            Assert.Contains($"'src/words.inc', which its assembler takes in, is not as it was, which it may be made otherwise by; no compiler tells ninja what an assembler takes in, and this in its CMakeLists.txt would: {line}", ran.StandardError, StringComparison.Ordinal);

            // Where nothing says what an object that stands is of, it is made again once its build has run.
            File.Delete(Path.Combine(Assert.Single(Directory.GetDirectories(temp.Combine("build"))), ".harness-builds", "assembled"));
            temp.WriteFile("src/words.inc", ".byte 7\n");
            ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);
            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);
            Assert.Contains("'src/words.inc', which its assembler takes in, is not known to be as it was", ran.StandardError + ran.StandardOutput, StringComparison.Ordinal);

            File.AppendAllText(temp.Combine("CMakeLists.txt"), line + "\n");
            ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);
            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            temp.WriteFile("src/words.inc", "\n.byte 8\n");
            ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);
            Assert.Equal(HarnessExit.CommandFailed, ran.ExitCode);
            Assert.DoesNotContain("its assembler takes in", ran.StandardError + ran.StandardOutput, StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A file that is written after the assembler read it, and before its object is dated, is not what the object is of, though it is dated before it: the object is made again in that very build, so the test tells what the file holds now.
    /// </summary>
    [Fact]
    public async Task Test_OfWhatAnAssemblerTakesIn_WrittenAsTheObjectIsMade_IsOfWhatThatHolds()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C and an assembler's source", "cmake", "ninja", "ctest", compiler);
        await CalculatorAsync(harness, temp.Path, compiler, token);

        // What starts the compiler writes the file once, right after the assembler has ended, and dates the object after it. By
        // RULE_LAUNCH_COMPILE, for CMake heeds a launcher of its own, <LANG>_COMPILER_LAUNCHER, for no assembler (measured with 4.3.2).
        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C ASM)\nenable_testing()\nfile(WRITE ${CMAKE_BINARY_DIR}/made.inc \".byte 7\\n\")\nset_property(GLOBAL PROPERTY RULE_LAUNCH_COMPILE \"\\\"${CMAKE_COMMAND}\\\" -P \\\"${CMAKE_SOURCE_DIR}/start.cmake\\\" --\")\n"
            + "add_executable(reads src/reads.c src/words.s)\nadd_test(NAME reads COMMAND reads)\n");
        temp.WriteFile(
            "start.cmake",
            "math(EXPR last \"${CMAKE_ARGC} - 1\")\nforeach(at RANGE 4 ${last})\n  list(APPEND words \"${CMAKE_ARGV${at}}\")\nendforeach()\nexecute_process(COMMAND ${words} COMMAND_ERROR_IS_FATAL ANY)\n"
            + "if(\"${words}\" MATCHES \"words[.]s\" AND NOT EXISTS once.txt)\n  file(WRITE made.inc \".byte 8\\n\")\n  file(WRITE once.txt \"\")\n  list(FIND words -o at)\n  math(EXPR at \"${at} + 1\")\n  list(GET words ${at} object)\n"
            + "  execute_process(COMMAND ${CMAKE_COMMAND} -E sleep 0.1)\n  file(TOUCH ${object})\nendif()\n");
        temp.WriteFile("src/reads.c", "extern unsigned char words;\nint main(void) { return words == 7 ? 0 : 1; }\n");
        temp.WriteFile("src/words.s", ".data\n.globl words\n.globl _words\nwords:\n_words:\n.include \"made.inc\"\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "words", token);

        try
        {
            var ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);

            Assert.True(File.Exists(Path.Combine(Assert.Single(Directory.GetDirectories(temp.Combine("build"))), "once.txt")), "nothing was written as the object was made");
            Assert.True(ran.ExitCode == HarnessExit.CommandFailed, ran.StandardError + ran.StandardOutput);
            Assert.Contains("which its assembler takes in, is not known to be as it was", ran.StandardError + ran.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("test: f1 reads", ran.StandardError + ran.StandardOutput, StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its build did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A leg whose build writes what an assembler takes in anew after each object made of it ends: made again once, the object is of a file that is another by then, so the leg fails and says which file, and the line of CMake's that gives them an order.
    /// </summary>
    [Fact]
    public async Task Build_OfAnAssemblersSource_FailsWhereTheBuildWritesWhatItTakesInAfterEachMaking()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        BuildTools.Need(harness.ProcessRunner, "a real build of C and an assembler's source", "cmake", "ninja", compiler);
        await CalculatorAsync(harness, temp.Path, compiler, token);
        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C ASM)\nfile(WRITE ${CMAKE_BINARY_DIR}/made.inc \".byte 1\\n\")\nadd_library(calc STATIC src/calc.c src/words.s)\n"
            + "add_custom_command(TARGET calc POST_BUILD COMMAND ${CMAKE_COMMAND} -DTO=${CMAKE_BINARY_DIR}/made.inc -P ${CMAKE_SOURCE_DIR}/write.cmake)\n");
        temp.WriteFile("write.cmake", "string(RANDOM LENGTH 20 some)\nfile(WRITE ${TO} \".ascii \\\"${some}\\\"\\n\")\n");
        temp.WriteFile("src/calc.c", "int calc(void) { return 1; }\n");
        temp.WriteFile("src/words.s", ".data\n.include \"made.inc\"\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "words", token);

        try
        {
            var built = await CliRunner.RunAsync(["build", "-C", temp.Path], token);
            var made = Path.Combine(Assert.Single(Directory.GetDirectories(temp.Combine("build"))), "made.inc");

            Assert.Equal(HarnessExit.CommandFailed, built.ExitCode);
            Assert.Contains($"takes in '{made}', which is not as it was once the object is made", built.StandardError + built.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("OBJECT_DEPENDS", built.StandardError + built.StandardOutput, StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its build did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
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
    /// says it read only as it ran, and data a test's command names, and what a command after a link copies, a file or a directory; both of two changed files count, so neither is said to reach no test. One whose step names no file it makes is said by name.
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
            + "add_custom_command(TARGET other POST_BUILD COMMAND ${CMAKE_COMMAND} -E copy \"${CMAKE_SOURCE_DIR}/data/upper limit.txt\" limit.txt COMMAND ${CMAKE_COMMAND} -E copy_directory ${CMAKE_SOURCE_DIR}/assets assets)\n"
            + "add_test(NAME cases COMMAND ${CMAKE_COMMAND} -E cat ${CMAKE_BINARY_DIR}/cases.txt)\n");
        temp.WriteFile("data/upper limit.txt", "one\n");
        temp.WriteFile("assets/deep/one.txt", "one\n");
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

            _ = await ChoiceAsync(["data/upper limit.txt"], "other");
            _ = await ChoiceAsync(["assets/deep/one.txt"], "other");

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
    /// A leg builds and tests its own configuration, really built, where the generator holds several in one directory, whether its toolchain names that generator or the environment chooses it: the other is not made, and a dependency always made in
    /// the other's directory stands beside. ctest, told no configuration, is told the one built, though an earlier build left the other's program where it looks first. Outputs, or tests, that turn out to be another configuration's never pass, though an earlier build left them there, and what to write is said.
    /// </summary>
    /// <param name="how">What the leg names.</param>
    [Theory]
    [InlineData("its outputs")]
    [InlineData("nothing")]
    [InlineData("no generator")]
    [InlineData("a dependency")]
    [InlineData("nothing of its tests")]
    [InlineData("another's outputs")]
    [InlineData("another's tests")]
    public async Task Test_OfALeg_BuildsAndTestsItsOwnConfiguration_WhereTheGeneratorHoldsSeveral(string how)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;
        var type = how is "a dependency" or "nothing of its tests" ? "Debug" : "Release";
        var other = type == "Debug" ? "Release" : "Debug";
        var isNamed = how is "its outputs" or "nothing" or "a dependency" or "nothing of its tests";
        string[] told = how == "nothing of its tests" ? [] : ["-C", how == "another's tests" ? "Debug" : "{buildType}"];

        // Told whatever case the output is written in, where the system finds it by any.
        var another = Directory.Exists(temp.Path.ToUpperInvariant()) ? "DEBUG" : "Debug";
        BuildOutput In(string directory) => BuildOutput.Keyed([new("windows", $"{directory}/one.exe"), new("all", $"{directory}/one")]);

        BuildTools.Need(harness.ProcessRunner, "a real build of a C test program", "cmake", "ninja", "ctest", compiler);

        var tools = new ToolchainConfig { Platforms = [platform.PlatformKey], Generator = isNamed ? "Ninja Multi-Config" : null, Env = { ["CC"] = compiler } };

        if (!isNamed)
        {
            tools.Env["CMAKE_GENERATOR"] = "Ninja Multi-Config";
        }

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig
        {
            Toolchains = { ["cc"] = tools },
            BuildConfigs = { ["this"] = new BuildConfiguration { CmakeBuildType = type } },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "one",
                    Type = "cmake",
                    Path = ".",
                    BuildOutputs = how switch { "its outputs" => [In("{configDir}")], "a dependency" => [In("{configDir}"), "deps/Release/z.txt"], "another's outputs" => [In(another)], _ => [] },
                    Test = new TestConfig
                    {
                        All = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}", .. told, "--output-on-failure", "--no-tests=error"], SuccessPattern = "100% tests passed" },
                    },
                },
            },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "this", Toolchain = "cc" } },
        });

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(one C)\nenable_testing()\nadd_executable(one one.c)\nadd_test(NAME one COMMAND one)\nadd_test(by_name one)\n"
            + "add_custom_command(OUTPUT deps/Release/z.txt COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/one.c deps/Release/z.txt)\nadd_custom_target(z ALL DEPENDS deps/Release/z.txt)\n");

        // Passes where it is built as the leg says alone; built as either, where the tests of the other are to pass.
        temp.WriteFile("one.c", $"int main(void) {{\n#if{(type == "Debug" ? "n" : string.Empty)}def NDEBUG\n  return 0;\n#else\n  return {(how == "another's tests" ? 0 : 1)};\n#endif\n}}\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a program", token);

        var program = OperatingSystem.IsWindows() ? "one.exe" : "one";

        try
        {
            var ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);
            var build = Assert.Single(Directory.GetDirectories(temp.Combine("build")));

            Assert.True(File.Exists(Path.Combine(build, type, program)), ran.StandardError + ran.StandardOutput);
            Assert.False(File.Exists(Path.Combine(build, other, program)));

            if (how == "nothing of its tests" || how.StartsWith("another's", StringComparison.Ordinal))
            {
                // What an earlier build of the other left.
                var made = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "cmake", Arguments = ["--build", build, "--config", other], WorkingDirectory = temp.Path }, token);
                Assert.True(made.Succeeded, made.StandardOutput + made.StandardError);
                ran = await CliRunner.RunAsync(["test", "-C", temp.Path], token);
            }

            if (how.StartsWith("another's", StringComparison.Ordinal))
            {
                Assert.NotEqual(HarnessExit.Success, ran.ExitCode);
                Assert.Contains(
                    how == "another's tests" ? "write '-C', '{buildType}'" : $"'{another}/{program}', which 'Debug' makes: write '{{configDir}}/{program}'; and name 'Ninja Multi-Config' as the generator of toolchain 'cc'",
                    ran.StandardError + ran.StandardOutput,
                    StringComparison.Ordinal);
                return;
            }

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its build did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A worktree never built has the tests of its changes chosen by how the main checkout's build, a real one, compiles the same files, before anything is built there. What a command of that build made
    /// of a file that is otherwise here, itself or through a program it runs, is taken for nothing, and neither is a build configured from another file: every test runs, and why is said. On a machine
    /// that reads C by no clang every test runs for each changed source, and that is said.
    /// </summary>
    [Fact]
    public async Task TestAffected_InAWorktreeNeverBuilt_ChoosesByTheMainCheckoutsBuild()
    {
        using var temp = new TempDirectory();
        using var trees = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var compiler = OperatingSystem.IsWindows() ? "gcc" : "cc";
        var token = TestContext.Current.CancellationToken;

        // A source that is no UTF-8 is read in the set the main checkout's build names; Apple's compiler takes no other.
        var letter = OperatingSystem.IsMacOS() ? "e" : "\u00e9";

        BuildTools.Need(harness.ProcessRunner, "a real build of C test programs", "cmake", "ninja", "ctest", compiler);

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.NeedClang(unserved);
        await CalculatorAsync(harness, temp.Path, compiler, token);

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.20)\nproject(calc C)\nenable_testing()\n" + (OperatingSystem.IsMacOS() ? string.Empty : "add_compile_options(-finput-charset=ISO-8859-1)\n")
            + "add_custom_command(OUTPUT table.h COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/schema/table.schema table.h DEPENDS schema/table.schema)\n"
            + "add_executable(writes tools/writes.c)\nadd_custom_command(OUTPUT more.h COMMAND writes more.h DEPENDS writes)\n"
            + "add_library(calc STATIC src/table.c src/more.c src/other.c ${CMAKE_BINARY_DIR}/table.h ${CMAKE_BINARY_DIR}/more.h)\ntarget_include_directories(calc PRIVATE ${CMAKE_BINARY_DIR} ${CMAKE_SOURCE_DIR}/src)\n"
            + "foreach(name table more other)\n  add_executable(${name} tests/${name}.c)\n  target_link_libraries(${name} PRIVATE calc)\n  add_test(NAME ${name} COMMAND ${name})\nendforeach()\n");
        temp.WriteFile("schema/table.schema", "#define TABLE 1\n");
        temp.WriteFile("tools/line.h", "#define LINE \"#define MORE 1\\n\"\n");
        temp.WriteFile("tools/writes.c", "#include <stdio.h>\n#include \"line.h\"\nint main(int count, char** names) { FILE* file = fopen(names[count - 1], \"w\"); fputs(LINE, file); return fclose(file); }\n");

        foreach (var name in (string[])["table", "more"])
        {
            temp.WriteFile($"src/{name}.c", $"#include \"{name}.h\"\nint {name}(void) {{ return {name.ToUpperInvariant()}; }}\n");
        }

        await File.WriteAllBytesAsync(temp.Combine("src/other.c"), System.Text.Encoding.Latin1.GetBytes($"/* {letter} */\nint other(void) {{ return 1; }}\n"), token);

        foreach (var name in (string[])["table", "more", "other"])
        {
            temp.WriteFile($"tests/{name}.c", $"int {name}(void);\nint main(void) {{ return {name}() > 0 ? 0 : 1; }}\n");
        }

        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);

        try
        {
            var built = await CliRunner.RunAsync(["build", "-C", temp.Path], token);
            Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);

            await ChoosesAsync("own", why: null, ["other"], ("src/other.c", $"/* {letter} */\nint other(void) {{ return 3 - 2; }}\n"));
            await ChoosesAsync("made", why: null, ["table"], ("src/table.c", "#include \"table.h\"\nint table(void) { return TABLE + 1; }\n"));
            await ChoosesAsync("none", why: null, [], ("notes.txt", "one\n"));
            await ChoosesAsync(
                "schema", "it reads 'build/{0}/table.h' of the main checkout's build, made of 'schema/table.schema', which is otherwise here", null,
                ("schema/table.schema", "#define TABLE 2\n"), ("src/other.c", $"/* {letter} */\nint other(void) {{ return 3 - 2; }}\n"));
            await ChoosesAsync(
                "program", $"it reads 'build/{{0}}/more.h' of the main checkout's build, made by '{(OperatingSystem.IsWindows() ? "writes.exe" : "writes")}', of whose 'tools/line.h' is otherwise here", null,
                ("tools/line.h", "#define LINE \"#define MORE 2\\n\"\n"), ("src/other.c", $"/* {letter} */\nint other(void) {{ return 3 - 2; }}\n"));
            await ChoosesAsync(
                "configured", "the main checkout's build is not taken for it, as 'build/{0}' was configured from another 'CMakeLists.txt'", null,
                ("CMakeLists.txt", await File.ReadAllTextAsync(temp.Combine("CMakeLists.txt"), token) + "# more\n"), ("src/other.c", $"/* {letter} */\nint other(void) {{ return 3 - 2; }}\n"));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        async Task ChoosesAsync(string name, string? why, string[]? tests, params (string Path, string Text)[] files)
        {
            var worktree = trees.Combine(name);
            _ = await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], token);

            foreach (var (path, text) in files)
            {
                await File.WriteAllBytesAsync(Path.Combine(worktree, path), System.Text.Encoding.Latin1.GetBytes(text), token);
            }

            _ = await harness.RunGitAsync(worktree, ["add", "-A"], token);
            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", worktree], token);
            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);
            var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");

            // Where the main checkout's build is not taken nothing says how a source is compiled: a clang too old is asked of none, and what is said is why that build is not.
            var asked = name != "configured" || unserved == ClangInstalls.Missing(harness.Platform.Current);

            if (clang is null && asked && files.Any(file => Path.GetExtension(file.Path) is ".c" or ".h"))
            {
                RunsAllForNoClang(chose, unserved);
                return;
            }

            Assert.True(chose.GetProperty("whole").GetBoolean() == (tests is null), $"{name}: {chose.GetRawText()}");

            if (tests is not null)
            {
                Assert.True(tests.SequenceEqual(chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString())), $"{name}: {chose.GetRawText()}");
                Assert.True(clang is null || ran.StandardError.Contains("C and C++ are read as the main checkout's build 'build/", StringComparison.Ordinal), ran.StandardError);
            }

            if (why is not null)
            {
                Assert.Contains(string.Format(System.Globalization.CultureInfo.InvariantCulture, why, Path.GetFileName(Assert.Single(Directory.GetDirectories(temp.Combine("build"))))), ran.StandardError, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// A leg whose tests are a program's own, really built, runs all of them where a command of its build takes a changed file in to make that program, or how it is made changed, and else those the changed code
    /// reaches: a schema of one program and a source of another choose each its own. One nothing changed for is not built, as its last build says; and one never built is.
    /// On a machine that reads C++ by no clang each program's every test runs as a source changes, and that is said; what is no source is told by the build there too.
    /// </summary>
    [Fact]
    public async Task TestAffected_OfAProgramThatRunsItsOwnTests_RunsAllWhereItsBuildMakesItOtherwise()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var token = TestContext.Current.CancellationToken;
        var (c, cxx) = OperatingSystem.IsWindows() ? ("gcc", "g++") : ("cc", "c++");

        BuildTools.Need(harness.ProcessRunner, "a real build of C++ test programs", "cmake", "ninja", c, cxx);

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.NeedClang(unserved);

        ProjectConfig Of(string name) => new()
        {
            Name = name,
            Type = "cmake",
            Path = ".",
            Test = new TestConfig
            {
                All = new TestInvocation
                {
                    Runner = $"build/{new VariantKey(platform.Processor, "cc", name, null).DirectoryName}/{name}{(OperatingSystem.IsWindows() ? ".exe" : string.Empty)}",
                    Args = ["--gtest_color=no"],
                    SuccessPattern = "PASSED",
                },
            },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig
        {
            Toolchains = { ["cc"] = new ToolchainConfig { Platforms = [platform.PlatformKey], Generator = "Ninja", Env = { ["CC"] = c, ["CXX"] = cxx } } },
            BuildConfigs = { ["table"] = new BuildConfiguration { CmakeBuildType = "Debug" }, ["plain"] = new BuildConfiguration { CmakeBuildType = "Debug" } },
            Projects = { Of("table"), Of("plain") },
            Legs =
            {
                ["table"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "table", Toolchain = "cc", Project = "table" },
                ["plain"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "plain", Toolchain = "cc", Project = "plain" },
            },
        });

        const string Made = "cmake_minimum_required(VERSION 3.20)\nproject(calc CXX)\ninclude_directories(include ${CMAKE_BINARY_DIR})\n"
            + "add_custom_command(OUTPUT table.h COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/schema/table.schema table.h DEPENDS schema/table.schema)\n"
            + "add_executable(table tests/table.cpp ${CMAKE_BINARY_DIR}/table.h)\nadd_executable(plain tests/plain.cpp src/one.cpp src/two.cpp)\n";

        const string Generated = Made + "add_executable(writer tools/writer.cpp)\nadd_custom_command(OUTPUT words.h COMMAND writer words.h)\nadd_custom_target(words ALL DEPENDS ${CMAKE_BINARY_DIR}/words.h)\n";

        // Its command reads each file a list names, and says so as it runs.
        const string Said = Made + "add_custom_command(OUTPUT all.txt COMMAND ${CMAKE_COMMAND} -DTREE=${CMAKE_SOURCE_DIR}/schema -P ${CMAKE_SOURCE_DIR}/tools/join.cmake DEPENDS schema/said.txt DEPFILE all.d)\n"
            + "add_custom_target(joined ALL DEPENDS ${CMAKE_BINARY_DIR}/all.txt)\n";

        temp.WriteFile(
            "tools/join.cmake",
            "get_filename_component(root ${TREE} DIRECTORY)\nfile(STRINGS ${TREE}/said.txt names)\nset(reads ${TREE}/said.txt)\n"
            + "foreach(name ${names})\n  file(READ ${root}/${name} text)\n  string(APPEND all \"${text}\")\n  string(APPEND reads \" ${root}/${name}\")\nendforeach()\n"
            + "file(CONFIGURE OUTPUT all.txt CONTENT \"${all}\" @ONLY)\nfile(WRITE all.d \"all.txt: ${reads}\\n\")\n");
        temp.WriteFile("schema/said.txt", string.Empty);
        temp.WriteFile("schema/more.txt", "one\n");
        temp.WriteFile("CMakeLists.txt", Made);
        temp.WriteFile("tools/writer.cpp", "#include <cstdio>\nint main(int, char** words) { std::fclose(std::fopen(words[1], \"w\")); return 0; }\n");
        temp.WriteFile("src/unused.cpp", "int unused() { return 1; }\n");
        temp.WriteFile("schema/table.schema", "#define TABLE 1\n");

        // What of GoogleTest its programs are written and asked by: a stand-in that lists its tests and runs those it is given.
        temp.WriteFile(
            "include/gtest/gtest.h",
            "#pragma once\n#include <cstdio>\n#include <cstring>\n"
            + "struct Test { const char* suite; const char* name; void (*body)(); Test* next; static Test*& first() { static Test* one; return one; }\n"
            + "  Test(const char* s, const char* n, void (*b)()) : suite(s), name(n), body(b), next(first()) { first() = this; } };\n"
            + "inline int& reds() { static int count; return count; }\n"
            + "#define TEST(S, N) static void S##_##N(); static Test S##_##N##_one(#S, #N, S##_##N); static void S##_##N()\n"
            + "#define EXPECT_EQ(a, b) do { if (!((a) == (b))) reds()++; } while (0)\n"
            + "inline bool IsAsked(const char* filter, const char* name) {\n  if (!std::strcmp(filter, \"*\")) return true;\n"
            + "  for (const char* at = filter; *at; at += std::strcspn(at, \":\"), at += *at == ':') if (std::strcspn(at, \":\") == std::strlen(name) && !std::strncmp(at, name, std::strlen(name))) return true;\n  return false;\n}\n"
            + "inline int RunAll(int count, char** words) {\n  bool lists = false; const char* filter = \"*\"; const char* report = nullptr; char name[99];\n"
            + "  for (int at = 1; at < count; at++) {\n    if (!std::strcmp(words[at], \"--gtest_list_tests\")) lists = true;\n"
            + "    if (!std::strncmp(words[at], \"--gtest_filter=\", 15)) filter = words[at] + 15;\n    if (!std::strncmp(words[at], \"--gtest_output=xml:\", 19)) report = words[at] + 19;\n  }\n"
            + "  FILE* file = report && !lists ? std::fopen(report, \"w\") : nullptr;\n  if (file) std::fprintf(file, \"<testsuites>\");\n"
            + "  for (Test* test = Test::first(); test; test = test->next) {\n    std::snprintf(name, sizeof name, \"%s.%s\", test->suite, test->name);\n"
            + "    if (lists) { std::printf(\"%s.\\n  %s\\n\", test->suite, test->name); continue; }\n    if (!IsAsked(filter, name)) continue;\n    test->body();\n"
            + "    if (file) std::fprintf(file, \"<testsuite name=\\\"%s\\\"><testcase name=\\\"%s\\\" classname=\\\"%s\\\" status=\\\"run\\\" result=\\\"completed\\\"/></testsuite>\", test->suite, test->name, test->suite);\n  }\n"
            + "  if (file) { std::fprintf(file, \"</testsuites>\"); std::fclose(file); }\n"
            + "  if (!lists) std::printf(reds() ? \"[  FAILED  ]\\n\" : \"[  PASSED  ]\\n\");\n  return reds() ? 1 : 0;\n}\n");
        temp.WriteFile("tests/table.cpp", "#include <gtest/gtest.h>\n#include \"table.h\"\nTEST(Table, IsOne) { EXPECT_EQ(TABLE > 0, true); }\nTEST(Table, Adds) { EXPECT_EQ(1 + 1, 2); }\nint main(int count, char** words) { return RunAll(count, words); }\n");
        temp.WriteFile("tests/plain.cpp", "#include <gtest/gtest.h>\nint one();\nint two();\nTEST(Plain, One) { EXPECT_EQ(one(), 1); }\nTEST(Plain, Two) { EXPECT_EQ(two(), 2); }\nint main(int count, char** words) { return RunAll(count, words); }\n");
        temp.WriteFile("src/one.cpp", "int one() { return 1; }\n");
        temp.WriteFile("src/two.cpp", "int two() { return 2; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "two programs", token);

        try
        {
            await ChoosesAsync("notes.txt", "one\n", table: "", plain: "", built: "nothing was built there before, so nothing says what its commands take in");
            await ChoosesAsync("notes.txt", "two\n", table: "", plain: "", built: null);
            await ChoosesAsync("schema/table.schema", "#define TABLE 2\n", table: "Table.Adds Table.IsOne", plain: "", built: "", ("src/one.cpp", "int one() { return 2 - 1; }\n", "Plain.One"));

            if (clang is null)
            {
                // The schema alone, as a source beside it has every test run.
                await ChoosesAsync("schema/table.schema", "#define TABLE 3\n", table: "Table.Adds Table.IsOne", plain: "", built: "");
            }

            await ChoosesAsync("src/unused.cpp", "int unused() { return 2; }\n", table: "", plain: "", built: null);
            await ChoosesAsync("CMakeLists.txt", Generated, table: "", plain: "", built: "'CMakeLists.txt' says how its build is made, and what that changes only a build tells");
            await ChoosesAsync("src/unused.cpp", "int unused() { return 3; }\n", table: "", plain: "", built: $"a command of its build runs 'writer{(OperatingSystem.IsWindows() ? ".exe" : string.Empty)}', a program of its own, and only a build tells whether a changed source is one of that program's");

            // What a command said it read, before what it takes in came to be otherwise and nothing was built, is of an older one.
            await ChoosesAsync("CMakeLists.txt", Said, table: "", plain: "", built: "'CMakeLists.txt' says how its build is made, and what that changes only a build tells");
            await ChoosesAsync("schema/more.txt", "two\n", table: "", plain: "", built: null);
            File.AppendAllText(temp.Combine("schema", "said.txt"), "schema/more.txt\n");
            await harness.CommitAllAsync(temp.Path, "one more is read, and nothing is built", token);
            await ChoosesAsync("schema/more.txt", "three\n", table: "", plain: "", built: "'schema/said.txt' is not as a command of its last build read it, so what that command takes in now is not told");

            // One that found nothing to write anew took up what it read all the same.
            await ChoosesAsync("schema/said.txt", "schema/more.txt\n\n", table: "", plain: "", built: "'schema/said.txt' is not as a command of its last build read it, so what that command takes in now is not told");
            await ChoosesAsync("notes.txt", "three\n", table: "", plain: "", built: null);

            // But not where another project's build was the last there, which ran none of this one's commands.
            foreach (var name in (string[])["table", "plain"])
            {
                var record = temp.Combine("build", new VariantKey(platform.Processor, "cc", name, null).DirectoryName, BuildRecord.FileName);
                var last = await File.ReadAllTextAsync(record, token);
                Assert.Contains($"\nbuilt for {name}\n", last, StringComparison.Ordinal);
                await File.WriteAllTextAsync(record, last.Replace($"\nbuilt for {name}\n", "\nbuilt for other\n", StringComparison.Ordinal), token);
            }

            await ChoosesAsync("notes.txt", "four\n", table: "", plain: "", built: "'schema/said.txt' is not as a command of its last build read it, so what that command takes in now is not told");
            await ChoosesAsync("CMakeLists.txt", Generated + "target_compile_definitions(plain PRIVATE ASKED=1)\n", table: "", plain: "Plain.One Plain.Two", built: "");
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        async Task ChoosesAsync(string file, string text, string table, string plain, string? built, (string File, string Text, string Plain)? beside = null)
        {
            temp.WriteFile(file, text);

            if (beside is { } other)
            {
                temp.WriteFile(other.File, other.Text);
            }

            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);
            var unread = clang is null && new[] { file, beside?.File }.Any(changed => Path.GetExtension(changed) == ".cpp");

            foreach (var (name, tests) in new[] { ("table", table), ("plain", beside?.Plain ?? plain) })
            {
                var leg = said.RootElement.GetProperty("legs").EnumerateArray().Single(one => one.GetProperty("leg").GetString() == name);
                var chose = leg.GetProperty("affected");

                if (unread)
                {
                    RunsAllForNoClang(chose, unserved);
                    Assert.Equal("passed", leg.GetProperty("verdict").GetString());
                    continue;
                }

                Assert.False(chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
                Assert.True(tests == string.Join(' ', chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()).Order(StringComparer.Ordinal)), $"{file}, {name}: {tests}: {leg.GetRawText()}");

                var detail = leg.GetProperty("detail").GetString() ?? string.Empty;

                Assert.True((built is null) == detail.Contains("it was not built", StringComparison.Ordinal), $"{file}, {name}: {detail}");
                Assert.True(string.IsNullOrEmpty(built) || detail.Contains($"; it was built to tell so, for {built}", StringComparison.Ordinal), $"{file}, {name}: {detail}");
            }

            await harness.CommitAllAsync(temp.Path, $"changes {file}", token);
        }
    }

    /// <summary>
    /// A changed schema of a leg that Visual Studio's own generator or Xcode's builds, really configured and built, runs the test it breaks: with Visual Studio's that one alone, as MSBuild recorded what it made of what, and with Xcode's every one, saying why; and a file no command of Visual Studio's build takes in runs none. A changed source of a leg Xcode's builds chooses its tests as in any other build, saying that a command may take it in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TestAffected_OfWhatACommandTakesIn_WhereNeitherNinjaNorMakeBuilds_RunsTheTestItBreaks(bool isXcodes)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var token = TestContext.Current.CancellationToken;

        var visualStudio = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio };
        var generator = "Xcode";

        BuildTools.Need(harness.ProcessRunner, "a real build by an IDE's generator", "cmake", "ctest");

        if (isXcodes)
        {
            // Apple's command line tools alone have a program of its name, which builds nothing.
            if (!OperatingSystem.IsMacOS() || (await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "xcodebuild", Arguments = ["-version"] }, token)).ExitCode != 0)
            {
                BuildTools.Lacks("This machine has no Xcode, whose command line tools alone build no project of its.", couldHold: false);
            }
        }
        else
        {
            if (await new DeveloperEnvironmentProbe(platform, harness.ProcessRunner, harness.FileSystem).CheckAsync(visualStudio, token) is { CanSetUp: false } lacked)
            {
                BuildTools.Lacks($"This machine has no Visual Studio with the C++ build tools: {lacked.Reason}", couldHold: OperatingSystem.IsWindows());
            }

            // The one CMake would take by itself here, the newest Visual Studio's it knows.
            var help = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "cmake", Arguments = ["--help"] }, token);
            var newest = help.StandardOutput.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("* Visual Studio ", StringComparison.Ordinal)).Select(line => line[2..line.IndexOf('=', StringComparison.Ordinal)].Trim()).FirstOrDefault();

            if (newest is null)
            {
                BuildTools.Lacks("CMake would build by no Visual Studio on this machine.", couldHold: OperatingSystem.IsWindows());
            }

            generator = newest;
        }

        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.NeedClang(unserved);

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig
        {
            DeveloperEnvironments = isXcodes ? new() : new() { ["vs"] = visualStudio },
            Toolchains = { ["ide"] = new ToolchainConfig { Platforms = [platform.PlatformKey], Generator = generator, DeveloperEnvironment = isXcodes ? null : "vs", Env = isXcodes ? new() { ["CC"] = "cc" } : new() { ["CC"] = "cl", ["CXX"] = "cl" } } },
            BuildConfigs = { ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug" } },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "calc",
                    Type = "cmake",
                    Path = ".",
                    BuildOutputs = isXcodes ? ["Debug/table", "Debug/other"] : ["Debug/table.exe", "Debug/other.exe"],
                    Test = new TestConfig { All = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}", "-C", "Debug", "--output-on-failure", "--no-tests=error"], SuccessPattern = "100% tests passed" } },
                },
            },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Toolchain = "ide" } },
        });

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.28)\nproject(calc C)\nenable_testing()\n"
            + "add_custom_command(OUTPUT table.h COMMAND ${CMAKE_COMMAND} -E copy ${CMAKE_SOURCE_DIR}/schema/table.schema table.h DEPENDS schema/table.schema)\n"
            + "add_library(calc STATIC src/table.c src/other.c ${CMAKE_BINARY_DIR}/table.h)\ntarget_include_directories(calc PRIVATE ${CMAKE_BINARY_DIR})\n"
            + "foreach(name table other)\n  add_executable(${name} tests/${name}.c)\n  target_link_libraries(${name} PRIVATE calc)\n  add_test(NAME ${name} COMMAND ${name})\nendforeach()\n"
            + "include(GoogleTest)\nadd_executable(listed tests/listed.c)\ngtest_discover_tests(listed WORKING_DIRECTORY ${CMAKE_SOURCE_DIR}"
            // Xcode signs a program only after the commands that follow its link, and a processor of Apple's runs none unsigned: there CMake asks it as the tests run.
            + (isXcodes ? " DISCOVERY_MODE PRE_TEST)\n" : ")\n"));
        temp.WriteFile("tests/listed.c", "#include <stdio.h>\n#include <string.h>\nint main(int count, char **words) {\n  if (count > 1 && strcmp(words[1], \"--gtest_list_tests\") == 0) printf(\"Shop.\\n  Adds\\n\");\n  return 0;\n}\n");
        temp.WriteFile("schema/table.schema", "#define TABLE 1\n");
        temp.WriteFile("src/table.c", "#include \"table.h\"\nint table(void) { return TABLE; }\n");
        temp.WriteFile("src/other.c", "int other(void) { return 1; }\n");
        temp.WriteFile("tests/table.c", "int table(void);\nint main(void) { return table() > 0 ? 0 : 1; }\n");
        temp.WriteFile("tests/other.c", "int other(void);\nint main(void) { return other() == 1 ? 0 : 1; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator", token);

        // Built once: a tree never built has nothing that says how its files are compiled, and every test of it runs.
        var built = await CliRunner.RunAsync(["build", "-C", temp.Path], token);

        Came(built, HarnessExit.Success);

        // What a program made of a changed source alone runs is the graph's to choose, though a command after its link asks it for its tests.
        temp.WriteFile("src/other.c", "int other(void) { return 2 - 1; }\n");

        var chose = await ChoiceAsync(HarnessExit.Success);

        // With no clang nothing says what calls what: every test runs.
        if (clang is null)
        {
            RunsAllForNoClang(chose, unserved);
        }
        else
        {
            Assert.False(chose.GetProperty("whole").GetBoolean(), chose.GetRawText());
            Assert.True(NamesOf(chose) == "other", chose.GetRawText());
        }

        if (isXcodes && clang is not null)
        {
            Assert.Contains(
                "whether a command of the build takes in a changed source, as one that makes code of a header does, is not read where generator 'Xcode' builds the leg, so none is chosen for that: with generator Ninja the tests of it alone run",
                chose.GetProperty("doubts").EnumerateArray().Select(doubt => doubt.GetProperty("why").GetString()));
        }

        await harness.CommitAllAsync(temp.Path, "another way to one", token);

        if (!isXcodes)
        {
            // Each target CMake makes of its own accord has a project that is read, so what no command takes in chooses nothing and is not said.
            temp.WriteFile("notes.txt", "one\n");

            var none = await ChoiceAsync(HarnessExit.Success);

            Assert.False(none.GetProperty("whole").GetBoolean(), none.GetRawText());
            Assert.True(NamesOf(none).Length == 0 && none.GetProperty("doubts").GetArrayLength() == 0, none.GetRawText());
            await harness.CommitAllAsync(temp.Path, "a note", token);
        }

        temp.WriteFile("schema/table.schema", "#define TABLE -1\n");

        var whole = await ChoiceAsync(HarnessExit.CommandFailed);

        if (!isXcodes)
        {
            Assert.False(whole.GetProperty("whole").GetBoolean(), whole.GetRawText());
            Assert.True(NamesOf(whole) == "table", whole.GetRawText());
            return;
        }

        Assert.Equal(
            "match: what the change makes otherwise of the build is not told: "
            + "whether a command of the build takes in 'schema/table.schema' is not read"
            + $" where generator '{generator}' builds the leg: with generator Ninja the tests of it alone run",
            whole.GetProperty("wholeBecause").GetString());

        // What a failure prints the whole answer beside: each test's way says why it is chosen.
        static string NamesOf(JsonElement chose) => string.Join(' ', chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()));

        async Task<JsonElement> ChoiceAsync(int exit)
        {
            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Came(ran, exit);

            using var said = JsonDocument.Parse(ran.StandardOutput);

            return Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected").Clone();
        }

        void Came(ProcessResult ran, int exit)
        {
            if (ran.ExitCode == exit)
            {
                return;
            }

            if (clock.Seen is { } stepped)
            {
                Assert.Skip($"Its build did not run on an honest clock - {stepped}: {ran.StandardError}");
            }

            // What each phase wrote is the failure's reason, and goes with this repository.
            var logs = Directory.EnumerateFiles(temp.Path, "*.log", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(log => $"\n== {Path.GetRelativePath(temp.Path, log)}\n{TextOf(log)}");

            Assert.Fail($"{ran.ExitCode}, not {exit}: {ran.StandardError}{ran.StandardOutput}{string.Concat(logs)}");
        }

        static string TextOf(string log)
        {
            try
            {
                using var read = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

                return read.ReadToEnd();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"not read: {ex.Message}";
            }
        }
    }

    /// <summary>
    /// In a real project of C++20 modules, built by CMake and Ninja with each compiler that has them, a changed interface of a module, a changed file of its bodies and a changed file of neither run the tests that go by them, for clang makes a file of
    /// each module of its own; and every test, saying why, where the build is Visual Studio's, whose modules this tool does not make yet.
    /// </summary>
    [Theory]
    [InlineData("cl")]
    [InlineData("g++")]
    [InlineData("clang++")]
    public async Task TestAffected_InAProjectOfModules_RunsTheTestsThatGoByWhatChanged(string compiler)
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var token = TestContext.Current.CancellationToken;
        var visualStudio = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio };
        var (clang, unserved) = await ClangReadersTests.InstalledAsync();

        BuildTools.Need(harness.ProcessRunner, "a real build of C++20 modules", "cmake", "ninja", "ctest");
        BuildTools.NeedClang(unserved);

        if (OperatingSystem.IsWindows() != (compiler == "cl"))
        {
            BuildTools.Lacks($"No '{compiler}' that builds modules by CMake is looked for on this system.", couldHold: false);
        }

        if (compiler == "cl")
        {
            if (await new DeveloperEnvironmentProbe(platform, harness.ProcessRunner, harness.FileSystem).CheckAsync(visualStudio, token) is { CanSetUp: false } lacked)
            {
                BuildTools.Lacks($"This machine has no Visual Studio with the C++ build tools: {lacked.Reason}");
            }
        }
        else if (compiler == "g++")
        {
            BuildTools.Need(harness.ProcessRunner, "a real build of C++20 modules", compiler);
        }
        else
        {
            // The one the graph reads by has what lists a source's modules beside it, which a system's own may lack.
            compiler = clang is null ? string.Empty : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(clang.Library)!, "..", "bin", compiler));

            if (!File.Exists(compiler) || !File.Exists(Path.Combine(Path.GetDirectoryName(compiler)!, "clang-scan-deps")))
            {
                BuildTools.Lacks("This machine has no clang++ with clang-scan-deps beside the clang the graph reads by.", couldHold: false);
            }
        }

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig
        {
            DeveloperEnvironments = { ["vs"] = visualStudio },
            Toolchains = { ["cxx"] = new ToolchainConfig { Platforms = [platform.PlatformKey], Generator = "Ninja", Env = { ["CXX"] = compiler }, DeveloperEnvironment = compiler == "cl" ? "vs" : null } },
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
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Toolchain = "cxx" } },
        });

        temp.WriteFile(
            "CMakeLists.txt",
            "cmake_minimum_required(VERSION 3.28)\nproject(calc CXX)\nset(CMAKE_CXX_STANDARD 20)\nset(CMAKE_CXX_STANDARD_REQUIRED ON)\nenable_testing()\nadd_library(calc STATIC)\n"
            + "target_sources(calc PUBLIC FILE_SET CXX_MODULES FILES src/table.cppm src/other.cppm PRIVATE src/table.cpp src/plain.cpp)\n"
            + "foreach(name table other)\n  add_executable(${name} tests/${name}.cpp)\n  target_link_libraries(${name} PRIVATE calc)\n  add_test(NAME ${name} COMMAND ${name})\nendforeach()\n");
        temp.WriteFile("src/table.cppm", "export module table;\nexport int table(int value);\n");
        temp.WriteFile("src/table.cpp", "module table;\nint table(int value) { return value; }\n");
        temp.WriteFile("src/other.cppm", "export module other;\nexport int other() { return 1; }\n");
        temp.WriteFile("src/plain.cpp", "int plain() { return 1; }\n");
        temp.WriteFile("tests/table.cpp", "import table;\nint plain();\nint main() { return table(1) == plain() ? 0 : 1; }\n");
        temp.WriteFile("tests/other.cpp", "import other;\nint main() { return other() == 1 ? 0 : 1; }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a calculator of modules", token);

        try
        {
            var built = await CliRunner.RunAsync(["build", "-C", temp.Path], token);

            if (built.ExitCode != HarnessExit.Success && Directory.EnumerateFiles(temp.Path, "configure.log", SearchOption.AllDirectories).Any(log => File.ReadAllText(log).Contains("does not provide a way to discover the import graph", StringComparison.Ordinal)))
            {
                BuildTools.Lacks($"CMake builds no modules with this machine's '{compiler}'.", couldHold: false);
            }

            Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);

            await RunsAsync("other", "src/other.cppm", "export module other;\nexport int other() { return 2 - 1; }\n");
            await RunsAsync("table", "src/table.cpp", "module table;\nint table(int value) { return value + 1 - 1; }\n");
            await RunsAsync("table", "src/plain.cpp", "int plain() { return 2 - 1; }\n");
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }

        async Task RunsAsync(string test, string file, string text)
        {
            temp.WriteFile(file, text);

            var ran = await CliRunner.RunAsync(["test", "--affected", "HEAD", "--json", "-C", temp.Path], token);

            Assert.True(ran.ExitCode == HarnessExit.Success, ran.StandardError + ran.StandardOutput);

            using var said = JsonDocument.Parse(ran.StandardOutput);
            var chose = Assert.Single(said.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("affected");

            // With no clang, or none whose program is beside its library, every test runs for that alone.
            if (clang is null)
            {
                RunsAllForNoClang(chose, unserved);
            }
            else if (compiler == "cl" || !File.Exists(clang.Program))
            {
                Assert.True(chose.GetProperty("whole").GetBoolean(), $"{file}: {chose.GetRawText()}");
                Assert.Contains(compiler == "cl" ? "could not be made: its build is Visual Studio's" : "is not installed", chose.GetProperty("wholeBecause").GetString()!, StringComparison.Ordinal);
            }
            else
            {
                Assert.False(chose.GetProperty("whole").GetBoolean(), $"{file}: {chose.GetRawText()}");
                Assert.True(chose.GetProperty("units").EnumerateArray().Select(unit => unit.GetProperty("name").GetString()).SequenceEqual([test]), $"{file}: {chose.GetRawText()}");
            }

            await harness.CommitAllAsync(temp.Path, $"changes {file}", token);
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
                RunsAllForNoClang(chose, unserved);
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
                RunsAllForNoClang(app, unserved);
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
                RunsAllForNoClang(chose, unserved);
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
