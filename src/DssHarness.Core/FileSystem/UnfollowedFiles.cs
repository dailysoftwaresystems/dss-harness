using DssHarness.Core.Execution;
using DssHarness.Core.Platform;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The one way the tool reads, writes, copies, moves or removes a file or a directory of its own inside a place an isolated
/// process writes - a leg's tree or its copy, the outputs a runner's steps leave in it, the build directory a test leaves
/// evidence in, an agent's worktree and work directory: never through a link. Each acts relative to a directory held open
/// from the place's root with no link on the way (<see cref="IFileSystem.Hold"/>, <see cref="HeldDirectory"/>), so a link
/// put on the way - or swapped in by a command still running while the tool acts - reaches nothing, and a link at the
/// entry's own place is read as nothing, replaced or removed as itself. A link such a process plants there would otherwise
/// have the tool, outside every isolation, write what the process chose wherever the link leads - over a file of the
/// user's - or carry what a hidden place holds to where the agents read it.
/// </summary>
/// <remarks>
/// The root is the one place taken as it is: it is a writable root of the isolation, or a place above every one, which no
/// process inside an isolation moves - and whatever links lead to it were there before. A directory held and then moved by
/// such a process is acted on where it went: inside the places that process writes, never through a link out of them.
/// </remarks>
public static class UnfollowedFiles
{
    /// <summary>
    /// The first entry on the way to <paramref name="path"/> from <paramref name="root"/> down that is a link - a
    /// symbolic link or a junction alike - <paramref name="path"/> itself among them where <paramref name="itself"/>; null
    /// where none is: every entry a directory, or the way ending at nothing yet or at what is no directory, which whatever
    /// follows the way refuses itself. A look, for a caller deciding what to say or to pass by: what it then does goes
    /// through the other members, which refuse a link put there since.
    /// </summary>
    /// <remarks>
    /// Walked by handles held from the root as the system has it (<see cref="IFileSystem.Hold"/>): each entry asked of the
    /// directory held above it and passed into by its one name where it is a directory, held to be listed where this
    /// process may, else by the weakest open that holds it as itself (<see cref="HeldDirectory.Pass(string)"/>) - no more
    /// than a look by its path needs, to search the directories on the way - never named from the root again, so the way is
    /// the one the system takes, whatever its names
    /// say. Linear in how deep the path goes, for every caller: a step a level (<see cref="Work.Step"/>), and no level's path
    /// made but the link's it answers, made once as it is answered (<see cref="Work.Text"/>). A look by each level's whole
    /// path would make and resolve every path above it again, work growing with the square of the depth.
    /// </remarks>
    /// <param name="fileSystem">Holds the directories.</param>
    /// <param name="root">The place's root, which is never asked about itself; null is answered where it is not there.</param>
    /// <param name="path">A path below it.</param>
    /// <param name="itself">Whether <paramref name="path"/> itself is asked about.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is not below <paramref name="root"/>.</exception>
    /// <exception cref="IOException">A directory on the way could not be passed into.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not pass into one.</exception>
    public static string? LinkOnTheWay(IFileSystem fileSystem, string root, string path, bool itself)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var parts = Below(root, path);
        var asked = parts.Count - (itself ? 0 : 1);

        if (asked == 0)
        {
            return null;
        }

        // No root, or nothing yet on the way: what follows the way refuses that itself.
        var (held, link) = Passed(fileSystem, root, parts, asked, lookedAt: null);
        held?.Dispose();

        return link is { } at ? LinkAt(root, parts, at) : null;
    }

    /// <summary>
    /// How what stands at <paramref name="path"/>, below <paramref name="root"/>, stands itself, looked at through the
    /// directories held on its way from the root (<see cref="LinkOnTheWay"/>'s walk), so nothing a link leads to is ever looked
    /// at; null where nothing is there, a directory on the way missing, or no directory, among them.
    /// </summary>
    /// <param name="fileSystem">Holds the directories.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">A path below it.</param>
    /// <param name="asked">The path the caller asked about, as a refusal names it.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is not below <paramref name="root"/>.</exception>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the path.</exception>
    /// <exception cref="IOException">A directory on the way could not be passed into, or what is there could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not pass into one, or look it up.</exception>
    internal static HeldStanding? StandingOf(IFileSystem fileSystem, string root, string path, string asked)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var parts = Below(root, path);
        var (held, link) = Passed(fileSystem, root, parts, parts.Count - 1, asked);

        using (held)
        {
            var standing = held?.StandingOf(parts[^1]);

            return (link ?? (standing is { Link: true } ? parts.Count - 1 : null)) is { } at
                ? throw new LinkOnTheWayException(LinkAt(root, parts, at), asked)
                : standing;
        }
    }

    /// <summary>The path of the entry at <paramref name="at"/> of <paramref name="parts"/>, below <paramref name="root"/>, made once as it is said.</summary>
    private static string LinkAt(string root, IReadOnlyList<string> parts, int at) => Work.Text(Path.Combine([root, .. parts.Take(at + 1)]));

    /// <summary>
    /// The directory reached by passing from <paramref name="root"/> into the first <paramref name="count"/> of
    /// <paramref name="parts"/>, each by its one name of the directory held above it, held for its caller to let go; or none
    /// held, where a link was met, with its place among them, or a directory is not there, or is none.
    /// </summary>
    /// <param name="fileSystem">Holds the directories.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="parts">The names below it.</param>
    /// <param name="count">How many of them are passed into.</param>
    /// <param name="lookedAt">
    /// The path the caller goes on to look at through what is held (<see cref="StandingOf"/>), which the root's hold is asked
    /// for; null where only the way is looked at (<see cref="LinkOnTheWay"/>): that hold is the root's alone, never one taken to
    /// open the file at its end.
    /// </param>
    private static (HeldDirectory? Held, int? Link) Passed(IFileSystem fileSystem, string root, IReadOnlyList<string> parts, int count, string? lookedAt)
    {
        var anchor = Path.GetFullPath(root);
        HeldDirectory? held;

        try
        {
            held = fileSystem.Hold(anchor, anchor, make: false, lookedAt);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return (null, null);
        }

        try
        {
            for (var at = 0; at < count; at++)
            {
                Work.Step();

                var (below, kind) = held.Pass(parts[at]);

                if (kind == PathKind.Link)
                {
                    below?.Dispose();

                    return (null, at);
                }

                if (below is null)
                {
                    // Nothing there yet, or what is no directory: nothing below it is there to be a link.
                    return (null, null);
                }

                held.Dispose();
                held = below;
            }

            var reached = held;
            held = null;

            return (reached, null);
        }
        finally
        {
            held?.Dispose();
        }
    }

    /// <summary>
    /// Whether <paramref name="path"/> lies below a link in the tree at <paramref name="tree"/>: the tree then holds
    /// nothing there, whatever the link leads to. Asked of a path before anything else is - of the file system or of git -
    /// for whatever looks it up goes through the link, out of the tree.
    /// </summary>
    /// <param name="fileSystem">Holds the directories on the way.</param>
    /// <param name="tree">The tree's root.</param>
    /// <param name="path">The path, relative to the tree.</param>
    internal static bool IsBelowLink(IFileSystem fileSystem, string tree, string path)
        => LinkOnTheWay(fileSystem, tree, Path.Combine(tree, path), itself: false) is not null;

    /// <summary>
    /// Opens the file at <paramref name="path"/>, below <paramref name="root"/>, for reading - refused where a link stands
    /// on its way or at it, and where it is no regular file, before a byte is read.
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The file.</param>
    /// <returns>The open file, which the caller disposes.</returns>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the file.</exception>
    /// <exception cref="FileNotFoundException">No file is there.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there.</exception>
    /// <exception cref="IOException">It is no regular file, or could not be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static Stream OpenRead(IFileSystem fileSystem, string root, string path)
    {
        var (directory, name) = Split(root, path);

        using var held = Held(fileSystem, root, directory, make: false, path);

        return held.OpenRead(name);
    }

    /// <summary>
    /// Opens the file at <paramref name="path"/> for reading as <see cref="OpenRead"/> does: below <paramref name="tree"/>
    /// where it is in it (<see cref="SpeltPath.Holds"/>), else below its own root as this system reads it
    /// (<see cref="PlatformPaths.Root"/>) - refused where its text cannot place that root, as nothing on it is walked.
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="tree">The tree it may be in, whole.</param>
    /// <param name="path">The file, whole.</param>
    /// <param name="comparison">How paths compare where they are.</param>
    /// <returns>The open file, which the caller disposes.</returns>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the file.</exception>
    /// <exception cref="FileNotFoundException">No file is there.</exception>
    /// <exception cref="DirectoryNotFoundException">A directory on the way is not there.</exception>
    /// <exception cref="IOException">It is no regular file, could not be opened, or is from a root its text cannot place.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static Stream OpenReadFrom(IFileSystem fileSystem, string tree, string path, StringComparison comparison)
        => OpenRead(
            fileSystem,
            SpeltPath.Holds(tree, path, comparison) ? tree
                : PlatformPaths.Root(path) ?? throw new IOException($"'{path}' is from a root its text cannot place, so it is not read"),
            path);

    /// <summary>
    /// Opens the file at <paramref name="path"/> for reading: as <see cref="OpenRead"/> does where it is of a place an
    /// isolated process writes, and as it is where <paramref name="root"/> is null, for no such process can move it.
    /// </summary>
    internal static Stream OpenReadIn(IFileSystem fileSystem, string? root, string path)
        => root is null ? fileSystem.OpenRead(path) : OpenRead(fileSystem, root, path);

    /// <summary>
    /// Writes the file at <paramref name="path"/>, below <paramref name="root"/>, whole and atomically: a file made new in its
    /// directory, held, then renamed over it - refused, nothing written, where a link stands on the way to it; a link at its
    /// own place is replaced, never written through; the directories on the way made.
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The file.</param>
    /// <param name="write">Writes what it is to hold.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public static void Write(IFileSystem fileSystem, string root, string path, Action<Stream> write) => Written(fileSystem, root, path, write, mode: null);

    /// <summary>
    /// Writes the file at <paramref name="path"/>, below <paramref name="root"/>, as <see cref="Write"/> does, its bytes on the
    /// disk before it is in its place, as every record that nothing makes again is (<see cref="WholeFiles.WriteOnDisk"/>).
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The file.</param>
    /// <param name="write">Writes what it is to hold.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public static void WriteOnDisk(IFileSystem fileSystem, string root, string path, Action<Stream> write)
        => Write(fileSystem, root, path, stream =>
        {
            write(stream);
            fileSystem.PutOnDisk(stream);
        });

    /// <summary>
    /// Writes <paramref name="contents"/> to the file at <paramref name="path"/>, below <paramref name="root"/>, whole and
    /// atomically, as <see cref="Write"/> writes.
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The file.</param>
    /// <param name="contents">What it is to hold.</param>
    /// <param name="cancellationToken">Stops the write before it begins, leaving the file as it was.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public static Task WriteAsync(IFileSystem fileSystem, string root, string path, byte[] contents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contents);
        cancellationToken.ThrowIfCancellationRequested();

        Write(fileSystem, root, path, stream => stream.Write(contents));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Copies the file at <paramref name="source"/>, below <paramref name="sourceRoot"/>, to <paramref name="destination"/>,
    /// below <paramref name="destinationRoot"/>: read as <see cref="OpenRead"/> reads, written as <see cref="Write"/> writes,
    /// with the mode the file read has on Linux and macOS, as the platform's own copy keeps it - a script stays one to run.
    /// </summary>
    /// <param name="fileSystem">Holds both files' directories.</param>
    /// <param name="sourceRoot">The root of the place the file is read from.</param>
    /// <param name="source">The file read.</param>
    /// <param name="destinationRoot">The root of the place it is written in.</param>
    /// <param name="destination">The file written.</param>
    /// <exception cref="IOException">A link stands on either's way, or a file could not be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read the one or write the other.</exception>
    public static void Copy(IFileSystem fileSystem, string sourceRoot, string source, string destinationRoot, string destination)
    {
        using var read = OpenRead(fileSystem, sourceRoot, source);

        Written(fileSystem, destinationRoot, destination, write => read.CopyTo(write), ModeOf(read));
    }

    /// <summary>The mode <paramref name="read"/>'s file has, as a copy of it is given it on Linux and macOS; null on Windows, which keeps none.</summary>
    /// <param name="read">A file opened by <see cref="OpenRead"/>.</param>
    internal static Func<UnixFileMode, UnixFileMode>? ModeOf(Stream read) => HeldModeOf(read) is { } mode ? _ => mode : null;

    /// <summary>Whether <paramref name="read"/>'s file can be run, on Linux and macOS; never on Windows, which keeps no such bit.</summary>
    /// <param name="read">A file opened by <see cref="OpenRead"/>.</param>
    internal static bool IsExecutable(Stream read) => ExecutableOf(read) is true;

    /// <summary>
    /// Whether <paramref name="read"/>'s file can be run, as git records it of its own mode on Linux and macOS
    /// (<see cref="PosixFilePermissions.IsRecordedExecutable(UnixFileMode)"/>); <see langword="null"/> on
    /// Windows, which keeps no such bit, and of a stream that is no file's.
    /// </summary>
    /// <param name="read">A file opened to read.</param>
    internal static bool? ExecutableOf(Stream read) => !OperatingSystem.IsWindows() && HeldModeOf(read) is { } mode ? PosixFilePermissions.IsRecordedExecutable(mode) : null;

    private static UnixFileMode? HeldModeOf(Stream read)
    {
        if (OperatingSystem.IsWindows() || read is not FileStream { SafeFileHandle: var handle })
        {
            return null;
        }

        return File.GetUnixFileMode(handle);
    }

    /// <summary>
    /// <see cref="Write(IFileSystem, string, string, Action{Stream})"/>, the file given what <paramref name="mode"/> answers
    /// on Linux and macOS where it is given, in place of the mode of the file it replaces, and read back by
    /// <paramref name="check"/> before it is put in place where that is given; and, where <paramref name="executable"/> is
    /// given, made one that can be run, or one that cannot, on a file system that keeps it (<see cref="HeldDirectory.Write"/>),
    /// which says what <paramref name="stop"/>, <paramref name="over"/>, <paramref name="written"/> and <paramref name="waits"/> do too.
    /// </summary>
    internal static void Written(
        IFileSystem fileSystem,
        string root,
        string path,
        Action<Stream> write,
        Func<UnixFileMode, UnixFileMode>? mode,
        Action<Stream>? check = null,
        bool? executable = null,
        CancellationToken? stop = null,
        HeldBaseline? over = null,
        DateTime? written = null,
        bool waits = true)
    {
        ArgumentNullException.ThrowIfNull(write);

        var (directory, name) = Split(root, path);

        using var held = Held(fileSystem, root, directory, make: true, path);

        held.Write(name, write, mode, check, written: written, executable: executable, stop: stop, over: over, waits: waits);
    }

    /// <summary>
    /// Removes the file at <paramref name="path"/>, below <paramref name="root"/> - refused where a link stands on the way to
    /// it; a link at its own place is removed itself, never what it leads to; nothing where no file is there.
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The file.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way.</exception>
    /// <exception cref="IOException">The file could not be removed.</exception>
    public static void Delete(IFileSystem fileSystem, string root, string path)
    {
        var (directory, name) = Split(root, path);

        try
        {
            using var held = Held(fileSystem, root, directory, make: false, path);

            held.DeleteFile(name);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or HeldIsADirectoryException)
        {
            // No file there - nothing, a directory, or no directory it would be in: nothing to remove.
        }
    }

    /// <summary>
    /// Removes the directory at <paramref name="path"/>, below <paramref name="root"/>, and everything in it - refused where a
    /// link stands on the way to it; every entry removed relative to the directory it is in, a link anywhere among them
    /// removed itself and never entered, a link at <paramref name="path"/> itself removed as a link; nothing where nothing
    /// is there.
    /// </summary>
    /// <param name="fileSystem">Holds the directory's parent.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The directory.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way.</exception>
    /// <exception cref="IOException">An entry could not be removed; what was removed before it stays removed.</exception>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    public static void DeleteDirectory(IFileSystem fileSystem, string root, string path, HeldFreed? freed = null)
    {
        var (directory, name) = Split(root, path);

        try
        {
            using var held = Held(fileSystem, root, directory, make: false, path);

            if (freed is null)
            {
                held.DeleteDirectory(name);
            }
            else
            {
                held.DeleteDirectory(new HeldName(name, held.KindOf(name)), CancellationToken.None, freed);
            }
        }
        catch (DirectoryNotFoundException)
        {
            // No directory it would be in: nothing to remove.
        }
    }

    /// <summary>
    /// Refuses the making of <paramref name="directory"/>, a place's own root, which no directory above it is held for, where
    /// the nearest part of its way that stands is not a directory: what stands there is told as what it is, as a held walk
    /// tells a file on the way below a root (<see cref="NoDirectoryOnTheWayException"/>), and the parts that do not stand
    /// yet are what the making makes. Its way is the configured path above the place, taken as it is, so a link there is
    /// followed as the configuration means it.
    /// </summary>
    /// <param name="fileSystem">Tells what stands.</param>
    /// <param name="directory">The place's root, whole.</param>
    /// <exception cref="NoDirectoryOnTheWayException">The nearest part of the way that stands is a file.</exception>
    public static void RefuseAFileOnTheWayTo(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrEmpty(directory);

        for (var at = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directory)); at is not null; at = Path.GetDirectoryName(at))
        {
            if (fileSystem.IsDirectoryOrUnlooked(at))
            {
                return;
            }

            if (fileSystem.IsFileOrUnlooked(at))
            {
                throw new NoDirectoryOnTheWayException(at, directory);
            }
        }
    }

    /// <summary>
    /// Makes <paramref name="root"/>, a place's own root, where it is not there: refused, naming what stands, where the nearest
    /// part of its way that stands is a file (<see cref="RefuseAFileOnTheWayTo"/>). The one making of a root, for every write
    /// that makes its way below it, and every maker of a copy's root.
    /// </summary>
    /// <param name="fileSystem">Tells what stands, and makes the directories.</param>
    /// <param name="root">The place's root, whole.</param>
    /// <exception cref="NoDirectoryOnTheWayException">The nearest part of the way that stands is a file.</exception>
    /// <exception cref="IOException">It could not be made.</exception>
    public static void MakeRoot(IFileSystem fileSystem, string root)
    {
        RefuseAFileOnTheWayTo(fileSystem, root);
        fileSystem.CreateDirectory(root);
    }

    /// <summary>
    /// Makes the directory <paramref name="directory"/>, below <paramref name="root"/>, with every one on the way to it -
    /// refused where a link stands on the way or at it.
    /// </summary>
    /// <param name="fileSystem">Makes the directories.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="directory">The directory.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the directory.</exception>
    /// <exception cref="IOException">A directory could not be made.</exception>
    public static void CreateDirectory(IFileSystem fileSystem, string root, string directory)
    {
        using var held = Held(fileSystem, root, directory, make: true, directory);
    }

    /// <summary>
    /// Moves the entry at <paramref name="source"/> to <paramref name="destination"/>, both below <paramref name="root"/>: the
    /// entry renamed as itself - a link moved as the link - from its directory, held, into the destination's, held and made
    /// where it is not there, replacing what is there only where <paramref name="replace"/>; refused where a link stands on
    /// either's way.
    /// </summary>
    /// <param name="fileSystem">Holds both directories.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="source">The entry moved.</param>
    /// <param name="destination">Where it goes.</param>
    /// <param name="replace">Whether what is at <paramref name="destination"/> is replaced; refused where false and something is.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on either's way.</exception>
    /// <exception cref="IOException">It could not be moved, or something is at the destination and it was not to be replaced.</exception>
    public static void Move(IFileSystem fileSystem, string root, string source, string destination, bool replace)
    {
        var (from, fromName) = Split(root, source);
        var (to, toName) = Split(root, destination);

        using var fromHeld = Held(fileSystem, root, from, make: false, source);
        using var toHeld = Held(fileSystem, root, to, make: true, destination);

        fromHeld.Move(fromName, toHeld, toName, replace);
    }

    /// <summary>
    /// Takes from the entry at <paramref name="path"/>, below <paramref name="root"/>, what its own access list lets the programs of containers write
    /// (<see cref="HeldDirectory.CloseToContainers"/>), before the tool has anything made in it that work is to leave alone; nothing where nothing is there.
    /// </summary>
    /// <param name="fileSystem">Holds its directory.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The entry.</param>
    /// <param name="below">Whether everything below it is closed so too.</param>
    /// <param name="cancellationToken">Stops the walk between entries.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way.</exception>
    /// <exception cref="IOException">The list of an entry could not be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not.</exception>
    public static void CloseToContainers(IFileSystem fileSystem, string root, string path, bool below, CancellationToken cancellationToken)
    {
        var (directory, name) = Split(root, path);

        try
        {
            using var held = Held(fileSystem, root, directory, make: false, path);

            held.CloseToContainers(name, below, cancellationToken);
        }
        catch (DirectoryNotFoundException)
        {
            // No directory it would be in: nothing is there to close.
        }
    }

    /// <summary>The directory <paramref name="directory"/>, below or at <paramref name="root"/>, held.</summary>
    private static HeldDirectory Held(IFileSystem fileSystem, string root, string directory, bool make, string asked)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        // Where the way is to be made, the root is made first where it is not there: the root is the place taken as it
        // is, above every link the walk refuses, and a write that makes the way makes it as it made the rest - a pull's
        // landing, before its first file, is a root that is not there yet.
        if (make)
        {
            MakeRoot(fileSystem, root);
        }

        return fileSystem.Hold(root, directory, make, asked);
    }

    /// <summary>
    /// <paramref name="path"/>'s directory and its own name, where it is below <paramref name="root"/>: made whole by what it
    /// says alone, as <see cref="HeldDirectory.Names"/> makes it, so no short name below the root is looked up.
    /// </summary>
    private static (string Directory, string Name) Split(string root, string path)
    {
        Below(root, path);

        var full = Path.TrimEndingDirectorySeparator(SpeltPath.ByName(path));

        return (Path.GetDirectoryName(full)!, Path.GetFileName(full));
    }

    /// <summary>The names on the way from <paramref name="root"/> to <paramref name="path"/>, in order; at least one.</summary>
    private static IReadOnlyList<string> Below(string root, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var names = HeldDirectory.Names(root, path);

        return names.Count > 0 ? names : throw new ArgumentException($"'{path}' is not below '{root}'.", nameof(path));
    }
}
