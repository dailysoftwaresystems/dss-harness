using Xunit.Sdk;

namespace DssHarness.Tests;

/// <summary>
/// A test that really builds, on a machine lacking what it needs: skipped, naming what is lacked - and failed where the
/// machine says it is meant to hold every build tool, as the continuous integration runners do.
/// </summary>
public sealed class BuildToolsTests
{
    /// <summary>A machine that holds every program goes on, whatever it says of itself.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    public void AMachineHoldingEveryProgram_GoesOn(string? required)
        => BuildTools.Need(program => "/usr/bin/" + program, _ => required, "a real build", "cmake", "ninja");

    /// <summary>A machine lacking one skips the test, naming each it lacks and no other.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AMachineLackingAProgram_SkipsTheTest_NamingWhatItLacks(string? required)
    {
        var skipped = Raised(() => BuildTools.Need(
            program => program == "cmake" ? "/usr/bin/cmake" : null,
            name => name == BuildTools.RequiredVariable ? required : "1",
            "a real build",
            "cmake",
            "ninja",
            "cc"));

        Assert.EndsWith("This machine lacks ninja, cc, which a real build needs.", Skip(skipped).Message, StringComparison.Ordinal);
    }

    /// <summary>A machine that says it is meant to hold them fails the test instead: there a skip would be green for good.</summary>
    [Fact]
    public void AMachineMeantToHoldThem_FailsTheTest_NamingWhatItLacksAndWhatSaysSo()
    {
        var failed = Raised(() => BuildTools.Need(
            _ => null,
            name => name == BuildTools.RequiredVariable ? "1" : null,
            "a real build",
            "ninja"));

        Assert.Equal(
            "This machine lacks ninja, which a real build needs. DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS is set, which says this machine "
            + "is meant to hold every build tool: install what it lacks, or unset it.",
            Failure(failed).Message);
    }

    /// <summary>
    /// An isolation that proves nothing is wanting on Linux and on macOS, which a machine could be made to hold; on a Windows
    /// that has MXC's container, and does not run a program in it, it is what that Windows is.
    /// </summary>
    [Fact]
    public void AnIsolationThatProvesNothing_IsWanting_ButWhereWindowsHasTheContainer()
        => Assert.Equal(
            (true, false),
            (RealIsolation.CouldProve(windows: null), RealIsolation.CouldProve(new Core.Platform.WindowsContainerSupport("1.3.0", null), server: false, "26300", "9550")));

    /// <summary>
    /// A Windows without MXC's container is wanting it only where its build can hold it: a server's never can, though its build
    /// is numbered as Windows 11's, and one that does not say its build is taken for one that can.
    /// </summary>
    [Theory]
    [InlineData(false, "26100", "9278", true)]
    [InlineData(false, "26100", "9277", false)]
    [InlineData(false, "26200", "9278", true)]
    [InlineData(false, "26300", "9549", false)]
    [InlineData(false, "26300", "9550", true)]
    [InlineData(false, "27000", "1", true)]
    [InlineData(false, "22631", "9999", false)]
    [InlineData(true, "26100", "34034", false)]
    [InlineData(false, null, null, true)]
    public void AWindowsWithoutTheContainer_IsWantingIt_OnlyWhereItsBuildCanHoldIt(bool server, string? build, string? revision, bool wanting)
        => Assert.Equal(wanting, RealIsolation.CouldProve(Core.Platform.WindowsContainerSupport.None("this Windows has none"), server, build, revision));

    /// <summary>
    /// What a machine of its kind could never hold - Visual Studio, anywhere but Windows - is skipped whatever the
    /// machine says of itself; what it could hold is failed for where it says it is meant to.
    /// </summary>
    [Fact]
    public void WhatAMachineCouldNeverHold_IsSkipped_WhateverItSaysOfItself()
    {
        const string Lacked = "This machine has no Visual Studio with the C++ build tools.";

        var elsewhere = Raised(() => BuildTools.Lacks(_ => "1", Lacked, couldHold: false));
        var here = Raised(() => BuildTools.Lacks(_ => "1", Lacked));
        var unsaid = Raised(() => BuildTools.Lacks(_ => null, Lacked));

        Assert.EndsWith(Lacked, Skip(elsewhere).Message, StringComparison.Ordinal);
        Assert.StartsWith(Lacked + " DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS is set", Failure(here).Message, StringComparison.Ordinal);
        Assert.EndsWith(Lacked, Skip(unsaid).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a machine lacks of a test runner is told by a variable of its own: one that says it holds every build tool is
    /// not one that holds every test runner, and is skipped still.
    /// </summary>
    [Fact]
    public void AMachineMeantToHoldTheTestRunners_FailsATestThatLacksOne_AndNoOtherDoes()
    {
        const string Lacked = "This machine lacks a runner.";

        var meant = Raised(() => BuildTools.LacksRunner(name => name == BuildTools.RunnersVariable ? "1" : null, Lacked));
        var other = Raised(() => BuildTools.LacksRunner(name => name == BuildTools.RequiredVariable ? "1" : null, Lacked));

        Assert.Equal(
            Lacked + " DSSHARNESS_TESTS_REQUIRE_TEST_RUNNERS is set, which says this machine is meant to hold every test runner: "
            + "install what it lacks, or unset it.",
            Failure(meant).Message);
        Assert.EndsWith(Lacked, Skip(other).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A test's restore fetches packages only where the machine has declared that tools must be there. A project the .NET
    /// SDK restores fetches where the machine is meant to hold every build tool or every test runner, either alone; one a
    /// test runner installs, as npm does a JavaScript project, only where it is meant to hold every test runner - a machine
    /// that holds every build tool does not hold npm - and nowhere else: a developer's machine fetches nothing.
    /// </summary>
    /// <param name="buildTools">What says the machine is meant to hold every build tool.</param>
    /// <param name="runners">What says it is meant to hold every test runner.</param>
    /// <param name="aRunnerInstalls">Whether a test runner installs the project.</param>
    /// <param name="fetches">Whether the restore may then fetch.</param>
    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("1", null, false, true)]
    [InlineData(null, "1", false, true)]
    [InlineData("1", "1", false, true)]
    [InlineData("1", null, true, false)]
    [InlineData(null, "1", true, true)]
    [InlineData("1", "1", true, true)]
    public void ATestsRestore_FetchesOnlyWhereTheMachineSaysToolsMustBeThere(string? buildTools, string? runners, bool aRunnerInstalls, bool fetches)
        => Assert.Equal(
            fetches,
            BuildTools.MayFetch(
                name => name == BuildTools.RequiredVariable ? buildTools : name == BuildTools.RunnersVariable ? runners : null,
                aRunnerInstalls));

    /// <summary>
    /// A test whose restore failed is skipped where the restore could take only what the machine keeps, and fails where the
    /// machine says, by either variable, that it may fetch: a package source that failed there is no package the machine lacks,
    /// and a skip would be green.
    /// </summary>
    /// <param name="buildTools">What says the machine is meant to hold every build tool.</param>
    /// <param name="runners">What says it is meant to hold every test runner.</param>
    /// <param name="saying">The variable the failure names; null where the test is skipped.</param>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("", "", null)]
    [InlineData("1", null, "DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS")]
    [InlineData(null, "1", "DSSHARNESS_TESTS_REQUIRE_TEST_RUNNERS")]
    [InlineData("1", "1", "DSSHARNESS_TESTS_REQUIRE_TEST_RUNNERS")]
    public void AFailedRestore_FailsTheTest_WhereItMayFetch_AndSkipsItElsewhere(string? buildTools, string? runners, string? saying)
    {
        const string Lacked = "This machine could not restore xunit 2.9.3.";

        var raised = Raised(() => BuildTools.LacksPackages(
            name => name == BuildTools.RequiredVariable ? buildTools : name == BuildTools.RunnersVariable ? runners : null,
            Lacked));

        if (saying is null)
        {
            Assert.EndsWith(Lacked, Skip(raised).Message, StringComparison.Ordinal);
            return;
        }

        Assert.Equal($"{Lacked} {saying} is set, which says a test's restore may fetch packages on this machine.", Failure(raised).Message);
    }

    /// <summary>
    /// The suite runs, on one runner at least, where every test runner whose tests the harness splits is meant to be held,
    /// by the very variable the suite reads: the runner they are installed on, and no other.
    /// </summary>
    [Fact]
    public void OneRunner_IsSaidToHoldEveryTestRunner_AndThereTheyAreInstalled()
    {
        const string Where = "matrix.os == 'ubuntu-latest'";

        Assert.Contains($"{BuildTools.RunnersVariable}: ${{{{ {Where} && '1' || '' }}}}", WorkflowFiles.StepNamed("test.yml", "Test"));
        Assert.Contains($"if: {Where}", WorkflowFiles.StepNamed("test.yml", "Test runners"));
        Assert.Contains(WorkflowFiles.StepNamed("test.yml", "Deal"), line => line.StartsWith("ubuntu-latest ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A machine whose image is said to hold a clang that is served fails the test where the tool finds none, with the tool's own words; one of which that is not said - whatever build
    /// tools it holds - goes on, as does one that serves.
    /// </summary>
    [Fact]
    public void AnImageMeantToHoldAClang_FailsWhereNoneIsServed_AndNoOtherDoes()
    {
        const string Unserved = "it is too old: it says it is 'clang version 18.1.3'";

        var meant = Raised(() => BuildTools.NeedClang(name => name == BuildTools.ClangVariable ? "1" : null, Unserved));

        Assert.StartsWith($"{Unserved}. {BuildTools.ClangVariable} is set, ", Failure(meant).Message, StringComparison.Ordinal);
        BuildTools.NeedClang(name => name == BuildTools.ClangVariable ? null : "1", Unserved);
        BuildTools.NeedClang(_ => "1", null);
    }

    /// <summary>Every image the suite runs on is said to hold a clang that is served, but the two whose own are too old, each of which the suite still runs on.</summary>
    [Fact]
    public void EveryImageButTwo_IsSaidToHoldAClangThatIsServed()
    {
        string[] old = ["ubuntu-24.04-arm", "macos-15-intel"];

        Assert.Contains($"{BuildTools.ClangVariable}: ${{{{ {string.Join(" && ", old.Select(os => $"matrix.os != '{os}'"))} && '1' || '' }}}}", WorkflowFiles.StepNamed("test.yml", "Test"));
        Assert.All(old, os => Assert.Contains(WorkflowFiles.StepNamed("test.yml", "Deal"), line => line.StartsWith($"{os} ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Linux and Windows on x86_64 are given mypy and pytest, by the variable the suite reads: each package at one version for both,
    /// held to a checksum - a compiled one's to each system's own -, its installer told to take none that is not. What only Windows needs is named as Windows'.
    /// </summary>
    [Fact]
    public void LinuxAndWindows_AreGivenPythonsCheckers_EachHeldToItsChecksum()
    {
        const string Where = "if: matrix.os == 'ubuntu-latest' || matrix.os == 'windows-latest'";
        var step = WorkflowFiles.StepNamed("test.yml", "Python's checkers");
        var runners = WorkflowFiles.StepNamed("test.yml", "Test runners");
        var test = WorkflowFiles.Job("test.yml", WorkflowFiles.Shards).ToList();
        var packages = File.ReadAllLines(Path.Combine(Prose.RepositoryRoot(), ".github", "test-runners", "python.txt")).Where(line => !line.StartsWith('#')).ToList();

        Assert.All(["Python", "Python's checkers"], name => Assert.Contains(Where, WorkflowFiles.StepNamed("test.yml", name)));
        Assert.Contains(WorkflowFiles.StepNamed("test.yml", "Deal"), line => line.StartsWith("windows-latest ", StringComparison.Ordinal));
        Assert.InRange(test.IndexOf("- name: Python's checkers"), test.IndexOf("- name: Python"), test.IndexOf("- name: Test"));
        Assert.Contains("\"$python\" -m pip install --require-hashes --only-binary :all: --no-deps --requirement .github/test-runners/python.txt", step);
        Assert.Contains($"echo \"{PythonTools.Variable}=$python\" >> \"$GITHUB_ENV\"", step);
        Assert.All(new[] { ShardProjects.DoctestVariable, ShardProjects.BoostVariable }, name => Assert.Contains($"echo \"{name}=$runners/headers\" >> \"$GITHUB_ENV\"", runners));
        Assert.All(packages, line => Assert.Matches("^[a-z_]+==[0-9.]+( ; sys_platform == \"win32\")?( --hash=sha256:[0-9a-f]{64}){1,2}$", line));
        Assert.Equal(["ast_serialize", "librt", "mypy"], packages.Where(line => line.Split("--hash=").Length == 3).Select(line => line.Split('=')[0]));
        Assert.Equal(["colorama"], packages.Where(line => line.Contains("win32", StringComparison.Ordinal)).Select(line => line.Split('=')[0]));
        Assert.Equal(["mypy", "pytest"], packages.Select(line => line.Split('=')[0]).Where(name => name is "mypy" or "pytest"));
    }

    /// <summary>
    /// A machine that names an interpreter or a folder of pyright is meant to hold them: one that lacks the module, the package or its Node.js fails the test
    /// that needs it, never skipping it green; one that names none fails nothing here.
    /// </summary>
    [Fact]
    public void AMachineThatNamesPythonsCheckers_FailsATestThatLacksOne_AndNoOtherDoes()
    {
        using var temp = new TempDirectory();

        Assert.StartsWith("DSSHARNESS_TESTS_PYTHON names 'here/python', which has no mypy.", Failure(Raised(() => PythonTools.NamedHolds("here/python", "mypy"))).Message, StringComparison.Ordinal);
        Assert.StartsWith($"DSSHARNESS_TESTS_PYRIGHT names '{temp.Path}', which holds no pyright.", Failure(Raised(() => PythonTools.HoldsPyright(temp.Path, "node"))).Message, StringComparison.Ordinal);

        temp.WriteFile("node_modules/pyright/package.json", "{}");
        Assert.StartsWith($"DSSHARNESS_TESTS_PYRIGHT names '{temp.Path}', and this machine has no Node.js", Failure(Raised(() => PythonTools.HoldsPyright(temp.Path, node: null))).Message, StringComparison.Ordinal);
        PythonTools.HoldsPyright(temp.Path, "node");
        PythonTools.HoldsPyright(folder: null, node: null);
        PythonTools.NamedHolds(string.Empty, "mypy");
    }

    /// <summary>
    /// The runner of the test runners fetches Pest's packages by the lock its test installs them from, into Composer's cache, in a step that alone holds the job's token: no script and no plugin of theirs runs.
    /// </summary>
    [Fact]
    public void TheRunnerOfTheTestRunners_FetchesPestsPackages_ByTheTestsOwnLock()
    {
        var step = WorkflowFiles.StepNamed("test.yml", "Pest's packages");

        Assert.Contains("if: matrix.os == 'ubuntu-latest'", step);
        Assert.Contains("cp tests/*/fixtures/shards/pest/composer.json tests/*/fixtures/shards/pest/composer.lock \"$RUNNER_TEMP/pest\"", step);
        Assert.Contains("composer install --working-dir \"$RUNNER_TEMP/pest\" --no-scripts --no-plugins --no-interaction --no-progress", step);
        Assert.Single(WorkflowFiles.Job("test.yml", WorkflowFiles.Shards), line => line.Contains("COMPOSER_AUTH", StringComparison.Ordinal));
    }

    /// <summary>
    /// Linux and Windows on x86_64 are given pyright and TypeScript's two compilers, the one of 7 with that system's own program of the same
    /// release, and Linux Vue with its tools, by the variables the suite reads: each is set whatever was laid out, and the tests of a
    /// compiler whose variable names none fail, on Windows too, which holds not every test runner.
    /// </summary>
    [Fact]
    public void LinuxAndWindows_AreGivenTypeScriptsCompilers_AndSaySo()
    {
        var step = WorkflowFiles.StepNamed("test.yml", "Packages of npm");
        var packages = File.ReadAllLines(Path.Combine(Prose.RepositoryRoot(), ".github", "test-runners", "npm.txt")).Where(line => !line.StartsWith('#')).ToList();
        var others = packages.Where(line => !line.Contains(" vue", StringComparison.Ordinal)).ToList();

        Assert.Contains("if: matrix.os == 'ubuntu-latest' || matrix.os == 'windows-latest'", step);
        Assert.All(packages, line => Assert.Matches("^(both|Linux|Windows) [a-z0-9@/-]+ [0-9.]+ [0-9a-f]{128} [a-z0-9-]+$", line));
        Assert.Equal(
            ["both pyright pyright", "both typescript typescript-6", "both typescript typescript-7", "Linux @typescript/typescript-linux-x64 typescript-7", "Windows @typescript/typescript-win32-x64 typescript-7"],
            others.Select(line => line.Split(' ')).Select(said => $"{said[0]} {said[1]} {said[4]}"));
        Assert.Contains(step, line => line.Contains("\"$GITHUB_WORKSPACE/.github/test-runners/npm.txt\"", StringComparison.Ordinal));
        Assert.Single(packages.Where(line => line.EndsWith(" typescript-7", StringComparison.Ordinal)).Select(line => line.Split(' ')[2]).Distinct(StringComparer.Ordinal));
        Assert.Contains("if [ \"$RUNNER_OS\" = Linux ]; then", step);
        Assert.Contains($"echo \"{PythonTools.PyrightVariable}=$at/pyright\" >> \"$GITHUB_ENV\"", step);
        Assert.Contains("echo \"DSSHARNESS_TYPESCRIPT_6=$at/typescript-6/node_modules\" >> \"$GITHUB_ENV\"", step);
        Assert.Contains("echo \"DSSHARNESS_TYPESCRIPT_7=$at/typescript-7/node_modules\" >> \"$GITHUB_ENV\"", step);

        // Vue, the tools that read its components and the TypeScript they run in; and what mounts one in a test, with its types.
        var vue = packages.Except(others).Select(line => line.Split(' ')).ToList();
        Assert.All(vue, said => Assert.Equal("Linux", said[0]));
        Assert.Superset(new HashSet<string>(["vue vue", "@vue/language-core vue", "typescript vue", "@vue/test-utils vue-test-utils"]), vue.Select(said => $"{said[1]} {said[4]}").ToHashSet(StringComparer.Ordinal));
        Assert.Equal(packages.Count, packages.Select(line => line.Split(' ')).Select(said => $"{said[0]} {said[1]} {said[4]}").Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("echo \"DSSHARNESS_VUE=$at/vue/node_modules\"", step);
        Assert.Contains("echo \"DSSHARNESS_VUE_TEST_UTILS=$at/vue-test-utils/node_modules\"", step);
    }

    /// <summary>
    /// One Windows runner the suite is dealt to and one Linux one, and no other, are given a real libclang, by the variable the suite reads: a release
    /// of LLVM's own held to its checksum before anything of it is unpacked, as each program the workflow downloads is, and Ubuntu's own package.
    /// </summary>
    [Fact]
    public void AWindowsAndALinuxRunner_AreGivenALibclang_AndEveryDownloadIsHeldToItsChecksum()
    {
        var step = WorkflowFiles.StepNamed("test.yml", "libclang").ToList();
        var test = WorkflowFiles.Job("test.yml", WorkflowFiles.Shards).ToList();

        Assert.Contains("if: matrix.os == 'windows-latest'", step);
        Assert.Contains(WorkflowFiles.StepNamed("test.yml", "Deal"), line => line.StartsWith("windows-latest ", StringComparison.Ordinal));
        Assert.Contains("echo \"DSSHARNESS_TESTS_LIBCLANG=$(cygpath -w \"$PWD/bin/libclang.dll\")\" >> \"$GITHUB_ENV\"", step);
        Assert.InRange(step.FindIndex(line => line.EndsWith("| sha256sum --check", StringComparison.Ordinal)), 0, step.FindIndex(line => line.StartsWith("zstd -dc ", StringComparison.Ordinal)));
        Assert.InRange(test.IndexOf("- name: libclang"), 0, test.IndexOf("- name: Test"));

        var ubuntus = WorkflowFiles.StepNamed("test.yml", "Ubuntu's libclang").ToList();

        Assert.Contains("if: matrix.os == 'ubuntu-latest'", ubuntus);
        Assert.Contains("echo \"DSSHARNESS_TESTS_LIBCLANG=/usr/lib/llvm-$LLVM/lib/libclang-$LLVM.so.1\" >> \"$GITHUB_ENV\"", ubuntus);
        Assert.InRange(test.IndexOf("- name: Ubuntu's libclang"), test.IndexOf("- name: Test runners"), test.IndexOf("- name: Test"));
        Assert.Equal(2, test.Count(line => line.Contains("DSSHARNESS_TESTS_LIBCLANG=", StringComparison.Ordinal)));

        // A download of several lines is one that names its file, then its address, then the check of its checksum.
        var downloads = Enumerable.Range(0, test.Count).Where(line => test[line].StartsWith("curl ", StringComparison.Ordinal)).ToList();
        Assert.Equal(6, downloads.Count);
        Assert.All(downloads, line => Assert.Matches(@"\| sha(256|512)sum --check$", test[test[line].EndsWith('\\') ? line + 2 : line + 1]));
    }

    /// <summary>
    /// Each workflow that runs this suite says its runner is meant to hold every build tool, by the very variable the
    /// suite reads, on the very step that runs it in the job that runs its tests: spelt otherwise there, or set on
    /// another step, every real build would again be skipped green on a runner that lost a tool - which is all the
    /// variable is for. A job that only lists the suite - the matrix's deal - runs none of its tests.
    /// </summary>
    [Theory]
    [InlineData("test.yml", WorkflowFiles.Shards)]
    public void EachWorkflowRunningThisSuite_SaysItsRunnerHoldsEveryBuildTool(string workflow, string job)
    {
        var step = WorkflowFiles.StepRunning(workflow, typeof(WorkflowFiles).Assembly.GetName().Name!, job).ToList();

        // Among the step's own variables: after its env key, and before what it runs.
        var env = step.IndexOf("env:");
        var run = step.FindIndex(line => line.StartsWith("run:", StringComparison.Ordinal));

        Assert.InRange(env, 0, run - 1);
        Assert.Contains($"{BuildTools.RequiredVariable}: \"1\"", step[(env + 1)..run]);
    }

    /// <summary>
    /// What <paramref name="act"/> raises, a skip among it: the framework's own recorder hands a skip on, since a test
    /// raising one is skipped, and here the skip is what is asked about.
    /// </summary>
    private static Exception? Raised(Action act)
    {
        try
        {
            act();
            return null;
        }
        catch (Exception ex) when (ex is XunitException)
        {
            return ex;
        }
    }

    /// <summary><paramref name="raised"/>, which a test raises to be skipped.</summary>
    private static SkipException Skip(Exception? raised) => Assert.IsType<SkipException>(raised);

    /// <summary><paramref name="raised"/>, which fails a test: an assertion's, and no skip.</summary>
    private static XunitException Failure(Exception? raised)
    {
        Assert.IsNotType<SkipException>(raised);

        return Assert.IsAssignableFrom<XunitException>(raised);
    }
}
