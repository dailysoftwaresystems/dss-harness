using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Build;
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
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The config topic says which systems a .NET project's file spelt as a solution only in another letter case is refused
    /// on - those where MSBuild compares a path's letters exactly, Linux alone of the three (SolutionFile.ComparisonOn) - and
    /// what init seeds of one; red where the rule names another system or the help says it of none.
    /// </summary>
    [Fact]
    public void ConfigTopic_SaysWhereASolutionInAnotherLetterCaseIsRefused()
        => Assert.Contains(
            "A .NET project whose path is a solution's only in another letter case, as App.SLN, is refused when config.json is "
                + "read for each leg that builds it on linux: MSBuild there compares a path's letters exactly, reads the file as a "
                + "project's and never builds it, and a test of it as the leg's build the same. The refusal names the leg and the "
                + "name to give the file, its ending as MSBuild spells it; on windows and macos it is a solution. init seeds one "
                + "only where MSBuild on the system its legs run on takes it for a solution, and says it where not.",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The config topic names a web search source's keys as one list, its kind's own keys its last item - every key the
    /// source reads of its own, then those its kind adds.
    /// </summary>
    [Fact]
    public void ConfigTopic_NamesAWebSearchSourcesKeys_ItsKindsOwnTheLastItem()
        => Assert.Contains(
            "the harness's own web search: sources, each by its name - its kind, tags, description, terms, enabled, perMinute, "
                + "perDay, pageSize, credential and its kind's own keys, laid over the built-in sources key by key,",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The config topic names the files that say which tests a build holds, for CMake and for .NET, each as one list whose
    /// last item is any other such file - behind "and", never a run of commas - from the build adapters' own kinds.
    /// </summary>
    [Fact]
    public void ConfigTopic_NamesTheFilesThatSayWhichTestsThereAre_EachSystemsAsOneList()
    {
        var dotnet = BuildAdapters.For("dotnet").DefinitionKinds!.Entries;

        Assert.Contains(
            "Those files are, git tracking them or not, for CMake .cmake, CMakeLists.txt, CMakePresets.json, CMakeUserPresets.json "
                + $"and any other that its last configure, or the last there, read; for .NET {string.Join(", ", dotnet)} and any other "
                + "that one of those imports or has a task's code in. A change to anything else is not looked for:",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic names every agent section of the file's top level, agentClients among them - its one key, and
    /// that a client holds no size, a model's sizes being its own - and the agent-clients topic the name rules.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_NamesTheAgentClientsSection_AndTheAgentClientsTopicTheNameRules()
    {        var config = Prose.Words(HelpText.Of("config").StandardOutput);

        Assert.Contains(
            "agentClients the clients the tool builds in (claude-code, claude-api, glm), each by its name: update, claude-code's alone, says "
                + "whether the tool installs and updates Claude Code with npm; auth, claude-code's alone, how it signs in (login, apiKey, "
                + "oauthToken, authToken, login where nothing is said), and token the variable a token is held under; configDir and "
                + "executable, claude-code's alone, the variables that hold a specific login's Claude Code directory and the program it "
                + "starts (CLAUDE_CONFIG_DIR, CLAUDE_EXECUTABLE where none is named); maxRetries, maxRetryWaitSeconds and requestExtras, "
                + "the API clients' (claude-api, glm), their tries, longest wait and the fields merged into each request; "
                + "requestsPerMinute, inputTokensPerMinute and outputTokensPerMinute, the API clients' too, the buckets that pace a "
                + "lane's minute; cacheTtl, claude-api's and claude-code's, how long their requests are cached (5m where nothing is "
                + "said); betas, claude-api's alone, the betas sent beside the tool's own; preserveThinking, glm's alone, whether Z.AI keeps the model's reasoning across turns; maxParallel, "
                + "every client's, the requests of one provider and key under way at once - a claude-code launch counting as one "
                + "(as many as the workflow's maxReasoningAgents has at work where "
                + "nothing is said) - the gate of 'help agent-clients'; a client holds no model, size or price - contextTokens and "
                + "maxOutputTokens are a model's ('help agent-clients')",
            config,
            StringComparison.Ordinal);

        // The agent's context is a top-level section of its own, every default the one constant the code holds.
        Assert.Contains(
            "agentContext what an agent is given of the work it goes on with: compaction, the engine's compaction's - "
                + $"reducedChars ({DssHarness.Core.Agents.AgentCompactionBounds.DefaultReducedChars}) and callInputChars ({DssHarness.Core.Agents.AgentCompactionBounds.DefaultCallInputChars}), "
                + "each a positive number at its default where it is left out ('help agent-clients'). No key bounds "
                + "the continuation record: it holds every step, every changed path and every "
                + "iteration, nothing of it cut, its pages read by read_result",
            config,
            StringComparison.Ordinal);

        Assert.Contains(
            "agentPolicy what an agent may do beyond the rules built into the tool: restrictions, each one rule string, that only ever refuse - "
                + "Write(.github/**), Read(secrets/**), Web(pastebin.com) - applied to every agent of every run under this "
                + "configuration, beside a workflow's definitions and steps, none of them of commands, for no agent runs a "
                + "command line; webDomains, the allow list of every page an agent reads and every "
                + "result a search gives - a search source's own requests are held to the Web(...) rules alone (left out, any "
                + "address); worktreeRules (true where nothing is said) and protectedPaths (true too), the switches of the rule sets "
                + "'help agent-clients' names; keepEnvironment, the secret-shaped names the claude child, harness_read's child and an agent's program keep - no key bounds a "
                + "leg tool, bounded as a leg step is, by its legs' own bounds, the step's stallSeconds, timeoutMinutes and budget; isolation, required or preferred "
                + "(required where nothing is said), whether what the agents write is built, tested and run where this machine cannot isolate it; "
                + "hiddenPlaces, more places "
                + "the user keeps credentials in, each a whole path or one under ~/, hidden beside the declared ones, which it never "
                + "takes away ('help agent-clients')",
            config,
            StringComparison.Ordinal);

        Assert.Contains(
            "A provider's name and each tier's are held to the orchestration name rule - lower-case letters and digits, single hyphens - "
                + "and a tier is one name in one case everywhere; a model's code, what is sent to the API, is one word, and its name is the "
                + "one a person reads.",
            Prose.Words(HelpText.Of("agent-clients").StandardOutput),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfigTopic_DocumentsCoresAndParallelLegs_WithTheRealDefault()
    {
        var result = HelpText.Of("config");

        foreach (var setting in new[] { "buildCores", "testCores", "maxParallelLegs", "sanitizer", "hosts", "emulators", "developerEnvironments" })
        {
            Assert.Contains(setting, result.StandardOutput, StringComparison.Ordinal);
        }

        Assert.Contains(
            $"({HarnessDefaults.DefaultCores.ToString(CultureInfo.InvariantCulture)} each)",
            result.StandardOutput,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic says what init seeds for dotnet test on each of its platforms: on Microsoft.Testing.Platform, which
    /// refuses VSTest's logger, the results directory alone and no file, and why no report is seeded there.
    /// </summary>
    [Fact]
    public void ConfigTopic_SaysWhatInitSeedsForEachDotnetTestPlatform()
    {
        var said = Prose.Words(HelpText.Of("config").StandardOutput);

        Assert.Contains(
            "a TRX (dotnet test --logger trx, Microsoft's TRX extension's --report-trx, xUnit v3's --report-xunit-trx)",
            said,
            StringComparison.Ordinal);
        Assert.Contains(
            "init seeds the arguments the shipped runners take for these files - ctest --output-junit, dotnet test --logger "
                + "trx with --results-directory, dart test --file-reporter, or flutter test for a package whose pubspec.yaml takes the Flutter SDK - each writing into {resultsDir}, and names the "
                + "files under results to match; where the global.json dotnet reads - the nearest at the root or above it, which init names - puts dotnet test on Microsoft.Testing.Platform "
                + "(test.runner), which refuses VSTest's --logger before a test runs, dotnet test is seeded "
                + "--results-directory alone and no file, for a report there is each test framework's own option and every "
                + "test application of the solution is given the same arguments - a repository whose test projects share one "
                + "adds it, with the files it writes.",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config and shards topics, the README and the architecture each say that a dotnet test on Microsoft.Testing.Platform
    /// whose applications write xUnit v3's own report keeps each - in a folder of its own on the .NET SDK 11, one at a time on
    /// SDK 10 - and why, in a run as in each shard, and that another value of the option is refused: the rule is DotnetTest's, and each says the option it owns.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysHowThePlatformsApplicationsKeepEachReport_WhereXunitWritesItsReport()
    {
        var option = DotnetTest.ParallelApplicationsOption;

        Assert.Contains(
            $"Where they write xUnit v3's own report (--report-xunit-trx, or any option that begins {DotnetTest.XunitReports}, by one "
                + "dash or two and in any case, as the platform reads an option) - asked by the args, by a response file they name "
                + "after @, read as dotnet reads one until its own arguments end at a -- (each line an argument, a file a line names "
                + "read in turn, once however many name it, where it is named last) and as each application reads one after it (the words of each line, a "
                + "double quote holding white space in one, a file a word names read in turn, once however many name it, where it is named last), by a variable they start with - the leg's, its host's, or one the "
                + "harness was itself started with - which the platform reads as its configuration "
                + $"({TestingPlatformConfiguration.OptionsSection}__ and the option's name, in any case), or by "
                + $"an application's configuration file, the one {TestingPlatformConfiguration.Option} names or else the one beside each "
                + "application the leg's build made - which "
                + "xUnit v3 names by the user, the machine and the microsecond each application started in - never by the "
                + "application - in the one results directory they all write to, dotnet test there keeps each report, in a run as in "
                + "each of its shards: on the .NET SDK 11 and later, by the version dotnet names, it gives each application a folder "
                + "of its own (--results-directory-layout per-module) and runs as many beside each other as the leg, or the shard, has "
                + "cores, and a report the leg's results name by its file's name, or by a pattern of such names, is read in each folder; on SDK 10, which has no such "
                + $"folders, it runs them one at a time ({option} 1), so an SDK 11 is what makes them run beside each other. Each is given "
                + "last of its own arguments, before the -- or the response file that ends them. Another number than 1 the args give for "
                + "that option, or none, is refused, naming it.",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "xUnit v3 names its report by the microsecond an application started in: the .NET SDK 11 gives each "
                + "a folder of its own and runs them beside each other on the shard's cores, and SDK 10 runs them one at a time ('help config').",
            Prose.Words(HelpText.Of("shards").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "- asked by the args, by a response file they name (`@file`, read as `dotnet` reads one until its own arguments end at "
                + "a `--`, and after it as each application reads one: the words of each line, a double quote holding white space in "
                + "one; a file a file names read in turn, once however many name it, where it is named last), by a variable they start with (the leg's, its host's, or one the harness "
                + "was itself started with), which the platform reads "
                + $"as its configuration (`{TestingPlatformConfiguration.OptionsSection}__` and the option's name), or by an application's "
                + "configuration file (the one "
                + $"`{TestingPlatformConfiguration.Option}` names, or else its `<application>.testconfig.json`) - which xUnit v3 names "
                + "by the user, the machine and the microsecond each application started in, in the one results directory they all "
                + "write to, `dotnet test` keeps each report, in a run as in each of its shards: on the .NET SDK 11 and later, by the version "
                + "`dotnet` names, it gives each application a folder of its own (`--results-directory-layout per-module`) and runs as many "
                + "beside each other as the leg, or the shard, has cores, and a report the leg's results name by its file's name, or by a pattern of such "
                + $"names, is read in each folder; on SDK 10, which has no such folders, it runs them one at a time (`{option} 1`), so an SDK 11 is what makes them "
                + "run beside each other. Another number than 1 the args give for that option is refused.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"they run one at a time, `{option} 1`. Either is given last of its own arguments - before the "
                + "`--` that ends them, or the response file whose lines hold it, as `dotnet` reads them "
                + $"(`{nameof(DotnetTest)}.{nameof(DotnetTest.Added)}`, the one placement of all the harness adds to `dotnet test`'s own "
                + "- a listing's `--list-tests`, a shard's results directory, VSTest's filter and logger); another "
                + "value of that option, or none, is refused naming it, before the build where the leg's args ask for the report "
                + $"and after the listing where a shard's does (`{nameof(DotnetTest)}.{nameof(DotnetTest.KeepingEachReport)}`, "
                + $"the one owner, which `{nameof(TestService)}` asks of every command of a leg's tests and "
                + $"`{nameof(ShardedTests)}` of each shard's, and of the whole command they are held to, whatever strategy gave it - "
                + "a shard form's among them).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"What asks for it is read wherever it is (`{nameof(DotnetTest)}.{nameof(DotnetTest.Asked)}`), an option by its name as "
                + "the platform reads one - one dash or two, never three, in any case, up to a `:` or `=` (2.5.1's `CommandLineParser`, "
                + $"read; `{nameof(DotnetTest)}.{nameof(DotnetTest.OptionName)}`, which the targets file's pattern is made to agree "
                + $"with): the command's arguments (`{nameof(DotnetTest)}.{nameof(DotnetTest.Given)}`); in the place of one that names a "
                + "response file after `@`, until `dotnet`'s own arguments end, the lines that file holds, read as `dotnet`'s own "
                + "command line reads one (the SDK's parser's `TokenPerLine`, read of 10.0.115) by "
                + $"`{nameof(TestingPlatformConfiguration)}.{nameof(TestingPlatformConfiguration.ResponseFileLines)}` - a line that names "
                + "another file read in turn, once however many name it, what it gives standing where it is named last "
                + "(`ResponseFileWalk`, so the work is linear in the files and the names of them), and a `--` among them ending its own there, as System.CommandLine reads what a file gives "
                + "it in its place - and after them the words each application reads of one: each line trimmed, none that is blank or "
                + "starts with a `#`, parted at white space but where a double quote holds it, each quote left out, a word that names "
                + "another file read in turn, once alike (2.5.1's `ResponseFileHelper`, read) by "
                + $"`{nameof(TestingPlatformConfiguration)}.{nameof(TestingPlatformConfiguration.ResponseFileWords)}`, which the witness "
                + "reads a response file a project gives its application by too, a file that one names read there where MSBuild "
                + "hashed it as the tests began; each from where the command starts, one that is not there, cannot be read, holds a quote it does "
                + "not close or names one it is read of standing as it is, as each refuses it before any test runs; what a property "
                + "they give MSBuild hands the "
                + $"applications, word by word (`{nameof(DotnetTest)}.{nameof(DotnetTest.Handed)}`, below); each option a variable the "
                + "applications start with turns on - all of them: its host's and its invocation's over what the harness's own process "
                + "gives every program it starts, the shell's or the CI job's, here or on the host whose own harness runs the leg "
                + $"(`{nameof(IProcessRunner)}.{nameof(IProcessRunner.Sees)}`, of `{nameof(ProcessRunner)}.{nameof(ProcessRunner.Sees)}`), "
                + "and over them each one the arguments give with `-e` - as the platform reads every variable it is started with as "
                + "its configuration, by its name in any case, each `__` a `:`, after its command line and before its file (2.5.1's "
                + "`EnvironmentVariablesConfigurationProvider`, read), by the one reader of that reading, "
                + $"`{nameof(TestingPlatformConfiguration)}.{nameof(TestingPlatformConfiguration.OptionOf)}`, which the witness reads a "
                + "variable a project gives its application by too; and each option the configuration file of a test "
                + $"application turns on, by its name in any case - the one `{TestingPlatformConfiguration.Option}` names, which is read "
                + "before the build, or else the one beside each test application the leg's build made, as MSBuild said them as each "
                + $"project's build ended (`{nameof(MSBuildWitness)}.{nameof(MSBuildWitness.TestApplications)}`), which is read as the "
                + "tests start, a run of them whole as each shard - by the one reader of that file "
                + $"(`{nameof(TestingPlatformConfiguration)}.{nameof(TestingPlatformConfiguration.Entries)}`), through no link: one "
                + "reached through a link, which the leg's own work put there, fails the leg and one the disk would not give is a file "
                + "failure the harness met, each in the code the one owner of a failure in a leg's place gives it "
                + $"(`{nameof(KnownCauses)}.{nameof(KnownCauses.InALegsPlace)}`), and one that is none the platform reads is refused, "
                + "for nothing could say what it asks.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic, the README and the architecture each say what is judged only where the witness hears MSBuild - where
    /// the args name {buildArgs} and the leg built its project - and what alone is read elsewhere.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysWhatIsNotJudgedWithoutTheWitness()
    {
        const string Said = "elsewhere none of it is judged, before the tests or after them - what a project hands its applications, the "
            + "configuration file beside each application, where dotnet test starts each application, and in a run whole a report the "
            + "args name one file for, of which nothing then says how many applications write it, as a listing does in shards - and "
            + "only the args are read, from where dotnet test starts: their response files, a property after -p:, the variables the "
            + "applications start with and the configuration file " + TestingPlatformConfiguration.Option + " names.";

        Assert.Contains(
            $"All that MSBuild says is heard where the args name {{{LegPathNames.BuildArgs}}} and the leg built its project; {Said}",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            $"All that MSBuild says is heard where the args name `{{{LegPathNames.BuildArgs}}}` and the leg built its project; "
                + Said.Replace("-p:", "`-p:`", StringComparison.Ordinal)
                    .Replace("dotnet test", "`dotnet test`", StringComparison.Ordinal)
                    .Replace(TestingPlatformConfiguration.Option, $"`{TestingPlatformConfiguration.Option}`", StringComparison.Ordinal),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"All that MSBuild says is heard by the witness alone, which there is where the args name `{{{LegPathNames.BuildArgs}}}` and "
                + $"the leg built its project (`{nameof(TestService)}`). Elsewhere none of it is judged, before the tests or after them",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "and where `dotnet test` starts each application, since nothing says a project's RunWorkingDirectory. Only the args are "
                + "read then, from where `dotnet test` starts",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic, the README and the architecture each say that what the args hand the test applications is read from
    /// where dotnet test starts each - its project's RunWorkingDirectory, as the build said it - and proves nothing where the
    /// projects said different ones, naming the owners in the architecture.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysWhatTheApplicationsAreHandedIsReadFromWhereTheyStart()
    {
        const string Said = "A response file, a results directory, a configuration file or run settings the args hand the applications, "
            + "each reads from where dotnet test starts it - its project's RunWorkingDirectory, as the build said it - and the harness "
            + "reads it there; where the projects of the leg's build said different ones, it is not read, and the tests prove nothing. "
            + "So too where the run's own records say they started elsewhere than the build said, as a property only the tests are "
            + "given can move them.";

        Assert.Contains(Said, Prose.Words(HelpText.Of("config").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(
            Said.Replace("dotnet test", "`dotnet test`", StringComparison.Ordinal)
                .Replace("RunWorkingDirectory", "`RunWorkingDirectory`", StringComparison.Ordinal),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "as the last build's record says it for every test project "
                + $"(`{nameof(MSBuildWitness)}.{nameof(MSBuildWitness.ApplicationsStart)}`, carried by `{nameof(SplitTests)}."
                + $"{nameof(SplitTests.ApplicationsStart)}`), or where `dotnet test` starts where the project names none; `dotnet test`'s "
                + "own response files are read from where it starts. A listing starts each application there - where the records say "
                + "directories of their own, each in its own project's (`MSBuildWitness.ApplicationStarts`, `SplitTests.StartOf`), and "
                + "reads what it is handed from there. Where the records say "
                + "more directories than one, or one does not say it, none of what the applications read from there is read, and the "
                + $"leg's tests prove nothing for what it names (`{nameof(DotnetTest)}.{nameof(DotnetTest.Unplaced)}`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic, the README and the architecture each say what an MSBuild whose digest of the calibration text is not the harness's leaves unknown - the run settings file a project gives VSTest, a file a project
    /// hands the applications, a report's name a property after -p: gives.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysWhatAnMSBuildWhoseDigestsAreNotTheHarnesssLeavesUnknown()
    {
        const string Unknown = "the run settings file a project gives VSTest, a response, configuration or run settings file a project hands the applications, and a report's file name a property after -p: gives are not known, and "
            + "the tests prove nothing where they count.";
        const string Said = $"Where MSBuild's digest of the harness's calibration text is not the harness's own, which the leg says, {Unknown}";

        Assert.Contains(Said, Prose.Words(HelpText.Of("config").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(Said.Replace("-p:", "`-p:`", StringComparison.Ordinal), Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains(Unknown.Replace("-p:", "`-p:`", StringComparison.Ordinal), Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic and the README each say that every value given at run time is said by a digest alone, and that a
    /// file a value or a project names is said by its path where it is the tree's or a package's content - read there - and
    /// read nowhere else; the architecture names the owners of the lookup and of why one is not read.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysAFileOfTheTreeOrAPackageIsShown_AndEveryOtherValueIsADigest()
    {
        const string Said = "The targets file says a value given at run time - an option's, a results directory, a report's name, "
            + "whatever the args, a variable or a response file give - by a keyed digest alone, as it may hold a secret; a file "
            + "such a value or a project names that is in the tree is said by its path from the tree's root, and one below the "
            + "NuGet package root as it is, as the repository's or a package's own content, and the harness reads each there; "
            + "one in neither is not read, and the tests prove nothing where it counts, saying so.";

        Assert.Contains(Said, Prose.Words(HelpText.Of("config").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(Said, Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains(
            "and the harness reads it there by one lookup of its digest (`MSBuildWitness.ShownOf`), each file a word names asked "
                + "by one lookup of an index of the record's files made once, never walking the tree; one "
                + "in neither - named by a value, or by a response file in turn - is not read, and the property is unread, saying "
                + $"why by the one owner of which files those are (`MSBuildWitness.UnshownOf`, `{nameof(MSBuildWitness)}.{nameof(MSBuildWitness.Unshown)}`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic, the README and the architecture each say that a report given one file's name - an option that ends
    /// -filename, a VSTest logger's LogFileName - is written over by each application: refused where the results read it,
    /// said on the leg's line where they do not; and the architecture says why VSTest's TRX logger, given no name, loses none.
    /// Each says a project naming such a file in what MSBuild hands its applications is held to the same after the run, and
    /// the architecture by what, and that the targets file says where a report goes as it is.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysAReportOfOneFileIsWrittenOverByEachApplication()
    {
        const string Rule = "A report they are given one file's name for - an option that begins --report- and ends -filename, in any "
            + "spelling the platform reads, or a VSTest logger's LogFileName - each application writes over the one before it, where "
            + "they share a results directory: "
            + "refused before the tests run where the run's results are read from that file, and said on the leg's line where they "
            + "are not.";

        Assert.Contains(Rule, Prose.Words(HelpText.Of("config").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(
            Rule.Replace("--report- and ends -filename", "`--report-` and ends `-filename`", StringComparison.Ordinal)
                .Replace(DotnetTest.LoggerFileName, $"`{DotnetTest.LoggerFileName}`", StringComparison.Ordinal),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"refused over several assemblies, naming the option (`{nameof(DotnetOptions)}.{nameof(DotnetOptions.RefuseOneReportOf)}`); "
                + "in a run whole every such report is judged, and the run is refused before the tests start where the run's `results` "
                + "are read from any such file, which would then say one application's tests alone, and each other is said on the leg's "
                + $"line (`{nameof(DotnetTest)}.{nameof(DotnetTest.OneReportFile)}`, over the test applications the witness says the build "
                + $"made, and `{nameof(DeclaredFiles)}.{nameof(DeclaredFiles.Names)}`",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        const string Handed = "Where a project names such a file in what MSBuild hands its applications - "
            + "TestingPlatformCommandLineArguments, StartArguments or RunArguments, or a file one of those names - as MSBuild says it "
            + "as the tests start, it is held to the same after they ran: the tests prove nothing where the run's results are read "
            + "from that file, naming each project, the property and the file, and it is said on the leg's line where they are not.";

        Assert.Contains(Handed, Prose.Words(HelpText.Of("config").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(
            Handed.Replace(
                "TestingPlatformCommandLineArguments, StartArguments or RunArguments",
                "`TestingPlatformCommandLineArguments`, `StartArguments` or `RunArguments`",
                StringComparison.Ordinal),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"is held to the same rule after the tests ran (`{nameof(DotnetTest)}.{nameof(DotnetTest.OneReportFileHanded)}`, over "
                + $"`{nameof(MSBuildWitness)}.{nameof(MSBuildWitness.ReportsHanded)}`): the targets file never says the value of "
                + "`--results-directory`, nor of an option that begins `--report-` and ends `-filename` "
                + $"(`{nameof(MSBuildWitness)}.{nameof(MSBuildWitness.KeptValues)}`), as a value may be a secret, but a digest of the "
                + $"path it names, keyed by a key of the witness's own that no file holds (`{nameof(ReportDigest)}`, the variable "
                + $"`{MSBuildWitness.DigestKey}`), and the harness alone judges it, by asking whether each file the leg's results read "
                + "is the one a digest was made of.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        // How each option the platform's applications read is read, said wherever it is: each sentence the code holds to.
        foreach (var sentence in new[]
        {
            "a response file before its `--` read as `dotnet` reads one, its lines in its place, a file a line names in turn, once "
                + "however many name it, where it is named last, a `--` among them ending what `dotnet` keeps (`DotnetTest.Given`)",
            "What the command gives the applications is read as each reads it (`DotnetTest.ApplicationsRead`): what `dotnet test` "
                + "hands it, a response file it names by its words, and each option by one dash or two and in any case (`DotnetTest.IsOption`)",
            "what `dotnet test` keeps for itself, by its own spelling, each of them from its one list (`DotnetTest.PropertyOptions`, "
                + "`DotnetTest.VariableOptions` among `DotnetTest.OwnValues`), joined to its value or not.",
            "by one dash or two and in any case, as `DotnetTest.OptionBegins` reads one)",
            "each record with the strictest way its processes were to meet it, and each ask with whether the targets file read it (`DotnetTest.Lost`).",
            "what it could not read, of a record nothing of which MSBuild refused, is why the tests prove nothing - of one it refused, "
                + "it is said of none, as that process ran no test; said, a note on the leg's line.",
            "word by word, a response file among them read as the application reads one (`DotnetTest.Handed`)",
            "Elsewhere none of it is judged, before the tests or after them: what a project hands its applications - a property, a file "
                + "one names, a variable it gives them - since no targets file is imported to read it; the configuration file beside "
                + "each application, since nothing says which applications the build made; and in a run whole a report the args name "
                + "one file for, since nothing says how many applications write it",
            "in shards over what `DotnetTest.ApplicationGiven` reads of what each application is given and the response files it names",
            "in a run whole every such report is judged, and the run is refused before the tests start where the run's `results` are "
                + "read from any such file",
            "compared as the directory's file system compares names, by which `Find` finds it there, or a pattern, never of a path no "
                + "pattern reads (`GlobPattern.Reads`), which `Find` lists none of - asked once of the leg, of the nearest directory of "
                + "the results directory that is made, as a run whole judges it before that one is: `PathCase.Nearest`).",
            "The file is placed under the results directory the applications read, wherever they read it - a property, after `--`, in a "
                + "response file, in any spelling - else the one `dotnet test`'s own arguments give them (`DotnetTest.WrittenUnder`, over "
                + "`DotnetTest.ResultsDirectoryGiven`, which the platform's shards read too: a shard is given its own only where that "
                + "names none, and one it names is held to the shard's place, `TestApplications.Problem`).",
            "read as each reader reads them (`TestApplications.Listing`, over `DotnetTest.Words`): `dotnet test`'s listing and each "
                + "application's are given a response file that holds one as the words it holds but those, one that holds none as it is "
                + "named, one that gives no word where it is named - named again later, where its words stand - left out there, and a "
                + "response file after a report's option is never taken for its value.",
            "But one whose files reach a file named again later is never given as it is named, though it holds none: read so, it "
                + "gives that file's words again where they do not stand, a report's option among them where they hold one, so it is "
                + "given as the words that stand under it but those (`ResponseFileWalk.Ordered` says of each argument "
                + "whether all it gives as it is named stands under it).",
            "Every property is held to it after the run, whoever gave it, and a file a note before the run named is not said again, "
                + "whether a value names it as it is or by a digest.",
            "What MSBuild makes is never taken on its word: "
                + "each record says MSBuild's version and its digest, under the witness's key, of a fixed calibration text "
                + $"(`{nameof(ReportDigest)}.{nameof(ReportDigest.Calibration)}`, a character of each length UTF-8 gives one and letters "
                + "of both cases), which the harness makes too (`MSBuildWitness.Calibrated`, through which every record is read); where "
                + "the two differ, as it is or in upper case, or MSBuild made none, every digest of the record is read as `_` and each "
                + "file it hashed under one as a file not hashed, so whatever needs one takes the safe side, and the message says why "
                + "(`MSBuildWitness.Said.Undigested`): the run settings file a project gives VSTest,",
        })
        {
            Assert.Contains(sentence, Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
        }

        Assert.Contains(
            "Given no name, VSTest's TRX logger loses nothing: it names its file by the user, the machine and the second, and makes "
                + "it new, taking the next name - `[1]` after it, and so on - where another process made that one first",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic says what a failed test invocation keeps as evidence - the paths under the build directory, the
    /// cap with its real default read from the code, kept-on-failure beside the leg's log, a pass keeping nothing, a
    /// later step reading nothing from it, a path naming nothing said rather than refused, and a host's copy crossing
    /// back over its transport.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysWhatAFailedTestInvocationKeeps()
    {
        var said = Prose.Words((HelpText.Of("config")).StandardOutput);

        Assert.Contains(
            "A test invocation may name what a failed run keeps as evidence: keepOnFailure, paths relative to the leg's "
                + "build directory - files, directories, or patterns, {buildDir} among the names they may use. When the "
                + "invocation does not pass, whatever the verdict, what they name is copied into kept-on-failure/ beside "
                + "the leg's log, each file's tree as it stood under the build directory, within keepOnFailureCapBytes kept "
                + $"in all ({DiskSpace.Size(DssHarness.Core.Testing.KeptOnFailure.DefaultCapBytes)} where it is left out). A pass keeps "
                + "nothing, and a later step reads nothing from it: it is evidence beside the verdict, never an output, and "
                + "a failed step still keeps nothing of what one reads. Only a file of its own is copied: a link is never "
                + "kept through, wherever on the way from the build directory it stands - an entry that is one, a file "
                + "beneath a linked directory, and no walk of a directory or a pattern follows one; what it leads to is kept "
                + "where an entry names that - and a pipe or a device is no file to read. Each is measured by what it holds "
                + "as it is read, and no more of it is copied than the cap has left, so a file that grows past the cap as it "
                + "is read is refused over it. A directory that cannot be read is passed by and named where an entry could "
                + "have named what it holds - beneath a directory an entry names, or one a pattern could reach - the files "
                + "beside it kept, and a stop while the evidence crosses keeps what is already kept and names what it left. "
                + "The leg's line names the directory, how many files were kept and their size, and how many were refused "
                + "over the cap, could not be read, were left as links, named nothing or were left uncopied by a stop, and "
                + "how many directories could not be read, how many paths a pattern met that no pattern reads, with why, and "
                + "how many files left a part-copy that could not be removed - a path naming nothing is said, not refused, for "
                + "the failure may have been before it was written. A keepOnFailureCapBytes given where no keepOnFailure it "
                + "applies to names a path caps nothing, and is refused. On a "
                + "leg a WSL or ssh host runs, the copy is kept beside that host's own log and crosses back over the host's "
                + "transport: 'sync --pull' takes the kept-on-failure directory within that host's run.",
            said,
            StringComparison.Ordinal);

        // The number is the decision, not a constant nobody reads: said as the words that decided it.
        Assert.Contains("within keepOnFailureCapBytes kept in all (64 MiB where it is left out)", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic says a leg's inputs are watched, on Linux, only as deep as they lie, and the directories above them
    /// for the names in them alone, so a build in another tree below the worktrees root is never heard, however many
    /// directories they lie in, through one inotify instance for the process; on Windows and macOS - and where inotify
    /// cannot be called directly, .NET's watcher standing in, said once - through one watch of the root, counting only what
    /// names an input or a directory above one; that an overflow has every input looked at again, and what a touch that was
    /// undone comes to; and that macOS's silence is not believed.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysInputsAreWatchedOnlyAsDeepAsTheyLie()
    {
        var result = HelpText.Of("config");

        Assert.Contains(
            "On Linux its inputs are watched only as deep as they lie - each directory holding one, for its own files, and each "
                + "directory above one, the root among them, for the names of the directories in it alone - so a build in another tree "
                + "below the worktrees root, which init keeps in git by a placeholder, is never heard; every such directory is watched, "
                + "however many there are, through one inotify instance for the whole process, and this user's inotify watches running "
                + "out is said as the limit it is (fs.inotify.max_user_watches). On Windows and macOS, and on Linux where inotify cannot "
                + "be called directly - where .NET's watcher stands in, and the process says so once - a tree is one watch of its root, "
                + "all the way down, and what it hears counts only where it names an input or a directory above one. Where events come "
                + "faster than the system's buffer or queue holds them, every input is looked at again as the work ends against how the work found it, "
                + "and one that no longer stands so counts. One that was touched meanwhile and stands as it did - its change time "
                + "alone another, as a file moved aside and back or put back with its old time keeps - or a directory above it that "
                + "was, leaves the leg unmeasured, naming it, and none touched leaves it as it was. On macOS, whose watch can hear "
                + "nothing without saying so, what it told nothing of is looked at so after every run.",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic says what a directory that holds inputs or lies above some going, arriving or changing its name
    /// counts - every input in or below it, though it be back when the work ends - and that a leg whose inputs cannot be
    /// watched runs none of its work.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysWhatADirectoryThatWentCounts_AndThatAnUnwatchedLegRunsNothing()
    {
        var said = Prose.Words((HelpText.Of("config")).StandardOutput);

        Assert.Contains(
            "A directory that holds inputs, or lies above some, going, arriving or changing its name "
                + "counts every input in or below it, under both names of a rename, though it be back when the work ends; one merely "
                + "written to counts none. "
                + "A leg whose inputs cannot be watched at all runs none of its work, and ends unmeasured at once, saying why ('help "
                + "verdicts').",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic says a test count that differs is marked on its own, never as a timing, and
    /// how a set that differs on purpose is declared.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysATestCountThatDiffers_IsNoTimingMark_AndHowATestSetIsNamed()
    {
        var result = HelpText.Of("config");

        foreach (var text in new[]
        {
            "and test set is marked on its own - 'test count differs', and testCountDiffers and",
            "testCountNote in --json - never as a timing, and never changes a verdict either. A",
            "\"windows\": { \"testSet\": \"windows\" }",
            "A leg's os names its section however it is spelled - Windows as windows - as every",
            "per-system setting is read.",
        })
        {
            Assert.Contains(text, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>The help says what decides it, how a file is recorded so on Windows, and what a copy that keeps no bit is.</summary>
    [Fact]
    public void ConfigTopic_SaysWhichFilesASyncGivesAsOnesToRun()
        => Assert.Contains(
            "A sync gives each file whether it can be run, as git has it here - by the file's execute bit, or, where git goes by its index "
            + "(Windows, or core.filemode false), as the index records it, a submodule's by its own, a file in none being one that cannot - so a script a step starts "
            + "by its path starts in the copy too. On Windows, 'git add --chmod=+x <path>' records one. A file whose execute bit alone differs "
            + "is a change, which the next sync writes; a file system that keeps no execute bit is never found changed for it.",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);

    /// <summary>
    /// The config topic says how test --filter, --exclude and --label reach a runner, what each is
    /// for ctest, that a label can now be chosen as well as left out, how several exclusions reach
    /// a runner that would not leave out each of them given apart, what a leg on a host's copy
    /// leaves out beside them, that a selection ctest could only find empty is refused before the
    /// build and how its values are judged, and which invocations are refused when the file is read.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysHowTheTestSelectionReachesTheRunner()
    {
        var result = HelpText.Of("config");

        foreach (var text in new[]
        {
            "filterArg, excludeArg and labelArg, so one set of options serves every runner. Each is",
            "ctest, '-R' chooses tests by name, '-L' chooses them by label and '-LE' leaves a label",
            "apart - ctest leaves out only what every -LE matches - declares excludeJoin, and several",
            "one the sync made, or one it took over. Each sync makes its HEAD name the commit this",
            "tree is at, so what a step asks git about HEAD - which commit, what a file held there -",
            "untracked as added, and one git stores converted here - line endings, a clean filter -",
            "pack of git's own, less what the copy holds, and nothing crosses while its HEAD names",
            "about a commit behind it that the copy lacks fails there, in git's own words.",
            "\"sync\": { \"history\": \"full\" } gives the copy every commit behind it too, once, and",
            "each later one as it is made; a partial clone then has git fetch what it left out. A",
            "copy the sync took over has its HEAD moved where it names another commit - detached,",
            "reads it as a shallow repository from then on, said too, which 'git fetch --unshallow'",
            "sync makes its index hold the files it carried, so a build there fingerprints its",
            "                 how much git history a copy is given: 'head' (the commit HEAD names,",
            "remoteExcludes are given to every leg that works in a copy - a host's, or its own in",
            "reads there unless the args or a preset choose tests by name too - or beside a test",
            "preset that takes a union or cannot be read. So is a selection ctest could only find",
            "another leaves out by the same part of a test - its name, or a label - where either is",
            "only -LE and no test preset they name adds one. Values are judged as written: spelled",
            "has been built; where it still finds none, the detail of a leg that did not pass says",
            "so, unless --no-tests=ignore keeps ctest quiet. A label beside labels the args or a",
            "When the file is read, ctest is also refused an invocation that would pass an option",
            "'|', which ctest would read as part of one pattern that leaves out nothing. And ctest,",
            "refused an empty filterJoin, which would give them several units apart, and a",
            "neither way, and is refused for --name. Each is refused a filter beside the same",
            "'test --filter' may be given more than once, each value a unit that names tests, and",
            "its filter option apart - ctest keeps only the last -R, dotnet test refuses a second",
            "--filter, and dart test runs only a test every --name matches - so the units reach",
            "each as one value joined by '|', the join the harness knows each of the three reads",
            "as alternatives, where its invocation declares no filterJoin; init writes none.",
            "So are flutter test, dart test started by dart run or fvm, jest, vitest, Playwright",
            "only a test every --name matches, jest reads every -t as one expression joined by ',',",
            "vitest refuses a second -t, and Playwright's --grep and PHPUnit's --filter keep only",
            "does not begin with a letter or a digit, or holds '/', '@' or '#' - is refused, to be",
            "given in a run of its own. A batch file's run is refused where an argument holds a '%',",
            "which hands what it is given to cmd.exe unquoted, where one holds what cmd reads as its",
            "are held to the same where their command shows them; one started by a script of its",
            "given its value in the next argument, or in its own where it ends with '=', as",
            "GoogleTest keeps only the last --gtest_filter=, and reads every pattern after a '-' as",
            "one to leave out: its units are joined by ':', and one of several that holds a '-' is",
            "without its '=' is refused, for given its value apart GoogleTest prints its help, runs",
            "dart test that is declared with a '='.",
            "declares. A workflow's test step gives a filter written out as a list the same way.",
            "the test invocation's env, and its",
            "shard form's where its tests are split by one",
            "given - of several filter units, where it is so of every one. With excludeArg '-LE',",
        })
        {
            Assert.Contains(text, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Each property that the witness of a leg's tests holds them to is named in the config topic and in the architecture,
    /// and the topic says what each can come from, that none is said, and what of a project's own the witness does not tell
    /// from the SDK's.
    /// </summary>
    [Fact]
    public void ConfigTopic_NamesEachPropertyThatCanLeaveTestsOut()
    {
        var topic = Prose.Words(HelpText.Of("config").StandardOutput);
        var properties = XElement.Parse(MSBuildWitness.Targets).Descendants()
            .Where(element => element.Name.LocalName is "_DssHarnessSets" or "_DssHarnessGives")
            .Select(element => (string)element.Attribute("Include")!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(12, properties.Count);
        Assert.All(properties, property =>
        {
            Assert.Contains(property, topic, StringComparison.Ordinal);
            Assert.Contains($"`{property}`", Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
        });
        Assert.Contains(
            "where what its args do not give can leave tests out or pass tests that failed, which it names, never saying what it holds: ",
            topic,
            StringComparison.Ordinal);
        Assert.Contains(
            " - each of which a project, a file it imports or that stands beside the tests, a variable or a response file can set, and is to leave to the leg's args;",
            topic,
            StringComparison.Ordinal);
        Assert.Contains(
            "Build logic of a project's own that does what the SDK's does is not told from the SDK's, as nothing says which "
            + "file a target or a task comes from: a target of its own that calls ShowCallOfVSTestTaskWithParameter or "
            + "_TestRunStart, which the targets of the SDK and of the platform call just before their task starts the tests, "
            + "and then runs something else; a UsingTask of its own for VSTestTask, which runs in place of the SDK's where it "
            + "comes ahead of it or says Override; or a test adapter of its own, as VSTestTestAdapterPath can name, which runs "
            + "and reports what it likes.",
            topic,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic says when a combination's build directory is kept and when it starts from
    /// clean, and what rebuildableFormats decides: a consumer found both only by reading the source.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysWhenABuildDirectoryIsKept_AndWhatCountsAsAnInput()
    {
        var result = HelpText.Of("config");

        foreach (var text in new[]
        {
            "A combination's directory is kept between builds, and its build system decides",
            "  - a compiler CMake identified is not what is at its path now: CMake identifies a",
            "  - an input that changed since that build began is dated no later than the newest",
            "  - what a CMake or .NET build is given is not what the last one there was, which",
            $"    {MSBuildResponseFiles.AboveName} or {MSBuildResponseFiles.BesideName} it reads, with the files and the",
            "    or a linker reads, such as CFLAGS, for .NET Configuration or Platform - but",
            "    PATH, and where temporary files go, only where the configuration sets them;",
            "    for .NET every variable, where its files read them all or one by a name",
            "    neither their properties nor the SDK's or a package's tell, or import one, or",
            "    have a task's code in one (<Code Source=\"...\" />), that cannot be told, which",
            "    the line says, and why where a file of the SDK's, of a package's or above the",
            "    repository could not be read to tell it;",
            "    for CMake each one a name its files make of their own variables can be, as",
            "    variable CMake itself or a package sets, or of any where project() runs a file",
            "    none of the tree's, as a toolchain's installed elsewhere, each build says which",
            "    read of which file it does not track, and none starts from clean by it;",
            "    read, or MSBuild made one thing there of more than one project, as of one that",
            "  - for .NET, a file that says what there is to build - .csproj, .vbproj, .fsproj,",
            "    packages.lock.json or one of any other name that one of them imports or has a task's",
            "    code in, git tracking it or not - was added, changed or removed, whatever its date,",
            "    as Visual Studio changes a .csproj.user: MSBuild compares the dates of what a step",
            "    is made from alone, and what such a file says can reach any step",
            "  - for CMake or .NET, a file of the tree is gone, and the directory holds one with",
            "    its name and a size it had, at any build since the directory was started: a step",
            "    remove that; or a link of the tree, or a junction, leads elsewhere, or took a",
            "  - for CMake, a file came, or is gone, that a compile may include or ask for now, and",
            "    what its compiles read is not told: it is neither ninja nor make that built there,",
            "    again all that is in doubt, as where that is outside the build directory, or reached",
            "  - for CMake, a link of the tree to a directory came, or is gone, or one in the",
            "  - for CMake, what the rules made as this build began, or as one that did not",
            "    again, as it does where only the configure of that one read a file of the tree",
            "    that changed; or neither ninja nor make builds it, or one in it, and so",
            "  - for CMake, a file that the build phase changed, and that no rule makes, changed",
            "A CMake build that finds one of these only once it has begun starts again from clean in",
            "the same run, and once: one from clean has nothing of an earlier build to doubt.",
            "  - for CMake, a source that another build can have generated, as it is outside",
            "  - for CMake, the cache is to go, as below, for a file that changed, and the build",
            "that one alone changes. Each project that ExternalProject builds there is configured",
            "ExternalProject builds a project once, unless it is given BUILD_ALWAYS, and sees no",
            "change of its sources. So where a file of the tree came, changed or is gone, its own",
            "configure of one read it, that is configured without its cache first. CMake records",
            "nothing of a plain file(GLOB), which only a configure takes again: so where a file came",
            "a file its configure read, that is configured again over its cache; and so it is where",
            "its own cmake, run on the script CMake writes for a glob with CONFIGURE_DEPENDS, says",
            "that one finds otherwise now, wherever it looks, or configured without its cache where",
            "for a CMake build that ExternalProject runs, ran in that phase or not, as a step of its",
            "its configure or its download does, nor what a plain glob of a directory elsewhere",
            "ninja asks when a file was written that none of its rules makes before it runs any, and",
            "runs again; but not where the file holds what the last build that finished left in it,",
            "neither ninja nor make sees a file that comes with a date no later than that of what was",
            "that comes with the date it had and another length or content, as an archive whose",
            "So where a file came, or is gone, and ninja or make built there, each output whose",
            "to it - through any link, or into a framework as Apple's compilers look there - from",
            "that of a file the compile read. One made in a project that ExternalProject builds is",
            "what it made counts for the next, as does each file of the tree written again since it",
            "CMake keeps in its cache what an option's default, a find or a check came to,",
            "  - nothing can say: no record of what it was built from, or of what a CMake or",
            "    .NET build was given, as an earlier version made none; a CMake, MSBuild or",
            "DEPENDS is not remade, nor one that a link makes of a library its linker finds by",
            "name, nor one an MSBuild target of the project's own makes of",
            "list. A project's rebuildableFormats says which files are inputs,",
        })
        {
            Assert.Contains(text, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The config topic names the repository's own stall bound, and every layer a runner's phase or
    /// step is given in order, its action's inputs among them.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_NamesTheDefaultStallBound_AndEveryLayerOfARunnersEnvironment()
    {
        var result = HelpText.Of("config");
        var words = Prose.Words(result.StandardOutput);

        foreach (var text in new[]
        {
            "stallSeconds, the stall bound nothing more specific replaces ('help runners')",
            "run host env, developer environment, then the runner's values and secrets, its env, the action's "
                + $"inputs as INPUT_<NAME> where a {PredefinedActions.ReadInputs} step read them, the phase's or step's",
        })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The config topic says a hold between commands runs the host's keepAwake, ends when a command's own starts,
    /// and needs keepAwake.
    /// </summary>
    [Fact]
    public async Task ConfigTopic_SaysAHoldBetweenCommandsEndsWhenACommandsOwnKeepAwakeStarts()
    {
        var result = HelpText.Of("config");
        var text = Prose.Words(result.StandardOutput);

        Assert.Contains("holdAwakeSeconds holds it awake between commands, until a command's own keepAwake takes over", text, StringComparison.Ordinal);
        Assert.Contains("The next command's own keepAwake ends it there", text, StringComparison.Ordinal);
        Assert.Contains("It needs keepAwake, which it runs", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic names the workflows key and the layout topic the workflows directory, each saying where the
    /// definition lives: never an entry in the one, always a file of its own under the other.
    /// </summary>
    [Fact]
    public async Task TheConfigAndLayoutTopics_NameTheWorkflowsKeyAndItsDirectory()
    {
        var config = HelpText.Of("config");
        var layout = HelpText.Of("layout");


        Assert.Contains(
            "  workflows      the workflows this repository runs, each defined by a yml file of its",
            config.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains(
            "  .harness-config/workflows/<name>/<name>.yml",
            layout.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains(
            "each missing file of one this tool ships (implementation, shard-tests) written by init where config.json declares it",
            Prose.Words(layout.StandardOutput),
            StringComparison.Ordinal);

        // workflows, keepEnvironment, hiddenPlaces and keepOnFailure are refused given empty though leaving each out means
        // none, which neither of the other two kinds of list the topic names is: said apart from both, with the spelling
        // the refusal itself asks for.
        Assert.Contains(
            "workflows, which declares no workflow left out, agentPolicy.keepEnvironment, which gives no name back left "
                + "out, agentPolicy.hiddenPlaces, which adds no place left out, and a test invocation's keepOnFailure, which keeps no evidence left out, are refused given empty "
                + "too, so none is spelt one way: leave the key out for none.",
            Prose.Words(config.StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic names every member of a problem matcher - its name, pattern, severity and how a severity group is
    /// read, the groups of its place, its end and its stack's frame and until - and which phases each reads: those whose
    /// runner or invocation names it in matchers, or every one where nothing names it, a CI job's log by all.
    /// </summary>
    [Fact]
    public void ConfigTopic_NamesEveryMemberOfAMatcher_AndWhichPhasesItReads()
    {
        var config = Prose.Words(HelpText.Of("config").StandardOutput);

        Assert.Contains(
            "results matchers: a problem matcher for any other tool, in the shape editors and CI take, so its output is digested as "
                + "every tool's is - name, unique, the tool its diagnostics name; pattern, a regex; severity, error, warning or note, or "
                + "a group of the pattern whose text is read as editors read it (warn a warning; info, hint and notice a note; anything "
                + "else an error), error where it is left out; file, line, column, code and message, the groups holding each, the whole "
                + "match the message where none is named; end, the pattern of the last line of a diagnostic that runs on past its "
                + "match; and stack, where the tool prints a chain under it - frame, a pattern naming a frame's file, line, column, "
                + "symbol or module, and until, the line it ends at, else the first line no frame matches. A predefined runner's or a "
                + "test invocation's matchers names the matchers that read its output; one nothing names reads every build, test and "
                + "runner phase, and a CI job's log is read by all. Validated at load, a name no matcher answers to refused, each "
                + "pattern matched in time linear in what it reads, so one holding a backreference, a lookaround or an atomic group is "
                + "refused, naming it",
            config,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic, the README and the architecture each say that a project asking for xUnit v3's own report in what
    /// MSBuild hands its application, which nothing reads before the tests start, is refused by MSBuild as its tests start
    /// where the run's results are read and said where not, and that what the args give before the build is read first.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysMSBuildRefusesAProjectAskingForXunitsReport_WhereItsApplicationsRunSideBySide()
    {
        Assert.Contains(
            "Where a project asks for xUnit v3's own report in what MSBuild hands its application - TestingPlatformCommandLineArguments, "
                + "StartArguments or RunArguments, a file one of those names, or a variable the project gives it - which nothing reads "
                + "before the tests start, and its applications run side by side, MSBuild refuses that project as its tests are about "
                + "to start where the run's results are read, so no test runs, and the leg fails naming it and the property - what a "
                + "file or a variable asks, which MSBuild does not read, leaves the tests unwitnessed, unless MSBuild refused that "
                + "project - and it is said on the leg's line where they are not. "
                + "What the args give before the build - one of those properties after -p:, or a variable after -e - is read with them, "
                + "and has each report kept first.",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "Where a project asks for xUnit v3's own report in what MSBuild hands its application - `TestingPlatformCommandLineArguments`, "
                + "`StartArguments` or `RunArguments`, a file one of those names, or a variable the project gives it - which nothing "
                + "reads before the tests start, and its applications run side by side, MSBuild refuses that project as its tests are "
                + "about to start where the run's results are read, so no test runs, and the leg fails naming it and the property",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"and the targets file is told the verdict, never what it is made of, as a variable of that process alone (`{nameof(MSBuildWitness)}."
                + $"{nameof(MSBuildWitness.RefusesReports)}`, given by `{nameof(MSBuildWitness)}.{nameof(MSBuildWitness.Saying)}`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "by the rule's own reading, first: one of those properties after any spelling the SDK gives that option - `--property`, "
                + "`-property`, `/property`, `/p`, `-p`, `--p` (its `PropertyOption` of `CommonOptions`) - word by word, a response file among "
                + $"them read as the application reads one (`{nameof(DotnetTest)}.{nameof(DotnetTest.Handed)}`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The config topic, the README and the architecture say where a problem met as config.json is read stands - its
    /// place and line, (at &lt;path&gt;, line N), where its own words do not say them - and that a map's key written twice
    /// is named in both spellings, and a null value at its own place, as <c>ConfigStoreTests</c> holds them; and how a
    /// map sees its null value as it is added.
    /// </summary>
    [Fact]
    public void EveryDocument_SaysWhereAProblemOfConfigJsonStands_AndAMapsKeyWrittenTwiceInBothSpellings()
    {
        Assert.Contains(
            "The file is checked when it is read: unknown keys, a key written twice - in any case, a map's named in both spellings - "
                + "and references to undeclared names are rejected, with every problem listed at once. A value of the wrong form is said by what stands there and what is "
                + "wanted. A problem met as the file is read "
                + "says where it stands, ending (at <path>, line N) where its own words do not - a map's null value among them, named "
                + "by its key at its own place.",
            Prose.Words(HelpText.Of("config").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "is rejected when it is read, with every problem listed at once, several each on a line of its own - a map's key written twice named in both spellings, and "
                + "a problem met as the file is read ending `(at <path>, line N)` where its own words do not say where it stands. A value "
                + "of the wrong form is said by what stands there and what is wanted, a text, a number or a list of what, never by a type of .NET's.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "with the place in the file and the line it concerns where the parser knows them, `(at <path>, line N)` where the message "
                + "does not say them (`JsonRefusal.Said`, which says a host's refused description of itself so too, and says each value of the "
                + "wrong form, key nothing reads, key left out, null and key written twice in the file's own words, read from the type that would "
                + "have held it and never by that type's name):",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"A map's key too, its keys compared ignoring case (`{nameof(CaseInsensitiveDictionaries)}`): each map is made with a "
                + "comparer of its own, which the map asks of every key it adds and which, until the map is read whole, refuses one the "
                + "same as a key it holds, naming both spellings - `'local' is written twice, once as 'LOCAL'` - at the second key's own "
                + "place, `$.legs.LOCAL`. The serializer's own refusal there names no key.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "a map's null value as the serializer adds it, named by its key at its own place and line, `$.legs.local` "
                + $"(`{nameof(CaseInsensitiveDictionaries)}`): each map is made one of the harness's own, still a `Dictionary`, and read "
                + $"as an `IDictionary` (its converter, added with what makes the map by one member, `{nameof(CaseInsensitiveDictionaries.Apply)}`, "
                + "since either alone reads a map with its keys compared as written or a null value let through), so the serializer adds "
                + "each value through that interface, which the map takes up again to refuse a null one. Read as itself, a `Dictionary` is filled through "
                + "members no type can override, and a converter of the value's type would read every value of it outside the "
                + "serializer's place.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }
}
