namespace DssHarness.Core.FileSystem;

/// <summary>Decides whether one path lies beneath another, or is the same path.</summary>
public static class PathContainment
{
    /// <summary>
    /// Whether <paramref name="candidate"/> lies strictly beneath <paramref name="root"/>.
    /// </summary>
    /// <remarks>
    /// Both paths are fully resolved first, so <c>..</c> segments cannot escape, and a
    /// separator is required at the boundary: a bare prefix test would also accept a
    /// sibling whose name merely starts with the same characters. A root is not beneath
    /// itself. This exists to guard a recursive delete, so every doubtful case answers no.
    /// </remarks>
    /// <param name="root">Directory the candidate must be inside.</param>
    /// <param name="candidate">Path being checked.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool IsStrictlyInside(string root, string candidate, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);

        return IsBelow(Whole(root), Whole(candidate), comparison);
    }

    /// <summary>
    /// <see cref="IsStrictlyInside"/> of two paths that are whole already, with no separator after their last name: by what
    /// they say alone, so nothing is asked of where they are.
    /// </summary>
    /// <param name="root">Directory the candidate must be inside, whole.</param>
    /// <param name="candidate">Path being checked, whole.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    internal static bool IsBelow(string root, string candidate, StringComparison comparison)
    {
        if (candidate.Length <= root.Length
            || !candidate.StartsWith(root, comparison))
        {
            return false;
        }

        // A filesystem root such as "C:\" or "/" keeps its separator after trimming, so
        // there the boundary is already the last character of the root itself.
        return IsSeparator(root[^1]) || IsSeparator(candidate[root.Length]);
    }

    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> name the same path, once each is resolved.</summary>
    /// <remarks>
    /// Compared as spelled, links not followed: a caller comparing with a path git resolved resolves its own first.
    /// </remarks>
    /// <param name="left">One path.</param>
    /// <param name="right">The other.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool AreSame(string left, string right, StringComparison comparison)
        => string.Equals(Whole(left), Whole(right), comparison);

    /// <summary>
    /// Whether <paramref name="left"/> and <paramref name="right"/>, two paths of this system, lead to one place: the same path
    /// as spelt (<see cref="AreSame"/>), or where each leads, every link on the way followed - a Windows junction among them -
    /// (<see cref="PlaceOf"/>), so a tree reached through a link is the tree it leads to. The one rule two directories of this
    /// system are told one by: a leg's tree and its commit's, a worktree and the place git keeps for it - git lists each
    /// worktree's place, links followed, and the asked path's is told once - an agent's working directory and its work tree's
    /// root, and, where a way cannot be walked for what the walk alone says, told as spelt with why
    /// (<see cref="PlaceOrSpelling"/>): a build directory's tree and the tree asked (<see cref="LeadToOnePlaceOrAsWritten"/>)
    /// and a host copy's tree by its record's key (<see cref="Sync.HostCopyRecord.KeyOf"/>).
    /// </summary>
    /// <param name="fileSystem">Follows the links on each one's way.</param>
    /// <param name="left">One path.</param>
    /// <param name="right">The other.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="UntoldPathException">A place on the way of either could not be seen past (<see cref="IFileSystem.ResolveLinks(string)"/>).</exception>
    /// <exception cref="IOException">The way of either could not be walked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk the way of either.</exception>
    public static bool LeadToOnePlace(IFileSystem fileSystem, string left, string right, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return AreSame(left, right, comparison) || string.Equals(PlaceOf(fileSystem, left), PlaceOf(fileSystem, right), comparison);
    }

    /// <summary>
    /// Whether <paramref name="left"/> and <paramref name="right"/> lead to one place, by the one rule (<see cref="LeadToOnePlace"/>),
    /// where the way of either leads nowhere - its links leading round, a name on it the system takes nothing by - that one
    /// compared as written (<see cref="PlaceOrSpelling"/>): for a tree a record names that still names somewhere, as CMake
    /// compares a build directory's tree. A place on the way the walk could not see past is never compared as written here,
    /// which would take a tree for another's by what cannot be told: it is raised.
    /// </summary>
    /// <param name="fileSystem">Follows the links on each one's way.</param>
    /// <param name="left">One path.</param>
    /// <param name="right">The other.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="UntoldPathException">A place on the way of either could not be seen past (<see cref="IFileSystem.ResolveLinks(string)"/>).</exception>
    /// <exception cref="IOException">The way of either could not be walked for another reason.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk the way of either.</exception>
    public static bool LeadToOnePlaceOrAsWritten(IFileSystem fileSystem, string left, string right, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return AreSame(left, right, comparison) || string.Equals(Told(left), Told(right), comparison);

        string Told(string path)
        {
            var place = PlaceOrSpelling(fileSystem, path);

            if (place.Untold is { } untold)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(untold);
            }

            return place.Text;
        }
    }

    /// <summary>
    /// Where <paramref name="path"/>, a path of this system, leads (<see cref="PlaceOf"/>), or the path whole as spelt with why
    /// where its way cannot be walked for what the walk alone says: it leads nowhere (<see cref="Results.KnownCauses.LeadsNowhere"/>
    /// - links leading round, a name the system takes nothing by), or a place on it cannot be seen past
    /// (<see cref="UntoldPathException"/> - a share or a drive that does not answer, a directory that cannot be looked in),
    /// which is kept. The one owner of "the place a path leads to, or its spelling with why": every reader that tells a tree
    /// by where it leads and goes on without it where that cannot be told takes it here (<see cref="LeadToOnePlaceOrAsWritten"/>,
    /// the record of hosts' copies' keys and places) - never by every file failure, which is raised: a full disk, a denial
    /// past the walk, a place that moved while it was judged say nothing of where the path leads.
    /// </summary>
    /// <param name="fileSystem">Follows the links on its way.</param>
    /// <param name="path">The path.</param>
    /// <exception cref="IOException">Its way could not be walked for another reason.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public static PathPlace PlaceOrSpelling(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            return new PathPlace(PlaceOf(fileSystem, path), null, null);
        }
        catch (UntoldPathException ex)
        {
            return new PathPlace(Whole(path), Output.ReportText.Sentence(ex.Message), ex);
        }
        catch (Exception ex) when (Results.KnownCauses.LeadsNowhere(ex))
        {
            return new PathPlace(Whole(path), Output.ReportText.Sentence(ex.Message), null);
        }
    }

    /// <summary>
    /// Whether the way of <paramref name="path"/>, walked (<see cref="PlaceOrSpelling"/>), ends at nothing: it leads nowhere,
    /// or nothing is where it ends. False where a place on it cannot be seen past, which says nothing of its end. How a file
    /// system that follows links by the harness's own walk answers <see cref="IFileSystem.OpensNothing"/>.
    /// </summary>
    /// <param name="fileSystem">Follows the links on its way, and looks where it ends.</param>
    /// <param name="path">The path.</param>
    /// <exception cref="IOException">Its way could not be walked for another reason, or its end not looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way, or look at its end.</exception>
    internal static bool EndsAtNothing(IFileSystem fileSystem, string path)
        => PlaceOrSpelling(fileSystem, path) is { Untold: null } place && (place.Why is not null || fileSystem.KindOf(place.Text) == PathKind.None);

    /// <summary>
    /// Where <paramref name="path"/>, a path of this system, leads - every link on its way followed
    /// (<see cref="IFileSystem.ResolveLinks(string)"/>), whole, with no separator at its end: what <see cref="LeadToOnePlace"/>
    /// compares, kept by a caller that compares one path with many, so each is walked once (<see cref="LeadsTo"/>).
    /// </summary>
    /// <param name="fileSystem">Follows the links on its way.</param>
    /// <param name="path">The path.</param>
    /// <exception cref="UntoldPathException">A place on its way could not be seen past.</exception>
    /// <exception cref="IOException">Its way could not be walked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public static string PlaceOf(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return Whole(fileSystem.ResolveLinks(path));
    }

    /// <summary>
    /// Whether <paramref name="path"/> leads to the place of <paramref name="other"/>, <paramref name="otherPlace"/> as
    /// <see cref="PlaceOf"/> told it: the one rule (<see cref="LeadToOnePlace"/>), the other's walk taken once by its caller.
    /// </summary>
    /// <param name="fileSystem">Follows the links on its way.</param>
    /// <param name="path">The path.</param>
    /// <param name="other">The other path, as spelt.</param>
    /// <param name="otherPlace">Where the other leads (<see cref="PlaceOf"/>).</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="UntoldPathException">A place on its way could not be seen past.</exception>
    /// <exception cref="IOException">Its way could not be walked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public static bool LeadsTo(IFileSystem fileSystem, string path, string other, string otherPlace, StringComparison comparison)
        => AreSame(path, other, comparison) || string.Equals(PlaceOf(fileSystem, path), otherPlace, comparison);

    /// <summary>Whether <paramref name="candidate"/> is <paramref name="root"/> itself or lies beneath it.</summary>
    /// <param name="root">The directory.</param>
    /// <param name="candidate">Path being checked.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool IsInsideOrSame(string root, string candidate, StringComparison comparison)
        => AreSame(root, candidate, comparison) || IsStrictlyInside(root, candidate, comparison);

    /// <summary>
    /// <paramref name="path"/> whole, no separator after it: what two paths are compared by (<see cref="AreSame"/>), and what an
    /// index of paths is keyed by, so that the two never tell paths apart differently.
    /// </summary>
    /// <param name="path">A path of this system.</param>
    internal static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// The characters that separate a path's names on this system - either slash on Windows, <c>/</c> alone on Linux and
    /// macOS, where a <c>\</c> is a character a name may hold - as the runtime that makes every whole path here says: the
    /// one answer every reading of a path of this system's file system beneath a place takes, a rule's, a step's writes'
    /// and a containment's alike (<see cref="IsSeparator"/>, <see cref="Forward"/>).
    /// </summary>
    internal static readonly char[] Separators = [.. new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }.Distinct()];

    /// <summary>Whether <paramref name="character"/> separates a path's names on this system (<see cref="Separators"/>).</summary>
    internal static bool IsSeparator(char character) => Array.IndexOf(Separators, character) >= 0;

    /// <summary>
    /// <paramref name="path"/>, a path of this system, with each of its separators (<see cref="Separators"/>) written
    /// <c>/</c>: on Linux and macOS as it is, a <c>\</c> in it a character of a name - <c>a\b</c> one name there, never
    /// <c>a</c> and <c>b</c>.
    /// </summary>
    /// <param name="path">The path, as this system spells it.</param>
    internal static string Forward(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Replace(Path.DirectorySeparatorChar, '/');
    }
}

/// <summary>
/// Where a path leads, as <see cref="PathContainment.PlaceOrSpelling"/> tells it: the place, every link on its way followed,
/// or the path as spelt where that could not be told, with why.
/// </summary>
/// <param name="Text">The place, or the path whole as spelt.</param>
/// <param name="Why">Why the path is told as spelt, as a sentence; <see langword="null"/> where it was walked.</param>
/// <param name="Untold">The place on its way the walk could not see past, where that is why.</param>
public sealed record PathPlace(string Text, string? Why, UntoldPathException? Untold);
