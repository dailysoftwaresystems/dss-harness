using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing;

/// <summary>
/// The files a test invocation's declared paths name under the directory they are relative to - files, directories and
/// patterns, each expanded as <c>args</c> entries are - found the one way both readers of such a list find them: what
/// <c>keepOnFailure</c> keeps out of the build directory, and what <c>results</c> reads out of the run's results
/// directory. Never through a link, and never refused: the verdict is reached, and what an entry could not give is
/// named.
/// </summary>
/// <param name="Files">Each file the entries name, relative to the directory with forward slashes, each once, in ordinal order.</param>
/// <param name="NamedNothing">Each entry, as declared, that names nothing - said, not refused, for the failure may have been before it was written.</param>
/// <param name="Links">Each file or directory an entry named that is a link, or lies beneath one, named as <see cref="Files"/> names one.</param>
/// <param name="Unreadable">Each entry's path that could not be read, named as <see cref="Files"/> names one.</param>
/// <param name="UnreadableDirectories">Each directory a walk passed by because it could not be read, where an entry could have named what it holds.</param>
internal sealed record DeclaredFiles(
    IReadOnlyList<string> Files,
    IReadOnlyList<string> NamedNothing,
    IReadOnlyList<string> Links,
    IReadOnlyList<string> Unreadable,
    IReadOnlyList<string> UnreadableDirectories)
{
    /// <summary>
    /// Each path the listing for a pattern met that no pattern reads (<see cref="GlobPattern.Unread"/>: a name of white space
    /// alone in it) - a file, or a directory it could not read - with why: whether an entry's pattern names it cannot be
    /// asked, so it is neither found nor passed by unsaid. Each once, in ordinal order.
    /// </summary>
    public IReadOnlyList<UnreadName> Unnamed { get; init; } = [];

    /// <summary>
    /// Finds what <paramref name="declared"/> names under <paramref name="directory"/>: a plain entry's file, every file
    /// beneath a directory it names, and every file a pattern matches - the directory listed once however many patterns
    /// name it, a directory beneath it that cannot be read passed by and named where an entry could have named what it
    /// holds, and a link on the way from <paramref name="linkRoot"/> named and never followed.
    /// </summary>
    /// <param name="fileSystem">Lists the directory.</param>
    /// <param name="declared">The entries, as the invocation declares them.</param>
    /// <param name="paths">The leg's directories, which fill the names an entry may use.</param>
    /// <param name="directory">The directory every entry is relative to.</param>
    /// <param name="linkRoot">Where the walk for a link on the way to a file starts: the tree the work writes, where the directory is in it.</param>
    /// <param name="setting">What to call the setting where an entry's name is filled in.</param>
    /// <param name="folder">
    /// What a file of the directory is named by in a folder that is one of several such directories, as each test application's
    /// is where <c>dotnet test</c> gives it one (<see cref="DotnetTest.FromItsFolder"/>), which a plain entry names as well,
    /// where it names nothing in the directory itself - a pattern of names alone finds them at any depth; none where the
    /// directory holds no such folder.
    /// </param>
    public static DeclaredFiles Find(
        IFileSystem fileSystem,
        IReadOnlyList<string> declared,
        LegPaths paths,
        string directory,
        string linkRoot,
        string setting,
        Func<string, string?>? folder = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(linkRoot);

        directory = Path.TrimEndingDirectorySeparator(SpeltPath.ByName(directory));

        var namedNothing = new List<string>();
        var links = new List<string>();
        var unreadable = new List<string>();
        var unreadableDirectories = new List<string>();

        // What a walk finds is below what is walked as it is spelt: nothing is asked of where a name that a test run chose leads.
        string Below(string found) => Found(SpeltPath.Relative(directory, found, StringComparison.Ordinal));

        // A directory beneath what a walk lists that cannot be read is passed by, and named once where an entry could have
        // named what it holds: what it holds was asked for and not reached, and the files beside it are reached all the same.
        void PassedBy(string under)
        {
            var relative = Below(under);

            if (!unreadableDirectories.Contains(relative, StringComparer.Ordinal))
            {
                unreadableDirectories.Add(relative);
            }
        }

        // The directories the listing of the whole directory passed by, which each pattern is asked about.
        var unlisted = new List<string>();

        // Each path the listing met that no pattern reads, with why: no pattern can be asked of it, so it is said.
        var unnamed = new SortedDictionary<string, string>(StringComparer.Ordinal);

        bool Asked(string relative)
        {
            if (GlobPattern.Unread(relative) is not { } why)
            {
                return true;
            }

            unnamed.TryAdd(relative, GlobPattern.Cause(why));
            return false;
        }

        // Every file the entries name, each once, in the one order on every machine.
        var matched = new SortedSet<string>(StringComparer.Ordinal);

        // The directory's files, listed once however many patterns name them: a build tree can hold a hundred thousand
        // files, and the walk is the expensive half of matching a pattern against it.
        List<(string Relative, string File)>? listed = null;

        List<(string Relative, string File)> List()
            => listed ??=
            [
                .. fileSystem
                    .EnumerateReachableFiles(directory, (passed, _) => unlisted.Add(passed))
                    .Select(file => (Relative: Below(file), File: file))
                    .Where(entry => Asked(entry.Relative)),
            ];

        foreach (var entry in declared)
        {
            string expanded;

            try
            {
                expanded = LegPathNames.Expand(entry, paths, setting);
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught))
            {
                // A name nothing fills in, refused everywhere else, is said here: the verdict is already reached.
                namedNothing.Add(entry);
                continue;
            }

            if (!Within(directory, expanded, out var relative))
            {
                namedNothing.Add(entry);
                continue;
            }

            try
            {
                if (IsPattern(relative, out var pattern))
                {
                    if (pattern is null)
                    {
                        // What a name filled in made of the entry is no pattern: it names nothing, and the verdict stands.
                        namedNothing.Add(entry);
                        continue;
                    }

                    var found = List().Where(file => pattern.Matches(file.Relative)).Select(file => file.Relative).ToList();

                    // A directory the listing passed by is named where the pattern could have named what it holds, and
                    // no other.
                    var reachable = unlisted
                        .Where(passed => Below(passed) is var under
                            && Asked(under) && pattern.Overlaps(GlobPattern.Below(under)))
                        .ToList();

                    reachable.ForEach(PassedBy);

                    if (found.Count == 0 && reachable.Count == 0)
                    {
                        namedNothing.Add(entry);
                    }

                    matched.UnionWith(found);
                }
                else
                {
                    var full = SpeltPath.ByName(relative, directory);
                    string? link;

                    // Never through a link, wherever on the way from the root it stands. A path no file can be at for any
                    // process - a name the system takes no file by, a link that leads round - names nothing, as the look
                    // at it tells it (KnownCauses.TheAskersPath), never a file the disk would not give.
                    try
                    {
                        link = UnfollowedFiles.LinkOnTheWay(fileSystem, linkRoot, full, itself: true);
                    }
                    catch (Exception ex) when (KnownCauses.TheAskersPath(ex))
                    {
                        namedNothing.Add(entry);
                        continue;
                    }

                    if (link is not null)
                    {
                        links.Add(relative);
                    }
                    else if (fileSystem.IsFileOrUnlooked(full))
                    {
                        matched.Add(relative);
                    }
                    else if (fileSystem.IsDirectoryOrUnlooked(full))
                    {
                        // Walked as the patterns' listing is: one subdirectory that cannot be read is passed by and
                        // named, never the whole entry lost with it.
                        matched.UnionWith(fileSystem
                            .EnumerateReachableFiles(full, (passed, _) => PassedBy(passed))
                            .Select(Below));
                    }
                    else if (folder is not null)
                    {
                        // As the directory's own file system names a file, as the look at it above does.
                        var comparison = PathCase.ComparisonOf(PathCase.In(fileSystem, directory));
                        var apart = List().Where(file => folder(file.Relative) is { } within && IsOrHolds(relative, within, comparison)).Select(file => file.Relative).ToList();

                        // Any folder the listing passed by may be one that holds it.
                        unlisted.ForEach(PassedBy);

                        if (apart.Count == 0 && unlisted.Count == 0)
                        {
                            namedNothing.Add(entry);
                        }

                        matched.UnionWith(apart);
                    }
                    else
                    {
                        namedNothing.Add(entry);
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                unreadable.Add(relative);
            }
        }

        return new DeclaredFiles([.. matched], namedNothing, links, unreadable, unreadableDirectories)
        {
            Unnamed = [.. unnamed.Select(each => new UnreadName(each.Key, each.Value))],
        };
    }

    /// <summary>
    /// Whether <paramref name="declared"/> name <paramref name="file"/>, as <see cref="Find"/> would find it under
    /// <paramref name="directory"/> were it there: a plain entry that is it, or a directory that holds it, compared as the
    /// directory's file system finds one - by which <see cref="Find"/> finds it - or a pattern it matches, never where no
    /// pattern reads its path (<see cref="GlobPattern.Reads"/>), as <see cref="Find"/> finds none such - it says each it
    /// meets (<see cref="Unnamed"/>), so the false said here unsaid is the answer that agrees with it. Nothing is listed
    /// or read: for what is to be written there, before it is.
    /// </summary>
    /// <param name="names">
    /// How the directory's file system compares names, asked once of it, or of the nearest directory of it that exists
    /// where it is not made yet (<see cref="PathCase.Nearest"/>).
    /// </param>
    /// <param name="declared">The entries, as the invocation declares them.</param>
    /// <param name="paths">The leg's directories, which fill the names an entry may use.</param>
    /// <param name="directory">The directory every entry is relative to.</param>
    /// <param name="file">The file, whole.</param>
    /// <param name="setting">What to call the setting where an entry's name is filled in.</param>
    public static bool Names(StringComparer names, IReadOnlyList<string> declared, LegPaths paths, string directory, string file, string setting)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        directory = Path.TrimEndingDirectorySeparator(SpeltPath.ByName(directory));

        var comparison = PathCase.ComparisonOf(names);

        // Named as Find names what its walk finds, never by the configuration's reading an entry is read by: the directory
        // itself, and what is outside it, are named by no entry - one on another root, which SpeltPath.Relative gives as
        // itself, asked so before it is put in Find's form, which drops the separators a share or a device's prefix begins
        // with and would read the rest as a path below the directory.
        var spelt = SpeltPath.Relative(directory, SpeltPath.ByName(file), comparison);

        if (PlatformPaths.IsRootedOnAnyPlatform(spelt))
        {
            return false;
        }

        var relative = Found(spelt);

        if (relative is "." or ".." || relative.StartsWith("../", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var entry in declared)
        {
            string expanded;

            try
            {
                expanded = LegPathNames.Expand(entry, paths, setting);
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught))
            {
                continue;
            }

            if (Within(directory, expanded, out var named)
                && (IsPattern(named, out var pattern)
                    ? pattern is not null && GlobPattern.Reads(relative) && pattern.Matches(relative)
                    : IsOrHolds(named, relative, comparison)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="named"/>, a plain entry, is <paramref name="file"/> or a directory that holds it.</summary>
    private static bool IsOrHolds(string named, string file, StringComparison comparison) => file.Equals(named, comparison) || file.StartsWith(named + "/", comparison);

    /// <summary>
    /// Whether an entry, from its directory with its names filled in, is a pattern, never a path as it is written: one that
    /// holds no wildcard, no choice and no class is a path, and so is one a name filled in left a brace or a bracket of that
    /// nothing closes. A <c>!</c> that begins it here began no entry as it was written, which the configuration's check
    /// refuses, and is a character of a name.
    /// </summary>
    /// <param name="relative">The entry.</param>
    /// <param name="pattern">The pattern; null where it is a path, or a pattern a name filled in left unreadable, which names nothing.</param>
    private static bool IsPattern(string relative, out GlobPattern? pattern)
    {
        pattern = GlobPattern.IsGlob(relative) ? GlobPattern.Read(relative).Read : null;

        return pattern is not null || GlobPattern.IsPattern(relative);
    }

    /// <summary>
    /// A file from the directory, as <see cref="SpeltPath.Relative"/> says it, named as <see cref="Find"/> names what its walk
    /// finds and <see cref="Names"/> the file it is asked of: as this system names a path (<see cref="PathPatterns.NormalizePath"/>,
    /// through <see cref="PathContainment.Forward"/>), never by the configuration's reading - on Linux and macOS a <c>\</c> is
    /// a character of a name a run wrote, so <c>a\b.trx</c> is one file. A path from outside climbs (<c>..</c>). One on
    /// another root, which <see cref="SpeltPath.Relative"/> gives as itself, is never given here: that form drops the
    /// separators a share or a device's prefix begins with (<c>\\?\</c>), and would read what is left as a path below.
    /// </summary>
    /// <param name="relative">The file from the directory, as <see cref="SpeltPath.Relative"/> says it, on the directory's root.</param>
    private static string Found(string relative) => PathPatterns.NormalizePath(relative);

    /// <summary>
    /// Whether <paramref name="expanded"/> names something under <paramref name="directory"/>, and what it names there, in
    /// the one spelling both sides agree on; false for the directory itself, which no entry names, and for an absolute path
    /// on another root, which names nothing under this one however it is spelled.
    /// </summary>
    private static bool Within(string directory, string expanded, out string relative)
    {
        if (!PlatformPaths.IsRootedOnAnyPlatform(expanded))
        {
            relative = PathPatterns.Normalize(expanded);
        }
        else
        {
            var beneath = Path.GetRelativePath(directory, expanded);

            // Another drive, or a share: no path of .. segments leads there, and the whole path back - still rooted -
            // would be taken for relative and read as if it were under this one.
            if (PlatformPaths.IsRootedOnAnyPlatform(beneath)
                || beneath.Split(PathContainment.Separators).Any(segment => segment == ".."))
            {
                relative = PathPatterns.Normalize(expanded);
                return false;
            }

            relative = PathPatterns.Normalize(beneath);
        }

        return relative.Length > 0 && relative != ".";
    }
}
