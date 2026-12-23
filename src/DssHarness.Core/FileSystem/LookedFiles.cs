using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Whether a file, or a directory, is at a path, told apart from a look the file system would not give:
/// <see cref="IFileSystem.FileExists"/> and <see cref="IFileSystem.DirectoryExists"/> answer false for both, and what could
/// not be looked at is never reported as missing - the person is not sent to write a file that may be there, nor a
/// directory that may hold what was asked taken for one that holds nothing. A link is told by where it leads, as every
/// path the harness reads is (<see cref="IFileSystem.ResolveLinks(string)"/>): one whose end could not be looked at is
/// a look the file system would not give, one that leads nowhere is none there - so a system's yes is asked again at a
/// link, which the system may have answered for the link itself. The one rule of that look, for every
/// reader that refuses a file it was told of, or reads, lists, moves or removes a place it was told of.
/// </summary>
public static class LookedFiles
{
    /// <summary>
    /// Whether a file is at <paramref name="path"/>, a link to one among them; where none is, <paramref name="unlooked"/>
    /// is the file failure that kept the file system from looking - at the path, or at where a link there leads - or is
    /// <see langword="null"/> where it looked and found none: nothing there, a directory, a link that leads to no file, or
    /// links that lead round, at the path's end or on its way alike.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The file.</param>
    /// <param name="unlooked">The file failure that kept the file system from looking; null where it looked.</param>
    /// <exception cref="UntoldPathException">Where a link at the path leads cannot be told past a place.</exception>
    public static bool IsFile(this IFileSystem fileSystem, string path, out Exception? unlooked)
        => Is(fileSystem, path, PathKind.File, named: false, out unlooked);

    /// <summary>
    /// What <paramref name="read"/> gives of the file at <paramref name="path"/>, a file a person named on the command line to
    /// be read: <see langword="null"/> where no file is - nothing there, a directory, a link that leads to no file
    /// (<see cref="IsFile"/>), or one gone by the read, removed between the two - the command line's problem, which its
    /// reader says in its own words, alike for every option; a look that failed raised in <paramref name="couldNotBeLookedAt"/>'s
    /// words through the one owner of one (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>) - a name the
    /// system takes no file by, a link that leads round or text the platform cannot express the command line's, a usage error,
    /// any other a file failure the harness met, never said not to be there - links that lead round on the path's way told by
    /// the harness's own walk of them on every system (<see cref="KindOfNamed"/>), never by the system's answer alone; and a read that failed otherwise a file failure the harness met, in
    /// <paramref name="couldNotBeRead"/>'s words, through the one owner of a failure met at no place
    /// (<see cref="KnownCauses.UnplacedInOtherWords"/>). The one look and read of every option that names a file to read.
    /// </summary>
    /// <typeparam name="T">What the read gives.</typeparam>
    /// <param name="fileSystem">The file system looked through and read.</param>
    /// <param name="path">The file, as the reader resolved the option's text.</param>
    /// <param name="read">Reads the file, through the file system it is handed, at the path it is handed.</param>
    /// <param name="couldNotBeLookedAt">The words of a look that failed, given the failure's own.</param>
    /// <param name="couldNotBeRead">The words of a read that failed, given the failure's own.</param>
    /// <returns>What the read gave; <see langword="null"/> where no file is.</returns>
    /// <exception cref="HarnessException">
    /// The look failed: <see cref="HarnessExit.UsageError"/> where the path is the command line's to put right, otherwise
    /// <see cref="HarnessExit.FileFailed"/>; or the read failed otherwise than at a file gone (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">Where the path's way, or where a link at the path leads, cannot be told past a place.</exception>
    public static T? ReadNamedFile<T>(
        this IFileSystem fileSystem,
        string path,
        Func<IFileSystem, string, T> read,
        Func<string, string> couldNotBeLookedAt,
        Func<string, string> couldNotBeRead)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(couldNotBeRead);

        if (!IsNamed(fileSystem, path, couldNotBeLookedAt))
        {
            return null;
        }

        try
        {
            return read(fileSystem, path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Removed between the look and the read: no file is there, as where the look found none.
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, couldNotBeRead);
        }
    }

    /// <summary>Whether a file is at <paramref name="path"/>, a file a person named: the look of <see cref="ReadNamedFile"/>, raised as it says where it failed.</summary>
    private static bool IsNamed(IFileSystem fileSystem, string path, Func<string, string> couldNotBeLookedAt)
    {
        ArgumentNullException.ThrowIfNull(couldNotBeLookedAt);

        if (Is(fileSystem, path, PathKind.File, named: true, out var unlooked))
        {
            return true;
        }

        return unlooked is null ? false : throw KnownCauses.Unwalked(unlooked, HarnessExit.UsageError, couldNotBeLookedAt);
    }

    /// <summary>
    /// Whether a directory is at <paramref name="path"/>, a link to one among them; where none is,
    /// <paramref name="unlooked"/> is the file failure that kept the file system from looking - at the path, or at where a
    /// link there leads - or is <see langword="null"/> where it looked and found none: nothing there, a file, a link that
    /// leads to no directory, or links that lead round, at the path's end or on its way alike.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The directory.</param>
    /// <param name="unlooked">The file failure that kept the file system from looking; null where it looked.</param>
    /// <exception cref="UntoldPathException">Where a link at the path leads cannot be told past a place.</exception>
    public static bool IsDirectory(this IFileSystem fileSystem, string path, out Exception? unlooked)
        => Is(fileSystem, path, PathKind.Directory, named: false, out unlooked);

    /// <summary>
    /// Whether the directory at <paramref name="path"/> is to be listed, or looked in: where one is, and where the look at it
    /// failed - so the listing raises what kept it, as a directory that could not be listed raises it, never taken for one
    /// that holds nothing - and not where the file system looked and found none (<see cref="IsDirectory"/>), nor where the
    /// look's failure says the path is the asker's to put right (<see cref="KnownCauses.TheAskersPath"/>: a name the system
    /// takes no file by, a link that leads round), at which no directory is for any process. The one rule of every reader
    /// that lists a directory it was told of, or looks in it, and answers none only where none is.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The directory.</param>
    /// <exception cref="UntoldPathException">Where a link at the path leads cannot be told past a place.</exception>
    public static bool IsDirectoryOrUnlooked(this IFileSystem fileSystem, string path)
        => fileSystem.IsDirectory(path, out var unlooked) || MayBeThere(unlooked);

    /// <summary>
    /// Whether a directory is, or may be, at <paramref name="path"/>, for a reader that only weighs what work a command may do
    /// and errs toward more where it cannot tell - never one that lists, reads or moves what is there, whose use of the place
    /// meets what keeps it: where one is, or the look at it failed, as <see cref="IsDirectoryOrUnlooked"/> answers; and where
    /// a link at the path leads past a place that cannot be told (<see cref="UntoldPathException"/>), which may hold one -
    /// that place answered here, never raised (<see cref="MayHoldOne"/>).
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The directory.</param>
    public static bool MayBeADirectory(this IFileSystem fileSystem, string path)
    {
        try
        {
            return fileSystem.IsDirectoryOrUnlooked(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailureOrUntoldPlace(exception))
        {
            return MayHoldOne(exception);
        }
    }

    /// <summary>
    /// What <see cref="MayBeADirectory"/> comes to where its look met what this process could not look at, or a place on the
    /// way to where a link leads that it could not see past (<paramref name="unseen"/>): a directory that may be there, toward
    /// more work. The one receiver of such a place in that look: answered here, never raised, and nothing past it told.
    /// </summary>
    /// <param name="unseen">What the look met.</param>
    private static bool MayHoldOne(Exception unseen) => true;

    /// <summary>
    /// Whether what was looked for may be there all the same, its look having answered none with
    /// <paramref name="unlooked"/>: where the look failed - never taken for nothing there - and not where the file system
    /// looked and found none, nor where the failure says the path is the asker's to put right
    /// (<see cref="KnownCauses.TheAskersPath"/>), at which nothing is for any process. What a reader of one file, or of one
    /// directory, raises in words of its own where it answers none only where none is.
    /// </summary>
    /// <param name="unlooked">What kept the file system from looking, as <see cref="IsFile"/> or <see cref="IsDirectory"/> gave it.</param>
    public static bool MayBeThere([NotNullWhen(true)] Exception? unlooked) => unlooked is not null && !KnownCauses.TheAskersPath(unlooked);

    /// <summary>
    /// Whether the file at <paramref name="path"/> is to be read, copied, moved or removed: where one is, and where the look at
    /// it failed - so the use raises what kept it, as a file that could not be read raises it, never taken for one never
    /// written - and not where the file system looked and found none (<see cref="IsFile"/>), nor where the look's failure says
    /// the path is the asker's to put right (<see cref="KnownCauses.TheAskersPath"/>), at which no file is for any process.
    /// The one rule of every reader that uses a file it was told of and answers none only where none is, as
    /// <see cref="IsDirectoryOrUnlooked"/> is of a directory's.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The file.</param>
    /// <exception cref="UntoldPathException">Where a link at the path leads cannot be told past a place.</exception>
    public static bool IsFileOrUnlooked(this IFileSystem fileSystem, string path)
        => fileSystem.IsFile(path, out var unlooked) || MayBeThere(unlooked);

    /// <summary>
    /// Whether a file is at <paramref name="path"/>, for a reader whose answer is that alone, with no use of the file after it
    /// that would raise what kept the look: a look that failed is raised as it came, never said to be none
    /// - and answers none where the file system looked and found none (<see cref="IsFile"/>), or where the failure says the
    /// path is the asker's to put right (<see cref="KnownCauses.TheAskersPath"/>), as <see cref="IsFileOrUnlooked"/> does.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The file.</param>
    /// <exception cref="IOException">It could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    /// <exception cref="UntoldPathException">Where a link at the path leads cannot be told past a place.</exception>
    public static bool IsFileOrRaise(this IFileSystem fileSystem, string path)
        => fileSystem.IsFile(path, out var unlooked) || NoneOrRaise(unlooked);

    /// <summary>Whether a directory is at <paramref name="path"/>, as <see cref="IsFileOrRaise"/> answers of a file.</summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The directory.</param>
    /// <exception cref="IOException">It could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    /// <exception cref="UntoldPathException">Where a link at the path leads cannot be told past a place.</exception>
    public static bool IsDirectoryOrRaise(this IFileSystem fileSystem, string path)
        => fileSystem.IsDirectory(path, out var unlooked) || NoneOrRaise(unlooked);

    /// <summary>False where the look found none, or its failure is the asker's path's; otherwise that failure, raised where it was met.</summary>
    private static bool NoneOrRaise(Exception? unlooked)
    {
        if (MayBeThere(unlooked))
        {
            ExceptionDispatchInfo.Throw(unlooked);
        }

        return false;
    }

    /// <summary>
    /// What stands at the name <paramref name="path"/> itself, for a reader that means the name and not what it holds - one
    /// that removes, moves or makes what is there, or asks whether anything is there to lose: a link is a link wherever it
    /// leads, to nothing or past a place no walk of it sees past, and none is followed, where every other look here tells a
    /// link by its end (<see cref="IsFile"/>, <see cref="IsDirectory"/>), to which one that leads to nothing is none there. A
    /// look that failed is raised as it came, never said to be none; a path that is the asker's to put right holds nothing
    /// for any process (<see cref="KnownCauses.TheAskersPath"/>).
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The name; a separator at its end is no part of it, and follows no link there.</param>
    /// <exception cref="IOException">What is there could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    public static PathKind KindAtName(this IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            return fileSystem.KindOf(Path.TrimEndingDirectorySeparator(path));
        }
        catch (Exception exception) when (KnownCauses.TheAskersPath(exception))
        {
            return PathKind.None;
        }
    }

    /// <summary>
    /// Whether anything stands at the name <paramref name="path"/> itself (<see cref="KindAtName"/>), or may: where the look
    /// failed, for a reader that says what is still there - after a removal, or of what an earlier work left - and never takes
    /// a place it could not look at for one that is gone.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The name.</param>
    public static bool StandsAtNameOrUnlooked(this IFileSystem fileSystem, string path) => fileSystem.KindAtNameOrUnlooked(path) != PathKind.None;

    /// <summary>
    /// What stands at the name <paramref name="path"/> itself (<see cref="KindAtName"/>); <see langword="null"/> where the look
    /// failed, for a reader that tells what stands there by its kind and never takes a place it could not look at for one
    /// that is gone (<see cref="StandsAtNameOrUnlooked"/>).
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The name.</param>
    public static PathKind? KindAtNameOrUnlooked(this IFileSystem fileSystem, string path)
    {
        try
        {
            return fileSystem.KindAtName(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// The one judgement of whether what a build makes stands at its name, given what does: a file, or a link wherever it
    /// leads, to nothing too, or what may be one where the look failed (<see langword="null"/>); never a directory, nor
    /// nothing there.
    /// </summary>
    /// <param name="kind">What stands there, as the look at the name told (<see cref="KindAtNameOrUnlooked"/>).</param>
    public static bool IsAnOutputThatStands(PathKind? kind) => kind is null or PathKind.File or PathKind.Link;

    /// <summary>Whether <paramref name="output"/>, which a build makes, stands at its name (<see cref="IsAnOutputThatStands"/>).</summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="output">What a build makes, whole.</param>
    public static bool OutputStandsAtName(this IFileSystem fileSystem, string output) => IsAnOutputThatStands(fileSystem.KindAtNameOrUnlooked(output));

    /// <summary>
    /// When what stands at the name <paramref name="path"/> itself was last written: a file, or a link dated as itself,
    /// wherever it leads, to nothing too, and never as what it leads to. A link is dated by the kind it is of itself
    /// (<see cref="IFileSystem.KindOf(string, bool)"/>): on Windows one made for a directory, a junction among them, as a
    /// directory is (<see cref="IFileSystem.DirectoryLastWriteTimeUtc"/>), and every other as a file is
    /// (<see cref="IFileSystem.LastWriteTimeUtc"/>) - so no link at the name is taken for nothing there.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The name.</param>
    /// <exception cref="FileNotFoundException">Nothing, or a directory, is at the name.</exception>
    /// <exception cref="IOException">The name could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look the name up.</exception>
    public static DateTime WrittenAtName(this IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return fileSystem.KindOf(path, linkKind: true) == PathKind.Directory && fileSystem.KindOf(path) == PathKind.Link
            ? fileSystem.DirectoryLastWriteTimeUtc(path)
            : fileSystem.LastWriteTimeUtc(path);
    }

    /// <summary>
    /// The kind of what is at <paramref name="path"/>, a path a person named, links that lead round on its way told by the
    /// harness's own walk of them (<see cref="IFileSystem.ResolveLinks(string)"/>, which meets the link it still follows and
    /// raises <see cref="LinkCycleException"/>) on every system alike, never by the system's answer alone: Windows answers a
    /// look through such a link as nothing there, Linux and macOS in their own word (ELOOP, <see cref="HeldDirectory.LeadsRound"/>).
    /// So where the system's look finds nothing, or fails in its word for links that lead round, the path's way is walked
    /// once, and the walk's word is what is raised. A link at the path itself is answered as the system's look answers it,
    /// a link, told by where it leads by whoever asked. The one look of every option that names a file
    /// (<see cref="ReadNamedFile"/>, <c>--output-logs</c>), so such a path is the command line's to put right on every system.
    /// </summary>
    /// <param name="fileSystem">The file system looked through.</param>
    /// <param name="path">The path the person named, whole.</param>
    /// <exception cref="LinkCycleException">The links on the path's way lead round.</exception>
    /// <exception cref="UntoldPathException">Where the walk of the path's way could not see past a place.</exception>
    /// <exception cref="IOException">The look failed otherwise: the system's own failure, as <see cref="IFileSystem.KindOf(string)"/> raises it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at the path, as <see cref="IFileSystem.KindOf(string)"/> raises it.</exception>
    public static PathKind KindOfNamed(this IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            var kind = fileSystem.KindOf(path);

            if (kind == PathKind.None)
            {
                // Nothing there, as the system answers a look through links that lead round on Windows: the walk tells which.
                _ = fileSystem.ResolveLinks(path);
            }

            return kind;
        }
        catch (Exception exception) when (exception is not LinkCycleException && HeldDirectory.LeadsRound(exception))
        {
            // The system's word for links that lead round: the walk meets them in its own, raised in its place; where it does
            // not, the system's failure stands.
            _ = fileSystem.ResolveLinks(path);
            throw;
        }
    }

    /// <summary>
    /// The one look of <see cref="IsFile"/>, <see cref="IsDirectory"/> and <see cref="ReadNamedFile"/>: the system's answer
    /// whether one of <paramref name="kind"/> is there, save where it is a link that leads to nothing it answered for
    /// (<see cref="LeadsToNothing"/>); where it says none, what is there - and where
    /// that is a link, what is where it leads - looked at, so a look that failed is told from none; for a path a person
    /// named, by the look of one (<see cref="KindOfNamed"/>), so links that lead round on its way are a look that failed on
    /// every system. A walk of the link at the path that leads nowhere (<see cref="KnownCauses.LeadsNowhere"/>: links that
    /// lead round, a name no system takes) leaves none there, as a link to nothing does; a place it cannot see past is raised
    /// as every walk of a link raises it.
    /// </summary>
    private static bool Is(IFileSystem fileSystem, string path, PathKind kind, bool named, out Exception? unlooked)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        unlooked = null;

        if (kind == PathKind.File ? fileSystem.FileExists(path) : fileSystem.DirectoryExists(path))
        {
            return !LeadsToNothing(fileSystem, path);
        }

        // FileExists and DirectoryExists answer false where they could not look; the kind of what is there raises instead,
        // and of a link, the kind of what is where it leads.
        PathKind there;

        try
        {
            there = named ? fileSystem.KindOfNamed(path) : fileSystem.KindOf(path);
        }
        catch (Exception exception) when (!named && KnownCauses.LeadsNowhere(exception))
        {
            // Links that lead round met on the path's way, as the system answers them: none there, for any process alike, as
            // links that lead round at the path's own end are below - one rule wherever on the path the loop is. A file a
            // person named is raised in the words of the harness's own walk of them (KindOfNamed), the command line's (10).
            return false;
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            unlooked = exception;
            return false;
        }

        if (there != PathKind.Link)
        {
            return false;
        }

        try
        {
            _ = fileSystem.KindOf(fileSystem.ResolveLinks(path));
        }
        catch (Exception exception) when (KnownCauses.LeadsNowhere(exception))
        {
            // Links that lead round, or to a name no system takes: none there, for any process alike.
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            unlooked = exception;
        }

        return false;
    }

    /// <summary>
    /// Whether what is at <paramref name="path"/>, which the system says is there, is a link that leads to nothing: the
    /// system answers for the link itself where it follows it to nothing - Linux and macOS say a file is at any such link, one
    /// that leads round among them, and Windows says what kind each link was made for, wherever it leads. Asked of a link
    /// alone, by what an open of it reaches (<see cref="IFileSystem.OpensNothing"/>), never by the text it names: a pipe, or
    /// a file whose name has been removed - as a shell hands a program a here-document - is at no path, and is there through
    /// the link of the descriptor open on it. What cannot be told leaves the system's word standing, for whoever uses the
    /// path to meet what keeps it: a place on the way that could not be seen past, an end that could not be looked at.
    /// </summary>
    private static bool LeadsToNothing(IFileSystem fileSystem, string path)
    {
        try
        {
            return fileSystem.KindOf(path) == PathKind.Link && fileSystem.OpensNothing(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return false;
        }
    }
}
