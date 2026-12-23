using System.Diagnostics;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>What a runner's action file may say, and what it is refused for saying.</summary>
public sealed class ActionFileParserTests
{
    [Fact]
    public void Parse_ReadsAWholeFile()
    {
        var action = Parse("""
            name: corpus
            description: builds and runs the corpus
            inputs:
              corpusRoot:
                default: corpus
                required: true
                description: where the corpus lives
            steps:
              - name: fetch
                uses: harness/checkout
                ref: main
              - name: build
                run: [[cmake, --build, build]]
                workingDirectory: sub
                env:
                  CC: clang
                successPattern: "^Built target"
                stallSeconds: 300
                continueOnError: true
            """);

        Assert.Equal("corpus", action.Name);
        Assert.Equal("builds and runs the corpus", action.Description);

        var input = Assert.Single(action.Inputs);
        Assert.Equal("corpusRoot", input.Name);
        Assert.Equal("corpus", input.Default);
        Assert.True(input.Required);

        Assert.Equal(2, action.Steps.Count);
        Assert.Equal(PredefinedAction.Checkout, action.Steps[0].Uses);
        Assert.Equal("main", action.Steps[0].Reference);
        Assert.Empty(action.Steps[0].Commands);

        var build = action.Steps[1];
        Assert.Equal(PredefinedAction.None, build.Uses);
        Assert.Equal(["cmake", "--build", "build"], Assert.Single(build.Commands).Arguments);
        Assert.Equal("sub", build.WorkingDirectory);
        Assert.Equal("clang", build.Env["CC"]);
        Assert.Equal("^Built target", build.SuccessPattern);
        Assert.Equal(300, build.StallSeconds);
        Assert.True(build.ContinueOnError);
    }

    /// <summary>
    /// A step's run is a list of commands, run in turn, each a list of words, in YAML's flow form or as a list of its
    /// own; blank and comment lines between them are YAML's, never a command; and each command keeps the line it starts on.
    /// </summary>
    [Fact]
    public void Parse_ReadsARunList_InEitherForm_EachCommandOnTheLineItStarts()
    {
        var action = Parse("""
            steps:
              - name: build
                run:
                  - [cmake, --build, build]

                  # the comment is not a command

                  - - cmake
                    - --install
                    - build
              - name: test
                run: [[ctest], [ctest, --rerun-failed]]
            """);

        Assert.Equal(
            [
                ("build", 4, new[] { "cmake", "--build", "build" }),
                ("build", 8, new[] { "cmake", "--install", "build" }),
                ("test", 12, new[] { "ctest" }),
                ("test", 12, new[] { "ctest", "--rerun-failed" }),
            ],
            action.Steps.SelectMany(step => step.Commands.Select(command => (step.Name, command.LineNumber, command.Arguments.ToArray()))));
    }

    /// <summary>
    /// Each word reaches its program as the file writes it: nothing splits, joins or trims a word, or reads a quote, a
    /// variable, a wildcard or an operator in it.
    /// </summary>
    [Fact]
    public void Parse_TakesEveryWordAsWritten_NothingSplitJoinedOrTrimmed()
    {
        var action = Parse("""
            steps:
              - name: build
                run: [[cmake, --build, 'my build dir', '''my', 'dir''', '"quoted"', '', '  padded  ', "it's", '$HOME', '*.txt', '&&']]
            """);

        Assert.Equal(
            ["cmake", "--build", "my build dir", "'my", "dir'", "\"quoted\"", "", "  padded  ", "it's", "$HOME", "*.txt", "&&"],
            Assert.Single(Assert.Single(action.Steps).Commands).Arguments);
    }

    /// <summary>
    /// A run that is no list of commands, each a list of words naming its program, is refused when the file is read, its
    /// place named: text - the form a step's lines took until they became lists - showing the list its lines were read
    /// as, so the list runs what the text ran, or the general form where a line reads as no command; a list of strings,
    /// showing the list it writes as one command's words and as commands each written as text; a command written as text
    /// among lists, showing its words; and a run holding no command, a command that is no list or holds no word, a word
    /// that is no single value, and a command whose first word names no program.
    /// </summary>
    /// <param name="run">The step's run, as the file writes it after the key.</param>
    /// <param name="expected">The one problem the file is refused with.</param>
    [Theory]
    [InlineData("cmake --build \"my dir\" --target all", "line 3, column 10: a step's 'run' is text, which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between, and a step's 'run' is a list of such lists, run in turn - write it as [[\"cmake\", \"--build\", \"my dir\", \"--target\", \"all\"]], the commands its lines were read as.")]
    [InlineData("|\n      # build first\n      cmake --build build\n\n      ctest --output-on-failure", "line 3, column 10: a step's 'run' is text, which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between, and a step's 'run' is a list of such lists, run in turn - write it as [[\"cmake\", \"--build\", \"build\"], [\"ctest\", \"--output-on-failure\"]], the commands its lines were read as.")]
    [InlineData("|\n      cmake --build build\n      dotnet build \"unterminated -c Release", "line 3, column 10: a step's 'run' is text, which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between, and a step's 'run' is a list of such lists, run in turn - write it as [[\"<program>\", \"<argument>\", ...], ...], one list of words for each command.")]
    [InlineData("|\n      # only a comment", "line 3, column 10: a step's 'run' holds no command; it is a list of commands, each a list of words - its program, then its arguments - such as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]].")]
    [InlineData("[]", "line 3, column 10: a step's 'run' holds no command; it is a list of commands, each a list of words - its program, then its arguments - such as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]].")]
    [InlineData("{cmake: build}", "line 3, column 10: a step's 'run' is not a list; it is a list of commands, each a list of words - its program, then its arguments - such as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]].")]
    [InlineData("[cmake, --build, build]", "line 3, column 10: a step's 'run' is a list of strings, [\"cmake\", \"--build\", \"build\"], where it is a list of commands, each a list of words - its program, then its arguments - such as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]]: write it as [[\"cmake\", \"--build\", \"build\"]] where they are one command's words, or as [[\"cmake\"], [\"--build\"], [\"build\"]] where each is a command written as text, the words it was read as.")]
    [InlineData("['cmake --build build', ctest]", "line 3, column 10: a step's 'run' is a list of strings, [\"cmake --build build\", \"ctest\"], where it is a list of commands, each a list of words - its program, then its arguments - such as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]]: write it as [[\"cmake --build build\", \"ctest\"]] where they are one command's words, or as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]] where each is a command written as text, the words it was read as.")]
    [InlineData("['say \"hi', ctest]", "line 3, column 10: a step's 'run' is a list of strings, [\"say \\\"hi\", \"ctest\"], where it is a list of commands, each a list of words - its program, then its arguments - such as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]]: write it as [[\"say \\\"hi\", \"ctest\"]] where they are one command's words, or as [[\"<program>\", \"<argument>\", ...], ...] where each is a command of its own.")]
    [InlineData("[[cmake, --build, build], ctest]", "line 3, column 36: a command of a step's 'run' is one string, 'ctest', which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between - write it as [\"ctest\"], the words it was read as; a list of such lists runs each in turn.")]
    [InlineData("[[cmake], {ctest: x}]", "line 3, column 20: a command of a step's 'run' is no list: a command is a list of words, its program and then its arguments.")]
    [InlineData("[[cmake], []]", "line 3, column 20: a command of a step's 'run' holds no word, so it names no program to run.")]
    [InlineData("[[cmake, {build: x}]]", "line 3, column 19: a word of a command of a step's 'run' is not a single value: a command is a list of words, each one string.")]
    [InlineData("[['', x]]", "line 3, column 11: the command [\"\", \"x\"] of a step's 'run' names no program: its first word is the program it runs.")]
    [InlineData("[[' ', x]]", "line 3, column 11: the command [\" \", \"x\"] of a step's 'run' names no program: its first word is the program it runs.")]
    public void Parse_Refuses_ARunThatIsNoListOfCommands_ShowingTheListToWrite(string run, string expected)
    {
        var path = Path.Combine("actions", "compile", "compile.yml");
        var refusal = Refused($"steps:\n  - name: build\n    run: {run}\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal($"'{path}' has 1 problem(s):{Environment.NewLine}  - {expected}", refusal.Message);
    }

    [Fact]
    public void Parse_Refuses_AnUnknownTopLevelKey()
    {
        var exception = Refused("""
            runs-on: ubuntu-latest
            steps:
              - name: build
                run: [[cmake, --build, build]]
            """);

        Assert.Contains("'runs-on' is not a top-level key", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Known: 'name', 'description', 'inputs', 'steps'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_AnUnknownStepKey_BecauseAnIgnoredKeyIsARuleNobodyApplied()
    {
        var exception = Refused("""
            steps:
              - name: build
                run: [[cmake, --build, build]]
                working-directory: sub
            """);

        Assert.Contains("'working-directory' is not a step key", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'workingDirectory'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_AStepThatDeclaresBothUsesAndRun()
    {
        var exception = Refused("""
            steps:
              - name: build
                uses: harness/checkout
                run: [[cmake, --build, build]]
            """);

        Assert.Contains("declares both 'uses' and 'run'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_AStepThatDeclaresNeither()
    {
        var exception = Refused("""
            steps:
              - name: nothing
                workingDirectory: sub
            """);

        Assert.Contains("declares neither 'uses' nor 'run'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_AnUnknownUses_NamingWhatIsAvailable()
    {
        var exception = Refused("""
            steps:
              - name: fetch
                uses: actions/checkout@v4
            """);

        Assert.Contains("'actions/checkout@v4' is not a predefined action", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'harness/checkout', 'harness/read-inputs'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_ARefOnAnActionThatDoesNotTakeOne()
    {
        var exception = Refused("""
            steps:
              - name: values
                uses: harness/read-inputs
                ref: main
            """);

        Assert.Contains("'ref' applies only to 'harness/checkout'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_EmptyOrMissingSteps()
    {
        Assert.Contains("'steps' is empty", Refused("steps: []").Message, StringComparison.Ordinal);
        Assert.Contains("declares no 'steps'", Refused("name: nothing").Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_ASuccessPatternThatIsEmptyOrDoesNotCompile()
    {
        Assert.Contains(
            "'successPattern' is empty",
            Refused("""
                steps:
                  - name: build
                    run: [[cmake, --build, build]]
                    successPattern: ""
                """).Message,
            StringComparison.Ordinal);

        Assert.Contains(
            "'successPattern' is not a valid regular expression",
            Refused("""
                steps:
                  - name: build
                    run: [[cmake, --build, build]]
                    successPattern: "Built ([0-9]+"
                """).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_ANegativeOrNonNumericStallBound()
    {
        Assert.Contains(
            "a stall bound is never negative",
            Refused("""
                steps:
                  - name: build
                    run: [[cmake, --build, build]]
                    stallSeconds: -1
                """).Message,
            StringComparison.Ordinal);

        Assert.Contains(
            "not a whole number of seconds",
            Refused("""
                steps:
                  - name: build
                    run: [[cmake, --build, build]]
                    stallSeconds: soon
                """).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_ReportsEveryProblemTogether()
    {
        var exception = Refused("""
            runs-on: ubuntu-latest
            steps:
              - name: one
                run: cmake --build "build
              - name: two
                stallSeconds: -5
                run: [[cmake, --install, build]]
            """);

        Assert.Contains("has 3 problem(s)", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'runs-on'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("a step's 'run' is text, which is no longer read", exception.Message, StringComparison.Ordinal);
        Assert.Contains("never negative", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_YamlThatDoesNotParse()
    {
        var exception = Refused("steps:\n  - name: build\n   run: [[x]]\n");

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains("not valid YAML", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ToPhases_CarriesEveryFieldThePhaseContractDependsOn()
    {
        // An action file replaces 'phases', so a field that could not survive this conversion is a
        // field the verdict contract silently lost.
        var action = Parse("""
            steps:
              - name: build
                run:
                  - [cmake, --build, build]
                  - [cmake, --install, build]
                workingDirectory: sub
                env:
                  CC: clang
                successPattern: "^Built"
                stallSeconds: 120
                continueOnError: true
            """);

        var phases = action.ToPhases();

        Assert.Equal(2, phases.Count);
        Assert.Equal("build (1/2)", phases[0].Name);
        Assert.Equal("build (2/2)", phases[1].Name);

        foreach (var phase in phases)
        {
            Assert.Equal("sub", phase.WorkingDirectory);
            Assert.Equal("clang", phase.Env["CC"]);
            Assert.Equal(120, phase.StallSeconds);
            Assert.True(phase.ContinueOnError);
        }

        // The witness belongs to the step, so it is checked against the step's last command: the one
        // whose finishing means the step did its work. Copied to every line, a step would have to
        // make each of its commands print the same evidence, which no honest sequence does.
        Assert.Null(phases[0].SuccessPattern);
        Assert.Equal("^Built", phases[1].SuccessPattern);

        Assert.Equal(["cmake", "--build", "build"], phases[0].Command);
        Assert.Equal("build", Assert.Single(Parse("""
            steps:
              - name: build
                run: [[cmake, --build, build]]
            """).ToPhases()).Name);
    }

    /// <summary>
    /// The measured default, kept: a step with neither key runs where every step ran before this
    /// layout existed. The new directory reads as though a step ran beside its own file, and a
    /// default that quietly became that would have broken every root-relative line already written.
    /// </summary>
    [Fact]
    public void AStepThatNamesNoRoot_StillRunsAtTheTreeRoot()
    {
        var phase = Assert.Single(Parse("""
            steps:
              - name: build
                run: [[cmake, --build, build]]
            """).ToPhases());

        Assert.Null(phase.WorkingDirectory);
    }

    [Fact]
    public void AStepThatNamesNoRoot_KeepsItsOwnPathRelativeToTheTree()
    {
        var phase = Assert.Single(Parse("""
            steps:
              - name: build
                workingDirectory: sub
                run: [[cmake, --build, build]]
            """).ToPhases());

        Assert.Equal("sub", phase.WorkingDirectory);
    }

    [Theory]
    [InlineData("tree", null, null)]
    [InlineData("tree", "sub", "sub")]
    [InlineData("harness", null, ".harness-config")]
    [InlineData("harness", "sub", ".harness-config/sub")]
    [InlineData("action", null, ".harness-config/runner/actions/compile")]
    [InlineData("action", "lib", ".harness-config/runner/actions/compile/lib")]
    public void AStepResolvesItsWorkingDirectoryAgainstTheRootItNames(string root, string? path, string? expected)
    {
        var declared = path is null ? string.Empty : $"\n    workingDirectory: {path}";

        var phase = Assert.Single(Parse($"""
            steps:
              - name: build
                workingDirectoryRoot: {root}{declared}
                run: [[cmake, --build, build]]
            """).ToPhases());

        // Compared with separators normalised: the value is built with the platform's own, and what
        // matters is which directory it names, not which slash this machine writes it with.
        Assert.Equal(expected, phase.WorkingDirectory?.Replace('\\', '/'));
    }

    /// <summary>
    /// A rooted second argument makes <c>Path.Combine</c> discard the first, so a step could name a
    /// root, be composed against it, and run somewhere else entirely with nothing refusing it.
    /// </summary>
    [Theory]
    [InlineData("C:\\Windows\\System32", "absolute path")]
    [InlineData("/etc", "absolute path")]
    [InlineData("\\\\server\\share", "absolute path")]
    [InlineData("../../../../Windows", "climbs out")]
    [InlineData("lib/../../../elsewhere", "climbs out")]
    public void Parse_Refuses_AWorkingDirectoryThatLeavesTheRootItNames(string path, string expected)
    {
        var exception = Refused($"""
            steps:
              - name: build
                workingDirectoryRoot: action
                workingDirectory: {path}
                run: [[cmake, --build, build]]
            """);

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The same rule with no root declared, where the default tree root is the one being left.
    /// </summary>
    [Fact]
    public void Parse_Refuses_AWorkingDirectoryThatLeavesTheTreeRoot()
    {
        var exception = Refused("""
            steps:
              - name: build
                workingDirectory: ../../elsewhere
                run: [[cmake, --build, build]]
            """);

        Assert.Contains("climbs out", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A predefined action is performed by the harness, never started as a program, so it has no
    /// working directory. Accepted silently, the key would be a rule nobody applied — the same
    /// reason 'ref' is refused on an action that does not take one.
    /// </summary>
    [Theory]
    [InlineData("workingDirectory: sub")]
    [InlineData("workingDirectoryRoot: action")]
    public void Parse_Refuses_AWorkingDirectoryOnAStepThatUsesAPredefinedAction(string declared)
    {
        var exception = Refused($"""
            steps:
              - name: checkout
                uses: harness/checkout
                ref: main
                {declared}
            """);

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains("applies only to a step's 'run' block", exception.Message, StringComparison.Ordinal);
        Assert.Contains("harness/checkout", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Refuses_AWorkingDirectoryRootThatIsNotOne_NamingWhatIsAvailable()
    {
        var exception = Refused("""
            steps:
              - name: build
                workingDirectoryRoot: repository
                run: [[cmake, --build, build]]
            """);

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains("'repository' is not a working directory root", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'tree', 'harness', 'action'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_ReadsAnActionFromItsOwnDirectory()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(
            Path.Combine("compile", "compile.yml"),
            "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        var action = await CreateParser()
            .LoadAsync(ActionsAt.Tree(temp.Path), "compile/compile.yml", TestContext.Current.CancellationToken);

        Assert.Equal("build", Assert.Single(action.Steps).Name);
        Assert.Equal("compile", action.DirectoryName);
    }

    /// <summary>
    /// An action file that is there and cannot be read - this user may not, another process holds it, the disk fails - is
    /// that runner's refusal, naming the file and why (the run that names it, and the offer of an agent's leg tools, which
    /// leaves that runner out), never a defect of this tool; a place the walk to it cannot see past is raised as itself,
    /// naming that place. Red where the read's failure escapes as it came, or the untold place is made a refusal.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_RefusesAFileItCannotRead_ButRaisesAPlaceItCannotSeePast(bool untold)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile(Path.Combine("compile", "compile.yml"), "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");
        var parser = new ActionFileParser(
            new FailingRead(new PhysicalFileSystem(FilePermissionsFactory.Create()), untold),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false),
            new HostPlatform());

        if (untold)
        {
            Assert.Equal("/held", Assert.Throws<UntoldPathException>(() => parser.Load(ActionsAt.Tree(temp.Path), "compile/compile.yml")).Place);
            return;
        }

        var refused = Assert.Throws<HarnessException>(() => parser.Load(ActionsAt.Tree(temp.Path), "compile/compile.yml"));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            $"A runner's action '{new PhysicalFileSystem(FilePermissionsFactory.Create()).ResolveLinks(Path.GetFullPath(path))}' could not be read: Access to the file is denied.",
            refused.Message);
    }

    /// <summary>A file system that opens no file for reading: refused as this user may not read it, or past a place untold.</summary>
    internal sealed class FailingRead(IFileSystem inner, bool untold) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => throw (untold ? new UntoldPathException(path, "/held", "this user may not look inside it") : new UnauthorizedAccessException("Access to the file is denied."));
    }

    [Fact]
    public async Task LoadAsync_ReadsAnActionSpelledWithTheOtherExtension()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(
            Path.Combine("compile", "compile.yaml"),
            "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        var action = await CreateParser()
            .LoadAsync(ActionsAt.Tree(temp.Path), "compile/compile.yaml", TestContext.Current.CancellationToken);

        Assert.Equal("build", Assert.Single(action.Steps).Name);
    }

    /// <summary>
    /// A path that leads out of the actions directory is refused by the reader of an action, whatever wrote it: an action's
    /// spelling - one directory per action, its file carrying the directory's name, no '.' or '..' - is checked once, where
    /// the configuration that declares it is read (ConfigStoreTests.Load_RejectsARunnerActionThatIsNotOneDirectoryPerAction),
    /// and the reader takes it as spelled; where its path still leaves the directory, nothing outside it is read.
    /// </summary>
    [Theory]
    [InlineData("../outside.yml")]
    [InlineData("a/../../outside.yml")]
    [InlineData("../actions-evil/x.yml")]
    public async Task LoadAsync_Refuses_APathThatLeavesTheActionsDirectory(string action)
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");

        Directory.CreateDirectory(actions);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => CreateParser().LoadAsync(ActionsAt.Tree(actions), action, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.ConfigInvalid, Outside(actions, action)), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A whole path, which a path joined to the actions directory keeps as itself, names a file outside it: refused by the
    /// reader of an action as every path leading out is, though the file is there to read.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Refuses_AnAbsolutePathOutsideTheActionsDirectory()
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var elsewhere = temp.WriteFile(
            Path.Combine("elsewhere", "steal.yml"),
            "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        Directory.CreateDirectory(actions);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => CreateParser().LoadAsync(ActionsAt.Tree(actions), elsewhere, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.ConfigInvalid, Outside(actions, elsewhere)), (refused.ExitCode, refused.Message));
    }

    /// <summary>The reader's refusal of <paramref name="action"/>, whose path leads out of <paramref name="actions"/>.</summary>
    private static string Outside(string actions, string action)
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        return $"A runner's action '{action}' leads to '{files.ResolveLinks(Path.GetFullPath(Path.Combine(actions, action)))}', which is outside "
            + $"'{Path.TrimEndingDirectorySeparator(files.ResolveLinks(Path.GetFullPath(actions)))}'. Only a file inside the actions "
            + "directory may declare what a runner does, so that what a reviewer reads there is what runs.";
    }

    /// <summary>
    /// A sibling directory whose name merely starts with the actions directory's, reached the only
    /// way a legal spelling can reach anything outside: through a link.
    /// </summary>
    /// <remarks>
    /// Spelled with '..' it never reaches a reader at all — the configuration that declares it is
    /// refused where it is read — so only a link reaches this file by a legal spelling. A link is what makes the
    /// boundary do the work: 'actions-evil' shares every character of 'actions' and differs only
    /// after it, so a prefix test that did not stop at a directory separator would call this file
    /// contained, and it is one nobody reviewing the actions directory ever sees.
    /// </remarks>
    [Fact]
    public async Task LoadAsync_Refuses_ALinkLeadingToASiblingDirectorySharingThePrefix()
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var outside = temp.WriteFile(
            Path.Combine("actions-evil", "probe.yml"),
            "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        Directory.CreateDirectory(Path.Combine(actions, "probe"));

        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(actions, "probe", "probe.yml"), outside));

        var exception = await Assert.ThrowsAsync<HarnessException>(
            () => CreateParser().LoadAsync(
                ActionsAt.Tree(actions),
                "probe/probe.yml",
                TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains("actions-evil", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The spelling is legal and the file is where it should be; only following the link says
    /// otherwise. Nothing but the file system knows this, which is why the check survives into the
    /// parser rather than living only in the configuration reader.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Refuses_ALinkInsideTheDirectory_ThatLeadsOutOfIt()
    {
        using var temp = new TempDirectory();
        var outside = temp.WriteFile(
            Path.Combine("outside", "probe.yml"),
            "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        Directory.CreateDirectory(temp.Combine("actions", "probe"));

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("actions", "probe", "probe.yml"), outside));

        var exception = await Assert.ThrowsAsync<HarnessException>(
            () => CreateParser().LoadAsync(
                ActionsAt.Tree(temp.Combine("actions")),
                "probe/probe.yml",
                TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains("outside", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step asks for the guards the build and test verbs carry, and gets them off unless it does.
    /// </summary>
    [Fact]
    public void AStepAsksForItsGuards_AndHasNoneUnlessItDoes()
    {
        var asked = Parse("""
            name: build
            steps:
              - name: compile
                run:
                  - [cmake, --build, .]
                watchContention: true
                requireInputsUnmoved: true
            """).Steps[0];

        Assert.True(asked.WatchContention);
        Assert.True(asked.RequireInputsUnmoved);

        var silent = Parse("""
            name: build
            steps:
              - name: compile
                run:
                  - [cmake, --build, .]
            """).Steps[0];

        Assert.False(silent.WatchContention);
        Assert.False(silent.RequireInputsUnmoved);
    }

    /// <summary>
    /// Anything that is not exactly true or false is refused, never read as false. These keys turn
    /// guards on, so a misspelling read as "off" is a step that looks guarded in the file and is
    /// not — which is the failure the guards exist to make impossible.
    /// </summary>
    [Theory]
    [InlineData("watchContention")]
    [InlineData("requireInputsUnmoved")]
    public void AGuardKeyThatSaysSomethingElse_IsRefused_NotReadAsOff(string key)
    {
        var refusal = Refused($"""
            name: build
            steps:
              - name: compile
                run:
                  - [cmake, --build, .]
                {key}: yes
            """);

        Assert.Contains(key, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'true', 'false'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's runOn names the operating systems it runs on, each read once; a step naming none
    /// runs on every leg.
    /// </summary>
    [Fact]
    public void Parse_ReadsRunOn_EachSystemOnce()
    {
        var steps = Parse("""
            name: build
            steps:
              - name: msvc
                run:
                  - [cl, /nologo]
                runOn: [windows, linux, windows]
              - name: everywhere
                run:
                  - [cmake, --build, .]
            """).Steps;

        Assert.Equal(["windows", "linux"], steps[0].RunOn);
        Assert.Empty(steps[1].RunOn);
        Assert.Equal(["msvc", "everywhere"], Parse("""
            name: build
            steps:
              - name: msvc
                run:
                  - [cl, /nologo]
                runOn: [windows]
              - name: everywhere
                run:
                  - [cmake, --build, .]
            """).StepsOn("windows").Select(step => step.Name));
    }

    /// <summary>
    /// A leg's operating system is read ignoring case, as it is everywhere else: a leg declaring
    /// Windows runs the steps runOn gives windows, and the run it is in is not refused as running none.
    /// </summary>
    [Fact]
    public void RunOn_ReadsALegsSystemIgnoringCase()
    {
        var file = Parse("""
            name: build
            steps:
              - name: msvc
                run:
                  - [cl, /nologo]
                runOn: [windows]
            """);

        Assert.Equal(["msvc"], file.StepsOn("Windows").Select(step => step.Name));
        file.RequireAStepOn("build", [("win", "Windows")]);
    }

    /// <summary>
    /// A leg left with only predefined steps runs nothing of the file's own, and is named in the
    /// refusal; a file of predefined steps alone runs no program on any leg, and is not refused.
    /// </summary>
    [Fact]
    public void RequireAStepOn_CountsOnlyTheStepsThatRunPrograms_WhereTheFileHasAny()
    {
        var mixed = Parse("""
            name: build
            steps:
              - name: at
                uses: harness/checkout
                ref: main
              - name: msvc
                run:
                  - [cl, /nologo]
                runOn: [windows]
            """);

        var refusal = Assert.Throws<HarnessException>(() => mixed.RequireAStepOn("build", [("win", "windows"), ("lin", "linux")]));

        Assert.Contains("leg 'lin' (linux)", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("'win'", refusal.Message, StringComparison.Ordinal);

        Parse("""
            name: build
            steps:
              - name: at
                uses: harness/checkout
                ref: main
            """).RequireAStepOn("build", [("lin", "linux")]);
    }

    /// <summary>
    /// A runOn naming a system this tool does not know, naming none, or given as anything but a
    /// list is refused: read as every system, the step runs where the file says it does not, and
    /// read as none, a step the file says runs is dropped without a word.
    /// </summary>
    [Theory]
    [InlineData("runOn: [Windows]", "'Windows' is not an operating system runOn can name. Available: 'windows', 'linux', 'macos'.")]
    [InlineData("runOn: [windows, solaris]", "'solaris' is not an operating system runOn can name.")]
    [InlineData("runOn: []", "names no operating system, so the step would never run")]
    [InlineData("runOn: windows", "a step's 'runOn' is a list of the operating systems it runs on: 'windows', 'linux', 'macos'.")]
    public void Parse_Refuses_ARunOnThatNamesNoSystemItKnows(string line, string expected)
    {
        var refusal = Refused($"""
            name: build
            steps:
              - name: msvc
                run:
                  - [cl, /nologo]
                {line}
            """);

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains(expected, refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step may be manual, need steps declared before it, and declare inputs of its own, beside the
    /// action's; each is read as written.
    /// </summary>
    [Fact]
    public void AManualStep_WithWhatItNeeds_AndInputsOfItsOwn_IsRead()
    {
        var action = Parse("""
            name: compile
            inputs:
              root:
                default: corpus
            steps:
              - name: build
                run:
                  - [cmake, --build, build]
              - name: bench
                manual: true
                needs: [build]
                inputs:
                  size:
                    description: how large a run
                    default: '25'
                  repeats:
                    required: true
                successPattern: '^markdown : '
                run:
                  - [python3, bench.py, --size, '{size}']
            """);

        var build = action.Steps[0];
        Assert.False(build.Manual);
        Assert.Empty(build.Needs);
        Assert.Empty(build.Inputs);

        var bench = action.Steps[1];
        Assert.True(bench.Manual);
        Assert.Equal(["build"], bench.Needs);
        Assert.Equal(
            [new ActionInput("size", "25", false, "how large a run"), new ActionInput("repeats", null, true, null)],
            bench.Inputs);

        // The action's own inputs are the action's alone; a step's are not added to them.
        Assert.Equal(["root"], action.Inputs.Select(input => input.Name));
    }

    /// <summary>
    /// An input - the action's or a step's own - may declare what its value must be: a pattern its whole value matches,
    /// and for a list the text between its items and how many it holds; each is read as written, a default meeting them.
    /// </summary>
    [Fact]
    public void AnInputsPattern_SeparatorAndItemBounds_AreRead()
    {
        var action = Parse("""
            inputs:
              sources:
                separator: ' '
                minItems: 1
                maxItems: 32
                pattern: '[a-z/]+\.c( [a-z/]+\.c)*'
                default: main.c
            steps:
              - name: build
                inputs:
                  mode:
                    pattern: 'fast|full'
                run:
                  - [cmake, --build, build]
            """);

        Assert.Equal(
            new ActionInput("sources", "main.c", false, null)
            {
                Pattern = @"[a-z/]+\.c( [a-z/]+\.c)*",
                Separator = " ",
                MinItems = 1,
                MaxItems = 32,
            },
            Assert.Single(action.Inputs));
        Assert.Equal(new ActionInput("mode", null, false, null) { Pattern = "fast|full" }, Assert.Single(Assert.Single(action.Steps).Inputs));
    }

    /// <summary>
    /// What an input's value must be is held to sense when the file is read, the action's and a step's alike, with the key
    /// and its line named: a pattern that is empty, does not compile or ends in a comment that would take in its anchors; a
    /// separator that is empty; a count that is no whole number, below 1, or bounds nothing a separator parts; a separator
    /// nothing counts; bounds no value can hold; and a default its own input refuses - each a check that would refuse
    /// every run, or none, where it reads as guarding something.
    /// </summary>
    [Theory]
    [InlineData("pattern: ''", "line 3, column 14: 'inputs.sources.pattern' is empty; held to the whole value, it would take only an empty one. Leave it out to take any value.")]
    [InlineData("pattern: '(?x)[a-z]+ # letters'", "line 3, column 14: 'inputs.sources.pattern' ends in a comment that runs to the end of its line, which would take in what holds it to the whole value. End the comment with a line break.")]
    [InlineData("separator: ''\n    maxItems: 3", "line 3, column 16: 'inputs.sources.separator' is empty, which parts nothing.")]
    [InlineData("maxItems: 32", "line 3, column 5: input 'sources' declares maxItems and no separator, so nothing parts its value into the items it would count. Declare the text between them under separator.")]
    [InlineData("minItems: 2", "line 3, column 5: input 'sources' declares minItems and no separator, so nothing parts its value into the items it would count. Declare the text between them under separator.")]
    [InlineData("separator: ' '", "line 3, column 5: input 'sources' declares a separator and neither minItems nor maxItems, so nothing counts the items it parts. Bound them, or leave separator out.")]
    [InlineData("separator: ' '\n    minItems: 5\n    maxItems: 3", "line 3, column 5: input 'sources' takes at least 5 items and at most 3, which no value can hold.")]
    [InlineData("separator: ' '\n    maxItems: -1", "line 4, column 15: 'inputs.sources.maxItems' is -1: a count of items is never negative.")]
    [InlineData("separator: ' '\n    minItems: 0", "line 4, column 15: 'inputs.sources.minItems' is 0: every value holds at least none, so it bounds nothing. Leave it out.")]
    [InlineData("separator: ' '\n    maxItems: 0", "line 4, column 15: 'inputs.sources.maxItems' is 0: it would take only a value with no item at all. Leave it out to take any number.")]
    [InlineData("separator: ' '\n    maxItems: many", "line 4, column 15: 'inputs.sources.maxItems' is 'many', which is not a whole number of items.")]
    [InlineData("pattern: '[0-9]+'\n    default: 12a", "line 3, column 5: the default of input 'sources' is '12a', which its pattern '[0-9]+' does not match, so every run left to it would be refused.")]
    [InlineData("separator: ','\n    maxItems: 2\n    default: 'a, b, c'", "line 3, column 5: the default of input 'sources' holds 3 item(s) parted by ',', and it takes at most 2, so every run left to it would be refused.")]
    public void WhatAnInputsValueMustBe_IsHeldToSense_WhenTheFileIsRead(string declaration, string expected)
    {
        var path = Path.Combine("actions", "compile", "compile.yml");
        var refusal = Refused($"inputs:\n  sources:\n    {declaration}\nsteps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal($"'{path}' has 1 problem(s):{Environment.NewLine}  - {expected}", refusal.Message);
    }

    /// <summary>
    /// A pattern that is no regular expression is refused in the words config.json refuses one in - the one check every
    /// declared pattern is held to - naming the input's key; and a step's own inputs are held to sense as the action's are.
    /// </summary>
    [Fact]
    public void AnInputsUnreadablePattern_AndAStepInputsUnreadBound_AreRefused_NamingWhere()
    {
        var path = Path.Combine("actions", "compile", "compile.yml");
        var compiled = Assert.ThrowsAny<ArgumentException>(() => new Regex("[0-9")).Message;

        var refusal = Refused("""
            inputs:
              size:
                pattern: '[0-9'
            steps:
              - name: build
                inputs:
                  sources:
                    maxItems: 2
                run: [[cmake, --build, build]]
            """);

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' has 2 problem(s):{Environment.NewLine}"
                + $"  - line 3, column 14: 'inputs.size.pattern' is not a valid regular expression: {compiled}{Environment.NewLine}"
                + "  - line 8, column 9: step 'build' inputs.sources declares maxItems and no separator, so nothing parts its value "
                + "into the items it would count. Declare the text between them under separator.",
            refusal.Message);
    }

    /// <summary>
    /// What a manual step, its needs and its inputs cannot say, refused when the file is read and with
    /// nothing run: each a way for a run to run what nobody named, or to pass on work it never witnessed.
    /// </summary>
    [Theory]
    [InlineData("manual-without-witness", "step 'bench' is manual and declares no 'successPattern'")]
    [InlineData("manual-predefined", "step 'fetch' is 'harness/checkout', which cannot be manual")]
    [InlineData("inputs-on-predefined", "'inputs' applies only to a step's 'run' block")]
    [InlineData("needs-unknown", "step 'bench' needs 'biuld', and no step declared before it has that name")]
    [InlineData("needs-later", "step 'build' needs 'bench', and no step declared before it has that name")]
    [InlineData("needs-itself", "step 'bench' needs itself")]
    [InlineData("needs-empty", "step 'bench' 'needs' names no step")]
    [InlineData("needs-scalar", "step 'bench' 'needs' is a list")]
    [InlineData("needs-twice", "step 'bench' names 'build' under 'needs' more than once")]
    [InlineData("automatic-needs-manual", "step 'report' runs in every run of the action and needs 'bench', which is manual")]
    [InlineData("input-shadows-action", "step 'bench' declares input 'root', which the action declares too")]
    [InlineData("needs-where-it-does-not-run", "step 'bench' needs 'setup', which does not run on macos: a leg there would run 'bench' without it")]
    [InlineData("needs-from-everywhere", "step 'bench' needs 'setup', which does not run on windows or macos")]
    [InlineData("manual-shares-a-name", "step 'bench' is manual, and a step declared before it by that name is not")]
    public void WhatAManualStepCannotSay_IsRefused(string shape, string expected)
    {
        var steps = shape switch
        {
            "manual-without-witness" => """
                  - name: bench
                    manual: true
                    run:
                      - [python3, bench.py]
                """,
            "manual-predefined" => """
                  - name: fetch
                    uses: harness/checkout
                    ref: main
                    manual: true
                """,
            "inputs-on-predefined" => """
                  - name: fetch
                    uses: harness/checkout
                    ref: main
                    inputs:
                      size:
                        default: '1'
                """,
            "needs-unknown" => """
                  - name: build
                    run:
                      - [cmake, --build, build]
                  - name: bench
                    manual: true
                    needs: [biuld]
                    successPattern: '^done'
                    run:
                      - [python3, bench.py]
                """,
            "needs-later" => """
                  - name: build
                    needs: [bench]
                    run:
                      - [cmake, --build, build]
                  - name: bench
                    run:
                      - [python3, bench.py]
                """,
            "needs-itself" => """
                  - name: bench
                    needs: [bench]
                    run:
                      - [python3, bench.py]
                """,
            "needs-empty" => """
                  - name: bench
                    needs: []
                    run:
                      - [python3, bench.py]
                """,
            "needs-scalar" => """
                  - name: build
                    run:
                      - [cmake, --build, build]
                  - name: bench
                    needs: build
                    run:
                      - [python3, bench.py]
                """,
            "needs-twice" => """
                  - name: build
                    run:
                      - [cmake, --build, build]
                  - name: bench
                    needs: [build, build]
                    run:
                      - [python3, bench.py]
                """,
            "automatic-needs-manual" => """
                  - name: bench
                    manual: true
                    successPattern: '^done'
                    run:
                      - [python3, bench.py]
                  - name: report
                    needs: [bench]
                    run:
                      - [python3, report.py]
                """,
            "input-shadows-action" => """
                  - name: bench
                    inputs:
                      root:
                        default: other
                    run:
                      - [python3, bench.py]
                """,
            "needs-where-it-does-not-run" => """
                  - name: setup
                    runOn: [linux]
                    run:
                      - [./setup.sh]
                  - name: bench
                    manual: true
                    runOn: [linux, macos]
                    needs: [setup]
                    successPattern: '^done'
                    run:
                      - [./bench.sh]
                """,
            "needs-from-everywhere" => """
                  - name: setup
                    runOn: [linux]
                    run:
                      - [./setup.sh]
                  - name: bench
                    manual: true
                    needs: [setup]
                    successPattern: '^done'
                    run:
                      - [./bench.sh]
                """,
            "manual-shares-a-name" => """
                  - name: bench
                    runOn: [windows]
                    run:
                      - [bench.exe]
                  - name: bench
                    manual: true
                    runOn: [linux]
                    successPattern: '^done'
                    run:
                      - [./bench.sh]
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };

        var refusal = Refused($"""
            name: compile
            inputs:
              root:
                default: corpus
            steps:
            {steps}
            """);

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains(expected, refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's inputs read the same in YAML's flow style as in its block style - one line each, as a step
    /// with several is most readably written - and a value holding spaces reaches the step whole.
    /// </summary>
    [Fact]
    public void AStepsInputs_ReadTheSameInFlowStyle()
    {
        var action = Parse("""
            name: compile
            steps:
              - name: bench
                manual: true
                workingDirectoryRoot: action
                inputs:
                  size:     { description: 'how large a run', default: '25' }
                  repeats:  { description: 'timed runs per arm', default: '5' }
                  arms:     { description: 'worker counts, space-separated', default: '1 4' }
                run:
                  - [python3, ./bench.py, --size, '{size}', --repeats, '{repeats}', --arms, '{arms}', --out, '{stepBuild}']
                outputs: [bench.md, bench.json]
                persist: true
                successPattern: '^markdown : '
            """);

        var bench = Assert.Single(action.Steps);

        Assert.True(bench.Manual);
        Assert.Equal(["size", "repeats", "arms"], bench.Inputs.Select(input => input.Name));
        Assert.Equal("1 4", bench.Inputs[2].Default);
        Assert.Equal(["bench.md", "bench.json"], bench.Outputs);
        Assert.Equal(
            ["python3", "./bench.py", "--size", "{size}", "--repeats", "{repeats}", "--arms", "{arms}", "--out", "{stepBuild}"],
            Assert.Single(bench.Commands).Arguments);
    }

    /// <summary>
    /// What a step needs may be steps of one name for different systems, so long as together they run on
    /// every system the step does; and steps of one name may all be manual, one for each system.
    /// </summary>
    [Fact]
    public void NeedsMetOnEverySystemTheStepRunsOn_AndManualStepsOfOneName_AreRead()
    {
        var action = Parse("""
            name: compile
            steps:
              - name: setup
                runOn: [linux]
                run:
                  - [./setup.sh]
              - name: setup
                runOn: [macos]
                run:
                  - [./setup-mac.sh]
              - name: bench
                manual: true
                runOn: [linux]
                needs: [setup]
                successPattern: '^done'
                run:
                  - [./bench.sh]
              - name: bench
                manual: true
                runOn: [macos]
                needs: [setup]
                successPattern: '^done'
                run:
                  - [./bench-mac.sh]
            """);

        Assert.Equal(["setup", "setup", "bench", "bench"], action.Steps.Select(step => step.Name));
    }

    /// <summary>A step's input is named with its step when it is wrong, so it is never taken for the action's.</summary>
    [Fact]
    public void AProblemInAStepsInput_NamesItsStep()
    {
        var refusal = Refused("""
            name: compile
            steps:
              - name: bench
                inputs:
                  size:
                    default: '1'
                    shape: wide
                run:
                  - [python3, bench.py]
            """);

        Assert.Contains("key of step 'bench' inputs.size", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An input's kind is read with the keys its kind reads: a choice's values in the order written - one holding white
    /// space too, which a choice's word is filled with whole, unlike a list's items - an integer's bounds, a boolean's words
    /// - an empty one kept - a path's access and whether it exists, and a list's kind of item with its count; a key left out
    /// reads as its default.
    /// </summary>
    [Fact]
    public void AnInputsKind_IsReadWithTheKeysItsKindReads()
    {
        var action = Parse("""
            inputs:
              mode:
                kind: choice
                values: [full, fast, all at once]
                default: fast
              size:
                kind: integer
                minimum: '1'
                maximum: '64'
              verbose:
                kind: boolean
                whenTrue: --verbose
                whenFalse: ''
              report:
                kind: path
                access: write
              sources:
                kind: list
                items: path
                exists: true
                maxItems: 3
              base:
                kind: commit
            steps:
              - name: build
                run: [[cmake, --build, build]]
            """);
        var inputs = action.Inputs.ToDictionary(input => input.Name, StringComparer.Ordinal);

        Assert.Equal((InputKind.Choice, "full,fast,all at once", "fast"), (inputs["mode"].Kind!.Value, string.Join(",", inputs["mode"].Values), inputs["mode"].Default));
        Assert.Equal((InputKind.Integer, "1", "64"), (inputs["size"].Kind!.Value, inputs["size"].Minimum, inputs["size"].Maximum));
        Assert.Equal((InputKind.Boolean, "--verbose", string.Empty), (inputs["verbose"].Kind!.Value, inputs["verbose"].WhenTrue, inputs["verbose"].WhenFalse));
        Assert.Equal((InputKind.Path, PathAccess.Write, false), (inputs["report"].Kind!.Value, inputs["report"].Access, inputs["report"].Exists));
        Assert.Equal((InputKind.List, InputKind.Path, PathAccess.Read, true, 3), (inputs["sources"].Kind!.Value, inputs["sources"].ItemKind!.Value, inputs["sources"].Access, inputs["sources"].Exists, inputs["sources"].MaxItems!.Value));
        Assert.Equal((InputKind.Commit, "true", "false"), (inputs["base"].Kind!.Value, inputs["base"].WhenTrue, inputs["base"].WhenFalse));
    }

    /// <summary>
    /// An input's kind is held to sense when the file is read, with the key and its line named: a kind no file can name; a
    /// list with no kind of item, or one of a boolean's; a choice with no values, none, or one twice; bounds no whole number
    /// meets, or that are none, or a least past the most a long holds with no maximum declared, which an agent's call would
    /// be held to; an access that is neither; a key the input's kind does not read - a choice's values beside
    /// a name, a list's count beside a name, a boolean's word with no kind, a separator beside a list, whose items white
    /// space parts; a list of choices whose value is empty or holds white space, which its items, parted by white space,
    /// never are (red where KindMakesSense lets such a value through); and a default its own kind refuses.
    /// </summary>
    [Theory]
    [InlineData("kind: blob", "line 3, column 11: 'inputs.sources.kind' is 'blob', which is none of choice, integer, boolean, name, path, commit, list.")]
    [InlineData("kind: list", "line 3, column 5: input 'sources' is a list and declares no 'items': name the kind of each of its items, of choice, integer, name, path, commit.")]
    [InlineData("kind: list\n    items: boolean", "line 4, column 12: 'inputs.sources.items' is 'boolean', which is none of choice, integer, name, path, commit.")]
    [InlineData("kind: choice", "line 3, column 5: input 'sources' is a choice and declares no 'values': list the values it takes.")]
    [InlineData("kind: choice\n    values: []", "line 4, column 13: 'inputs.sources.values' is a list of at least one value the choice takes.")]
    [InlineData("kind: choice\n    values: [a, b, a]", "line 4, column 20: 'inputs.sources.values' lists 'a' twice.")]
    [InlineData("kind: list\n    items: choice\n    values: [fast mode, slow]", "line 5, column 13: input 'sources' is a list of choices, whose items are parted by white space, so its value 'fast mode' is one no giver can give: name each value as one word.")]
    [InlineData("kind: list\n    items: choice\n    values: ['', slow]", "line 5, column 13: input 'sources' is a list of choices, whose items are parted by white space, so its value '' is one no giver can give: name each value as one word.")]
    [InlineData("kind: list\n    items: choice\n    values: [' fast', slow]", "line 5, column 13: input 'sources' is a list of choices, whose items are parted by white space, so its value ' fast' is one no giver can give: name each value as one word.")]
    [InlineData("kind: name\n    values: [a]", "line 4, column 13: input 'sources' declares 'values', which lists the values a choice takes, and its kind is name, so nothing reads it.")]
    [InlineData("kind: integer\n    minimum: '5'\n    maximum: '3'", "line 3, column 5: input 'sources' takes at least 5 and at most 3, which no whole number is.")]
    [InlineData("kind: integer\n    minimum: '9223372036854775808'", "line 3, column 5: input 'sources' takes at least 9223372036854775808 and declares no 'maximum', so an agent's call would be held to the most a long holds, 9223372036854775807, which is less: declare its maximum.")]
    [InlineData("kind: list\n    items: integer\n    minimum: '10000000000000000000000'", "line 3, column 5: input 'sources' takes at least 10000000000000000000000 and declares no 'maximum', so an agent's call would be held to the most a long holds, 9223372036854775807, which is less: declare its maximum.")]
    [InlineData("kind: integer\n    minimum: '-1'", "line 4, column 14: 'inputs.sources.minimum' is '-1', which is no whole number written in decimal digits alone, with no sign.")]
    [InlineData("kind: path\n    access: execute", "line 4, column 13: 'inputs.sources.access' is 'execute', which is no access: read or write.")]
    [InlineData("kind: path\n    exists: maybe", "line 4, column 13: 'inputs.sources.exists' is 'maybe', which is not true or false.")]
    [InlineData("kind: list\n    items: name\n    separator: ' '", "line 5, column 16: input 'sources' declares 'separator', which parts the items of a value of no kind - a list's are parted by white space, and it is a list of name, so nothing reads it.")]
    [InlineData("maxItems: 3\n    kind: name", "line 3, column 15: input 'sources' declares 'maxItems', which counts a list's items, and its kind is name, so nothing reads it.")]
    [InlineData("whenTrue: yes", "line 3, column 15: input 'sources' declares 'whenTrue', which is the word a boolean fills, and it declares no kind, so nothing reads it.")]
    [InlineData("kind: integer\n    default: '012'", "line 3, column 5: the default of input 'sources' is '012', which begins with 0, which a whole number is written without, so every run left to it would be refused.")]
    public void AnInputsKind_IsHeldToSense_WhenTheFileIsRead(string declaration, string expected)
    {
        var path = Path.Combine("actions", "compile", "compile.yml");
        var refusal = Refused($"inputs:\n  sources:\n    {declaration}\nsteps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal($"'{path}' has 1 problem(s):{Environment.NewLine}  - {expected}", refusal.Message);
    }

    /// <summary>
    /// An integer input whose least an agent's call can reach is read clean, its bounds as written: one that declares its
    /// own maximum, whatever its least - which the refusal of a least past a long's most with none declared tells a file to
    /// do - and one whose least is the most a long holds itself, which a call held to that most still gives (red where the
    /// refusal asks no maximum, or takes a least equal to that most for one past it).
    /// </summary>
    [Theory]
    [InlineData("kind: integer\n    minimum: '9223372036854775808'\n    maximum: '9223372036854775809'", "9223372036854775808", "9223372036854775809")]
    [InlineData("kind: list\n    items: integer\n    minimum: '10000000000000000000000'\n    maximum: '10000000000000000000001'", "10000000000000000000000", "10000000000000000000001")]
    [InlineData("kind: integer\n    minimum: '9223372036854775807'", "9223372036854775807", null)]
    [InlineData("kind: list\n    items: integer\n    minimum: '9223372036854775807'", "9223372036854775807", null)]
    public void AnIntegersLeastACallCanReach_IsReadClean_ItsBoundsAsWritten(string declaration, string least, string? most)
    {
        var action = Parse($"inputs:\n  sources:\n    {declaration}\nsteps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        var input = Assert.Single(action.Inputs);

        Assert.Equal(("sources", least, most), (input.Name, input.Minimum, input.Maximum));
    }

    /// <summary>
    /// An input of a kind but choice stands, by no grammar, only as a word of its own, whole, after the name of a plain
    /// program, and a file that places it anywhere else is refused when it is read, the line named: as the program a line
    /// runs; inside a longer word; among the words of a program the table of programs that run an argument as code or as a
    /// command holds - a shell, as Windows reaches one by its file, a wrapper, a runner of a project's commands, a program
    /// that runs code or a command only by its options where one of the line's words hands it one (make's SHELL=), a value
    /// stands where it reads its own syntax (tar's first word) or an input of no kind stands among its words - of one an
    /// input's value names, or of one a choice may make such a program; in a step's workingDirectory; and, where a
    /// read-inputs step hands the action's inputs to every step's environment, beside any line whose program may read them
    /// there as code or as a command.
    /// </summary>
    /// <param name="step">The step's keys after its name, and any steps after it.</param>
    /// <param name="expected">The one problem the file is refused with.</param>
    [Theory]
    [InlineData("    run: [['{report}', --version]]", "line 13: [\"{report}\", \"--version\"] places {report} as the program it runs; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tools/measure, '--out={report}']]", "line 13: [\"tools/measure\", \"--out={report}\"] places {report} inside the word '--out={report}'; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tools/measure, '-j{size}']]", "line 13: [\"tools/measure\", \"-j{size}\"] places {size} inside the word '-j{size}'; input 'size' is an integer, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tools/bash.exe, -c, ./x.sh, '{report}']]", "line 13: [\"tools/bash.exe\", \"-c\", \"./x.sh\", \"{report}\"] places {report} among the words of bash, which runs code its words hand it (-c; its script, its first word that is no option); input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[env, MODE=1, tools/measure, '{report}']]", "line 13: [\"env\", \"MODE=1\", \"tools/measure\", \"{report}\"] places {report} among the words of env, which runs a command, a package or a program its words name, and code or a command its options hand it (-S --split-string), or a variable its words give that command which chooses what it runs; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tools/gen.CMD, '{report}']]", "line 13: [\"tools/gen.CMD\", \"{report}\"] places {report} among the words of the batch file 'gen.CMD', which runs code its words hand it (each of its words, which cmd reads again as code where the file names it: %1, %~1 or %*); input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[dotnet, test, '{report}']]", "line 13: [\"dotnet\", \"test\", \"{report}\"] places {report} among the words of dotnet, which runs a command, a package or a program its words name; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[make, 'SHELL=/bin/bash', '{report}']]", "line 13: [\"make\", \"SHELL=/bin/bash\", \"{report}\"] places {report} among the words of make, which runs code or a command its options hand it (-E --eval SHELL= MAKESHELL= .SHELLFLAGS= !=), or a variable its words assign, which it expands and gives every command it runs; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tar, '{size}', a.tar]]", "line 13: [\"tar\", \"{size}\", \"a.tar\"] places {size} among the words of tar, which runs code or a command its options hand it (-I --use-compress-program --to-command -F --info-script --new-volume-script --rmt-command --rsh-command --checkpoint-action=exec); input 'size' is an integer, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[make, '{tool}', '{report}']]", "line 13: [\"make\", \"{tool}\", \"{report}\"] places {report} among the words of make, which runs code or a command its options hand it (-E --eval SHELL= MAKESHELL= .SHELLFLAGS= !=), or a variable its words assign, which it expands and gives every command it runs; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [['{tool}', '{report}']]", "line 13: [\"{tool}\", \"{report}\"] places {report} among the words of '{tool}', a program the value of input 'tool' names, so what it does with its words cannot be told; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [['{shell}', '{report}']]", "line 13: [\"{shell}\", \"{report}\"] places {report} among the words of '{shell}', which may be bash, which runs code its words hand it (-c; its script, its first word that is no option); input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    workingDirectory: out/{report}\n    run: [[tools/measure]]", "step 'build' places {report} in its workingDirectory 'out/{report}'; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tools/measure, '{report}']]\n  - name: inputs\n    uses: harness/read-inputs\n  - name: script\n    run: [[tools/bash.exe, -c, ./x.sh]]", "step 'inputs' (harness/read-inputs) hands input 'report' as INPUT_REPORT, input 'size' as INPUT_SIZE to every step's environment, and line 17: [\"tools/bash.exe\", \"-c\", \"./x.sh\"] runs bash, which runs code its words hand it (-c; its script, its first word that is no option): it may read them there as code or as a command, and a value of a kind but choice reaches a program only as a word of its own. Make each a choice, or leave 'harness/read-inputs' out and give each value as a word to the lines that read it.")]
    public void AKindedValue_StandsOnlyAsAWholeWordOfAPlainProgram_WhenTheFileIsRead(string step, string expected)
    {
        var path = Path.Combine("actions", "compile", "compile.yml");
        var refusal = Refused(
            "inputs:\n  report:\n    kind: path\n  size:\n    kind: integer\n  shell:\n    kind: choice\n    values: [make, bash]\n"
            + $"  tool:\n    description: a program\nsteps:\n  - name: build\n{step}\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal($"'{path}' has 1 problem(s):{Environment.NewLine}  - {expected}", refusal.Message);
    }

    /// <summary>
    /// Among the words of a program that runs code or a command only by its options, a kinded value is refused where a
    /// choice's word may make the line hand it one: one of its values an option or an assignment, one that runs code where
    /// the program reads its own syntax (tar's first word, xIf), or the choice standing as the value of an option that hands
    /// code with some values alone (scp's -o). Red where a choice's words, or the place it stands, are passed over.
    /// </summary>
    /// <param name="step">The step's keys after its name.</param>
    /// <param name="expected">The one problem the file is refused with.</param>
    [Theory]
    [InlineData("    run: [[tar, '{verb}', '{report}']]", "line 15: [\"tar\", \"{verb}\", \"{report}\"] places {report} among the words of tar, which runs code or a command its options hand it (-I --use-compress-program --to-command -F --info-script --new-volume-script --rmt-command --rsh-command --checkpoint-action=exec); input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[tar, '{flag}', '{report}']]", "line 15: [\"tar\", \"{flag}\", \"{report}\"] places {report} among the words of tar, which runs code or a command its options hand it (-I --use-compress-program --to-command -F --info-script --new-volume-script --rmt-command --rsh-command --checkpoint-action=exec); input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[make, '{defs}', '{report}']]", "line 15: [\"make\", \"{defs}\", \"{report}\"] places {report} among the words of make, which runs code or a command its options hand it (-E --eval SHELL= MAKESHELL= .SHELLFLAGS= !=), or a variable its words assign, which it expands and gives every command it runs; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    [InlineData("    run: [[scp, -o, '{verb}', '{report}', 'host:b']]", "line 15: [\"scp\", \"-o\", \"{verb}\", \"{report}\", \"host:b\"] places {report} among the words of scp, which runs code or a command its options hand it (-S -D -o ProxyCommand|LocalCommand|KnownHostsCommand|Match|PKCS11Provider|SecurityKeyProvider|XAuthLocation|Include); input 'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.")]
    public void AKindedValue_AmongTheWordsOfAProgramThatRunsCodeByItsOptions_IsRefusedWhereAChoiceMayHandItOne(string step, string expected)
    {
        var path = Path.Combine("actions", "compile", "compile.yml");
        var refusal = Refused(
            "inputs:\n  report:\n    kind: path\n  verb:\n    kind: choice\n    values: [xf, xIf]\n  flag:\n    kind: choice\n"
            + "    values: [--verbose, --totals]\n  defs:\n    kind: choice\n    values: [CC=gcc, CC=clang]\nsteps:\n  - name: build\n"
            + $"{step}\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal($"'{path}' has 1 problem(s):{Environment.NewLine}  - {expected}", refusal.Message);
    }

    /// <summary>
    /// A step whose env assigns a variable that chooses what runs and hands code (ProgramVariables: GIT_SSH_COMMAND naming
    /// ssh, NODE_OPTIONS importing a data: URL) hands it to every program the step runs, so a value of a kind but choice
    /// among the words of any of its lines is refused when the file is read, as among a program's that runs its words as
    /// code, the variable named; and so is the runner's own env, beneath the step's, as the run starts. A variable that
    /// hands none (NODE_OPTIONS' --max-old-space-size, PYTHONPATH) leaves the line plain, and a step's own value over the
    /// runner's is what its lines are given. Red where a step's or a runner's env is passed over.
    /// </summary>
    [Fact]
    public void AKindedValue_OnALineWhoseEnvHandsCode_IsRefused()
    {
        const string Head = "inputs:\n  report:\n    kind: path\nsteps:\n  - name: build\n";
        const string Said = "git runs as a program or a command line of its own - its ssh, editor, pager, askpass, diff or proxy, a command line ssh reads; input "
            + "'report' is a path, whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.";
        var path = Path.Combine("actions", "compile", "compile.yml");
        var refusal = Refused(Head + "    env:\n      GIT_SSH_COMMAND: ssh -i key\n    run: [[git, fetch, '{report}']]\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' has 1 problem(s):{Environment.NewLine}  - line 8: [\"git\", \"fetch\", \"{{report}}\"] places {{report}} among the words of git, given "
                + $"GIT_SSH_COMMAND by its step's env, which {Said}",
            refusal.Message);

        var plain = Parse(Head + "    env:\n      NODE_OPTIONS: --max-old-space-size=4096\n      PYTHONPATH: src\n    run: [[tools/measure, '{report}']]\n");
        var runner = Assert.Throws<HarnessException>(() => Handed(plain, new Dictionary<string, string> { ["GIT_SSH_COMMAND"] = "ssh -i key" }));

        Assert.Equal(HarnessExit.ConfigInvalid, runner.ExitCode);
        Assert.Equal(
            $"'{path}' has 1 problem(s):{Environment.NewLine}  - line 9: [\"tools/measure\", \"{{report}}\"] places {{report}} among the words of measure, given "
                + $"GIT_SSH_COMMAND by its runner's env, which {Said}",
            runner.Message);
        Handed(plain, new Dictionary<string, string> { ["PAGER"] = "less" });
        Handed(
            Parse(Head + "    env:\n      GIT_SSH_COMMAND: plink\n    run: [[tools/measure, '{report}']]\n"),
            new Dictionary<string, string> { ["GIT_SSH_COMMAND"] = "ssh -i key" });
    }

    /// <summary>
    /// The values of a machine's .env fill the lines of the steps its system runs alone, wherever the judgment is asked: a
    /// step that runs on Windows alone is judged on its words as written where a Linux machine's .env is handed, though that
    /// .env would make its program python, and as python where a Windows machine's is. Red where the handed judgment fills
    /// every step it is handed, whatever system runs it, or fills none.
    /// </summary>
    [Fact]
    public void AMachinesValues_FillTheStepsItsSystemRunsAlone()
    {
        var file = Parse("inputs:\n  script:\n    kind: path\nsteps:\n  - name: build\n    runOn: [windows]\n    run: [['{PY}', '{script}']]\n");
        IReadOnlyDictionary<string, string> python = new Dictionary<string, string> { ["PY"] = "python" };

        Handed(file, new Dictionary<string, string>(), python, "linux");

        var refusal = Assert.Throws<HarnessException>(() => Handed(file, new Dictionary<string, string>(), python, "windows"));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"'{Path.Combine("actions", "compile", "compile.yml")}' has 1 problem(s):{Environment.NewLine}  - line 7: [\"{{PY}}\", \"{{script}}\"] places "
                + "{script} among the words of '{PY}', which is python, which runs code its words hand it (-c; its script, its first word that is no "
                + "option, or the module its -m runs); input 'script' is a path, whose value stands only as a word of its own, whole, after the name of "
                + "a program that runs none of its words as code or as a command.",
            refusal.Message);
    }

    /// <summary>
    /// The handed judgment (<see cref="ActionFileParser.RefuseHandedKinds"/>) asked with the runner's env, the values given,
    /// and the system of the machine they are that machine's .env on - Linux here, which runs every step that names no runOn.
    /// </summary>
    private static void Handed(ActionFile file, IReadOnlyDictionary<string, string> env, IReadOnlyDictionary<string, string>? given = null, string system = "linux")
        => ActionFileParser.RefuseHandedKinds(file, new ActionLineValues(env, given ?? new Dictionary<string, string>(StringComparer.Ordinal)), system);

    /// <summary>
    /// A line is judged on its words as they will run. A boolean one of whose words is empty, or a list, standing where git
    /// reads its subcommand or tar its option letters, or before that place, moves the words after it there - git {b} {x},
    /// b false, makes the agent's x git's subcommand, tar's its letters; so does one before that place (git -C {b} log {x})
    /// and a list of choices there - each refused as the file is read (red where PlainLine asks no Moves, asks it only at
    /// that place, or leaves a list out); a boolean whose words are both there, or one standing after that place, is read.
    /// A name of the runner's .env is left as written where the file is read alone, and judged as the run starts with its
    /// value filled in (RefuseHandedKinds): a program word ({PY}, {SH}) making python or sh refuses the kinded values among
    /// its words, a plain program's is read, and a word making an option that hands code (rg's --pre) refuses the value it
    /// hands (red where the run judges the program or the line on its words as written); a name an input of the step takes
    /// is the input's, over a .env value of the same name (red where the .env value fills it).
    /// </summary>
    [Fact]
    public void ALine_IsJudgedOnItsWordsAsTheyWillRun()
    {
        const string Head = "inputs:\n  x:\n    kind: name\n  b:\n    kind: boolean\n    whenTrue: log\n    whenFalse: ''\n"
            + "  both:\n    kind: boolean\n    whenTrue: log\n    whenFalse: status\n  script:\n    kind: path\n  sub:\n    kind: choice\n"
            + "    values: [foo]\n  modes:\n    kind: list\n    items: choice\n    values: [log]\nsteps:\n  - name: build\n";
        const string Stands = "whose value stands only as a word of its own, whole, after the name of a program that runs none of its words as code or as a command.";

        var git = Refused(Head + "    run: [[git, '{b}', '{x}']]\n");
        var tar = Refused(Head + "    run: [[tar, '{b}', '{x}']]\n");

        Assert.Contains("[\"git\", \"{b}\", \"{x}\"] places {x} among the words of git, which runs code or a command its options hand it", git.Message, StringComparison.Ordinal);
        Assert.EndsWith($"input 'x' is a name, {Stands}", git.Message, StringComparison.Ordinal);
        Assert.Contains("[\"tar\", \"{b}\", \"{x}\"] places {x} among the words of tar, which runs code or a command its options hand it", tar.Message, StringComparison.Ordinal);
        Assert.Contains("[\"git\", \"-C\", \"{b}\", \"log\", \"{x}\"] places {x} among the words of git", Refused(Head + "    run: [[git, -C, '{b}', log, '{x}']]\n").Message, StringComparison.Ordinal);
        Assert.Contains("[\"git\", \"{modes}\", \"{x}\"] places {x} among the words of git", Refused(Head + "    run: [[git, '{modes}', '{x}']]\n").Message, StringComparison.Ordinal);

        var read = Parse(Head + "    run:\n      - [git, '{both}', '{x}']\n      - [git, log, '{b}', '{x}']\n      - ['{PY}', '{script}']\n      - ['{SH}', -c, '{x}']\n      - [rg, '{sub}', '{x}']\n");
        var python = Assert.Throws<HarnessException>(() => Handed(read, new Dictionary<string, string>(), new Dictionary<string, string> { ["PY"] = "python", ["SH"] = "tools/measure" }));
        var shell = Assert.Throws<HarnessException>(() => Handed(read, new Dictionary<string, string>(), new Dictionary<string, string> { ["PY"] = "tools/measure", ["SH"] = "/bin/sh" }));

        Assert.Equal((HarnessExit.ConfigInvalid, HarnessExit.ConfigInvalid), (python.ExitCode, shell.ExitCode));
        Assert.Contains("[\"{PY}\", \"{script}\"] places {script} among the words of '{PY}', which is python, which runs code its words hand it", python.Message, StringComparison.Ordinal);
        Assert.EndsWith($"input 'script' is a path, {Stands}", python.Message, StringComparison.Ordinal);
        Assert.Contains("[\"{SH}\", \"-c\", \"{x}\"] places {x} among the words of '{SH}', which is sh, which runs code its words hand it", shell.Message, StringComparison.Ordinal);
        Assert.Equal((true, true), (python.Message.Contains("has 1 problem(s):", StringComparison.Ordinal), shell.Message.Contains("has 1 problem(s):", StringComparison.Ordinal)));

        Handed(read, new Dictionary<string, string>(), new Dictionary<string, string> { ["PY"] = "tools/measure", ["SH"] = "tools/measure", ["sub"] = "--pre" });

        var option = Parse(Head + "    run: [[rg, '{OPT}', '{x}']]\n");
        var handed = Assert.Throws<HarnessException>(() => Handed(option, new Dictionary<string, string>(), new Dictionary<string, string> { ["OPT"] = "--pre" }));

        Assert.Contains("[\"rg\", \"{OPT}\", \"{x}\"] places {x} among the words of rg, which runs code or a command its options hand it", handed.Message, StringComparison.Ordinal);
        Handed(option, new Dictionary<string, string>(), new Dictionary<string, string> { ["OPT"] = "--hidden" });
    }

    /// <summary>
    /// A kinded value never stands where git reads a word that chooses what it does: the action of its submodule, bisect or
    /// hook - foreach and run run a command - any word of its config, whose key names a setting some of which are commands
    /// git runs later, and the value of its merge, pull or rebase -s or --strategy (a start of its name too) or its difftool's
    /// -t or --tool or its web--browse's -b, which names the program it runs - each refused as the file is read (red where SyntaxAt reads git's
    /// subcommand alone); so is a choice at an action one of whose values runs a command (foreach), and a list of choices
    /// there, which may move a later word into it. A kinded value after an action that runs none, a choice there none of
    /// whose values runs one, and one after a strategy the person names are read.
    /// </summary>
    [Fact]
    public void AKindedValue_NeverStandsWhereGitReadsAWordThatChoosesWhatRuns()
    {
        const string Head = "inputs:\n  x:\n    kind: name\n  y:\n    kind: path\n  verb:\n    kind: choice\n    values: [foreach, status]\n"
            + "  quiet:\n    kind: choice\n    values: [status, summary]\n  modes:\n    kind: list\n    items: choice\n    values: [status]\n"
            + "steps:\n  - name: build\n";
        const string Git = "among the words of git, which runs code or a command its options hand it";

        foreach (var (line, said, input) in new[]
        {
            ("[git, submodule, '{x}', '{y}']", "[\"git\", \"submodule\", \"{x}\", \"{y}\"]", "x"),
            ("[git, bisect, '{x}', '{y}']", "[\"git\", \"bisect\", \"{x}\", \"{y}\"]", "x"),
            ("[git, hook, '{x}']", "[\"git\", \"hook\", \"{x}\"]", "x"),
            ("[git, config, '{x}', '{y}']", "[\"git\", \"config\", \"{x}\", \"{y}\"]", "x"),
            ("[git, config, user.name, '{x}']", "[\"git\", \"config\", \"user.name\", \"{x}\"]", "x"),
            ("[git, merge, -s, '{x}', main]", "[\"git\", \"merge\", \"-s\", \"{x}\", \"main\"]", "x"),
            ("[git, rebase, --strat, '{x}', main]", "[\"git\", \"rebase\", \"--strat\", \"{x}\", \"main\"]", "x"),
            ("[git, difftool, --tool, '{x}']", "[\"git\", \"difftool\", \"--tool\", \"{x}\"]", "x"),
            ("[git, web--browse, -b, '{x}', '{y}']", "[\"git\", \"web--browse\", \"-b\", \"{x}\", \"{y}\"]", "x"),
            ("[git, submodule, '{verb}', '{y}']", "[\"git\", \"submodule\", \"{verb}\", \"{y}\"]", "y"),
            ("[git, submodule, '{modes}', '{y}']", "[\"git\", \"submodule\", \"{modes}\", \"{y}\"]", "y"),
        })
        {
            var refusal = Refused($"{Head}    run: [{line}]\n");

            Assert.Contains($"{said} places {{{input}}} {Git}", refusal.Message, StringComparison.Ordinal);
        }

        var read = Parse(Head + "    run:\n      - [git, submodule, update, '{y}']\n      - [git, bisect, good, '{x}']\n      - [git, submodule, '{quiet}', '{y}']\n"
            + "      - [git, merge, -s, ours, '{x}']\n");

        Assert.Equal(4, read.Steps[0].Commands.Count);
    }

    /// <summary>
    /// A kinded value a plain program's line takes as a word of its own, whole, and a choice anywhere a person's own word
    /// stands - inside a word, in a workingDirectory, as the program where none of its values is one that runs its words -
    /// are read; so is a kinded value among the words of a program that runs code or a command only by its options where
    /// none of the line's words hands it one (git log, make -C, tar -xf), and a choice where such a program reads its own
    /// syntax where none of its values runs code there (git's subcommand); and the environment a read-inputs step fills
    /// holds the action's inputs alone, so a step's own kinded input beside a shell's line, or an action's where no step
    /// reads them into its environment, is read too, and so is a line of a program whose options hand it none. Red where
    /// such a program is read as one that runs code whatever its words.
    /// </summary>
    [Fact]
    public void AKindedValueAsAWholeWordOfAPlainProgram_AndAChoiceAnywhere_AreRead()
    {
        var plain = Parse("""
            inputs:
              report:
                kind: path
              mode:
                kind: choice
                values: [fast, full]
              flavor:
                kind: choice
                values: [make, ninja]
            steps:
              - name: inputs
                uses: harness/read-inputs
              - name: build
                workingDirectory: out/{mode}
                run:
                  - [tools/measure, '{report}', '--mode={mode}']
                  - ['{flavor}', '{report}']
                  - [git, log, '{report}']
                  - [make, -C, '{report}', all]
                  - [tar, -xf, '{report}']
                  - [git, '{mode}', '{report}']
            """);
        var own = Parse("""
            inputs:
              mode:
                kind: choice
                values: [fast, full]
            steps:
              - name: inputs
                uses: harness/read-inputs
              - name: build
                inputs:
                  target:
                    kind: name
                run:
                  - [bash, -c, ./x.sh]
                  - [tools/measure, '{target}']
            """);
        var unread = Parse("""
            inputs:
              report:
                kind: path
            steps:
              - name: build
                run:
                  - [bash, -c, ./x.sh]
                  - [tools/measure, '{report}']
            """);

        Assert.Equal(
            ("tools/measure {report} --mode={mode}", "{flavor} {report}", "target", "{report}"),
            (string.Join(' ', plain.Steps[1].Commands[0].Arguments), string.Join(' ', plain.Steps[1].Commands[1].Arguments), own.Steps[1].Inputs[0].Name, unread.Steps[0].Commands[1].Arguments[1]));
        Assert.Equal(
            ["git log {report}", "make -C {report} all", "tar -xf {report}", "git {mode} {report}"],
            plain.Steps[1].Commands.Skip(2).Select(command => string.Join(' ', command.Arguments)));
    }

    /// <summary>
    /// Where each kinded value stands is held in work linear in the file: as many inputs as lines, each line placing one
    /// inside a longer word, beside a shell's line a read-inputs step hands them all to - each refused once, and the inputs
    /// handed named once - costs steps that grow evenly with them.
    /// </summary>
    [Fact]
    public void WhereKindedValuesStand_IsHeldInWorkLinearInTheFile()
    {
        LinearWork.Holds(
            size =>
            {
                var text = new System.Text.StringBuilder("inputs:\n");

                for (var index = 0; index < size; index++)
                {
                    text.Append($"  i{index:D4}:\n    kind: name\n");
                }

                text.Append("steps:\n  - name: inputs\n    uses: harness/read-inputs\n  - name: build\n    run:\n      - [tools/bash, -c, ./x.sh]\n");

                for (var index = 0; index < size; index++)
                {
                    text.Append($"      - [tools/measure, '--out={{i{index:D4}}}']\n");
                }

                var file = text.ToString();
                var path = Path.Combine("actions", "compile", "compile.yml");

                return () => Assert.StartsWith($"'{path}' has {size + 1} problem(s):", Refused(file).Message, StringComparison.Ordinal);
            },
            50);
    }

    /// <summary>
    /// Every key the list of an action file's keys names is one the parser reads, at every level: a
    /// key listed and read by nothing would be one a file sets and nothing obeys, which the parser
    /// reports as its own defect. Each value here may well be refused; what matters is that the key
    /// was read.
    /// </summary>
    [Theory]
    [MemberData(nameof(ListedKeys))]
    public void EveryListedKey_IsRead(string where, string key)
    {
        var listed = Record.Exception(() => Parse(WithKey(where, key)));
        var unlisted = Record.Exception(() => Parse(WithKey(where, "unlisted")));

        // Checked against a key that is refused as unknown, so a change to the words it is refused in
        // fails here, rather than letting every listed key pass whether it was read or not.
        Assert.True(RefusedAsUnknown(unlisted, "unlisted"), $"an unlisted key was not refused as one: {unlisted?.Message}");
        Assert.IsNotType<UnreachableException>(listed);
        Assert.False(RefusedAsUnknown(listed, key), $"'{key}' is listed and was refused as unknown: {listed?.Message}");
    }

    /// <summary>
    /// Whether <paramref name="failure"/> refuses <paramref name="key"/> as no key of the file's, which
    /// names every key that is: a value refused for its shape says it is not a mapping, and no more.
    /// </summary>
    private static bool RefusedAsUnknown(Exception? failure, string key)
        => failure is not null && Regex.IsMatch(failure.Message, $"'{Regex.Escape(key)}' is not a [^.]+\\. Known: '");

    /// <summary>
    /// A file holding <paramref name="key"/> where <paramref name="where"/> says, with a value it may well
    /// refuse: what matters is whether the key was read.
    /// </summary>
    private static string WithKey(string where, string key)
    {
        const string Steps = "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n";

        return (where, key) switch
        {
            ("file", "steps") => Steps,
            ("file", _) => $"{key}: x\n{Steps}",
            ("input", _) => $"inputs:\n  size:\n    {key}: x\n{Steps}",
            ("step", "name") => "steps:\n  - name: x\n    run: [[cmake, --build, build]]\n",
            ("step", "run") => "steps:\n  - name: build\n    run: [[x]]\n",
            _ => $"steps:\n  - name: build\n    run: [[cmake, --build, build]]\n    {key}: x\n",
        };
    }

    /// <summary>
    /// A step that performs a predefined action runs no program, so each key only a run block reads is
    /// refused on it, by name: accepted, it would be a rule nobody applied.
    /// </summary>
    [Theory]
    [MemberData(nameof(RunBlockKeys))]
    public void AStepThatUsesAPredefinedAction_IsRefusedWithAKeyOnlyARunBlockReads(string key)
    {
        var exception = Refused($"steps:\n  - name: fetch\n    uses: harness/checkout\n    ref: main\n    {key}: x\n");

        Assert.Contains($"'{key}' applies only to a step's 'run' block; 'harness/checkout' is performed", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A step that performs a predefined action still takes what it reads: its name, action, ref, systems and needs.</summary>
    [Fact]
    public void AStepThatUsesAPredefinedAction_TakesWhatItReads()
    {
        var file = Parse("""
            steps:
              - name: build
                run: [[cmake, --build, build]]
              - name: fetch
                uses: harness/checkout
                ref: main
                runOn: [linux]
                needs: [build]
            """);

        var fetch = file.Steps[1];
        Assert.Equal(PredefinedAction.Checkout, fetch.Uses);
        Assert.Equal(["linux"], fetch.RunOn);
        Assert.Equal(["build"], fetch.Needs);
    }

    /// <summary>Each key only a run block reads.</summary>
    public static TheoryData<string> RunBlockKeys()
    {
        var data = new TheoryData<string>();

        foreach (var key in ActionFileKeys.RunBlock)
        {
            data.Add(key.Name);
        }

        return data;
    }

    /// <summary>Each key an action file, a declared input and a step take, by where it is written.</summary>
    public static TheoryData<string, string> ListedKeys()
    {
        var data = new TheoryData<string, string>();

        foreach (var (where, keys) in new[] { ("file", ActionFileKeys.File), ("input", ActionFileKeys.Input), ("step", ActionFileKeys.Step) })
        {
            foreach (var key in keys)
            {
                data.Add(where, key.Name);
            }
        }

        return data;
    }

    /// <summary>
    /// A value spelling half a character - an escape of a lone surrogate - is refused as the file, with
    /// its line, as config.json refuses one: no text can hold it.
    /// </summary>
    [Fact]
    public void AValueSpellingHalfACharacter_IsRefusedAsTheFile()
    {
        var exception = Refused("steps:\n  - name: \"b\\ud800\"\n    run: [[cmake, --build, build]]\n");

        Assert.Contains("line 2, column 11: the file is not valid YAML", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An actions directory whose walk meets a place it cannot see past is raised as the runners' actions are checked,
    /// naming the place: the harness cannot look there, which says nothing of the configuration - never a runner action
    /// that could not be read.
    /// </summary>
    [Fact]
    public void AnActionsDirectoryUntoldPastAPlace_IsRaisedAsTheActionsAreChecked_NeverAnActionThatCouldNotBeRead()
    {
        using var temp = new TempDirectory();
        var actions = Directory.CreateDirectory(temp.Combine("actions")).FullName;
        var untold = new UntoldPast(new HarnessFactory().FileSystem, actions);

        var raised = Assert.Throws<UntoldPathException>(
            () => ActionPath.RequireResolvable([new KeyValuePair<string, string>("make", "make/make.yml")], ActionsAt.Tree(actions), untold, StringComparison.Ordinal));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(actions), raised.Message);
    }

    /// <summary>
    /// Deprecated, read until it goes: a step's run written as one plain line - one command, no quote, no shell character -
    /// runs as its words split by white space, the phase handed exactly those, and every read of the file warns naming the
    /// file and the step.
    /// </summary>
    [Fact]
    public void APlainRunLine_RunsAsItsWords_AndEveryReadWarns()
    {
        var errors = new StringWriter();
        var parser = new ActionFileParser(
            new PhysicalFileSystem(FilePermissionsFactory.Create()),
            new ConsoleHarnessOutput(new StringWriter(), errors, verbose: false),
            new HostPlatform());
        var path = Path.Combine("actions", "anchors", "anchors.yml");
        const string Text = "steps:\n  - name: self-test\n    run: |\n      python3  ./anchors.py\t--self-test\n";

        var step = Assert.Single(parser.Parse(path, Text).Steps);
        parser.Parse(path, Text);

        Assert.Equal(["python3", "./anchors.py", "--self-test"], Assert.Single(step.Commands).Arguments);
        Assert.Equal(["python3", "./anchors.py", "--self-test"], Assert.Single(step.ToPhases("anchors")).Command);
        var warning = $"run: WARN - '{path}': step 'self-test' writes its 'run' as one plain line, read as "
            + "[[\"python3\", \"./anchors.py\", \"--self-test\"]] with no shell between; plain lines are deprecated and go in a "
            + "coming release - write it as that list, the official form.";
        Assert.Equal([warning, warning], errors.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// A run line holding a quote or any character a shell gives a meaning is no plain line: refused, naming the list form,
    /// never split.
    /// </summary>
    /// <param name="run">The line.</param>
    [Theory]
    [InlineData("tool 'a b'")]
    [InlineData("tool \\\"a b\\\"")]
    [InlineData("a | b")]
    [InlineData("a & b")]
    [InlineData("a ; b")]
    [InlineData("echo $HOME")]
    [InlineData("a < in")]
    [InlineData("a > out")]
    [InlineData("echo `id`")]
    [InlineData("echo (x)")]
    [InlineData("a\\\\b")]
    [InlineData("ls *.txt")]
    [InlineData("ls a?")]
    public void ARunLineWithAQuoteOrAShellCharacter_IsRefused_NamingTheListForm(string run)
    {
        var refusal = Refused($"steps:\n  - name: build\n    run: \"{run}\"\n");

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("a step's 'run' is text, which is no longer read: a command is a list of words", refusal.Message, StringComparison.Ordinal);
    }

    private static ActionFileParser CreateParser() => ActionKit.Parser();

    private static ActionFile Parse(string text)
        => CreateParser().Parse(Path.Combine("actions", "compile", "compile.yml"), text);

    private static HarnessException Refused(string text)
        => Assert.Throws<HarnessException>(() => Parse(text));
}
