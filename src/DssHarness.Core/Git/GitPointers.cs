using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// Whether something in a tree would lead git to another machine as git looks through it: a <c>.git</c> below its root that names a
/// git directory on a share, or whose <c>commondir</c> names one. Git looks there to tell whether a repository stands in
/// the directory, whatever it was asked, and Windows signs the user in at the machine a mere look names. The one reading of it.
/// </summary>
/// <remarks>
/// Measured on Windows with git 2.56.0.windows.4 and a listener on this machine: <c>git status</c> and <c>git ls-files --others</c>
/// ask a share a <c>commondir</c> names, and one a <c>.git</c> file names where <c>safe.directory</c> lets every directory be.
/// </remarks>
internal static class GitPointers
{
    /// <summary>The file by which a git directory names the one that holds what it shares.</summary>
    private const string CommonDirectoryFile = "commondir";

    /// <summary>How many directories are listed in about the time git takes to say which it ignores: it is asked once for each so many.</summary>
    private const int ListedInAnAnswer = 500;

    /// <summary>
    /// The first <c>.git</c> below <paramref name="tree"/> that leads to another machine, or of which that cannot be told; null where none
    /// does. Every directory git would enter is listed once, those of one depth beside each other - none in a git directory, none reached through a link
    /// and none in the trees given, whose own <c>.git</c> is read all the same.
    /// </summary>
    /// <param name="fileSystem">Lists the tree and reads what is found, looking at nothing it names on a share.</param>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="apart">Trees below it that are pinned themselves, which git takes for repositories of their own.</param>
    /// <param name="writes">Whether the work writes a place, whole, and by which place of its own: a way below that one can be a link of its making.</param>
    /// <param name="unentered">
    /// Those of the directories given, by their paths from the tree parted by <c>/</c>, that git does not enter, each with the file whose rule says so: asked of each at most
    /// once, and of none in a tree of few directories. Null where git enters every one.
    /// </param>
    /// <param name="kept">What git answered of them in the walks before, and keeps what it answers now; null where nothing is kept.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <exception cref="IOException">The tree could not be listed.</exception>
    public static async Task<string?> LeadingAwayAsync(
        IFileSystem fileSystem,
        string tree,
        IReadOnlySet<string> apart,
        Func<string, WrittenAnswer> writes,
        Func<IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>>? unentered,
        UnenteredDirectories? kept,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        List<string> level = [tree];
        var answers = (unentered is null ? null : kept?.Standing()) ?? UnenteredAnswers.None;

        // Those listed that git was not asked of.
        var listed = new List<string>();

        while (level.Count > 0)
        {
            if (unentered is not null)
            {
                // What was listed first: one ignored takes all that is below it out of the level, unasked.
                if (listed.Count > 0 && listed.Count + level.Count(Unasked) >= ListedInAnAnswer)
                {
                    await AskAsync(listed).ConfigureAwait(false);

                    var left = listed.Where(IsLeft).ToHashSet(StringComparer.Ordinal);
                    level = left.Count == 0 ? level : [.. level.Where(directory => !IsIn(directory, left))];
                    listed.Clear();
                }

                if (level.Where(Unasked).ToList() is { Count: >= ListedInAnAnswer } unasked)
                {
                    await AskAsync(unasked).ConfigureAwait(false);
                }

                // git looks whether an ignored directory is a repository, and no further.
                if (Leading(level.Where(IsLeft).Select(directory => Path.Combine(directory, GitFile.Name))) is { } ignored)
                {
                    return ignored;
                }

                level = [.. level.Where(directory => !IsLeft(directory))];
                listed.AddRange(level.Where(Unasked));
            }

            var met = new IReadOnlyList<string>[level.Count];
            var at = level;
            _ = Parallel.For(0, level.Count, new ParallelOptions { CancellationToken = cancellationToken }, one => met[one] = fileSystem.GitEntriesAndDirectories(at[one]));
            var git = new List<string>();
            var next = new List<string>();

            for (var one = 0; one < met.Length; one++)
            {
                foreach (var entry in met[one])
                {
                    if (GitFile.Names(entry))
                    {
                        // The tree's own is the one git is given.
                        if (at[one] != tree)
                        {
                            git.Add(entry);
                        }
                    }
                    else if (apart.Contains(entry))
                    {
                        git.Add(Path.Combine(entry, GitFile.Name));
                    }
                    else
                    {
                        next.Add(entry);
                    }
                }
            }

            if (Leading(git) is { } leading)
            {
                return leading;
            }

            level = next;
        }

        return null;

        string From(string directory) => PathContainment.Forward(Path.GetRelativePath(tree, directory));

        // The root is entered whatever is ignored.
        bool Unasked(string directory) => directory != tree && !answers.Left.ContainsKey(From(directory));

        bool IsLeft(string directory) => answers.Left.Count > 0 && answers.Left.GetValueOrDefault(From(directory));

        async Task AskAsync(List<string> directories)
        {
            IReadOnlyList<string> asked = [.. directories.Select(From)];

            answers = kept is not null
                ? await kept.AskAsync(asked, answers, unentered!).ConfigureAwait(false)
                : answers.With(asked, await unentered!(asked).ConfigureAwait(false));
        }

        bool IsIn(string directory, IReadOnlySet<string> left)
        {
            for (var above = directory; above is not null && above.Length > tree.Length; above = Path.GetDirectoryName(above))
            {
                if (left.Contains(above))
                {
                    return true;
                }
            }

            return false;
        }

        string? Leading(IEnumerable<string> entries)
        {
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (LeadsAway(fileSystem, tree, entry, writes))
                {
                    return entry;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Whether the <c>.git</c> at <paramref name="at"/> leads to another machine - by the name of the git directory it names, by a link of the work's making on
    /// the way there, or by what that directory names as its common one - or that cannot be told. The one rule of it, for git's
    /// own look and for each of the tool's (<see cref="NestedRepository.IsUnlooked"/>): nothing at the end of such a way is looked at for it.
    /// </summary>
    /// <param name="fileSystem">Reads the file, and looks at the way.</param>
    /// <param name="tree">The root of the tree it is in, whole.</param>
    /// <param name="at">The <c>.git</c>, whole.</param>
    /// <param name="writes">Whether the work writes a place, whole, and by which place of its own.</param>
    public static bool LeadsAway(IFileSystem fileSystem, string tree, string at, Func<string, WrittenAnswer> writes)
    {
        try
        {
            return Leads(fileSystem, tree, at, writes);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // One the tool cannot read, git may.
            return true;
        }
    }

    private static bool Leads(IFileSystem fileSystem, string tree, string at, Func<string, WrittenAnswer> writes)
    {
        var directory = Path.GetDirectoryName(at)!;
        string git;

        switch (fileSystem.KindOf(at))
        {
            case PathKind.None:
                return false;
            case PathKind.Directory:
                git = at;
                break;
            case PathKind.File when Small(fileSystem, directory, at) is { } content:
                if (GitFile.Named(content, directory) is not { } named)
                {
                    return false;
                }

                if (IsAway(fileSystem, named, tree))
                {
                    return true;
                }

                git = named;
                break;
            default:
                return true;
        }

        if (!fileSystem.IsDirectoryOrUnlooked(git))
        {
            return false;
        }

        // Git reads more there than what tells a repository: its configuration, its index, its refs, the objects it borrows (measured with git
        // 2.56, of a directory the index records a submodule at: config, packed-refs, refs/heads and the branch's file, index and info/exclude).
        if (OperatingSystem.IsWindows() && ReachesAway(fileSystem, tree, git, writes))
        {
            return true;
        }

        var file = Path.Combine(git, CommonDirectoryFile);

        if (fileSystem.KindOf(file) != PathKind.File)
        {
            return false;
        }

        // As git reads it: the whole file less the line ends at its end, from the git directory it stands in.
        if (Small(fileSystem, git, file) is not { } said
            || SpeltPathOf(Encoding.UTF8.GetString(said).TrimEnd('\r', '\n'), git) is not { } common
            || IsAway(fileSystem, common, tree))
        {
            return true;
        }

        return OperatingSystem.IsWindows() && writes(common).Writes && fileSystem.IsDirectoryOrUnlooked(common) && ReachesAway(fileSystem, tree, common, writes);
    }

    /// <summary>
    /// Whether anything in the git directory <paramref name="git"/> leads to another machine: a link anywhere in it, or an object directory it borrows
    /// from, and so on from each directory of the work's that one of those leads to, as git goes on from there. Each directory is listed once, and each
    /// store's own file read once, however many lead to them. What the work does not write is a person's own, and not gone into.
    /// </summary>
    /// <exception cref="IOException">A directory or a file on the way could not be read, or names a place no reader can tell.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one, which git may still open a file in by its name.</exception>
    private static bool ReachesAway(IFileSystem fileSystem, string tree, string git, Func<string, WrittenAnswer> writes)
    {
        var (listed, asked) = (new HashSet<string>(PathCase.Comparer), new HashSet<string>(PathCase.Comparer));
        var (directories, stores) = (new Stack<string>(), new Stack<string>());

        if (!Take(git, store: false) || !Take(Path.Combine(git, "objects"), store: true))
        {
            return true;
        }

        while (true)
        {
            if (directories.TryPop(out var directory))
            {
                foreach (var (entry, link) in fileSystem.LinksAndDirectories(directory))
                {
                    if (!link)
                    {
                        if (listed.Add(entry))
                        {
                            directories.Push(entry);
                        }
                    }
                    else if (!Take(entry, store: false))
                    {
                        return true;
                    }
                }
            }
            else if (stores.TryPop(out var store))
            {
                if (Borrowed(fileSystem, store, tree).Any(named => !Take(named, store: true)))
                {
                    return true;
                }
            }
            else
            {
                return false;
            }
        }

        // False where it is on another machine; else what it leads to is looked through in its turn.
        bool Take(string place, bool store)
        {
            if (Followed(fileSystem, place, tree) is not { } at)
            {
                return false;
            }

            if ((IsIn(git, at) || IsIn(tree, at) || writes(at).Writes) && fileSystem.IsDirectoryOrUnlooked(at))
            {
                if (listed.Add(at))
                {
                    directories.Push(at);
                }

                if (store && asked.Add(at))
                {
                    stores.Push(at);
                }
            }

            return true;
        }

        static bool IsIn(string directory, string place)
            => PathContainment.AreSame(directory, place, PathCase.Compared) || PathContainment.IsBelow(directory, place, PathCase.Compared);
    }

    /// <summary>The object directories the one at <paramref name="objects"/> borrows from, as its own file names them.</summary>
    /// <exception cref="IOException">The file could not be read, is on another machine, or names a place no reader can tell.</exception>
    private static IReadOnlyList<string> Borrowed(IFileSystem fileSystem, string objects, string tree)
    {
        var named = Path.Combine(objects, GitAlternates.Information, GitAlternates.FileName);
        var file = Followed(fileSystem, named, tree) ?? throw new IOException($"'{named}' is on another machine.");

        if (fileSystem.KindOf(file) != PathKind.File)
        {
            return [];
        }

        try
        {
            return Small(fileSystem, Path.GetDirectoryName(file)!, file) is { } said ? GitAlternates.Named(said, objects) : throw new IOException($"'{file}' is larger than git's alternates are.");
        }
        catch (ArgumentException ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    /// <summary>How many links the system follows on one way before it gives up.</summary>
    private const int LinksFollowed = 63;

    /// <summary>
    /// Whether <paramref name="place"/>, which a file the work can have written names, is on another machine: by its name, or by where a link on
    /// the way to it or at it says it leads - each link read and never followed, so nothing is asked of that machine. One that says no place a path
    /// can name, and more than the system follows, is taken for one that leads there. Nowhere but on Windows, which signs the user in at a machine a look names.
    /// </summary>
    /// <param name="fileSystem">Looks at each name on the way.</param>
    /// <param name="place">The place, whole.</param>
    /// <param name="from">A place of the tree's own, whole: what is on its share is on none other.</param>
    /// <exception cref="IOException">The way could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    internal static bool IsAway(IFileSystem fileSystem, string place, string from) => OperatingSystem.IsWindows() && Followed(fileSystem, place, from) is null;

    /// <summary>Where <paramref name="place"/> is once each link on the way is read, itself where none is; null where it is on another machine (<see cref="IsAway"/>).</summary>
    private static string? Followed(IFileSystem fileSystem, string place, string from)
    {
        for (var followed = 0; followed <= LinksFollowed; followed++)
        {
            if (NestedRepository.IsOnAnotherShare(place, from))
            {
                return null;
            }

            var root = Path.GetPathRoot(place)!;
            var names = place[root.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            var at = root;
            string? led = null;

            for (var name = 0; name < names.Length && led is null; name++)
            {
                var next = Path.Combine(at, names[name]);

                switch (fileSystem.KindOf(next))
                {
                    case PathKind.None:
                        return place;
                    case PathKind.Link when LinkPaths.TargetOf(next) is { Kind: not LinkTargetKind.MountedVolume } target:
                        if (target.Kind == LinkTargetKind.NoPlace)
                        {
                            return null;
                        }

                        led = Path.Join(Path.GetFullPath(target.Path, at), string.Join('\\', names[(name + 1)..]));
                        break;
                    default:
                        at = next;
                        break;
                }
            }

            if (led is null)
            {
                return place;
            }

            place = Path.TrimEndingDirectorySeparator(led);
        }

        return null;
    }

    /// <summary>Whether a link the work can have made is on the way to <paramref name="place"/>, or at it: what is reached by one says nothing of the place named.</summary>
    /// <param name="fileSystem">Looks at the way, and at nothing past a link on it.</param>
    /// <param name="tree">The root of the pinned tree it is read in, whole.</param>
    /// <param name="place">The place, whole.</param>
    /// <param name="writes">Whether the work writes a place, whole, and by which place of its own.</param>
    /// <exception cref="IOException">The way could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    internal static bool IsLedByTheWork(IFileSystem fileSystem, string tree, string place, Func<string, WrittenAnswer> writes)
        => PathContainment.IsBelow(tree, place, PathCase.Compared)
            ? UnfollowedFiles.LinkOnTheWay(fileSystem, tree, place, itself: true) is not null
            : writes(place) is { Writes: true } written && !(written.Holding is { } held
                && (PathContainment.AreSame(held, place, PathCase.Compared)
                    || (PathContainment.IsBelow(held, place, PathCase.Compared) && UnfollowedFiles.LinkOnTheWay(fileSystem, held, place, itself: true) is null)));

    private static string? SpeltPathOf(string said, string from) => said.Length == 0 ? from : Execution.SpeltPath.Whole(said, from);

    /// <summary>The file whole, reached through no link; null where it is larger than git reads a <c>.git</c> file.</summary>
    private static byte[]? Small(IFileSystem fileSystem, string within, string file)
    {
        using var opened = UnfollowedFiles.OpenRead(fileSystem, within, file);
        var buffer = new byte[GitFile.Largest + 1];
        var read = opened.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);

        return read > GitFile.Largest ? null : buffer[..read];
    }
}
