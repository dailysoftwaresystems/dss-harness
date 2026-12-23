using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The runners topic says what a writesTree runner does: its legs work in place whatever localCopy says, a leg a host
    /// would run is refused before any host is measured, and so is --local-copy.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatARunnerThatWritesTheTreeDoes()
    {
        var result = HelpText.Of("runners");

        Assert.Contains(
            "A runner whose steps change files of the tree says writesTree: its legs work in their trees themselves, "
                + "whatever the leg's own localCopy or defaults.localCopy says ('help legs'), for what it wrote in a copy "
                + "the next sync would make the tree again. A leg a host would run is refused before any host is measured, "
                + "and so is --local-copy on the command.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "A run check's runner runs within the leg's own work, so it is held to the same: one that writes the tree is "
                + "refused wherever the leg it checks would work in a copy, --local-copy among them.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The runners topic says that a run check whose own runner's inputs cannot be watched was not run, and confirms
    /// nothing: the failure it was to excuse stays genuine.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysARunCheckWhoseWatchCannotStart_ConfirmsNothing()
    {
        var result = HelpText.Of("runners");

        Assert.Contains(
            "A check whose own runner's watch cannot start was not run, and confirms nothing: the failure stays genuine, and the run fails. "
                + "A check runs every step of its runner, whatever steps of the same names the leg's own run did, and "
                + "writes over nothing it judges: its logs are apart, in <leg>/checks/<runner> of the run's directory, and so are the "
                + "outputs its steps keep, in '{runArtifacts}/<leg>/checks/<runner>/<step>' - up to 0.7.2 they were kept among the "
                + "leg's own, in '{runArtifacts}/<leg>/<step>', where the leg's are read still. Two checks of one entry that name one "
                + "runner have a place each, '<runner> (1-2)' and '<runner> (2-2)': the check's place among the entry's, and how many the "
                + "entry has.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "A run check's runner writes over nothing it judges: its logs are kept in `<leg>/checks/<runner>/` of the run's directory and "
                + "what its steps `persist` in `{runArtifacts}/<leg>/checks/<runner>/<step>/`, where up to 0.7.2 it was kept among the leg's "
                + "own, in `{runArtifacts}/<leg>/<step>/`.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The runners topic names the record a resumed run skips its steps by, and the one an earlier release kept.</summary>
    [Fact]
    public void RunnersTopic_NamesTheRecordAResumedRunSkipsStepsBy()
        => Assert.Contains(
            "What a leg's steps completed is a line to a step in its run's directory, segments-<leg>.jsonl, put there as each step ends; "
                + "the segments-<leg>.json a release up to 0.7.2 kept is read where there is none, and turned into it by the next attempt.",
            Prose.Words(HelpText.Of("runners").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The runners topic says a step's run is a list of commands, each a list of words, shows one, and says each word
    /// reaches its program as written, and that text, or a list of strings, in its place is refused showing what to write.
    /// </summary>
    [Fact]
    public void RunnersTopic_SaysARunIsAListOfCommands_EachAListOfWords_AndTextInItsPlaceIsRefused()
    {
        var output = HelpText.Of("runners").StandardOutput;
        var words = Prose.Words(output);

        Assert.Contains(
            string.Join(Environment.NewLine, "  run:", "    - [cmake, --build, build]", "    - [ctest, --output-on-failure]"),
            output,
            StringComparison.Ordinal);

        foreach (var text in new[]
        {
            "A step either uses a predefined action or carries run: a list of commands, run in turn, each a list of words - "
                + "its program, then its arguments - in YAML's flow form or as a list of its own. Each command is a run line:",
            "Each word reaches its program as the file writes it, never through a shell: nothing splits, joins or trims a "
                + "word, or reads a quote, a variable or a wildcard in it. A run written as text - the form a step's lines "
                + "took until they became lists - is refused when the file is read, showing the list to write in its place: "
                + "the words that text was read as, so the list runs exactly what it ran. A list of strings where the list of "
                + "commands stands is refused too, showing both lists it may mean: one command of those words, and each "
                + "string a command written as text.",
            "Deprecated, and going in a coming release: a run written as one plain line - one command, no quote and none of "
                + "| & ; $ < > ` ( ) \\ * ? - is read as its words split by white space, with no shell, and every read of the "
                + "file warns naming the file and the step; any other text is refused, naming the list form.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic names a step's successPattern, which line it is matched against, and which of
    /// that line's streams.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatAStepsSuccessPatternIsMatchedAgainst()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        foreach (var text in new[]
        {
            "successPattern: <regular expression> what its last run line must print, besides exiting 0",
            "matched against what that line printed on standard output and standard error, a line of output at a time - "
                + "^ and $ its start and end, whether it ends in CRLF or LF, as its log keeps it - after secrets are redacted.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic lists every key a runner and an action file take, each indented to the depth
    /// it is nested at and with what it does, read from what the files are read with: a key cannot be
    /// taken without being listed here.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_ListsEveryKeyARunnerAndAnActionFileTake()
    {
        var result = HelpText.Of("runners");
        var lines = result.StandardOutput.ReplaceLineEndings("\n").Split('\n');

        foreach (var (key, depth) in Listed(ConfigKeys.Of<RunnerConfig>(), 0).Concat(Listed(ActionFileKeys.File, 0)))
        {
            var pattern = $"^ {{{2 + (2 * depth)}}}{Regex.Escape(key.Name)} +{Regex.Escape(key.Meaning)}{(key.Required ? "; required" : string.Empty)}$";

            Assert.True(lines.Any(line => Regex.IsMatch(line, pattern)), $"'{key.Name}' is not listed as: {pattern}");
        }
    }

    /// <summary>
    /// The runners topic says which stall bound a phase or step runs under, and where the order its
    /// environment is built in is given.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhichStallBoundApplies()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        foreach (var text in new[]
        {
            "The stall bound a phase or step runs under is its own stallSeconds, else its runner's, else "
                + "defaults.stallSeconds: the first of them set, where 0 means none, as does setting none.",
            "'help config' gives the order its environment is built in.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Wherever the runners topic shows how a step key is written, what it does is what 'Every key'
    /// says of it: one meaning, from one place, however many times the key is shown.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatAStepKeyDoes_InTheWordsItsListUses()
    {
        var result = HelpText.Of("runners");
        var meanings = ActionFileKeys.Step.ToDictionary(key => key.Name, key => key.Meaning, StringComparer.Ordinal);
        var shown = result.StandardOutput.ReplaceLineEndings("\n").Split('\n')
            .Select(line => SpeltKeyLine().Match(line))
            .Where(line => line.Success && meanings.ContainsKey(line.Groups["key"].Value))
            .ToList();

        Assert.NotEmpty(shown);

        foreach (var line in shown)
        {
            Assert.Equal(meanings[line.Groups["key"].Value], line.Groups["meaning"].Value);
        }
    }

    /// <summary>
    /// The runners topic says a step that performs a predefined action is refused with each key only a
    /// run block reads, naming every one of them from the list the parser refuses them by.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysAStepThatUsesAPredefinedAction_TakesNoKeyOnlyARunBlockReads()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        Assert.Contains(
            $"A step that uses {string.Join(" or ", PredefinedActions.All)} runs no program, so it takes none of the keys "
                + $"only a run block reads, and is refused with any of them: '{string.Join("', '", KeyDescription.Names(ActionFileKeys.RunBlock))}'.",
            words,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The runners topic says what a step's outputs are relative to, and what its name names, by the
    /// name a run line uses for that directory, {stepBuild}: 'its own directory' read as the action's,
    /// which workingDirectoryRoot names.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysAStepsOutputsAreRelativeToItsBuildDirectory()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        Assert.Contains("outputs: [<path>, ...] what it writes, relative to its build directory, {stepBuild}", words, StringComparison.Ordinal);
        Assert.Contains("name names its log file and its build directory, {stepBuild}; required", words, StringComparison.Ordinal);
    }

    /// <summary>
    /// The runners topic says what runOn takes - the systems quoted from the code - where a leg of
    /// another system says it left a step out, and that a leg left with no step is refused.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatRunOnTakes_AndWhatALegLeftWithoutAStepGets()
    {
        var result = HelpText.Of("runners");

        foreach (var text in new[] { "runOn: [<system>, ...]", $"of {string.Join(", ", PlatformNames.OperatingSystems)}; absent, all", "skippedSteps", "refused before anything starts" })
        {
            Assert.Contains(text, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic says where an input's value comes from, in which order, that a secret never gives it one, what
    /// becomes of one with none, what --input refuses, that a secret does not go there, that an agent's call gives a
    /// value only to an input that declares a kind, asks each path of its own policy and never stands in for the
    /// runner's own values, that where its value stands is the action file's to say as it is read, with no line read
    /// again for it, and that a working directory any value fills in out of its root is refused.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhereAnInputsValueComesFrom()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        foreach (var text in new[]
        {
            "resolved from 'run --input <name>=<value>' first, .harness-config/runner/.env second and each "
                + "input's own 'default' last; .secrets never gives one a value.",
            "A required input with none of them is refused, and so is a step naming one that is not required and has "
                + "none, naming the input and how it can have one - both before any leg is admitted (below).",
            "default its value when neither --input nor the runner's .env gives one",
            "--input takes one name=value each time it is given",
            "an empty value and a name given twice",
            "a secret stays in",
            "and is held to more: it gives a value only to an input that declares a kind, and a path it gives - each item "
                + "of a list of paths - is asked of the agent's own policy as the input's 'access' says, read unless it says "
                + "write; a value for an input .env supplies, or one named as one of the runner's secrets, is refused - an "
                + "agent never stands in for the runner's own values, which may say where its work is sent.",
            "Where its value may stand is the action file's to say as it is read (below), and its kind holds what it is, "
                + "so no line is read again for it.",

            // The file's rule for where a step runs, held of every value that fills it in.
            "The path stays under its root: one that is absolute or climbs out with '..' is refused, as the file writes it and again, "
                + "before anything runs, as the values its names are given fill it in - a person's or an agent's.",

            $"Each is refused naming the input. A host running one of the call's legs is told the values are an agent's "
                + $"and holds them so by its own values. A person's own {CommandLineInputs.Option} is held to none of these.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic says that everything a leg's runner refuses before its first step that does not wait on the
    /// leg's build is refused before a heavy leg waits for its slot, where each leg is checked and what its check's line
    /// leaves out, that a leg whose work would never start is never checked, what stays at the start because it waits on
    /// the build, and that a run check's runner is warned of rather than refusing the run.
    /// </summary>
    [Fact]
    public void RunnersTopic_SaysWhatARunnerRefusesBeforeItsBuild_IsRefusedBeforeAHeavyLegWaitsForItsSlot()
    {
        var words = Prose.Words(HelpText.Of("runners").StandardOutput);

        foreach (var text in new[]
        {
            "Everything else a leg's runner would refuse before its first step that does not wait on the leg's build is "
                + "refused before a heavy leg waits for its slot as well, by the checks the runner makes as it starts and in "
                + "their order: the steps the run selects and the leg's system runs, every input and every name a run line "
                + "holds, each program a line starts held to the tool policy, a line that starts nothing or would put a "
                + "secret in its arguments, and an action's working space git does not ignore.",
            "A leg this machine runs is checked here once its tree is synced and locked and its isolation and developer "
                + "environment are decided, right before its slot is asked for; a WSL distribution's leg by the distribution, "
                + $"sent the leg's run line without --json, {DssHarness.Core.SetUps.LegSetUps.Option} or {DssHarness.Core.Build.KeepGoing.Option} "
                + $"and with {DssHarness.Core.Application.Legs.RunnerLegs.CheckBeforeAdmissionOption}, which checks and runs nothing; an ssh "
                + "host's by the host, before it admits the leg.",
            "A leg whose work would never start - its isolation refused, or its developer environment not set up - ends "
                + "with its own line and is never checked.",
            "A step reading the build of a leg this run did not build is refused as the runner starts, after the slot, "
                + "for the build it waits on is made then; a leg that waits for no slot is checked as its runner starts.",
            "A run check's runner is checked alike, and what would refuse it is warned of rather than refusing the run: a "
                + "check runs only where a failure matches the exception it confirms, and one that starts it is refused by "
                + "it then, leaving that failure unexcused.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic says what an input may declare its value must be - its kind, what each fills a word with, its
    /// pattern, and for a list of no kind its separator and
    /// bounds - how items are counted, which declarations are refused when the file is read, and that a required input
    /// with no value, a value its input refuses and a step naming an input with no value are refused before any leg is
    /// admitted, by whose .env: a WSL distribution's checked by it before this machine asks for the leg's slot.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatAnInputMayDeclareItsValueMustBe_AndThatItIsHeldBeforeAnyLegIsAdmitted()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        foreach (var text in new[]
        {
            "An input may declare what its value must be. 'kind' says what it is, and what a run line's word that names "
                + "it alone is filled with: choice, one of its 'values', matched exactly;",
            "path, names parted by one '/' each, relative to the root of the tree its step runs in, filling the word with "
                + "the whole absolute path it names there, in the spelling of the machine that runs it, so the directory "
                + "the step runs in never changes what it names - where it declares 'exists', the tree holds it;",
            "commit, a commit's id or the start of one, 4 to 64 lowercase hexadecimal digits, read by the object's id alone - "
                + "never as a branch's or a tag's name, so one spelled in hex never answers - as the one commit whose id "
                + "begins with it, none or more than one refused: one the run is given, once, in the tree the run is started "
                + "in, before any leg is placed, every leg handed that commit's full id where every declaration of its name "
                + "takes a commit (one another declaration takes as something else is handed as given, each leg resolving "
                + "it), and each again in the leg's tree, which must hold it; filling the word, the environment and the "
                + "run's record with that commit's full id;",
            "No kind but choice holds a character a shell or a program reads specially, white space, or a leading -.",
            "A value of any kind but choice stands only as a word of its own, whole, after the name of a plain program - "
                + "one the table of programs that run an argument as code or as a command does not hold: never as the "
                + "program a line runs, inside a longer word, among the words of a shell, an interpreter, a wrapper or a "
                + "runner of a project's commands (bash -c, python, env, sudo, dotnet, cmake, npm, mvn, pytest, dart), of a program that runs code "
                + "or a command only by its options where a word of the line hands it one or a value stands where it reads its "
                + "own syntax, which chooses what it does (git -c, make SHELL=, tar's first word, git's subcommand, the action "
                + "of its submodule, bisect or hook, any word of its config, the value of its merge, pull or rebase -s, its "
                + "cherry-pick or revert --strategy, its difftool or mergetool --tool, or its web--browse --browser, --tool or "
                + "--config) but a "
                + "choice's or a boolean's none of whose words, the person's own, runs code there, of a "
                + "batch file, whatever its name, which cmd runs reading its words again as code, or of a program an "
                + "input's value names, never where a boolean one of whose words is empty, or a list, may move it - standing "
                + "where such a program reads its own syntax or before it (git {b} {x}, b false, makes x git's subcommand) - "
                + "and each line judged on its words as they will run, a program word the runner's .env fills judged as the "
                + "program its value names ({PY} naming python is python) - by this machine's .env as it stands when an "
                + "agent's leg tools are offered, which offer no inputs of a runner so refused, and before a run places a leg "
                + "this machine runs, and again as each leg's run starts by the .env of the machine that runs it - or in a "
                + "workingDirectory; and where the action has a harness/read-inputs step, "
                + "which hands its inputs to every step's environment, no line of it runs such a program, which may read "
                + "them there as code or as a command. A file that places one otherwise is refused when it is read, naming "
                + "the line; a choice stands anywhere a person's own word does.",
            "'pattern' is a .NET regular expression the whole value must match, case and all - [0-9]+ takes 12 and not "
                + "12a - which narrows a kind; and for a list of no kind, 'separator', the text between its items, matched "
                + "as written, with 'minItems', 'maxItems' or both, each at least 1.",
            "An agent's run_runner call gives an action's inputs as --input does - as typed values by the input's name, "
                + "its schema typing each name by the kinds the runners declaring it give it, a number, true or false and a "
                + "list's items as JSON writes them, a name's, a path's and a commit's form as a pattern the call is held to, "
                + "an integer's bounds as its minimum and maximum - the most a long holds where it declares none, a file "
                + "whose integer takes at least more than that and declares no maximum refused when it is read - held so "
                + "too, each reaching the run as the text --input gives, a whole number as its plain digits (7.0 and 1e2 as 7 "
                + "and 100), a list's items joined by one space and an empty list as "
                + "no text, which a host running one of its legs reads as given, though a person's own --input never gives "
                + "one - and is held to more: it gives a value only to an input that declares a kind,",
            "kind what its value is, of choice, integer, boolean, name, path, commit, list; an agent's call gives a value "
                + "only to an input that declares one",
            "An item is the text between separators with white space trimmed from either end, and one left empty is "
                + "not counted, so a separator of one space parts a run of spaces as one does and a trailing separator "
                + "adds no item.",
            "a kind no file names, a key its kind does not read, a list with no kind of item, a choice with no values, "
                + "bounds no whole number meets, an empty or unreadable pattern, a bound with no separator, a separator "
                + "with no bound and a minItems over maxItems are refused, and so is a default its own input refuses.",
            "A required input with no value, and a value its input refuses, are refused before any leg is placed, "
                + "synced, locked or admitted - a heavy run never waits for a slot to be told - naming every such input "
                + "at once, as a usage error; then a step naming an input with no value, as a configuration error; and "
                + "all of it again as each leg's runner starts.",
            "A leg this machine runs is held to this machine's .env; for a leg another machine runs, only what --input "
                + "gave is held to its input here, since that machine's .env is its own, and the rest is that machine's "
                + "to hold by its own values: a WSL distribution, whose leg this machine admits, is asked to check it "
                + "once the leg's copy is synced and before this machine asks for the leg's slot, its refusal the run's; "
                + "an ssh host checks it before it admits the leg itself.",
            "pattern a .NET regular expression its whole value must match",
            "separator the text between the items of a value of no kind, which minItems and maxItems count",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic says what a name in braces is made of, that the runner's .env values are
    /// names too, that one this leg has nothing for is refused before the first program starts, and
    /// which names an input or a value may not have.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatANameIs_AndWhichNamesAreRefused()
    {
        var result = HelpText.Of("runners");
        var words = Prose.Words(result.StandardOutput);

        foreach (var text in new[]
        {
            "refused over the whole file before the first program starts, as is one this leg has nothing for.",
            $"A name {LegPathNames.NameRule}.",
            "<value name> any value the runner's .env holds, by its name",
            "An input or a .env value named like a name above is refused, since a run line naming it would get "
                + "this tool's value while the environment held its own; so is an input whose name a run line "
                + "cannot write.",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The runners topic names the two compiler names with what each is filled in with; says a line may start with one,
    /// that a step naming one builds its leg first, when one is refused - before anything starts, and once the leg is
    /// built - and that a test invocation may name one too. The tools and admission topics count a step naming one among
    /// those that build their leg.
    /// </summary>
    [Fact]
    public async Task RunnersTopic_SaysWhatACompilersNameIs_WhereItMayStand_AndWhenItIsRefused()
    {
        var token = TestContext.Current.CancellationToken;
        var written = (HelpText.Of("runners")).StandardOutput;
        var runners = Prose.Words(written);

        foreach (var text in new[]
        {
            $"{{{LegPathNames.CompilerC}}} {{{LegPathNames.CompilerCxx}}} the C and the C++ compiler the leg's build identified: the whole path of the program CMake built with, as this machine spells it",
            "The first word must be a program declared under tools, a path in the repository, or the name of one of the leg's compilers alone ({compiler_C}, below); anything else is refused before a single step runs.",
            "starts it, a step naming {product}, {buildDir} or a compiler has its leg built first (below).",
            "A step whose run line or workingDirectory names {buildDir}, {product}, {compiler_C} or {compiler_CXX} reads what the build made or identified, so every leg of a run that runs it is built first",
            "{compiler_C} and {compiler_CXX} name what built the leg, never what a toolchain declares: the program CMake's own record in the leg's build directory names for that language - gcc on one leg and cl on another, from one run line.",
            "A line may start with one, written alone: the leg's own compiler may run though nothing declares it under tools.",
            "A declared tool is told by the name its step starts on the system it runs on: on Windows in any case, an end that starts it "
                + "(.exe, .com, .cmd, .bat - so cmake.ps1 is no cmake) and trailing dots and spaces left off, as the step's start reaches the "
                + "file; on Linux and macOS as the file is named, so cmake. or cmake.exe is no cmake "
                + "there; and an @ before it, which nothing that starts a step takes off, is another name everywhere.",
            "A leg whose project CMake does not build is refused before anything starts, naming each leg and step, since no build of it identifies a compiler;",
            "a name the leg's build has nothing for is refused once the leg is built, before its first step, saying which case it is - no compiler identified for that language, a record of one that could not be read or that names no program, or one the build runs with words after it, a launcher such as ccache given its compiler or a compiler given options: the name is a program alone, so the program and the words are named and neither is filled in.",
            "A test invocation's args, coresArgs and workingDirectory may name one too: the check made before the build lets the name stand, and it is filled in, or refused, once the leg is built - under test --no-build, from what the build already in its directory identified.",
        })
        {
            Assert.Contains(text, runners, StringComparison.Ordinal);
        }

        // The rows of its tables of names are headed by the names this tool fills in, each of them and no other: one
        // added to the code cannot be left out, and one the code dropped cannot stay.
        var rows = written
            .Split('\n')
            .Select(line => Regex.Match(line, @"^  ((?:\{[A-Za-z_]+\} ?)+) +\S"))
            .Where(row => row.Success)
            .SelectMany(row => Regex.Matches(row.Groups[1].Value, @"\{([A-Za-z_]+)\}").Select(name => name.Groups[1].Value));

        Assert.Equal(LegPathNames.All.Order(StringComparer.Ordinal), rows.Order(StringComparer.Ordinal));

        Assert.Contains(
            "runs a step or phase naming {product}, {buildDir} or a compiler on that leg's system",
            Prose.Words((HelpText.Of("tools")).StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "requires the build or runs a step or phase naming {product}, {buildDir} or a compiler, and is heavy, too,",
            Prose.Words((HelpText.Of("admission")).StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The runner topic says a leg's line names what its steps kept, as the path sync --pull takes.
    /// </summary>
    [Fact]
    public async Task RunnerTopic_SaysALegsLineNamesWhatItKept_AsSyncPullTakesIt()
    {
        var result = HelpText.Of("runner");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains("names each file its steps kept as keptOutputs, relative to the tree", text, StringComparison.Ordinal);
        Assert.Contains(
            "A leg that did not pass carries, in --json, the last lines its last failing phase printed as logTail and that phase's "
                + "name as tailPhase - a host's leg among them, whose log of that phase is brought back into this run's records as "
                + "the leg ends, named as logBroughtBack, so the whole of it is one read away here too. Each leg's line carries its "
                + "phases with their times as phases.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("sync --pull' takes to bring it back", text, StringComparison.Ordinal);
        Assert.Contains(
            "A run that kept two files whose names differ in case alone is refused so too where a host's copy finds names in any case, "
                + "which would hold the two as one, or in more than case where its file system takes the two names for one, as macOS does the two "
                + "Unicode forms of a name; so is one that kept a file and a directory whose names are one so - but not one that kept different "
                + "files below two spellings of a directory, all of which are carried; and so is a run that kept a file whose name a host's machine takes for another, as "
                + "Windows does a Linux name holding a '\\'. Each host is asked before anything is written on any, and by '--dry-run' too.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A carry lands whole or not at all. Interrupted, it takes back what it had already written - and the file it was writing, where "
                + "the host's answer never came to say whether that one landed - and says so, naming each the host would not remove, and each whose "
                + "removal it never answered as one that may have been removed:",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A file of the run already there holding the same is left, not sent again nor taken back, so carrying a run again never loses "
                + "what an earlier carry landed; stopped part way, it names the files that stood there before it and were not written over, "
                + "and which of them hold something else than the run kept, or were not compared with it before the carry ended. One that ends "
                + "once it has asked the host anything, before the host has said what it holds of the run - at that host's question or another's, "
                + "or between them - names every file of it as untold there, once, as the command ends, unless the carry was refused; a dry run "
                + "names none. Past that, it says nothing only where it had put "
                + "nothing there and was told that either none of the run stands there or every file of it stands there as it was "
                + "kept. A second interrupt ends it where it stands, the removals too, "
                + "and first names every file the host may then hold of what it carried and, beside any such, those that stood there before it, as told.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "That is each host's own carry: one that ends at a later host still says what the hosts before it were carried, which they "
                + "keep, and leaves the hosts after it as they are.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A path given to --pull is spelt plainly below the copy's root, name by name: one holding a '.', a '..' or an empty name, "
                + $"or naming the whole copy, is refused ({HarnessExit.UsageError}), naming it, before any host is asked.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A path given to --pull that ends with '/' (on Windows a '\\' too) names a directory: every file below it is brought back, each checked as a file named is and "
            + "each named in the report, as the path a later command takes. The host that holds it lists it first, and a directory that is not "
            + $"there or holds no file is refused ({HarnessExit.Refused}) before any file crosses, as is a file named that is not there, a "
            + "directory where a file is named, or a link on the way where none is followed: what stands in the pull's way, never a "
            + "command's failure. A file that changes while it is read is refused so too, where the pull reached it, nothing put in its "
            + "place: pull it again once it has settled. Each file it lists is named as that host names it, and lands read "
            + "so - its names parted at '/' alone - so one whose name this machine would take for another (on Windows a name holding a '\\', "
            + $"a ':' or a character Windows holds in no name, as a Linux host's may) is refused ({HarnessExit.Refused}), naming it, before any "
            + "file crosses, where a path given to --pull is "
            + "read as it is written, a name in it Windows holds in no name refused alike, before any file crosses, and the host "
            + "that holds the copy reads what it is asked for as this machine parted it, at '/' alone, so a Windows host refuses a "
            + $"name holding a '\\' a Linux or macOS machine gave it ({HarnessExit.Refused}), never parting it again; and "
            + "so are two files of the pull that would land as one, one over the other - a host's two spellings of a name, listed or "
            + "named, that the file system they land on finds as one: in case alone (out/A.bin and out/a.bin) where it finds names in "
            + "any case, as Windows' and macOS' do, or in more than case where it takes the two names for one, as macOS does the two "
            + "Unicode forms of a name; two hosts' files alike (out/x.bin from each); two hosts' two such spellings of one name; or a file where another is below a directory of that name (out/a and "
            + "out/a/b.bin), in one spelling or two such, which can never both land - one host's and another's, one host's own two, or a path "
            + "--pull names where a host lists files below it, or names below a file a host lists "
            + $"({HarnessExit.Refused}), naming the place and the hosts - a host's own two first, each by whoever spelt it, --pull or "
            + "that host, as the host spells it - a dry run's too. Different files below two spellings of a directory "
            + "(Out/a.bin and out/b.bin) all land, in the one directory there. "
            + "--pull-by-host lifts two hosts' clashes alone: it lands each host's files under the host's kind and name in the tree "
            + "(ssh/pi/out/x.bin or wsl/pi/out/x.bin, the name the configuration gives the host, so a wsl and an ssh host of one "
            + "name land apart), each named in the report where it landed, a host's name this machine "
            + $"cannot hold as one name refused ({HarnessExit.Refused}) before any file crosses; a host's own two such "
            + "spellings of a name, or a path named in another such spelling than its host lists it, stay refused with it. Every file below it is brought back, however many and however much "
            + "they hold together, each in a request of its own; what the files listed hold - every host's together, each host's pull listed "
            + "before any host's file crosses - is weighed against the room free where they land, and "
            + $"a pull with no room for them is refused ({HarnessExit.Refused}) before any crosses, naming both, nothing brought back from any host.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A link along the path named, file or directory, is followed as it is spelt - a build directory pointed at "
                + "another volume is ordinary - but never into a place the isolation hides from every command: one that "
                + $"leads there is refused ({HarnessExit.Refused}), nothing read. A link below a directory named is never followed: it is named, "
                + "and nothing is brought back for it. The host hides its own isolation's places, asked once for the pull; a "
                + "host that reaches this machine's files - a WSL distribution, through its mounts of the drives - hides this "
                + "machine's too, where it reaches them: it answers what /proc/self/mountinfo lists, and this machine judges which "
                + "of its places each mount really opens, and each place it hides alike, as the system opens it - a drive letter "
                + "as what subst or a mapping puts it over, with every folder below the share the mapping names, a share this "
                + "machine serves as the folder its share table gives it, a device's prefix as the drive or share it names, a drive "
                + "mounted whole as its root (C:\\), never its letter alone, which Windows reads as the directory current on it, then "
                + "every link, junction, mount point and short name on its way as the system names the place opened, only what the "
                + "system says is not there passed over - and holds each place by its long names from each place its volume is mounted at and, for each of its names with a short "
                + "8.3 form of its own, by the long names before it then that short one, hidden whole (all a short name holds, "
                + "never more through the long one; a place on another machine's share has its short names asked of that machine, "
                + @"over the network), and by both names of a distribution's own files, \\wsl$ and \\wsl.localhost; "
                + "it hands the host each place below each mount that holds it, each mount that lies inside one whole "
                + @"(C:\Users\<u>\.ssh as /mnt/c/Users/<u>/.ssh, and as /home/<u>/win/.ssh below a bind mount of C:\Users\<u> "
                + "there), and a place in that distribution's own files as its own path; a table that cannot be read, a mount of "
                + "this machine's files whose place it does not say - a virtiofs mount - one whose place cannot be told here - a "
                + "server whose name cannot be resolved to an address, a share whose folder this account may not read, a drive letter standing for "
                + "nothing, a place or an entry on its way that is no whole path, which is never opened, or that cannot be opened "
                + "or named - a hidden place whose place or short "
                + "names cannot be told, or a place WSL 1 mounts twice from its root refuses the pull. A share's folder is read from "
                + "this machine's share table, which Windows tells an account logged on to this machine, and any other only as a "
                + "member of its Administrators, Power Users, Print Operators or Server Operators group; WSL's own mounts are of drive "
                + "letters, which need no share table. A host over ssh, which reaches none of them, is handed none, this machine's not "
                + "read for it. Where a place it would hide is one no reader can tell - a variable naming no whole path - the whole "
                + "pull is refused, every host's, before any copy is written or read; a hidden place whose opening or short names "
                + "cannot be told is held by every spelling told and as given, and the isolation refuses it, naming it and why, at "
                + "its start - so every launch and execution - and for every pull; this machine's are read for a pull naming any "
                + "host that reaches them, so one of them refuses a pull from hosts over ssh along with it, naming the hosts that "
                + "reach them.",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A pull that stops part way - a file gone or changed as it was read, a host that stopped answering - fails naming each file it had brought back, which stays "
            + "where it was written, and each it had not.",
            text,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The runner topic says a file of any size crosses to a host or back, one larger than a piece a piece at a time, each
    /// checked, and put in place once all of it has arrived as it was read: held whole inside one request, a file past about
    /// 767 MiB was refused, and the topic named that bound.
    /// </summary>
    [Fact]
    public void RunnerTopic_SaysAFileOfAnySizeCrosses_APieceAtATime()
    {
        var text = Prose.Words(HelpText.Of("runner").StandardOutput);

        Assert.Contains(
            $"A file of any size crosses, whichever way it goes. One larger than {SyncServe.LargestBatch.ToString(CultureInfo.InvariantCulture)} "
            + "bytes crosses a piece of that many at a time, a request each, and is never held whole on either side: each piece is "
            + "checked against the hash the side that read it took, and the file is put in place only once every piece has arrived "
            + "and what they hold together is what the whole file was read as.",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("is refused by name before anything is sent", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Architecture says a pull's room is weighed for every host's pull together, each listed before any host's file
    /// crosses, and that one with no room is refused (13) with nothing brought back from any host - one composition, whose
    /// one-copy case is a pull from one copy, so a row of either guards both.
    /// </summary>
    [Fact]
    public void Architecture_SaysAPullIsWeighedForEveryHostTogether_BeforeAnyFileCrosses()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "what they hold, every host's together - each host's pull listed, one listing a host, before any host's "
                + "file crosses (`SyncService.ListedForPullsAsync`) - is weighed against the room free where they land "
                + "before any crosses (`SyncService.RefuseWithoutRoomFor`: a pull with no room for them is refused, 13, "
                + "naming both, nothing brought back from any host and nothing there changed) - one composition, whose "
                + $"one-copy case is a pull from one copy (`{nameof(SyncService)}.{nameof(SyncService.PullAsync)}`)",
            architecture,
            StringComparison.Ordinal);
    }

    private static IEnumerable<(KeyDescription Key, int Depth)> Listed(IReadOnlyList<KeyDescription> keys, int depth)
        => keys.SelectMany(key => Listed(key.Keys, depth + 1).Prepend((key, depth)));

    /// <summary>A step key shown as it is written, then what it does: '  outputs: [&lt;path&gt;, ...]  what it writes'.</summary>
    [GeneratedRegex(@"^  (?<key>[A-Za-z]+): \S.*?  +(?<meaning>\S.*)$")]
    private static partial Regex SpeltKeyLine();
}
