using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>Which programs an action file is allowed to start, decided before anything runs.</summary>
public sealed class ActionToolPolicyTests
{
    private static readonly HarnessConfig Config = new()
    {
        Tools =
        [
            new ToolConfig { Name = "cmake" },
            new ToolConfig { Name = "dotnet" },
        ],
    };

    /// <summary>
    /// A declared tool is told by the exact reading of the program a step starts by its name on the system it runs on, the
    /// tool's name read alike (ProgramTable.Starts): on Windows in any case, an end a step's start reaches a program by
    /// folded away (.exe, .com, .cmd, .bat - never .ps1 or .dll, which start nothing), its trailing dots and spaces gone; on
    /// Linux and macOS the file's name as written, compared as that system compares names;
    /// an '@' before it, which nothing that starts a step takes off, another name everywhere - and any other ending a name of
    /// its own, so a script named after the tool is no tool. Red where the policy reads a name by the heavy reading's
    /// cautious folds (an '@' taken off, a Windows spelling folded on every system), or by a reading of its own.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, "cmake", "cmake", true)]
    [InlineData(PlatformId.Windows, "CMake", "cmake", true)]
    [InlineData(PlatformId.Windows, "cmake.exe", "cmake", true)]
    [InlineData(PlatformId.Windows, "CMAKE.CMD", "cmake", true)]
    [InlineData(PlatformId.Windows, "cmake.exe. ", "cmake", true)]
    [InlineData(PlatformId.Windows, "cmake.exe.", "cmake", true)]
    [InlineData(PlatformId.Windows, "cmake.ps1", "cmake", false)]
    [InlineData(PlatformId.Windows, "cmake.dll", "cmake", false)]
    [InlineData(PlatformId.Windows, "ninja", "ninja.exe", true)]
    [InlineData(PlatformId.Windows, "Ninja.Exe", "ninja.exe", true)]
    [InlineData(PlatformId.Windows, "@cmake", "cmake", false)]
    [InlineData(PlatformId.Windows, "cmake.sh", "cmake", false)]
    [InlineData(PlatformId.Windows, "dotnet.py", "dotnet", false)]
    [InlineData(PlatformId.Linux, "cmake", "cmake", true)]
    [InlineData(PlatformId.Linux, "@cmake", "cmake", false)]
    [InlineData(PlatformId.Linux, "cmake.", "cmake", false)]
    [InlineData(PlatformId.Linux, "cmake:x", "cmake", false)]
    [InlineData(PlatformId.Linux, "cmake.exe", "cmake", false)]
    [InlineData(PlatformId.Linux, "CMake", "cmake", false)]
    [InlineData(PlatformId.Linux, "ninja", "ninja.exe", false)]
    [InlineData(PlatformId.Linux, "ninja.exe", "ninja.exe", true)]
    [InlineData(PlatformId.MacOs, "CMake", "cmake", true)]
    [InlineData(PlatformId.MacOs, "@cmake", "cmake", false)]
    [InlineData(PlatformId.MacOs, "cmake. ", "cmake", false)]
    [InlineData(PlatformId.MacOs, "cmake.sh", "cmake", false)]
    public void Classify_AllowsADeclaredTool_ByTheNameItsStepStartsOnItsSystem(PlatformId system, string program, string tool, bool declared)
    {
        var policy = new ActionToolPolicy(HostDoubles.Platform(system));

        Assert.Equal(
            declared ? ProgramAllowance.DeclaredTool : ProgramAllowance.Undeclared,
            policy.Classify(program, [new ToolConfig { Name = tool }], Root));
    }

    [Fact]
    public void Classify_AllowsAProgramTheRepositoryShips()
    {
        var policy = new ActionToolPolicy(new HostPlatform());

        // Not required to exist: the program a later step runs is usually one an earlier step built.
        Assert.Equal(ProgramAllowance.RepositoryPath, policy.Classify("build/bin/corpus", Config.Tools, Root));
        Assert.Equal(ProgramAllowance.RepositoryPath, policy.Classify("./tools/generate", Config.Tools, Root));
        Assert.Equal(
            ProgramAllowance.RepositoryPath,
            policy.Classify(Path.Combine(Root, "tools", "generate"), Config.Tools, Root));
    }

    [Fact]
    public void Classify_RefusesAPathThatLeavesTheRepository()
    {
        var policy = new ActionToolPolicy(new HostPlatform());

        Assert.Equal(ProgramAllowance.Undeclared, policy.Classify("../elsewhere/tool", Config.Tools, Root));
        Assert.Equal(ProgramAllowance.Undeclared, policy.Classify("build/../../tool", Config.Tools, Root));
    }

    [Fact]
    public void Classify_RefusesAnUndeclaredBareProgram()
    {
        var policy = new ActionToolPolicy(new HostPlatform());

        Assert.Equal(ProgramAllowance.Undeclared, policy.Classify("ninja", Config.Tools, Root));
    }

    [Fact]
    public void Enforce_RefusesBeforeAnythingRuns_NamingEveryUndeclaredProgram()
    {
        var action = Parse("""
            steps:
              - name: build
                run:
                  - [cmake, --build, build]
                  - [ninja, -C, build]
              - name: publish
                run: [[curl, 'https://example.invalid']]
            """);

        var exception = Assert.Throws<HarnessException>(
            () => new ActionToolPolicy(new HostPlatform()).Enforce(action, Config, Root, AsWritten(action)));

        // A policy refusal, not a malformed file: the file is well formed and says something it
        // may not do.
        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
        Assert.Contains("names 2 program(s) that may not run", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'ninja' is not declared under 'tools'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'curl' is not declared under 'tools'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("declared: 'cmake', 'dotnet'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Enforce_AcceptsAFileThatOnlyStartsDeclaredToolsAndRepositoryPrograms()
    {
        var action = Parse("""
            steps:
              - name: build
                run:
                  - [cmake, --build, build]
                  - [build/bin/corpus, --self-check]
            """);

        new ActionToolPolicy(new HostPlatform()).Enforce(action, Config, Root, AsWritten(action));

        Assert.Empty(new ActionToolPolicy(new HostPlatform()).Problems(action, Config, Root, AsWritten(action)));
    }

    [Fact]
    public void Problems_PointAtTheLineThatNamedTheProgram()
    {
        var action = Parse("""
            steps:
              - name: build
                run:
                  - [cmake, --build, build]
                  - [ninja, -C, build]
            """);

        var problem = Assert.Single(new ActionToolPolicy(new HostPlatform()).Problems(action, Config, Root, AsWritten(action)));

        Assert.StartsWith("line 5:", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relative program is read from the directory its step runs in, as the run reads it: from
    /// 'engine', '../bin/tool' is the repository's own, and from the tree root it leaves the repository.
    /// </summary>
    [Fact]
    public void Problems_ReadARelativeProgram_FromTheDirectoryItsStepRunsIn()
    {
        var policy = new ActionToolPolicy(new HostPlatform());

        var fromEngine = Parse("""
            steps:
              - name: probe
                workingDirectory: engine
                run:
                  - [../bin/tool]
            """);

        var fromRoot = Parse("""
            steps:
              - name: probe
                run:
                  - [../bin/tool]
            """);

        Assert.Empty(policy.Problems(fromEngine, Config, Root, AsWritten(fromEngine)));
        Assert.Single(policy.Problems(fromRoot, Config, Root, AsWritten(fromRoot)));
        Assert.Equal(ProgramAllowance.Undeclared, policy.Classify("../../tool", Config.Tools, Root, "engine"));
    }

    /// <summary>
    /// A program relative to a drive - 'C:tool' on Windows - is read as the run starts it: from the
    /// directory its step runs in, on that drive, never from wherever this process happens to be on it.
    /// </summary>
    [Fact]
    public void Classify_ReadsADriveRelativeProgram_AsTheRunStartsIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a path relative to a drive.");

        var policy = new ActionToolPolicy(new HostPlatform());

        Assert.Equal(ProgramAllowance.RepositoryPath, policy.Classify($"{Root[..2]}tool", Config.Tools, Root, "engine"));
    }

    /// <summary>
    /// A refusal says what a line was read as only where the file does not say it: an absolute
    /// program outside the repository is quoted as written, with no '../../usr/bin' beside it.
    /// </summary>
    [Fact]
    public void AnAbsoluteProgramOutsideTheRepository_IsQuotedAsWritten()
    {
        var outside = OperatingSystem.IsWindows() ? @"C:\Windows\System32\curl.exe" : "/usr/bin/curl";
        var action = Parse($"""
            steps:
              - name: fetch
                run:
                  - ['{outside}', --version]
            """);

        var problem = Assert.Single(new ActionToolPolicy(new HostPlatform()).Problems(action, Config, Root, AsWritten(action)));

        Assert.Contains($"'{outside}' is not declared under 'tools'", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("read as", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relative program read from a directory other than the repository's own says where it was
    /// read from: '../elsewhere/tool' says why a './tool' is not inside the repository.
    /// </summary>
    [Fact]
    public void ARelativeProgramReadFromElsewhere_SaysWhereItWasRead()
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "harness-policy-elsewhere");
        var action = Parse("""
            steps:
              - name: fetch
                run:
                  - [./tool]
            """);

        var problem = Assert.Single(new ActionToolPolicy(new HostPlatform()).Problems(
            action,
            Config,
            Root,
            (_, command) => (ProcessRunner.Anchored(command.Program, elsewhere), elsewhere)));

        Assert.Contains("'./tool' (read as '../harness-policy-elsewhere/tool')", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// Writing a refusal never becomes an error of its own: a line filled in with what no path can
    /// hold is still refused, and said as it was filled in.
    /// </summary>
    [Fact]
    public void ALineFilledInWithWhatNoPathCanHold_IsStillRefused_NotRaised()
    {
        var action = Parse("""
            steps:
              - name: fetch
                run:
                  - ['{dir}/tool']
            """);

        var problem = Assert.Single(new ActionToolPolicy(new HostPlatform()).Problems(
            action,
            Config,
            Root,
            (_, _) => ("/sub\0dir/tool", Root)));

        Assert.Contains("(read as '/sub\0dir/tool') is not declared under 'tools'", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a line was filled in with is masked before anything is made of it: a secret holding a
    /// separator, made into a path first, is no longer the text a mask finds.
    /// </summary>
    [Fact]
    public void WhatALineWasReadAs_IsMaskedBeforeItIsMadeIntoAPath()
    {
        const string Secret = @"s3cr\t";
        var outside = Path.Combine(Path.GetTempPath(), "harness-policy-elsewhere", Secret, "tool");
        var action = Parse("""
            steps:
              - name: fetch
                run:
                  - ['{dir}/tool']
            """);

        var problem = Assert.Single(new ActionToolPolicy(new HostPlatform()).Problems(
            action,
            Config,
            Root,
            (_, _) => (outside, Root),
            text => text.Replace(Secret, "***", StringComparison.Ordinal)));

        Assert.Contains("(read as '", problem, StringComparison.Ordinal);
        Assert.Contains("***", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cr", problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A line written as the name of one of the leg's compilers alone starts what the leg's build identified and built
    /// with, wherever on the machine that is, declared under 'tools' or not: its third allowance. One run line then
    /// starts gcc on one leg and cl on another.
    /// </summary>
    [Theory]
    [InlineData("{compiler_C}")]
    [InlineData("{compiler_CXX}")]
    public void ALineWrittenAsTheLegsCompilerAlone_MayStartIt_WhereverItIs(string name)
    {
        var compiler = Path.Combine(Path.GetTempPath(), "harness-policy-elsewhere", "bin", "cc");
        var policy = new ActionToolPolicy(new HostPlatform());
        var action = Parse($$"""
            steps:
              - name: census
                run:
                  - ['{{name}}', -dumpversion]
            """);

        var command = Assert.Single(Assert.Single(action.Steps).Commands);

        Assert.Equal(ProgramAllowance.LegCompiler, policy.Classify(command, (compiler, Root), Config.Tools, Root));
        Assert.Empty(policy.Problems(action, Config, Root, (_, _) => (compiler, Root)));

        policy.Enforce(action, new HarnessConfig(), Root, (_, _) => (compiler, Root));
    }

    /// <summary>
    /// Only the name alone: a line whose program is a compiler's name with anything beside it starts another program,
    /// and one filled in with the compiler's path from an input or a value is a path like any other - each judged as
    /// what it starts, and refused where that is neither declared nor the repository's.
    /// </summary>
    [Theory]
    [InlineData("{compiler_C}.exe")]
    [InlineData("{compiler_C}/../other")]
    [InlineData("{cc}")]
    [InlineData("{{compiler_C}}")]
    public void ALineThatIsMoreThanTheCompilersName_IsJudgedAsWhatItStarts(string program)
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "harness-policy-elsewhere", "bin", "cc");
        var policy = new ActionToolPolicy(new HostPlatform());
        var action = Parse($$"""
            steps:
              - name: census
                run:
                  - ['{{program}}', -dumpversion]
            """);

        var command = Assert.Single(Assert.Single(action.Steps).Commands);

        Assert.Equal(ProgramAllowance.Undeclared, policy.Classify(command, (elsewhere, Root), Config.Tools, Root));
        Assert.Contains("is not declared under 'tools' and is not a path inside the repository", Assert.Single(policy.Problems(action, Config, Root, (_, _) => (elsewhere, Root))), StringComparison.Ordinal);

        // And as what it starts where that may run: a declared tool, whatever the line was written as.
        Assert.Equal(ProgramAllowance.DeclaredTool, policy.Classify(command, ("cmake", Root), Config.Tools, Root));
    }

    private static string Root => Path.Combine(Path.GetTempPath(), "harness-policy-root");

    /// <summary>
    /// Each line as written, from its step's directory under <see cref="Root"/>: how the run reads a
    /// line that names no placeholder.
    /// </summary>
    private static Func<ActionStep, ActionCommand, (string Program, string WorkingDirectory)> AsWritten(ActionFile action)
        => (step, command) => (command.Program, Path.Combine(Root, step.WorkingPath(action.DirectoryName) ?? string.Empty));

    private static ActionFile Parse(string text)
        => new ActionFileParser(
                new PhysicalFileSystem(FilePermissionsFactory.Create()),
                new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false),
                new HostPlatform())
            .Parse("actions/build.yaml", text);
}
