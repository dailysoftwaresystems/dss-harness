using System.Globalization;
using System.Text;
using DssHarness.Core.Ci;
using DssHarness.Core.Anchors;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Secrets;
using DssHarness.Core.SetUps;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    /// <summary>
    /// What the config topic says of a .NET project's file that is a solution's only in another letter case: refused for each
    /// leg that builds it on a system where MSBuild compares a path's letters exactly, each named from the one rule
    /// (<see cref="SolutionFile.ComparisonOn"/>), and what init seeds of one.
    /// </summary>
    internal static string SolutionNameRule
        => "A .NET project whose path is a solution's only in another letter case, as App.SLN, is refused when config.json "
            + $"is read for each leg that builds it on {ReportText.Listed(PlatformNames.OperatingSystems.Where(os => SolutionFile.ComparisonOn(os) == StringComparison.Ordinal), "or")}: "
            + "MSBuild there compares a path's letters exactly, reads the file as a project's and never builds it, and a test of "
            + "it as the leg's build the same. The refusal names the leg and the name to give the file, its ending as MSBuild "
            + $"spells it; on {ReportText.Listed(PlatformNames.OperatingSystems.Where(os => SolutionFile.ComparisonOn(os) != StringComparison.Ordinal), "and")} "
            + "it is a solution. init seeds one only where MSBuild on the system its legs run on takes it for a solution, and "
            + "says it where not.";

    private static string RenderConfig()
    {
        var builder = new StringBuilder();

        builder.AppendLine("config.json");
        builder.AppendLine();
        builder.AppendLine($"  defaults       buildCores and testCores ({HarnessDefaults.DefaultCores} each), maxParallelLegs (per");
        builder.AppendLine("                 machine) and maxParallelLegsTotal (the whole fleet), default project,");
        builder.AppendLine("                 localCopy, where this machine's own legs work for every leg at once");
        builder.AppendLine("                 ('help legs'), stallSeconds, the stall bound nothing more specific replaces");
        builder.AppendLine("                 ('help runners'), admission, how heavy legs share a machine");
        builder.AppendLine("                 ('help admission'), and report, the thresholds a run report's");
        builder.AppendLine("                 signals are computed by ('help orchestrators'):");

        foreach (var (key, shipped, takes) in Orchestration.Flow.FlowReportThresholds.Keys)
        {
            builder.AppendLine($"                   {key}: {takes}, {shipped} where none is given");
        }

        builder.AppendLine("  results        matchers: a problem matcher for any other tool, in the shape editors");
        builder.AppendLine("                 and CI take, so its output is digested as every tool's is - name,");
        builder.AppendLine("                 unique, the tool its diagnostics name; pattern, a regex; severity,");
        builder.AppendLine("                 error, warning or note, or a group of the pattern whose text is read");
        builder.AppendLine("                 as editors read it (warn a warning; info, hint and notice a note;");
        builder.AppendLine("                 anything else an error), error where it is left out; file, line,");
        builder.AppendLine("                 column, code and message, the groups holding each, the whole match");
        builder.AppendLine("                 the message where none is named; end, the pattern of the last line");
        builder.AppendLine("                 of a diagnostic that runs on past its match; and stack, where the");
        builder.AppendLine("                 tool prints a chain under it - frame, a pattern naming a frame's");
        builder.AppendLine("                 file, line, column, symbol or module, and until, the line it ends");
        builder.AppendLine("                 at, else the first line no frame matches. A predefined runner's or a");
        builder.AppendLine("                 test invocation's matchers names the matchers that read its output;");
        builder.AppendLine("                 one nothing names reads every build, test and runner phase, and a CI");
        builder.AppendLine("                 job's log is read by all. Validated at load, a name no matcher");
        builder.AppendLine("                 answers to refused, each pattern matched in time linear in what it");
        builder.AppendLine("                 reads, so one holding a backreference, a lookaround or an atomic");
        builder.AppendLine("                 group is refused, naming it");
        builder.AppendLine("  toolchains     compilers, as environment and cache variables (msvc, gcc, clang)");
        builder.AppendLine("  sanitizers     instrumentation overlays composed onto a build");
        builder.AppendLine("  buildConfigs   named configurations (debug, release, o1, o2)");
        builder.AppendLine("  projects       what to build, and with which adapter (cmake, dotnet, dart)");
        builder.AppendLine("  hosts          this machine (local), WSL distributions (wsl) and ssh hosts (ssh),");
        builder.AppendLine("                 each with its own core counts and environment when they differ,");
        builder.AppendLine("                 and admission for this machine and each ssh host");
        builder.AppendLine("  emulators      ways to run programs for another processor on a host: qemu,");
        builder.AppendLine("                 Rosetta, Prism");
        builder.AppendLine("  developerEnvironments  what a toolchain's legs start in, set up on the host");
        builder.AppendLine("                 that runs them: visualStudio runs that instance's vcvarsall.bat,");
        builder.AppendLine("                 for the MSVC toolset an optional toolsVersion names ('help legs')");
        builder.AppendLine("  legs           units of work: os + processor (+ emulator) + project + toolchain");
        builder.AppendLine("                 + config (+ sanitizer), and localCopy, where a leg this machine");
        builder.AppendLine("                 runs itself works ('help legs'); buildSpaceGiB, the room a leg's");
        builder.AppendLine("                 build comes to, is 'help space'");
        builder.AppendLine("  legSets        named groups of legs, selected with --legs like a leg");
        builder.AppendLine("  tools          external tools to verify and install");
        builder.AppendLine("  predefinedRunners  multi-phase procedures such as a corpus test or a benchmark;");
        builder.AppendLine("                     one whose steps change the tree says writesTree ('help legs')");
        builder.AppendLine("  workflows      the workflows this repository runs, each defined by a yml file of its");
        builder.AppendLine("                 own under .harness-config/workflows/<name>/ and declared here by name");
        builder.AppendLine("                 alone; validate-workflow checks them ('help workflows')");
        builder.AppendLine("  workflowSources  where a remote use may come from beyond the repository: allow, the");
        builder.AppendLine("                 owners and repositories it may name (empty, and a remote use is refused);");
        builder.AppendLine("                 hosts, GitHub Enterprise hosts, each with the one credential its calls");
        builder.AppendLine("                 are given, \"credential\": {\"from\": \"env\", \"name\": \"<VARIABLE>\"}");
        builder.AppendLine("                 (required); pin, the refs it takes (tag-or-commit, the default, commit,");
        builder.AppendLine("                 or any, which allows a moving branch); offline, what stands in where the");
        builder.AppendLine("                 network keeps a ref from being resolved (refuse, the default, or");
        builder.AppendLine("                 last-resolved) ('help workflows')");
        builder.AppendLine("  setUp          what a run brings up around its work and down after, by name: its up");
        builder.AppendLine($"                 and down commands, lists of words, for '{ToolPackage.Command} up' and '{ToolPackage.Command} down',");
        builder.AppendLine("                 which take inputs; a test invocation's and a runner's setUp name them");
        builder.AppendLine("                 ('help setups')");
        builder.AppendLine("  commit         commit template and sign-off policy");
        builder.AppendLine("  sync           what the tree mirror carries, and what it must never carry; history,");
        builder.AppendLine("                 how much git history a copy is given: 'head' (the commit HEAD names,");
        builder.AppendLine("                 the default) or 'full' (every commit behind it too)");
        builder.AppendLine("  contention     tools that, running against a leg's build directory, void its result");
        builder.AppendLine("  worktrees      naming, path budget and path limit");
        builder.AppendLine("  anchors        the pending and done anchor registries, and how new ids are spelled");
        builder.AppendLine("  mutations      the mutation arms registry, its texts, the workers a leg sweeps");
        builder.AppendLine("                 with, its test binaries' report, and what each runner reads at");
        builder.AppendLine("                 run time, part of each arm's key ('help mutations')");
        builder.AppendLine("  providers      the companies whose models the tool reaches, each with its models: a");
        builder.AppendLine("                 model's API address, its keys' variable names (apiKeyNames, in the");
        builder.AppendLine("                 order they are tried), its client, its efforts, its sizes and its");
        builder.AppendLine("                 prices, with the date they were read - nothing of a model is in the");
        builder.AppendLine("                 tool's code ('help agent-clients'); as init writes them, GLM 5.4");
        builder.AppendLine("                 costs what GLM 5.3 does, for Z.AI has published no price of its");
        builder.AppendLine("                 own for it yet");
        builder.AppendLine("  tierConfig     each tier's models in the order they are tried: the first serves a");
        builder.AppendLine("                 step on the tier, the rest are its fallback; defaults.agentTier");
        builder.AppendLine("                 (balanced, as init writes it) is the tier of a step naming neither");
        builder.AppendLine("  balanceKeyUsage  off unless turned on: a provider's keys balanced by what each");
        builder.AppendLine("                 spent in the last seven days, a step starting on the one that spent");
        builder.AppendLine("                 least");
        builder.AppendLine($"  agentClients   the clients the tool builds in ({string.Join(", ", Agents.AgentProviders.ClientKinds.Select(kind => kind.Name))}), each");
        builder.AppendLine("                 by its name: update, claude-code's alone, says whether the tool");
        builder.AppendLine("                 installs and updates Claude Code with npm; auth, claude-code's");
        builder.AppendLine($"                 alone, how it signs in ({string.Join(", ", Agents.AgentAuth.All)}, {Agents.AgentAuth.Login}");
        builder.AppendLine("                 where nothing is said), and token the variable a token is held under;");
        builder.AppendLine($"                 {Agents.AgentClientSetting.ConfigDirKey} and {Agents.AgentClientSetting.ExecutableKey}, claude-code's alone, the variables");
        builder.AppendLine("                 that hold a specific login's Claude Code directory and the program");
        builder.AppendLine($"                 it starts ({Orchestration.ClaudeTranscripts.ConfigDirectoryVariable}, {Agents.ClaudeCode.ClaudeCodeUpdateService.ExecutableVariable} where none is named);");
        builder.AppendLine("                 maxRetries, maxRetryWaitSeconds and requestExtras, the API");
        builder.AppendLine($"                 clients' ({string.Join(", ", Agents.AgentProviders.ApiClients)}), their tries, longest wait and the");
        builder.AppendLine("                 fields merged into each request; requestsPerMinute,");
        builder.AppendLine("                 inputTokensPerMinute and outputTokensPerMinute, the API clients'");
        builder.AppendLine("                 too, the buckets that pace a lane's minute; cacheTtl, claude-api's");
        builder.AppendLine("                 and claude-code's, how long their requests are cached (5m where");
        builder.AppendLine("                 nothing is said); betas, claude-api's alone, the betas sent beside");
        builder.AppendLine("                 the tool's own; preserveThinking, glm's alone, whether Z.AI keeps");
        builder.AppendLine("                 the model's reasoning across turns; maxParallel, every client's,");
        builder.AppendLine("                 the requests of one provider and key under way at once - a");
        builder.AppendLine("                 claude-code launch counting as one (as many as the workflow's");
        builder.AppendLine("                 maxReasoningAgents has at work where nothing is said) - the gate");
        builder.AppendLine("                 of 'help agent-clients';");
        builder.AppendLine("                 a client holds no model, size or price - contextTokens and");
        builder.AppendLine("                 maxOutputTokens are a model's ('help agent-clients')");
        builder.AppendLine("  agentPolicy    what an agent may do beyond the rules built into the tool:");
        builder.AppendLine("                 restrictions, each one rule string, that only ever refuse -");
        builder.AppendLine("                 Write(.github/**), Read(secrets/**), Web(pastebin.com) - applied");
        builder.AppendLine("                 to every agent of every run under this configuration, beside a");
        builder.AppendLine("                 workflow's definitions and steps, none of them of commands, for no");
        builder.AppendLine("                 agent runs a command line;");
        builder.AppendLine("                 webDomains, the allow list of every page an agent reads and every");
        builder.AppendLine("                 result a search gives - a search source's own requests are held to");
        builder.AppendLine("                 the Web(...) rules alone (left out, any address); worktreeRules (true");
        builder.AppendLine("                 where nothing is said) and");
        builder.AppendLine("                 protectedPaths (true too), the switches of the rule sets 'help");
        builder.AppendLine("                 agent-clients' names; keepEnvironment, the secret-shaped names the");
        builder.AppendLine("                 claude child, harness_read's child and an agent's program keep - no key bounds a");
        builder.AppendLine("                 leg tool, bounded as a leg step is, by its legs' own bounds, the");
        builder.AppendLine("                 step's stallSeconds, timeoutMinutes and budget;");
        builder.AppendLine($"                 isolation, {ReportText.Listed(Agents.Isolation.AgentIsolationMode.Modes, "or")} ({Agents.Isolation.AgentIsolationMode.Required} where nothing is");
        builder.AppendLine("                 said), whether what the agents write is built, tested and run");
        builder.AppendLine("                 where this machine cannot isolate it; hiddenPlaces, more places the");
        builder.AppendLine("                 user keeps credentials in, each a whole path or one under ~/,");
        builder.AppendLine("                 hidden beside the declared ones, which it never takes away ('help");
        builder.AppendLine("                 agent-clients')");
        AppendWrapped(
            builder,
            $"the harness's own web search: sources, each by its name - its {ReportText.Listed([.. Web.Search.WebSearchSource.OwnKeys.Select(key => key.Name), "its kind's own keys"], "and")}, "
            + "laid over the built-in sources key by key, which init writes; defaults, the sources or "
            + "tags a step that names none searches, those turned on; "
            + $"and maxPerStep ({Web.Search.WebSearchSources.DefaultMaxPerStep}), the requests a step makes, a later page of a source's results among them ('help web-search')",
            "  agentWebSearch ");
        AppendWrapped(
            builder,
            "what an agent is given of the work it goes on with: compaction, the engine's compaction's - "
            + $"reducedChars ({Agents.AgentCompactionBounds.DefaultReducedChars}) and callInputChars ({Agents.AgentCompactionBounds.DefaultCallInputChars}), "
            + "each a positive number at its default where it is left out ('help agent-clients'). No key bounds "
            + "the continuation record: it holds every step, every changed path and every "
            + "iteration, nothing of it cut, its pages read by read_result",
            "  agentContext   ");
        builder.AppendLine();
        builder.AppendLine("A list whose absence means every one of what it names, or a set the tool chooses, is");
        builder.AppendLine("refused given empty, as --legs given no name is: a runner's legs and steps; a tool's");
        builder.AppendLine("platforms, toolchains, legs, processors and emulators; a toolchain's platforms; an");
        builder.AppendLine("emulator's phases; ci.workflows; test.inputs; a project's targets and");
        builder.AppendLine("rebuildableFormats; a platform's toolSearchDirectories; agentWebSearch.defaults.");
        builder.AppendLine("Leave the key out instead. A list whose empty form means none - such as");
        builder.AppendLine("sync.neverTransfer, sync.exclude or");
        builder.AppendLine("contention.buildTools - takes [] as that. workflows, which declares no workflow left");
        builder.AppendLine("out, agentPolicy.keepEnvironment, which gives no name back left out,");
        builder.AppendLine("agentPolicy.hiddenPlaces, which adds no place left out, and a test");
        builder.AppendLine("invocation's keepOnFailure, which keeps no evidence left out, are refused");
        builder.AppendLine("given empty too, so none is spelt one way: leave the key out for none. A runner's list");
        builder.AppendLine("under mutations.runReads, which would say nothing given empty, is refused so: leave the");
        builder.AppendLine("runner out instead.");
        builder.AppendLine();
        builder.AppendLine("A toolchain, a build config and a sanitizer overlay compose: each contributes");
        builder.AppendLine("environment and cache variables, so clang x debug x asan needs no entry of its");
        builder.AppendLine("own. Each combination builds in its own directory, keyed by that combination,");
        builder.AppendLine("so two toolchains never share one build tree.");
        builder.AppendLine();
        builder.AppendLine("A combination's directory is kept between builds, and its build system decides");
        builder.AppendLine("what to rebuild. It starts from clean only where one of these holds, and the");
        builder.AppendLine("leg's line says which, as 'rebuilt from clean:':");
        builder.AppendLine();
        builder.AppendLine("  - another variant built there last, as its record says: a mutation worker builds");
        builder.AppendLine($"    in {VariantKey.BuildRootName}/<key>, named by its variant's key, which two variants' names can");
        builder.AppendLine("    come to alike ('help mutations')");
        builder.AppendLine("  - the build before it cannot be trusted: a phase spanned a clock step, the inputs");
        builder.AppendLine("    moved while it ran, something else used the directory, an input could not be");
        builder.AppendLine("    read, or MSBuild made one thing there of more than one project, as of one that");
        builder.AppendLine("    another of its name replaced, or that another file built there holds");
        builder.AppendLine("  - a .NET build there was stopped or killed, or a node or a compiler of it was:");
        builder.AppendLine("    what it made can be half written, and newer than its sources, which MSBuild");
        builder.AppendLine("    takes as made; where its bound stops one from clean twice in a row, the leg's");
        builder.AppendLine("    line says to raise defaults.stallSeconds");
        builder.AppendLine("  - a compiler CMake identified is not what is at its path now: CMake identifies a");
        builder.AppendLine("    compiler once, so one updated in place is never identified again");
        builder.AppendLine("  - what a CMake or .NET build is given is not what the last one there was, which");
        builder.AppendLine("    its build system does not wholly work out again: its generator, build type or");
        builder.AppendLine("    configuration; a cache variable or MSBuild property; a variable the");
        builder.AppendLine("    configuration sets, or the developer environment; wherever it is set, a");
        builder.AppendLine("    variable the CMake or MSBuild files name, and for CMake any that it, a compiler");
        builder.AppendLine("    or a linker reads, such as CFLAGS, for .NET Configuration or Platform - but");
        builder.AppendLine("    PATH, and where temporary files go, only where the configuration sets them;");
        builder.AppendLine("    for .NET every variable, where its files read them all or one by a name");
        builder.AppendLine("    neither their properties nor the SDK's or a package's tell, or import one, or");
        builder.AppendLine("    have a task's code in one (<Code Source=\"...\" />), that cannot be told, which");
        builder.AppendLine("    the line says, and why where a file of the SDK's, of a package's or above the");
        builder.AppendLine("    repository could not be read to tell it;");
        builder.AppendLine("    for CMake each one a name its files make of their own variables can be, as");
        builder.AppendLine("    $ENV{${X}_HOME} or find_package(${X}) do, by every value those files, the");
        builder.AppendLine("    presets and cacheVars give them: where that does not tell it all, as of a");
        builder.AppendLine("    variable CMake itself or a package sets, or of any where project() runs a file");
        builder.AppendLine("    none of the tree's, as a toolchain's installed elsewhere, each build says which");
        builder.AppendLine("    read of which file it does not track, and none starts from clean by it;");
        builder.AppendLine("    for .NET also the");
        builder.AppendLine($"    {MSBuildResponseFiles.AboveName} or {MSBuildResponseFiles.BesideName} it reads, with the files and the");
        builder.AppendLine("    variables those name, and any response file its command line names;");
        builder.AppendLine("  - an input that changed since that build began is dated no later than the newest");
        builder.AppendLine("    file it left, which a build system ordering dates would miss; the line names");
        builder.AppendLine("    the input, that file and both dates");
        AppendWrapped(
            builder,
            "for .NET, a file that says what there is to build - "
            + $"{ReportText.Listed([.. BuildAdapters.For("dotnet").DefinitionKinds!.Entries, "one of any other name that one of them imports or has a task's code in"], "or")}, git tracking it or not - was added, changed "
            + "or removed, whatever its date, as Visual Studio changes a .csproj.user: MSBuild compares the dates of what a "
            + "step is made from alone, and what such a file says can reach any step",
            "  - ");
        builder.AppendLine("  - for CMake or .NET, a file of the tree is gone, and the directory holds one with");
        builder.AppendLine("    its name and a size it had, at any build since the directory was started: a step");
        builder.AppendLine("    of the project's own can have copied it there for its tests, and no build need");
        builder.AppendLine("    remove that; or a link of the tree, or a junction, leads elsewhere, or took a");
        builder.AppendLine("    file's place or left it one: a build system asks only the date of what is there");
        AppendWrapped(
            builder,
            "for CMake, a file came, or is gone, that a compile may include or ask for now, and what its compiles read is not "
            + "told: it is neither ninja nor make that built there, or CMake's cache does not say which. Or it is told, and "
            + "this build would not make again all that is in doubt, as where that is outside the build directory, or reached "
            + "through a link, or something other than ExternalProject runs the build that made it",
            "  - ");
        builder.AppendLine("  - for CMake, a link of the tree to a directory came, or is gone, or one in the");
        builder.AppendLine("    build directory did, or leads elsewhere, as it builds: nothing lists what can be");
        builder.AppendLine("    found below one");
        AppendWrapped(
            builder,
            "for CMake, what the rules made as this build began, or as one that did not run all its phases did, is there and "
            + "no rule of ninja's or make's makes it any more after a phase, as after a target or an output of a custom "
            + "command is renamed: no build tool removes it, and what reads, runs or looks for it would take it. An object "
            + "no target has any more is only removed. What a configure itself no longer makes is in no rule, and stands; "
            + "so does what a configure run outside this tool left no rule making, which nothing tells from that",
            "  - ");
        AppendWrapped(
            builder,
            "for CMake, a file that the build phase changed, and that no rule makes, changed again after what is made of it "
            + "was made again for that, and some of it is as it was: not all of that is of the same file",
            "  - ");
        builder.AppendLine("  - for CMake, a source that another build can have generated, as it is outside");
        builder.AppendLine("    the directory, is not as the last build here left it");
        builder.AppendLine("  - for CMake, the cache is to go, as below, for a file that changed, and the build");
        builder.AppendLine("    runs another CMake build by itself, which keeps a cache that nothing makes");
        builder.AppendLine("    again, as it does where only the configure of that one read a file of the tree");
        builder.AppendLine("    that changed; or neither ninja nor make builds it, or one in it, and so");
        builder.AppendLine("    nothing tells what its rules no longer make");
        builder.AppendLine("  - nothing can say: no record of what it was built from, or of what a CMake or");
        builder.AppendLine("    .NET build was given, as an earlier version made none; a CMake, MSBuild or");
        builder.AppendLine("    response file that says some of it cannot be read, names a response file read");
        builder.AppendLine("    already, in any case, names none by a bare @, or stands in a folder whose name");
        builder.AppendLine("    MSBuild cannot put for %MSBuildThisFileDirectory%, each of which ends an MSBuild");
        builder.AppendLine("    build; the files git tracks could not be listed; or an input, its date or the");
        builder.AppendLine("    directory could not be read");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A CMake build that finds one of these only once it has begun starts again from clean in the same run, and once: "
            + "one from clean has nothing of an earlier build to doubt.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "CMake keeps in its cache what an option's default, a find or a check came to, whatever its files say since. So "
            + $"where a file that says what there is to build - {string.Join(", ", BuildAdapters.For("cmake").DefinitionKinds!.Entries)} - "
            + "is added, changed or removed, or any other that CMake says its last configure read or depends on, wherever it "
            + "is - for a directory, which names are in it - the next build is configured without the cache, and says so: it "
            + "works all of that out again, and what was "
            + "compiled is kept wherever it comes to the same. So is the next after a configure that failed, as it says none. "
            + "What a check or a find came to from a file that CMake was not told of is not worked out again where that one "
            + "alone changes. "
            + "Each project that ExternalProject builds there is configured again without its own cache too, and neither "
            + "fetched nor built from clean. "
            + "A file CMake is not told of, as one file(READ) alone takes, counts where CMAKE_CONFIGURE_DEPENDS names it. What a "
            + "configure makes only where it is not there - below if(NOT EXISTS) - it does not make again, nor does its "
            + "file(COPY) copy what has the date of what is there.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "ExternalProject builds a project once, unless it is given BUILD_ALWAYS, and sees no change of its sources. So "
            + "where a file of the tree came, changed or is gone, its own build tool is asked again, and makes what changed, "
            + "of each project whose sources are in a directory the file is below; and of each where nothing says where they "
            + "are, or one of them is a link to a directory. So it is of each that is a CMake build where a step is made of "
            + "that file, as ninja and make say, or that another tool builds; and where the configure of one read it, that is "
            + "configured without its cache first. CMake records nothing of a plain file(GLOB), which only a configure takes "
            + "again: so where a file came or is gone below the sources of one that CMake configures, or in a directory that "
            + "holds a file its configure read, that is configured again over its cache; and so it is where its own cmake, run on "
            + "the script CMake writes for a glob with CONFIGURE_DEPENDS, says that one finds otherwise now, wherever it looks, "
            + "or configured without its cache where that cannot be told. A file of the build directory that a phase changes "
            + "counts likewise for a CMake build that ExternalProject runs, ran in that phase or not, as a step of its own can "
            + "write the file after its tool looked; and where the build phase changed it, that runs again. What "
            + "another kind of project reads outside its sources is not told, nor what its configure or its download does, nor "
            + "what a plain glob of a directory elsewhere finds; and a CMake build that something else runs is left to that.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "ninja asks when a file was written that none of its rules makes before it runs any, and so takes one that a step "
            + "changes unsaid, as a header that ExternalProject installs or a script writes, for what it was. So where the "
            + "build phase changed such a file, each output made of it is removed, where one of them was made before, and the "
            + "build phase runs again; but not where the file holds what the last build that finished left in it, as one that "
            + "is copied each time does. Each file has this done once in a build. And neither ninja nor make sees a file that "
            + "comes with a date no later than that of what was made of it, as one that CMake copies or installs, or that is "
            + "unpacked, can have, nor one that comes with the date it had and another length or content, as an archive whose "
            + "entries keep theirs unpacks it: where any phase leaves such a file, what is made of it is removed likewise, in a "
            + "project that ExternalProject builds too. Whatever decides this takes what stands at the name of what a build "
            + "makes one way in one build: a file, or a link - to nothing too, or on Windows a junction - which goes as itself "
            + "and is dated as itself; a directory there is none of it, left as it stands, and said once, where one is there still, as a build that went on from "
            + "what it found ends - never in one that starts from clean at any point, which makes all again. So does what says a build's "
            + "outputs are not its leg's alone.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A build tool compiles again for a file that a compile read, never for one it would now find before that, nor for "
            + "one it asked for with __has_include and did not find, or did. So where a file came, or is gone, and ninja or "
            + "make built there, each output whose compile that can change is removed, for the build to make again, and the "
            + "build says how many: one that read a name of that file, in quotes or between angle brackets, that leads to it "
            + "- through any link, or into a framework as Apple's compilers look there - from beside the file that holds the "
            + "name, from the directory it runs in, or from one that its command, its environment or its "
            + "compiler names. Where a macro spells the name, it is that of a file the compile read. One made in a project "
            + "that ExternalProject builds is made again by that project. Each file that the build "
            + "itself makes counts likewise, after each phase, and the build phase runs again where something went, each "
            + "output once at most. A build that failed, or was stopped, may have missed what came or went as it ran: what it "
            + "made counts for the next, as does each file of the tree written again since it began. A question "
            + "a macro spells the name of is not seen to, nor a name in no quotes or brackets, nor one that a step makes of "
            + "what a file holds; nor a file that comes and goes within one build that does not finish; nor, with any other "
            + "build tool, a file the build itself makes. What a step finds is not told either where nothing says which of it "
            + "and what makes that runs first.");
        builder.AppendLine();
        builder.AppendLine("A change dated after that build is left to the build system, which rebuilds what");
        builder.AppendLine("it knows reads it: an output a custom command makes from a file it names in no");
        builder.AppendLine("DEPENDS is not remade, nor one that a link makes of a library its linker finds by");
        builder.AppendLine("name, nor one an MSBuild target of the project's own makes of");
        builder.AppendLine("a list of files, as one of them goes, where its Inputs hold no file that says the");
        builder.AppendLine("list. A project's rebuildableFormats says which files are inputs,");
        builder.AppendLine("by extension or whole name such as '.cpp' or 'CMakeLists.txt', in place of what");
        builder.AppendLine("its type reads, and a file with no extension always is one; an edit to any other");
        builder.AppendLine("file never discards a directory.");
        builder.AppendLine();
        builder.AppendLine("A build passes only where every file its project's buildOutputs names, relative to");
        builder.AppendLine($"the build directory, is there afterwards. An entry may name {BuildOutput.ConfigDirectoryPlaceholder}: the directory");
        builder.AppendLine("the project's build system names for the leg's configuration - for .NET the");
        builder.AppendLine("configuration in lower case, as in bin/App/debug/App.dll, for CMake with a generator");
        builder.AppendLine("that holds several configurations (Ninja Multi-Config, Visual Studio, Xcode) the");
        builder.AppendLine("cmakeBuildType, as in Release/app - and no other placeholder; a leg whose build");
        builder.AppendLine("system names none refuses it. init seeds a .NET project's:");
        builder.AppendLine("each project of its solution, at its assembly, read from the project file and the");
        builder.AppendLine("Directory.Build.props MSBuild imports for it.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A CMake project that declares no buildOutputs, as init writes one, is held to the files CMake itself names: of each target "
            + "a build of what it asks for makes, its program or library, as this build's own configure answered CMake's file API and as "
            + "ninja's build files say which targets those are. One of them not there leaves the leg unwitnessed, naming it. A leg stays "
            + "unwitnessed, saying why, where that tells nothing: a generator other than Ninja's, several "
            + "configurations in one build directory where none is said to be the one built, or targets that make no program or library. A .NET project that declares none is held "
            + "to the assembly each project its build made put in place, for each framework, as the SDK says it while it builds; one is "
            + "undeclared still where MSBuild said nothing of its build, as with a repository that sets CustomAfterDirectoryBuildTargets for "
            + "itself, or no project put one in place. A Dart project's is the file its own command writes; "
            + "one that names no targets has no program to compile, so its build is dart pub get alone - flutter pub get where its pubspec.yaml takes the "
            + "Flutter SDK - and a leg that passes says that its build compiled nothing. A list that is declared is held to as "
            + "it is, whatever the build tool names.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg left unwitnessed for one of three things says which in --json, as unwitnessed: undeclared, its project declares no "
            + "buildOutputs and nothing told what the build makes; compiler, CMake identified no compiler for a language its toolchain's "
            + "compilerId names; missing, a file the build was to make is not there. One left undeclared keeps the files its build directory "
            + $"holds among its records, as {BuildOutputsList.Phase}{PhaseLogs.Extension}: a line each, numbered: written by this build or there before, what the build tool says of it - made, unsaid or its own - and its path. A run of a workflow "
            + "fills the entry in ('dssharness help workflows').");
        builder.AppendLine();
        AppendWrapped(builder, SolutionNameRule);
        builder.AppendLine();
        builder.AppendLine("A host's env reaches every process a leg starts there - each build phase, the");
        builder.AppendLine("ninja that reads the build's dependency records, the test runner, each step of");
        builder.AppendLine("a runner - as the lowest layer, so everything more specific still says");
        builder.AppendLine("otherwise. The developer environment the leg's toolchain names is set up over");
        builder.AppendLine("it, on that host. From lowest to highest:");
        builder.AppendLine();
        builder.AppendLine("  build    host env, developer environment, then the variant's (toolchain, build");
        builder.AppendLine("           config, sanitizer, project)");
        builder.AppendLine("  test     host env, developer environment, then the test invocation's env, and its");
        builder.AppendLine("           shard form's where its tests are split by one");
        builder.AppendLine("  run      host env, developer environment, then the runner's values and secrets,");
        builder.AppendLine($"           its env, the action's inputs as INPUT_<NAME> where a {PredefinedActions.ReadInputs}");
        builder.AppendLine("           step read them, the phase's or step's");
        builder.AppendLine();
        builder.AppendLine("Names compare ignoring case, as on Windows. A PATH set in a host's env is where");
        builder.AppendLine("that host finds every one of those programs, which no survey can see: none of");
        builder.AppendLine("them is required of the host before a leg starts, and each is the run's to find -");
        builder.AppendLine("but in a developer environment, whose PATH, built over the host's, is looked in");
        builder.AppendLine("before the leg starts.");
        builder.AppendLine("A host running a leg another machine sent it reads the section that machine");
        builder.AppendLine("names it by, never 'local', which in their shared file is the machine that sent it.");
        builder.AppendLine();
        builder.AppendLine("An ssh host's holdAwakeSeconds holds it awake between commands, until a command's");
        builder.AppendLine("own keepAwake takes over: as each command finishes with it, the host starts a");
        builder.AppendLine("DssHarness of its own that runs its keepAwake - {pid} filled in with that process -");
        builder.AppendLine("for that many seconds, and goes on once the connection has ended. The next command's");
        builder.AppendLine("own keepAwake ends it there, as does an update of DssHarness there, whatever version");
        builder.AppendLine("left the hold: the update waits for that process to go. A newer");
        builder.AppendLine("hold replaces an older one. It needs keepAwake, which it runs; a hold that cannot be");
        builder.AppendLine("left is said and fails nothing. On a Windows host, OpenSSH may end that process with");
        builder.AppendLine("the connection.");
        builder.AppendLine();
        builder.AppendLine("A host's keepAwake - [\"caffeinate\", \"-dimsu\", \"-w\", \"{pid}\"] on macOS - runs on that");
        builder.AppendLine("host while a leg's own work does, {pid} filled in with the DssHarness process");
        builder.AppendLine("running the leg, and is stopped when the work ends. One that cannot start, or");
        builder.AppendLine("ends early, is said and fails nothing: a sleep it did not prevent still marks the");
        builder.AppendLine("phase it interrupted suspect, as on a host that declares none. A host's compiler");
        builder.AppendLine("cache is its own variable in env, CCACHE_DIR for ccache.");
        builder.AppendLine();
        builder.AppendLine("Selected legs run at the same time, and a command waits for all of them. Within");
        builder.AppendLine("a leg the order is fixed: sync when its copy needs it - a host's, or its own in the");
        builder.AppendLine("tree's .legs - then build on buildCores cores, then test on testCores cores. Where a");
        builder.AppendLine("leg runs is measured before anything starts; see");
        builder.AppendLine($"'{ToolPackage.Command} help legs'.");
        builder.AppendLine();
        builder.AppendLine("A verdict must describe the code, not the moment it ran in. Every test invocation");
        builder.AppendLine("declares a successPattern, since exiting 0 is not proof anything ran. A leg whose");
        builder.AppendLine("test inputs change while it runs, whose copy - a host's, or its own - could not be");
        builder.AppendLine("made the tree the run began with because a file in it changed first, or whose build");
        builder.AppendLine("directory another process uses, gets no pass or fail at all.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "On Linux its inputs are watched only as deep as they lie - each directory holding one, for its own files, and "
            + "each directory above one, the root among them, for the names of the directories in it alone - so a build in "
            + "another tree below the worktrees root, which init keeps in git by a placeholder, is never heard; every such "
            + "directory is watched, however many there are, through one inotify instance for the whole process, and this "
            + "user's inotify watches running out is said as the limit it is (fs.inotify.max_user_watches). On Windows and "
            + "macOS, and on Linux where inotify cannot be called directly - where .NET's watcher stands in, and the process "
            + "says so once - a tree is one watch of its root, all the way down, and what it hears counts only where it names "
            + "an input or a directory above one. Where events come faster than the system's buffer or queue holds them, "
            + "every input is looked at again as the work ends against how the work found it, and one that no longer stands so counts. "
            + "One that was touched meanwhile and stands as it did - its change time alone another, as a file moved aside and "
            + "back or put back with its old time keeps - or a directory above it that was, leaves the leg unmeasured, naming it, "
            + "and none touched leaves it as it was. On macOS, whose watch can hear nothing without saying so, what it told "
            + "nothing of is looked at so after every run. "
            + "A directory that holds inputs, or lies above some, going, arriving or "
            + "changing its name counts every input in or below it, under both names of a rename, though it be back when the "
            + "work ends; one merely written to counts none. A leg whose inputs cannot be watched at all runs none of its "
            + "work, and ends unmeasured at once, saying why ('help verdicts'). Durations that diverge between legs, or that span a clock step or a host "
            + "sleep, are marked suspect, and never change a verdict.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"countPattern is matched against each line the tests print: its named group '{TestService.TotalGroup}' "
            + $"captures how many ran, from the first line it matches; or, where it has no such group, its group "
            + $"'{TestService.PartGroup}' how many of one part ran, each time it matches, added up, as dotnet test on VSTest "
            + "counts each project's alone. ctest from CMake 4.4 on ends a run in which nothing failed with '100% tests passed out "
            + $"of 12', without the failed: the pattern init writes, '{Ctest.CountPattern}', reads both, and one written by an "
            + $"earlier version, '{Ctest.CountPatternBefore}', reads no count there until it is changed to it, which its leg "
            + "warns of once a run, its verdict standing. dart test and flutter test, given no reporter, choose one by where they "
            + "run, and end in other words where GITHUB_ACTIONS is true or a coding agent runs them: name it in args, as init does "
            + $"for both, '{DartTest.ReporterArg}', and one pattern reads them everywhere.");
        builder.AppendLine();
        builder.AppendLine("A test count countPattern reads that differs from the other legs of the same project");
        builder.AppendLine("and test set is marked on its own - 'test count differs', and testCountDiffers and");
        builder.AppendLine("testCountNote in --json - never as a timing, and never changes a verdict either. A");
        builder.AppendLine("test invocation's testSet declares a set that differs on purpose, such as a");
        builder.AppendLine("platform's own tests:");
        builder.AppendLine();
        builder.AppendLine("  \"test\": {");
        builder.AppendLine("    \"all\": { \"runner\": \"ctest\", \"successPattern\": \"...\", \"countPattern\": \"...\" },");
        builder.AppendLine("    \"windows\": { \"testSet\": \"windows\" }");
        builder.AppendLine("  }");
        builder.AppendLine();
        builder.AppendLine("Windows legs are then compared with each other, and every other leg with the rest.");
        builder.AppendLine("A leg's os names its section however it is spelled - Windows as windows - as every");
        builder.AppendLine("per-system setting is read.");
        builder.AppendLine();
        builder.AppendLine("'test --filter', '--exclude' and '--label' reach the runner through the invocation's");
        builder.AppendLine("filterArg, excludeArg and labelArg, so one set of options serves every runner. Each is");
        builder.AppendLine("given its value in the next argument, or in its own where it ends with '=', as");
        builder.AppendLine("GoogleTest's --gtest_filter= must, for it reads a value nowhere else. For");
        builder.AppendLine("ctest, '-R' chooses tests by name, '-L' chooses them by label and '-LE' leaves a label");
        builder.AppendLine("out; a label could otherwise be left out but never chosen. The filter chooses the tests");
        builder.AppendLine("to run, each --exclude leaves its tests out, and each --label names one more the tests");
        builder.AppendLine("to run must carry. A runner that does not leave out each of several exclusions given");
        builder.AppendLine("apart - ctest leaves out only what every -LE matches - declares excludeJoin, and several");
        builder.AppendLine("reach it as one value joined by it: '|' for ctest, which init seeds. Where ctest's args");
        builder.AppendLine("give its excludeArg themselves, the exclusions are added to those values instead,");
        builder.AppendLine("where they stand: to each -LE's, and to the last -E's. An empty excludeJoin gives each");
        builder.AppendLine("its own excludeArg over a join the shared section declares.");
        builder.AppendLine();
        builder.AppendLine("'test --filter' may be given more than once, each value a unit that names tests, and");
        builder.AppendLine("the tests any unit names run. None of ctest, dotnet test and dart test runs them given");
        builder.AppendLine("its filter option apart - ctest keeps only the last -R, dotnet test refuses a second");
        builder.AppendLine("--filter, and dart test runs only a test every --name matches - so the units reach");
        builder.AppendLine("each as one value joined by '|', the join the harness knows each of the three reads");
        builder.AppendLine("as alternatives, where its invocation declares no filterJoin; init writes none.");
        builder.AppendLine("So are flutter test, dart test started by dart run or fvm, jest, vitest, Playwright");
        builder.AppendLine("and PHPUnit, each known by how its command starts it - by a script of its project once");
        builder.AppendLine("a run reads the script - none of which runs them given apart either: package:test runs");
        builder.AppendLine("only a test every --name matches, jest reads every -t as one expression joined by ',',");
        builder.AppendLine("vitest refuses a second -t, and Playwright's --grep and PHPUnit's --filter keep only");
        builder.AppendLine("the last. One of several units Playwright would read as an expression between two '/'");
        builder.AppendLine("- one that begins with '/' - and one PHPUnit reads as no expression whole - one that");
        builder.AppendLine("does not begin with a letter or a digit, or holds '/', '@' or '#' - is refused, to be");
        builder.AppendLine("given in a run of its own. A batch file's run is refused where an argument holds a '%',");
        builder.AppendLine("a '\"' or a control character, which no line carries to it as it is; fvm's on Windows,");
        builder.AppendLine("which hands what it is given to cmd.exe unquoted, where one holds what cmd reads as its");
        builder.AppendLine("own, a '|' joining units among it.");
        builder.AppendLine("GoogleTest keeps only the last --gtest_filter=, and reads every pattern after a '-' as");
        builder.AppendLine("one to leave out: its units are joined by ':', and one of several that holds a '-' is");
        builder.AppendLine("refused, to be given in a run of its own.");
        builder.AppendLine("Another runner is given each unit after a filterArg of its own where it declares no");
        builder.AppendLine("filterJoin, and an empty filterJoin does that over a join the shared section");
        builder.AppendLine("declares. A workflow's test step gives a filter written out as a list the same way.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test invocation may name what a failed run keeps as evidence: keepOnFailure, paths relative to the "
            + "leg's build directory - files, directories, or patterns, {buildDir} among the names they may use. When "
            + "the invocation does not pass, whatever the verdict, what they name is copied into kept-on-failure/ beside "
            + "the leg's log, each file's tree as it stood under the build directory, within keepOnFailureCapBytes kept "
            + $"in all ({DiskSpace.Size(Testing.KeptOnFailure.DefaultCapBytes)} where it is left out). A pass keeps "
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
            + "transport: 'sync --pull' takes the kept-on-failure directory within that host's run.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test invocation may also name where its runner writes its structured results: results, paths under the "
            + $"run's results directory, {{{LegPathNames.ResultsDirectory}}} - files or patterns, named as keepOnFailure names its own, "
            + "and refused when config.json is read where one names anything else. Each run of the invocation has a results "
            + "directory of its own, in the leg's records of the run (<run>/<leg>/results/<phase>/), made empty before the "
            + $"runner starts; its args point the runner there through {{{LegPathNames.ResultsDirectory}}}, which nothing but a test "
            + "invocation's args, results and shard form may name, so a file read there is that run's and never an earlier run's. Where "
            + "the tests' failure is the leg's verdict, each file is read where it is - nothing is copied, nothing is read "
            + "through a link, a file is read as a stream however large, a result or a case at a time - and digested with "
            + "every other into the typed diagnostics and test failures the leg's entry carries, so a red result starts from "
            + "what a file already holds instead of a log searched for it. A file is known by its own shape, never by its "
            + "name: a TRX (dotnet test --logger trx, Microsoft's TRX extension's --report-trx, xUnit v3's --report-xunit-trx), the JUnit XML family (ctest --output-junit, "
            + "gtest --gtest_output=xml, Catch2, jest-junit, vitest), Dart's --reporter json stream, and a SARIF log in its "
            + "2.1 and 1.0 forms (csc -errorlog, gcc -fdiagnostics-format=sarif-file, clang -fdiagnostics-format=sarif) are "
            + "read with their messages, their places and their durations, masked as the phase's log is - a TRX's and Dart's "
            + "failures with their stacks, and what a JUnit case's own test printed (its failure's body, its system-out and "
            + "system-err) read by the runner's parsers, a stack there by its runtime's own form: a case is said through one "
            + "failure its test printed - the crash its program died of where the case crashed or timed out, so that test and "
            + "the case are one failure, crashed where the case says only that its test failed, else the first - and a case "
            + "that says only how its test ended (CTest's 'Failed') takes its message and its place from it, or where nothing "
            + "printed is typed, says all its test printed. A skipped test is no failure. A file no form owns, a "
            + "path naming nothing, a file a crash cut short past what it gave, and a line of the Dart stream that is no event "
            + "are said in the digest's unparsed lines, not refused - the failure may have been before the file was written. "
            + "The phase's own log is read by its runner's parsers all the same, beside what the files gave, each finding "
            + "said once: what the files lack - a diagnostic, a crash, a host that died, a test that hung - is added, and a "
            + "test both name - the console's printing of the failure a case was said through among them - is the file's, "
            + "given what the log holds of it and the file lacks, its range in the log among it. Where the file kept none of a "
            + "case's output, or nothing typed in it, the console's lines under that test's CTest status line are read as that "
            + "output: the case is said through a failure printed there by the same rule, its message, its place and its range "
            + "that failure's, and every other failure there is said as its own, so nothing the run printed of a failure is "
            + "out of the digest's reach. A process that died of the error a case's test threw is a crash the files lack, said "
            + "beside it. A pass reads nothing, as it keeps nothing. "
            + "init seeds the arguments the "
            + "shipped runners take for these files - ctest --output-junit, dotnet test --logger trx with --results-directory, "
            + $"dart test --file-reporter, or flutter test for a package whose pubspec.yaml takes the Flutter SDK - each writing into {{{LegPathNames.ResultsDirectory}}}, and names the files under results "
            + "to match; where the global.json dotnet reads - the nearest at the root or above it, which init names - puts dotnet test on Microsoft.Testing.Platform (test.runner), which "
            + "refuses VSTest's --logger before a test runs, dotnet test is seeded --results-directory alone and no file, for "
            + "a report there is each test framework's own option and every test application of the solution is given the "
            + "same arguments - a repository whose test projects share one adds it, with the files it writes. Where they write "
            + $"xUnit v3's own report (--report-xunit-trx, or any option that begins {DotnetTest.XunitReports}, by one dash or two "
            + "and in any case, as the platform reads an option) - asked by the args, by a response file they name after @, read "
            + "as dotnet reads one until its own arguments end at a -- (each line an argument, a file a line names read in turn, "
            + "once however many name it, where it is named last) and as each application reads one after it (the words of each line, a double quote holding "
            + "white space in one, a file a word names read in turn, once however many name it, where it is named last), by a variable they start with - the leg's, its host's, or one the harness was "
            + $"itself started with - which the platform reads as its configuration ({TestingPlatformConfiguration.OptionsSection}__ "
            + "and the option's name, in any case), or by an application's "
            + $"configuration file, the one {TestingPlatformConfiguration.Option} names or else the one beside each application the "
            + "leg's build made - which xUnit v3 names by "
            + "the user, the machine and the microsecond each application started in - never by the application - in the one "
            + "results directory they all write to, dotnet test there keeps each report, in a run as in each of its shards: on "
            + $"the .NET SDK {DotnetTest.LaysOutFrom} and later, by the version dotnet names, it gives each application a folder of its own "
            + $"({DotnetTest.LayoutOption} {DotnetTest.OwnFolders}) and runs as many beside each other as the leg, or the shard, has cores, "
            + "and a report the leg's results name by its file's name, or by a pattern of such names, is read in each folder; on SDK 10, which has no such folders, it "
            + $"runs them one at a time ({DotnetTest.ParallelApplicationsOption} 1), so an SDK {DotnetTest.LaysOutFrom} is what makes them run beside "
            + "each other. Each is given last of its own arguments, before the -- or the response file that ends them. Another number "
            + "than 1 the args give for that option, or none, is refused, naming it. A report they are given one file's name for - an option that begins "
            + "--report- and ends -filename, in any spelling the platform reads, or a VSTest logger's "
            + $"{DotnetTest.LoggerFileName} - each application writes over the one before it, where they share a results "
            + "directory: refused before the tests run where the run's results are read from that file, and said on the leg's "
            + "line where they are not. Where a project names such a file in what MSBuild hands its applications - "
            + "TestingPlatformCommandLineArguments, StartArguments or RunArguments, or a file one of those names - as MSBuild says "
            + "it as the tests start, it is held to the same after they ran: the tests prove nothing where the run's results are "
            + "read from that file, naming each project, the property and the file, and it is said on the leg's line where they "
            + "are not. Where a project asks for xUnit v3's own report in what MSBuild hands its application - "
            + "TestingPlatformCommandLineArguments, StartArguments or RunArguments, a file one of those names, or a variable the "
            + "project gives it - which nothing reads before the tests start, and its applications run side by side, MSBuild "
            + "refuses that project as its tests are about to start where the run's results are read, so no test runs, and the "
            + "leg fails naming it and the property - what a file or a variable asks, which MSBuild does not read, leaves the "
            + "tests unwitnessed, unless MSBuild refused that project - and it is said on the leg's line where they are not. What "
            + "the args give before the build - one of those properties after -p:, or a variable after -e - is read with them, "
            + "and has each report kept first. A response file, a results directory, a configuration file or "
            + "run settings the args hand the applications, each reads from where dotnet test starts it - its project's "
            + "RunWorkingDirectory, as the build said it - and the harness reads it there; where the projects of the leg's build "
            + "said different ones, it is not read, and the tests prove nothing. So too where the run's own records say they "
            + "started elsewhere than the build said, as a property only the tests are given can move them. "
            + "The targets file says a value given at run time - an option's, a results directory, a report's name, whatever the "
            + "args, a variable or a response file give - by a keyed digest alone, as it may hold a secret; a file such a value "
            + "or a project names that is in the tree is said by its path from the tree's root, and one below the NuGet package "
            + "root as it is, as the repository's or a package's own content, and the harness reads each there; one in neither "
            + "is not read, and the tests prove nothing where it counts, saying so. "
            + "Where MSBuild's digest of the harness's calibration text is not the harness's own, which the leg says, the run settings file a project gives "
            + "VSTest, a response, configuration or run settings file a project hands the applications, and a report's file name "
            + "a property after -p: gives are not known, and the tests prove nothing where they count. "
            + $"All that MSBuild says is heard where the args name {{{LegPathNames.BuildArgs}}} "
            + "and the leg built its project; elsewhere none of it is judged, before the tests or after them - what a project "
            + "hands its applications, the configuration file beside each application, where dotnet test starts each application, "
            + "and in a run whole a report the args name one file for, of which nothing then says how many applications write it, "
            + "as a listing does in shards - and only the args are read, from where dotnet test starts: their response files, a "
            + "property after -p:, the variables the applications start with and the configuration file "
            + $"{TestingPlatformConfiguration.Option} names.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A test invocation's {ConfiguredShardStrategy.Key} says how its tests are split into shards, for a runner whose tests "
            + $"nothing else says how to split: its list, run, env and report, in that runner's own terms ('{ToolPackage.Command} help "
            + "shards'). Nobody needs to write it. It is the one key of this file that a workflow's run writes, and only once every "
            + "leg that would use it was shown to run in its shards what its whole command runs. One that could not list its tests, "
            + "give a shard its own or say where a shard's report goes is refused when config.json is read.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg's tests run on the build that leg made where its settings point its runner there. ctest is pointed at it "
            + $"by its directory, which init seeds as --test-dir {{{LegPathNames.BuildDirectory}}}: with none of that, a "
            + "workingDirectory there or a test preset that names it, ctest starts at the tree's root, where it finds no "
            + $"test. Where a generator holds several configurations - Ninja Multi-Config, Visual Studio, Xcode - the leg builds its own, its cmakeBuildType, and ctest is told it, -C, where its args name none. "
            + $"They may name it as \"-C\", \"{{{LegPathNames.BuildType}}}\": known in a test invocation's args alone, it is the cmakeBuildType, dotnetConfiguration or dartMode of the leg's configuration. A leg whose ctest args, or all of whose buildOutputs, name "
            + "another's is refused when config.json is read; where only CMake can say it - its toolchain names no generator, or one output of several is another's - it is unwitnessed once it is built. Each says what to write. "
            + "dotnet test, given nothing, builds again - in its default configuration, beside the leg's build - and "
            + $"tests that. Two names in its args say otherwise: {{{LegPathNames.BuildProject}}}, the file the leg builds, and "
            + $"{{{LegPathNames.BuildArgs}}}, which becomes every argument that chooses the leg's build - its directory, its "
            + "configuration and its MSBuild properties - and starts dotnet test in the environment the leg is built in, "
            + "below the invocation's own. Only a dotnet test's args know either name, and only as the file writes them; "
            + $"anywhere else one is whatever it was before. {{{LegPathNames.BuildArgs}}} is an argument of its own, and with "
            + $"it the args must hold {DotnetTest.NoBuild} and {{{LegPathNames.BuildProject}}} too, or the file is refused. A "
            + "leg is refused before its build where it builds nothing, or its tests need neither name.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"With {{{LegPathNames.BuildArgs}}}, MSBuild itself says which test projects the leg's build made and which ones "
            + "dotnet test runs, and the leg passes only where they are the same: the two can read a property, a variable or a "
            + "response file differently, and dotnet test then runs what another build left, or passes a test project over, "
            + "and passes. Such a leg is unwitnessed, naming the files. While dotnet test runs, anything that would compile or "
            + "clean a project the leg's build made fails it before it does. A leg is unwitnessed too where dotnet test starts "
            + "something other than what was built, as RunCommand can say; where a target of a project's own runs its tests "
            + "in place of the SDK's test task or Microsoft.Testing.Platform's, as one named VSTest or InvokeTestingPlatform "
            + "can, which it names; where what its args do not give can leave tests "
            + "out or pass tests that failed, which it names, never saying what it holds: VSTestTestCaseFilter, "
            + "VSTestCLIRunSettings by each setting of it that leaves tests out, as an element of a run settings file does, "
            + "or whole where they cannot be told apart, VSTestListTests where it lists them in place of a run, and "
            + "VSTestConsolePath, VSTestTaskAssemblyFile and VSTestTargets, which have another program, task or targets run "
            + "them - the targets as the SDK imported them, which a value set after that changes nothing of - or on "
            + "Microsoft.Testing.Platform TestingPlatformExecutablePath, which has another program started, and each option "
            + "of StartArguments, RunArguments, TestingPlatformCommandLineArguments or, where the platform's own task starts "
            + "the application, VSTestCLIRunSettings that can leave tests out, as any but "
            + "those of results, output, reports, coverage, diagnostics, dumps and timeouts can, or all of them where they "
            + "cannot be told apart word by word, with what a response file, a run settings file or a configuration file "
            + "they name holds; each element that leaves tests out of the run settings file that VSTestSetting, which --settings sets, "
            + "or RunSettingsFilePath names, and the file itself where it cannot be read through no link as it was when the "
            + "tests began; and on Microsoft.Testing.Platform a variable such as TESTINGPLATFORM_EXITCODE_IGNORE, and each "
            + "option or setting that leaves tests out of the testconfig.json beside the test application, which it does not "
            + "read where what it is started with names another - each of which a "
            + "project, a file it imports or that stands beside the tests, a variable or a response file can set, and is to "
            + "leave to the leg's args; and where its build makes something outside the "
            + "leg's directory, which a build from clean leaves and another leg's makes again - as the program or library of "
            + "a CMake target, or what a CMake build it runs makes, is where CMAKE_RUNTIME_OUTPUT_DIRECTORY names the tree, "
            + "and as where ExternalProject builds, installs or records a project, where its PREFIX is outside, or its sources "
            + "are and it is given BUILD_IN_SOURCE: each leaves that leg unwitnessed too, through any link, though what a "
            + "project's own command makes somewhere else again, as make -C does, is not told - or one thing is made of two "
            + "projects, as of two whose files have one name, which its build warns of: the last one built is there for both, "
            + "or what was made of the first is taken for the second's, and where two builds made the one thing, the next "
            + "starts from clean. So every test project of the file the leg builds is run: fewer tests by a filter, those of "
            + "one framework by --framework, or those of a solution filter or a project where the leg builds that. A "
            + "test project that is only used by another is tested by neither. MSBuild says it by a targets file in the build "
            + $"directory, which the variable {MSBuildWitness.Imports} names for the build and its tests: a file that "
            + "variable named before is imported too, and a project that sets that property itself is not heard, which is said. "
            + $"The test targets the SDK imports are noted just before by a file that {MSBuildWitness.CommonImports} names, "
            + "which imports what that variable named before too; where a project sets that property itself, they are told by "
            + "what VSTestTargets holds last. "
            + "Build logic of a project's own that does what the SDK's does is not told from the SDK's, as nothing says which "
            + "file a target or a task comes from: a target of its own that calls ShowCallOfVSTestTaskWithParameter or "
            + "_TestRunStart, which the targets of the SDK and of the platform call just before their task starts the tests, "
            + "and then runs something else; a UsingTask of its own for VSTestTask, which runs in place of the SDK's where it "
            + "comes ahead of it or says Override; or a test adapter of its own, as VSTestTestAdapterPath can name, which runs "
            + "and reports what it likes.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "init seeds dotnet test so, after test: "
            + $"{string.Join(" ", DotnetTest.OnTheLegsBuild("App.slnx", testingPlatform: false, PlatformNames.Linux))}, and on "
            + $"Microsoft.Testing.Platform {DotnetTest.SolutionOption} or {DotnetTest.ProjectOption} ahead of them, which the "
            + $".NET SDK 10 takes a solution by there, and a project on either, and {MSBuildWitness.NoLaunchProfile} after: "
            + "there dotnet test otherwise gives the tests what a project's first launch profile says, where one made to debug "
            + "a test has only that one run, and a leg whose project has a file of them is unwitnessed without it. "
            + $"A dotnet test whose args name neither {{{LegPathNames.BuildArgs}}} nor, as what it tests, a file of the leg's "
            + $"build - {{{LegPathNames.Product}}}, or a .dll or .exe, straight after test, or what --test-modules is given, "
            + $"below {{{LegPathNames.BuildDirectory}}} - is run as it is written, as a config.json an earlier init "
            + "wrote has it, and each run of it on a leg that builds a .NET project warns that nothing holds its tests to the "
            + "leg's build, and says what to write. The leg's build is kept in a directory of its own, "
            + "bin/<project>/<configuration> below the build directory, so a test that finds a file by the number of folders "
            + "above where it runs finds another place there: it looks for the file from the repository's root, or has it "
            + "copied beside it as it is built. dart test runs the tree's own sources.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "test --no-build, as a workflow's test step with skipBuild, tests what the last build of the leg's project left "
            + "there. The tests run and what they fail is said, and a leg they pass is unwitnessed, saying why, where that "
            + "build did not pass, or none is recorded and files are there, as an earlier version leaves them: what it did "
            + "not make can be what an earlier one left. So it is where a build of another project there has since removed "
            + "something to make it again, which these can need; where a build would now be given otherwise, as above, or "
            + "asked for another file or other targets; and where a file that says which tests there are was added, changed "
            + "or removed since the project was built, or had been when another was last built there, for a test added since is in no "
            + "build, and ctest and dotnet test both pass it over. Those files are, git tracking them or not, for CMake "
            + $"{ReportText.Listed([.. BuildAdapters.For("cmake").DefinitionKinds!.Entries, "any other that its last configure, or the last there, read"], "and")}; for .NET "
            + $"{ReportText.Listed([.. BuildAdapters.For("dotnet").DefinitionKinds!.Entries, "any other that one of those imports or has a task's code in"], "and")}. A change to anything else is not looked for: its tests are asked for as "
            + "they were built. dart test runs the tree's own sources, and is none of this.");
        builder.AppendLine();
        builder.AppendLine("A leg on a host reached through WSL or ssh runs in that host's copy of its tree:");
        builder.AppendLine("the files the sync writes there from this tree, in a git repository of the host's own -");
        builder.AppendLine("one the sync made, or one it took over. Each sync makes its HEAD name the commit this");
        builder.AppendLine("tree is at, so what a step asks git about HEAD - which commit, what a file held there -");
        builder.AppendLine("is answered there as it is here. What changed since is answered for the files the copy");
        builder.AppendLine("holds: one this tree tracks and the sync withholds reads as deleted, one it carries");
        builder.AppendLine("untracked as added, and one git stores converted here - line endings, a clean filter -");
        builder.AppendLine("as changed, since the copy's index holds each file's bytes. A submodule is a repository");
        builder.AppendLine("of its own there, as it is here: its HEAD at the commit it is at here, as much of its");
        builder.AppendLine("history as the tree's own is given, its index holding its files but those it ignores. One");
        builder.AppendLine("the tree no longer has goes with its repository where a sync made that; one no sync made");
        builder.AppendLine("there is refused, naming it, with nothing deleted. A linked worktree of the tree's own");
        builder.AppendLine("repository kept in it is left behind, and named, and so is the checkout of a repository");
        builder.AppendLine("that stands elsewhere: a linked worktree of another one, or a clone made with");
        builder.AppendLine("--separate-git-dir - but one of these put there while isolated work writes the tree");
        builder.AppendLine("crosses as plain files, said so. Any other in the tree that no index");
        builder.AppendLine("records crosses with every commit behind its HEAD and every tag, whatever history says,");
        builder.AppendLine("and git there finds it untracked, as here; a shallow one crosses as shallow, and one");
        builder.AppendLine("cloned with a filter that lacks some of its history with HEAD's commit alone, said so.");
        builder.AppendLine("With full, tags cross too, and one made in a copy goes. The commit crosses as a");
        builder.AppendLine("pack of git's own, less what the copy holds, and nothing crosses while its HEAD names");
        builder.AppendLine("the commit and it holds what is asked. By default the commit alone crosses: a question");
        builder.AppendLine("about a commit behind it that the copy lacks fails there, in git's own words.");
        builder.AppendLine("\"sync\": { \"history\": \"full\" } gives the copy every commit behind it too, once, and");
        builder.AppendLine("each later one as it is made; a partial clone then has git fetch what it left out. A");
        builder.AppendLine("copy the sync took over has its HEAD moved where it names another commit - detached,");
        builder.AppendLine("and said the once it leaves a branch - and no branch, tag or commit of it changes: it");
        builder.AppendLine("gains the objects sent, and where it lacks the commit before the one it is given, git");
        builder.AppendLine("reads it as a shallow repository from then on, said too, which 'git fetch --unshallow'");
        builder.AppendLine("there undoes. The copy's branches, remotes and stash are still its own, and a");
        builder.AppendLine("submodule's as well. Each");
        builder.AppendLine("sync makes its index hold the files it carried, so a build there fingerprints its");
        builder.AppendLine("inputs and keeps its directory as a build here does.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A sync gives each file whether it can be run, as git has it here - by the file's execute bit, or, where git "
            + "goes by its index (Windows, or core.filemode false), as the index records it, a submodule's by its own, "
            + "a file in none being one that cannot - so a script a step starts by its path starts in the copy too. On Windows, 'git add --chmod=+x "
            + "<path>' records one. A file whose execute bit alone differs is a change, which the next sync writes; a file "
            + "system that keeps no execute bit is never found changed for it.");
        builder.AppendLine();
        builder.AppendLine("A test that checks this");
        builder.AppendLine("checkout's state has nothing to say about that copy, so an invocation's");
        builder.AppendLine("remoteExcludes are given to every leg that works in a copy - a host's, or its own in");
        builder.AppendLine("the tree's .legs - beside --exclude's, and to none that works in its tree itself:");
        builder.AppendLine();
        builder.AppendLine("  \"all\": {");
        builder.AppendLine("    \"runner\": \"ctest\", \"successPattern\": \"...\",");
        builder.AppendLine("    \"excludeArg\": \"-LE\", \"excludeJoin\": \"|\", \"remoteExcludes\": [\"git-state\"]");
        builder.AppendLine("  }");
        builder.AppendLine();
        builder.AppendLine("They are held to every rule --exclude's are, when the file is read, where the");
        builder.AppendLine("invocation alone decides it: ctest needs the excludeJoin, since --exclude's and its");
        builder.AppendLine("args' own reach it beside them. A test preset's filters are read as the leg starts.");
        builder.AppendLine();
        builder.AppendLine("ownIsolation, in the same words, names the tests that start an isolation of the");
        builder.AppendLine("operating system's own. A leg that itself runs inside one, as every leg of an agent's");
        builder.AppendLine("work does under agentPolicy.isolation, leaves them out, for the system makes none inside");
        builder.AppendLine("another. Its line and its entry (notRunIsolated) name them as not run, never as passed;");
        builder.AppendLine("a run outside every isolation, as CI's is, runs them. Whoever runs them by hand runs the");
        builder.AppendLine("agents' code with rights of their own, so read it first. The list is held to the same");
        builder.AppendLine("rules, and what an orchestrator's own work adds to it takes no test out: its legs are");
        builder.AppendLine("refused until the main checkout's config.json names the test too.");
        builder.AppendLine();
        builder.AppendLine("ctest is refused an option it would read otherwise: an exclusion beside another given");
        builder.AppendLine("apart with no join; a filter beside a -R its args give; a filter or an exclusion beside");
        builder.AppendLine("a test preset that sets the same filter itself; and any of the three beside");
        builder.AppendLine("--rerun-failed, beside --union in the args - but an exclusion by -E, which ctest still");
        builder.AppendLine("reads there unless the args or a preset choose tests by name too - or beside a test");
        builder.AppendLine("preset that takes a union or cannot be read. So is a selection ctest could only find");
        builder.AppendLine("empty, before anything is built for it: a value one option chooses tests by that");
        builder.AppendLine("another leaves out by the same part of a test - its name, or a label - where either is");
        builder.AppendLine("given - of several filter units, where it is so of every one. With excludeArg '-LE',");
        builder.AppendLine("'--label x' is refused beside an exclusion 'x', given by");
        builder.AppendLine("--exclude or the remoteExcludes, and beside the args' '-LE x' where it is their");
        builder.AppendLine("only -LE and no test preset they name adds one. Values are judged as written: spelled");
        builder.AppendLine("the same, or plain text where the chosen one holds the other, since ctest finds a");
        builder.AppendLine("pattern anywhere in a name or a label. ctest says it found no test only once the leg");
        builder.AppendLine("has been built; where it still finds none, the detail of a leg that did not pass says");
        builder.AppendLine("so, unless --no-tests=ignore keeps ctest quiet. A label beside labels the args or a");
        builder.AppendLine("preset choose runs: ctest reads it as one more a test must carry. An option given");
        builder.AppendLine("where its arg is not declared, or given empty or as spaces alone, is refused, and a");
        builder.AppendLine("host running one of the legs is given all three. A -I in the args, or a preset's");
        builder.AppendLine("index, picks by position among the tests the others leave, so a filter, an exclusion");
        builder.AppendLine("or a label moves a fixed window onto other tests.");
        builder.AppendLine();
        builder.AppendLine("When the file is read, ctest is also refused an invocation that would pass an option");
        builder.AppendLine("on as its opposite: a filterArg or a labelArg that leaves tests out, a labelArg that");
        builder.AppendLine("chooses them by name, an excludeArg that chooses them, and an excludeJoin other than");
        builder.AppendLine("'|', which ctest would read as part of one pattern that leaves out nothing. And ctest,");
        builder.AppendLine("dotnet test and dart test - dotnet or dart run with test as its command - are");
        builder.AppendLine("refused an empty filterJoin, which would give them several units apart, and a");
        builder.AppendLine("filterJoin other than '|', which each would read as part of one pattern or filter");
        builder.AppendLine("expression; dart test's --plain-name, which reads plain text, takes several units");
        builder.AppendLine("neither way, and is refused for --name. Each is refused a filter beside the same");
        builder.AppendLine("option its args give, as a run starts. An option of GoogleTest's that is declared");
        builder.AppendLine("without its '=' is refused, for given its value apart GoogleTest prints its help, runs");
        builder.AppendLine("no test and exits 0; so are its filter declared as an excludeArg or a labelArg, any");
        builder.AppendLine("join of its units but ':', and an option the harness knows of ctest, dotnet test or");
        builder.AppendLine("dart test that is declared with a '='. The other runners the harness knows a filter of");
        builder.AppendLine("are held to the same where their command shows them; one started by a script of its");
        builder.AppendLine("project, as a run starts, where a join but its own is refused too, and so is a filter");
        builder.AppendLine("beside the same option the script gives it.");
        builder.AppendLine();
        builder.AppendLine("The file is checked when it is read: unknown keys, a key written twice - in any");
        builder.AppendLine("case, a map's named in both spellings - and references to undeclared names are");
        builder.AppendLine("rejected, with every problem listed at once. A value of the wrong form is said by what");
        builder.AppendLine("stands there and what is wanted. A problem met as the file is read says");
        builder.AppendLine("where it stands, ending (at <path>, line N) where its own words do not - a map's");
        builder.AppendLine("null value among them, named by its key at its own place.");
        builder.AppendLine("Comments and trailing commas are accepted, since the file is meant to be edited.");
        builder.AppendLine("A section whose command is not implemented yet is still checked, but has no effect");
        builder.AppendLine("until that command arrives.");

        return builder.ToString();
    }
}
