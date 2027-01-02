using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The one evaluator of what an agent may do, the same on every client: everything is allowed
/// except the places no agent reaches and the restrictions - which only ever refuse, from every
/// source at once, and never remove one another's.
/// </summary>
/// <remarks>
/// <para>
/// Asked of every action an agent asks for - a read, a search, a write, a page - and answered
/// <see cref="AgentPolicyAnswer.Allow"/> with the input as asked or a denial with the rule and the
/// reason, which the model reads. Where the evaluator cannot decide, it denies: a call this tool
/// cannot decide never runs, so nothing runs while the host that would answer is silent or gone -
/// the client that waits for this answer holds every action behind it.
/// </para>
/// <para>
/// A path is decided as asked and as resolved, each spelled whole first - a tilde or a home's
/// variable read as written, for no shell stands between (a leading <c>~</c> refused before, by
/// <see cref="Runtime.ConfinedPaths"/>), and on Windows a device prefix (<c>\\?\</c>) dropped and a shell's
/// spelling of a drive (<c>/c/x</c>) read as the drive and as the directory it also names, a
/// decision holding for both; a refusal holds it by both names macOS gives what is on its data
/// volume as well (<see cref="RefusingPlaces"/>) - and a refusal's places, and the names its patterns match, are
/// compared by the key no file system's matching is finer than, on every system
/// (<see cref="PathCase.Refusing"/>, <see cref="GlobPattern.Refuses"/>), each spelled whole as the runtime spells a
/// full path - on Windows each short name (<c>HARNES~1</c>) given as the long name it stands for -
/// so no spelling a file system finds the place by reaches past one. What a refusal allows - a writable root, the step's <c>writes</c> -
/// compares as the file system there compares names (<see cref="PathCase.Permitting"/>).
/// </para>
/// <para>
/// Said in help, and true: this is policy, not a sandbox. It decides what a call names, never what
/// a program the leg tools run reads by itself - the repository's own code, which opens files as the
/// user it runs as; what no file tool of an agent reads or writes is the slot itself, in any root.
/// </para>
/// </remarks>
public sealed partial class AgentPolicy
{
    /// <summary>
    /// The rule git's own files are refused by as writes, whatever any switch of the policy
    /// says: a <c>.git</c>, file or directory, at any depth beneath a root and
    /// by any spelling a file system takes for it (<see cref="PathCase.Refusing"/>) - a nested
    /// repository's and a submodule's as well as the root's own.
    /// </summary>
    public const string GitsOwnRule = "Write(**/.git/**)";

    /// <summary>
    /// The files that hold the tool's own policy and what the next launch loads, refused as writes
    /// by the worktree rules: an agent does not edit its own policy or what the next launch loads.
    /// The skills directory's exception - a step whose <c>writes</c> names one skill's own directory
    /// by name - is read where the rule is matched, not written here.
    /// </summary>
    public static IReadOnlyList<string> WorktreePolicyWrites { get; } =
        [".harness-config/config.json", ".harness-config/orchestrators/**", ".harness-config/skills/**", ".harness-config/runner/**", ".claude/settings*.json", ".mcp.json"];

    /// <summary>
    /// The paths Claude Code guards - every directory and file its own list names, and after them the files 2.1.352,
    /// the oldest version this tool takes, and 2.1.354 were seen to guard besides - each as the rule that refuses what it guards: a name, in any letter case, at any depth, the
    /// path itself and everything beneath it. The one owner of that list here: refused on every client, so a role is not
    /// stopped on one where it passes on another. The worktrees beneath a <c>.claude</c>, which Claude Code lets through, are
    /// refused here with the rest of it. Printed by <c>help agent-clients</c> and pinned by a test, so a change
    /// in it is a change someone made.
    /// </summary>
    public static IReadOnlyList<string> ClaudeCodeGuardedPaths { get; } =
        [
            ".git", ".vscode", ".idea", ".claude", ".husky", ".cargo", ".devcontainer", ".yarn", ".mvn", "**/.config/git",
            ".gitconfig", ".gitmodules",
            ".bashrc", ".bash_profile", ".zshrc", ".zprofile", ".profile", ".zshenv", ".zlogin", ".zlogout",
            ".bash_login", ".bash_aliases", ".bash_logout", ".envrc", ".ripgreprc", ".mcp.json", ".claude.json",
            ".npmrc", ".yarnrc", ".yarnrc.yml", ".pnp.cjs", ".pnp.loader.mjs", ".pnp.js", ".pnp.data.json", ".pnpmfile.cjs",
            "bunfig.toml", ".bunfig.toml", ".bazelrc", ".bazelversion", ".bazeliskrc",
            ".pre-commit-config.yaml", "lefthook.yml", ".lefthook.yml", "lefthook.yaml", ".lefthook.yaml",
            "gradle-wrapper.properties", "maven-wrapper.properties", ".devcontainer.json", "pyrightconfig.json",
            ".pre-commit-config.yml", "prek.toml", ".pnpmfile.mjs",
            "lefthook.toml", "lefthook.json", "lefthook.jsonc", ".lefthook.toml", ".lefthook.json", ".lefthook.jsonc",
            "lefthook-local.yml", "lefthook-local.yaml", "lefthook-local.toml", "lefthook-local.json", "lefthook-local.jsonc",
            ".lefthook-local.yml", ".lefthook-local.yaml", ".lefthook-local.toml", ".lefthook-local.json", ".lefthook-local.jsonc",
        ];

    /// <summary>
    /// The protected paths this tool adds to Claude Code's (<see cref="ClaudeCodeGuardedPaths"/>), which its list lacks:
    /// what signs a person in over ssh, a shell's start, and the package managers' manifests and lock files.
    /// </summary>
    public static IReadOnlyList<string> OwnProtectedPaths { get; } =
        [
            ".ssh/**", ".config/fish/config.fish",
            "package.json", "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb",
            "Cargo.toml", "Cargo.lock", "go.mod", "go.sum", "pom.xml", "requirements.txt", "pyproject.toml",
            "Gemfile", "Gemfile.lock", "composer.json", "composer.lock",
        ];

    /// <summary>
    /// The protected paths, as rules: those Claude Code guards, then this tool's own, the same whatever version of Claude
    /// Code runs, refused on every client. <c>agentPolicy.protectedPaths: false</c> takes this tool's refusal away;
    /// Claude Code's own guard stays Claude Code's.
    /// </summary>
    public static IReadOnlyList<string> ProtectedPathRules { get; } = [.. ClaudeCodeGuardedPaths, .. OwnProtectedPaths];

    /// <summary>What a refusal says of a protected path Claude Code guards (<see cref="ClaudeCodeGuardedPaths"/>).</summary>
    private const string ByClaudeCode = "one Claude Code guards, refused on every client, so a role is not stopped on one where it passes on another";

    /// <summary>What a refusal says of a protected path only this tool guards (<see cref="OwnProtectedPaths"/>).</summary>
    private const string ByThisTool = "one this tool guards besides those Claude Code does, refused on every client";

    private readonly IFileSystem _fileSystem;
    private readonly IHostPlatform _platform;
    private readonly AgentPolicyGround _ground;
    private readonly IReadOnlyList<string> _readRoots;
    private readonly IReadOnlyList<string> _writableRoots;
    private readonly IReadOnlyList<(string Directory, bool Mended)> _submodules;
    private readonly IReadOnlyList<string> _refusalReadRoots;
    private readonly IReadOnlyList<string> _allRoots;
    /// <summary>The places no action reaches, as they were as the policy was made (<see cref="Reached"/>).</summary>
    private readonly Unreaching _start;
    private readonly Isolation.UnplacedPlace? _unplaced;
    private readonly IReadOnlyList<string> _state;

    /// <summary>The tool's own state, weighed as a check that refuses weighs a path (<see cref="RefusingPlaces"/>).</summary>
    private readonly RefusingPlaces _stateWeighed;
    private readonly IReadOnlyList<(AgentRule Rule, AgentRestriction Declared)> _rules;
    private readonly IReadOnlyList<string> _webDomains;
    private readonly IReadOnlyList<(GlobPattern Pattern, string Text)> _writes;
    private readonly IReadOnlyList<(GlobPattern Pattern, string Text)> _worktreePolicyWrites;
    private readonly IReadOnlyList<(GlobPattern Pattern, string Text)> _protectedPaths;
    private readonly string _workingRoot;
    private readonly string? _reporterRoot;
    private readonly string? _resolvedReporterRoot;
    private readonly IReadOnlyList<string> _gitTrees;
    private readonly IReadOnlyList<string> _namedElsewhere;
    private readonly Dictionary<string, StringComparison> _permits;

    /// <summary>
    /// Reads the ground once: its roots and the places no action reaches resolved, its restrictions
    /// parsed - a restriction that does not read refuses the agent the policy is for, where it is
    /// built, not the action that first met it, and so does a root or a place that cannot be
    /// resolved.
    /// </summary>
    /// <param name="fileSystem">Resolves the links, and says how each root compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="ground">The ground.</param>
    public AgentPolicy(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground)
        : this(fileSystem, platform, ground, new PathCase.Asking(fileSystem))
    {
    }

    /// <summary>As the policy of the ground alone, asking how each root compares names through <paramref name="asking"/>, so a directory another part of one decision asked is not asked again.</summary>
    internal AgentPolicy(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground, PathCase.Asking asking)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(ground);

        _fileSystem = fileSystem;
        _platform = platform;
        _ground = ground;
        _readRoots = Resolve([ground.WorkingDirectory, .. ground.ReadRoots]);
        _writableRoots = Resolve(ground.WritableRoots);

        // The innermost first, so what is asked beneath one inside another is answered by that one.
        _submodules = [.. Resolve(ground.Submodules).Select(directory => (directory, false)).Concat(Resolve(ground.MendedSubmodules).Select(directory => (directory, true))).OrderByDescending(one => one.Item1.Length)];

        // The places a refusal names, one of each key, as every path asked is compared (PathCase.Refusing).
        _refusalReadRoots = [.. _readRoots.Concat(Resolve(ground.RuleRoots)).DistinctBy(PathCase.Refusing)];
        // Every root by its own spelling: a refusal beneath one compares by the key, and a check that lets something
        // through compares as the root's volume does (Permits).
        _allRoots = Resolve(ground.Roots(StringComparison.Ordinal));
        IReadOnlyList<Unreachable> unreachable =
        [
            Kind([.. ground.SlotDirectories, .. ground.TreeSlots], Resolved, SlotsRule, IsASlot),
            Kind(ground.Hidden.ClaudeCodeDirectories, Resolved, "the Claude Code directories", "lies in a Claude Code directory this run reads"),
            Kind([.. ground.Hidden.CredentialPlaces.Select(place => place.Path)], Resolved, "the user's credentials", "lies in a place the user keeps credentials in"),
            Kind([.. ground.Hidden.WindowsUser.Places.Select(place => place.Path)], ResolvedOrSpelt, "the Windows user's credentials", "lies in a place the Windows machine's user keeps credentials in"),
        ];

        // A place the user keeps credentials in, or a Claude Code directory, that no reader can tell is never resolved: it
        // holds back every path instead, as none could be told to lie outside it.
        _unplaced = ground.Hidden.Refusing;
        _state = Resolve(ground.StateDirectories);
        _stateWeighed = RefusingPlaces.Of(_state);
        _rules = [.. ground.Restrictions.Select(declared => (AgentRule.Parse(declared.Text), declared))];

        // A domain is held as the configuration's check reads it: trimmed, its root dot gone, as a
        // host is.
        _webDomains = [.. (ground.WebDomains ?? []).Select(domain => domain.Trim().TrimEnd('.'))];
        // The step's writes are a list of its tree's own paths - a work item's owned paths flow into them - so each is
        // read from the worktree's root, as the plan's check read it: a path names a directory's contents only where the
        // run's start tree holds that directory, the one tree the check, the holds and the folds ask too. A step that has
        // them writes its scratch besides, which no fold takes.
        _writes = ground.Writes is { } writes
            ? ground.WritesTree is { } tree
                ? [.. writes.Concat(writes.Count > 0 ? [AgentScratch.Pattern] : []).Select(pattern => (tree.ForWriting(pattern), pattern))]
                : throw new ArgumentException("the ground names writes and no tree they are read against", nameof(ground))
            : [];
        _worktreePolicyWrites = [.. WorktreePolicyWrites.Select(pattern => (GlobPattern.Parse(pattern), pattern))];
        _protectedPaths = [.. ProtectedPathRules.Select(pattern => (GlobPattern.Parse(pattern), pattern))];
        _workingRoot = Resolved(Whole(ground.WorkingDirectory));

        // The reporter's root as it was given, and where it resolves: a path asked is asked by one of
        // its names, and lands where the other says.
        _reporterRoot = ground.ReporterRoot is { } root ? Whole(Plain(root, ground.WorkingDirectory)) : null;
        _resolvedReporterRoot = ground.ReporterRoot is { } given ? Resolved(Whole(given)) : null;

        // How a check that lets a path through compares it beneath each root: as each directory that looks up a name of the
        // root, and the root itself, says, per volume and per directory - on a case-sensitive volume of macOS two spellings
        // are two places, which the system's rule takes for one - and exactly where one cannot say, so no spelling of another
        // place passes.
        _permits = _allRoots.Concat(_writableRoots).Append(_workingRoot).Concat(new[] { _reporterRoot, _resolvedReporterRoot }.OfType<string>())
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(place => place, asking.Permitting, StringComparer.Ordinal);

        // The record of the step's start names its paths relative to the worktree it was taken of, which is where the
        // agent works: read against any other tree, its paths would name other places. What it holds lets a delete
        // through, so the two are one place only as the worktree's file system takes them for one (Permits), never by the
        // key a refusal compares by, under which a record of another tree would stand.
        if (ground.StepStart is { } start && !PathContainment.AreSame(Resolved(Whole(start.Worktree)), _workingRoot, Permits(_workingRoot)))
        {
            throw new ArgumentException($"the record of the step's start is of '{start.Worktree}', and the agent works in '{ground.WorkingDirectory}'", nameof(ground));
        }

        // Every tree whose git's own files no write reaches: the agent's roots, and the trees it touches beyond them, each
        // spelling once - its names are what a short name may stand for (Unreaching.Names).
        _gitTrees = [.. _allRoots.Concat(Resolve(ground.Trees ?? [])).Distinct(StringComparer.Ordinal)];

        // Every name a guard holds - each segment of a place no agent reaches and of git's own directory of each tree,
        // and each literal segment of a path rule - which a short name may stand for on Windows: each spelling once, for a
        // short name is made of a spelling, and two spellings of one key may shorten apart.
        _namedElsewhere = [.. _state.Concat(_gitTrees.Select(tree => Path.Combine(tree, ".git")))
            .Concat(_rules.Where(pair => pair.Rule.Verb is AgentRuleVerb.Read or AgentRuleVerb.Write).Select(pair => pair.Rule.Pattern))
            .Concat(_protectedPaths.Select(pair => pair.Text))
            .Concat(_worktreePolicyWrites.Select(pair => pair.Text))];
        _start = new Unreaching(this, unreachable);

        Unreachable Kind(IEnumerable<string> places, Func<string, string> resolved, string rule, string what)
        {
            IReadOnlyList<string> given = [.. places.Select(Whole)];

            return new Unreachable([.. given.Select(resolved).Distinct(StringComparer.Ordinal)], rule, what) { Given = given };
        }
    }

    /// <summary>
    /// The places no action reaches, as the call of a tool being answered finds them (<see cref="AgentPolicyCall"/>): a link at one,
    /// or on its way, may lead elsewhere since the policy was made. As they were then where none is being answered.
    /// </summary>
    private Unreaching Reached => AgentPolicyCall.Current?.Of(this, AsTheyStand) ?? _start;

    /// <summary>
    /// Each of those places where it leads now, the walk made once for all of them; by its own name alone where that cannot be
    /// followed, for no path can be followed through it either, or where it came to hold a root of the agent's, which is refused
    /// as it starts and would else refuse it every path from then on.
    /// </summary>
    private Unreaching AsTheyStand()
    {
        // Asked while the work's own view of the machine may be held, to which no hidden place is there: looked at outside it.
        using var whole = Execution.PhaseIsolation.Leave();
        var ways = new Isolation.HiddenWays(_fileSystem);
        IReadOnlyList<Unreachable> now = [.. _start.Kinds.Select(kind => kind with { Places = [.. kind.Given.Select(place => Stands(kind, place)).Distinct(StringComparer.Ordinal)] })];

        return now.Zip(_start.Kinds).All(kinds => kinds.First.Places.SequenceEqual(kinds.Second.Places, StringComparer.Ordinal)) ? _start : new Unreaching(this, now);

        string Stands(Unreachable kind, string place)
        {
            var way = ways.Of(place);

            if ((way.Round ?? way.Why) is not null || way.Real == place)
            {
                return place;
            }

            var real = Plain(way.Real, _ground.WorkingDirectory);

            return !kind.Places.Contains(real, StringComparer.Ordinal) && _allRoots.Append(_workingRoot).Any(root => string.Equals(root, real, PathCase.Compared) || PathContainment.IsBelow(real, root, PathCase.Compared)) ? place : real;
        }
    }

    /// <summary>
    /// The answer where the tool itself runs elevated (as root or an administrator): no agent starts
    /// while it does, whatever the configuration says, for every rule here assumes a user's powers.
    /// </summary>
    public static AgentPolicyAnswer RefusedWhileElevated()
        => new AgentPolicyAnswer.Denied(
            "running elevated",
            AgentPolicySource.Builtin,
            "this tool itself is running elevated, as root or an administrator: no agent starts while it does");

    /// <summary>
    /// Every problem the configuration's <c>agentPolicy</c> section holds, said with each rule's own
    /// words: a rule that loads is a rule this tool reads.
    /// </summary>
    /// <param name="config">The configuration, as it was read.</param>
    public static IReadOnlyList<string> RuleProblems(HarnessConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return
        [
            .. (config.AgentPolicy?.Restrictions ?? []).Select((rule, at) => AgentRule.Problem(rule) is { } problem
                ? $"agentPolicy.restrictions[{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}] {problem}"
                : null)
                .OfType<string>(),
            .. (config.AgentPolicy?.WebDomains ?? []).Select((domain, at) => AgentRule.DomainProblem(domain) is { } wrong
                ? $"agentPolicy.webDomains[{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}] {wrong}"
                : null)
                .OfType<string>(),
            .. config.AgentPolicy?.WebDomains is { Count: 0 }
                ? (IReadOnlyList<string>)["agentPolicy.webDomains is given empty: leave the key out to allow any address, or name the domains an agent may reach"]
                : [],
            .. AgentChildEnvironment.Problems(
                config.AgentPolicy,
                AgentProviders.Resolve(config).Providers?.Appointed().Select(key => key.Name).ToList() ?? []),
            .. Isolation.AgentIsolationMode.Problem(config.AgentPolicy) is { } isolation ? (IReadOnlyList<string>)[isolation] : [],
            .. Isolation.UserCredentials.Problems(config.AgentPolicy),
        ];
    }

    /// <summary>
    /// Whether an address an agent would ask the web for may be asked: no web at all where the step
    /// has none, then each <c>Web(...)</c> rule against the address's host, then
    /// <c>agentPolicy.webDomains</c>. A page, a redirect and a result a search gives are each decided
    /// here, one address at a time.
    /// </summary>
    /// <param name="address">The address as the agent's tool asks it.</param>
    public AgentPolicyAnswer Web(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        try
        {
            return WebDecided(address, domains: true, agentRules: true);
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Undecided(address, exception);
        }
    }

    /// <summary>
    /// Whether an address a search's source asks for this step may be asked - its endpoint, a lookup, the site of a sitemap
    /// source's index, each redirect of them: no web where the step has none, then each <c>Web(...)</c> rule against the
    /// address's host. <c>agentPolicy.webDomains</c>, the list of the pages an agent may read, does not hold one back: the
    /// source is the configuration's, asked by the harness, and the results it gives are held to the list.
    /// </summary>
    /// <param name="address">The address the source asks.</param>
    public AgentPolicyAnswer WebSource(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        try
        {
            return WebDecided(address, domains: false, agentRules: true);
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Undecided(address, exception);
        }
    }

    /// <summary>
    /// Whether a page a sitemap source's index reads may be asked, and each redirect of it: no web where the step that
    /// began the fill has none, then each <c>Web(...)</c> rule of the configuration's - the run's, which every step of it
    /// holds - against the address's host; never an agent's own list, nor <c>webDomains</c>. The index is the repository's,
    /// filled for every run that searches it long after the step that began it, so no one step's rules stop it short: a
    /// step searches only the index of a site its own rules let it ask (<see cref="WebSource"/>).
    /// </summary>
    /// <param name="address">The address the fill asks.</param>
    public AgentPolicyAnswer WebFill(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        try
        {
            return WebDecided(address, domains: false, agentRules: false);
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Undecided(address, exception);
        }
    }

    /// <summary>
    /// Whether a path an agent would read may be read: a credential slot, a Claude Code directory
    /// and a place the user keeps credentials in never, a <c>Read</c> rule where one matches;
    /// everything else is allowed, for reading is what an agent is for.
    /// </summary>
    /// <param name="path">The path as the agent's tool asks it, relative to its working directory or absolute.</param>
    public AgentPolicyAnswer Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Decide(path, ReadMatchers, ReadDecision);
    }

    /// <summary>
    /// Whether a path an agent would write may be written: a credential slot, a Claude Code
    /// directory and a place the user keeps credentials in never, a path under no writable root
    /// never, a <c>Write</c> rule where one matches.
    /// </summary>
    /// <param name="path">The path as the agent's tool asks it, relative to its working directory or absolute.</param>
    public AgentPolicyAnswer Write(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Decide(path, WriteMatchers, (asked, resolved) => WriteDecision(asked, resolved, untracked: null));
    }

    /// <summary>
    /// What a refusal of a delete outside the step's <c>writes</c> says a step may take back there - the rule
    /// <see cref="Delete"/> holds, said in the denial's own words so the agent reading it knows what it may delete.
    /// </summary>
    public const string OwnMakingSaid = "outside them a step takes back only what it made itself - a path of its worktree git does not track that was not there when the step's run began";

    /// <summary>
    /// Whether a path an agent would take away - a file deleted, a directory deleted with what it holds, the source of a
    /// move - may be: as a write of it is (<see cref="Write"/>), save that the step's <c>writes</c> hold back no path the
    /// step made itself - one of its worktree git does not track (<paramref name="untracked"/>) that its worktree did not
    /// hold, nor hold anything beneath, as the step's run began (<see cref="AgentPolicyGround.StepStart"/>): what the step
    /// made - its leg tools' runs among it, which may write anywhere in its worktree - it may take back. Every other refusal of a write holds
    /// a delete as it holds the write - the places no action reaches, git's own files, the tool's state and policy, the
    /// protected paths, the writable roots and every <c>Write</c> rule - and so do the step's writes for a ground that holds
    /// no record of the step's start, and for a path the record holds or git tracks or ignores. A write that would replace
    /// such a path is no taking back: it leaves a path standing outside the writes, and stays narrowed.
    /// </summary>
    /// <param name="path">The path as the agent's tool asks it, relative to its working directory or absolute.</param>
    /// <param name="untracked">
    /// Whether git tracks nothing at the path as the caller asked git just before: a file git lists untracked - never one
    /// it tracks or ignores - or a directory, every path of which the caller takes away and decides as a delete of its own,
    /// for git records no directory and a directory holds only what the step made where each path in it is that.
    /// </param>
    public AgentPolicyAnswer Delete(string path, bool untracked)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Decide(path, WriteMatchers, (asked, resolved) => WriteDecision(asked, resolved, untracked));
    }

    /// <summary>
    /// The path of <paramref name="path"/> beneath <paramref name="root"/>, each of this system's separators written
    /// <c>/</c> (<see cref="PathContainment.Forward"/>) - a <c>\</c> on Linux and macOS the character of a name it is;
    /// null where it is not beneath it, and for the root itself, which no pattern of a path beneath
    /// it names.
    /// </summary>
    /// <param name="root">The directory.</param>
    /// <param name="path">The path.</param>
    /// <param name="comparison">How the two compare.</param>
    internal static string? Beneath(string root, string path, StringComparison comparison)
    {
        var whole = Whole(root);
        var candidate = Whole(path);

        if (!PathContainment.IsStrictlyInside(whole, candidate, comparison))
        {
            return null;
        }

        return PathContainment.Forward(candidate[whole.Length..].TrimStart(PathContainment.Separators));
    }

    /// <summary>
    /// <see cref="Beneath"/> as a check that refuses reads it within a decision: the path beneath the root where the key a
    /// refusal compares by finds it there (<see cref="PathCase.RefusingBeneath"/>), as the path spells it, its separators
    /// written <c>/</c> as <see cref="Beneath"/> writes them - by each name of the path, so by both names macOS gives what
    /// is on its data volume (<see cref="RefusingPlaces.Names"/>), each found once: none where neither is beneath it, and
    /// two where the root is at or above the volume's name and each is. Each path's whole is made as the runtime makes
    /// one, on Windows each short name along it given as its long name, a read of the disk, kept for the decision, so a path
    /// asked of each rule and root is made whole once, however many ask.
    /// </summary>
    private IEnumerable<string> RefusingBeneathOf(string root, string path)
        => RefusingPlaces.Names(WholeOf(path))
            .Select(name => PathCase.RefusingBeneath(WholeOf(root), name))
            .OfType<string>()
            .Select(beneath => PathContainment.Forward(beneath.TrimStart(PathContainment.Separators)))
            .Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="path"/> is <paramref name="place"/> itself or lies beneath it as a check that refuses finds
    /// it (<see cref="PathCase.RefusingAtOrBelow"/>), asked of the wholes this decision made.
    /// </summary>
    private bool RefusingAtOrBelowOf(string place, string path)
        => PathCase.RefusingAtOrBelow(PathCase.Refusing(WholeOf(place)), PathCase.Refusing(WholeOf(path)));

    /// <summary>
    /// Whether <paramref name="candidate"/> is <paramref name="root"/> itself or lies beneath it as a check that lets
    /// something through compares them, as <see cref="PathContainment.IsInsideOrSame"/> decides it, asked of the wholes
    /// this decision made (<see cref="WholeOf"/>) so neither is read on the disk again.
    /// </summary>
    private bool InsideOrSameOf(string root, string candidate, StringComparison comparison)
        => string.Equals(WholeOf(root), WholeOf(candidate), comparison) || PathContainment.IsBelow(WholeOf(root), WholeOf(candidate), comparison);

    /// <summary><paramref name="path"/> made whole (<see cref="Whole"/>), kept for the decision being made: one disk, read once a path.</summary>
    private string WholeOf(string path)
    {
        var wholes = _wholes.Value;

        if (wholes is not null && wholes.TryGetValue(path, out var whole))
        {
            return whole;
        }

        // A path already spelled as the runtime spells one, beneath a directory this decision found nothing at, is its own
        // whole: no short name below a directory that is not on the disk expands, so the runtime's reading of it changes
        // nothing. Each directory along it is asked of the disk once a decision (KindAt), shared by every path through it.
        var made = wholes is not null && SpelledWhole(path) ? path : Whole(path);

        wholes?.Add(path, made);

        return made;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is its own whole (<see cref="Whole"/>): already spelled as the runtime spells one -
    /// rooted, each separator single, no segment <c>.</c> or <c>..</c> or empty, none at its end - no short name along the
    /// part of it that is on the disk (no <c>~</c> before the first directory this decision found nothing at), and nothing
    /// at some directory along it (<see cref="KindAt"/>), so no segment the runtime would expand or fold stands in it.
    /// </summary>
    private bool SpelledWhole(string path)
    {
        if (NamesFromRoot(path) is not { } names)
        {
            return false;
        }

        foreach (var (at, end) in names)
        {
            var segment = path[at..end];

            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }

            var kind = KindAt(path[..end]);

            // Nothing at the segment: no name it may shorten to, and none beneath it either.
            if (kind is PathKind.None)
            {
                return true;
            }

            // A short name the disk holds: only the runtime's own reading of the path says the name it expands to.
            if (segment.Contains('~'))
            {
                return false;
            }

            // Nothing below a file: no name beneath it is found to expand.
            if (kind is PathKind.File)
            {
                return true;
            }
        }

        // Every directory along it on the disk: the runtime may still expand a short name at any of them.
        return false;
    }

    /// <summary>
    /// Each path made whole this decision, by its spelling: the short names a whole expands are the disk's, read once a
    /// path a decision. Held per decision by the decision's own asynchronous flow, for the calls of a turn are decided
    /// at once, each its own decision: as a field of the policy itself they would be one dictionary shared by decisions
    /// running together.
    /// </summary>
    private readonly AsyncLocal<Dictionary<string, string>?> _wholes = new();

    /// <summary>A read, decided: a place no action reaches never (<see cref="Unreached"/>), then the reporter's one root, then the <c>Read</c> rules on the path as asked and as resolved.</summary>
    private AgentPolicyAnswer ReadDecision(string asked, string resolved)
    {
        if (Unreached(asked, resolved) is { } unreached)
        {
            return unreached;
        }

        if (OutsideReporterRoot(asked, resolved) is { } outside)
        {
            return outside;
        }

        return Matched(AgentRuleVerb.Read, asked, resolved);
    }

    /// <summary>
    /// A write, decided: a place no action reaches never (<see cref="Unreached"/>), then the worktree rules, protected paths
    /// and the tool's own state, then the worktree's submodules, then the step's <c>writes</c> - which a delete of what the step made itself passes
    /// (<see cref="Delete"/>) - the writable roots and the <c>Write</c> rules.
    /// </summary>
    /// <param name="asked">The path as asked, spelled whole.</param>
    /// <param name="resolved">Where it resolves.</param>
    /// <param name="untracked">For a delete, whether git tracks nothing at the path (<see cref="Delete"/>); null for a write.</param>
    private AgentPolicyAnswer WriteDecision(string asked, string resolved, bool? untracked)
    {
        if (Unreached(asked, resolved) is { } unreached)
        {
            return unreached;
        }

        if (_reporterRoot is not null)
        {
            return new AgentPolicyAnswer.Denied(
                "the reporter's reads",
                AgentPolicySource.Builtin,
                "this agent reads and nothing else: it is the run's reporter, offered the tools that read and no other");
        }

        if (BuiltinWriteRefusal(asked, resolved) is { } refused)
        {
            return refused;
        }

        // Asked of each spelling, as either may lie in one: refused where any does that its work does not change.
        if (new[] { resolved, asked }.Select(form => _submodules.FirstOrDefault(submodule => RefusingAtOrBelowOf(submodule.Directory, form))).FirstOrDefault(met => met is { Directory: not null, Mended: false }).Directory is { } within)
        {
            return new AgentPolicyAnswer.Denied(
                "the submodules",
                AgentPolicySource.Builtin,
                $"'{resolved}' is in the submodule '{within}' of your worktree, a repository of its own that no fold takes a change of: read it and build with it, and say in your answer what would have to change there");
        }

        if (InAnotherCheckout(resolved) is { } another)
        {
            return another;
        }

        if (OutsideStepWrites(asked, resolved, untracked) is { } outside)
        {
            return outside;
        }

        if (!_writableRoots.Any(root => InsideOrSameOf(root, resolved, Permits(root))))
        {
            return new AgentPolicyAnswer.Denied(
                "the writable roots",
                AgentPolicySource.Builtin,
                $"'{resolved}' is outside the writable roots of this agent: {string.Join(", ", _writableRoots)}");
        }

        return Matched(AgentRuleVerb.Write, asked, resolved);
    }

    /// <summary>The rule that keeps an agent out of a checkout in the person's tree that is not that tree's (<see cref="AgentPolicyGround.PersonsTree"/>).</summary>
    public const string OtherCheckoutsRule = "the checkouts in the main tree";

    /// <summary>
    /// The refusal of a write below a directory of the person's own tree that holds a <c>.git</c> of its own
    /// (<see cref="Git.NestedRepository.Above"/>), but where it is a submodule the tree records or a checkout the person named
    /// (<see cref="AgentPersonsTree.Editable"/>); null for any other place, and where the agent writes no person's tree. Asked
    /// of where the path leads, which is what is written, and of the disk as it stands at each write.
    /// </summary>
    private AgentPolicyAnswer.Denied? InAnotherCheckout(string resolved)
    {
        if (_ground.PersonsTree is not { } person)
        {
            return null;
        }

        foreach (var root in Resolve([person.Root]))
        {
            foreach (var relative in RefusingBeneathOf(root, resolved))
            {
                // The innermost of those let through that the path lies in, spelt as the path spells it.
                var let = person.Editable
                    .Where(one => InsideOrSameOf(In(root, one), In(root, relative), Permits(root)))
                    .MaxBy(one => one.Length);
                var spelt = let is null ? null : string.Join('/', relative.Split('/').Take(let.Count(letter => letter == '/') + 1));

                if (Git.NestedRepository.Above(_fileSystem, root, relative, spelt) is { } checkout)
                {
                    return new AgentPolicyAnswer.Denied(
                        OtherCheckoutsRule,
                        AgentPolicySource.Builtin,
                        $"'{resolved}' lies in '{checkout}', which holds a .git of its own in the main tree - another repository, or another worktree - and a side-task edits none the person has not named: "
                            + $"say so in your answer; the person allows it with 'dssharness {SideTasks.SideTaskService.RunCommand} --resume <task> {SideTasks.SideTaskService.EditCheckoutOption} {checkout}'");
                }
            }
        }

        return null;

        // As this system parts names: the two are compared by their text.
        static string In(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// The built-in write refusals: git's own files and the tool's own state (<see cref="KeptWriteRefusal"/>), then the
    /// tool's policy under the worktree rules and the protected paths under their own switch.
    /// </summary>
    private AgentPolicyAnswer.Denied? BuiltinWriteRefusal(string asked, string resolved)
    {
        if (KeptWriteRefusal(asked, resolved) is { } kept)
        {
            return kept;
        }

        foreach (var root in _allRoots)
        {
            foreach (var form in new[] { asked, resolved })
            {
                foreach (var relative in RefusingBeneathOf(root, form))
                {
                    if (_ground.WorktreeRules)
                    {
                        foreach (var (pattern, policyText) in _worktreePolicyWrites)
                        {
                            if (pattern.Refuses(relative) && !SkillsException(relative, Permits(root)))
                            {
                                return new AgentPolicyAnswer.Denied(
                                    $"Write({policyText})",
                                    AgentPolicySource.Builtin,
                                    $"'{form}' is denied by Write({policyText}), a worktree rule of this tool: an agent does not edit its own policy or what the next launch loads");
                            }
                        }
                    }

                    if (_ground.ProtectedPaths && _protectedPaths.FirstOrDefault(pair => pair.Pattern.Refuses(relative)) is { Text: { } text })
                    {
                        return new AgentPolicyAnswer.Denied(
                            $"Write({text})",
                            AgentPolicySource.Builtin,
                            $"'{form}' is denied by Write({text}), a protected path: {(ClaudeCodeGuardedPaths.Contains(text, StringComparer.Ordinal) ? ByClaudeCode : ByThisTool)}");
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The write refusals every ground keeps for a file tool's write, whatever the switches say:
    /// git's own files beneath every tree the agent touches - its roots and the main checkout (<see cref="AgentPolicyGround.Trees"/>)
    /// - as a git of the tool's reads their configuration and runs their hooks with the user's rights; and the tool's own state
    /// wherever the ground names it, a place of the agent's own within it excepted: a root of
    /// its own that stands inside the state, as its worktree does inside the worktrees root and its work directory inside
    /// the run's.
    /// </summary>
    private AgentPolicyAnswer.Denied? KeptWriteRefusal(string asked, string resolved)
    {
        foreach (var root in _gitTrees)
        {
            foreach (var form in new[] { asked, resolved })
            {
                // Git's own at any depth, as Claude Code's own guard holds it: a nested repository's or a submodule's .git
                // runs its hooks as surely as the root's. Whatever any switch says: an agent that runs without the isolation
                // under `required` starts nothing it wrote, which holds only while no git of the tool's meets a repository
                // of its making (GitMirrors.InTheWorks): this refusal keeps it from making one with a .git, and every git of
                // the tool's takes a bare one, which needs none, only where its command names it
                // (GitOwnSettings.NoBareDiscovery).
                if (RefusingBeneathOf(root, form).Any(relative => relative.Split('/').Any(IsGit)))
                {
                    return new AgentPolicyAnswer.Denied(
                        GitsOwnRule,
                        AgentPolicySource.Builtin,
                        $"'{form}' is git's own: written by git's verbs and this tool's, never by an agent's file tool, whatever worktreeRules and protectedPaths say");
                }
            }
        }

        // The tool's own state, wherever the ground names it, whatever the switches say: written by its verbs alone.
        // A root of the agent's that stands inside the state is its own place there - its worktree under the worktrees
        // root, its work directory under the run's - and is not refused; state that stands inside a root is, for the root
        // was given for the agent's work, not the tool's records. Asked of the path as it resolves, so no link inside a
        // root reaches the state by its other name; by either name macOS gives what is on its data volume.
        foreach (var form in new[] { asked, resolved })
        {
            if (_stateWeighed.Holding(WholeOf(form)) is not { } state)
            {
                continue;
            }

            if (_allRoots.Any(root => PathContainment.IsInsideOrSame(root, resolved, Permits(root))
                && PathContainment.IsStrictlyInside(state, root, Permits(root))))
            {
                continue;
            }

            return new AgentPolicyAnswer.Denied(
                "the tool's own state",
                AgentPolicySource.Builtin,
                $"'{resolved}' is the tool's own state: written by its verbs alone, never by an agent's - its own place within it alone excepted");
        }

        return null;
    }

    /// <summary>What is at <paramref name="path"/>, as the walk would find it; nothing where that cannot be asked.</summary>
    /// <remarks>What the decision being made found at each path, it keeps (<see cref="_kinds"/>): one decision reads one disk, so a path asked again is given the kind it was found to have.</remarks>
    private PathKind KindAt(string path)
    {
        var kinds = _kinds.Value;

        if (kinds is not null && kinds.TryGetValue(path, out var kind))
        {
            return kind;
        }

        var found = KindOnDisk(path);
        kinds?.Add(path, found);

        return found;
    }

    /// <summary><see cref="KindAt"/> asked of the disk itself.</summary>
    private PathKind KindOnDisk(string path)
    {
        try
        {
            return _fileSystem.KindOf(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return PathKind.None;
        }
    }

    /// <summary>
    /// What the decision being made found at each path it asked, by its spelling: one decision reads one disk, so its
    /// paths' kinds are its own to keep. Null outside a decision, where every ask reads the disk. Held per decision by
    /// the decision's own asynchronous flow, as <see cref="_wholes"/> is.
    /// </summary>
    private readonly AsyncLocal<Dictionary<string, PathKind>?> _kinds = new();

    /// <summary>
    /// Whether the path, as asked or as resolved, falls under the worktree rules' skills directory
    /// through a step whose <c>writes</c> names one skill's own directory by name
    /// (<c>.harness-config/skills/&lt;name&gt;/...</c>): the one thing that opens it, for that skill
    /// alone. A broader pattern that merely covers it - <c>**</c>, <c>.harness-config/**</c>,
    /// <c>.harness-config/skills/**</c> - does not, for who may write a skill is something a person
    /// reads in the definition, not something an output's pattern decides.
    /// </summary>
    private bool SkillsException(string relative, StringComparison comparison)
        => _writes.Any(write
            => PathPatterns.Slashed(write.Text) is var written
                && written.StartsWith(".harness-config/skills/", StringComparison.Ordinal)
                && written.Split('/') is { Length: > 2 } segments
                && segments[2].Length > 0
                && !segments[2].Contains('*', StringComparison.Ordinal)
                && !segments[2].Contains('?', StringComparison.Ordinal)
                && write.Pattern.Matches(relative, comparison));

    /// <summary>
    /// Whether the step's <c>writes</c> names <paramref name="relative"/> - a path relative to its worktree - as the platform
    /// compares names; false where the step names no writes. What a step's context pack seeds the declarations of.
    /// </summary>
    /// <param name="relative">A path relative to the step's worktree, with forward separators.</param>
    public bool StepWrites(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return Covers(relative);
    }

    /// <summary>Whether one of the step's <c>writes</c> patterns names <paramref name="relative"/>, as the worktree's file system compares names (<see cref="Permits"/>).</summary>
    /// <remarks>What git tracks in the scratch is the repository's: it is written only by a step whose own paths name it.</remarks>
    private bool Covers(string relative)
        => _writes.Take(_ground.StepStart?.TracksInScratch(relative) == true ? _ground.Writes!.Count : _writes.Count).Any(write => write.Pattern.Matches(relative, Permits(_workingRoot)));

    /// <summary>
    /// How a check that lets a path through compares it beneath <paramref name="root"/>, one of the ground's: as each
    /// directory that looks up a name of the root, and the root itself, finds it (<see cref="PathCase.Permitting"/>), exactly
    /// where one cannot say - and for a place the ground does not hold.
    /// </summary>
    private StringComparison Permits(string root) => _permits.TryGetValue(root, out var names) ? names : StringComparison.Ordinal;

    /// <summary>
    /// The step's <c>writes</c>, the one source that narrows: where a step has them, a write under
    /// its worktree that matches none of their patterns is denied - and so is a delete, but of what
    /// the step made itself (<see cref="Delete"/>). What a run of a leg tool writes is not seen
    /// here, and is measured where it cannot be missed: at the fold; what it made, the step may take
    /// back.
    /// </summary>
    /// <param name="asked">The path as asked, spelled whole.</param>
    /// <param name="resolved">Where it resolves.</param>
    /// <param name="untracked">For a delete, whether git tracks nothing at the path (<see cref="Delete"/>); null for a write.</param>
    private AgentPolicyAnswer.Denied? OutsideStepWrites(string asked, string resolved, bool? untracked)
    {
        if (_writes.Count == 0)
        {
            return null;
        }

        // Beneath the worktree by any spelling a file system takes for it - its key - and by either name of the data volume's:
        // the narrowing holds for each, and a pattern allows only the spelling it names as the worktree's file system
        // compares (Permits).
        foreach (var relative in new[] { asked, resolved }.SelectMany(form => RefusingBeneathOf(_workingRoot, form)))
        {
            if (Covers(relative))
            {
                continue;
            }

            var said = $"'{resolved}' is outside the paths this step may write: {string.Join(", ", _writes.Select(write => write.Text))}";

            // An entry the reading from the root changed the meaning of says how to write what it meant.
            if (GlobPattern.WrittenFor(_writes, [relative], Permits(_workingRoot)) is { } written)
            {
                said += $"; {written}";
            }

            // A delete of what the step made itself passes, by every spelling of it: a path git does not track that the
            // record of the step's start holds by none of them - which it holds by its key, so no spelling a file
            // system takes for a path that was there makes it one the step made.
            if (untracked is { } taken && _ground.StepStart is { } start)
            {
                if (taken && !start.Holds(relative))
                {
                    continue;
                }

                said += $"; {OwnMakingSaid} - and {(taken ? "this one, or a path in it, was there untracked when the step's run began" : "git tracks this one, or ignores it")}";
            }

            return new AgentPolicyAnswer.Denied("the step's writes", AgentPolicySource.Builtin, said);
        }

        return null;
    }

    /// <summary>Whether the path stands inside the reporter's one root, where this agent is the run's reporter.</summary>
    private AgentPolicyAnswer.Denied? OutsideReporterRoot(string asked, string resolved)
    {
        if (_reporterRoot is not { } root || _resolvedReporterRoot is not { } resolvedRoot)
        {
            return null;
        }

        // Both of its forms must stand inside, each in the root as it is spelled: the path as asked
        // inside the root by either of its names - as given, a link it is reached through kept, or
        // where that resolves - and where it resolves inside where the root resolves, for a link
        // inside the root that resolves outside it is a read of what it points at, which is outside
        // what the reporter may read. Each compared as its root's volume compares names.
        if ((PathContainment.IsInsideOrSame(root, asked, Permits(root)) || PathContainment.IsInsideOrSame(resolvedRoot, asked, Permits(resolvedRoot)))
            && PathContainment.IsInsideOrSame(resolvedRoot, resolved, Permits(resolvedRoot)))
        {
            return null;
        }

        return new AgentPolicyAnswer.Denied(
            "the reporter's reads",
            AgentPolicySource.Builtin,
            $"'{asked}' is outside what this agent may read: {PathContainment.Forward(root)}/**");
    }

    /// <summary>Whether <paramref name="word"/>'s last name is one a Windows may read as its device's, with any extension (<see cref="Runtime.ConfinedPaths.DeviceStem"/>).</summary>
    private static bool IsDevice(string word)
        => Runtime.ConfinedPaths.DeviceStem(Path.GetFileName(SpeltPath.WindowsForward(word.TrimEnd(':', ' ', '.')))) is not null;


    /// <summary>One web request, decided: no web where the step has none, then the <c>Web</c> rules, then <c>webDomains</c> where <paramref name="domains"/>.</summary>
    /// <param name="address">The address as it was named.</param>
    /// <param name="domains">Whether <c>webDomains</c> holds the address: a page's, never a search source's.</param>
    /// <param name="agentRules">Whether an agent's own <c>Web</c> rules hold it beside the configuration's: every request's but an index's fill.</param>
    private AgentPolicyAnswer WebDecided(string address, bool domains, bool agentRules)
    {
        if (_reporterRoot is not null)
        {
            return new AgentPolicyAnswer.Denied(
                "the reporter's reads",
                AgentPolicySource.Builtin,
                "this agent reads and nothing else: it is the run's reporter, offered the tools that read and no other");
        }

        if (!_ground.Web)
        {
            return new AgentPolicyAnswer.Denied(
                "the web capability",
                AgentPolicySource.Builtin,
                $"'{address}' is on the web, and this step has no web");
        }

        var host = HostOf(address);

        foreach (var (rule, declared) in _rules.Where(pair => pair.Rule.Verb is AgentRuleVerb.Web && (agentRules || pair.Declared.Source != AgentPolicySource.Agent)))
        {
            if (rule.MatchesHost(host))
            {
                return DeniedBy(declared, host);
            }
        }

        if (domains && _webDomains.Count > 0 && !_webDomains.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
        {
            return new AgentPolicyAnswer.Denied(
                "agentPolicy.webDomains",
                AgentPolicySource.Config,
                $"'{host}' is outside webDomains of agentPolicy: {string.Join(", ", _webDomains)}");
        }

        return AgentPolicyAnswer.Allow;
    }

    /// <summary>
    /// The host an address names: a URL's own host, whatever its scheme, or the first stretch of a
    /// bare <c>host[:port][/path]</c>, as a fetcher command names it. An address that names no host
    /// at all cannot be decided, so it is denied by the caller that catches.
    /// </summary>
    private static string HostOf(string address)
    {
        var text = address.Trim();

        if (SlashedApart(text))
        {
            throw new ArgumentException($"'{address}' spells the slashes after its scheme as readers of an address read apart, so its host is not one this can name", nameof(address));
        }

        foreach (var candidate in text.Contains("://", StringComparison.Ordinal) ? [text] : new[] { "https://" + text })
        {
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Host.Length > 0)
            {
                // A host spelled beyond ASCII reaches the one IDNA maps it to, which readers map
                // each their own way - a browser's and curl's fold full-width letters and drop a
                // soft hyphen, this tool's .NET, reading without a culture, neither - so the host
                // one of them reaches is not one this can name. Its ASCII form ('xn--') is.
                if (!System.Text.Ascii.IsValid(uri.Host))
                {
                    throw new ArgumentException($"'{address}' spells its host beyond ASCII, which readers of an address map each their own way, so its host is not one this can name: spell it as its xn-- form", nameof(address));
                }

                // A host may be spelled with its root dot ('pastebin.com.'), which is the same
                // host: trimmed here, so a rule written without it meets it.
                return uri.Host.Trim('[', ']').TrimEnd('.');
            }
        }

        throw new ArgumentException($"'{address}' names no host", nameof(address));
    }

    /// <summary>
    /// Whether <paramref name="text"/> spells the slashes after its scheme other than as two and a host after them, where a
    /// reader of addresses finds a host all the same: any scheme followed by a slash or a backslash - <c>http:/\host</c>,
    /// <c>gopher:/host</c>, <c>http:///host</c>, for curl takes the host past one to three slashes whatever the scheme -
    /// and one of <see cref="SlashedSchemes"/> followed by none (<c>https:host</c>). A browser's reader, .NET's and curl's
    /// each skip such slashes their own way, so the host one of them reaches is not the one a reading of the text would
    /// name.
    /// </summary>
    private static bool SlashedApart(string text)
    {
        var colon = text.IndexOf(':', StringComparison.Ordinal);

        if (colon <= 0 || !char.IsAsciiLetter(text[0]) || !text[..colon].All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '.' or '-'))
        {
            return false;
        }

        var rest = text.AsSpan(colon + 1);

        if (rest.Length == 0 || rest[0] is not ('/' or '\\'))
        {
            return SlashedSchemes.Contains(text[..colon], StringComparer.OrdinalIgnoreCase);
        }

        return !(rest.Length > 2 && rest[0] == '/' && rest[1] == '/' && rest[2] is not ('/' or '\\'));
    }

    /// <summary>The schemes whose host a reader of addresses finds even with no slash after them (<c>https:host</c>).</summary>
    public static IReadOnlyList<string> SlashedSchemes { get; } = ["http", "https", "ws", "wss", "ftp"];

    /// <summary>The rule a refusal of a credential slot names.</summary>
    private const string SlotsRule = "the credential slots";

    /// <summary>What a path in a credential slot is, as a refusal says it.</summary>
    private const string IsASlot = "is a credential slot of this tool";

    /// <summary>
    /// Whether the path, as asked or as resolved, lies in a place no action reaches (<see cref="Unreachable"/>) - a
    /// credential slot of this tool, a Claude Code directory, a place the user keeps credentials in: no file tool of an
    /// agent reads or writes one.
    /// </summary>
    private AgentPolicyAnswer.Denied? Unreached(string asked, string resolved)
    {
        foreach (var form in new[] { asked, resolved })
        {
            foreach (var kind in Reached.Kinds)
            {
                if (kind.Weighed.Holding(WholeOf(form)) is not null)
                {
                    return new AgentPolicyAnswer.Denied(kind.Rule, AgentPolicySource.Builtin, $"'{form}' {kind.Is}: no file tool of an agent reads or writes one");
                }
            }

            // Any checkout's, told by the path alone: no list names every one.
            if (HarnessLayout.InASecretSlot(form))
            {
                return new AgentPolicyAnswer.Denied(SlotsRule, AgentPolicySource.Builtin, $"'{form}' {IsASlot}: no file tool of an agent reads or writes one");
            }
        }

        return null;
    }

    /// <summary>
    /// One kind of place no action of any agent reaches, as every refusal of one names it - the one list each such refusal
    /// is read from: the credential slots of this tool, the Claude Code directories, the places the user keeps credentials
    /// in.
    /// </summary>
    /// <param name="Places">Its places, resolved.</param>
    /// <param name="Rule">The rule a refusal names.</param>
    /// <param name="Is">What a path inside one is, as a file tool's refusal says it.</param>
    private sealed record Unreachable(IReadOnlyList<string> Places, string Rule, string Is)
    {
        private readonly Lazy<RefusingPlaces> _weighed = new(() => RefusingPlaces.Of(Places));

        /// <summary>Its places as the ground gives them, whole, no link followed.</summary>
        public IReadOnlyList<string> Given { get; init; } = [];

        /// <summary>Its places, resolved, with <see cref="Weighed"/> made of them.</summary>
        public IReadOnlyList<string> Places
        {
            get;
            init => (field, _weighed) = (value, new(() => RefusingPlaces.Of(value)));
        } = Places;

        /// <summary>
        /// Its places, weighed as a check that refuses weighs a path (<see cref="RefusingPlaces"/>): in any letter case or
        /// Unicode form, and by both names macOS gives what is on its data volume, at every depth.
        /// </summary>
        public RefusingPlaces Weighed => _weighed.Value;
    }

    /// <summary>The places no action reaches at one moment, and what is read of them.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="kinds">The places, by their kind.</param>
    private sealed class Unreaching(AgentPolicy policy, IReadOnlyList<Unreachable> kinds)
    {
        /// <summary>The places, by their kind.</summary>
        public IReadOnlyList<Unreachable> Kinds { get; } = kinds;

        /// <summary>Every name a guard holds, which a short name may stand for on Windows.</summary>
        public IReadOnlyCollection<string> Names { get; } =
        [
            .. kinds.SelectMany(kind => kind.Places).Concat(policy._namedElsewhere)
                .SelectMany(place => place.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
                .Where(name => !name.EndsWith(':') && name.IndexOfAny(['*', '?', '[']) < 0)
                .Distinct(StringComparer.Ordinal),
        ];

        /// <summary>Every place a decision of a path compares it with, by its key (<see cref="Tracked"/>).</summary>
        public IReadOnlyList<RefusingKey>? Tracked { get; set; }
    }

    /// <summary>
    /// The built-in rule every path is refused by while a place the user keeps credentials in, or a Claude Code directory,
    /// is one no reader can tell: whichever it is, no path could be told to lie outside it.
    /// </summary>
    public const string UnplacedRule = "a place no reader can tell";

    /// <summary>
    /// One path decision, made on the path as asked and as resolved, each spelled whole: a
    /// restriction is tried on both, so no path reaches through a link past a rule that was written
    /// for where it lands - and on each place a spelling of it may reach, allowed only where every
    /// one of them is. A path this cannot read, or one blank, is undecided; and every path is refused where a place the user
    /// keeps credentials in, or a Claude Code directory, is one no reader can tell (<see cref="Isolation.HiddenGround.Refusing"/>), in its words and its
    /// remedy, by the rule <see cref="UnplacedRule"/>.
    /// </summary>
    /// <param name="path">The path as the tool asks it.</param>
    /// <param name="matchers">The patterns the decision matches a path by, which tell its readings apart (<see cref="ReadMatchers"/>, <see cref="WriteMatchers"/>).</param>
    /// <param name="decide">The decision of one spelling of the path, asked and resolved.</param>
    private AgentPolicyAnswer Decide(string path, IReadOnlyList<Matcher>? matchers, Func<string, string, AgentPolicyAnswer> decide)
    {
        if (_unplaced is { } unplaced)
        {
            return new AgentPolicyAnswer.Denied(UnplacedRule, AgentPolicySource.Builtin, unplaced.Said());
        }

        // What each path this decision asks resolves to, kept for the decision: one disk, read once a path.
        var outerResolutions = _resolutions.Value;
        _resolutions.Value = [];

        // What each path this decision asks is, kept for the decision as well.
        var outerKinds = _kinds.Value;
        _kinds.Value = [];

        // Each path this decision makes whole, kept for the decision as well.
        var outerWholes = _wholes.Value;
        _wholes.Value = [];

        try
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new ArgumentException("it names no path");
                }

                foreach (var asked in Spelled(path, _ground.WorkingDirectory, matchers: matchers))
                {
                    if (decide(asked, Resolved(asked)).Refusal() is { } denied)
                    {
                        return denied;
                    }
                }

                return AgentPolicyAnswer.Allow;
            }
            catch (Exception exception) when (Undecidable(exception))
            {
                return Undecided(path, exception);
            }
        }
        finally
        {
            _resolutions.Value = outerResolutions;
            _kinds.Value = outerKinds;
            _wholes.Value = outerWholes;
        }
    }

    /// <summary>
    /// Every place <paramref name="path"/> may reach, each spelled whole as the system would reach
    /// it: made absolute against <paramref name="directory"/> as <see cref="Plain"/> makes one - a
    /// tilde or a home's variable at its start read as written, for no shell stands between to expand
    /// one: a file tool's path that begins with a tilde is refused before the policy is asked
    /// (<see cref="Runtime.ConfinedPaths"/>), and every other asker hands a whole path. On Windows a
    /// shell's spelling of a drive - <c>/c/x</c> as Git Bash spells <c>C:\x</c>, <c>/cygdrive/c/x</c>,
    /// <c>/mnt/c/x</c> - reaches the drive in the shell that spells it so and <c>\c\x</c> on the
    /// current drive in one that does not: both places are given, the drive's first, and a refusal
    /// holds where it holds for either. On Windows a segment spelled as a short name the system gave no
    /// long name - its path is not there when this reads it, and the place may be made after the path
    /// is read - is read as each name of a guarded place it could shorten as well
    /// (<see cref="WindowsNames.Lengthened"/>). The path is read as asked, never trimmed: a name may begin or end in white
    /// space, which the system keeps - but a trailing space Windows reads away, as <see cref="Plain"/> reads it - so a path
    /// trimmed would be decided as a place other than the one written.
    /// </summary>
    /// <param name="path">The path, as a file tool asks it.</param>
    /// <param name="directory">Where it is read from.</param>
    /// <param name="matchers">The patterns the decision asking matches a path by, each of which tells two readings apart (<see cref="Lengthenings"/>); null where none does.</param>
    private IReadOnlyList<string> Spelled(string path, string directory, IReadOnlyList<Matcher>? matchers = null)
    {
        IReadOnlyList<string> readings = OnWindows && PlatformPaths.WindowsDriveOfAMount(path) is { } drive ? [drive, path] : [path];

        // A short name the system gave no long one - its path is not there yet - may be any guarded name it could shorten:
        // read one of each way its readings stand to the decisions (Lengthenings), never every one of them.
        return [.. readings.Select(reading => Plain(reading, directory))
            .SelectMany(whole => OnWindows ? Lengthenings(whole, matchers) : [whole])
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// <paramref name="path"/> made absolute against <paramref name="directory"/> as the runtime makes
    /// it - on Windows each segment read as Windows reads it, its trailing dots and spaces and an NTFS
    /// stream's or attribute's suffix gone (<see cref="WindowsNames.Trimmed"/>), and each short name along
    /// it given as its long name, as far as it exists - and on
    /// Windows with no device prefix left (<see cref="Undeviced"/>): dropped from the text, and from
    /// what the runtime makes of it, which turns a prefix spelled with mixed separators
    /// (<c>\/?/C:/x</c>) into one of its own (<c>\\?\C:\x</c>). The one spelling of every place this
    /// compares: a path asked, where it resolves, and the ground's own.
    /// </summary>
    private string Plain(string path, string directory)
    {
        // A name one Windows reads as its device (NUL, COM1.txt) is to another Windows, and to the shells on it, the
        // file of that name: read as that file - the device reaches nothing to decide, the file may lie anywhere. Each
        // segment is read as Windows reads it, its trailing dots and spaces and a stream's suffix gone (WindowsNames).
        var prefixless = Undeviced(path);
        var device = OnWindows && ReferenceEquals(prefixless, path) && IsDevice(path);
        var named = OnWindows ? WindowsNames.Trimmed(prefixless) : prefixless;
        var whole = device
            ? Path.Join(Path.GetFullPath(Path.GetDirectoryName(named) is { Length: > 0 } parent ? parent : ".", directory), Path.GetFileName(named))
            : Path.GetFullPath(named, directory);

        // Each prefix dropped shortens the path, so the runtime's spelling of it is plain in a few turns.
        for (var undeviced = Undeviced(whole); !ReferenceEquals(undeviced, whole); undeviced = Undeviced(whole))
        {
            whole = Path.GetFullPath(undeviced, directory);
        }

        return whole;
    }

    /// <summary>
    /// A path as it resolves, its links followed, spelled as <see cref="Plain"/> spells it: a link's target may name its
    /// place with a device prefix. A device-named file this Windows resolves to the device is the file in its directory's
    /// place, that directory's links followed, as <see cref="Plain"/> reads it.
    /// </summary>
    /// <remarks>
    /// The one decision of a path holds what each path it asked resolved to (<see cref="_resolutions"/>): a decision reads
    /// one disk, so a path asked again - each spelling of it, read against the same places - is given what it resolved to,
    /// never walked on the disk twice.
    /// </remarks>
    private string Resolved(string path)
    {
        var known = _resolutions.Value;

        if (known is not null && known.TryGetValue(path, out var resolved))
        {
            return resolved;
        }

        // A path no link stands along resolves to itself: read of the kinds this decision already found at each of its
        // directories, so a path beneath a directory the decision found empty on the disk is not walked again.
        var answer = known is not null && ResolvesToItself(path) ? path : ResolvedOnDisk(path);

        // Set by place, never added: the path may have been resolved at the boundary another resolution confirmed.
        if (known is not null)
        {
            known[path] = answer;
        }

        return answer;
    }

    /// <summary>
    /// Whether <paramref name="path"/> resolves to itself: every directory along it one the decision found on the disk
    /// and none a link, and no separator at its end - so the walk that follows links reads the path it is given. Each
    /// directory's kind is asked once a decision (<see cref="KindAt"/>), shared by every path that passes through it; and
    /// where the walk stops, at a name that is no directory, the disk's own resolver is asked once at the boundary it
    /// stops on (<see cref="ResolvedOnce"/>), for a file system may refuse to resolve a name whose kind it reads fine -
    /// a refusal is the caller's to see, as the walk's own would be.
    /// </summary>
    private bool ResolvesToItself(string path)
    {
        if (NamesFromRoot(path) is not { } names)
        {
            return false;
        }

        foreach (var (at, end) in names)
        {
            if (end == at)
            {
                return false;
            }

            switch (KindAt(path[..end]))
            {
                case PathKind.Link:
                    return false;
                case PathKind.None or PathKind.File:
                    // The walk that follows links stops at this name, probing nothing beneath it: what it does probe - the
                    // directories above, and this name - the resolver is asked of at the first name past it, or the path
                    // itself where the name is the path's last.
                    return ResolvedOnce(Boundary(path, end + 1)) == Boundary(path, end + 1);
            }
        }

        // Every directory along it is on the disk and none a link: the walk that follows them reads the path it is given.
        return true;
    }

    /// <summary>
    /// Where each name of <paramref name="path"/> starts and ends, in order, read from its root as this system reads it
    /// (<see cref="PlatformPaths.Root"/>), parted by this system's separators (<see cref="PathContainment.Separators"/>) - an
    /// empty name where two stand together: the one reading of a whole path's names that <see cref="SpelledWhole"/> and
    /// <see cref="ResolvesToItself"/> each judge. Null where its names are not read so: a path not rooted, one that ends in a
    /// separator, and one from a root its text cannot place, which is read no further.
    /// </summary>
    private static IEnumerable<(int Start, int End)>? NamesFromRoot(string path)
    {
        if (!Path.IsPathRooted(path) || PathContainment.IsSeparator(path[^1]) || PlatformPaths.Root(path) is not { } root)
        {
            return null;
        }

        return Names(path, root.Length);

        static IEnumerable<(int Start, int End)> Names(string path, int from)
        {
            for (var at = from; at < path.Length;)
            {
                var end = path.IndexOfAny(PathContainment.Separators, at);

                if (end < 0)
                {
                    end = path.Length;
                }

                yield return (at, end);
                at = end + 1;
            }
        }
    }

    /// <summary><paramref name="path"/> to its first separator past <paramref name="from"/> - the whole of it where the separator does not stand: the first name past a missing directory, as the walk that follows links stops at it.</summary>
    private static string Boundary(string path, int from)
    {
        var end = from >= path.Length ? path.Length : path.IndexOfAny(PathContainment.Separators, from);

        return path[..(end < 0 ? path.Length : end)];
    }

    /// <summary>
    /// <see cref="ResolvedOnDisk"/> kept for the decision (<see cref="_resolutions"/>): a path the decision asks to resolve
    /// again is given what it resolved to, and a disk that refuses to resolve it refuses to the caller as it did before.
    /// </summary>
    private string ResolvedOnce(string path)
    {
        var known = _resolutions.Value;

        if (known is not null && known.TryGetValue(path, out var resolved))
        {
            return resolved;
        }

        var answer = ResolvedOnDisk(path);

        // Set by place, never added: the path may be the very boundary another resolution is confirming.
        if (known is not null)
        {
            known[path] = answer;
        }

        return answer;
    }

    /// <summary><see cref="Resolved"/> asked of the disk itself.</summary>
    private string ResolvedOnDisk(string path)
    {
        var resolved = _fileSystem.ResolveLinks(path);

        try
        {
            return Plain(resolved, _ground.WorkingDirectory);
        }
        catch (NotSupportedException) when (OnWindows && IsDevice(path) && Path.GetDirectoryName(path) is { Length: > 0 } parent)
        {
            return Path.Join(Resolved(parent), Path.GetFileName(path));
        }
    }

    /// <summary>
    /// Where each path the decision being made resolved to, by its spelling: one decision reads one disk, so its paths'
    /// resolutions are its own to keep. Null outside a decision, where every ask walks the disk. Held per decision by
    /// the decision's own asynchronous flow, as <see cref="_wholes"/> is.
    /// </summary>
    private readonly AsyncLocal<Dictionary<string, string>?> _resolutions = new();

    /// <summary>
    /// <paramref name="path"/> without the device prefix at its start, on Windows - <c>\\?\</c>,
    /// <c>\\.\</c> and <c>\??\</c>, in either separator, <c>UNC\</c> after one given as the
    /// <c>\\</c> of the share it names, as <see cref="PlatformPaths.WindowsUndeviced"/> reads it - and the path itself
    /// where it has none, or where the platform is another, whose system reads no prefix and where the runtime spells the
    /// path as that system reaches it.
    /// </summary>
    /// <exception cref="NotSupportedException">The prefix names a device that is no drive and no share - a volume by its id, a pipe - whose place this cannot tell, so no decision is made on it.</exception>
    private string Undeviced(string path)
        => !OnWindows ? path
            : PlatformPaths.WindowsUndeviced(path)
                ?? throw new NotSupportedException($"'{path}' names a device that is no drive and no share, whose place this cannot tell");

    /// <summary>Whether the platform is Windows, whose paths take a device prefix and a shell's spelling of a drive.</summary>
    private bool OnWindows => _platform.Current is PlatformId.Windows;

    /// <summary>The rule a call is denied by where it cannot be decided: by this policy, or by the engine whose deciding of it failed.</summary>
    public const string UndecidedRule = "undecided";

    /// <summary>
    /// Whether <paramref name="exception"/> is one a decision this cannot make throws: the path or the command is one it
    /// cannot read, the file system would not answer, or where a path leads cannot be told past a place
    /// (<see cref="UntoldPathException"/>), named, for it is no file failure - each denied, never allowed, the place in why.
    /// </summary>
    private static bool Undecidable(Exception exception)
        => KnownCauses.FileFailureOrUntoldPlace(exception)
            || exception is ArgumentException or NotSupportedException or System.Security.SecurityException;

    /// <summary>
    /// The answer where this tool cannot decide: denied, never allowed, for nothing runs while the
    /// tool that would answer cannot - with why, so the fault is not lost in the refusal.
    /// </summary>
    private static AgentPolicyAnswer Undecided(string subject, Exception exception)
        => new AgentPolicyAnswer.Denied(
            UndecidedRule,
            AgentPolicySource.Builtin,
            $"this tool could not decide '{subject}' ({exception.Message}): it denies what it cannot decide");

    /// <summary>
    /// The first path rule of <paramref name="verb"/> that matches the path, as asked or as
    /// resolved, against any of the agent's roots - the read roots, and for a write the writable
    /// roots beside them, for a write may fall in a root no read names - or allow where none does.
    /// </summary>
    private AgentPolicyAnswer Matched(AgentRuleVerb verb, string asked, string resolved)
    {
        var roots = verb is AgentRuleVerb.Write ? _allRoots : _refusalReadRoots;

        foreach (var (rule, declared) in _rules.Where(pair => pair.Rule.Verb == verb))
        {
            foreach (var root in roots)
            {
                foreach (var form in new[] { asked, resolved })
                {
                    if (RefusingBeneathOf(root, form).Any(rule.Refuses))
                    {
                        return DeniedBy(declared, form);
                    }
                }
            }
        }

        return AgentPolicyAnswer.Allow;
    }

    /// <summary>The denial a restriction refuses with: its rule, and where the rule stands, and the action's own path.</summary>
    private static AgentPolicyAnswer.Denied DeniedBy(AgentRestriction declared, string subject)
    {
        var source = declared.Source is AgentPolicySource.Config ? "agentPolicy.restrictions" : "this agent";

        return new AgentPolicyAnswer.Denied(
            declared.Text,
            declared.Source,
            $"'{subject}' is denied by {declared.Text}, a restriction of {source}");
    }

    /// <summary>The path made absolute as the runtime makes it - on Windows each short name along it given as its long name, as far as it exists - its trailing separator gone.</summary>
    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// A place of the Windows machine's user as it resolves; as it is spelt where a link on its way cannot be followed, or a
    /// directory there not passed: what no path can be followed to is refused by its own name, and no agent for it.
    /// </summary>
    private string ResolvedOrSpelt(string place)
    {
        var whole = Whole(place);

        try
        {
            return Resolved(whole);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return AsSpelt(whole, ex);
        }
    }

    /// <summary>The place as it is spelt, for one whose way could not be followed (<paramref name="unfollowed"/>): the one receiver of that, which keeps no agent from starting.</summary>
    private static string AsSpelt(string place, Exception unfollowed) => place;

    /// <summary>
    /// Every directory of the ground, resolved once and spelled as every path asked is, its duplicates by spelling gone: two
    /// spellings of one place compare alike in each check, and two places are never taken for one.
    /// </summary>
    private IReadOnlyList<string> Resolve(IReadOnlyList<string> directories)
        => [.. directories
            .Select(directory => Resolved(Whole(directory)))
            .Distinct(StringComparer.Ordinal)];
}
