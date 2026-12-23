using DssHarness.Core.Platform;

namespace DssHarness.Core.Git;

/// <summary>
/// What every git of this tool's own runs with, the one owner of it: no file-system monitor - a program the repository's
/// configuration names, which git would run at every look at the work tree - no bare repository it was not named
/// (<see cref="NoBareDiscovery"/>), none of the repository's hooks but where a
/// command runs them on purpose (<see cref="GitHooks"/>), and, but for those, no recursion into a submodule, each set
/// through <c>GIT_CONFIG_PARAMETERS</c>, as git's own <c>-c</c> is and as git hands it on to every git it starts, once the
/// inherited variables are gone; no replacement of an object by a ref under <c>refs/replace/</c>
/// (<c>GIT_NO_REPLACE_OBJECTS</c>), so every object is read as it was written; every comparison of a work tree told a
/// submodule's state by its commit alone, on its command line (<see cref="Arguments"/>); on Windows, every path past 260
/// characters reached as any other is (<see cref="LongPaths"/>); and, in a tree whose git directories were pinned before
/// an agent's launch or an execution over its work (<see cref="GitDirectoryPins"/>) - a main checkout's as well as a
/// linked worktree's - those directories, whatever the tree's own files say of them now; and git's messages untranslated
/// but where the command runs the repository's hooks on purpose or is one git runs them for, which keeps the person's
/// locale (<see cref="Untranslated"/>).
/// </summary>
/// <remarks>
/// A submodule's repository is configuration of its own, and where it sits in a tree an isolated agent writes - a
/// repository it made there, its <c>.git</c> a directory of the tree or a file pointing anywhere, put in the index as a
/// submodule's entry - that configuration is the agent's: a clean filter it names runs whenever git asks the submodule's
/// own git whether its work tree changed, which a status or a diff of the superproject does unless told not to. So no git
/// of the tool's that runs outside the isolation asks such a one: none recurses into a submodule, none compares a
/// submodule's work tree, and one's own git is asked of its work tree only where its repository, and that of each one it
/// is in, is among its superproject's modules, where no isolated agent writes. What any other holds is listed by the git
/// of the tree it is in (<see cref="NestedRepository"/>), and one asked of its commits and its stash alone fetches nothing
/// (<see cref="FetchNothing"/>).
/// </remarks>
public static class GitOwnSettings
{
    /// <summary>The variable that names the locale a git of the tool's runs under, which outranks every other.</summary>
    public const string LocaleVariable = "LC_ALL";

    /// <summary>
    /// The locale a git of the tool's runs under, but one git runs the repository's hooks for: C, in which git says every
    /// message in its own words, untranslated, so no answer is read in a language the reading does not match
    /// (<see cref="Untranslated"/>).
    /// </summary>
    public const string Locale = "C";

    /// <summary>
    /// Sets in <paramref name="environment"/> the locale the git <paramref name="arguments"/> run starts under - the one place
    /// it is set, for every git of the tool's: <see cref="Locale"/>, but where the command runs the repository's hooks on
    /// purpose (<paramref name="hooksRun"/>), whatever its words, or is one git runs the hooks for
    /// (<see cref="GitHooks.MayRun"/>), which is left the person's own, so a hook it runs - a JVM's, Ruby's, a shell's, and
    /// each program they start, a server's over ssh among them - behaves as it does in their shell, and the person reads
    /// git's words of it in their language. Its words are matched nowhere: only questions' are.
    /// </summary>
    /// <param name="environment">The command's environment.</param>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="hooksRun">Whether the command runs the repository's hooks on purpose.</param>
    public static void Untranslated(IDictionary<string, string?> environment, IReadOnlyList<string> arguments, bool hooksRun)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(arguments);

        if (!hooksRun && !GitHooks.MayRun(arguments))
        {
            environment[LocaleVariable] = Locale;
        }
    }

    /// <summary>The variable git reads its command line's settings from, and hands them on in.</summary>
    public const string ParametersVariable = "GIT_CONFIG_PARAMETERS";

    /// <summary>The setting that keeps git from starting the file-system monitor a repository's configuration names.</summary>
    public const string NoMonitor = "core.fsmonitor=false";

    /// <summary>
    /// The setting that has git take a bare repository only where its command names one (<c>GIT_DIR</c>,
    /// <c>--git-dir</c>), never one it finds as it looks for the repository a directory is in: a directory without a
    /// <c>.git</c> whose files make a bare repository - one an agent's file tools may write anywhere in its tree, with a
    /// configuration of its own that names a program for git to run - is then no repository to any git of the tool's.
    /// Read from <see cref="ParametersVariable"/>, a command line's scope, which git trusts for it as it trusts no
    /// repository's own configuration. So the rule that no tool of an agent's writes a <c>.git</c> is the whole guard of
    /// what git finds in a tree an agent writes, as the launch's own <c>safe.bareRepository=explicit</c> is for the gits an
    /// agent's commands start (<see cref="Agents.Isolation.AgentIsolation.GitVariablesOver"/>).
    /// </summary>
    public const string NoBareDiscovery = "safe.bareRepository=explicit";

    /// <summary>
    /// The settings that keep housekeeping from starting in a git directory a mirror holds: no <c>gc --auto</c> after a
    /// commit, a merge or a fetch, none left running in the background past the git that started it, and no
    /// <c>maintenance run --auto</c> - each would repack and prune the mirror's objects while the next sync and sync back
    /// list them, and a sync back would carry what it removed. Given to every git over a mirror
    /// (<see cref="GitOver.Given"/>), above whatever a configuration says, the work's or the person's.
    /// </summary>
    public static IReadOnlyList<string> NoHousekeeping { get; } = ["gc.auto=0", "gc.autoDetach=false", "maintenance.auto=false"];

    /// <summary>The variable that keeps git from reading an object through a replacement ref.</summary>
    public const string NoReplaceVariable = "GIT_NO_REPLACE_OBJECTS";

    /// <summary>
    /// The variables by which a person's environment has git read every pathspec otherwise than written - each literal, each
    /// a glob, none a glob, each in any letter case - which git calls no repository's (<c>rev-parse --local-env-vars</c>
    /// names none of them), so the clearing of the inherited ones leaves them: a pathspec of the tool's - the
    /// <c>:(top,literal,exclude)</c> a mirror's staging is given among them - would then name other entries than it says.
    /// None reaches a git of the tool's (<see cref="Apply"/>); a command that wants its paths literal says so itself.
    /// </summary>
    public static IReadOnlyList<string> PathspecVariables { get; } = ["GIT_LITERAL_PATHSPECS", "GIT_GLOB_PATHSPECS", "GIT_NOGLOB_PATHSPECS", "GIT_ICASE_PATHSPECS"];

    /// <summary>
    /// The setting that keeps a checkout, a reset, a read of a tree, a fetch or a push from recursing into a submodule -
    /// running its own git, with its own configuration - whatever the user's configuration asks.
    /// </summary>
    public const string NoRecursion = "submodule.recurse=false";

    /// <summary>
    /// The setting that has git for Windows reach a path past 260 characters as it reaches any other, as git on every
    /// other system always does. A worktree's build directory holds paths that long, and without it git stops part way
    /// at the first one: adding, listing the status of, or removing a worktree - a removal with its .git file and its
    /// record already gone. Given on Windows alone (<see cref="Apply"/>), the one system whose git reads it, to every
    /// git of the tool's, one that runs the hooks among them: it changes what git can reach, never what a command does.
    /// </summary>
    public const string LongPaths = "core.longpaths=true";

    /// <summary>
    /// The variable that lists every transport git may fetch or push by, and outranks whatever a repository's configuration
    /// says of any: a partial clone fetches an object it lacks wherever one is read, with the program or the helper its
    /// configuration names.
    /// </summary>
    public const string ProtocolsVariable = "GIT_ALLOW_PROTOCOL";

    /// <summary>
    /// The variable that keeps git from fetching an object it lacks as it reads one: the gits that know it, of 2.45 and
    /// later and those it was brought to, go nowhere, and the others by <see cref="ProtocolsVariable"/>.
    /// </summary>
    public const string NoLazyFetchVariable = "GIT_NO_LAZY_FETCH";

    /// <summary>
    /// Has the git that starts with <paramref name="environment"/> fetch nothing, whatever the repository it is asked of
    /// says: an object it lacks as it reads one is not asked for, and each transport is refused but one that is named here
    /// for that git alone, as whatever is named the same each time is one a repository can have. Measured with git 2.56 and
    /// 2.43, of one whose configuration is not the person's own: reading an object it lacked started its <c>uploadpack</c>,
    /// its <c>core.sshCommand</c>, its <c>ext::</c> program and its helper - an alias among them, where no program is called
    /// <c>git-remote-none</c> and <c>none</c> was the one transport allowed - and with either of these none did.
    /// </summary>
    /// <param name="environment">The command's environment.</param>
    public static void FetchNothing(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        environment[ProtocolsVariable] = Guid.NewGuid().ToString("N");
        environment[NoLazyFetchVariable] = "1";
    }

    /// <summary>
    /// How a comparison of the tool's tells a submodule's state: by the commit its HEAD names against the one its entry
    /// records - a submodule added, removed or moved to another commit still listed - never by asking its own git about
    /// its work tree. On the command line, which a <c>.gitmodules</c> file's <c>ignore</c> - a file of the tree - cannot
    /// outrank, as it outranks a configured default.
    /// </summary>
    public const string SubmoduleCommits = "--ignore-submodules=dirty";

    /// <summary>
    /// The subcommands that compare a work tree, each of which asks every submodule's own git about its work tree unless
    /// told not to.
    /// </summary>
    public static IReadOnlyList<string> Comparisons { get; } = ["status", "diff", "diff-files", "diff-index"];

    /// <summary>
    /// The options that keep a git of the tool's from running a program the configuration names to show a change, by the
    /// subcommands that would run one: an external diff (<c>diff.external</c>, a driver's <c>command</c>) and a text
    /// conversion (a driver's <c>textconv</c>), each a program a repository's attributes - a file of the tree, which an
    /// agent writes - choose for the paths a change holds. <c>blame</c> and <c>annotate</c> run no external diff, and take
    /// no option to say so.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> NoDiffPrograms { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["diff"] = ["--no-ext-diff", "--no-textconv"],
        ["log"] = ["--no-ext-diff", "--no-textconv"],
        ["show"] = ["--no-ext-diff", "--no-textconv"],
        ["blame"] = ["--no-textconv"],
        ["annotate"] = ["--no-textconv"],
    };

    /// <summary>
    /// The question that lists the name of every filter setting the configuration git reads holds, NUL after each:
    /// <c>filter.&lt;driver&gt;.&lt;setting&gt;</c>, each driver's name as it was written (<see cref="FilterDrivers"/>).
    /// </summary>
    public static IReadOnlyList<string> ConfiguredFilters { get; } = ["config", "-z", "--name-only", "--get-regexp", @"^filter\."];

    /// <summary>
    /// Each filter driver <paramref name="answer"/> - git's answer to <see cref="ConfiguredFilters"/> - names, once, in the
    /// order it first names it: the part of each setting's name between <c>filter.</c> and the setting's own, a dot it
    /// holds among it, read in one pass.
    /// </summary>
    /// <param name="answer">What git answered.</param>
    public static IReadOnlyList<string> FilterDrivers(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        var drivers = new List<string>();
        var met = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in answer.Split('\0'))
        {
            var (from, to) = (name.IndexOf('.', StringComparison.Ordinal) + 1, name.LastIndexOf('.'));

            if (from > 0 && to > from && met.Add(name[from..to]))
            {
                drivers.Add(name[from..to]);
            }
        }

        return drivers;
    }

    /// <summary>
    /// The settings that keep git from running any of <paramref name="drivers"/> - the programs a repository's attributes, a
    /// file of the tree an agent writes, choose to clean each file into the store as it is compared or added, and to smudge
    /// it out as it is checked out - and from failing where one it requires does not run: each command set empty, which
    /// git reads as none, and none required. Given for every driver the configuration names (<see cref="FilterDrivers"/>),
    /// so no name the attributes give runs anything: one no configuration names runs nothing already. A file one would
    /// convert is then compared, stored and written as its bytes stand.
    /// </summary>
    /// <param name="drivers">The drivers, by their names.</param>
    public static IReadOnlyList<(string Name, string Value)> NoFilters(IEnumerable<string> drivers)
    {
        ArgumentNullException.ThrowIfNull(drivers);

        return [.. drivers.Distinct(StringComparer.Ordinal).SelectMany(driver => new[]
        {
            ($"filter.{driver}.required", "false"),
            ($"filter.{driver}.clean", string.Empty),
            ($"filter.{driver}.smudge", string.Empty),
            ($"filter.{driver}.process", string.Empty),
        })];
    }

    /// <summary>
    /// Sets <paramref name="settings"/> in <paramref name="environment"/> as git reads settings from its environment - the
    /// count (<c>GIT_CONFIG_COUNT</c>) and each name and value in a pair of its own (<c>GIT_CONFIG_KEY_n</c>,
    /// <c>GIT_CONFIG_VALUE_n</c>) - each whole: <c>-c</c>, and <see cref="ParametersVariable"/> as older gits read it, end a
    /// name at its first equals sign, which a filter's name or command may hold. Each outranks every configuration file.
    /// </summary>
    /// <param name="environment">The command's environment, whose inherited settings of this form are gone.</param>
    /// <param name="settings">The settings, each a name and its value.</param>
    internal static void Counted(IDictionary<string, string?> environment, IReadOnlyList<(string Name, string Value)> settings)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(settings);

        environment["GIT_CONFIG_COUNT"] = settings.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        for (var at = 0; at < settings.Count; at++)
        {
            environment[FormattableString.Invariant($"GIT_CONFIG_KEY_{at}")] = settings[at].Name;
            environment[FormattableString.Invariant($"GIT_CONFIG_VALUE_{at}")] = settings[at].Value;
        }
    }

    /// <summary>
    /// The arguments a command of the tool's runs with: <paramref name="arguments"/>, a comparison of a work tree
    /// (<see cref="Comparisons"/>) given <see cref="SubmoduleCommits"/> right after its subcommand where it names none,
    /// and one that hides submodules altogether left as it is; and a command that would run a program the configuration
    /// names to show a change given the options that keep it from running one (<see cref="NoDiffPrograms"/>), each right
    /// after its subcommand where its command line does not hold it already.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="arguments"/> ask a comparison to look into a submodule's work tree, which no command of the tool's
    /// does.
    /// </exception>
    public static IReadOnlyList<string> Arguments(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (GitHooks.SubcommandAt(arguments) is not (>= 0 and var at))
        {
            return arguments;
        }

        var options = arguments.Skip(at + 1).TakeWhile(argument => argument != "--").ToList();
        IReadOnlyList<string> added = NoDiffPrograms.TryGetValue(arguments[at], out var programs)
            ? [.. programs.Where(option => !options.Contains(option, StringComparer.Ordinal))]
            : [];

        if (Comparisons.Contains(arguments[at], StringComparer.Ordinal))
        {
            if (options.FirstOrDefault(argument => argument.StartsWith("--ignore-submodules", StringComparison.Ordinal)) is not { } ignoring)
            {
                added = [SubmoduleCommits, .. added];
            }
            else if (ignoring is not ("--ignore-submodules" or "--ignore-submodules=all" or SubmoduleCommits))
            {
                throw new ArgumentException($"No git of the tool's looks into a submodule's work tree, which '{ignoring}' asks.", nameof(arguments));
            }
        }

        return added.Count == 0 ? arguments : [.. arguments.Take(at + 1), .. added, .. arguments.Skip(at + 1)];
    }

    /// <summary>
    /// Sets in <paramref name="environment"/>, the inherited git variables already cleared, the tool's own settings for the
    /// command <paramref name="arguments"/> run - no file-system monitor, no bare repository it is not named
    /// (<see cref="NoBareDiscovery"/>), no object replaced, and no way of reading every
    /// pathspec the person's environment names (<see cref="PathspecVariables"/>); where <paramref name="hooksRun"/> is
    /// false, no recursion into a submodule, and no hook where the command is no question (<see cref="GitHooks.Off"/>), while a
    /// command that runs the hooks, inside the isolation, runs as the user's configuration says; on Windows, long paths
    /// (<see cref="LongPaths"/>), whether it runs the hooks or not; the untranslated locale but for a command that runs the
    /// hooks or that git runs them for (<see cref="Untranslated"/>) - and the git directories pinned for
    /// <paramref name="directory"/>, where it is the root of a tree an isolated agent works over: its own git directory,
    /// its common one and its work tree.
    /// </summary>
    /// <param name="environment">The command's environment.</param>
    /// <param name="system">The operating system git runs on.</param>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="hooksRun">Whether the command runs the repository's hooks on purpose.</param>
    /// <param name="directory">The directory the command runs in.</param>
    /// <param name="pins">The pins; none where null.</param>
    public static void Apply(IDictionary<string, string?> environment, PlatformId system, IReadOnlyList<string> arguments, bool hooksRun, string directory, GitDirectoryPins? pins)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(arguments);

        IEnumerable<string> settings = hooksRun
            ? [NoMonitor, NoBareDiscovery]
            : [NoMonitor, NoBareDiscovery, NoRecursion, .. GitHooks.Off(system, arguments) is { } off ? [off] : Array.Empty<string>()];

        if (system == PlatformId.Windows)
        {
            settings = [.. settings, LongPaths];
        }

        environment[ParametersVariable] = Quoted(settings);
        environment[NoReplaceVariable] = "1";

        foreach (var name in PathspecVariables)
        {
            environment[name] = null;
        }

        Untranslated(environment, arguments, hooksRun);

        if (pins?.Of(directory) is { } pin)
        {
            environment["GIT_DIR"] = pin.GitDirectory;
            environment["GIT_COMMON_DIR"] = pin.CommonDirectory;
            environment["GIT_WORK_TREE"] = pin.Tree;
        }
    }

    /// <summary>
    /// Adds <paramref name="settings"/> after those <paramref name="environment"/> hands git already
    /// (<see cref="ParametersVariable"/>, as <see cref="Apply"/> set them), so each outranks a configuration as those do.
    /// </summary>
    /// <param name="environment">The command's environment.</param>
    /// <param name="settings">The settings, each <c>key=value</c>.</param>
    internal static void Added(IDictionary<string, string?> environment, IReadOnlyList<string> settings)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(settings);

        environment[ParametersVariable] = environment.TryGetValue(ParametersVariable, out var given) && !string.IsNullOrEmpty(given)
            ? $"{given} {Quoted(settings)}"
            : Quoted(settings);
    }

    /// <summary>
    /// Settings as git itself writes them in <see cref="ParametersVariable"/>: each in single quotes, which hold every other
    /// character as it is.
    /// </summary>
    private static string Quoted(IEnumerable<string> settings) => string.Join(' ', settings.Select(setting => $"'{setting}'"));
}
