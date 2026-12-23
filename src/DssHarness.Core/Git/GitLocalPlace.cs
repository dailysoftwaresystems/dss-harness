using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// What a git's places of an address are worked out with: the home it reads a leading <c>~</c> as
/// (<see cref="Platform.GitHome"/>), null where it reads none; the path a <c>.git</c> file at a path says, as git reads one
/// (<see cref="GitFile.Followed"/>) - null where the path holds no such file; where the system opens a path handed it
/// as it stands, read from a directory where it is not whole (<see cref="FileSystem.IFileSystem.Opened"/>), as git hands
/// the system each path it opens, with each directory a name of it is looked up in on the way; what is at a place itself
/// (<see cref="FileSystem.IFileSystem.KindOf(string)"/>); and whether it is a special file
/// (<see cref="FileSystem.IFileSystem.IsSpecialFile"/>), told without opening it.
/// </summary>
/// <param name="Home">The home git reads a leading <c>~</c> as; null where it reads none.</param>
/// <param name="Followed">The path a <c>.git</c> file at a path says, as git reads it; null where none is there.</param>
/// <param name="Opened">
/// Where the system opens a path handed it as it stands, read from a directory where it is not whole, and each directory a
/// name of it is looked up in on the way.
/// </param>
/// <param name="Kind">What is at a place itself, a link as itself.</param>
/// <param name="Special">Whether what the system opens at a place is a FIFO, a device or a socket, told without opening it.</param>
/// <param name="GitOnWindows">Whether git runs on Windows, where an address that starts with a drive's name is a path (<see cref="GitTransport.Of"/>).</param>
internal sealed record GitPlacing(
    string? Home,
    Func<string, string?> Followed,
    Func<string, string, OpenedPath> Opened,
    Func<string, PathKind> Kind,
    Func<string, bool> Special,
    bool GitOnWindows);

/// <summary>
/// The places git may open for an address it reaches as a path on this machine, or for a file a command line names
/// (<see cref="GitLocalPlace.Of"/>, <see cref="GitLocalPlace.File"/>), and the directories on its way; or why the tool cannot
/// work them out.
/// </summary>
/// <param name="Whole">The path itself, where the system opens it as git hands it; null where it cannot be placed.</param>
/// <param name="Relative">Whether git read it from where it is asked or the work tree's top: a path it was given that is not whole.</param>
/// <param name="Top">The work tree's top, where the system opens it: what a path git reads from it is held within; null where it cannot be placed.</param>
/// <param name="Places">Each place git may open for it, where the system opens it: each its repository opening tries, and where a <c>.git</c> file at one leads; a file's own.</param>
/// <param name="Ways">
/// Each directory a name of any of them is looked up in on the way, with no link on the way to it, in the order met
/// (<see cref="FileSystem.OpenedPath.LookedIn"/>), as the walk reached it - its path made only where it is said: one whose
/// names may change - a link put or turned there, a <c>..</c> after it then landing elsewhere - may move where git opens
/// it, whatever the places are now; each weighed a name at a time from where the one above it stands
/// (<see cref="WorkWritten"/>), the first one a work writes the one said.
/// </param>
/// <param name="Unplaced">Why the tool cannot work out where git opens it; null where it can.</param>
/// <param name="Entered">
/// For a repository, why git's opening of it over the tree's mirror (<see cref="GitLocalPlace.Of"/>'s <c>mirrorGit</c>)
/// may enter what the mirror holds as the work's own files and not by its rules of a git directory: a file not named
/// <c>.git</c> at a place it tries, which it takes for a <c>.git</c> file and follows, a directory not named <c>.git</c>
/// that holds a <c>HEAD</c> and may be a git directory, or a link the tool did not follow, which git's opening would;
/// null where every place it may enter is one the mirror holds so - its own git, a <c>.git</c> directory, or a
/// <c>.git</c> file the mirror copied and judged - or none.
/// </param>
internal sealed record GitPlaced(string? Whole, bool Relative, string? Top, IReadOnlyList<string> Places, IReadOnlyList<WalkedPath> Ways, string? Unplaced, string? Entered = null);

/// <summary>
/// Where git opens a repository it reaches as a path on this machine (<see cref="GitTransport.Of"/> says <c>file</c>),
/// worked out as git works it out - the one owner of it. The address is read as git's <c>connect.c</c> reads one
/// (<c>parse_connect_url</c>): a URL decoded of its <c>%</c> escapes (<c>url_decode</c>, git's <c>url.c</c>) and a
/// <c>file://</c> URL's host passed over - where the system reads a path that starts with two separators as a share on a
/// host, as Windows does, it is that share - a drive after it kept whole; a path's leading <c>~</c> as git's
/// <c>interpolate_path</c> (<c>path.c</c>) reads it; a relative path from the work tree's top, where git runs every command
/// that reaches a remote, its <c>setup.c</c> having moved there; and each place git's <c>enter_repo</c> (<c>setup.c</c>,
/// as <c>upload-pack</c> and <c>receive-pack</c> open a repository) tries, in its order - <c>&lt;p&gt;/.git</c>,
/// <c>&lt;p&gt;</c>, <c>&lt;p&gt;.git/.git</c>, <c>&lt;p&gt;.git</c> - with where a <c>.git</c> file at any of them leads, a
/// relative path it says joined to the path tried up to its last <c>/</c> (<c>read_gitfile</c>). Each is placed where the system
/// opens it as git hands it (<see cref="GitPlacing.Opened"/>): on Linux and macOS a name at a time, a <c>..</c> after a link
/// taken after the link is followed, as <c>stat</c> and <c>chdir</c> take it, never off the text; on Windows made whole
/// first, as Win32 makes a path - each directory a name is looked up in on the way kept with them (<see cref="GitPlaced.Ways"/>);
/// a path by a device's prefix as the place on the drive or the share it names, which Win32 hands it on to
/// (<see cref="PlatformPaths.WindowsUndeviced"/>). A file a command line names is placed the same way, the name
/// alone (<see cref="File"/>). What it cannot place - a share on a host, a device's path that names no drive and no share,
/// a path from a root its text cannot place (<see cref="PlatformPaths.Root"/>), a user's home by name, a home git
/// reads none of, a bracketed host, escapes that spell no UTF-8, a path a drive alone makes relative, a path that cannot be
/// made whole, links that cannot be followed, a <c>..</c> past a place the walk does not look into, a place the walk cannot see
/// past (<see cref="UntoldPathException"/>), a <c>.git</c> file that cannot be read - is said, never passed: what would hand git the address refuses it, the place
/// named, and nothing else of the work ends for it.
/// </summary>
internal static class GitLocalPlace
{
    /// <summary>The start of an address of a repository at a path on this machine (git's <c>file</c> scheme).</summary>
    private const string FileScheme = "file://";

    /// <summary>What git's <c>enter_repo</c> appends to a path, each in turn, to find the repository it opens.</summary>
    private static readonly string[] Tried = ["/.git", string.Empty, ".git/.git", ".git"];

    /// <summary>The file a git directory holds that <c>is_git_directory</c> reads (<c>validate_headref</c>): no directory without one is taken for a repository.</summary>
    private const string Head = "HEAD";

    /// <summary>
    /// The places git may open for <paramref name="address"/>, an address it reaches as a path on this machine, from a work
    /// tree whose top is <paramref name="top"/> - or why the tool cannot work them out - and why its opening there, over the
    /// tree's mirror, may enter what the mirror holds as the work's own files (<see cref="GitPlaced.Entered"/>): each place
    /// <c>enter_repo</c> tries, in its order, taken as git takes it - the first that is a regular file, as <c>stat</c> sees
    /// it, which <c>read_gitfile</c> reads whatever it is called, or a directory <c>is_git_directory</c> takes, whose
    /// <c>HEAD</c> it reads - so a file not named <c>.git</c> at a place it tries, a directory not named <c>.git</c> that
    /// holds a <c>HEAD</c>, and a link the tool did not follow, which git's opening would, are said, for the mirror holds
    /// each as the work's own inodes, its configuration and hooks among them; the mirror's own git - under
    /// <paramref name="mirrorGit"/>, or the top's <c>.git</c>, which the mirror makes its link to it - a <c>.git</c>
    /// directory, which the mirror holds by its rules of a git directory, and a <c>.git</c> file the mirror copied and
    /// judged, which it leaves out where it leads elsewhere, are not, though git may pass any of them.
    /// </summary>
    /// <param name="address">The address, as git lists it.</param>
    /// <param name="top">The work tree's top, whole: where git reads a relative path from.</param>
    /// <param name="placing">The home git reads <c>~</c> as, and how a <c>.git</c> file is followed.</param>
    /// <param name="mirrorGit">The mirror of the git directories where the places are weighed over the mirror once its sync is done; null before it.</param>
    public static GitPlaced Of(string address, string top, GitPlacing placing, string? mirrorGit = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(placing);

        if (Written(address) is not { } written)
        {
            return Unplaced("its %-escapes spell no UTF-8 name");
        }

        if (written.Unplaced is { } said)
        {
            return Unplaced(said);
        }

        var path = written.Path!;

        // enter_repo: its trailing slashes dropped, one kept; then a leading '~' read as a home.
        while (path.Length > 1 && path[^1] == '/')
        {
            path = path[..^1];
        }

        if (path.StartsWith('~'))
        {
            // The name up to its first '/' (interpolate_path): none, this user's home; any, that user's.
            var slash = path.IndexOf('/', StringComparison.Ordinal);
            var named = path[..(slash < 0 ? path.Length : slash)];

            if (named.Length > 1)
            {
                return Unplaced($"git reads '{named}' as that user's home, which the tool does not look up");
            }

            if (placing.Home is not { Length: > 0 } home)
            {
                return Unplaced("git reads its '~' as a home, and it reads none");
            }

            path = home + path[1..];
        }

        return Placed(path, top, top, placing, repository: true, mirrorGit);
    }

    /// <summary>
    /// Where git opens <paramref name="name"/>, a file a verb's command line names (<see cref="GitVerbClasses.NamingForms"/>),
    /// asked in <paramref name="directory"/> of the work tree whose top is <paramref name="top"/>: placed as a repository's
    /// path is (<see cref="Of"/>) - where the system opens it as git hands it, with each directory on its way - read from
    /// where git is asked where it is not whole, the name alone: no URL, no <c>~</c>, and none of the places a repository's
    /// opening tries. What it cannot place is said.
    /// </summary>
    /// <param name="name">The name, as the command line gives it.</param>
    /// <param name="directory">The directory git is asked in, whole: where a name that is not whole is read from.</param>
    /// <param name="top">The work tree's top, whole: what a name read from where git is asked is held within.</param>
    /// <param name="placing">How the system opens a path.</param>
    public static GitPlaced File(string name, string directory, string top, GitPlacing placing)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(placing);

        return Placed(name, directory, top, placing, repository: false, mirrorGit: null);
    }

    /// <summary>
    /// The places git opens for <paramref name="path"/>, read from <paramref name="from"/> where it is not whole, from a work
    /// tree whose top is <paramref name="top"/>: the path where the system opens it, and for a <paramref name="repository"/>
    /// each place its opening tries, a <c>.git</c> file at any of them followed - each directory a name of them is looked
    /// up in on the way kept; or why the tool cannot work them out. The one placement of both.
    /// </summary>
    private static GitPlaced Placed(string path, string from, string top, GitPlacing placing, bool repository, string? mirrorGit)
    {
        // A path a drive alone makes relative - 'C:x' - git reads from that drive's own directory, which no tree's top says.
        if (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path) && path.Length > 1 && path[1] == ':')
        {
            return Unplaced("it names a drive's own directory, which the tool cannot tell");
        }

        var relative = !Path.IsPathFullyQualified(path);
        var places = new List<string>();
        var ways = new List<WalkedPath>();

        try
        {
            // Its root as the system reads every root (PlatformPaths.Root), by its spelling alone, before the system is asked
            // anything of it, and so the directory it is read from: one by a device's prefix is the place on the drive or the
            // share it names, which Win32 hands such a path on to (PlatformPaths.WindowsUndeviced), placed as that place - read
            // as given, by either separator, before it is made whole, for .NET makes '/??/C:/x' whole as a path on the drive it
            // is read from; one naming neither, and one its text cannot place, are nowhere the tool can tell; and a share is a
            // host's. A whole path is read from nowhere, so the directory it would be read from is asked nothing of.
            if (Undeviced(path) is not { } named)
            {
                return Unplaced($"'{path}' names by a device's prefix no drive and no share, whose place its text cannot tell");
            }

            var namedFrom = relative ? Undeviced(from) : from;

            if (namedFrom is null)
            {
                return Unplaced($"'{from}' names by a device's prefix no drive and no share, whose place its text cannot tell");
            }

            (path, from) = (named, namedFrom);
            var spelt = Path.GetFullPath(path, from);

            if (PlatformPaths.Root(spelt) is not { } root)
            {
                return Unplaced($"'{spelt}' is from a root its text cannot place");
            }

            if (Share(root))
            {
                return Unplaced($"it names a share on a host, '{spelt}', which the tool cannot tell from a place on this machine");
            }

            var openedTop = Path.TrimEndingDirectorySeparator(placing.Opened(top, top).Path);
            var opened = Path.TrimEndingDirectorySeparator(Walked(path));

            if (!repository)
            {
                return new GitPlaced(opened, relative, openedTop, [opened], ways, null);
            }

            var ownGit = Path.Join(openedTop, GitFile.Name);
            string? entered = null;
            var taken = false;

            foreach (var used in Tried.Select(suffix => path + suffix))
            {
                var place = Walked(used);
                places.Add(place);

                // enter_repo takes the first place that is one, and tries none after it.
                if (!taken)
                {
                    (entered, taken) = Entering(place, ownGit);
                }

                string? gitdir;

                try
                {
                    gitdir = placing.Followed(place);
                }
                catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
                {
                    return Unplaced($"a .git file there could not be read ({ex.Message})");
                }

                // read_gitfile: a relative path it says joined to the path tried up to its last '/', as git joins them - read
                // from the tree's top where that has none - and the whole handed the system as it stands.
                if (gitdir is not null)
                {
                    places.Add(Walked(Path.IsPathRooted(gitdir) ? gitdir : used[..(used.LastIndexOf('/') + 1)] + gitdir));
                }
            }

            return new GitPlaced(opened, relative, openedTop, places, ways, null, entered);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Unplaced($"its path cannot be made whole ({ex.Message})");
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return Unplaced($"where the system opens its path cannot be told ({ex.Message})");
        }

        // Why git's opening over the mirror may enter what the mirror holds at 'place' as the work's own files - null where it
        // passes it, or enters the mirror's own git (the top's .git, which the mirror makes its link to it), a .git file the
        // mirror copied and judged, or a .git directory, which it holds by its rules of a git directory - and whether git takes
        // it, trying no place after it: its own git where it is there, a .git directory with a HEAD, and every place said - a
        // .git file not, as the mirror leaves out one it judged to lead elsewhere, and git there tries on. A directory with no
        // HEAD git passes; a FIFO, a device or a socket, from which no .git file is read, is refused below, never opened.
        (string? Why, bool Taken) Entering(string place, string ownGit)
        {
            var kind = placing.Kind(place);

            if (string.Equals(place, ownGit, PathCase.Compared) || (mirrorGit is not null && PathContainment.IsInsideOrSame(mirrorGit, place, PathCase.Compared)))
            {
                return (null, kind is not PathKind.None);
            }

            var dotGit = string.Equals(Path.GetFileName(place), GitFile.Name, PathCase.Compared);

            return kind switch
            {
                PathKind.None => (null, false),
                PathKind.Link => ($"'{place}' is a link the tool did not follow, which git's opening of a repository would", true),
                PathKind.File when dotGit => (null, false),
                PathKind.File => ($"git's opening of a repository takes '{place}', a file, for a .git file and follows it, and over the tree's mirror that file is the work's own", true),
                _ when placing.Kind(Path.Join(place, Head)) is PathKind.None => (null, false),
                _ when dotGit => (null, true),
                _ => ($"git's opening of a repository may take '{place}' for one - a directory that holds a {Head}, not named {GitFile.Name} - which the tree's mirror holds as the work's own files, its configuration and hooks among them", true),
            };
        }

        // A path by a device's prefix as the place on the drive or the share it names, null where it names neither; any other
        // as it is.
        static string? Undeviced(string spelling)
            => PlatformPaths.Root(spelling) is { } given && PlatformPaths.HasWindowsDevicePrefix(given) ? PlatformPaths.WindowsUndeviced(spelling) : spelling;

        // Where the system opens a path git hands it, read from where git reads it: each directory on its way kept as the walk
        // reached it, nothing of it made.
        string Walked(string spelt)
        {
            var walked = placing.Opened(spelt, from);
            ways.AddRange(walked.LookedIn);

            return walked.Path;
        }
    }

    /// <summary>Why the tool cannot work out where git opens a path, said.</summary>
    private static GitPlaced Unplaced(string why) => new(null, false, null, [], [], why);

    /// <summary>
    /// The path git's <c>parse_connect_url</c> reads of <paramref name="address"/>: a <c>file://</c> URL decoded of its escapes,
    /// its host passed over - a share on a host where the system reads two separators so, a drive after it kept whole - and
    /// any other address as it stands; with why it cannot be read where git reads its host by brackets
    /// (<see cref="HostedOperands.Bracketed"/>) or finds no path. Null where its escapes spell no UTF-8
    /// (<see cref="HostedOperands.GitDecoded"/>).
    /// </summary>
    private static (string? Path, string? Unplaced)? Written(string address)
    {
        if (!address.StartsWith(FileScheme, StringComparison.Ordinal))
        {
            // A local path git reads as it stands, but where a bracket would mark a host's start (host_end).
            return HostedOperands.Bracketed(address).Closing >= 0 ? (null, "git reads a bracketed host in it") : (address, null);
        }

        var url = HostedOperands.GitDecoded(address, out var spelt);

        if (!spelt)
        {
            return null;
        }

        var host = url[FileScheme.Length..];

        if (HostedOperands.Bracketed(host).Closing >= 0)
        {
            return (null, "git reads a bracketed host in it");
        }

        // A host that does not start with a separator or a drive, which the system reads after two separators as a share's
        // host, or a device's, as it reads every root (PlatformPaths.Root): the share, separators and all.
        if (!host.StartsWith('/') && !Drive(host) && PlatformPaths.Root("//" + host) is null or { Length: > 1 })
        {
            return ("//" + host, null);
        }

        if (Drive(host))
        {
            return (host, null);
        }

        var slash = host.IndexOf('/', StringComparison.Ordinal);

        if (slash < 0)
        {
            return (null, "git finds no path in it");
        }

        var path = host[slash..];

        // 'file:///C:/x': a drive after the URL's own separator is the drive's path.
        return (Drive(path[1..]) ? path[1..] : path, null);
    }

    /// <summary>Whether <paramref name="path"/> starts with a drive, as the system reads one (git's <c>has_dos_drive_prefix</c>): never where it reads no drives.</summary>
    private static bool Drive(string path) => path.Length > 1 && char.IsAsciiLetter(path[0]) && path[1] == ':' && Path.IsPathRooted(path[..2]);

    /// <summary>
    /// Whether <paramref name="root"/>, a path's root as the system reads every root (<see cref="PlatformPaths.Root"/>), no
    /// device's prefix before it, is a share on a host: two separators and more.
    /// </summary>
    private static bool Share(string root) => root.Length > 2 && root[0] is '/' or '\\' && root[1] is '/' or '\\';
}
