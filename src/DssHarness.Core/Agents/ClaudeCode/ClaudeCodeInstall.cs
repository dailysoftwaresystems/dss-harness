using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.ClaudeCode;

/// <summary>What npm's global place holds of Claude Code, as its own package says it.</summary>
/// <param name="Installed">Whether the package is there at all: its <c>package.json</c> is.</param>
/// <param name="Version">The version the package's <c>package.json</c> names, where it names one this tool reads.</param>
/// <param name="Program">The program its <c>bin.claude</c> names, under the package's directory.</param>
/// <param name="Problem">Why what is installed is none this tool can start, in its own words; null where it is one, or where nothing is installed.</param>
public sealed record ClaudeCodePackage(bool Installed, SemanticVersion? Version, string? Program, string? Problem)
{
    /// <summary>No package: npm holds no Claude Code.</summary>
    public static ClaudeCodePackage None { get; } = new(false, null, null, null);
}

/// <summary>
/// The sessions of an npm installation of Claude Code among one reading of the machine's processes, as
/// <see cref="ClaudeCodeInstall.SessionsAsync"/> found them: each process an update of it counts, and why.
/// </summary>
public sealed class ClaudeCodeSessions
{
    private readonly IReadOnlyDictionary<SampledProcess, string?> _counted;

    /// <summary>The sessions found, each with why it counts where it was not shown to run from the installation.</summary>
    internal ClaudeCodeSessions(IReadOnlyDictionary<SampledProcess, string?> counted) => _counted = counted;

    /// <summary>Whether <paramref name="process"/>, of the reading these were found in, counts as a session.</summary>
    public bool Counts(SampledProcess process) => _counted.ContainsKey(process);

    /// <summary>
    /// One session as a refusal names it: by its id - and, where it counts without being shown to run from the
    /// installation, what it is called and why it counts.
    /// </summary>
    public string Said(SampledProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return string.Create(CultureInfo.InvariantCulture, $"pid {process.Id}")
            + (_counted.GetValueOrDefault(process) is { } why ? $" ({process.Name}, {why})" : string.Empty);
    }
}

/// <summary>What a Claude Code program answered of its own version: the version, or why it gave none.</summary>
/// <param name="Version">The version its <c>--version</c> line names; null where it named none.</param>
/// <param name="Problem">Where it named none, how asking it ended, as the end of a sentence; null where it named one.</param>
public sealed record ClaudeCodeVersion(SemanticVersion? Version, string? Problem);

/// <summary>
/// The Claude Code npm installs, as its package says it: the directory <c>@anthropic-ai/claude-code</c> under npm's
/// global packages, its <c>package.json</c> naming the version and, under <c>bin</c>, the one program this tool
/// starts - by its full path, never a launcher, and never a batch file.
/// </summary>
/// <param name="fileSystem">Reads the package's files, and follows the links a running program was started through.</param>
/// <param name="processRunner">Asks the program's own version.</param>
/// <param name="time">Measures each wait as it is told (<see cref="ProgramWait"/>); the system's clock where none is given.</param>
public sealed class ClaudeCodeInstall(IFileSystem fileSystem, IProcessRunner processRunner, TimeProvider? time = null)
{
    /// <summary>The package npm installs, by its own name.</summary>
    public const string PackageId = "@anthropic-ai/claude-code";

    /// <summary>The variable that stops Claude Code's own background update, which every <c>claude</c> this tool starts is given.</summary>
    public const string AutoUpdaterVariable = "DISABLE_AUTOUPDATER";

    /// <summary>What a wait on the following of the machine's processes' paths is told as.</summary>
    public const string FollowingSubject = "the links of the paths the machine's processes run from to be followed";

    /// <summary>What Claude Code's program, and node running its script, call themselves.</summary>
    private const string Claude = "claude";

    /// <summary>
    /// What the program that runs the script of an installation older than the native program is called: <c>node</c>,
    /// and <c>nodejs</c>, the name Debian has given its file.
    /// </summary>
    private static readonly string[] Node = ["node", "nodejs"];

    /// <summary>
    /// What every <c>claude</c> this tool starts has in its environment, beside what it inherits: Claude Code's own
    /// background update turned off, so only this tool's update moves an installation - its <c>--version</c> asked here,
    /// and every launch the clients make, which take their environment from this.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> EveryStart { get; } =
        new Dictionary<string, string?>(StringComparer.Ordinal) { [AutoUpdaterVariable] = "1" }.AsReadOnly();

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>The package's directory under <paramref name="root"/>, npm's global packages as npm says it.</summary>
    public static string PackageDirectory(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        return Path.Combine([root, .. PackageId.Split('/')]);
    }

    /// <summary>
    /// What <paramref name="root"/> - npm's global packages, as npm says it - holds of Claude Code: nothing, where the
    /// package is not there; the version and the program, where it is; or why it is none this tool can start, where
    /// its <c>package.json</c> cannot be read, names no version or names no program under <c>bin.claude</c>.
    /// </summary>
    /// <param name="root">npm's global packages, as npm says it.</param>
    /// <param name="needed">The version a refusal says to install again.</param>
    public ClaudeCodePackage Read(string root, string needed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        var package = PackageDirectory(root);
        var manifest = Path.Combine(package, "package.json");

        if (!_fileSystem.IsFileOrUnlooked(manifest))
        {
            return ClaudeCodePackage.None;
        }

        JsonText document;

        try
        {
            document = JsonDepth.ParseDocument(_fileSystem.ReadAllText(manifest));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            // A package.json that cannot be read says nothing certain of the program, and an installation this tool
            // cannot tell one of is refused as one it cannot start - with what stopped the reading.
            return new ClaudeCodePackage(true, null, null, NotOne(manifest, $"could not be read ({ex.Message.TrimEnd('.')})", needed));
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return new ClaudeCodePackage(true, null, null, NotOne(manifest, $"could not be read (it holds a JSON {document.RootElement.ValueKind.ToString().ToLowerInvariant()}, not an object)", needed));
        }

        var named = document.RootElement.TryGetProperty("version", out var said) && said.ValueKind == JsonValueKind.String
            ? said.GetString()
            : null;
        var bin = document.RootElement.TryGetProperty("bin", out var bins)
            && bins.ValueKind == JsonValueKind.Object
            && bins.TryGetProperty("claude", out var program)
            && program.ValueKind == JsonValueKind.String
                ? program.GetString()
                : null;

        if (!SemanticVersion.TryParse(named, out var version))
        {
            return new ClaudeCodePackage(true, null, null, NotOne(manifest, named is null ? "names no version" : $"names version '{named}', which is no version this tool reads", needed));
        }

        if (bin is not { Length: > 0 })
        {
            return new ClaudeCodePackage(true, version, null, NotOne(manifest, "names no program under bin.claude", needed));
        }

        return new ClaudeCodePackage(true, version, Path.Combine(package, bin.Replace('/', Path.DirectorySeparatorChar)), null);
    }

    /// <summary>
    /// What the program answers of its own version, awaited to its end and told while it lasts: the first word of its
    /// answer that is a version - Claude Code answers <c>2.1.296 (Claude Code)</c> - or how asking it ended where it named
    /// none. A program that is not there, or cannot be started, is as little answered as one that says nothing, and the
    /// answer says which. A cold first start that takes minutes is waited for, never cut.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="say">
    /// Says, through the output of the caller that owns the operation, what a stop of the program could not reach or end
    /// (<see cref="Processes.UnreachedSaying"/>).
    /// </param>
    /// <param name="tell">Told each line of the wait; nothing is told where none is given.</param>
    /// <param name="cancellationToken">Ends the asking.</param>
    public async Task<ClaudeCodeVersion> VersionAsync(string program, Action<string> say, Action<Waiting.WaitTold>? tell = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);

        ProcessResult asked;

        try
        {
            // The program runs by the caller's token, which is the one that ends it: the wait adds no stopper of its
            // own, so a reading back nothing can stop - the change's, given none - runs the program unstopped.
            asked = await ProgramWait.ToItsEndAsync(
                    _ => _processRunner
                        .RunAsync(new ProcessRequest { FileName = program, Arguments = ["--version"], Environment = EveryStart }, cancellationToken)
                        .SayingUnreached($"'{program} --version'", say),
                    $"'{program}' to answer its --version",
                    tell ?? (_ => { }),
                    _time,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            return new ClaudeCodeVersion(null, ex.Message.TrimEnd('.'));
        }

        if (!asked.Succeeded)
        {
            return new ClaudeCodeVersion(null, HostProbes.Failure("asking it failed", asked));
        }

        return VersionIn(asked.StandardOutput) is { } version
            ? new ClaudeCodeVersion(version, null)
            : new ClaudeCodeVersion(
                null,
                HostProbes.Excerpt(asked.StandardOutput) is { Length: > 0 } said ? $"it printed '{said}', which names no version" : "it printed nothing");
    }

    /// <summary>
    /// The sessions of the package under <paramref name="root"/> among one reading's <paramref name="processes"/>, each
    /// with why it counts - the one rule of which processes an update of npm's Claude Code is refused by:
    /// <list type="bullet">
    /// <item>a process whose program, or a path on whose command line, lies under the package's directory - a native
    /// program the package holds and node running the package's script alike -, read as text first and, where the text
    /// does not say, with its links followed, as a program started through npm's link on Linux and macOS names the
    /// link; the package's directory is read where its own links lead too, whatever the process is called, since the
    /// table names a program with each link followed and npm may name its packages through one;</item>
    /// <item>a process called <c>claude</c> whose program is node: Claude Code sets its process title, and on Linux and
    /// macOS node writes it over the process's name and its command line, so the script it runs is no longer named
    /// anywhere - and a claude node runs is npm's;</item>
    /// <item>a process called <c>claude</c> whose program could not be read - another user's on Linux, or one that
    /// ended -: it cannot be told apart from a session, and a change beside one takes its program from under it;</item>
    /// <item>a process called <c>claude</c> or <c>node</c> whose text does not say, where its links are followed and where
    /// one of its paths leads, or where the package's directory leads, cannot be told past a place the walk could not see
    /// past (<see cref="UntoldPathException"/>): it cannot be told apart from a session either, and is counted naming
    /// that place.</item>
    /// </list>
    /// A <c>claude</c> of any other installation whose program is read is none of these, whatever it is called.
    /// </summary>
    /// <param name="processes">The machine's processes, as one reading of its table holds them.</param>
    /// <param name="root">npm's global packages, as npm says it.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <param name="windows">Whether this machine, whose table it is, is Windows: how the programs it gives are spelt.</param>
    /// <param name="tell">Told each line of the wait on the links being followed; nothing is told where none is given.</param>
    /// <param name="cancellationToken">Stops the wait on the links being followed.</param>
    /// <remarks>
    /// The package's own links are followed once a reading, first; a process's only where it could be a session - one called
    /// <c>claude</c> or <c>node</c>, by its name or its program's - whose text did not already say, every path once,
    /// off the caller's thread: a path on a network mount that answers slowly is waited for, told every five minutes, and
    /// the person's stop ends the wait - a walk of the disk for every path of every process would let one stale mount in
    /// an unrelated program hold the update, so no other path is walked.
    /// </remarks>
    public async Task<ClaudeCodeSessions> SessionsAsync(
        IReadOnlyList<SampledProcess> processes,
        string root,
        StringComparison comparison,
        bool windows,
        Action<Waiting.WaitTold>? tell = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(processes);

        var package = PackageDirectory(root);
        var counted = new Dictionary<SampledProcess, string?>(ReferenceEqualityComparer.Instance);
        var elsewhere = new List<(SampledProcess Process, IReadOnlyList<string> Paths)>();
        var unsettled = new List<(SampledProcess Process, IReadOnlyList<string> Paths)>();

        foreach (var process in processes)
        {
            var paths = PathsOf(process);

            if (paths.Any(path => Inside(package, path, comparison)))
            {
                counted[process] = null;
            }
            else if (Called(process, [Claude], windows) && process.Executable is { } program && IsNode(program, windows))
            {
                counted[process] = $"run by node '{program}'";
            }
            else if (Called(process, [Claude], windows) && process.Executable is null)
            {
                counted[process] = "whose program could not be read";
            }
            else if (Called(process, [Claude, .. Node], windows))
            {
                unsettled.Add((process, paths));
            }
            else if (paths.Count > 0)
            {
                elsewhere.Add((process, paths));
            }
        }

        if (unsettled.Count == 0 && elsewhere.Count == 0)
        {
            return new ClaudeCodeSessions(counted);
        }

        var followed = await FollowAsync([package, .. unsettled.SelectMany(one => one.Paths).Distinct(StringComparer.Ordinal)], tell, cancellationToken)
            .ConfigureAwait(false);
        var reached = followed.GetValueOrDefault(package);

        // By the text of its own paths alone: none of them is followed.
        foreach (var (process, _) in elsewhere.Where(one => reached?.To is { } installed && one.Paths.Any(path => Inside(installed, path, comparison))))
        {
            counted[process] = null;
        }

        foreach (var (process, paths) in unsettled)
        {
            if (reached?.To is { } installed && paths.Any(path => followed.GetValueOrDefault(path)?.To is { } at && Inside(installed, at, comparison)))
            {
                counted[process] = null;
            }
            else if ((reached?.Untold ?? paths.Select(path => followed.GetValueOrDefault(path)?.Untold).FirstOrDefault(untold => untold is not null)) is { } untold)
            {
                counted[process] = $"which cannot be told apart from a session: {untold.Message.TrimEnd('.')}";
            }
        }

        return new ClaudeCodeSessions(counted);
    }

    /// <summary>
    /// <paramref name="paths"/> each made whole with every link along it followed, once each and in order, off the
    /// caller's thread, and waited for to the end (<see cref="ProgramWait"/>): each path with where it leads, as
    /// <see cref="Followed"/> tells it. A following the caller's stop left behind is left to end on its own, for a call
    /// into the file system cannot be cut.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, Reach>> FollowAsync(IReadOnlyList<string> paths, Action<Waiting.WaitTold>? tell, CancellationToken cancellationToken)
    {
        var followed = new ConcurrentDictionary<string, Reach>(StringComparer.Ordinal);
        var following = Task.Run(
            () =>
            {
                foreach (var path in paths)
                {
                    followed[path] = Followed(path);
                }

                return true;
            },
            CancellationToken.None);

        await ProgramWait.ToItsEndAsync(token => following.WaitAsync(token), FollowingSubject, tell ?? (_ => { }), _time, cancellationToken).ConfigureAwait(false);

        return new Dictionary<string, Reach>(followed, StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether a process is called one of <paramref name="names"/>, by the name it goes by or by its program's, each read
    /// as the system that gave it spells it (<see cref="HostProbes.IsProgram"/>).
    /// </summary>
    private static bool Called(SampledProcess process, IReadOnlyList<string> names, bool windows)
        => names.Any(name => HostProbes.IsProgram(process.Name, windows, name) || (process.Executable is { } program && HostProbes.IsProgram(program, windows, name)));

    /// <summary>Whether <paramref name="program"/>, as the system that gave it spells it, is node, by any name its file goes by.</summary>
    private static bool IsNode(string program, bool windows) => Node.Any(name => HostProbes.IsProgram(program, windows, name));

    /// <summary>
    /// Whether <paramref name="path"/>, as spelled, lies under <paramref name="root"/>; no, where it is no path this
    /// platform reads - a word of some other program's command line is never what stops an update.
    /// </summary>
    private static bool Inside(string root, string path, StringComparison comparison)
    {
        try
        {
            return PathContainment.IsStrictlyInside(root, path, comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>The program a process runs, and every full path its command line names, in that order.</summary>
    private static IReadOnlyList<string> PathsOf(SampledProcess process)
    {
        var paths = new List<string>();

        if (process.Executable is { Length: > 0 } executable)
        {
            paths.Add(executable);
        }

        if (process.CommandLine is not { Length: > 0 } line)
        {
            return paths;
        }

        // A line with a quote left open is split at its spaces: each word is only a path to look at, never a program run.
        IReadOnlyList<string> words = CommandLineText.Split(line, out var split) is null
            ? split
            : line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        paths.AddRange(words.Where(Path.IsPathFullyQualified));
        return paths;
    }

    /// <summary>
    /// <paramref name="path"/> made whole with every link along it followed; nowhere where it names no path this machine
    /// reads; and where that cannot be told past a place the walk could not see past, that, which is never taken for a path
    /// that is not there.
    /// </summary>
    private Reach Followed(string path)
    {
        try
        {
            return new(_fileSystem.ResolveLinks(path), null);
        }
        catch (UntoldPathException ex)
        {
            return new(null, ex);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException or NotSupportedException)
        {
            return new(null, null);
        }
    }

    /// <summary>Where a path leads, as <see cref="Followed"/> tells it.</summary>
    /// <param name="To">Where it leads; <see langword="null"/> where it names no path this machine reads, or that cannot be told.</param>
    /// <param name="Untold">Why where it leads cannot be told, naming the place; <see langword="null"/> where it can.</param>
    private sealed record Reach(string? To, UntoldPathException? Untold);

    /// <summary>The first word of <paramref name="output"/> that is a version, or null where none is.</summary>
    private static SemanticVersion? VersionIn(string output)
        => output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => SemanticVersion.TryParse(word, out var version) ? version : null)
            .FirstOrDefault(version => version is not null);

    /// <summary>
    /// The refusal of an installation whose <c>package.json</c> does not say what this tool starts - it could not be
    /// read, names no version, or names no program under <c>bin.claude</c> -: one this tool can never start, whatever
    /// npm thinks of it.
    /// </summary>
    private static string NotOne(string manifest, string why, string needed)
        => $"'{manifest}' {why}: this is not a Claude Code this tool can start. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand(needed)}";
}
