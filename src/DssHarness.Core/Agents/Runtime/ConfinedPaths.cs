using System.Globalization;
using System.Text;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// Where a path a tool of the harness's runtime is given may lead, before the policy is asked of it: a spelling no file
/// system reads one way alone is refused - empty, a NUL, a <c>~</c> no shell expands here, and on Windows a share, a
/// device's prefix, a device's name, a drive's own directory (<c>C:x</c>) and an alternate data stream - and the rest is read against the agent's working
/// directory, its links followed, and held to the agent's roots: a read inside one of them, a write inside a writable
/// one and through no link below it. The one rule of where the runtime's tools reach; what the policy refuses inside
/// the roots is the policy's.
/// </summary>
/// <remarks>
/// Each root is compared as a check that lets a path through compares it (<see cref="PathCase.Permitting"/>): as each
/// directory that looks up a name of its real path - the place a link to it, or a link along the path asked, leads - and
/// the root itself find it, exactly where one cannot say, so no spelling reaches past a root; and the roots are told apart, and made
/// writable, by their very spelling, so two a volume tells apart are two whatever the platform's own rule. A link put in place between this
/// check and the tool's own act reaches nothing at the act: a file is read through the file as it was opened, where the
/// open file stands decided again before a byte is read (<see cref="AgentFiles.ReadAsync"/>), and a file written, a
/// directory made, and an entry moved or deleted is acted on relative to its directory held from the writable root it
/// was decided in (<see cref="WritableRootOf"/>, <see cref="AgentFiles.Write(string, string, Action{Stream}, Func{string, AgentPolicyAnswer.Denied?}, HeldBaseline, CancellationToken)"/>, <see cref="UnfollowedFiles"/>). A
/// directory listed goes by its path: what a link put in place of one leads to is listed by name, never read.
/// </remarks>
public sealed class ConfinedPaths
{
    /// <summary>The rule a path is refused by for its spelling.</summary>
    public const string SpellingRule = "the path's spelling";

    /// <summary>The rule a path is refused by for leading outside the agent's roots.</summary>
    public const string RootsRule = "the agent's roots";

    /// <summary>The rule a write is refused by for a link on its way below its root.</summary>
    public const string LinksRule = "the links on a write's way";

    /// <summary>The names Windows gives its devices, which a file of that name, with any extension, reaches in every directory.</summary>
    public static IReadOnlyList<string> DeviceNames { get; } =
        ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
         .. Enumerable.Range(0, 10).Select(digit => $"COM{digit}"), "COM¹", "COM²", "COM³",
         .. Enumerable.Range(0, 10).Select(digit => $"LPT{digit}"), "LPT¹", "LPT²", "LPT³"];

    /// <summary>
    /// The device a file named <paramref name="name"/> reaches on Windows in every directory, as the name spells it - its
    /// part before the first <c>.</c>, the spaces Windows drops after it left off - or null where it reaches none
    /// (<see cref="DeviceNames"/>, whatever the case): the one reading of a device's name, for a path's every part, an
    /// action's name and path values and the agent's policy alike.
    /// </summary>
    /// <param name="name">One name of a path, with no separator.</param>
    public static string? DeviceStem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');

        return DeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase) ? stem : null;
    }

    private readonly IFileSystem _fileSystem;
    private readonly IHostPlatform _platform;
    private readonly string _workingDirectory;
    private readonly IReadOnlyList<Root> _roots;

    /// <summary>Reads the ground's roots once, each by its real path and as a check that permits compares it.</summary>
    /// <param name="fileSystem">Resolves the links, and says how each root compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="ground">The agent's ground: its working directory and its roots.</param>
    public ConfinedPaths(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground)
        : this(fileSystem, platform, ground, new PathCase.Asking(fileSystem))
    {
    }

    /// <summary>As the roots of the ground alone, asking how each compares names through <paramref name="asking"/>, so a directory another part of one decision asked is not asked again.</summary>
    internal ConfinedPaths(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground, PathCase.Asking asking)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(ground);

        _fileSystem = fileSystem;
        _platform = platform;
        _workingDirectory = Whole(ground.WorkingDirectory);

        var writable = ground.WritableRoots.Select(Whole).ToHashSet(StringComparer.Ordinal);

        _roots =
        [
            .. ground.Roots(StringComparison.Ordinal).Select(Whole).Distinct(StringComparer.Ordinal).Select(root =>
            {
                var real = Whole(fileSystem.ResolveLinks(root));
                return new Root(root, real, asking.Permitting(real), writable.Contains(root), new Lazy<string?>(() => FinalOf(fileSystem, real)));
            }),
        ];
    }

    /// <summary>
    /// Where a tool that serves one tree alone may reach - every <c>graph</c> tool, a step's, a side-task's and the
    /// <c>query-codebase-graph</c> verb's alike (<see cref="Codebase.CodebaseGraphService.PlacesOf"/>): <paramref name="tree"/> its
    /// one root, read and written, and the place a relative path is read against.
    /// </summary>
    /// <param name="fileSystem">Resolves the links, and says how the tree compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="tree">The tree's root, absolute.</param>
    public static ConfinedPaths Within(IFileSystem fileSystem, IHostPlatform platform, string tree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return new ConfinedPaths(fileSystem, platform, new AgentPolicyGround(tree, [], [tree], [], Isolation.HiddenGround.None, [], [], null, null, null, WorktreeRules: false, ProtectedPaths: false, []));
    }

    /// <summary>
    /// The place <paramref name="path"/> names for a read - a file read, a directory listed or searched - as the tool acts
    /// on it: absolute, against the agent's working directory; or why it may not be reached.
    /// </summary>
    /// <param name="path">The path as the agent gave it.</param>
    public ConfinedPath Read(string path) => Confined(path, write: false);

    /// <summary>
    /// The place <paramref name="path"/> names for a write - a file written, made, deleted or moved - as the tool acts on
    /// it; or why it may not be: outside every writable root, or through a link below its root.
    /// </summary>
    /// <param name="path">The path as the agent gave it.</param>
    public ConfinedPath Write(string path) => Confined(path, write: true);

    /// <summary>
    /// The place an open file stands at - <paramref name="final"/>, as the system names it (<see cref="IFileSystem.FinalPathOf"/>)
    /// - decided as a path is: held to the roots by each root's own name in that same form
    /// (<see cref="IFileSystem.FinalPathAt"/>) - a substituted or mapped drive, a short name, a link above a root
    /// all named as the open file is - then the place beneath the root it stands in, decided as <see cref="Read"/> or
    /// <see cref="Write"/> decide it.
    /// </summary>
    /// <param name="final">Where the open file stands, as the system names it.</param>
    /// <param name="write">Whether the open file is written; read where false.</param>
    public ConfinedPath Opened(string final, bool write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(final);

        foreach (var root in _roots.Where(root => !write || root.Writable))
        {
            if (root.Final.Value is { } named && PathContainment.IsInsideOrSame(named, final, root.Comparison))
            {
                return Confined(Path.Join(root.Real, Path.GetRelativePath(named, final)), write);
            }
        }

        return ConfinedPath.Refused(
            RootsRule,
            $"'{final}' is where the open file stands, outside the {(write ? "writable roots" : "roots")} of this agent: {string.Join(", ", _roots.Where(root => !write || root.Writable).Select(root => root.Given))}");
    }

    /// <summary>
    /// The writable root a place <see cref="Write"/> allowed lies in, spelt as the place is - the root as given, or where
    /// it resolves - for the place to be acted on relative to it, held from it with no link below
    /// (<see cref="HeldDirectory"/>).
    /// </summary>
    /// <param name="full">A place <see cref="Write"/> allowed, as it answered it.</param>
    /// <exception cref="ArgumentException">No writable root holds it as it is spelt.</exception>
    public string WritableRootOf(string full)
    {
        ArgumentNullException.ThrowIfNull(full);

        // The deepest that holds it, where one root lies in another: the walk from it is the shortest, and the root nearest
        // the place is the one a write was decided in.
        var holding = _roots.Where(root => root.Writable)
            .SelectMany(root => new[] { root.Given, root.Real }.Select(spelt => (Spelt: spelt, root.Comparison)))
            .Where(root => PathContainment.IsInsideOrSame(root.Spelt, full, root.Comparison))
            .OrderByDescending(root => root.Spelt.Length)
            .Select(root => root.Spelt)
            .FirstOrDefault();

        return holding ?? throw new ArgumentException($"'{full}' lies in no writable root of this agent as it is spelt.", nameof(full));
    }

    /// <summary>
    /// Why no tool may act on <paramref name="path"/>, absolute, as a whole - delete it or move it: it is one of the agent's
    /// roots itself, as asked or as it resolves; or, not one as asked, where it leads could not be told, so whether it is
    /// one is not known, and so not decided, as <see cref="Read"/> and <see cref="Write"/> call what they cannot follow.
    /// <see langword="null"/> where it is no root.
    /// </summary>
    /// <param name="path">The path, absolute.</param>
    /// <param name="act">What the tool would do to it, as a verb after "no tool": <c>deletes</c>, <c>moves</c>.</param>
    public AgentPolicyAnswer.Denied? RefusedAsARoot(string path, string act)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(act);

        var whole = Whole(path);
        var refused = ConfinedPath.Refused(RootsRule, $"'{path}' is one of this agent's roots, which no tool {act}").Denied;

        if (_roots.Any(root => PathContainment.AreSame(root.Given, whole, root.Comparison)))
        {
            return refused;
        }

        string real;

        try
        {
            real = Whole(_fileSystem.ResolveLinks(whole));
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return Unfollowed(path, ex).Denied;
        }

        return _roots.Any(root => PathContainment.AreSame(root.Real, real, root.Comparison)) ? refused : null;
    }

    /// <summary>The path decided, read or write.</summary>
    private ConfinedPath Confined(string path, bool write)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (Misspelled(path, _platform.Current == PlatformId.Windows) is { } why)
        {
            return ConfinedPath.Refused(SpellingRule, $"'{path}' {why}");
        }

        try
        {
            var full = Whole(Path.GetFullPath(path, _workingDirectory));
            var real = Whole(_fileSystem.ResolveLinks(full));
            var roots = _roots.Where(root => !write || root.Writable).ToList();

            if (roots.Find(root => PathContainment.IsInsideOrSame(root.Real, real, root.Comparison)) is not { } within)
            {
                var named = string.Join(", ", roots.Select(root => root.Given));

                return ConfinedPath.Refused(
                    RootsRule,
                    real == full
                        ? $"'{full}' is outside the {(write ? "writable roots" : "roots")} of this agent: {named}"
                        : $"'{full}' leads to '{real}', outside the {(write ? "writable roots" : "roots")} of this agent: {named}");
            }

            if (write && ThroughALink(full, real, within) is { } reached)
            {
                return ConfinedPath.Refused(LinksRule, $"'{full}' leads to '{reached}' through a link: no tool writes through a link below its root");
            }

            // Spelt from the root, which may hold it in another letter case of its own name, so it is walked from there by its names.
            return ConfinedPath.Of(full, within.Real + real[within.Real.Length..], within.Real);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ConfinedPath.Refused(SpellingRule, $"'{path}' names no place this tool can tell ({ex.Message.TrimEnd('.')})");
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return Unfollowed(path, ex);
        }
    }

    /// <summary>
    /// The refusal of <paramref name="path"/>, spelled well, whose links could not be followed - a cycle, a share gone, a
    /// place the walk could not see past (<see cref="UntoldPathException"/>), which <paramref name="ex"/> names: where it
    /// leads is not known, and so not decided, as the policy calls what it cannot decide.
    /// </summary>
    private static ConfinedPath Unfollowed(string path, Exception ex)
        => ConfinedPath.Refused(AgentPolicy.UndecidedRule, $"'{path}' could not be followed to where it leads: {ex.Message.TrimEnd('.')}");

    /// <summary>
    /// Where <paramref name="full"/> leads through a link below <paramref name="root"/> - itself one among them - by the one
    /// test of it (<see cref="LinkPaths.LeadsElsewhere"/>); null where no link lies on its way. A path that reaches its root
    /// only through a link above it is spelled by none of the root's names, and leads to <paramref name="real"/>.
    /// </summary>
    private string? ThroughALink(string full, string real, Root root)
    {
        var start = PathContainment.IsInsideOrSame(root.Given, full, root.Comparison) ? root.Given
            : PathContainment.IsInsideOrSame(root.Real, full, root.Comparison) ? root.Real
            : null;

        return start is null ? real
            : LinkPaths.LeadsElsewhere(_fileSystem, start, root.Real, Path.GetRelativePath(start, full), root.Comparison);
    }

    /// <summary>Why <paramref name="path"/>'s spelling is refused; null where it is not. The one reading of it, for an agent's path and the program its call names alike.</summary>
    /// <param name="path">The path as the agent spells it.</param>
    /// <param name="windows">Whether Windows opens it.</param>
    internal static string? Misspelled(string path, bool windows)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "names no path";
        }

        if (path.Contains('\0', StringComparison.Ordinal))
        {
            return "holds a NUL, which no file's name holds";
        }

        if (path[0] == '~')
        {
            return "begins with ~, which no shell expands here: give the path within the agent's roots";
        }

        if (!windows)
        {
            return null;
        }

        if (PlatformPaths.NamesAShare(path))
        {
            return "names a share or a device by its prefix, which no tool of an agent reaches";
        }

        var drive = PlatformPaths.NamesADrive(path);

        if (path.IndexOf(':', drive ? 2 : 0) >= 0)
        {
            return "names an alternate data stream, or a drive where none stands: a ':' belongs only after a drive's letter";
        }

        if (drive && !PlatformPaths.IsWindowsAbsolute(path))
        {
            return "names a place relative to a drive's own directory, which the agent cannot see: give the drive's path whole";
        }

        foreach (var part in path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (DeviceStem(part) is { } name)
            {
                return $"names the device '{name}', which Windows reaches by that name in every directory";
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="value"/>, one an agent gives another program to read, is read by that program as it is given: it holds no control character, and neither end is a blank or a character of the format kind, which
    /// a program takes off by rules of its own - JavaScript's a byte order mark, which .NET's <c>Trim</c> leaves - and so reads another value than the one judged. Inside, a format character is a name's own.
    /// </summary>
    /// <param name="value">The value.</param>
    internal static bool IsReadAsGiven(string value)
    {
        var runes = value.EnumerateRunes().ToList();

        return runes.Count > 0 && !runes.Any(Rune.IsControl) && new[] { runes[0], runes[^1] }.All(end => !Rune.IsWhiteSpace(end) && Rune.GetUnicodeCategory(end) != UnicodeCategory.Format);
    }

    /// <summary>
    /// How names compare under <paramref name="directory"/>, as the file system of the nearest directory of it that exists
    /// says (<see cref="PathCase.Nearest"/>) - not a check that lets a path through, which each root's comparison is.
    /// </summary>
    /// <param name="directory">The directory, absolute.</param>
    internal StringComparison ComparisonIn(string directory) => PathCase.ComparisonOf(PathCase.Nearest(_fileSystem, directory));

    /// <summary>The path made absolute as the runtime makes it, its trailing separator gone.</summary>
    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>A root's name as the system names it opened; null where it is not there, or the system would not name it.</summary>
    private static string? FinalOf(IFileSystem fileSystem, string real)
    {
        try
        {
            return fileSystem.DirectoryExists(real) ? Whole(fileSystem.FinalPathAt(real)) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>One root: as given, where it resolves, how a path is compared with it, whether a write may fall in it, and its name as an open file's is given.</summary>
    private sealed record Root(string Given, string Real, StringComparison Comparison, bool Writable, Lazy<string?> Final);
}

/// <summary>Where a path given a tool leads, absolute, or why it may not be reached - one or the other.</summary>
public sealed record ConfinedPath
{
    private ConfinedPath(string? full, AgentPolicyAnswer.Denied? denied, string? real = null, string? root = null)
    {
        Full = full;
        Denied = denied;
        Real = real;
        Root = root;
    }

    /// <summary>The place, absolute, as the tool acts on it; null where it is refused.</summary>
    public string? Full { get; }

    /// <summary>Why it is refused; null where it is not.</summary>
    public AgentPolicyAnswer.Denied? Denied { get; }

    /// <summary>
    /// Where its links led as it was decided, every one followed: the place itself, reached from <see cref="Root"/> through no
    /// link unless one was put there since; null where it is refused, or was decided by no root.
    /// </summary>
    internal string? Real { get; }

    /// <summary>The root <see cref="Real"/> lies in, where that root itself resolves; null where <see cref="Real"/> is.</summary>
    internal string? Root { get; }

    /// <summary>
    /// This place, where <paramref name="policy"/> allows it as well: refused where it is refused already, else as the
    /// policy answers the place. The one way a place held to the roots is then asked what the policy refuses inside them -
    /// each place a tool of the harness's runtime reaches, and each file a run's own file input names, which every agent of
    /// the run reads.
    /// </summary>
    /// <param name="policy">What the policy answers a place, by its absolute path.</param>
    public ConfinedPath Allowed(Func<string, AgentPolicyAnswer> policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        return Full is { } full && policy(full).Refusal() is { } denied ? new ConfinedPath(null, denied) : this;
    }

    /// <summary>A place the tool may act on.</summary>
    /// <param name="full">The place, absolute, as the tool acts on it.</param>
    /// <param name="real">Where its links led as it was decided; null where it was decided by no root.</param>
    /// <param name="root">The root that place lies in, where it resolves; null where <paramref name="real"/> is.</param>
    internal static ConfinedPath Of(string full, string? real = null, string? root = null) => new(full, null, real, root);

    /// <summary>A place refused by <paramref name="rule"/>, for <paramref name="reason"/>.</summary>
    internal static ConfinedPath Refused(string rule, string reason) => new(null, new AgentPolicyAnswer.Denied(rule, AgentPolicySource.Builtin, reason));
}
