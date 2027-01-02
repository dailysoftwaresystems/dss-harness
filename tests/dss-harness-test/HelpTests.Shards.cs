using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The shards topic, asked for by either of its names, says how a leg's tests are split, dealt, held to what they were
    /// dealt and recorded, and how many run at once on a machine and in a run - every runner's name, bound and file as the
    /// code has it.
    /// </summary>
    [Theory]
    [InlineData("shards")]
    [InlineData("shard")]
    public void ShardsTopic_SaysHowTestsAreSplit_WhatTheyComeTo_AndHowManyRunAtOnce(string topic)
    {
        var text = Prose.Words(HelpText.Of(topic).StandardOutput);

        foreach (var said in (string[])
        [
            "--shards <n>, and shards on a workflow's test step ('help workflows'), split the tests of each leg into n shards, an integer from 1 to 64.",
            "over the leg's one build, its one tree and one instance of each of its set-ups. Absent, or 1, a leg's tests run in one process.",
            "--isolated-shards, and isolatedShards on a step, are reserved beside them alone, and refused: each shard's own set-ups are not supported yet.",
            "What is dealt is a unit: one test for ctest, GoogleTest, Catch2, doctest, Boost.Test, mocha, jasmine, pytest and unittest; one test "
                + "class for .NET's runners and PHPUnit; what its list says for a shard form; and one source file for each of the others, for each "
                + "project of Playwright's that has it.",
            "What says how they are split is one of " + string.Join(' ', TestShardStrategies.All.Select(strategy => strategy.Runner))
                + " A shard form is the invocation's own, for any runner, and is asked before every other: see 'A form of its own'. "
                + "The rest are told by what the invocation runs. xUnit v3's own executable is known by",
            "So are a GoogleTest program, by any option that begins with --gtest_, and a Catch2 one, by a reporter given its own file, as "
                + "xml::out=r.xml, by an option such as --rng-seed or --allow-running-no-tests, or by one of its options given its value after a "
                + "blank in one argument, as '--order decl' from catch_discover_tests, which only Catch2 reads so:",
            "So are a doctest program, by an option only doctest takes, with its dt- prefix or without, as --test-case=* or --subcase=x, and a "
                + "Boost.Test one, by one only Boost.Test takes, as --run_test or --catch_system_errors; never by one another program may take "
                + "too, as --test-suite= or --log_level. None of them is a command another runner below is known by from how it starts.",
            "dotnet is known by its test command. For the rest, see 'How a runner is started'.",
            "Any other runner is refused, 10, before anything is built. So are one that may be either of two, and a command that could not be split "
                + "as it stands, naming what to change:",
            "Where no one of them says how its tests are split, the refusal says how a way is built.",
            "What only a listing of the leg's build can tell fails that leg alone, 20, before any of its tests runs:",
            "So does a listing that says none of the tests it names would run, as ctest says of those that are DISABLED, GoogleTest of those "
                + "named DISABLED_ where nothing may ask for them, Playwright of those marked to be skipped, Boost.Test of those it lists as "
                + "disabled, mocha of those its dry run says are pending, and xUnit v3's own runner of those its code skips and, from 4.0, of "
                + "explicit ones it is not asked for.",
            "No other runner's listing says it, and nothing says it of a test that is skipped only as it runs: there, every "
                + "job of a --shard matrix may pass with no test of theirs run, where the whole run would not.",
            "Each shard's runner is given every unit the shard was dealt, however many they are",
            "VSTest reads none, and neither does a ctest before 3.29",
            "Nor do jest, vitest, Dart's runner, Flutter's, PHPUnit, doctest, Boost.Test, mocha, jasmine, node --test, Cypress, Pest, pytest and "
                + "unittest, nor a GoogleTest program built with Abseil's flags, which is found by asking it.",
            "What every shard is given is made ready before any starts, so what its runner cannot be given is refused before any test runs.",
            "A test application that runs its own tests is given their classes, or else their methods, where it takes either as xUnit v3 does "
                + "and the leg's command gives it no filter that goes with neither; else it is given their ids.",
            "has other ids in each, so where ids are what is given it is refused, by name.",
            "So is a test whose id the application would read as something else: one that is empty, begins with '-' or '@', begins or ends with "
                + "a blank, or stands between two quotation marks or two apostrophes. One that holds a quotation mark, as NUnit's of a case "
                + "given a text, is given on the command line, in as many processes as command lines hold them.",
            "jest, vitest, Playwright, mocha, jasmine, Cypress, PHPUnit, Dart's runner and Flutter's are known where what a shard is given is "
                + "sure to reach them.",
            "Pest is known where php is given its file, vendor/bin/pest or vendor/pestphp/pest/bin/pest, or where its own program is started. "
                + "node --test is known where node is given --test before any file; pytest where it is started itself or by python -m pytest; "
                + "and unittest by python -m unittest - python or Windows' py, past the version py takes as its first word - and in no "
                + "other way.",
            "Of several --test-case it reads the last, so the shard's takes the place of the command's. A name written across two lines is "
                + "listed with a blank for the break, and the shard dealt it runs nothing of it and is red: name such a test on one line.",
            "A test it lists as disabled runs where its path is named, so it is dealt to no shard. A test that depends on another has that "
                + "one run first in its own shard, which no listing says: such a shard is red, naming it: run those without shards.",
            "Neither jasmine nor node --test writes a report that names each test's file, so each shard of theirs runs a reporter of this "
                + "tool's through the runner's own reporter option, and unittest a program of this tool's that calls unittest's own main with "
                + "the command's arguments.",
            "pytest is given its shard's node ids, which must be of files below where its tests start, and its report is read by the names "
                + "pytest reports them by;",
            "Each pytest empties its --basetemp as it starts, so each shard is given one of its own, last, over any its command, addopts or "
                + "PYTEST_ADDOPTS gives. A configuration's verbosity_test_cases, which pytest reads over --verbosity for its listing, is "
                + "overridden where it is set.",
            "A file of arguments its command names (@) is read in its place, by the version it says asked "
                + "--version once as its tests are listed: one that is no final release from 9.0.0 through 9.2 refuses the split.",
            "unittest is given its shard's test ids, of discover too.",
            "Each of them is given its ids after a lone --, which its parser honours, and pytest an id that begins with '-' or '@' from ./ as "
                + "well: it reads a file of arguments after -- too.",
            "Cypress is the one runner whose way rests on its documentation and its source alone: nothing of it was measured. Its spec files "
                + "are found by the specPattern its configuration's e2e block writes plainly, or by Cypress's default where it writes none, as "
                + "Cypress's own search finds them: no '*', '?' or '**' is the first '.' of a name the pattern does not write, '**' with anything "
                + "else in its part is one '*', a directory named is every file below it, a link is followed where it leads, and node_modules and "
                + "*.hot-update.js are left out where Cypress leaves them out. Each is a run of its own, read back from the report of the junit "
                + "reporter as of the one spec it was given, which is given it by its path with what Cypress reads there as more than a character "
                + "written as that character alone. The block is read from the one object the configuration exports, itself or given to "
                + "defineConfig, written out whole: a configuration that exports anything else, or spreads another object into it, is refused, as "
                + "is one beside another of Cypress's configuration files, a pattern computed, or holding [ ] ( ) ! | \" or \\ (but on a Windows "
                + "leg), braces that are not a choice parted by ',' or that stand elsewhere than in its last name after a '*' or '?' there or in "
                + "one that holds '**', a path from the root or a directory named '.' or '..', and as are --component and --project. Cypress takes "
                + "what the block's setupNodeEvents returns as its configuration, so one is read where the block writes it out: one that returns a "
                + "value, changes its config or hands it on is refused, as is one the block gives by a name or a call, and so is a configuration "
                + "that writes additionalIgnorePattern, by which Cypress leaves spec files out, and a variable of the leg's environment that "
                + "Cypress reads as its specPattern, excludeSpecPattern or additionalIgnorePattern, as CYPRESS_SPEC_PATTERN: such a leg is split by "
                + "a shard form of its own (below). A leg is refused too where Cypress's own search fails: where it follows a link back into where "
                + "it walks, at every depth, round until the system stops it, walks a file or reads a directory that cannot be read, looks at a "
                + "link that leads round to itself (on a Windows leg, only where its look ends), or, but on a Windows leg, looks below a file, "
                + "through a link or not; and where what it would look at cannot be looked at or followed here, a place an isolation hides among "
                + "them, or on a Windows leg is, or leads through, a file's link to a directory or a directory's link to a file.",
            "doctest's filter is a wildcard matched byte by byte, the case of ASCII letters aside,",
            "A name with a '*' or '?' that another name could match is given by its place among the tests listed, by --first and --last beside "
                + "the command's own filters; every other by its name. On Windows, whose programs read their command line in the system's code "
                + "page, a name beyond ASCII is given as a pattern with a '?' for each byte beyond ASCII, and by its place where that could match "
                + "another. The tests of a run of consecutive places are dealt to one shard, which runs them in one process.",
            "--quiet, with which it writes none, is refused.",
            "Its listing lists every test whatever the command's own --run_test chooses, so one is refused, and so is --result_code=no, with "
                + "which it passes whatever its tests came to. No report of its says what a test took: its tests are dealt by how many they are.",
            "A program on Windows reads its command line in the system's code page, and Boost.Test matches a name's UTF-8: there a part of a path "
                + "beyond ASCII is given by the ASCII it begins with and a *, or a * and the ASCII it ends with, where that names no other test or "
                + "suite beside it, and as it is where none does, which a code page other than UTF-8 reads otherwise: that shard is red.",
            "so spec files, --helper and --require named on its command line are refused, and a shard that defines a spec its listing did not "
                + "name is red, naming it.",
            "node --test's files are found as Node finds them, by their names - on Windows and macOS a name with a wildcard in Node's pattern "
                + "whatever the case of its letters, and never below a directory whose name begins with a dot; a pattern on its command line is "
                + "refused, for it would be guessed at. TypeScript's files are among them where Node strips their "
                + "types: as --strip-types (--experimental-strip-types) and its 'no-' form say, in NODE_OPTIONS or on the command line, and where neither does, "
                + "they are. Node is 22.18.0 or a later one of 22, or 24 or later, as node --version says as the files are listed; any other is refused. "
                + "Each shard prints with the reporter that version's whole run prints with: tap of 22, spec from 24 on.",
            "doctest, Boost.Test, mocha and jasmine print no summary of a shard's, for its report takes its place: a process of theirs whose "
                + "report was read whole and names every test it was dealt is held to that and to its exit, and not to successPattern.",
            "Its file's class is found by Pest's own rule from the files below its test directory: one it lists that no file there is named "
                + "as fails its leg.",
            "Each file below {resultsDir} is read as a report of every test its process met: a TRX, JUnit XML, the XML of Catch2, doctest or "
                + "Boost.Test, the JSON of jest, vitest, Playwright or mocha, or Dart's JSON lines.",
            "dart test, dart run test or flutter test, or any of them after fvm",
            "where there is a file called test it would run that, and is not known.",
            "Nor is fvm given what cmd reads as its own, for it hands what it is given to cmd.exe there unquoted.",
            "A script counts where it is one command of plain words",
            "so one with a pre or a post script around it is refused; a Composer script is started as it is.",
            "pnpm and yarn given a -- are not known, for what they do with it depends on their version.",
            "A batch file is started by the system's cmd.exe, its path and each argument quoted as they need, so one under "
                + "'Program Files (x86)' starts and is handed each shard's filter as it is, PHPUnit's and Pest's among them. One given a '%', "
                + "a '\"' or a control character, which no line carries to it as it is, is never started.",
            "GoogleTest's filter holds no name that has a ':', '*', '?' or '-' in it.",
            "Catch2's holds none that is empty, of several lines, begins or ends with '*', or begins with exclude:.",
            "so those tests are in one shard, and each shard's tests stand in place of the specs that chose them.",
            "One built with its Bazel support reads TESTBRIDGE_TEST_ONLY in place of its specs, splits its tests again where TEST_SHARD_INDEX, "
                + "TEST_TOTAL_SHARDS and TEST_SHARD_STATUS_FILE are all set, and writes a JUnit report to XML_OUTPUT_FILE, and nothing says how "
                + "it was built: an environment that sets those, or BAZEL_TEST, is refused.",
            "A command of either starts one test program: one that starts several, as a script that hands its args to each, has each write its "
                + "list over the one before it, and its listing fails, as what it printed does not agree with that list.",
            "jest, vitest, Dart's runner and Flutter's are given their shard's files in place of the ones their command names.",
            "vitest is 3.0 or later: nothing would show that the shards of an older one ran every file between them.",
            "Each of those files, and each of node --test's and Cypress's, whose path begins with '-' or '@' is given from ./, which names the "
                + "same file, so that none is read as an option or a file of arguments. vitest takes no word after a lone -- for a file to test, "
                + "so a command that gives one is refused.",
            "node --test reads each file it is given as a pattern of its glob, so each '*', '?', '[' and '(' of a shard's "
                + "file is given as the class of it alone, as '[*]'; a file whose braces Node would expand, or that holds a '\\', is "
                + "refused as its files are listed, naming it.",
            "Playwright is 1.59 or later, whose list of tests takes a file whole.",
            "A test left marked only keeps the rest of its shard from running, and that shard is red.",
            $"They end with {new DartShards().NoTests} where they find no test",
            "that passes where another shard here ran a test, and fails where --shard runs it alone.",
            "Every run of one of them writes a file that the others' compilers start from, so the shards of one leg run one at a time,",
            "and why, where they ran one at a time (oneAtATime) -",
            "PHPUnit is 11.5 or later: 10 is refused, for its listing passes over what its command chooses.",
            "so the shard is red, naming the test it wanted: run those without shards.",
            "What else a command writes, as coverage, each shard writes where its args say.",
            "anywhere else, one shard's takes the place of another's. A least coverage is asked of each shard alone.",
            "An invocation whose test section has a shard says itself how its tests are split, in its runner's own terms, and is split by that and "
                + "by nothing else. Nobody needs to write one.",
            $"and the workflow {UnshardedLegs.Workflow} builds one for a leg, and does nothing else ('help workflows'): dssharness run-orchestrator "
                + $"{UnshardedLegs.Workflow} --input {UnshardedLegs.LegInput}=<leg> --input {UnshardedLegs.ShardsInput}=<n>",
            "Each writes it once it was shown to hold, as below, on every leg that would use it: each that takes the same test settings, with the "
                + "same runner, args and working directory, on a system of one it was built for.",
            "A line is one test, by the name its report gives it; or its unit's name, a tab and that name, and then may be a tab and the "
                + "test's file, from where the tests start, which says which unit holds a test a change reaches where every line names one. "
                + "A name holds no tab. Nothing is filled in here",
            $"{{{ConfiguredShardStrategy.UnitsName}}} is the path of a file that holds the names of the shard's units, one to a line; "
                + $"{{{ConfiguredShardStrategy.ShardName}}} is which shard it is, from 1; and {{{ConfiguredShardStrategy.ShardsName}}} how many there are",
            "list is always given. {units} is in run or in env; and {resultsDir} in args, in report, or in a value of env that does not hold {units}. "
                + "What names anything else is refused as config.json is read; a brace that is meant is written twice. A system's own form takes the "
                + "place of the shared one whole.",
            "A test whose name is in two units fails its leg, for no report would say whose ran.",
            "Nothing in an ordinary run shows that the list names every test: what it leaves out is run by no shard, and no shard is red for it.",
            "and --prove-shards holds the shards to the whole command. Use it again whenever the runner, or what lists its tests, changes.",
            "Once every shard passed, it runs the leg's whole command - with report, and each value of env that does not hold {units} - in one "
                + "process more, on all of the leg's cores, which takes a process slot as a shard does.",
            "each they missed is named, and each they added. It is red too where there are fewer units than the shards asked for, and tests enough "
                + "for them all: its list must name smaller units.",
            "--prove-shards needs --shards of 2 or more, all of them run here, and a form on each leg: it is refused, 10, with --shard, and for a "
                + "leg that has none,",
            $"kept for each leg in {TestCosts.FileName} beside the tree's runs; one never timed weighs by how many tests it names, a theory one however many rows it has.",
            "Only Playwright says the tests of a file, so the others' files that were never timed weigh alike.",
            "A leg whose units fill fewer shards than were asked for runs one shard for each, and its line says so.",
            "With --shard the units are dealt by those names alone, whatever was timed",
            "Its line, and listing in --json, say a fingerprint of the units and tests it dealt: the jobs of one matrix ran every test between them "
                + "only where they all say the same.",
            "A number above --shards is refused, 10, before the build;",
            "so a shard they do not reach fails its leg after it, before any test runs",
            "a RUN_SERIAL test runs once every other shard's tests have ended, one process at a time.",
            "A ctest entry runs a program, and which tests it holds is that program's to say, asked only where the tests a change reaches are "
                + "chosen: then each entry whose command a strategy above knows by its own options, as --gtest_filter=..., --test-case=... or "
                + "the one argument '--order decl' catch_discover_tests gives each entry, and no other "
                + "strategy by how it starts, is weighed by its program, and nothing of it runs. The filters of GoogleTest, doctest, "
                + "Catch2, Boost.Test and xUnit.net's own runner are read here as each framework reads its own: the program is listed choosing every test, once for all "
                + "the entries that start it, and each entry holds what its filter chooses of that listing, so the listings are as many as the "
                + "programs however many entries the discover functions give. The report each entry is given to write - as XML_OUTPUT_DIR, "
                + "JUNIT_OUTPUT_DIR and OUTPUT_DIR have each write its own - is taken off with its filter, and where it is written refuses no "
                + "entry: no listing writes one. Boost.Test's program is drawn as a tree too (--list_content=DOT), "
                + "for its filter runs what a test depends on. Not read, so the entry lists itself: a GoogleTest file of options, a Catch2 spec "
                + "that may name a tag alias or a file of specs beside specs, a filter beyond ASCII on a Windows leg, and of xUnit.net a VSTest filter, "
                + "the testing platform's filter options, a query one of whose segments holds a '[' after its start, which its parser reads as a "
                + "name's and its help as a trait's, a filter beyond ASCII, and any filter of a program one of whose names holds a dotless i "
                + "or a long s, which runtimes fold differently. A "
                + "shards run lists ctest alone. An entry whose command names no such option - the bare program, a script, a program of its own "
                + "environment - one its framework's listing is refused for, as a Catch2 spec that begins with / on a Windows leg, which Catch2 "
                + "reads there as an option, and xUnit.net's tests given as it serialized them (-run), or one whose "
                + "listing fails, as where a second Catch2 file of specs has the program refuse it, or of an xUnit.net before 4, is "
                + "known to none. It is chosen where its program, or the script its command names by its path, runs what changed, as CMake says "
                + "what the program is made of and links, and otherwise, where nothing tells, is said by name; the other entries are chosen as if it "
                + "were not there. An entry whose command names a changed file by its path is chosen, whatever reads the file.",
            "What a .NET test's author marks never to run beside another is kept too, read from the built test assembly, for no listing says it.",
            "Classes of one xUnit collection, or that share a key of TUnit's NotInParallel, are in one shard.",
            "runs once every other shard's tests have ended, one process at a time, and so does each class of an assembly that says its tests run one at a time.",
            "Where an assembly cannot be read, its leg's shards run one at a time, and its line says why.",
            "Tests of one of pytest-xdist's groups (@pytest.mark.xdist_group) are in one shard, and so are the files of a Playwright project whose workers are 1.",
            "A leg's shards run one at a time, its line saying why, where its author has its tests run so:",
            "jest and vitest are asked what their configuration gives them too:",
            "Tests under one of TUnit's ParallelLimiters are in one shard, for one process alone keeps to it.",
            "A runner's own order, which no author's mark asks for, is not kept:",
            "its reports name every test it was dealt and no other.",
            "is red, and every unit it did not report whole is named - a file where no report says it was loaded, or names a test of it, but "
                + "Playwright's; and so is one that reported a test it was not dealt, each named with the shard it was dealt to, as listed and not "
                + "chosen, or as never listed.",
            "Where a work item's changes choose a leg's tests, the units dealt are those chosen: listed once on the leg's build, as its command "
                + "runs them - what its excludes, a host's own and its labels leave out left out - with the unit each name given for the item is "
                + "found in: as it is written, a unit's name or a test's name that listing holds, never given to the runner as its filter nor "
                + "read as a pattern, for an agent wrote it.",
            "A name the listing holds neither way runs nowhere, said on the leg's line - a unit its runner lists only where it is named, as a "
                + "test case disabled by default, among them.",
            "A leg run whole is listed to find them too.",
            "A leg the changes leave whole is dealt every unit its command runs; one they choose none of is skipped-not-selected, and so is the "
                + "one shard --shard asks for that the units chosen, dealt, do not reach.",
            "A leg whose command has its runner collect its tests by what the codebase graph does not read - pytest given -c, --config-file, "
                + "--rootdir, -p of a plugin it loads, or -o of python_files, python_classes or python_functions - has its line name each option (not -c or --config-file of a file that names tests as the configuration above them does and whose addopts give none of these), and each unit it lists "
                + "that is told to hold no test the graph knows, none of which is chosen for it.",
            "A unit is chosen by the name its runner lists it by: of .NET a class, each time it is run with types or values of its own - "
                + "NUnit's Cart<Int32>(\"eu\") - among them. Where which tests a unit holds cannot be told, and it may hold one a change "
                + "reaches, the leg's line names it with why, and it is not chosen for it - one named for the item runs: "
                + "a unit whose test's file a form's list does not name, an NUnit fixture given "
                + "a name of its own, and, for a test reached no unit is told to hold, as one whose name code makes, each unit told to hold "
                + "no test the graph knows.",
            "need not match successPattern where another of the leg's does, or where --shard runs one shard alone.",
            "A shard its machine did not take never hides one that is red: the leg is red, and says both.",
            "one phase, as long as at least one of their processes ran; and one digest, each failure in it naming its shard.",
            "A red shard of doctest, Boost.Test, mocha or jasmine names its failed tests there from its report, which takes its console's place, "
                + "read as test.results are.",
            "The whole command its shards are held to is in that verdict, that time and that digest, and not in that count,",
            "from before the listing until the last process has ended, and its set-ups come up once.",
            "Every test a red leg's shards report red is named too, however many, each with the unit of the listing that holds it and the shard "
                + "that ran it - the whole command's with none - beneath the table and in --json under red; a unit a shard did not report whole "
                + "says which of them are red is not known whole ('help legs').",
            $"and so for the whole command its shards were held to, as {LegWhole.Name}, with the number of its tests.",
            "--json also has every unit a shard did not report (unreported), every test it was not dealt (undealt), and every test whole has that "
                + "the shards did not run as it did (missed) and the reverse (added).",
            "the log of every red shard, and of a red whole command, is brought back from a host that ran its leg.",
            "Each shard is a unit of the process class of its machine's dispatch queue ('help admission'), whether or not the machine declares admission:",
            $"There are as many as processes says ({AdmissionSettings.MachinesProcessors} where nothing says).",
            "A shard holds its slot only while its processes work, and gives it back however they end;",
            "Where the machine declares admission, its leg holds one heavy slot for all its work.",
            "a shard that would run beside another of its leg's starts only while the memory in use is below maxMemoryPercent, read as it asks and "
                + "again as it is about to start.",
            "It waits for that holding neither a slot nor its turn within the run, and gives both back where the memory rose as it waited for them.",
            "Where none of its leg's runs, a shard starts whatever the memory, so a leg always gets on.",
            "nothing that holds a process slot waits for what another command may hold - a slot of either class, memory or room.",
            $"is told of the slot its shard holds, in {LegAdmission.ProcessSlotVariable}: its own shards run under that slot, one at a time, and ask for none.",
            "A heavy leg of it waits for its own command's legs to give it a slot, and only while no other command's leg is ahead of it in line; "
                + "the memory and the room are decided as they are first read. What that does not let start is not-admitted at once.",
            "A leg in a WSL distribution works on this machine, whose slots nothing there can ask for. It builds and lists its tests holding none. "
                + "Once its shards are ready it asks the command that sent it there how many may run at once, and starts none before it is told.",
            "That command waits for one slot, and takes each other that is free, up to one for each shard, while the memory is below the limit. "
                + "It holds them until the last process of the leg's shards has ended, which it is told.",
            "it holds them until what runs the leg there has ended, and says that it waits for that. An ssh host gives the shards of the legs "
                + "sent to it its own slots.",
            $"A workflow's test step, as its {WorkflowStepTypes.ShardForm} step, takes one of its run's maxParallelProcesses for each shard, "
                + "of those free as it starts, and always at least one. "
                + "Its legs together run no more shards at once than it took, wherever they run: where the run has one, as it has unless it says more, "
                + "they run one shard at a time between them all.",
            "One in a WSL distribution or on an ssh host asks for its turns together, once its shards are ready, and holds them until the last has "
                + "ended: one that it waits for, and each other that is free, up to an equal share of them for each of the run's legs.",
            "validate-workflow names each test step that asks for more shards than its maxParallelProcesses.",
            "The cores a leg's tests are given are divided between the shards that may run at once, and each is given at least one.",
        ])
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        Assert.Contains($"results/test/{LegShard.NameOf(1, 4)}/ its reports", text, StringComparison.Ordinal);
        Assert.Contains($"test.{ShardedTests.Listing}.log the listing;", text, StringComparison.Ordinal);
        Assert.Contains($"test.{LegWhole.Name}.log the whole command the shards were held to results/test/{LegWhole.Name}/ its reports", text, StringComparison.Ordinal);

        // The form it shows holds, with each key one has.
        var shown = HelpText.Of(topic).StandardOutput;
        var form = JsonSerializer.Deserialize<ShardForm>(
            shown[shown.IndexOf('{', shown.IndexOf("\"shard\": {", StringComparison.Ordinal))..shown.IndexOf("  list    follows", StringComparison.Ordinal)],
            JsonConfigOptions.Default)!;

        Assert.DoesNotContain(typeof(ShardForm).GetProperties(), key => key.GetValue(form) is null);
        Assert.Empty(ConfiguredShardStrategy.Misread(
            TestInvocationResolver.InvocationFor(new TestConfig { All = new TestInvocation { Runner = "ownrunner", SuccessPattern = "ok", Shard = form } }, PlatformNames.Linux)));
        Assert.All(
            typeof(ShardForm).GetProperties(),
            key => Assert.Contains($"\n  {JsonConfigOptions.Default.PropertyNamingPolicy!.ConvertName(key.Name),-8}", shown, StringComparison.Ordinal));
    }

    /// <summary>
    /// The README, the architecture document and the workflows topic say what shards do where each speaks of it, as the
    /// code has it: what a workflow's step takes of its run, what a red leg's entry holds, who asks the queue, what each
    /// runner's tests are listed and given by, and why nothing waits for ever. So do they, and the config topic, of a form
    /// of its own: what it says, what shows that it holds, and how it comes to be.
    /// </summary>
    [Fact]
    public void TheReadmeTheArchitectureAndTheWorkflowsTopic_SayWhatShardsDo()
    {
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");
        var workflows = Prose.Words(HelpText.Of("workflows").StandardOutput);
        var config = Prose.Words(HelpText.Of("config").StandardOutput);

        foreach (var (text, said) in ((string, string)[])
        [
            (config, "A test invocation's shard says how its tests are split into shards, for a runner whose tests nothing else says how to split: "
                + "its list, run, env and report, in that runner's own terms ('dssharness help shards'). Nobody needs to write it."),
            (config, "It is the one key of this file that a workflow's run writes, and only once every leg that would use it was shown to run in "
                + "its shards what its whole command runs."),
            (config, "which nothing but a test invocation's args, results and shard form may name,"),
            (readme, "A test invocation's `shard` form says how its tests are split, in its runner's own terms:"),
            (readme, "and the engine writes the form, the one key of `config.json` a run writes."),
            (readme, $"`dssharness run-orchestrator {UnshardedLegs.Workflow} --input {UnshardedLegs.LegInput}=<leg> --input {UnshardedLegs.ShardsInput}=<n>`."),
            (readme, "Nothing in an ordinary run shows that a form's list names every test: one it leaves out runs in no shard, and none is red for it."),
            (readme, "a leg is red where the two did not run the same tests, each as often and each as one that ran or did not, naming each."),
            (readme, "one whose `shards` nothing says how to split, in a workflow with no `shard-form` step to keep a way, does not hold, and the problem gives the step to add"),
            (readme, "This tool ships two: the implementation workflow, which the config `init` creates declares, and `shard-tests`,"),
            (readme, "used by its rounds, by its recovery and by the workflow that builds a way to split tests,"),
            (readme, "each way to split tests that its workflow's `test` steps need for their `shards` and nothing gives (`unsharded`),"),
            (readme, "`shard-form`, a leg step too, which writes a shard form, and nothing else, into the `config.json` of the agent's worktree its `in` names,"),
            (readme, "or, where each of them passed and the whole command they were held to ran other tests, that as `whole`,"),
            (workflows, "a workflow with a test step whose shards nothing says how to split ('help shards') has a shard-form step, which keeps a way once "
                + "it is built - the problem names the legs, and the step to add, as the shipped workflow has it;"),
            (workflows, "unsharded, each way to split tests ('help shards') that a test step of the run's workflow needs for its shards and nothing gives, "
                + "as {leg, legs, program, shards}: the first leg asked for that needs it, every leg that would use it, what runs their tests and the "
                + "most shards any step asks of them;"),
            (architecture, "each test it chooses on a line, by the name its report gives it, or by its unit, a tab and that name, and then may give a "
                + "tab and the test's file from where the tests start: every file a unit's lines name is the unit's (`TestUnit.Sources`), and a test "
                + "a change reaches is held by the units of its file (`Holding`), as no name of a form's could say; a unit a line of which "
                + "names no file is told to hold none, and is named on the leg's line, chosen for no change (`SourceFiles.MayHold`). A line's tabs part its columns, so a name holds none, and a line of "
                + "more columns is refused."),
            (architecture, "A form they know nothing of, and a test its list leaves out is in no shard, while every shard passes."),
            (architecture, "units so large would let a form that splits nothing pass for one that does."),
            (architecture, "What the whole command came to is a part of the leg's verdict, its time and its digest as each shard is (`TestsRan`), and no part of its count."),
            (architecture, "and never in the one all systems share: a leg on a system it was not tried on would read that."),
            (architecture, "so no leg runs by a form it was not shown to hold on, and one that cannot be run keeps it from being kept."),
            (architecture, "It is the one key of the configuration a run writes, and only its own text of the file changes (`ConfigText`)."),
            (architecture, "for an agent may write nothing that says what runs (`AgentPolicy.WorktreePolicyWrites`)."),
            (architecture, "The file that is folded is the one it was tried in:"),
            (architecture, "a check in a loop whose items are read so opens a round of the run (`FlowUpdateGates.RoundOpenedBy`),"),
            (architecture, "answers such a result itself, refused and with its legs, where none failed and its form was not shown to hold,"),
            (architecture, "and the problem gives the step to add (`FlowShards.WaysStep`), which a test holds to the shipped one."),
            (architecture, "This tool ships two (`WorkflowTemplates.ShippedWorkflows`),"),
            (readme, "[--shards n [--shard i]] [--prove-shards]"),
            (readme, "`--shards` runs each leg's tests in that many processes at once, 1 to 64, and `--shard` that one of them alone"),
            (readme, "Heavy legs and shards are each granted their class's slots by deficit round-robin over their tenants"),
            (readme, "The agent class is shown with its capacity, and asked by no unit yet."),
            (readme, "each says a fingerprint of what it dealt, and they ran every test between them only where those are the same."),
            (readme, "Dart's and Flutter's shards run one at a time, and their leg's line says why."),
            (architecture, "So no two of one leg's shards run at once (`TestListing.OneAtATime`)"),
            (architecture, "or, on Windows, one that `fvm` hands on holds what cmd.exe reads as its own (`RunnerStart.Reread`)."),
            (architecture, "a batch file of it refused only given to `php`, which prints it as text;"),
            (architecture, "(`OptionValues`, the one owner of how an option is given one)"),
            (readme, "is declared with the `=` that ends it, and refused without it."),
            (readme, "A shard whose reports lack a test it was dealt, or hold one it was not, is red, its units and tests named, whatever it exited."),
            (readme, "A shard of doctest, Boost.Test, mocha or jasmine, whose report takes the place of the summary its runner prints, is held to "
                + "that report and its exit in place of `successPattern`, and a red one names its failed tests in the digest from it."),
            (readme, "and Boost.Test's by how many there are, for no report of its says what a test took."),
            (architecture, "which never takes a command another strategy knows by how it starts, nor a ctest or `dotnet test` one, so no two "
                + "strategies claim one command by an option's name."),
            (architecture, "Each pytest empties its `--basetemp` as it starts, so each shard is given one of its own beside its results, last on "
                + "its line, which pytest reads over any the command, its configuration's `addopts` or `PYTEST_ADDOPTS` gives."),
            (architecture, "A file of arguments its command names (`@`) is read in its place "
                + "(`PytestRules.Expanded`), the version asked of pytest with `--version` once as its tests are listed, "
                + "before which nothing is read of it - no split is refused for what it gives, and it is what pytest collects by. A version "
                + "that is no final release from 9.0.0 through 9.2 (`PytestRules.Unknown`) refuses the split, naming both."),
            (architecture, "No report says what a test took, so its units are dealt by how many they are."),
            (readme, "A runner started by `npx`, `npm`, `pnpm`, `yarn` or Composer, or by a script of the project's, or `dart run test` or fvm, is known where what a shard is given is sure to reach it."),
            (readme, "a test for ctest, GoogleTest, Catch2 3, doctest, Boost.Test, mocha, jasmine, pytest and unittest; a test class for `dotnet test`, on VSTest or on Microsoft.Testing.Platform, for xUnit v3's own executable and for PHPUnit; a source file for jest, vitest, Playwright, Pest, `node --test`, Cypress, `dart test` and `flutter test` - is dealt to one shard"),
            (readme, "Pest is known where PHP is given its file or its own program is started, `node --test` where Node is given `--test` before any file, pytest where it is started itself or by `python -m pytest`, and unittest by `python -m unittest` - `python` or Windows' `py`, past the version `py` takes as its first word - and in no other way."),
            (readme, "one verdict - a red shard's before that of one its machine did not take -"),
            (readme, "`processes` of them, or as many as its logical processors where nothing says, whether or not it declares `admission`"),
            (readme, "a leg in a WSL distribution takes its shards' together, from before the first starts until the last has ended, and one for each "
                + "heavy program it runs whole, as each runs."),
            (readme, "A run's `maxParallelProcesses` holds the shards of all its legs, wherever they run."),
            (readme, "starts only while the memory is below `maxMemoryPercent`, which it waits for holding nothing"),
            (readme, "No shard that holds a slot waits for another command's, nor does a command its tests start, so one slot of each is enough for every command to end."),
            (readme, "stays apart across shards too; the order a runner keeps with no such mark does not. Run `dssharness help shards` for the rules."),
            (readme, "one names each `test` step that asks for more `shards` than the `maxParallelProcesses` it counts against"),
            (readme, "what it did not report (`unreported`), what it reported and was not dealt (`undealt`) and its own log"),
            (readme, "`maxParallelProcesses` - of which a `test` step with `shards`, as a `shard-form` step, takes one for each, of those free as it starts and at least one"),
            (readme, "for a leg whose tests ran in shards each of them that did not pass, as `shards`"),
            (readme, "each red leg's failing log, and each of its red shards', in the step's directory"),
            (workflows, "maxParallelProcesses - of which a test step with shards, as a shard-form step, takes one for each, of those free as it starts and at least one, and any other step that runs legs one -"),
            (workflows, "and each test step that asks for more shards than the maxParallelProcesses it counts against."),
            (workflows, "A red leg whose tests ran in shards ('help shards') also carries, in shards, each of them that did not pass: which it is (s2of4), its verdict, why, the units it was dealt and did not report (unreported), the tests it reported and was not dealt (undealt), and its own log."),
            (workflows, "the log of each red leg's phase that did not pass, and of each of its shards that did not, whole"),
            (architecture, "Heavy legs and shards ask it, each class a line of its own in one implementation (`ClassLine`)"),
            (architecture, "so no shard is ever counted among the heavy legs"),
            (architecture, $"started on Windows through `contain-exec {ContainExec.Utf8Option}`"),
            (architecture, "a running step by the processes it took, `FlowInstance.Processes`"),
            (architecture, "each red leg's failing phase logs - its own, then each other red shard's (`LedgerLine.FailingLogs`)"),
            (architecture, "The leg's guards open before the listing and close after the last shard"),
            (architecture, "(`AdmissionSettings.BuiltInRule`): shards are always the queue's"),
            (architecture, "as the projects themselves say it (`VstestAssembly`, the one owner of asking MSBuild)"),
            (architecture, "is read as names and never counted."),
            (architecture, "An application that lists another number than `dotnet test` shows of it is refused"),
            (architecture, "by class, else by method, where each of them takes that as xUnit v3 does,"),
            (architecture, "Tests that two strategies would serve are refused, naming both; an invocation that has a form of its own is served by that alone, "
                + "whatever its runner may be taken for (`TestShardStrategies.Serving`, below)."),
            (architecture, "ctest, the .NET runners, vitest, Playwright, `dart test`, `flutter test`, doctest, Boost.Test, mocha, jasmine, "
                + "`node --test`, Pest, pytest and unittest were measured, and what GoogleTest and Catch2 list and report. Every other runner's "
                + "strategy is written from its documentation and source, and says so:"),
            (architecture, "Cypress alone is never measured, and its strategy says so in its first sentence."),
            (architecture, "so a shard of theirs runs a reporter of this tool's through the runner's own hook - jasmine's `--reporter=`, Node's "
                + "`--test-reporter`, unittest's `main` - embedded in the tool and written beside the shard's results (`ShardReporters`, the one "
                + "owner of them), each writing a form a reader already reads."),
            (architecture, "one that lists nothing read it, and is given each shard's names in such a file."),
            (architecture, "so a shard's tests are given in an `--input-file`, any of whose lines chooses,"),
            (architecture, "so the version is asked first, and an older one is refused."),
            (architecture, "A runner that cannot list its tests cannot be split: its own split would leave nothing to hold its shards to."),
            (architecture, "so a unit also has a line for each other file that defines a test of its file."),
            (architecture, "and a shard that reports them reports nothing it was not dealt (`TestListing.Needed`)."),
            (architecture, "by having the runner load it with a name no test can have;"),
            (architecture, "and is red where that says it skipped a test for want of one it was not given (`Otherwise`)."),
            (architecture, "each only where every argument added is sure to reach the runner, for one that did not would have each shard run everything."),
            (architecture, "and so is `true` or `false` after one that takes none,"),
            (architecture, "A run whose strategy knows its report by name says so (`ShardRun.Report`), and only that file is read:"),
            (architecture, "(`ITestShardStrategy.NoTests`, Dart's 79) passes too, where another process here showed that the leg's tests run: never under `--shard`,"),
            (architecture, "so each says a fingerprint of the units and the names it dealt (`ShardDealer.FingerprintOf`, `LegShards.Listing`)"),
            (architecture, "told before anything is dealt, so no job of a matrix passes where the whole run would not."),
            (architecture, "so it never hides a finding about it, while a guard's verdict outranks both."),
            (architecture, "its phase as long as at least one of their processes ran, each moment counted once,"),
            (architecture, "The memory is waited for before any of these but the leg's heavy slot, holding none of them (`ShardStarts`)"),
            (architecture, "that its own command's legs, which are certain to end, will give them (`ItsOwnGiveItASlot`)"),
            (architecture, "The memory and the room are decided as they are first read"),
            (architecture, "Every shard's processes are made ready before any starts or asks for a slot"),
            (architecture, "so each ctest is given `--no-tests=ignore` last"),
            (architecture, "and nothing that holds a later one asks for an earlier one, or for another of its own:"),
            (architecture, "runs its shards one at a time, under that slot and asking for none, and its heavy legs wait for one thing:"),
            (architecture, "as many turns are all that its legs' shards take (`ShardShares`, `ShardTurns`), so never more of them run than that"),
            (architecture, "Once every shard is ready it asks how many may run at once (`ShardsNote`, sent by `HostAsks`), and starts none before it is answered."),
            (architecture, "waits for one turn and then one slot, takes each other of both that is free up to the leg's equal share of the turns (`ShardShares.Each`)"),
            (architecture, "is read of the distribution's kernel, by its id and its stamp, as the ask gave them, and not of the tool there"),
            (architecture, "An ask has an id of its own, so one told again - its note or its answer was lost on the way - is taken once and answered as it was."),
            (architecture, "but one of them always waits for a slot alone, and nothing that holds a slot there waits for this run's turns."),
            (architecture, "form `host-agent: answer <nonce> <question> <base64>` - the request's nonce and the question's own"),
            (architecture, "One process is asked for no match: a shard's whose own reports name its tests and say that none of them ran"),
            (architecture, "and what its runner merged them into is none (`MergedReports`): `dotnet test` on the 11.0.100 SDK merges two or more "
                + "applications' reports into `merged/` under the results directory, which repeats every test among them, so each is read once, "
                + "of the file its own process wrote."),
            (architecture, "Its `environmentVariables` section is refused whatever it names and in any case of its name: the platform reads it, "
                + "and every variable in it reaches the process that runs the tests, which the leg's command alone is read of - a "
                + "variable goes in the invocation's `env`."),
            (architecture, "A row that restores or installs a project's packages (`ShardsEndToEndTests`) fetches nothing on a developer's machine: a "
                + "package is taken from what the machine keeps, and a row that cannot skips, naming what it lacks. Only where the machine has "
                + "declared that tools must be there - by the one variable on every continuous integration runner, or by the other on the one "
                + "that installs the runners, which alone fetches for a runner's project - does its restore fetch (`BuildTools.MayFetch`); Pest's never does, for that machine fills Composer's cache as it installs its runners. "
                + "Where a .NET project's may, one that fails fails the row (`BuildTools.LacksPackages`)"),
        ])
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        // Each strategy by its class, and where what its runner printed is kept.
        Assert.All(TestShardStrategies.All, strategy => Assert.Contains($"(`{strategy.GetType().Name}`)", architecture, StringComparison.Ordinal));
        Assert.Contains("`tests/dss-harness-test/fixtures/shards/<runner>/`", architecture, StringComparison.Ordinal);
    }

    /// <summary>Each option that splits a run's tests, and each key of a step that does, names the topic that says the rest.</summary>
    [Fact]
    public async Task WhatSplitsTests_NamesTheShardsTopic()
    {
        var command = await CliRunner.RunAsync(["test", "--help"], TestContext.Current.CancellationToken);

        Assert.Contains("See 'dssharness help shards'.", Prose.Words(command.StandardOutput), StringComparison.Ordinal);
        Assert.Contains("see 'dssharness help shards'", Prose.Words(HelpText.Of("workflows").StandardOutput), StringComparison.Ordinal);
        Assert.Contains("(see 'dssharness help shards')", Prose.Words(HelpText.Of("admission").StandardOutput), StringComparison.Ordinal);
    }
}
