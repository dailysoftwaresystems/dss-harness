using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Testing;
using DssHarness.Core.Text;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Checks a loaded configuration for problems that would otherwise surface far from
/// their cause.
/// </summary>
/// <remarks>
/// A leg naming a host that is not declared is not a syntax error, so nothing rejects it
/// at load; it fails much later, in the middle of a run, as a lookup miss with no indication
/// of which config line was wrong. Every problem is collected and reported together, because
/// fixing one error only to be shown the next is a poor way to correct a file.
/// </remarks>
public static partial class HarnessConfigValidator
{
    /// <summary>Schema versions this build understands.</summary>
    private static readonly int[] SupportedVersions = [1];

    /// <summary>An anchor id's prefix: letters and digits, starting with a letter.</summary>
    private static readonly Regex IdPrefixPattern = LinearRegex.Compile(@"^[A-Za-z][A-Za-z0-9]*\z");

    /// <summary>A placeholder of a history form, <c>{name}</c>, the name captured.</summary>
    private static readonly Regex PlaceholderPattern = LinearRegex.Compile(@"\{([^}]*)\}");

    /// <summary>A commit template's variable: letters, digits, hyphens and underscores, starting with a letter.</summary>
    private static readonly Regex VariableNamePattern = LinearRegex.Compile(@"^[A-Za-z][A-Za-z0-9_-]*\z");

    /// <summary>A host's name: letters, digits, dots, hyphens and underscores, starting with a letter, a digit or an underscore.</summary>
    private static readonly Regex HostNamePattern = LinearRegex.Compile(@"^[A-Za-z0-9_][A-Za-z0-9._-]*\z");

    /// <summary>A CMake language name, such as <c>C</c>, <c>CXX</c> or <c>Fortran</c>.</summary>
    private static readonly Regex CMakeLanguagePattern = LinearRegex.Compile(@"^[A-Za-z][A-Za-z0-9_]*\z");

    /// <summary>Adapters a project may declare.</summary>
    private static readonly string[] ProjectTypes = ["cmake", "dotnet", "dart"];

    /// <summary>Platform keys a per-platform map or list may use.</summary>
    /// <remarks>
    /// Built from the operating systems a host can be measured as, plus the one key that means all
    /// of them, so a platform added to <see cref="PlatformNames"/> is accepted here without anyone
    /// remembering to add it twice.
    /// </remarks>
    private static readonly string[] PlatformKeys = [PlatformScope.Every, .. PlatformNames.OperatingSystems];

    /// <summary>The phases of a leg, which an emulator may run.</summary>
    private static readonly string[] LegPhases = ["build", "test"];

    /// <summary>Returns every problem found, in the order they would be read.</summary>
    public static IReadOnlyList<string> Validate(HarnessConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var problems = new List<string>();

        ValidateDefaults(config, problems);
        ValidateWorktrees(config.Worktrees, problems);
        RequireRelativePaths(config.Submodules?.MayChange ?? [], "submodules.mayChange", problems);
        ValidateAnchors(config.Anchors, problems);
        ValidateMutations(config, problems);
        ValidateProjects(config, problems);
        ValidateToolchains(config, problems);
        ValidateHosts(config.Hosts, problems);
        ValidateEmulators(config, problems);
        ValidateDeveloperEnvironments(config, problems);
        ValidateLegs(config, problems);
        ValidateBuiltConfigurations(config, problems);
        ValidateTools(config, problems);
        ValidateToolSearchDirectories(config, problems);
        ValidateRunners(config, problems);
        ValidateSetUp(config, problems);
        ValidateCommit(config.Commit, problems);
        ValidateSync(config.Sync, problems);
        ValidateContention(config.Contention, problems);
        ValidateSecretItems(config, problems);
        ValidateTiming(config, problems);
        ValidateLineEndings(config.LineEndings, problems);
        ValidateCi(config.Ci, problems);
        ValidateWorkflows(config, problems);
        ValidateWorkflowSources(config.WorkflowSources, problems);

        return problems;
    }

    /// <summary>Throws when <paramref name="config"/> has any problem.</summary>
    /// <exception cref="ConfigException">The configuration is not usable.</exception>
    public static void ThrowIfInvalid(HarnessConfig config, string path)
    {
        var problems = Validate(config);

        if (problems.Count == 0)
        {
            return;
        }

        throw new ConfigException($"'{path}' has {Listed(problems)}");
    }

    /// <summary>
    /// The problems of a file that could not be read, after the words that say so: one on the same line, and several each on
    /// a line of its own, as every problem of a file that does read is said - never run together, for each is a sentence
    /// that need not end as one.
    /// </summary>
    /// <param name="problems">The problems, in the order they were found; one at least.</param>
    internal static string Said(IReadOnlyList<string> problems)
        => problems is [var alone] ? $": {alone}" : $", for it has {Listed(problems)}";

    /// <summary>How many problems there are, and each on a line of its own.</summary>
    private static string Listed(IReadOnlyList<string> problems)
        => $"{ReportText.Counted(problems.Count, "problem")}:{Environment.NewLine}{string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem))}";

    private static void ValidateDefaults(HarnessConfig config, List<string> problems)
    {
        if (!SupportedVersions.Contains(config.Version))
        {
            problems.Add(
                $"version {config.Version} is not supported by this build "
                + $"(supported: {string.Join(", ", SupportedVersions)})");
        }

        var defaults = config.Defaults;

        RequireAtLeastOne(defaults.BuildCores, "defaults.buildCores", problems);
        RequireAtLeastOne(defaults.TestCores, "defaults.testCores", problems);

        RequireAtLeastOne(defaults.MaxParallelLegs, "defaults.maxParallelLegs", problems);
        RequireAtLeastOne(defaults.MaxParallelLegsTotal, "defaults.maxParallelLegsTotal", problems);

        // A ceiling below the per-machine cap makes the per-machine number a claim nothing can
        // honour: no machine could ever reach it, and a reader comparing the two would be told one
        // thing by the file and shown another by the run.
        if (defaults.MaxParallelLegs is { } perMachine
            && defaults.MaxParallelLegsTotal is { } total
            && total < perMachine)
        {
            problems.Add(
                $"defaults.maxParallelLegsTotal ({total}) is below defaults.maxParallelLegs "
                + $"({perMachine}), so no machine could ever run the per-machine number");
        }

        if (defaults.StallSeconds < 0)
        {
            problems.Add($"defaults.stallSeconds cannot be negative, found {defaults.StallSeconds}");
        }

        var factor = defaults.DurationWarningFactor;
        if (!double.IsFinite(factor) || (factor != 0 && factor < 1))
        {
            problems.Add($"defaults.durationWarningFactor must be 0 (off) or at least 1, found {Number(factor)}");
        }

        if (defaults.ClockStepToleranceMilliseconds < 0)
        {
            problems.Add(
                $"defaults.clockStepToleranceMilliseconds cannot be negative, found {defaults.ClockStepToleranceMilliseconds}");
        }

        RequireAtLeastOne(defaults.ProcessSampleSeconds, "defaults.processSampleSeconds", problems);

        if (defaults.Project is { } project && !HasProject(config, project))
        {
            problems.Add($"defaults.project '{project}' is not declared in projects");
        }

        ValidateAdmission(defaults.Admission, "defaults.admission", problems);

        if (defaults.Report is { } report && report.Problem() is { } wrong)
        {
            problems.Add($"defaults.report: {wrong}");
        }

        foreach (var matcher in config.Results.Matchers)
        {
            matcher.Compile();

            if (matcher.Problem() is { } unreadable)
            {
                problems.Add($"results.matchers: {unreadable}");
            }
        }

        if (config.Results.Matchers.GroupBy(matcher => matcher.Name, StringComparer.Ordinal).Any(twice => twice.Count() > 1))
        {
            problems.Add($"results.matchers: {string.Join(", ", config.Results.Matchers.GroupBy(matcher => matcher.Name, StringComparer.Ordinal).Where(twice => twice.Count() > 1).Select(twice => $"'{twice.Key}'"))} named twice");
        }
    }

    /// <summary>
    /// Checks a runner's or an invocation's <c>matchers</c>: never given empty, and every name one <c>results.matchers</c>
    /// declares, for a name no matcher answers to would read nothing and say nothing of it.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="names">The names it gives, or null where it gives none.</param>
    /// <param name="setting">Where they are, as a problem names it.</param>
    /// <param name="problems">Where problems are added.</param>
    private static void ValidateMatcherNames(HarnessConfig config, List<string>? names, string setting, List<string> problems)
    {
        RefuseGivenEmpty(names, setting, "name the matchers that read its output", "the matchers no runner or invocation names", problems);

        foreach (var name in (names ?? []).Where(name => !config.Results.Matchers.Any(matcher => string.Equals(matcher.Name, name, StringComparison.Ordinal))))
        {
            problems.Add($"{setting} names matcher '{name}', which results.matchers does not declare");
        }
    }

    /// <summary>Checks one admission section: every field it declares is one a machine can admit legs by.</summary>
    /// <param name="admission">The section, or <see langword="null"/> where it is left out.</param>
    /// <param name="owner">Where it is, as a problem names it.</param>
    /// <param name="problems">Where problems are added.</param>
    internal static void ValidateAdmission(AdmissionSettings? admission, string owner, List<string> problems)
    {
        if (admission is null)
        {
            return;
        }

        RequireAtLeastOne(admission.HeavyLegs, $"{owner} heavyLegs", problems);

        // A limit of 0 would admit nothing, and one above 100 everything: neither is a limit.
        RequireAboveZeroAtMost(admission.MaxMemoryPercent, 100, $"{owner} maxMemoryPercent", problems);

        // Bounded above as well: every wait is one the clock and the timers can hold, so a value this accepts is one a
        // leg can wait by, never an overflow in the middle of a run.
        if (admission.SettleSeconds is { } settle
            && (settle.Count != 2 || settle[0] < 0 || settle[0] > settle[1] || settle[1] > AdmissionSettings.MostSeconds))
        {
            problems.Add(
                $"{owner} settleSeconds is [least, most], two whole numbers of seconds from 0 to {AdmissionSettings.MostSeconds} "
                + $"with the least first, found [{string.Join(", ", settle)}]");
        }

        if (admission.PollSeconds is { } poll && poll is < 1 or > AdmissionSettings.MostSeconds)
        {
            problems.Add($"{owner} pollSeconds must be from 1 to {AdmissionSettings.MostSeconds}, found {poll}");
        }

        RequireAboveZeroAtMost(admission.MaxWaitMinutes, AdmissionSettings.MostWaitMinutes, $"{owner} maxWaitMinutes", problems);

        // 0 is allowed, and stops no build: a floor is a rule a machine may do without, where a limit of none is not. No
        // ceiling of the tool's own: a floor is weighed in bytes, so it is any number of GiB whose bytes a count holds, and
        // one above what the disk holds is said where the build is stopped for it.
        if (admission.MinFreeGiB is { } floor && !(double.IsFinite(floor) && floor >= 0 && floor < AdmissionSettings.CountedGiB))
        {
            problems.Add(
                $"{owner} minFreeGiB must be from 0 and under {Number(AdmissionSettings.CountedGiB)}, the GiB a count of bytes holds, "
                + $"found {Number(floor)}");
        }

        // The dispatch queue's own capacities and aging bound: at least one of anything, and an aging bound of any number of
        // minutes a span of time holds - one longer than any wait is a machine's asking that no share age.
        RequireAtLeastOne(admission.Processes, $"{owner} processes", problems);
        RequireAtLeastOne(admission.Agents, $"{owner} agents", problems);

        if (admission.AgeAfterMinutes is { } ageAfter && !(double.IsFinite(ageAfter) && ageAfter >= 0 && ageAfter <= AdmissionSettings.MostAgeAfterMinutes))
        {
            problems.Add($"{owner} ageAfterMinutes must be from 0 and no more minutes than a span of time holds ({Number(AdmissionSettings.MostAgeAfterMinutes)}), found {Number(ageAfter)}");
        }
    }

    /// <summary>A number as a problem says it, the same on every machine.</summary>
    private static string Number(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Refuses a number given that is not above 0 and at most <paramref name="most"/>; one left out is not checked.</summary>
    private static void RequireAboveZeroAtMost(double? value, double most, string setting, List<string> problems)
    {
        if (value is { } given && !(double.IsFinite(given) && given > 0 && given <= most))
        {
            problems.Add($"{setting} must be above 0 and at most {Number(most)}, found {Number(given)}");
        }
    }

    private static void ValidateWorktrees(WorktreeSettings worktrees, List<string> problems)
    {
        RequireAtLeastOne(worktrees.MaxNameLength, "worktrees.maxNameLength", problems);

        // A root outside the checkout would put worktrees where neither the ignore rules nor the
        // path budget reach them, and one that is the checkout itself would make every worktree a
        // sibling of the tree it came from.
        RequireRelativePaths([worktrees.Root], "worktrees.root", problems);

        // Compared as written wherever it is read - by sync's withheld list, by init's ignore rule - so a
        // spelling the file system reads past would leave its worktrees neither withheld nor ignored.
        if (Repository.PathPatterns.Misspelling(worktrees.Root) is { } misspelled)
        {
            problems.Add($"worktrees.root names '{worktrees.Root}', which {misspelled}");
        }

        if (worktrees.Root.Trim() is "" or "." or "./")
        {
            problems.Add("worktrees.root cannot be the repository root itself");
        }

        // The directories the harness keeps apart from the worktrees - the never-transfer floor: git's own, and every
        // root slot the layout names - the one orchestrators keep what they hold in, beside which their agents' worktrees
        // are made, the one side-tasks keep their records in, and the two a tree keeps its own copies in. A root that is one, or inside one, would mix them. Compared ignoring case: on Windows and macOS the two spellings are one
        // directory.
        var root = Repository.PathPatterns.Normalize(worktrees.Root);

        foreach (var kept in SyncConfig.NeverTransferFloor)
        {
            if (string.Equals(root, kept, StringComparison.OrdinalIgnoreCase) || root.StartsWith(kept + "/", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"worktrees.root names '{worktrees.Root}', which is or is inside '{kept}'");
            }
        }

        RequireRelativePaths(worktrees.EvidenceRoots, "worktrees.evidenceRoots", problems);

        // A negative reserve makes the path budget arithmetic always pass, silently
        // disabling the only guard against the Windows path limit.
        if (worktrees.PathBudgetReserve < 0)
        {
            problems.Add(
                "worktrees.pathBudgetReserve cannot be negative: a negative reserve "
                + "disables the path budget instead of relaxing it");
        }

        if (worktrees.PathBudgetMargin < 0)
        {
            problems.Add("worktrees.pathBudgetMargin cannot be negative");
        }

        RequireAtLeastOne(worktrees.PathLimit, "worktrees.pathLimit", problems);
    }

    private static void ValidateAnchors(AnchorSettings anchors, List<string> problems)
    {
        var pendingValid = ValidateRegistryPath(anchors.PendingAnchorsPath, "anchors.pendingAnchorsPath", problems);
        var doneValid = ValidateRegistryPath(anchors.DoneAnchorsPath, "anchors.doneAnchorsPath", problems);

        // Compared as the locator resolves them, and ignoring case on every platform. Two spellings
        // of one file are one registry on Windows and two on Linux, and a file that is both
        // registries would have a closing anchor moved onto itself.
        if (pendingValid
            && doneValid
            && string.Equals(
                PathPatterns.Normalize(anchors.PendingAnchorsPath),
                PathPatterns.Normalize(anchors.DoneAnchorsPath),
                StringComparison.OrdinalIgnoreCase))
        {
            problems.Add(
                "anchors.pendingAnchorsPath and anchors.doneAnchorsPath name the same file; closing "
                + "an anchor moves it from one to the other, so they must differ");
        }

        if (!IdPrefixPattern.IsMatch(anchors.IdPrefix))
        {
            problems.Add($"anchors.idPrefix '{anchors.IdPrefix}' must be letters and digits, starting with a letter");
        }

        RequireAtLeastOne(anchors.MinimumIdSegments, "anchors.minimumIdSegments", problems);

        if (!AnchorSettings.ClosureValues.Contains(anchors.Closure, StringComparer.Ordinal))
        {
            problems.Add($"anchors.closure '{anchors.Closure}' is not one of the settings it takes: {string.Join(", ", AnchorSettings.ClosureValues.Select(value => $"'{value}'"))}");
        }

        RequireRelativePaths(anchors.CitationRoots, "anchors.citationRoots", problems);

        foreach (var root in anchors.CitationRoots)
        {
            if (Repository.PathPatterns.Misspelling(root) is { } misspelled)
            {
                problems.Add($"anchors.citationRoots names '{root}', which {misspelled}");
            }
        }

        // A pass word is trimmed and matched, ignoring case, where no letter or digit runs into it from before and a run
        // id follows it: one empty or only whitespace would be no word at all, and the run ids a row names would each read
        // as a pass stated - so it is refused, while one of punctuation or symbols, a check mark say, is a word a row may
        // state a pass with. And each is matched alone, so two differing only in case would report one citation twice.
        if (anchors.PassWords.Count == 0)
        {
            problems.Add("anchors.passWords names none; leave it out to check for the word 'passed', or name the words a row states a pass with");
        }

        foreach (var word in anchors.PassWords)
        {
            if (string.IsNullOrWhiteSpace(word))
            {
                problems.Add("anchors.passWords names a word that is empty or whitespace; a pass word is a word, as a row states it");
            }
        }

        if (anchors.PassWords.GroupBy(word => word.Trim(), StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
        {
            problems.Add("anchors.passWords names a word twice, ignoring case; each is matched alone");
        }

        foreach (var form in anchors.HistoryForms)
        {
            if (string.IsNullOrWhiteSpace(form))
            {
                problems.Add("anchors.historyForms names a form that is empty or whitespace; a form is a pattern with {commit} and {run} placeholders");
            }

            foreach (var placeholder in PlaceholderPattern.Matches(form).Select(match => match.Groups[1].Value).Where(name => name != "commit" && name != "run"))
            {
                problems.Add($"anchors.historyForms names '{{{placeholder}}}', which is no placeholder: '{{commit}}' for a commit and '{{run}}' for a run id are the two a form takes");
            }
        }
    }

    /// <summary>
    /// Checks what <c>check-mutations</c> reads before it touches a host: the registry and its texts must lie in the
    /// tree where sync carries them, since every host reads them from its own copy; the report must be named somewhere
    /// the run can be told of; and the bound on a mutated run must be one a run can stay within.
    /// </summary>
    private static void ValidateMutations(HarnessConfig config, List<string> problems)
    {
        var mutations = config.Mutations;
        var carried = new Sync.SyncExclusions(config.Sync, config.Worktrees.Root);

        foreach (var (path, setting) in new[] { (mutations.Registry, "mutations.registry"), (mutations.TextDirectory, "mutations.textDirectory") })
        {
            if (path is null)
            {
                continue;
            }

            RequireRelativePaths([path], setting, problems);

            if (Repository.PathPatterns.Misspelling(path) is { } misspelled)
            {
                problems.Add($"{setting} names '{path}', which {misspelled}");
            }

            // A host sweeps its own copy, and a worker is a copy a sync makes: a registry or a text directory no sync
            // carries is one neither has - every arm read violated for a text nobody carried, or no registry found.
            var named = Repository.PathPatterns.Normalize(path);

            if (Sync.HarnessDirectorySync.Withholds(named))
            {
                problems.Add(
                    $"{setting} names '{path}', inside the harness's own directory, which sync never carries to another "
                    + "host but for its runner actions: put it in the tree, or under an action's directory");
            }
            else if (carried.IsWithheldFromTransfer(named))
            {
                problems.Add(
                    $"{setting} names '{path}', which a sync withholds from every copy of the tree - sync.neverTransfer, "
                    + "sync.exclude or worktrees.root covers it - so no worker, and no host sweeping a leg, would hold it: "
                    + "keep it where a sync carries it");
            }
        }

        RequireAtLeastOne(mutations.Workers, "mutations.workers", problems);

        if (mutations.ReportArgs is { } reportArgs)
        {
            foreach (var argument in reportArgs)
            {
                try
                {
                    _ = MutationReport.Arguments([argument], "report.xml");
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                {
                    problems.Add(ex.Message);
                }
            }

            if (reportArgs.Count > 0 && !reportArgs.Any(argument => LegPathNames.NamesIn(argument).Contains(MutationReport.Placeholder, StringComparer.Ordinal)))
            {
                problems.Add(
                    $"{MutationReport.Setting} never names {{{MutationReport.Placeholder}}}, so a test binary would write its "
                    + "report where no arm reads it");
            }
        }

        if (!(double.IsFinite(mutations.RunTimeFactor) && mutations.RunTimeFactor > 1))
        {
            problems.Add(
                $"mutations.runTimeFactor must be above 1, found {Number(mutations.RunTimeFactor)}: a bound at or below the "
                + "unmutated run's own duration stops a mutated run that is merely as slow");
        }

        // Each entry must name files of the tree, as every other list of paths does, and a runner given none says nothing.
        // A runner no A row of the registry names is refused when the registry is read, not here: the registry is the
        // repository's own, and whether a runner is named is its question, asked where both are in hand.
        foreach (var (runner, patterns) in mutations.RunReads ?? [])
        {
            var setting = $"mutations.runReads.{runner}";

            if (patterns is not { Count: > 0 })
            {
                problems.Add($"{setting} names no file: name what its runs read at run time, or leave the runner out");
                continue;
            }

            foreach (var entry in patterns.Where(entry => PathPatterns.Normalize(entry) is "." or ""))
            {
                problems.Add($"{setting} names '{entry}', the whole tree: name the files and directories its runs read");
            }

            RequireRelativePaths(patterns, setting, problems);
            CheckPathPatterns(patterns, setting, problems);
        }
    }

    /// <summary>
    /// Checks the directories holding connection data. They are named here and described nowhere:
    /// a name reaches a directory path and an ssh command line, so anything that could leave the
    /// harness directory or be read as an option is refused before it is used.
    /// </summary>
    private static void ValidateSecretItems(HarnessConfig config, List<string> problems)
    {
        var sshItems = CheckItemNames(config.SshItems, "sshItems", problems);
        var wslDistros = CheckItemNames(config.WslDistros, "wslDistros", problems);

        // An ssh host reached by a name with no directory behind it has nowhere to find its address,
        // and would fail at connect time with a message about ssh rather than about this file. Each host is looked up
        // among the names declared by its key, never by going through them.
        foreach (var host in Work.Each(config.Hosts.Ssh.Keys).Where(host => !sshItems.Contains(host)))
        {
            problems.Add(
                $"host ssh '{host}' has no entry in sshItems, so nothing declares where its "
                + "address, user and key are kept");
        }

        foreach (var distro in Work.Each(config.Hosts.Wsl.Keys).Where(distro => !wslDistros.Contains(distro)))
        {
            problems.Add($"host wsl '{distro}' has no entry in wslDistros");
        }
    }

    /// <summary>
    /// Checks the names a list of connection data declares - each once, compared ignoring case, and each a name a host
    /// may carry - and answers them as a set compared the same way, for each host to be looked up in by its key.
    /// </summary>
    private static HashSet<string> CheckItemNames(List<string> names, string setting, List<string> problems)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in Work.Each(names))
        {
            if (!seen.Add(name))
            {
                problems.Add($"{setting} declares '{name}' more than once; names are compared ignoring case");
            }

            CheckHostName(name, setting, problems);
        }

        return seen;
    }

    private static void ValidateTiming(HarnessConfig config, List<string> problems)
    {
        foreach (var (pattern, index) in config.BuildTimingRegex.Select((pattern, index) => (pattern, index)))
        {
            CheckPattern(pattern, $"buildTimingRegex[{index}]", problems);
        }

        foreach (var (pattern, index) in config.TestTimingRegex.Select((pattern, index) => (pattern, index)))
        {
            CheckPattern(pattern, $"testTimingRegex[{index}]", problems);
        }

        foreach (var (pattern, index) in config.RunTimingRegex.Select((pattern, index) => (pattern, index)))
        {
            CheckPattern(pattern, $"runTimingRegex[{index}]", problems);
        }
    }

    private static void ValidateLineEndings(LineEndingSettings lineEndings, List<string> problems)
    {
        RequireRelativePaths(lineEndings.Exclude, "lineEndings.exclude", problems);

        // Read by the same matcher as sync.exclude, so checked by the same rule. Left unchecked, a
        // '*' anywhere but the leading '**/' is compared as text, matches nothing, and the line sits
        // in the file reading as protection.
        CheckPathPatterns(lineEndings.Exclude, "lineEndings.exclude", problems);
    }

    private static void ValidateCi(CiSettings ci, List<string> problems)
    {
        RefuseGivenEmpty(ci.Workflows, "ci.workflows", "name the workflow files", "every workflow directly in .github/workflows", problems);
        RequireRelativePaths(ci.Workflows ?? [], "ci.workflows", problems);

        if (ci.LegBudgetMinutes < 0)
        {
            problems.Add($"ci.legBudgetMinutes cannot be negative, found {ci.LegBudgetMinutes}");
        }

        CheckGroupPattern(ci.LegJobPattern, "ci.legJobPattern", ["leg"], "to capture the leg's name", problems);

        foreach (var (step, setting) in new[] { (ci.BuildStep, "ci.buildStep"), (ci.TestStep, "ci.testStep") })
        {
            if (step is not null && string.IsNullOrWhiteSpace(step))
            {
                problems.Add($"{setting} is given empty, or as spaces alone, and names no step");
            }
        }

        if (ci.WorkflowBudgetPattern is { } budget)
        {
            // Checked with a name in place of the placeholder, as it is matched: one that named no leg
            // would find the same budget, the first in the file, for every leg.
            if (!budget.Contains(CiSettings.LegPlaceholder, StringComparison.Ordinal))
            {
                problems.Add($"ci.workflowBudgetPattern has no {CiSettings.LegPlaceholder}, so it would find the same budget for every leg");
            }
            else
            {
                CheckGroupPattern(
                    budget.Replace(CiSettings.LegPlaceholder, "leg", StringComparison.Ordinal),
                    "ci.workflowBudgetPattern",
                    ["budget"],
                    "to capture the leg's budget in minutes",
                    problems);
            }
        }
    }

    /// <summary>
    /// Checks the workflow names the configuration declares. That a name's file is there, and that
    /// what it defines holds, is <c>validate-workflow</c>'s to check: reading the file is not part of
    /// reading the configuration.
    /// </summary>
    private static void ValidateWorkflows(HarnessConfig config, List<string> problems)
    {
        // Left out, the key declares no workflow - the same as [] would, so one spelling of none is kept.
        RefuseGivenEmpty(config.Workflows, "workflows", "name a workflow", "no workflow", problems);

        // Each name declared first under its spelling with case ignored, looked up by that key, never by going through the
        // names before it.
        var declared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in config.Workflows ?? [])
        {
            if (WorkflowName.Problem(name) is { } problem)
            {
                problems.Add($"workflows: {problem}");
                continue;
            }

            // Ignoring case, because two names that differ only by case are two workflow directories
            // on a file system that does not distinguish them: one of the two files could never be
            // read, and which one depended on the machine. One step of the check: each name is looked up once, by its key.
            Work.Step();

            if (!declared.TryGetValue(name, out var other))
            {
                declared.Add(name, name);
            }
            else if (string.Equals(other, name, StringComparison.Ordinal))
            {
                problems.Add($"workflows names '{name}' twice; declare each workflow once");
            }
            else
            {
                problems.Add($"workflows names '{name}' and '{other}', which differ only by case; a "
                    + "workflow directory is the file system's to tell apart, and not every file system does");
            }
        }
    }

    /// <summary>
    /// Checks the workflow sources the configuration declares: that each allowed source is named as one is, under a
    /// host <c>hosts</c> names where it is under one, that each host is named as a host and gives the environment
    /// variable its credential is read from - a host with none would be reached with no credential, which the fetch
    /// refuses - and that <c>pin</c> and <c>offline</c> spell what they may.
    /// </summary>
    private static void ValidateWorkflowSources(WorkflowSourcesConfig? sources, List<string> problems)
    {
        if (sources is null)
        {
            return;
        }

        RefuseGivenEmpty(sources.Allow, "workflowSources.allow", "name an owner or a repository", "no source allowed, and a remote use is refused", problems);

        foreach (var entry in sources.Allow)
        {
            if (WorkflowSourceRules.AllowProblem(entry) is { } problem)
            {
                problems.Add($"workflowSources.{problem}");
            }
            else if (WorkflowSourceRules.AllowedHost(entry) is { } allowedHost && !sources.Hosts.ContainsKey(allowedHost))
            {
                problems.Add($"workflowSources.allow names '{entry}', under the host '{allowedHost}', which workflowSources.hosts does not name: a host beyond github.com is reached only with the credential its entry there names");
            }
        }

        foreach (var (host, named) in sources.Hosts)
        {
            if (host.Length == 0 || !host.Contains('.', StringComparison.Ordinal) || host.Contains('/', StringComparison.Ordinal))
            {
                problems.Add($"workflowSources.hosts names '{host}', which is no host: a host is named as its own name is, dotted, with no path in it");
            }

            if (host.Equals(WorkflowSourceRules.GitHub, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"workflowSources.hosts names '{WorkflowSourceRules.GitHub}', which needs no entry: git reaches it with the helpers its own configuration names, the machine's own login");
            }

            if (named?.Credential is { } credential)
            {
                if (!string.Equals(credential.From, "env", StringComparison.Ordinal))
                {
                    problems.Add($"workflowSources.hosts.{host}.credential.from is '{credential.From}'; a host's credential is read from an environment variable, env");
                }

                if (string.IsNullOrWhiteSpace(credential.Name))
                {
                    problems.Add($"workflowSources.hosts.{host}.credential names no environment variable; a host's credential is an environment variable, named here");
                }
            }
            else if (!host.Equals(WorkflowSourceRules.GitHub, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"workflowSources.hosts.{host} names no credential; a host beyond github.com is reached with the one credential named here, \"credential\": {{\"from\": \"env\", \"name\": \"<VARIABLE>\"}}, and never with the machine's own tokens");
            }
        }

        if (sources.Pin is { } pin && !WorkflowSourceRules.Pins.Contains(pin, StringComparer.Ordinal))
        {
            problems.Add($"workflowSources.pin is '{pin}'; it is one of {string.Join(", ", WorkflowSourceRules.Pins)}");
        }

        if (sources.Offline is { } offline && !WorkflowSourceRules.Offlines.Contains(offline, StringComparer.Ordinal))
        {
            problems.Add($"workflowSources.offline is '{offline}'; it is one of {string.Join(", ", WorkflowSourceRules.Offlines)}");
        }
    }

    /// <summary>Checks one registry path, and reports whether it is usable.</summary>
    private static bool ValidateRegistryPath(string path, string setting, List<string> problems)
    {
        var before = problems.Count;
        RequireRelativePaths([path], setting, problems);

        if (problems.Count == before && !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"{setting} '{path}' must be a markdown (.md) file");
        }

        // Compared, handed to git and read as written once the configuration's reading has it (PathPatterns.Normalize):
        // a spelling the file system reads past is refused with the one to write, as every configured path is.
        if (problems.Count == before && Repository.PathPatterns.Misspelling(path) is { } misspelled)
        {
            problems.Add($"{setting} names '{path}', which {misspelled}");
        }

        return problems.Count == before;
    }

    private static void ValidateProjects(HarnessConfig config, List<string> problems)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in config.Projects)
        {
            if (string.IsNullOrWhiteSpace(project.Name))
            {
                problems.Add("a project has no name");
                continue;
            }

            if (!seen.Add(project.Name))
            {
                problems.Add($"project '{project.Name}' is declared more than once");
            }

            if (!ProjectTypes.Contains(project.Type, StringComparer.OrdinalIgnoreCase))
            {
                problems.Add(
                    $"project '{project.Name}' has type '{project.Type}'; "
                    + $"known types are {string.Join(", ", ProjectTypes)}");
            }

            RefuseGivenEmpty(project.Targets, $"project '{project.Name}' targets", "name the targets to build", "the project's own default target", problems);
            RefuseGivenEmpty(
                project.RebuildableFormats,
                $"project '{project.Name}' rebuildableFormats",
                "name the kinds of file its build reads",
                $"the set its type '{project.Type}' uses",
                problems);

            foreach (var format in project.RebuildableFormats ?? [])
            {
                // A blank entry in a list that is otherwise a statement. Left alone it matches
                // every file's extension against "." and nothing's name, which is neither what it
                // says nor a safe reading of it.
                if (string.IsNullOrWhiteSpace(format))
                {
                    problems.Add(
                        $"project '{project.Name}' rebuildableFormats has a blank entry; each is an "
                        + "extension or a whole file name, such as '.cpp' or 'CMakeLists.txt'");
                }
                else if (format.Contains('/', StringComparison.Ordinal)
                    || format.Contains('\\', StringComparison.Ordinal)
                    || format.Contains('*', StringComparison.Ordinal))
                {
                    // Said rather than ignored, because a path or a glob here looks like it works
                    // and matches nothing: the entries are kinds of file, not places.
                    problems.Add(
                        $"project '{project.Name}' rebuildableFormats names '{format}', which is a "
                        + "path or a pattern; entries are extensions or whole file names, such as "
                        + "'.cpp' or 'CMakeLists.txt', and apply wherever such a file is tracked");
                }
            }

            foreach (var (platform, toolchain) in project.DefaultToolchain)
            {
                RequirePlatformKey(platform, $"project '{project.Name}' defaultToolchain has key '{platform}'", problems);

                if (!config.Toolchains.ContainsKey(toolchain))
                {
                    problems.Add(
                        $"project '{project.Name}' defaultToolchain['{platform}'] names "
                        + $"toolchain '{toolchain}', which is not declared");
                    continue;
                }

                var owner = $"project '{project.Name}' defaultToolchain['{platform}']";

                // A key naming one platform says which platform it is for. The 'all' key does not,
                // so it is checked against the operating systems the legs building this project
                // actually declare: a general default that cannot serve one of them is the same
                // contradiction, reached by a different route.
                if (string.Equals(platform, PlatformScope.Every, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var os in OperatingSystemsBuilding(config, project))
                    {
                        RequireToolchainOn(config, toolchain, os, owner, problems);
                    }
                }
                else
                {
                    RequireToolchainOn(config, toolchain, platform, owner, problems);
                }
            }

            ValidateBuildOutputs(config, project, problems);
            ValidateSolutionName(config, project, problems);
            ValidateTest(config, project.Test, $"project '{project.Name}'", problems);
            ValidateConfigDirectoryNamed(config, project, problems);
        }
    }

    /// <summary>
    /// Checks a project's build outputs: every path relative, every platform key known, and every
    /// leg that builds the project covered by every entry.
    /// </summary>
    /// <remarks>
    /// The coverage check is what makes a keyed entry safe. An entry naming a path for Windows
    /// alone, in a repository whose legs also run Linux, would leave the Linux legs with one fewer
    /// witness than the file appears to give them — and a witness that quietly is not checked is
    /// the failure the whole <c>buildOutputs</c> mechanism exists to prevent. It is refused here,
    /// naming the leg, because every declared leg and its operating system are known when the file
    /// is read; leaving it to the run would report it once per leg, much later, and only on the
    /// legs that happened to be selected.
    /// </remarks>
    private static void ValidateBuildOutputs(HarnessConfig config, ProjectConfig project, List<string> problems)
    {
        var owner = $"project '{project.Name}' buildOutputs";

        RequireRelativePaths(
            project.BuildOutputs.SelectMany(output => output.Values.Values),
            owner,
            problems);

        foreach (var platform in project.BuildOutputs.SelectMany(output => output.Values.Keys))
        {
            RequirePlatformKey(platform, $"{owner} has an entry for '{platform}'", problems);
        }

        foreach (var output in project.BuildOutputs.Where(output => output.Plain is null))
        {
            foreach (var (leg, os) in LegsBuilding(config, project).Where(leg => !output.Covers(leg.Os)))
            {
                problems.Add(
                    $"{owner} entry '{output}' names no path for '{os}', which leg '{leg}' builds on; "
                    + $"give it a '{os}' entry or an '{PlatformScope.Every}' one");
            }
        }

        // The one placeholder an entry reads, so one spelt otherwise is never a file a build is held to by a name nobody
        // meant; and only where the project's build system names a directory for the leg's configuration, since filled
        // with nothing it would name no file either.
        foreach (var path in project.BuildOutputs.SelectMany(output => output.Values.Values).Distinct(StringComparer.Ordinal))
        {
            foreach (var placeholder in PlaceholderPattern.Matches(path).Select(match => match.Value).Where(found => found != BuildOutput.ConfigDirectoryPlaceholder).Distinct(StringComparer.Ordinal))
            {
                problems.Add($"{owner} entry '{path}' names {placeholder}, which a build output does not read; the one it reads is {BuildOutput.ConfigDirectoryPlaceholder}");
            }
        }

        if (!project.BuildOutputs.Any(output => output.NamesConfigDirectory))
        {
            return;
        }

        foreach (var (leg, os) in LegsBuilding(config, project))
        {
            // A generator can differ by system, so a leg is held to what the outputs of its own say.
            if (project.BuildOutputs.Any(output => output.For(os)?.Contains(BuildOutput.ConfigDirectoryPlaceholder, StringComparison.Ordinal) == true))
            {
                RequireConfigDirectory(config, project, leg, os, owner, problems);
            }
        }
    }

    /// <summary>
    /// Checks that each leg building <paramref name="project"/> whose tests' settings name
    /// <see cref="LegPathNames.ConfigDirectory"/> has a build system that names one, in the invocation its own system takes:
    /// found here, it has not cost the build the tests come after. A shard form has names of its own, none of a leg's.
    /// </summary>
    private static void ValidateConfigDirectoryNamed(HarnessConfig config, ProjectConfig project, List<string> problems)
    {
        foreach (var (leg, os) in LegsBuilding(config, project))
        {
            if (TestInvocationResolver.SettingsFor(config, config.Legs[leg], project) is not { } settings)
            {
                continue;
            }

            var invocation = TestInvocationResolver.InvocationFor(settings, os);
            string?[] written =
            [
                .. invocation.Args, .. invocation.CoresArgs, invocation.WorkingDirectory, .. invocation.KeepOnFailure ?? [], .. invocation.Results ?? [],
            ];

            if (written.SelectMany(LegPathNames.NamesIn).Contains(LegPathNames.ConfigDirectory, StringComparer.Ordinal))
            {
                RequireConfigDirectory(config, project, leg, os, $"the test invocation of leg '{leg}'", problems);
            }
        }
    }

    /// <summary>
    /// Records a problem where the build of <paramref name="project"/> that <paramref name="leg"/> makes names no directory
    /// for its configuration, which <paramref name="owner"/> names (<see cref="BuildOutput.ConfigDirectoryPlaceholder"/>).
    /// </summary>
    private static void RequireConfigDirectory(HarnessConfig config, ProjectConfig project, string leg, string os, string owner, List<string> problems)
    {
        if (config.Legs.TryGetValue(leg, out var declared)
            && Build.BuildAdapters.Find(project.Type) is { } adapter
            && Build.VariantKey.For(config, declared, os).ConfigDirectory(config, project) is null)
        {
            problems.Add(
                $"{owner} names {BuildOutput.ConfigDirectoryPlaceholder}, which a '{adapter.Type}' build that leg '{leg}' "
                + (adapter is Build.CMakeAdapter
                    ? "makes names no directory for, as its toolchain names no generator that holds several configurations; name the path its build leaves as written, or the generator"
                    : "makes names no directory for; name the path its build leaves as written"));
        }
    }

    /// <summary>The configurations CMake gives a project that lists none of its own.</summary>
    private static readonly string[] CMakesOwnConfigurations = ["Debug", "Release", "RelWithDebInfo", "MinSizeRel"];

    /// <summary>
    /// Refuses a leg that says two things: that it builds one configuration, with a generator that holds several, and that ctest runs the tests of another, which its build does not make. A -C that names no configuration there is, chosen to pick
    /// among the tests alone, is left. So is one whose every output is in another configuration's directory. A toolchain that names no generator, and an output beside others, which can be a dependency's that is always built one way, are judged by what CMake says of the
    /// directory it configured (<see cref="Build.CMakeToolchainReader.TestsOfAnother"/>, <see cref="Build.CMakeToolchainReader.OfAnother"/>).
    /// </summary>
    private static void ValidateBuiltConfigurations(HarnessConfig config, List<string> problems)
    {
        foreach (var (name, leg) in config.Legs)
        {
            if (string.IsNullOrWhiteSpace(leg.Os) || Build.VariantKey.ProjectFor(config, leg) is not { } project || Build.BuildAdapters.Find(project.Type) is not Build.CMakeAdapter adapter
                || adapter.BuildTypeOf(config, leg.Config) is not { Length: > 0 } built
                || adapter.GeneratorOf(config, Build.VariantKey.For(config, leg, leg.Os).Toolchain) is not { } generator || !Build.CMakeAdapter.HoldsSeveral(generator))
            {
                continue;
            }

            bool IsAnother(string name) => !string.Equals(name, built, StringComparison.OrdinalIgnoreCase)
                && config.BuildConfigs.Values.Select(declared => declared.CmakeBuildType).Concat(CMakesOwnConfigurations).Contains(name, StringComparer.OrdinalIgnoreCase);

            var outputs = project.DeclaredOutputs(leg.Os).Select(output => output.Split('/')).ToList();

            if (outputs.Count > 0 && outputs.All(parts => parts[..^1].Any(IsAnother) && !parts.Contains(built, StringComparer.OrdinalIgnoreCase) && !parts.Contains(BuildOutput.ConfigDirectoryPlaceholder, StringComparer.Ordinal)))
            {
                var write = string.Join(", ", outputs.Select(parts => $"'{string.Join('/', parts.Select((part, at) => at < parts.Length - 1 && IsAnother(part) ? BuildOutput.ConfigDirectoryPlaceholder : part))}'"));
                problems.Add($"project '{project.Name}' buildOutputs names none in the directory of '{built}', which leg '{name}' builds with generator '{generator}': each is in another configuration's, whose files an earlier build left; write {write}");
            }

            if (TestInvocationResolver.SettingsFor(config, leg, project) is { } settings && TestInvocationResolver.InvocationFor(settings, leg.Os) is { } tests && Ctest.Is(tests.Runner)
                && Ctest.ConfigurationIn(tests.Args) is { } tested && IsAnother(tested))
            {
                problems.Add(
                    $"leg '{name}' runs ctest with -C {tested} and builds '{built}' with generator '{generator}', so its tests would be another build's; write '-C', '{{{LegPathNames.BuildType}}}', which is the configuration each leg builds");
            }
        }
    }

    /// <summary>
    /// Checks that <paramref name="toolchain"/> is declared to exist on <paramref name="platform"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Refused when the file is read rather than skipped when a leg is placed, because nothing here
    /// depends on measuring anything: a leg's <c>os</c> is required, and a leg is only ever placed
    /// on a host whose operating system equals it — emulation varies the processor, never the
    /// system. So the contradiction is entirely between two lines of this file, and a check at
    /// placement could never fire for anything this one has not already caught.
    /// </para>
    /// <para>
    /// Refusing also keeps the answer to "what ran" unchanged. Skipping the leg instead would add a
    /// new reason for a run to report legs that reached no verdict, and such a run is not a
    /// success; a repository whose platform lists were wrong would find previously-green runs
    /// turning non-zero without anything about its code having changed.
    /// </para>
    /// </remarks>
    /// <param name="config">The configuration, for its toolchains.</param>
    /// <param name="toolchain">The toolchain named. Already known to be declared.</param>
    /// <param name="platform">The operating system it would have to exist on.</param>
    /// <param name="owner">What names it, as the problem reports it.</param>
    /// <param name="problems">Collects the problem.</param>
    private static void RequireToolchainOn(
        HarnessConfig config,
        string toolchain,
        string platform,
        string owner,
        List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(platform)
            || !config.Toolchains.TryGetValue(toolchain, out var declared)
            || PlatformScope.Applies(declared.Platforms, platform))
        {
            return;
        }

        problems.Add(
            $"{owner} names toolchain '{toolchain}', which declares platforms "
            + $"{ReportText.Listed(declared.Platforms, "and")}, and so does not exist on '{platform}'");
    }

    /// <summary>
    /// Refuses a .NET project whose file is a solution's only in another letter case, for each leg that builds it on a
    /// system where MSBuild compares a path's letters exactly (<see cref="SolutionFile.Misread"/>): there it reads
    /// the file as a project's and never builds it, and a test of it as the leg's build (<c>{buildProject}</c>) the same.
    /// Refused here, naming the leg, for every leg and its operating system are known when the file is read, as a build
    /// output's coverage is (<see cref="ValidateBuildOutputs"/>).
    /// </summary>
    /// <param name="config">The configuration, for its legs.</param>
    /// <param name="project">The project.</param>
    /// <param name="problems">Where a problem is added.</param>
    private static void ValidateSolutionName(HarnessConfig config, ProjectConfig project, List<string> problems)
    {
        if (Build.BuildAdapters.Find(project.Type) is not Build.DotnetAdapter)
        {
            return;
        }

        // A leg's system that is none of those known is refused by its own check, and says nothing of how MSBuild compares.
        foreach (var (leg, os) in LegsBuilding(config, project).Where(leg => PlatformNames.OperatingSystems.Contains(leg.Os, PlatformNames.Comparer)))
        {
            if (SolutionFile.Misread(project.Path, os, $"leg '{leg}' builds it") is { } misread)
            {
                problems.Add($"project '{project.Name}' path {misread}");
            }
        }
    }

    /// <summary>
    /// The legs that build <paramref name="project"/>, each with the operating system it declares.
    /// </summary>
    /// <remarks>
    /// A leg naming another project, or none where several are declared, says nothing about what
    /// this one must produce or build with.
    /// </remarks>
    /// <param name="config">The configuration, for its legs.</param>
    /// <param name="project">The project.</param>
    private static IReadOnlyList<(string Leg, string Os)> LegsBuilding(HarnessConfig config, ProjectConfig project)
        => [.. config.Legs
            .Where(leg => BuildsProject(config, leg.Value, project))
            .Select(leg => (Leg: leg.Key, leg.Value.Os))
            .Where(leg => !string.IsNullOrWhiteSpace(leg.Os))];

    /// <summary>The operating systems the legs building <paramref name="project"/> declare, once each.</summary>
    /// <param name="config">The configuration, for its legs.</param>
    /// <param name="project">The project.</param>
    private static IEnumerable<string> OperatingSystemsBuilding(HarnessConfig config, ProjectConfig project)
        => LegsBuilding(config, project).Select(leg => leg.Os).Distinct(PlatformNames.Comparer);

    /// <summary>
    /// Whether <paramref name="leg"/> builds <paramref name="project"/>, by its own name for it or
    /// by the repository's default.
    /// </summary>
    private static bool BuildsProject(HarnessConfig config, LegConfig leg, ProjectConfig project)
    {
        var named = leg.Project ?? config.Defaults.Project;

        return named is null
            ? config.Projects.Count == 1
            : string.Equals(named, project.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateToolchains(HarnessConfig config, List<string> problems)
    {
        var builtByCMake = ToolchainsCMakeBuildsWith(config);

        foreach (var (name, toolchain) in config.Toolchains)
        {
            RefuseGivenEmpty(toolchain.Platforms, $"toolchain '{name}' platforms", "name the platforms it exists on", "every platform", problems);

            foreach (var platform in toolchain.Platforms)
            {
                RequirePlatformKey(platform, $"toolchain '{name}' lists platform '{platform}'", problems);
            }

            foreach (var (language, id) in toolchain.CompilerId)
            {
                if (!CMakeLanguagePattern.IsMatch(language))
                {
                    problems.Add(
                        $"toolchain '{name}' compilerId names language '{language}', which is not a CMake "
                        + "language name such as C or CXX");
                }
                else if (string.IsNullOrWhiteSpace(id))
                {
                    problems.Add(
                        $"toolchain '{name}' compilerId gives '{language}' no compiler id; CMake's are such "
                        + "as GNU, Clang, AppleClang and MSVC");
                }
            }

            if (toolchain.DeveloperEnvironment is { } environmentName)
            {
                var windowsAlone = toolchain.Platforms is [var only] && PlatformNames.Same(only, PlatformNames.Windows);

                if (!config.DeveloperEnvironments.TryGetValue(environmentName, out var environment))
                {
                    problems.Add(
                        $"toolchain '{name}' names developer environment '{environmentName}', which is not declared "
                        + "under developerEnvironments");
                }
                else if (DeveloperEnvironmentKinds.Is(environment.Kind, DeveloperEnvironmentKinds.VisualStudio)
                    && toolchain.Platforms.Count > 0
                    && !windowsAlone)
                {
                    // Placed on a host of another system the leg would be turned away there, every
                    // time, for want of an environment that system never has. Platforms given empty
                    // are refused on their own account, above.
                    problems.Add(
                        $"toolchain '{name}' names developer environment '{environmentName}', which Visual Studio sets "
                        + $"up on windows alone, and declares platforms {ReportText.Listed(toolchain.Platforms, "and")}; declare "
                        + "\"platforms\": [\"windows\"] for it");
                }
            }

            // A toolchain CMake builds with names its compiler. One naming none leaves CMake to take
            // whatever compiler it finds first - how a leg named msvc built with MinGW's gcc on every
            // run until CC was declared - and gives the build directory guard nothing to hold a later
            // build to. A toolchain file names it for CMake, and a compilerId holds the build to one
            // whatever name reaches it. One only .NET or Dart builds with names none: those resolve
            // their own compilers, and its cacheVars are that build's properties.
            if (builtByCMake.Contains(name)
                && !Build.CompilerValue.Named(toolchain.CacheVars, toolchain.Env)
                && !toolchain.CacheVars.ContainsKey(Build.CMakeAdapter.ToolchainFile)
                && toolchain.CompilerId.Count == 0)
            {
                problems.Add(
                    $"toolchain '{name}', which CMake builds with, names no compiler: declare CC or CXX under "
                    + $"its env, CMAKE_C_COMPILER, CMAKE_CXX_COMPILER or {Build.CMakeAdapter.ToolchainFile} under its "
                    + "cacheVars, or the compilerId CMake must configure it with. Without one CMake takes "
                    + "whatever compiler it finds first, and the leg reports on a compiler nobody chose");
            }
        }
    }

    /// <summary>
    /// The toolchains a CMake project builds with: each a CMake leg names or its project's
    /// defaultToolchain gives it, and each a CMake project's defaultToolchain names for any platform.
    /// </summary>
    private static HashSet<string> ToolchainsCMakeBuildsWith(HarnessConfig config)
    {
        static bool IsCMake(ProjectConfig? project) => project is not null && Build.BuildAdapters.Find(project.Type) is Build.CMakeAdapter;

        var toolchains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in config.Projects.Where(IsCMake))
        {
            toolchains.UnionWith(project.DefaultToolchain.Values);
        }

        foreach (var leg in config.Legs.Values)
        {
            var project = Build.VariantKey.ProjectFor(config, leg);

            if (IsCMake(project) && (leg.Toolchain ?? PlatformScope.Select(project!.DefaultToolchain, leg.Os)) is { } toolchain)
            {
                toolchains.Add(toolchain);
            }
        }

        return toolchains;
    }

    private static void ValidateDeveloperEnvironments(HarnessConfig config, List<string> problems)
    {
        foreach (var (name, environment) in config.DeveloperEnvironments)
        {
            if (!DeveloperEnvironmentKinds.Known(environment.Kind))
            {
                problems.Add(
                    $"developer environment '{name}' has kind '{environment.Kind}'; this build sets up "
                    + $"{string.Join(", ", DeveloperEnvironmentKinds.All)}");
            }

            if (string.IsNullOrWhiteSpace(environment.RequiresComponent))
            {
                problems.Add($"developer environment '{name}' requiresComponent is blank; leave it out for the C++ build tools");
            }

            // Its form alone: which toolset a build needs is the repository's to say, and whether a host
            // holds it is the survey's to find.
            if (environment.ToolsVersion is { } toolsVersion && !VisualStudioToolsets.IsToolsVersion(toolsVersion))
            {
                problems.Add(
                    string.IsNullOrWhiteSpace(toolsVersion)
                        ? $"developer environment '{name}' toolsVersion is blank; leave it out for the toolset vcvarsall.bat sets up by default"
                        : $"developer environment '{name}' toolsVersion '{toolsVersion}' names no MSVC toolset; name one as "
                            + @"VC\Tools\MSVC does, by its first two numbers or all three - such as 14.44 or 14.44.35207 - "
                            + "or leave it out for the toolset vcvarsall.bat sets up by default");
            }
        }
    }

    private static void ValidateHosts(HostsConfig hosts, List<string> problems)
    {
        ValidateHostSettings(hosts.Local, "hosts.local", problems);
        ValidateAdmission(hosts.Local.Admission, "hosts.local admission", problems);

        foreach (var (name, host) in hosts.Wsl)
        {
            var owner = $"hosts.wsl '{name}'";

            CheckHostName(name, owner, problems);
            ValidateHostSettings(host, owner, problems);
            CheckRepositoryPath(host.RepositoryPath, owner, allowWindowsPaths: false, problems);

            // Its legs are this machine's heavy legs: they take this machine's slots, against this machine's memory,
            // which the distribution's own figures do not show. Read, a section here would be a second rule for them.
            if (host.Admission is not null)
            {
                problems.Add(
                    $"{owner} admission: a WSL distribution runs on this machine, and its heavy legs take this machine's "
                    + "slots against this machine's memory; declare admission under hosts.local or defaults");
            }
        }

        foreach (var (name, host) in hosts.Ssh)
        {
            var owner = $"hosts.ssh '{name}'";

            CheckHostName(name, owner, problems);
            ValidateHostSettings(host, owner, problems);
            ValidateAdmission(host.Admission, $"{owner} admission", problems);
            CheckRepositoryPath(host.RepositoryPath, owner, allowWindowsPaths: true, problems);
            RequireAtLeastOne(host.ConnectTimeoutSeconds, $"{owner} connectTimeoutSeconds", problems);
            RequireAtLeastOne(host.KeepAliveSeconds, $"{owner} keepAliveSeconds", problems);

            if (host.WakeWaitSeconds < 0)
            {
                problems.Add($"{owner} wakeWaitSeconds cannot be negative, found {host.WakeWaitSeconds}");
            }

            if (host.HoldAwakeSeconds < 0)
            {
                problems.Add($"{owner} holdAwakeSeconds cannot be negative, found {host.HoldAwakeSeconds}");
            }
            else if (host.HoldAwakeSeconds > 0 && host.KeepAwake is not { Count: > 0 })
            {
                problems.Add($"{owner} holdAwakeSeconds holds the host awake with its keepAwake, and it declares none");
            }
        }
    }

    private static void ValidateHostSettings(HostSettings host, string owner, List<string> problems)
    {
        RequireAtLeastOne(host.BuildCores, $"{owner} buildCores", problems);
        RequireAtLeastOne(host.TestCores, $"{owner} testCores", problems);

        if (host.KeepAwake is { } keepAwake)
        {
            if (IsBlankCommand(keepAwake))
            {
                problems.Add($"{owner} keepAwake has an empty command");
            }
            else
            {
                CheckProgram(keepAwake[0], $"{owner} keepAwake", problems);

                // Here rather than when a leg runs: a name nothing fills in would reach the command
                // as its own text, and the host would sleep with nothing to say why.
                foreach (var part in keepAwake)
                {
                    try
                    {
                        _ = LegPathNames.Fill(part, KeepAwake.Names(0), $"{owner} keepAwake");
                    }
                    catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                    {
                        problems.Add(ex.Message);
                    }
                }
            }
        }
    }

    private static void ValidateEmulators(HarnessConfig config, List<string> problems)
    {
        foreach (var (name, emulator) in config.Emulators)
        {
            var owner = $"emulator '{name}'";

            CheckOs(emulator.HostOs, $"{owner} hostOs", problems);
            CheckProcessor(emulator.HostProcessor, $"{owner} hostProcessor", problems);
            CheckProcessor(emulator.Processor, $"{owner} processor", problems);

            if (PlatformNames.Same(emulator.HostProcessor, emulator.Processor))
            {
                problems.Add(
                    $"{owner} runs {emulator.Processor} programs on {emulator.HostProcessor} hosts, which needs no emulator");
            }

            // An empty launcher would run the witness, and every program after it, as though the
            // host ran them natively: exactly what an emulator entry exists to rule out.
            if (emulator.Launcher is { } launcher)
            {
                if (IsBlankCommand(launcher))
                {
                    problems.Add($"{owner} launcher is empty; leave it out when the operating system runs the programs itself");
                }
                else
                {
                    CheckProgram(launcher[0], $"{owner} launcher", problems);
                }
            }

            if (emulator.Requires.Any(string.IsNullOrWhiteSpace))
            {
                problems.Add($"{owner} requires contains a blank entry");
            }

            foreach (var requirement in emulator.Requires.Where(requirement => !string.IsNullOrWhiteSpace(requirement)))
            {
                CheckProgram(requirement, $"{owner} requires", problems);
            }

            RefuseGivenEmpty(emulator.Phases, $"{owner} phases", "list test, build or both", "the test phase alone", problems);

            foreach (var phase in emulator.Phases.Where(phase => !LegPhases.Contains(phase, StringComparer.OrdinalIgnoreCase)))
            {
                problems.Add($"{owner} phases names '{phase}'; expected one of {string.Join(", ", LegPhases)}");
            }

            if (IsBlankCommand(emulator.Witness.Command))
            {
                problems.Add($"{owner} witness has an empty command");
            }
            else if (emulator.Launcher is not null)
            {
                // Behind a launcher the witness is only an argument. The launcher finds it, not the PATH
                // lookup, and qemu's user mode, for one, opens a bare name in the directory it starts in.
                CheckAbsolute(emulator.Witness.Command[0], $"{owner} witness", problems);
            }
            else
            {
                CheckProgram(emulator.Witness.Command[0], $"{owner} witness", problems);
            }

            CheckPattern(emulator.Witness.Pattern, $"{owner} witness.pattern", problems);

            if (emulator.Tool is { } tool && !config.Tools.Any(declared => SameName(declared.Name, tool)))
            {
                problems.Add($"{owner} names tool '{tool}', which is not declared");
            }
        }
    }

    /// <summary>
    /// Rejects a program, or a required file, named by a relative path. A bare name is looked up on the
    /// PATH of the host it runs on, and an absolute path is used as given. A relative path would resolve
    /// against whichever directory each host starts programs in, which differs from host to host, and
    /// would let a file shipped in the repository stand in for the tool it is named after.
    /// </summary>
    private static void CheckProgram(string program, string setting, List<string> problems)
    {
        if (ProcessRunner.IsPath(program) && !IsAbsolute(program))
        {
            problems.Add($"{setting} '{program}' must be a program name, looked up on the PATH, or an absolute path");
        }
    }

    /// <summary>Rejects a program that must be named by an absolute path, for the reason its caller gives.</summary>
    private static void CheckAbsolute(string program, string setting, List<string> problems)
    {
        if (!IsAbsolute(program))
        {
            problems.Add($"{setting} '{program}' must be an absolute path: behind a launcher it is found by the launcher, which may not search the PATH");
        }
    }

    private static bool IsAbsolute(string program) => PlatformPaths.IsAbsoluteOnAnyPlatform(program);

    /// <summary>Whether a command names no program: it is empty, or its first word is blank.</summary>
    private static bool IsBlankCommand(IReadOnlyList<string> command) => command.Count == 0 || string.IsNullOrWhiteSpace(command[0]);

    /// <summary>
    /// Rejects a name the command line could never select: a leg's or a leg set's by <c>--legs</c>, a set-up's after
    /// <c>up</c> and <c>down</c>. A list of names is split at commas, and the command line at spaces, so a name holding
    /// either, or no name at all, is unreachable.
    /// </summary>
    /// <param name="name">The name as declared.</param>
    /// <param name="owner">What declares it, as a refusal names it.</param>
    /// <param name="problems">Where a refusal is added.</param>
    /// <param name="selectedWith">What selects it on the command line.</param>
    private static void CheckSelectableName(string name, string owner, List<string> problems, string selectedWith = "--legs")
    {
        if (Legs.LegSelection.NameProblem(name) is not null)
        {
            problems.Add($"{owner} cannot be selected with {selectedWith}; use a name with no commas or spaces");
        }
    }

    /// <summary>
    /// Whether <paramref name="platform"/> is a key a per-platform value takes - a platform's name or
    /// <see cref="PlatformScope.Every"/> - refusing it after <paramref name="subject"/> where it is not.
    /// </summary>
    /// <param name="platform">The key as written.</param>
    /// <param name="subject">What wrote it, as the start of the refusal.</param>
    /// <param name="problems">Where a refusal is added.</param>
    private static bool RequirePlatformKey(string platform, string subject, List<string> problems)
    {
        if (PlatformKeys.Contains(platform, PlatformNames.Comparer))
        {
            return true;
        }

        problems.Add($"{subject}; expected one of {string.Join(", ", PlatformKeys)}");

        return false;
    }

    /// <summary>
    /// Refuses a set-up the command line cannot name, an input its commands could not name in braces, a platform its
    /// commands name that no host can be, a command that names no program, a working directory given blank, and a name in
    /// braces no input of its fills in.
    /// </summary>
    /// <remarks>
    /// Each command is read as it will run - its words, its working directory and its variables' values each filled in by
    /// the grammar every configured string is (<see cref="LegPathNames.Fill"/>) - so one refused here is never started in
    /// part. Whether its program may run - a declared tool, or a path inside the repository - is asked of the values a run
    /// gives it, and where it runs, since only there is the repository's root known.
    /// </remarks>
    private static void ValidateSetUp(HarnessConfig config, List<string> problems)
    {
        foreach (var (name, setUp) in config.SetUp)
        {
            CheckSelectableName(name, $"setUp '{name}'", problems, "up and down");

            if (setUp.Shared is not (SetUpConfig.SharedByTree or SetUpConfig.SharedByMachine))
            {
                problems.Add(
                    $"setUp '{name}' shared must be '{SetUpConfig.SharedByTree}' (the legs working in one tree of a machine share it) or "
                    + $"'{SetUpConfig.SharedByMachine}' (every leg of the repository on the machine shares it), found '{setUp.Shared}'");
            }

            foreach (var input in setUp.Inputs.Keys.Where(input => !LegPathNames.IsName(input)))
            {
                problems.Add($"setUp '{name}' input '{input}' cannot be named in braces: a name {LegPathNames.NameRule}");
            }

            var names = setUp.Inputs.Keys.ToDictionary(input => input, _ => "x", StringComparer.OrdinalIgnoreCase);

            foreach (var direction in Enum.GetValues<SetUpDirection>())
            {
                var owner = $"setUp '{name}' {SetUpConfig.KeyOf(direction)}";

                foreach (var (platform, sequence) in setUp.Line(direction).Values)
                {
                    RequirePlatformKey(platform, $"{owner} has an entry for '{platform}'", problems);

                    foreach (var command in sequence.Commands)
                    {
                        var said = $"{owner} {command}";

                        // `required` guarantees the words are there, never that they name anything.
                        if (IsBlankCommand(command.Command))
                        {
                            problems.Add($"{said} names no program: a command's first word is its program");
                            continue;
                        }

                        if (command.WorkingDirectory is { } blank && string.IsNullOrWhiteSpace(blank))
                        {
                            problems.Add($"{said} has a blank workingDirectory; leave it out to run where a set-up's commands run by default ('help setups')");
                        }

                        IEnumerable<string> directories = command.WorkingDirectory is { } directory ? [directory] : [];

                        foreach (var written in command.Command.Concat(directories).Concat(command.Env.Values))
                        {
                            try
                            {
                                _ = LegPathNames.Fill(written, names, said);
                            }
                            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                            {
                                problems.Add(ex.Message);
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Refuses a set-up <paramref name="owner"/> names that <c>setUp</c> does not declare, one it names twice, and values
    /// its inputs cannot be given (<see cref="SetUpValues.Resolve"/>). A list given empty names none, which is what
    /// leaving it out means too: a platform's section saying so replaces <c>all</c>'s list.
    /// </summary>
    /// <param name="config">The configuration whose <c>setUp</c> declares the names.</param>
    /// <param name="uses">The set-ups named, or <see langword="null"/> where none are.</param>
    /// <param name="owner">What names them, as a refusal names it.</param>
    /// <param name="problems">Where a refusal is added.</param>
    private static void ValidateSetUpUses(HarnessConfig config, IReadOnlyList<SetUpUse>? uses, string owner, List<string> problems)
    {
        foreach (var use in uses ?? [])
        {
            if (DeclaredName.In(config.SetUp.Keys, use.Name) is not { } declared)
            {
                problems.Add($"{owner} names set-up '{use.Name}', which is not declared under setUp");
                continue;
            }

            _ = SetUpValues.Resolve(declared, config.SetUp[declared], use.With, owner, out var refused);
            problems.AddRange(refused);
        }

        foreach (var twice in (uses ?? []).GroupBy(use => use.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            problems.Add($"{owner} names set-up '{twice.Key}' twice");
        }
    }

    private static void ValidateLegs(HarnessConfig config, List<string> problems)
    {
        foreach (var (name, leg) in config.Legs)
        {
            var owner = $"leg '{name}'";

            CheckSelectableName(name, owner, problems);
            CheckOs(leg.Os, $"{owner} os", problems);
            CheckProcessor(leg.Processor, $"{owner} processor", problems);
            ValidateLegHost(config, owner, leg, problems);
            ValidateLegEmulator(config, owner, leg, problems);

            if (!config.BuildConfigs.ContainsKey(leg.Config))
            {
                problems.Add($"{owner} names config '{leg.Config}', which is not declared");
            }

            if (leg.Toolchain is { } toolchain)
            {
                if (!config.Toolchains.ContainsKey(toolchain))
                {
                    problems.Add($"{owner} names toolchain '{toolchain}', which is not declared");
                }
                else
                {
                    RequireToolchainOn(config, toolchain, leg.Os, owner, problems);
                }
            }

            if (leg.Sanitizer is { } sanitizer && !config.Sanitizers.ContainsKey(sanitizer))
            {
                problems.Add($"{owner} names sanitizer '{sanitizer}', which is not declared");
            }

            if (leg.Project is { } project && !HasProject(config, project))
            {
                problems.Add($"{owner} names project '{project}', which is not declared");
            }

            if (leg.Worktree is { } worktree
                && !WorktreeName.ValidateFormat(worktree).TryGetName(out _, out var worktreeError))
            {
                problems.Add($"{owner} worktree: {worktreeError}");
            }

            // Not a number, or no room at all, is no need anybody measured: zero is left out instead.
            if (leg.BuildSpaceGiB is { } room && !(room > 0 && double.IsFinite(room)))
            {
                problems.Add($"{owner} buildSpaceGiB must be a positive number of GiB, found {Number(room)}");
            }

            ValidateTest(config, leg.Test, owner, problems);
        }

        foreach (var (setName, legs) in config.LegSets)
        {
            CheckSelectableName(setName, $"legSet '{setName}'", problems);

            // --legs accepts both kinds of name, so one that is both would select either depending
            // on which the harness happened to look up first.
            if (config.Legs.ContainsKey(setName))
            {
                problems.Add($"legSet '{setName}' has the same name as a leg, so --legs {setName} would be ambiguous");
            }

            if (legs.Count == 0)
            {
                problems.Add($"legSet '{setName}' is empty");
            }

            foreach (var leg in legs.Where(leg => !config.Legs.ContainsKey(leg)))
            {
                problems.Add($"legSet '{setName}' names leg '{leg}', which is not declared");
            }
        }
    }

    private static void ValidateLegHost(HarnessConfig config, string owner, LegConfig leg, List<string> problems)
    {
        if (leg.Wsl is not null && leg.Ssh is not null)
        {
            problems.Add($"{owner} names both a wsl and an ssh host; a leg runs on one host");
        }

        // Whichever value the key gives: a host's leg works in that host's copy whatever it says, so the key can only be
        // read as saying something of a leg it says nothing of. The default is never refused for such a leg - it is a
        // default for the legs it can apply to.
        if (leg.LocalCopy is { } && leg.Wsl is not null)
        {
            problems.Add(
                $"{owner} sets localCopy and names wsl '{leg.Wsl}'. A leg a host runs always works in that host's copy of "
                + "its tree, so localCopy says nothing there. Remove one of the two.");
        }

        if (leg.LocalCopy is { } && leg.Ssh is not null)
        {
            problems.Add(
                $"{owner} sets localCopy and names ssh '{leg.Ssh}'. A leg a host runs always works in that host's copy of "
                + "its tree, so localCopy says nothing there. Remove one of the two.");
        }

        if (leg.Wsl is { } wsl)
        {
            if (!config.Hosts.Wsl.ContainsKey(wsl))
            {
                problems.Add($"{owner} names wsl host '{wsl}', which is not declared under hosts.wsl");
            }
            else if (!PlatformNames.Same(leg.Os, PlatformNames.Linux))
            {
                problems.Add($"{owner} runs on {leg.Os} but names wsl host '{wsl}', which runs linux");
            }
        }

        if (leg.Ssh is { } ssh && !config.Hosts.Ssh.ContainsKey(ssh))
        {
            problems.Add($"{owner} names ssh host '{ssh}', which is not declared under hosts.ssh");
        }
    }

    private static void ValidateLegEmulator(HarnessConfig config, string owner, LegConfig leg, List<string> problems)
    {
        if (leg.Emulator is not { } emulatorName)
        {
            return;
        }

        if (!config.Emulators.TryGetValue(emulatorName, out var emulator))
        {
            problems.Add($"{owner} names emulator '{emulatorName}', which is not declared");
            return;
        }

        // An emulator runs programs for one processor, without changing the operating system, so
        // a leg it can never serve is a mistake in the file rather than something to measure.
        if (!PlatformNames.Same(emulator.Processor, leg.Processor))
        {
            problems.Add($"{owner} is for {leg.Processor}, but emulator '{emulatorName}' runs {emulator.Processor} programs");
        }

        if (!PlatformNames.Same(emulator.HostOs, leg.Os))
        {
            problems.Add($"{owner} runs on {leg.Os}, but emulator '{emulatorName}' runs on {emulator.HostOs} hosts");
        }
    }

    /// <summary>
    /// Refuses a <c>toolSearchDirectories</c> entry naming a platform that does not exist, and a
    /// directory that is blank or relative.
    /// </summary>
    /// <remarks>
    /// A relative directory would be looked in relative to wherever the command happened to start,
    /// so one leg would find a tool and the next, started elsewhere, would not. <c>~/</c> is allowed
    /// and means the home directory of whoever searches, on each host its own.
    /// </remarks>
    private static void ValidateToolSearchDirectories(HarnessConfig config, List<string> problems)
    {
        foreach (var (platform, directories) in config.ToolSearchDirectories)
        {
            if (!RequirePlatformKey(platform, $"toolSearchDirectories names platform '{platform}'", problems))
            {
                continue;
            }

            var every = string.Equals(platform, PlatformScope.Every, StringComparison.OrdinalIgnoreCase);

            RefuseGivenEmpty(
                directories,
                $"toolSearchDirectories.{platform}",
                "name the directories to look in",
                "the directories this build already knows to look in",
                problems);

            foreach (var directory in directories ?? [])
            {
                if (string.IsNullOrWhiteSpace(directory))
                {
                    problems.Add($"toolSearchDirectories.{platform} has a blank entry");
                    continue;
                }

                // Under 'all', an entry only one kind of machine can name is searched where it can
                // be; under a platform, it has to name a directory on that platform.
                var names = every
                    ? ToolSearchDirectories.NamesOnAnyPlatform(directory)
                    : ToolSearchDirectories.Names(directory, platform);

                if (!names)
                {
                    problems.Add(
                        $"toolSearchDirectories.{platform} lists '{directory}', which names no directory "
                        + $"{(every ? "on any platform" : "there")} wherever a search starts; name it "
                        + "absolutely - a drive or a share on Windows, a leading '/' elsewhere - or from "
                        + "the home directory as '~/...'");
                }
            }
        }
    }

    private static void ValidateTools(HarnessConfig config, List<string> problems)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Only a leg that names its operating system can be asked which tools it needs; one that does
        // not is refused on its own account.
        var legs = config.Legs
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value.Os))
            .ToList();

        foreach (var tool in config.Tools)
        {
            if (string.IsNullOrWhiteSpace(tool.Name))
            {
                problems.Add("a tool has no name");
                continue;
            }

            if (!seen.Add(tool.Name))
            {
                problems.Add($"tool '{tool.Name}' is declared more than once");
            }

            CheckPattern(tool.Probe?.Regex, $"tool '{tool.Name}' probe.regex", problems);

            foreach (var (key, values, leftOut) in Scopes(tool))
            {
                RefuseGivenEmpty(values, $"tool '{tool.Name}' {key}", "name the ones it is needed for", leftOut, problems);
            }

            foreach (var platform in tool.Platforms ?? [])
            {
                RequirePlatformKey(platform, $"tool '{tool.Name}' lists platform '{platform}'", problems);
            }

            RequireDeclared(tool, "toolchain", tool.Toolchains ?? [], name => config.Toolchains.ContainsKey(name), "is not declared under toolchains", problems);
            RequireDeclared(tool, "leg", tool.Legs ?? [], name => config.Legs.ContainsKey(name) || config.LegSets.ContainsKey(name), "is neither a leg nor a leg set", problems);
            RequireDeclared(tool, "emulator", tool.Emulators ?? [], name => config.Emulators.ContainsKey(name), "is not declared under emulators", problems);
            RequireDeclared(
                tool,
                "processor",
                tool.Processors ?? [],
                name => PlatformNames.Processors.Contains(name, PlatformNames.Comparer),
                $"is not a processor; expected one of {string.Join(", ", PlatformNames.Processors)}",
                problems);

            // A scope covering no declared leg removes the tool from every host, which reads exactly
            // like never having declared it. Refused for the reason a buildOutput covering no leg is:
            // a rule that applies nowhere is one the file appears to state and nothing enforces, and
            // the spelling that causes it is a single mistyped word.
            if (Scope(tool) is { Length: > 0 } scope
                && legs.Count > 0
                && !legs.Any(pair => ToolScope.Covers(tool, config, pair.Key, pair.Value)))
            {
                problems.Add(
                    $"tool '{tool.Name}' is needed only by legs of {scope}, and no declared leg is one, "
                    + "so it would never be checked anywhere");
            }

            // Read by the parser every copy's version is compared with, so a minimum that would never compare
            // with anything - '3.12', which a looser parser takes - is refused here, rather than leaving every
            // copy of the tool unknown, everywhere, at run time. And a minimum needs a probe to read a version
            // by: without one no copy can be held to it, and every one would be.
            if (tool.MinVersion is { } minVersion && !SemanticVersion.TryParse(minVersion, out _))
            {
                problems.Add($"tool '{tool.Name}' minVersion '{minVersion}' is not a version written as major.minor.patch, such as '1.2.0'");
            }

            if (tool.MinVersion is not null && tool.Probe is null)
            {
                problems.Add($"tool '{tool.Name}' declares a minVersion and no probe, so no copy's version can be read to hold to it");
            }

            foreach (var (platform, install) in tool.Install)
            {
                RequirePlatformKey(platform, $"tool '{tool.Name}' has an install entry for '{platform}'", problems);

                // An entry with neither a package manager nor a command is a step that
                // silently does nothing when the tool turns out to be missing.
                if (string.IsNullOrWhiteSpace(install.Manager) && (install.Command?.Count ?? 0) == 0)
                {
                    problems.Add(
                        $"tool '{tool.Name}' install['{platform}'] declares neither a manager nor a command");
                }

                if (!string.IsNullOrWhiteSpace(install.Manager) && string.IsNullOrWhiteSpace(install.Id))
                {
                    problems.Add(
                        $"tool '{tool.Name}' install['{platform}'] names manager "
                        + $"'{install.Manager}' but no package id");
                }
            }
        }
    }

    private static void ValidateRunners(HarnessConfig config, List<string> problems)
    {
        foreach (var (name, runner) in config.PredefinedRunners)
        {
            RefuseGivenEmpty(runner.Legs, $"predefined runner '{name}' legs", "name the legs it runs", "every declared leg", problems);
            ValidateSetUpUses(config, runner.SetUp, $"predefined runner '{name}' setUp", problems);
            ValidateMatcherNames(config, runner.Matchers, $"predefined runner '{name}' matchers", problems);

            foreach (var leg in (runner.Legs ?? []).Where(leg => !config.Legs.ContainsKey(leg)))
            {
                problems.Add($"predefined runner '{name}' names leg '{leg}', which is not declared");
            }

            // Two descriptions of what one runner does would eventually disagree, and nothing could
            // say which of them ran.
            var hasAction = !string.IsNullOrWhiteSpace(runner.Action);

            if (hasAction && runner.Phases.Count > 0)
            {
                problems.Add($"predefined runner '{name}' declares both an action file and phases; it takes one or the other");
            }
            else if (!hasAction && runner.Phases.Count == 0)
            {
                problems.Add($"predefined runner '{name}' declares neither an action file nor phases");
            }

            // The one place an action's spelling is checked: every action any reader reads comes from a
            // configuration read through here (JsonConfigStore.Parse) - the tree's file, and a commit's
            // written out - so the reader of an action (ActionPath.Resolve) takes it as spelled, and a
            // configuration 'legs' calls valid is one 'run' can act on. Applied here it is a problem listed
            // with every other, never the late failure of a runner finally invoked.
            if (hasAction && ActionPath.Problem(runner.Action) is { } actionProblem)
            {
                problems.Add($"predefined runner '{name}' action {actionProblem}");
            }

            // Which steps it names is checked against the action when the file is read; here, what can
            // be said without reading it.
            if (runner.Steps is { } steps)
            {
                if (!hasAction)
                {
                    problems.Add($"predefined runner '{name}' names steps, which only an action file has; its phases all run");
                }
                else
                {
                    RefuseGivenEmpty(steps, $"predefined runner '{name}' steps", "name the steps it runs", "every step that is not manual", problems);
                }

                if (steps.Any(string.IsNullOrWhiteSpace))
                {
                    problems.Add($"predefined runner '{name}' names a blank step under steps");
                }

                foreach (var repeated in steps.GroupBy(step => step, StringComparer.Ordinal).Where(group => group.Count() > 1))
                {
                    problems.Add($"predefined runner '{name}' names step '{repeated.Key}' more than once under steps");
                }
            }

            if (runner.StallSeconds is { } runnerStall && runnerStall < 0)
            {
                problems.Add($"predefined runner '{name}' has a negative stallSeconds");
            }

            // Its build is heavy whatever the runner says, so a file saying it is not is refused rather than believed: the
            // build it requires, and the one each phase of its own naming what the build makes needs, all named at once, so
            // the fix offered is one that works. A step of its action naming either is not refused here: the action file
            // is not read with config.json, and that step builds - and so weighs - whatever a runner of it says.
            if (runner.Heavy == false && BuildCause.AllOf(runner, action: null) is { Count: > 0 } building)
            {
                problems.Add(
                    $"predefined runner '{name}' says heavy is false, and builds its legs first, which is heavy - "
                    + $"{string.Join("; ", building.Select(cause => cause.Reason))}: leave heavy out"
                    + (building.All(cause => cause.Step is null) ? ", or drop requireBuild" : string.Empty));
            }

            ValidateCleanDirectories(config, name, runner, problems);

            ValidateExpectedExceptions(config, name, runner, problems);

            // Named so a run can tell its phases apart: each writes the log its name names, a resumed run skips the
            // ones its name says were done, and a refusal says which one it means. Refused when the file is read,
            // rather than once a leg has been built for it.
            if (runner.Phases.Any(phase => string.IsNullOrWhiteSpace(phase.Name)))
            {
                problems.Add($"predefined runner '{name}' has a phase with a blank name");
            }

            foreach (var repeated in runner.Phases
                .Where(phase => !string.IsNullOrWhiteSpace(phase.Name))
                .GroupBy(phase => phase.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1))
            {
                problems.Add($"predefined runner '{name}' names phase '{repeated.Key}' more than once");
            }

            foreach (var phase in runner.Phases)
            {
                // `required` guarantees the property is present, never that it holds
                // anything: an empty command fails later as an empty file name.
                if (IsBlankCommand(phase.Command))
                {
                    problems.Add($"predefined runner '{name}' phase '{phase.Name}' has an empty command");
                }

                if (phase.StallSeconds is { } stall && stall < 0)
                {
                    problems.Add($"predefined runner '{name}' phase '{phase.Name}' has a negative stallSeconds");
                }

                CheckPattern(phase.SuccessPattern, $"predefined runner '{name}' phase '{phase.Name}' successPattern", problems);
            }
        }

    }

    /// <summary>
    /// Refuses each directory <paramref name="runner"/> names under <c>cleanDirectories</c> that a run must not delete.
    /// </summary>
    /// <remarks>
    /// Each is deleted, with all it holds, from the leg's tree before the run's first step starts: after the build a run
    /// makes first. So each must be a place inside the tree, and none may be, hold or sit inside what the run stands on:
    /// where every leg's build is kept - a build stays incremental, and a run that built first would delete what it had
    /// just built, its steps then naming a product that is not there - the harness's own directory, or what a tree never
    /// moves. Nor may one be the whole tree, which the delete is never let reach. Compared ignoring case: on Windows and
    /// macOS two spellings are one directory.
    /// </remarks>
    private static void ValidateCleanDirectories(HarnessConfig config, string name, RunnerConfig runner, List<string> problems)
    {
        var setting = $"predefined runner '{name}' cleanDirectories";

        RequireRelativePaths(runner.CleanDirectories, setting, problems);

        (string Path, string Why)[] kept =
        [
            (Build.VariantKey.BuildRootName, "where every leg's build is kept: a build stays incremental, and a run that builds first would delete what it had just built"),
            (Repository.HarnessLayout.DirectoryName, "the harness's own, holding the run's configuration, its actions and its records"),
            .. Repository.TreeFloor.Of(config.Worktrees.Root).Select(floor => (floor, "which a tree never moves: git's own, what orchestrators keep, the tree's own copies, or where worktrees are made")),
        ];

        static bool Within(string path, string directory)
            => string.Equals(path, directory, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(directory + "/", StringComparison.OrdinalIgnoreCase);

        foreach (var declared in runner.CleanDirectories.Where(declared => !string.IsNullOrWhiteSpace(declared)
            && !PlatformPaths.IsRootedOnAnyPlatform(declared)
            && !PlatformPaths.ClimbsOut(declared)))
        {
            if (Repository.PathPatterns.Misspelling(declared) is { } misspelled)
            {
                problems.Add($"{setting} names '{declared}', which {misspelled}");
                continue;
            }

            var path = Repository.PathPatterns.Normalize(declared);

            if (path is "" or ".")
            {
                problems.Add($"{setting} names '{declared}', which is the leg's whole tree");
                continue;
            }

            // The first it reaches: the worktrees are made inside the harness's own directory unless the file says
            // otherwise, and one entry is one problem.
            var (directory, why) = kept.FirstOrDefault(held => Within(path, held.Path) || Within(held.Path, path));

            if (directory is not null)
            {
                problems.Add($"{setting} names '{declared}', which is, holds or is inside '{directory}', {why}");
            }
        }
    }

    /// <summary>
    /// Checks every excused failure a runner declares, and the checks that gate it.
    /// </summary>
    /// <remarks>
    /// An excusal that nobody can audit stops being a record of a measured confound and becomes a
    /// way to make a regression invisible, so an entry that does not show its work is refused rather
    /// than trusted. Every measurement is biased toward ABSENT: where this cannot establish that an
    /// entry is scoped and earned, it refuses the entry instead of giving it the benefit of the doubt.
    /// </remarks>
    private static void ValidateExpectedExceptions(
        HarnessConfig config,
        string name,
        RunnerConfig runner,
        List<string> problems)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (expected, index) in runner.ExpectedExceptions.Select((entry, index) => (entry, index)))
        {
            var owner = $"predefined runner '{name}' expectedExceptions[{index}]";

            RequireText(expected.ExceptionType, $"{owner} exceptionType", problems);
            RequireText(expected.Message, $"{owner} message", problems);
            RequireText(expected.EarnedOn, $"{owner} earnedOn", problems);
            RequireText(expected.EarnedAt, $"{owner} earnedAt", problems);
            RequireText(expected.Mechanism, $"{owner} mechanism", problems);
            RequireText(expected.Anchor, $"{owner} anchor", problems);

            if (!string.IsNullOrWhiteSpace(expected.EarnedOn)
                && !DateOnly.TryParseExact(expected.EarnedOn, "yyyy-MM-dd", out _))
            {
                problems.Add($"{owner} earnedOn '{expected.EarnedOn}' is not a date spelled yyyy-MM-dd");
            }

            if (expected.ResultCode < 0)
            {
                problems.Add($"{owner} has a negative resultCode, which no process reports");
            }

            // An entry matching nothing in particular excuses whatever happens to fail, which is the
            // unconditional claim this lint exists to refuse: it hides the regression it was written
            // to explain. An empty list and a pattern that matches the empty string are the same
            // claim written two ways.
            if (expected.Messages.Count == 0)
            {
                problems.Add(
                    $"{owner} names no messages, so it would excuse every failure of that exception type; "
                    + "name the wording it was measured against");
            }

            foreach (var (message, messageIndex) in expected.Messages.Select((message, i) => (message, i)))
            {
                var pattern = $"{owner} messages[{messageIndex}]";
                RequireText(message, pattern, problems);

                if (string.IsNullOrWhiteSpace(message))
                {
                    continue;
                }

                if (!TryCompile(message, pattern, problems, out var regex))
                {
                    continue;
                }

                if (regex.IsMatch(string.Empty))
                {
                    problems.Add($"{pattern} '{message}' matches any message, which is an unconditional excusal");
                }
            }

            // Two entries matching the same thing make which outcome is reported depend on their
            // order in the file, which nothing else in this schema depends on.
            var identity = CompositeKey.Of([expected.ExceptionType, .. expected.Messages]);

            if (!seen.Add(identity))
            {
                problems.Add($"{owner} repeats an earlier entry's exceptionType and messages");
            }

            foreach (var (check, checkIndex) in expected.RunChecks.Select((check, i) => (check, i)))
            {
                ValidateRunCheck(config, name, $"{owner} runChecks[{checkIndex}]", check, problems);
            }
        }
    }

    private static void ValidateRunCheck(
        HarnessConfig config,
        string runnerName,
        string owner,
        RunCheck check,
        List<string> problems)
    {
        var target = DeclaredName.In(config.PredefinedRunners.Keys, check.PredefinedRunner);

        if (target is null)
        {
            problems.Add($"{owner} names predefined runner '{check.PredefinedRunner}', which is not declared");
        }
        else if (SameName(target, runnerName))
        {
            problems.Add($"{owner} names the runner that carries it, so the check would confirm itself");
        }
        else if (RunnerConfig.RunCheckRunners(config.PredefinedRunners, target).Any(reached => SameName(reached, runnerName)))
        {
            // A check of a check is a check like any other, to any depth; only a chain of them that leads back to the runner
            // carrying this one is refused, for its runs would never end and the runner would confirm itself.
            problems.Add(
                $"{owner} names predefined runner '{target}', whose run checks lead back to '{runnerName}', "
                + "so the check would confirm itself");
        }

        if (check.MinStepsInFailureWindow < 0)
        {
            problems.Add($"{owner} has a negative minStepsInFailureWindow");
        }

        if (!double.IsFinite(check.MinStepSeconds) || check.MinStepSeconds < 0)
        {
            problems.Add($"{owner} minStepSeconds must be zero or more, found {check.MinStepSeconds}");
        }

        if (check.MinStepsInFailureWindow > 0 && check.MinStepSeconds <= 0)
        {
            problems.Add(
                $"{owner} counts steps in the failure window but gives no minStepSeconds, so every "
                + "sample would count as a step");
        }

        if (check.Expects.ResultCode is { } resultCode && resultCode < 0)
        {
            problems.Add($"{owner} expects a negative resultCode, which no process reports");
        }
    }

    private static void RequireText(string? value, string setting, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            problems.Add($"{setting} is blank");
        }
    }

    /// <summary>
    /// Checks that the commit template and its variables agree. A placeholder nobody declared leaves
    /// a commit step no message it can fill, and a variable the template never uses is a value asked
    /// for and then dropped; both are found here instead of when a run commits.
    /// </summary>
    private static void ValidateCommit(CommitConfig commit, List<string> problems)
    {
        if (commit.Template is { } blank && string.IsNullOrWhiteSpace(blank))
        {
            problems.Add("commit.template is blank; leave it out to write messages by hand");
        }

        foreach (var (name, variable) in commit.Variables)
        {
            if (!VariableNamePattern.IsMatch(name))
            {
                problems.Add(
                    $"commit.variables '{name}' must be letters, digits, hyphens and underscores, starting with a letter");
            }

            // A default means the value is never missing, so "required" would promise a check that
            // can never fire.
            if (variable.Required && variable.Default is not null)
            {
                problems.Add(
                    $"commit.variables '{name}' is required and has a default, so it can never be missing; drop one of them");
            }
        }

        if (commit.Template is not { } template)
        {
            if (commit.Variables.Count > 0)
            {
                problems.Add("commit.variables are declared but there is no commit.template to use them");
            }

            return;
        }

        if (CommitTemplate.GrammarProblem(template) is { } broken)
        {
            problems.Add(broken);
            return;
        }

        var used = CommitTemplate.Placeholders(template);

        foreach (var placeholder in used.Where(placeholder => !commit.Variables.ContainsKey(placeholder)))
        {
            problems.Add(CommitTemplate.Undeclared(placeholder));
        }

        foreach (var name in commit.Variables.Keys.Where(name => !used.Contains(name, StringComparer.OrdinalIgnoreCase)))
        {
            problems.Add($"commit.variables '{name}' is never used by commit.template");
        }
    }

    /// <summary>
    /// Checks the paths sync is told about. Each is resolved inside the tree being mirrored, so one
    /// that is absolute or climbs out with ".." would name something that is not part of it.
    /// </summary>
    private static void ValidateSync(SyncConfig sync, List<string> problems)
    {
        RequireRelativePaths(sync.Exclude, "sync.exclude", problems);
        RequireRelativePaths(sync.NeverTransfer, "sync.neverTransfer", problems);
        CheckPathPatterns(sync.NeverTransfer, "sync.neverTransfer", problems);
        CheckPathPatterns(sync.Exclude, "sync.exclude", problems);

        if (!double.IsFinite(sync.MaxDeleteFraction) || sync.MaxDeleteFraction is < 0 or > 1)
        {
            problems.Add(
                $"sync.maxDeleteFraction must be between 0 (no bound) and 1, found {Number(sync.MaxDeleteFraction)}");
        }

        if (sync.History is not (Git.GitHistoryWanted.HeadOnly or Git.GitHistoryWanted.Full))
        {
            problems.Add(
                $"sync.history must be '{Git.GitHistoryWanted.HeadOnly}' (a copy is given the commit HEAD names) or "
                + $"'{Git.GitHistoryWanted.Full}' (and every commit behind it), found '{sync.History}'");
        }
    }

    /// <summary>
    /// Compiles <paramref name="pattern"/> as every pattern is matched (<see cref="LinearRegex"/>), reporting the refusal
    /// rather than throwing (<see cref="PatternProblem"/>), so a caller can go on to ask what the compiled pattern matches.
    /// </summary>
    private static bool TryCompile(string pattern, string setting, List<string> problems, out Regex regex)
    {
        if (LinearRegex.TryCompile(pattern, RegexOptions.None, out var compiled, out var refusal))
        {
            regex = compiled;
            return true;
        }

        problems.Add(PatternRefused(setting, refusal));
        regex = null!;
        return false;
    }

    /// <summary>
    /// A pattern refused, said of <paramref name="setting"/> in the linear engine's words (<see cref="LinearRegex"/>): the one
    /// wording of every refused pattern a file declares, a problem matcher's among them.
    /// </summary>
    /// <param name="setting">What the problem calls the setting that declares the pattern.</param>
    /// <param name="refusal">The linear engine's refusal of it.</param>
    internal static string PatternRefused(string setting, string refusal) => $"{setting} is not a valid regular expression: {refusal}";

    /// <summary>Checks the parts of a test section that can be wrong without being malformed.</summary>
    private static void ValidateTest(HarnessConfig config, TestConfig? test, string owner, List<string> problems)
    {
        if (test is null)
        {
            return;
        }

        if (test.All is null && test.Windows is null && test.Linux is null && test.Macos is null)
        {
            problems.Add($"{owner} test declares no invocation; add 'all' or a platform section");
        }

        RefuseGivenEmpty(test.Inputs, $"{owner} test.inputs", "name what the tests read", "every file git tracks", problems);
        RequireRelativePaths(test.Inputs ?? [], $"{owner} test.inputs", problems);

        foreach (var input in (test.Inputs ?? []).Where(input => !Escapes(input) && GlobPattern.IsGlob(input)))
        {
            // Asked of the whole path and of its last name alone, which is what is matched against a directory's files; one of
            // wildcards alone is matched as it always was, and held to what no list's pattern begins with.
            if ((GlobPattern.IsChoice(input) ? GlobPattern.Problem(input) ?? GlobPattern.Read(Path.GetFileName(input)).Problem : GlobPattern.BeginsWithNot(input)) is { } problem)
            {
                problems.Add($"{owner} test.inputs names '{input}', which {problem}");
            }
        }

        (string Section, TestInvocation? Invocation)[] sections =
        [
            ("all", test.All),
            ("windows", test.Windows),
            ("linux", test.Linux),
            ("macos", test.Macos),
        ];

        foreach (var (section, invocation) in sections)
        {
            if (invocation is null)
            {
                continue;
            }

            var setting = $"{owner} test.{section}";

            // One word, its program, which no shell splits: a runner holding a space names a program of that whole name,
            // which no machine has, and what follows it was meant as its arguments.
            if (invocation.Runner is { } runner && runner.Any(char.IsWhiteSpace))
            {
                problems.Add(
                    $"{setting}.runner '{runner}' is more than one word, and names one program, by its name or its path: its arguments "
                    + $"go under {setting}.args, each one string, and a program whose path holds a space is named by its name, found on "
                    + "the PATH or in toolSearchDirectories");
            }

            RequireAtLeastOne(invocation.Cores, $"{setting}.cores", problems);
            ValidateSetUpUses(config, invocation.SetUp, $"{setting}.setUp", problems);

            CheckPattern(invocation.SuccessPattern, $"{setting}.successPattern", problems);
            CheckGroupPattern(
                invocation.CountPattern, $"{setting}.countPattern", [TestService.TotalGroup, TestService.PartGroup], "to capture how many tests ran", problems);

            // Blank would read as a set of its own that nothing else names, splitting its legs from
            // the rest of the project without a name anybody chose.
            if (invocation.TestSet is { } testSet && string.IsNullOrWhiteSpace(testSet))
            {
                problems.Add($"{setting}.testSet is blank; leave it out for the project's shared test set");
            }

            if (invocation.CoresArgs is { Count: > 0 } coresArgs
                && !coresArgs.Any(argument => argument.Contains(CoreCounts.Placeholder, StringComparison.Ordinal)))
            {
                problems.Add(
                    $"{setting}.coresArgs never uses {CoreCounts.Placeholder}, so the core count never "
                    + "reaches the runner");
            }

            if (invocation.CoresEnv is { } coresEnv && coresEnv.Any(string.IsNullOrWhiteSpace))
            {
                problems.Add($"{setting}.coresEnv contains a blank variable name");
            }

            // Here rather than when the leg runs. A name nothing fills in reaches the runner as the
            // literal text it was written as, and what a runner makes of a directory that cannot
            // exist is its own business: ctest says it cannot change into it and exits 1, which reads
            // as a suite that failed. Found here it names the line to fix, and has cost nobody the
            // build that would have preceded it.
            CheckPlaceholders(invocation.Args, $"{setting}.args", problems, LegPathNames.OfArgs, config.WslDistros);
            problems.AddRange((invocation.Args ?? []).Select(LegPathNames.BesideBuildArgs).OfType<string>().Select(beside => $"{setting}.args {beside}"));

            CheckPlaceholders(
                invocation.WorkingDirectory is null ? null : [invocation.WorkingDirectory],
                $"{setting}.workingDirectory",
                problems,
                wslItems: config.WslDistros);

            // The one setting where the core count's own name belongs. It is spliced by the rule that
            // owns it and only into these, so the same name in 'args' reaches the runner as literal
            // text: checked here rather than left to disagree with what expands them.
            CheckPlaceholders(
                invocation.CoresArgs,
                $"{setting}.coresArgs",
                problems,
                [CoreCounts.PlaceholderName],
                config.WslDistros);

            // What a run that did not pass keeps of the files its build directory holds, as evidence beside its verdict,
            // and where it reads the structured results its runner wrote: each a list of paths under one directory, held
            // to one rule. Given empty it is refused as every such list is; an entry that is not a path inside its
            // directory, or names a directory besides it, could never name what it is for, and saying so here names the
            // line to fix before a run has spent its build on it.
            RefuseGivenEmpty(invocation.KeepOnFailure, $"{setting}.keepOnFailure", "name the files a failed run keeps as evidence", "no evidence kept", problems);
            DeclaredPathsUnder(invocation.KeepOnFailure, $"{setting}.keepOnFailure", LegPathNames.BuildDirectory, "the build directory", problems);

            if (invocation.KeepOnFailureCapBytes is < 1)
            {
                problems.Add($"{setting}.keepOnFailureCapBytes must be at least 1 byte, found {invocation.KeepOnFailureCapBytes}");
            }

            // A results file is read only from the directory the harness makes empty for each run of the invocation, so
            // what is read is that run's: a path anywhere else - the build directory a runner's earlier runs wrote too -
            // could be any run's.
            RefuseGivenEmpty(invocation.Results, $"{setting}.results", "name the files that hold the runner's structured results", "no results read", problems);
            DeclaredPathsUnder(invocation.Results, $"{setting}.results", LegPathNames.ResultsDirectory, "the run's results directory", problems);

            // The directory a runner starts in is never where its results go: the results directory is made for what the
            // runner writes, and refused where nothing makes one.
            if (invocation.WorkingDirectory is { } start && LegPathNames.NamesIn(start).Contains(LegPathNames.ResultsDirectory, StringComparer.Ordinal))
            {
                problems.Add($"{setting}.workingDirectory names '{{{LegPathNames.ResultsDirectory}}}', which is where the runner writes its results, never where it starts; name another directory");
            }

            ValidateMatcherNames(config, invocation.Matchers, $"{setting}.matchers", problems);
        }

        // What runs on a platform is its own section merged over 'all', field by field. Every
        // platform that ends up with an invocation must know what to run and how to prove it
        // ran: a zero exit code alone has been measured, more than once, to mean nothing ran.
        (string Platform, TestInvocation? Specific)[] platforms =
        [
            ("windows", test.Windows),
            ("linux", test.Linux),
            ("macos", test.Macos),
        ];

        var applicable = platforms.Where(entry => entry.Specific is not null || test.All is not null).ToList();

        var withoutRunner = applicable
            .Where(entry => string.IsNullOrWhiteSpace(entry.Specific?.Runner ?? test.All?.Runner))
            .Select(entry => entry.Platform)
            .ToList();

        var withoutWitness = applicable
            .Where(entry => (entry.Specific?.SuccessPattern ?? test.All?.SuccessPattern) is null)
            .Select(entry => entry.Platform)
            .ToList();

        if (withoutRunner.Count > 0)
        {
            problems.Add($"{owner} test names no runner for {string.Join(", ", withoutRunner)}");
        }

        if (withoutWitness.Count > 0)
        {
            problems.Add(
                $"{owner} test has no successPattern for {string.Join(", ", withoutWitness)}; "
                + "without one, a runner that exits 0 having run nothing would pass");
        }

        // Each operating system's invocation, merged as the run merges them.
        var merged = applicable
            .Select(entry => (entry.Platform, Invocation: TestInvocationResolver.InvocationFor(test, entry.Platform)))
            .ToList();

        // A cap on what keepOnFailure keeps is read only where an invocation it applies to keeps something - 'all's on each
        // system whose own section gives no cap of its own - and a key that loads is a key that is read: given where none
        // does, it caps nothing, which is said rather than passed.
        foreach (var (section, _) in sections.Where(entry => entry.Invocation?.KeepOnFailureCapBytes is not null))
        {
            var capped = section == "all"
                ? merged.Where(entry => platforms.First(platform => platform.Platform == entry.Platform).Specific?.KeepOnFailureCapBytes is null)
                : merged.Where(entry => entry.Platform == section);

            if (!capped.Any(entry => entry.Invocation.KeepOnFailure is { Count: > 0 }))
            {
                problems.Add(
                    $"{owner} test.{section}.keepOnFailureCapBytes caps what keepOnFailure keeps, and no keepOnFailure it applies to names "
                    + "a path; name what a failed run keeps in keepOnFailure, or leave the cap out");
            }
        }

        // How --filter, --label and --exclude reach ctest, and several filter units each runner FilterUnits knows, each
        // problem said once with the systems it holds for: read otherwise, they run what was not asked, and say nothing.
        var misread = merged
            .SelectMany(entry => TestInvocationResolver.Misread(entry.Invocation).Select(problem => (entry.Platform, Problem: problem)))
            .GroupBy(entry => entry.Problem, StringComparer.Ordinal);

        foreach (var problem in misread)
        {
            problems.Add($"{owner} test on {string.Join(", ", problem.Select(entry => entry.Platform))}: {problem.Key}");
        }

        // Every leg a host runs is given them, once a sync has taken the tree there, and a refusal there
        // ends the run: found here it names the line, and costs no host its sync. Each refusal said once,
        // with the systems it holds for.
        // What a leg inside an isolation leaves out is held to the same: a refusal there would end every agent's test run.
        var unfit = merged
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Invocation.Runner))
            .SelectMany(entry => new[] { (Key: "remoteExcludes", Left: entry.Invocation.RemoteExcludes), (Key: "ownIsolation", Left: entry.Invocation.OwnIsolation) }
                .Where(given => given.Left is { Count: > 0 })
                .Select(given => (entry.Platform, given.Key, Refusal: ExclusionRefusal(entry.Invocation, given.Left!))))
            .Where(entry => entry.Refusal is not null)
            .GroupBy(entry => (entry.Key, Refusal: entry.Refusal!));

        foreach (var refused in unfit)
        {
            problems.Add(
                $"{owner} test's {refused.Key.Key} cannot reach the runner on {string.Join(", ", refused.Select(entry => entry.Platform))}: "
                + refused.Key.Refusal);
        }
    }

    /// <summary>
    /// Why <paramref name="left"/>, <paramref name="invocation"/>'s remoteExcludes or its ownIsolation, could not be given as declared on a leg that leaves them out,
    /// or <see langword="null"/>: the run's own refusal, in its own words, where the invocation alone decides
    /// it. A test preset the args name is read as the leg starts, and what it says is the run's to find.
    /// </summary>
    /// <remarks>
    /// ctest is refused without a join as well. Beside what --exclude adds, or its args already give, it
    /// would take them apart - leaving out only what every -LE matches, or only what the last -E does - and
    /// every leg a host runs would be refused for it, on a run whose own command line gave one exclusion.
    /// </remarks>
    private static string? ExclusionRefusal(ResolvedTestInvocation invocation, IReadOnlyList<string> left)
    {
        if (Ctest.SelectionOf(invocation.Runner, invocation.ExcludeArg) is not null && string.IsNullOrEmpty(invocation.ExcludeJoin))
        {
            return $"ctest takes them beside what --exclude adds and its args give, and with no excludeJoin it would take "
                + $"them apart, never leaving out what each names; declare \"excludeJoin\": \"{Ctest.ExcludeJoin}\"";
        }

        if (Ctest.PresetIn(invocation.Runner, invocation.Args) is not null)
        {
            return null;
        }

        try
        {
            _ = TestInvocationResolver.CommandFor(invocation, cores: 1, filters: null, excludes: left);

            return null;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return ex.Message;
        }
    }

    private static void ValidateContention(ContentionConfig contention, List<string> problems)
    {
        if (contention.BuildTools.Any(string.IsNullOrWhiteSpace))
        {
            problems.Add("contention.buildTools contains a blank name");
        }

        if (contention.SharedResourceTools.Any(string.IsNullOrWhiteSpace))
        {
            problems.Add("contention.sharedResourceTools contains a blank name");
        }

        // A description of a tool nothing watches for reads as protection that does not exist, and
        // it is what a renamed or misspelt entry in sharedResourceTools leaves behind.
        foreach (var (tool, state) in contention.SharedState)
        {
            if (!contention.SharedResourceTools.Contains(tool, StringComparer.OrdinalIgnoreCase))
            {
                problems.Add(
                    $"contention.sharedState describes '{tool}', which contention.sharedResourceTools does not "
                    + "list, so nothing is ever found for it to describe");
            }

            if (string.IsNullOrWhiteSpace(state))
            {
                problems.Add($"contention.sharedState.{tool} is blank; say what the tool shares, or leave it out");
            }
        }
    }

    /// <summary>
    /// Rejects an operating system the harness cannot measure a host as. A misspelt one would
    /// otherwise never match any host, and the leg would be reported unavailable forever instead
    /// of wrong once.
    /// </summary>
    private static void CheckOs(string value, string setting, List<string> problems)
    {
        if (!PlatformNames.OperatingSystems.Contains(value, PlatformNames.Comparer))
        {
            problems.Add($"{setting} is '{value}'; expected one of {string.Join(", ", PlatformNames.OperatingSystems)}");
        }
    }

    /// <summary>Rejects a processor the harness cannot measure a host as, for the reason <see cref="CheckOs"/> gives.</summary>
    private static void CheckProcessor(string value, string setting, List<string> problems)
    {
        if (!PlatformNames.Processors.Contains(value, PlatformNames.Comparer))
        {
            problems.Add($"{setting} is '{value}'; expected one of {string.Join(", ", PlatformNames.Processors)}");
        }
    }

    /// <summary>
    /// Rejects a host name that could be read as something other than a name. Names reach the ssh
    /// and wsl.exe command lines, so they hold only letters, digits, dots, hyphens and underscores,
    /// and cannot start with a hyphen, which either program would take for an option.
    /// </summary>
    private static void CheckHostName(string name, string owner, List<string> problems)
    {
        if (!HostNamePattern.IsMatch(name))
        {
            problems.Add(
                $"{owner} is not a usable name: use letters, digits, dots, hyphens and underscores, "
                + "starting with a letter, a digit or an underscore");
        }
    }

    /// <summary>Checks where a host keeps its copy of the repository, by the one rule an item's .env is held to as well (<see cref="RepositoryPaths"/>).</summary>
    private static void CheckRepositoryPath(string path, string owner, bool allowWindowsPaths, List<string> problems)
    {
        if (RepositoryPaths.Problem(path, allowWindowsPaths) is { } problem)
        {
            problems.Add($"{owner} repositoryPath '{path}' {problem}");
        }
    }

    /// <summary>
    /// Rejects a path that is absolute or climbs out with "..". These paths are resolved
    /// against a leg's own tree or build directory, and one that escapes it would read, or
    /// demand, something that belongs to another leg. Decided the same way on every platform,
    /// so a file valid on one machine is valid on all of them.
    /// </summary>
    private static void RequireRelativePaths(IEnumerable<string> paths, string setting, List<string> problems, string inside = "the tree")
    {
        foreach (var path in paths)
        {
            if (Escapes(path))
            {
                problems.Add($"{setting} entry '{path}' must be a relative path inside {inside}, without '..'");
            }
        }
    }

    /// <summary>Whether <paramref name="path"/> is blank, absolute on any platform, or climbs out with "..".</summary>
    private static bool Escapes(string? path)
        => string.IsNullOrWhiteSpace(path) || PlatformPaths.IsRootedOnAnyPlatform(path) || PlatformPaths.ClimbsOut(path);

    /// <summary>
    /// Records a problem for every entry of <paramref name="entries"/> that names no path inside the directory
    /// <paramref name="directory"/> names - blank, absolute, climbing out, the directory itself, another of the leg's
    /// directories, or a pattern that matches nothing it looks like it matches - and for every name in braces nothing
    /// fills in: the one rule of a test invocation's lists of paths under one directory, <c>keepOnFailure</c>'s under the
    /// build directory and <c>results</c>' under the run's results directory.
    /// </summary>
    /// <param name="entries">The entries, as written.</param>
    /// <param name="setting">What to call the setting in a problem.</param>
    /// <param name="directory">The name of the directory the entries are relative to, without its braces.</param>
    /// <param name="said">The directory as a problem says it.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static void DeclaredPathsUnder(IReadOnlyList<string>? entries, string setting, string directory, string said, List<string> problems)
    {
        RequireRelativePaths(entries ?? [], setting, problems, inside: said);

        foreach (var entry in entries ?? [])
        {
            if (Escapes(entry))
            {
                continue;
            }

            if (NamesTheDirectory(entry, directory))
            {
                problems.Add($"{setting} names '{entry}', which is {said} itself; name a path inside it");
            }
            else if (LegPathNames.NamesIn(entry).FirstOrDefault(name => name != directory && LegPathNames.Directories.Append(LegPathNames.BuildDirectory).Contains(name, StringComparer.Ordinal)) is { } beyond)
            {
                problems.Add($"{setting} names '{{{beyond}}}', which is not under {said}; name a path inside it");
            }
            else if (GlobPattern.Problem(entry) is { } problem)
            {
                // Asked of the entry whether it holds a wildcard or not: the misspelling rule is one the whole file's path
                // lists are held to, and the name a reader reports is the entry as written.
                problems.Add($"{setting} names '{entry}', which {problem}");
            }
            else if (GlobPattern.Read(Beneath(entry, directory)).Problem is { } beneath)
            {
                // Read again as the run reads it: from the directory, the name of it and a './' the entry begins with left out.
                problems.Add($"{setting} names '{entry}', which {beneath}");
            }
            else if (GlobPattern.Read(Beneath(entry, directory).Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal)).Problem is { } filled)
            {
                // Read again as it is once its names are filled in, a doubled brace one: '{a,{b,c}}' would lose the brace that
                // closes its first choice then.
                problems.Add($"{setting} names '{entry}', which {filled} - a brace written twice is one here, as in every setting that takes a name in braces, so write each of two together twice");
            }
        }

        CheckPlaceholders(entries, setting, problems);
    }

    /// <summary><paramref name="entry"/> as it stands beneath the directory <paramref name="directory"/> names, that name in braces left out where the entry begins with it.</summary>
    private static string Beneath(string entry, string directory)
    {
        var normalized = PathPatterns.Normalize(entry);

        return normalized.StartsWith($"{{{directory}}}/", StringComparison.Ordinal) ? PathPatterns.Normalize(normalized[(directory.Length + 2) ..]) : normalized;
    }

    /// <summary>
    /// Whether <paramref name="entry"/> names the directory <paramref name="directory"/> names itself - spelled plainly, as
    /// <c>.</c>, or as that name in braces with nothing after it - which no path inside it is: an entry that names only where
    /// the files live names no file on every run.
    /// </summary>
    private static bool NamesTheDirectory(string entry, string directory)
    {
        var normalized = PathPatterns.Normalize(entry);

        if (normalized is "." or "")
        {
            return true;
        }

        return normalized.StartsWith($"{{{directory}}}", StringComparison.Ordinal)
            && PathPatterns.Normalize(normalized[(directory.Length + 2) ..]) is "" or ".";
    }

    /// <summary>Refuses each name in one of a tool's scopes that names nothing declared.</summary>
    private static void RequireDeclared(
        ToolConfig tool,
        string kind,
        IReadOnlyList<string> names,
        Func<string, bool> declared,
        string otherwise,
        List<string> problems)
    {
        foreach (var name in names.Where(name => string.IsNullOrWhiteSpace(name) || !declared(name)))
        {
            problems.Add($"tool '{tool.Name}' names {kind} '{name}', which {otherwise}");
        }
    }

    /// <summary>
    /// A tool's scopes as a refusal names them, or empty where it declares none: each axis with its values comma-separated,
    /// the axes kept apart by "and" alone - never a list said by <see cref="ReportText.Listed"/>, whose commas would run one
    /// axis's values into the next axis.
    /// </summary>
    private static string Scope(ToolConfig tool)
        => string.Join(
            " and ",
            Scopes(tool)
                .Where(axis => axis.Values is { Count: > 0 })
                .Select(axis => $"{axis.Key} {string.Join(", ", axis.Values!)}"));

    /// <summary>Each scope a tool may declare: its key, what it names, and what leaving it out means.</summary>
    private static (string Key, List<string>? Values, string LeftOut)[] Scopes(ToolConfig tool)
        =>
        [
            ("platforms", tool.Platforms, "every platform"),
            ("toolchains", tool.Toolchains, "every toolchain"),
            ("legs", tool.Legs, "every leg"),
            ("processors", tool.Processors, "every processor"),
            ("emulators", tool.Emulators, "every leg, emulated or not"),
        ];

    /// <summary>
    /// Refuses a list given empty where leaving the key out means every one of what it names, or a set the tool
    /// chooses: an empty list could only be misread as that, or as asking for nothing, which no such key is for. Read
    /// as the key left out, a runner's <c>"legs": []</c> ran it on every declared leg - synced to every host and run on
    /// all eight legs for a list naming none. One rule and one wording for every such key, as <c>--legs</c> given no
    /// name is refused on the command line.
    /// </summary>
    /// <param name="list">The list, or <see langword="null"/> where the key is left out.</param>
    /// <param name="setting">The key, as a problem names it.</param>
    /// <param name="name">What to write instead, as the remedy says it: "name the legs it runs".</param>
    /// <param name="leftOut">What leaving the key out means: "every declared leg".</param>
    /// <param name="problems">Where the problem is added.</param>
    internal static void RefuseGivenEmpty<T>(IReadOnlyCollection<T>? list, string setting, string name, string leftOut, List<string> problems)
    {
        if (list is { Count: 0 })
        {
            problems.Add($"{setting} is given empty, which is never read as {leftOut}: {name}, or leave the key out for {leftOut}");
        }
    }

    /// <summary>Checks a pattern that must compile and capture in one of the named <paramref name="groups"/>.</summary>
    /// <param name="pattern">The pattern, or <see langword="null"/> where none is set.</param>
    /// <param name="setting">Where it is set, as a message names it.</param>
    /// <param name="groups">The groups, of which it must have one.</param>
    /// <param name="purpose">What they are for, as a fragment beginning with "to".</param>
    /// <param name="problems">Where a problem is added.</param>
    private static void CheckGroupPattern(string? pattern, string setting, IReadOnlyList<string> groups, string purpose, List<string> problems)
    {
        if (pattern is null)
        {
            return;
        }

        if (TryCompile(pattern, setting, problems, out var regex) && !regex.GetGroupNames().Intersect(groups, StringComparer.Ordinal).Any())
        {
            problems.Add($"{setting} has no named group '{string.Join("' or '", groups)}' {purpose}");
        }
    }

    private static bool HasProject(HarnessConfig config, string name)
        => config.Projects.Any(project => SameName(project.Name, name));

    /// <summary>Names in the file compare ignoring case, as its keys do.</summary>
    private static bool SameName(string? first, string? second)
        => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    /// <summary>Refuses a count given below 1; one left out is not checked.</summary>
    private static void RequireAtLeastOne(int? value, string setting, List<string> problems)
    {
        if (value is < 1)
        {
            problems.Add($"{setting} must be at least 1, found {value}");
        }
    }

    /// <summary>
    /// Records a problem for every configured string naming a directory this tool cannot fill in.
    /// </summary>
    /// <param name="values">The configured strings, or null when the setting is absent.</param>
    /// <param name="setting">What to call the setting in the problem.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <param name="extra">
    /// Names that are legal in this setting beyond the leg's directories, such as the core count's
    /// own name in <c>coresArgs</c>.
    /// </param>
    /// <param name="wslItems">The WSL items the configuration declares, the only ones whose distribution a string may name.</param>
    private static void CheckPlaceholders(
        IReadOnlyList<string>? values,
        string setting,
        List<string> problems,
        IReadOnlyCollection<string>? extra = null,
        IReadOnlyCollection<string>? wslItems = null)
    {
        foreach (var value in values ?? [])
        {
            try
            {
                LegPathNames.RefuseUnknown(value, setting, PlaceholderPolicy.Refuse, extra, wslItems: wslItems);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // Collected rather than thrown, so one read of the configuration reports every
                // problem it has rather than the first.
                problems.Add(ex.Message);
            }
        }
    }

    /// <summary>
    /// Records a problem for every sync entry that would match nothing it looks like it matches.
    /// </summary>
    /// <param name="patterns">The entries, as written.</param>
    /// <param name="setting">What to call the setting in the problem.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static void CheckPathPatterns(IReadOnlyList<string>? patterns, string setting, List<string> problems)
    {
        foreach (var pattern in patterns ?? [])
        {
            if (Repository.PathPatterns.Problem(pattern) is { } problem)
            {
                problems.Add($"{setting} names '{pattern}', which {problem}");
            }
        }
    }

    /// <summary>
    /// Rejects a pattern that does not compile, or that is empty. Found at load, a typo in a
    /// success pattern is a clear message; found in the middle of a run, it is a crash in a
    /// phase that had nothing to do with it. An empty pattern matches any output at all, so as
    /// a witness it proves nothing while appearing to prove something.
    /// </summary>
    private static void CheckPattern(string? pattern, string setting, List<string> problems)
    {
        if (pattern is null)
        {
            return;
        }

        if (pattern.Length == 0)
        {
            problems.Add($"{setting} is empty; an empty pattern matches any output, so it proves nothing");
            return;
        }

        if (PatternProblem(pattern, setting) is { } problem)
        {
            problems.Add(problem);
        }
    }

    /// <summary>
    /// Why <paramref name="pattern"/> is no regular expression this tool can run, said of <paramref name="setting"/>, or
    /// <see langword="null"/> where it compiles: the one check a pattern a file declares is held to, a pattern of
    /// config.json and of an action file alike, so the two files are refused for one mistake in one way. Every pattern is
    /// matched in time linear in its text, with no timeout (<see cref="LinearRegex"/>): one that holds what that matcher
    /// lacks - a backreference, a lookaround - is refused here, naming it, never cut short where it is run.
    /// </summary>
    /// <param name="pattern">The pattern, as written.</param>
    /// <param name="setting">What the problem calls the setting that declares it.</param>
    internal static string? PatternProblem(string pattern, string setting)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return LinearRegex.TryCompile(pattern, RegexOptions.None, out _, out var refusal) ? null : PatternRefused(setting, refusal);
    }
}
