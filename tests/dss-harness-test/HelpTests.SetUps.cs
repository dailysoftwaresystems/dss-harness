using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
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
    /// The set-ups topic, asked for by any of its names, says how a set-up is declared - its commands lists of words, in
    /// turn, never one string - what up and down run and exit with, and what a run asked to set up does with one; config
    /// names setUp, and exec no longer.
    /// </summary>
    [Theory]
    [InlineData("setups")]
    [InlineData("set-up")]
    [InlineData("up")]
    [InlineData("down")]
    public async Task SetUpsTopic_SaysHowOneIsDeclared_RunByHand_AndAroundARun(string topic)
    {
        var token = TestContext.Current.CancellationToken;
        var result = HelpText.Of(topic);
        var text = Prose.Words(result.StandardOutput);


        foreach (var said in new[]
        {
            "config.json names each set-up under setUp, with the commands that bring it up and down:",
            "\"up\": [\"docker\", \"compose\", \"-f\", \"e2e/compose.yml\", \"up\", \"-d\", \"--wait\"],",
            "A command is a list of words: its program, then its arguments, each one string, handed to the program as written - no shell between,",
            "A list of commands runs each in turn, each once the one before it exited 0:",
            "{ \"command\": [\"./seed.sh\"], \"workingDirectory\": \"e2e\", \"env\": { \"SEED\": \"small\" } }",
            "A list holds words or commands, never both. A command written as one string, as up to 0.7.2, is refused, naming the list "
                + "of words it was read as - the list to write in its place.",
            "Each {name} in a word, a workingDirectory or an env value is filled in with that input's value, a word staying one word "
                + "whatever the value holds;",
            "dssharness up <name> run its up commands on this machine, each at the root of the tree or at its own workingDirectory",
            "dssharness down <name> run its down commands there",
            "up and down stream what its commands write and exit 0 where every one exits 0, and 20 where one exits anything else, the "
                + "commands after it not run;",
            "A command that cannot start, is not let start or is stopped ends the commands with its code, naming it, each command "
                + "that ran before it - what those brought up stays up - and each not run; one stopped once it had started is among "
                + "those that ran, with no exit code. A line of down's that cannot be written - its own, or one a command of it prints - "
                + "or a process slot a command of it held that cannot be given back leaves none of its commands unrun: each such is "
                + "said, with why, after what ran, a place first, and down then exits 16 where every command exited 0, or 13 where a place this tool cannot "
                + "see past kept the line from being written or the slot from being given back, and 70, whatever the commands came to, "
                + "where a defect of this tool's is among them.",
            "A line of up's that cannot be written - its own, or one a command of it prints, once that command has ended - ends up "
                + "there, with that failure's code, 16 where the output failed, for one line or several; each such line of that command's "
                + "said with it, a place first, and what ran said under --json. An up command whose process slot cannot be given back, "
                + "or a line of which met a place this tool cannot see past once it ended, ends up there too, said by how it exited and "
                + "then what was met: where it exited 0, with the code of what was met - 13 for such a place, 70 for a defect of this "
                + "tool's; where it exited otherwise, 20, its failure, a place among what was met included - 70 where what was met holds "
                + "a defect of this tool's - what was met said after it.",
            "--json answers on every exit with the values the set-up was given and each command that ran, its words as a list, its "
                + "exit code - null where it was stopped before it exited - and how long it took, then the words of each not run; "
                + "where the commands stopped, or a line of up's or down's could not be written or a slot of theirs given back, the code "
                + "and the line that say why come first, and a refusal has every member there, holding nothing.",
            "test and run bring them up only when given --set-up; without it a run runs as it did.",
            "so its commands must be safe to run twice.",
            "'set-up <name> up (1/2)', 'set-up <name> up (2/2)' where a list runs more than one, as a runner's step of several lines is named.",
            "the run exits 21 where nothing failed. A line said as they come down that cannot be told - the output failing - is said, "
                + "with why, in the record of the set-up being let go, every one of them in order, the first a down command prints "
                + "under --verbose that cannot be among them, each after it only in its log, and what that log does not hold, where it "
                + "cannot be made or written; and every down command still runs and every set-up still comes down.",
            "--input name=value gives an input its value, once per input, over its default;",
            "\"projects\": [ { \"name\": \"core\", \"test\": { \"all\": { \"setUp\": [\"e2e\"] } } } ]",
            "and 13 where a command a leg would run could not run on its system",
            "Where a run's step holds a leg's work inside the operating system's isolation under agentPolicy.isolation required "
                + "('help agent-clients'), the leg's set-ups' commands run outside it from an empty directory outside every tree - but "
                + "one that names a workingDirectory of its own, there - so a relative argument is read there and finds nothing of the "
                + "tree, and a command whose program, working directory, variable or any word names a place in a tree the agents wrote "
                + "- a script of the repository's among them - fails the leg (failed, a refusal of the run, never a skip), nothing brought up. "
                + "So does one whose PATH - its own env's, the "
                + "leg's environment's or this tool's, the machine's program directories around it, read by the walk of a PATH alone, "
                + "never as a value - names a directory that is no whole path "
                + "(an empty entry on Linux and macOS, the current directory there), "
                + "which the command reads where it starts and each program it starts where that one stands, so where it leads cannot "
                + "be told before it runs, or one in such a tree, or whose program - the file of its name this tool starts from that "
                + "PATH, the first there that would run (on Linux and macOS, one with an execute bit) - leads "
                + "through a link into one, or whose wrapper - env, timeout, sudo - runs such a program, found on the PATH it hands "
                + "it, or env's -P names for it, or, on Windows, in the directory it starts in, where Windows looks before the PATH, "
                + "or one named by its name where that PATH cannot be told, past sudo or env's -i or lone '-' - name that one by its whole "
                + "path - or whose wrapper's words the table of programs does not read, one of them an option that may give its command a "
                + "PATH of its own, env's -P behind it among them, or where the way to such a directory, or to that program, cannot be told past a place this "
                + "tool cannot see past - a directory it may not look in, a place it failed to open, a link whose target it cannot "
                + "read or follow, as on Linux one that is no UTF-8 - naming that place: only links that lead round to each other, "
                + "and a text that is no path, lead nowhere and are let through - but on Linux and macOS a directory of that PATH "
                + "past one this tool may "
                + "not search is passed over, as the system's own search for a program passes it over, unless the command's program "
                + "is found there; and on Windows, which passes a folder this tool may not open on the way to a place it "
                + "may, such a directory and its program there are read where the system opens them by their own paths, a directory "
                + "it is denied there passed over too, as is a file this tool would not start, and a program there that will not open, "
                + "or a directory that will not open for another reason, refused, for where it opens cannot be told.",
            "So does one a word of which names a place by a home or a variable a program may expand - one starting with ~, or "
                + "whose value after its first = does, or one holding $ or a %NAME% - or whose program, or the command a wrapper "
                + "runs, runs code its words hand it - sh -c, python -c, node -e, awk, pwsh, cmd - for what that code reads cannot "
                + "be told: give each command a shell's line ran as one of the set-up's own, its cd as their workingDirectory and "
                + "its variables as their env, or run a script of your own outside every tree ('help agent-clients' says every "
                + "reason).",
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        var config = Prose.Words((HelpText.Of("config")).StandardOutput);

        Assert.Contains("setUp what a run brings up around its work and down after, by name", config, StringComparison.Ordinal);
        Assert.DoesNotContain(" exec ", config, StringComparison.Ordinal);
    }

    /// <summary>
    /// up's and down's --json, as each command's own --help describes it, carries the code and the line that say why first
    /// where a line of either could not be told or a process slot of theirs given back - never of down's line alone, for an
    /// up ends there too, and a down's slot is kept as its line is. Red where the description names the line alone.
    /// </summary>
    [Theory]
    [InlineData("up")]
    [InlineData("down")]
    public async Task UpAndDownsJson_SaysTheCodeComesFirstWhereALineOrASlotOfTheirsFailed(string command)
    {
        // A command's own --help is built by the command line from where it declares the command, so only the tool itself
        // prints it.
        var described = await CliRunner.RunAsync([command, "--help"], TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, described.ExitCode);

        // Read as prose: a description is wrapped to the terminal, with its continuation indented.
        Assert.Contains(
            "as JSON, on every exit: where the commands stopped, or a line of up's or down's could not be told or a process slot of theirs "
                + "given back, after the code and the line that say why.",
            Prose.Words(described.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The README's row for up says a command runs at the root of the tree or at its own workingDirectory, written as an
    /// object; and the architecture calls each of a set-up's commands a command, never the line it no longer is, and says
    /// which values of its variables are refused for naming a directory that holds a tree - a variable naming the files a
    /// program loads code from, or a program's options, read word by word - as the confinement reads them
    /// (SetUpConfinement.Placed), and what one past a folder Windows passes is refused for (SetUpConfinement.OpenedProgram),
    /// and which directory there is passed over (SetUpConfinement.DirectoryOpensAt); and both say which words of env's hand its
    /// command no PATH, and that one naming a PATH behind a wrapper whose words are unread is refused (ProgramTable.SearchingAt).
    /// Red where either says the old form.
    /// </summary>
    [Fact]
    public void TheReadmeAndTheArchitecture_SayWhereASetUpsCommandRuns_AndWhichOfItsValuesAreRefused()
    {
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "run the `up` commands `setUp` declares for it, in turn, each at the root of the tree or at its own `workingDirectory` - each a "
                + "list of words, its program and then its arguments, with no shell (`[\"docker\", \"compose\", \"up\", \"-d\"]`), or an object "
                + "of `command`, `workingDirectory` and `env` (`{ \"command\": [\"./seed.sh\"], \"workingDirectory\": \"e2e\" }`), or a list of "
                + "such commands,",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "its `workingDirectory`, a value its own `env` or the leg's environment gives it but its PATH (a place in a tree, or - for a "
                + "variable naming the files a program loads code from, or one of a program's options, read word by word - a directory holding one too),",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains("nor a set-up's command said as one that could not run (`LegSetUps`)", architecture, StringComparison.Ordinal);
        Assert.Contains("a set-up's command refused naming the place,", architecture, StringComparison.Ordinal);
        Assert.Contains(
            "refused where the directory or that program opens in a tree (`SetUpConfinement.OpenedDirectory`, `OpenedProgram`), and, naming the "
                + "walk's place, where that program cannot be opened, as one this user is denied, or the directory for any reason but that one "
                + "- or a tree it may open in for any reason (`SetUpConfinement.OpenedTree`) - for where it opens cannot be told. A directory this "
                + "user is itself denied there, as another account's folder on a machine's PATH, is passed over as on Linux and macOS "
                + "(`SetUpConfinement.DirectoryOpensAt`), as is one where nothing is there to open: the denial hides no tree, for a place is opened "
                + "by where it leads, past every folder and link on its way, and each tree is this user's own, which it opens. A program a start "
                + "takes in such a directory is read by its own path all the same.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a line of it that cannot be written, or a process slot a command of it held that cannot be given back, leaves none of its commands "
                + "unrun: each such is said, with why, after what ran, a place first, the code `16` where every command exited `0` - `13` where a place this "
                + "tool cannot see past kept it from being written or given back, `70` where a defect of this tool's is among them whatever "
                + "the commands came to - and `--json` with that `exitCode` and `summary` first;",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "a line of it that cannot be written - its own, or one a command of it prints, once that command has ended - ends it there, with "
                + "that failure's code, `16` where the output failed, for one line or several; each such line of that command's said with "
                + "it, a place first; a command whose own output could be read no more ends it there with `3`, unmeasured - the code every "
                + "command shares (`help exit-codes`) - what ran said; "
                + "a command whose process slot cannot be given back, or a line of which met a place this tool cannot see past once it ended, "
                + "ends it there too, said by how it exited and then what was met - where it exited `0`, with the code of what was met, `13` "
                + "for such a place, `70` for a defect of this tool's; where it exited otherwise, `20`, a place among what was met included - "
                + "`70` where "
                + "what was met holds a defect of this tool's - what was met said after it; with `--json`, on every exit, each command that ran - `command`, its words as a list, `exitCode` (`null` where "
                + "it was stopped before it exited), `durationSeconds` - under `ran`, and the words of each not run under `notRun`, where the "
                + "commands stopped, or a line could not be written or a slot given back, after the `exitCode` and `summary` that say why,",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "past `sudo`, which may hand its command one of its own, or past `env`'s `-i` or lone `-`, which hands none: name that program by its "
                + "whole path - or where a word may give such a wrapper's command a PATH of its own, `env`'s `-P` behind it among them;",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "a word by which an unread wrapper may give its command a PATH of its own is refused (`ProgramVariables.GivesPath`), and so is one of a "
                + "program it may run that names the PATH that program looks its own command up on, or of an env whose own words its row does not read "
                + "(`ProgramTable.SearchingAt`: env's `-P`, apart, glued or in a cluster, among env's own words where its row reads where its command "
                + "begins, any word after it where it does not).",
            architecture,
            StringComparison.Ordinal);
        Assert.DoesNotContain("a set-up's line", architecture, StringComparison.Ordinal);
    }

    /// <summary>
    /// The help and the architecture say what an interruption leaves of a leg's set-ups: each down command runs to its end
    /// however long it takes, and only a second interruption, which ends the process, leaves one up - saying first which it
    /// may leave and the command that brings it down (LeftByAHardStop). Red where either says a bound on the bringing down,
    /// or that nothing says what is left up.
    /// </summary>
    [Fact]
    public void TheHelpAndTheArchitecture_SayWhatAnInterruptionLeavesOfALegsSetUps()
    {
        var topic = Prose.Words(HelpText.Of("setups").StandardOutput);
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "Interrupted, what came up comes down all the same, each down command run to its end however long it takes, the wait for them told "
                + "every 5 minutes. Only a second interruption ends that, the process with it: it names each set-up it may leave up and the "
                + "command that brings it down, and the next leg that needs one lets go of the ended run's hold and brings it up again.",
            topic,
            StringComparison.Ordinal);
        Assert.Contains(
            "Only a second interruption, the hard stop, ends that, the process with it: nothing of the run says anything from then on, so the "
                + "one who ends it says, before it does, each set-up a leg here may leave up - brought up or joined, and neither down nor left "
                + "to the other legs that use it - with the `down` command, and its values, that brings it down (`CommandInterrupts`, asking "
                + "`LeftByAHardStop`, which a leg tells its own while it has them, `LegSetUps.AroundAsync`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "its second is the system's hard stop, what it may leave up said first (`TerminalSignals.StopAtTheFirst`, `LeftByAHardStop`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a second interrupt is the hard stop, what it may leave up said first (`LeftByAHardStop`).",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The architecture says what a line that cannot be told leaves: as a leg's set-ups come down, every down command run,
    /// every set-up down and every hold let go, the line said in its set-up's record (LegSetUps.LettingGo) - one held and
    /// never tried given one then (SetUpFact.NotTried); of a typed down, every command run and the line said after them
    /// (SetUpReport.Unsaid); of a typed up, its end there, what ran still said under --json (RaisedDocuments); of a change of a
    /// record every process of the machine decides by, what
    /// the change took given back (MachineWideFile.Update); and of a phase, its child run on and its log whole
    /// (PhaseRequest.Unsaid), and what it raises together read as one failure where each is (KnownCauses.EachIs).
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysWhatALineThatCannotBeToldLeaves()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var said in new[]
        {
            "Every line said as they come down - each set-up's, that wait's, the line of a hold reclaimed as the leg lets its own go "
                + "(`SetUpHolds.Leave`), and what a down command's run says beside its log, its output echoed under `--verbose` among it, and "
                + "what that log does not hold where it cannot be made or written (`PhaseRequest.Unsaid`) - is told through one keeper "
                + "(`LegSetUps.LettingGo`, over the one a typed `down` tells its own through, `BringingDown`): one that cannot be told, the "
                + "leg's output failing, ends neither the letting go nor the wait part way, nor is it any command's failure - it is said in the record of "
                + "the set-up being let go, every such line in the order tried and each with why, and kept as what letting the set-ups go met, "
                + "and every down command still runs, every set-up still comes down and every hold is let go. A down command whose slot's ask fails of anything but a place "
                + "or a defect of this tool's - memory that ran out among it, for what it brings down holds this machine's - runs without one, told why (`UnansweredSlots.FreeSlotAsync`); one whose ask meets a defect does not run, said in "
                + "its set-up's record as what kept it from being let go, and the defect is raised once every set-up is let go, beside whatever else letting "
                + "them go met and after the refusal of the run the leg's line carried, `70` (`LegSetUps.AroundAsync`).",
            "A line of a typed `down` that cannot be told, its output failing - its own, its slot's, one a command of it prints, or a "
                + "wait's deep below its commands, for a child's output to end among them (`BringingDown.TellingWaits`, which a leg letting its "
                + "set-ups go opens too) - or a slot a command of it held that cannot be given back leaves none of its commands unrun: each is told, or given back, through the keeper a leg's set-ups come down by (`BringingDown.Tell`, through each command's own keeper of its "
                + "lines, `BringingDown.Command` - the one shape of a command's lines either way, `ICommandLines`, an up's `UntoldLines`), and the "
                + "answer says each that could not be, and why, after what ran, a place first (`SetUpReport.Unsaid`, `BringingDown.Met`, `SetUpReports.Render`): commands "
                + "that each exited `0` then end `16`, or `13` where a place the walk could not see past kept the line from being told or "
                + "the slot from being given back, any "
                + "other end keeps its code - and `70`, whatever they came to, where what was met holds a defect of this tool's, which is never "
                + "hidden behind another end (`KnownCauses.MeaningAmong`) - and `--json` has that `exitCode` and `summary` first. One that raises past its commands' causes - a failure of a file, a "
                + "defect of this tool's - raises it with what bringing it down had met beside it, that end first (`KnownCauses.BesideFailure`), the "
                + "answer saying both. An `up` ends where a line of it cannot be "
                + "told - one a command of it prints, or its warning of what that "
                + "command's end could not reach, once that command has ended, so what ran says how it exited, each kept with "
                + "what it was by the one keeper a phase's lines are kept by (`UntoldLines`) - that failure raised, beside every "
                + "other line of that command's that could not be told, a place first - and so is any end of that command but a "
                + "stop, a line of it that could not be told raised beside it, a stop's said after it; a stop raised together with a defect "
                + "is none (`KnownCauses.StoppedWithoutDefect`), its lines and what giving its slot back met raised beside the two, `70` - "
                + "carrying the stopped form of `up`'s "
                + "document, which the session the command runs in answers with in place of its front end's empty one "
                + "(`RaisedDocuments`): `--json` still says each command that ran and each not run. A failure of its output is raised "
                + "in code `16`, for one line or several, never a defect's (`KnownCauses.UnplacedInOtherWords`). A command of an `up`, or of a "
                + "leg's set-up's up, whose program ended of itself and whose process slot then cannot be given back, or a line "
                + "of which met a place the walk could not see past, is said by how it exited - where a leg's log is, where it "
                + "failed - and then what it met, part by part, each by what it was, in the order raised, in one spelling "
                + "(`SetUpCauses.AfterItEnded`, each part carried with what it was, `UntoldLines.Of`, a leg's told its program's "
                + "end by `PhaseRequest.Ended`): what giving its slot back met as that, and a line said beside its output that "
                + "could not be told - its output echoed, a warning - as that line, never as the slot's, whether or not the "
                + "command held one. One that exited `0` ends there by what was met, `13` for a place, `70` for a defect of this "
                + "tool's; a typed one that exited "
                + "otherwise ends as its failure, `20` - `70` where what was met holds a defect of this tool's - what was met "
                + "said after it and carried (`SetUpReport.Unsaid`), for a refusal would hide what it came to.",
            "A set-up the leg held and never tried - one before it did not come up - did nothing and is said nowhere, unless letting "
                + "it go met something: its record then says it was not tried, and what was met (`SetUpFact.NotTried`).",
            "What such a change says - a hold, a slot, the run lock or a directory reclaimed from a process that ended - is said once the "
                + "file is let go, the change standing by then, and only where the change wrote its list: a take refused, or a question that "
                + "writes nothing, says none of what it would have (`MachineWideList.Update`). A change made inside another's - the repository's "
                + "lock file inside this machine's record of holds on hosts' copies - hands what it says to the outermost change, said once every "
                + "file and claim is let go, never while one is held; where the outermost change fails, what the changes inside it said is said "
                + "still, theirs standing. So is what a sweep of the child sessions, or of a run's graph, warns of while it holds the run's "
                + "record (`MachineWideFile.Afterwards`): a reader that stopped reading what the tool prints would else hold that record from "
                + "every other process. Where a line cannot be told, the output failing, what the change took "
                + "is given back and the line's failure raised after it (`MachineWideFile.Update`): a hold, a place in line, a lock or a "
                + "directory never stays with a run that was never told it has it.",
            "A line a phase says beside its log - one of its child's echoed, a warning, what giving its process slot back says - that cannot "
                + "be told ends nothing part way: the child runs on, its log is kept whole, a line not echoed ends the echo of its stream alone, "
                + "the other echoed on until a line of its own cannot be (`Echoes`, the one rule of it, which a typed set-up's command's echo "
                + "keeps too), and every such failure is raised together once the phase has ended - a place the walk could not see past above "
                + "the others, none dropped for another - beside what ended it, or handed to work that goes on whatever it is "
                + "(`PhaseRequest.Unsaid`).",
            "Several raised together are made in one step, however many (`KnownCauses.Together`, which what bringing set-ups down met, the "
                + "parts of a way out and what a leg's dispatch met for its process's asks (`DispatchedShards.Keep`, each gathered first and "
                + "made once) are raised by too): each kept beside those before it, and what they come to read once over all of them, in work "
                + "linear in how many there are.",
            "A catch that takes one failure of a kind takes several raised so together where each is of it, and passes them where one is "
                + "not (`KnownCauses.EachIs`): a build under its floor, a set-up's command and an agent's tool call read them so.",
        })
        {
            Assert.Contains(said, architecture, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The one interface of a typed set-up's command lines says each keeper's rule for Echo and Say: an up's keeps a line it
    /// could not tell as what that line was, or as giving a slot back; a down's keeps the failure into what bringing the
    /// set-up down met, in its own words, what the line was unread. Red where either says one keeper's rule for both.
    /// </summary>
    [Fact]
    public void TheCommandLinesInterface_SaysEachKeepersRule()
    {
        var lines = Prose.Document("src", "DssHarness.Core", "Output", "ICommandLines.cs");

        Assert.Contains(
            "its failure kept by the /// keeper's rule - an <c>up</c> command's as what <paramref name=\"said\"/> names (<see cref=\"UntoldLines\"/>); a /// "
            + "<c>down</c> command's into what bringing the set-up down met, in the failure's own words, <paramref name=\"said\"/> /// unread",
            lines,
            StringComparison.Ordinal);
        Assert.Contains(
            "keeping what that raises by the keeper's rule - an /// <c>up</c> command's as what <paramref name=\"said\"/> names, or, where "
            + "<paramref name=\"slot\"/>, as what giving a process /// slot back met (<see cref=\"UntoldLines\"/>); a <c>down</c> command's into "
            + "what bringing the set-up down met, in the /// failure's own words,",
            lines,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The setups topic, the README's up and down rows and the architecture say a set-up command whose own output could be
    /// read no more ends up or down with 3, unmeasured - the code every command shares, from its one constant - never a file
    /// failure's 16. Red where any of them leaves 3 unsaid for up or down.
    /// </summary>
    [Fact]
    public void TheHelpReadmeAndArchitecture_SayAnUpOrDownCommandWhoseOutputCouldBeReadNoMore_EndsThree()
    {
        var help = Prose.Words(HelpText.Of("setups").StandardOutput);
        var readme = Prose.Document("README.md");

        Assert.Contains(
            $"A command of up or down whose own output could be read no more ends them there with {LegExit.InputsMoved}, unmeasured - the "
                + "code every command shares ('help exit-codes') - what ran said, and down's what bringing it down had met said after it, 13 "
                + "where that holds a place this tool cannot see past.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "a place first; a command whose own output could be read no more ends it there with `3`, unmeasured - the code every command "
                + "shares (`help exit-codes`) - what ran said; a command whose process slot",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "`summary` first; a command whose own output could be read no more ends it there with `3`, unmeasured - the code every command "
                + "shares (`help exit-codes`) - what ran said, what bringing it down had met said after it, `13` where that holds a place this "
                + "tool cannot see past |",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "a set-up's `up` or `down` among them, ended there with `3`, the code every command shares, what ran said",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }
}
