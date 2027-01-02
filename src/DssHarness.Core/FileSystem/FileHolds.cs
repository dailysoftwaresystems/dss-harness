using DssHarness.Core.Platform;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// Whether a refusal of a file is another open's hold on it - a cause that passes once that open lets go, so the act it
/// refused is tried again for as long as the hold lasts (<see cref="OnceFree"/>) - rather than anything a retry would meet
/// again.
/// </summary>
/// <remarks>
/// The one owner of the question: on Windows a sharing or a lock violation, the system refusing an open, a read or a
/// deletion that another handle's sharing forbids (<see cref="WindowsHolds.HeldBy"/>); on Linux and macOS the exclusive lock
/// .NET asks of an open sharing nothing, refused for another open's (EWOULDBLOCK), which .NET raises with the system's own
/// error number. A read-only file system, a disk's failure, a right this user lacks, any other refusal is no hold.
/// </remarks>
public static class FileHolds
{
    /// <summary>How long a hold is first waited on, then twice as long each time, up to <see cref="Waits.LooksAgainEvery"/> (<see cref="OnceFree"/>, <see cref="RetryWatch.Held"/>).</summary>
    internal static readonly TimeSpan FirstWait = TimeSpan.FromMilliseconds(10);

    /// <summary>The stop of the work of this flow of execution, as its command or its session set it (<see cref="StoppedBy"/>); none where nothing did.</summary>
    private static readonly AsyncLocal<CancellationToken> WorkStop = new();

    /// <summary>
    /// Makes <paramref name="stop"/> the stop of every wait for a program that holds a file that the work of this flow of
    /// execution, and every flow it starts, makes with no stop of its own (<see cref="StopOf"/>), until the answer is
    /// disposed: the one owner of that stop. Every command's body runs under its command's token - one past a point of no
    /// return under the hard stop alone, as the command line chose (<see cref="Execution.CommandInterrupts.WorkStopOf"/>) -
    /// (<see cref="Application.CommandSession.RunAsync"/>), and a run's session under the stop that abandons it - its
    /// terminal's cut-off (<see cref="Orchestration.Flow.FlowTerminal.RunAsync"/>) - never the one that asks it to end, so a
    /// stopped session still writes what it ends with, a holder waited for until the session is abandoned. The one exception
    /// is a put its caller hands no stop, which stands whatever stop came - a record of what already happened, put as it is
    /// (<see cref="IFileSystem.WriteAtomic"/>) - and a wait whose caller chose the same (<see cref="GivenNone.Stands"/>):
    /// neither is given this stop in its place.
    /// </summary>
    /// <param name="stop">The stop of the work: the command's, the session's cut-off.</param>
    /// <returns>Puts back the stop before it, as it is disposed.</returns>
    internal static IDisposable StoppedBy(CancellationToken stop)
    {
        var outer = WorkStop.Value;
        WorkStop.Value = stop;
        return new StopPutBack(outer);
    }

    /// <summary>
    /// The stop of a wait for a holder: <paramref name="given"/> where it can stop - a section entered with a stop of its
    /// own - and else the stop of the work it is made for (<see cref="StoppedBy"/>).
    /// </summary>
    /// <param name="given">The stop its caller gave.</param>
    internal static CancellationToken StopOf(CancellationToken given) => given.CanBeCanceled ? given : WorkStop.Value;

    /// <summary>
    /// The stop of a wait for a holder, as its caller chose for one given none (<paramref name="givenNone"/>): the work's
    /// (<see cref="StopOf"/>), or none at all where the wait stands whatever stop came.
    /// </summary>
    /// <param name="given">The stop its caller gave.</param>
    /// <param name="givenNone">What a wait given no stop waits until.</param>
    private static CancellationToken StopFor(CancellationToken given, GivenNone givenNone)
        => givenNone == GivenNone.Stands ? given : StopOf(given);

    /// <summary>Whether <paramref name="refusal"/> says another open holds the file, and nothing else.</summary>
    /// <param name="refusal">What the act on the file raised.</param>
    public static bool HeldElsewhere(IOException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return OperatingSystem.IsWindows() ? WindowsHolds.HeldBy(refusal) : UnixFiles.WouldBlock(refusal.HResult);
    }

    /// <summary>
    /// Whether <paramref name="refusal"/>, raised making a file only where nothing stands (<see cref="IFileSystem.CreateNew"/>),
    /// says something stands there already, and nothing else: on Windows ERROR_FILE_EXISTS or ERROR_ALREADY_EXISTS, elsewhere
    /// EEXIST, which .NET raises with the system's own error number. Read by the number alone, of any failure a file call
    /// raised (<see cref="Results.KnownCauses.FileFailure"/>), never by one of its types: a denial or the system's abort
    /// carries no such number, so it is nothing standing, and no failure of the create goes by unasked.
    /// </summary>
    /// <param name="refusal">What the create raised.</param>
    public static bool MadeAlready(Exception refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return OperatingSystem.IsWindows() ? WindowsHolds.Exists(refusal) : UnixFiles.Exists(refusal.HResult);
    }

    /// <summary>
    /// Whether <paramref name="refusal"/>, met by a look at the file at <paramref name="path"/> or an open of it, is Windows' denial
    /// of one that is gone: a file, or a directory on its way, being deleted that moment, which Windows denies in the words of a
    /// right this user lacks and every other system says is not there. The name is asked once
    /// (<see cref="WindowsHolds.AfterADenial"/>), so what stands is never said to be gone; never so elsewhere.
    /// </summary>
    /// <param name="refusal">What the look or the open raised.</param>
    /// <param name="path">The file.</param>
    /// <param name="followed">
    /// Whether what was refused follows a link at the path, as an open of a file does: what the link leads to is asked then.
    /// A look at what is at the path itself follows none, and a link that stands is never gone to it.
    /// </param>
    public static bool DeniedAsItWent(Exception refusal, string path, bool followed = false)
        => OperatingSystem.IsWindows() && refusal is UnauthorizedAccessException && WindowsHolds.AfterADenial(Path.GetFullPath(path), followed) == DeniedName.Gone;

    /// <summary>
    /// What is raised where something was to be made at <paramref name="path"/>, which is being deleted: Windows' own number for
    /// another program's hold, which keeps the name until it is let go, so a caller that waits for a hold waits for this.
    /// </summary>
    /// <param name="path">What is being deleted, or lies in what is.</param>
    internal static IOException StillGoing(string path)
        => new(
            $"'{path}' is being deleted, or lies in what is, and nothing can be made there until the last program at it lets go of it.",
            OperatingSystem.IsWindows() ? WindowsHolds.HResultOf(WindowsHolds.SharingViolation) : 0);

    /// <summary>
    /// Whether <paramref name="path"/>, or a directory on its way, is being deleted (<see cref="BeingDeleted"/>): asked of what
    /// could not be made there, up to the first that stands.
    /// </summary>
    /// <param name="path">The path.</param>
    internal static bool BeingDeletedOnTheWay(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        for (var at = Path.GetFullPath(path); !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            if (BeingDeleted(at))
            {
                return true;
            }

            if (Directory.Exists(at))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// What <paramref name="look"/> answers of <paramref name="path"/>, Windows' denial of what is gone
    /// (<see cref="DeniedAsItWent"/>) raised as what it is, as every other system raises it: not there, never a right this user
    /// lacks. What stands and is denied is raised as it came.
    /// </summary>
    /// <typeparam name="T">What the look answers.</typeparam>
    /// <param name="path">What is looked at.</param>
    /// <param name="look">The look.</param>
    /// <param name="directory">Whether a directory is what must be there: raised as one not found, else as a file.</param>
    /// <param name="followed">Whether the look follows a link at the path.</param>
    /// <exception cref="FileNotFoundException">It is gone, and a file was to be there.</exception>
    /// <exception cref="DirectoryNotFoundException">It is gone, and a directory was to be there.</exception>
    internal static T OrNotThere<T>(string path, Func<T> look, bool directory, bool followed)
    {
        ArgumentNullException.ThrowIfNull(look);

        try
        {
            return look();
        }
        catch (UnauthorizedAccessException denied)
        {
            if (!DeniedAsItWent(denied, path, followed))
            {
                throw;
            }

            var said = $"'{path}' is not there: it is being deleted, or in a directory that is.";
            throw directory ? new DirectoryNotFoundException(said, denied) : new FileNotFoundException(said, path, denied);
        }
    }

    /// <summary>
    /// Whether the name <paramref name="path"/> is kept by a file being deleted, which takes no other there until the last handle to it
    /// is closed: Windows alone keeps one so, and it is asked once. A file that stands is never said to be.
    /// </summary>
    /// <param name="path">The file.</param>
    public static bool BeingDeleted(string path) => OperatingSystem.IsWindows() && WindowsHolds.BeingDeleted(Path.GetFullPath(path));

    /// <summary>
    /// Whether <paramref name="failure"/> is a write there was no room for - the disk full, or this user's share of it: what
    /// the write raised, or what says that failure in words of its own, read through the failure it carries. A denial, a
    /// read-only file system, any other failure is no want of room. What frees room asks it of a write it can go on without.
    /// </summary>
    /// <param name="failure">What was met.</param>
    public static bool NoRoom(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        for (var met = failure; met is not null; met = met.InnerException)
        {
            if (met is IOException refusal && (OperatingSystem.IsWindows() ? WindowsHolds.NoRoom(refusal) : refusal.HResult == UnixErrors.NoRoom || refusal.HResult == UnixErrors.QuotaExceeded))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Why a read that <paramref name="failure"/> failed waits for a holder: what it raised, where it says another open holds
    /// the file and nothing else (<see cref="HeldElsewhere"/>); null for every other failure, and for none. The one reading of
    /// which failed read a door waits on, for a record's read and a value's alike.
    /// </summary>
    /// <param name="failure">What the read raised; null where it raised nothing.</param>
    internal static string? HeldWhy(Exception? failure)
        => failure is IOException refusal && HeldElsewhere(refusal) ? refusal.Message.TrimEnd('.') : null;

    /// <summary>
    /// What <paramref name="attempt"/> comes to, made again for as long as it says another open holds the file it acts on
    /// (<see cref="Held"/>), each wait told: as a file written whole waits to be put over one that is held, and for the same
    /// reason - what a record's writer reads and writes of it would otherwise be lost to whoever looks at the file. Blocking,
    /// as that is: a record is written before the step that wrote it goes on.
    /// </summary>
    /// <typeparam name="T">What the act comes to.</typeparam>
    /// <param name="subject">What is waited for, as a line says it after "waits for".</param>
    /// <param name="attempt">The act: done, held, or raising any other refusal, which is raised as it came.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">
    /// The stop of the work the act is made for - the session's, the command's: it ends a wait for a holder that never lets
    /// go, raised as a stop that says what it left undone and the holder it waited on
    /// (<see cref="Results.StoppedLeavingException.LeftUndone"/>); the first try is made whatever it says. None is read as
    /// <paramref name="givenNone"/> says.
    /// </param>
    /// <param name="givenNone">
    /// What a wait given no stop waits until: the stop of the work it is made for, else - for a record of what happened,
    /// which no stop may lose - the holder's letting go, whatever stop came.
    /// </param>
    /// <param name="files">The files a holder may have open, whom a longer wait names where the system says (<see cref="HoldersOf"/>); none where left out.</param>
    internal static T OnceFree<T>(string subject, Func<RetryTry<T>> attempt, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop, IReadOnlyList<string>? files = null)
        where T : class
    {
        var stop = StopFor(cancellationToken, givenNone);
        var end = OnceFreeAsync(subject, attempt, told, FirstWait, clock, stop, givenNone, files).GetAwaiter().GetResult();

        // A stop that ends the wait says what it left undone, and the holder it waited on, as a put's wait does: every caller
        // carries it on, and whoever says the stop says the holder (Results.StoppedLeavingException.Said).
        if (end.Kind == RetryEndKind.Cancelled)
        {
            throw Results.StoppedLeavingException.LeftUndone($"the wait for {subject} was stopped, so it was not done: {end.Failure ?? "another program holding it"}", stop);
        }

        return end.Value ?? throw new InvalidOperationException($"the wait for {subject} ended {end.Kind} with nothing come of it");
    }

    /// <summary>
    /// Deletes the file at <paramref name="path"/> once no other open of it forbids that (<see cref="OnceFree"/>): the one
    /// owner of a deletion that waits - a log's, a record's. A scanner or an indexer opens a file it has just seen made, and
    /// on Windows one that shares no deletion refuses it for that moment; a caller that took the refusal for its answer would
    /// end work that was done as a file's failure.
    /// </summary>
    /// <param name="fileSystem">Deletes it.</param>
    /// <param name="path">The file.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work it is deleted for; none as <paramref name="givenNone"/> says.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the work's stop, else the holder's letting go, whatever stop came.</param>
    /// <exception cref="IOException">It could not be deleted for any reason but a holder.</exception>
    /// <exception cref="Results.StoppedLeavingException">The stop ended the wait for a holder; the file stands.</exception>
    internal static void Delete(IFileSystem fileSystem, string path, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop)
        => _ = OnceFree<string>(
            $"'{path}' to be removed",
            () =>
            {
                try
                {
                    fileSystem.DeleteFile(path);
                    return new RetryTry<string>.Done(path);
                }
                catch (IOException held) when (HeldElsewhere(held))
                {
                    return Held<string>(held.Message);
                }
            },
            told,
            clock,
            cancellationToken,
            givenNone,
            [path]);

    /// <summary>
    /// Removes the directory at <paramref name="path"/>, below <paramref name="root"/>, and everything in it
    /// (<see cref="UnfollowedFiles.DeleteDirectory"/>), once no other open of it or of an entry in it forbids that
    /// (<see cref="OnceFree"/>): for a directory of the tool's own that no other work knows of, where a holder is a scanner or
    /// an indexer looking at what was just made. One that work of the run may hold is not removed so: that work's own process,
    /// left running, would be waited for without end.
    /// </summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="path">The directory; nothing where none is there.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work it is removed for.</param>
    /// <exception cref="IOException">It could not be removed for any reason but a holder; what was removed before stays removed.</exception>
    /// <exception cref="Results.StoppedLeavingException">The stop ended the wait for a holder; what is left stands.</exception>
    internal static void DeleteDirectory(IFileSystem fileSystem, string root, string path, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken)
        => _ = OnceFree<string>(
            $"'{path}' to be removed",
            () =>
            {
                try
                {
                    UnfollowedFiles.DeleteDirectory(fileSystem, root, path);
                    return new RetryTry<string>.Done(path);
                }
                catch (Exception refused) when (Results.KnownCauses.FileFailure(refused))
                {
                    if (HeldWhy(refused) is not { } why)
                    {
                        throw;
                    }

                    return Held<string>(why);
                }
            },
            told,
            clock,
            cancellationToken);

    /// <summary>
    /// Makes <paramref name="remove"/>, which removes the tree at <paramref name="path"/> and goes on from what is left where it is made again, once no other program forbids that: for a removal past its point of no
    /// return, which a file another holds for a moment would leave half done. A hold, a denial on Windows of an entry this user may remove (<see cref="WindowsHolds.Unremovable"/>), and one being deleted that keeps its directory from going, are waited out, each wait told; an entry put
    /// there meanwhile is removed with the next try, unless that meets the same again; any other refusal is raised as it came.
    /// </summary>
    /// <param name="path">The tree.</param>
    /// <param name="remove">Removes it.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work it is removed for; the work's own where none (<see cref="StopOf"/>).</param>
    /// <exception cref="IOException">It could not be removed for any reason but a holder; what was removed before stays removed.</exception>
    /// <exception cref="Results.StoppedLeavingException">The stop ended the wait for a holder; what is left stands.</exception>
    internal static async Task RemoveTreeAsync(string path, Action remove, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken)
    {
        Exception? refusal = null;
        var stop = StopOf(cancellationToken);
        var end = await OnceFreeAsync<string>(
            $"'{path}' to be removed",
            () =>
            {
                try
                {
                    remove();
                    return new RetryTry<string>.Done(path);
                }
                catch (Exception refused) when (Results.KnownCauses.FileFailure(refused))
                {
                    refusal = refused;

                    return HeldWhy(refused) is { } held ? Held<string>(held)
                        : OperatingSystem.IsWindows() && refused is UnauthorizedAccessException && Win32Files.RefusedPath(refused) is { } denied && !WindowsHolds.Unremovable(denied) ? Held<string>(refused.Message)
                        : refused is HeldNotEmptyException { Directory: var full } && GoingIn(full) is { } going ? Held<string>($"'{going}' is being deleted, and keeps its name until the last program at it lets go of it")
                        : refused is HeldNotEmptyException ? new RetryTry<string>.Failed(refused.Message, refused.Message)
                        : new RetryTry<string>.Final(refused.Message);
                }
            },
            told,
            FirstWait,
            clock,
            stop).ConfigureAwait(false);

        if (end.Kind == RetryEndKind.Cancelled)
        {
            throw Results.StoppedLeavingException.LeftUndone($"the wait for '{path}' to be removed was stopped, and part of it is left: {end.Failure ?? "another program holding it"}", stop);
        }

        if (end.Kind != RetryEndKind.Done)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(refusal!);
        }

        // An entry being deleted, which a removal passes over as gone and Windows keeps its directory for.
        static string? GoingIn(string directory)
        {
            try
            {
                return OperatingSystem.IsWindows() ? Directory.EnumerateFileSystemEntries(directory).FirstOrDefault(BeingDeleted) : null;
            }
            catch (Exception gone) when (Results.KnownCauses.FileFailure(gone))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Moves the entry at <paramref name="source"/> to <paramref name="destination"/>, where nothing stands, both below
    /// <paramref name="root"/> (<see cref="UnfollowedFiles.Move"/>), once no other program holds it or an entry in it
    /// (<see cref="OnceFree"/>), by the rule every whole write is put in place by (<see cref="PhysicalFileSystem.WaitsOn"/>):
    /// Windows moves no directory while a file in it is open. For what the tool has just made and no other work knows of, as
    /// <see cref="DeleteDirectory"/> is.
    /// </summary>
    /// <param name="fileSystem">Moves it.</param>
    /// <param name="root">The place's root.</param>
    /// <param name="source">The entry moved.</param>
    /// <param name="destination">Where it goes; refused where something is there.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work it is moved for.</param>
    /// <exception cref="IOException">It could not be moved for any reason but a holder, or something is at the destination.</exception>
    /// <exception cref="Results.StoppedLeavingException">The stop ended the wait for a holder; it is not moved.</exception>
    internal static void Move(IFileSystem fileSystem, string root, string source, string destination, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken)
        => _ = OnceFree<string>(
            $"'{source}' to be moved to '{destination}'",
            () =>
            {
                try
                {
                    UnfollowedFiles.Move(fileSystem, root, source, destination, replace: false);
                    return new RetryTry<string>.Done(destination);
                }
                catch (Exception refused) when (Results.KnownCauses.FileFailure(refused))
                {
                    // What stands at the destination already refuses the move for good, held or not.
                    if (PhysicalFileSystem.WaitsOn(refused, source, destination, ofTheRename: true) is not { } cause || fileSystem.KindOf(destination) != PathKind.None)
                    {
                        throw;
                    }

                    return new RetryTry<string>.Passing(cause, After: null);
                }
            },
            told,
            clock,
            cancellationToken,
            files: [source]);

    /// <summary>
    /// Removes the record at <paramref name="path"/>, where one is there: the one removal of a file of this tool's own that
    /// says how work stands - who holds it, what is asked of it, what an attempt left - once no other program's open of it
    /// forbids that (<see cref="Delete"/>), for a scanner's look at it that moment is no failure of the work. Where the work's
    /// stop ends the wait, what holds it is the failure (<see cref="OrAtOnce"/>).
    /// </summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="path">The record.</param>
    /// <param name="told">Told each wait; the running operation's teller (<see cref="Waits.Told"/>) where null.</param>
    /// <param name="clock">Times the waits; the system's where null.</param>
    internal static void RemoveRecord(IFileSystem fileSystem, string path, Action<WaitTold>? told = null, TimeProvider? clock = null)
        => _ = OrAtOnce(
            () =>
            {
                Delete(fileSystem, path, told ?? Waits.Told, clock ?? TimeProvider.System, CancellationToken.None);
                return true;
            },
            () =>
            {
                fileSystem.DeleteFile(path);
                return true;
            });

    /// <summary>
    /// <see cref="OnceFree"/> for an act its caller made without waiting before, on a way out above all: where the stop of the
    /// work ends the wait, <paramref name="act"/> is made once more, waiting for nothing, and what it meets is its answer - the
    /// file's own failure, said beside what the work came to, never a stop in that answer's place.
    /// </summary>
    /// <typeparam name="T">What the act comes to.</typeparam>
    /// <param name="waiting">The act, waiting for a holder.</param>
    /// <param name="act">The act, waiting for none.</param>
    internal static T OrAtOnce<T>(Func<T> waiting, Func<T> act)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        ArgumentNullException.ThrowIfNull(act);

        try
        {
            return waiting();
        }
        catch (Results.StoppedLeavingException)
        {
            return act();
        }
    }

    /// <summary>
    /// <see cref="OnceFree"/> for an act whose other ends are its caller's to answer: made again for as long as another open
    /// holds the file (<see cref="Held"/>), first after <paramref name="firstWait"/>, and ended where its stop - the one
    /// given, else the work's (<see cref="StopOf"/>) where the caller did not choose that it stands (<see cref="GivenNone"/>) -
    /// comes as it waits, or as the act says: done, or a failure of its own,
    /// made again only while it is new (<see cref="RetryTry{T}.Failed"/>). The end is the caller's to answer - a stop among
    /// them, which a clean-up says as it says a failure, and a read raises.
    /// </summary>
    /// <typeparam name="T">What the act comes to.</typeparam>
    /// <param name="subject">What is waited for, as a line says it after "waits for".</param>
    /// <param name="attempt">The act: done, held, failed, or raising what is raised as it came.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="firstWait">The caller's first wait for a holder.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the wait; none as <paramref name="givenNone"/> says. The first try is made whatever it says.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the stop of the work it is made for, else the holder's letting go, whatever stop came.</param>
    /// <param name="files">The files a holder may have open, whom a longer wait names where the system says (<see cref="HoldersOf"/>); none where left out.</param>
    internal static Task<RetryEnd<T>> OnceFreeAsync<T>(string subject, Func<RetryTry<T>> attempt, Action<WaitTold> told, TimeSpan firstWait, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop, IReadOnlyList<string>? files = null)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        return Retrying.RunAsync<T>((_, _) => Task.FromResult(attempt()), Watch(subject, told, firstWait, clock, files ?? []), StopFor(cancellationToken, givenNone));
    }

    /// <summary>The watch of every wait for a program that holds a file: looked at every <see cref="Waits.LooksAgainEvery"/> at the latest, and told naming who holds <paramref name="files"/> where the system says.</summary>
    /// <param name="subject">What is waited for, as a line says it after "waits for".</param>
    /// <param name="told">Told where the wait stands.</param>
    /// <param name="firstWait">The first wait.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="files">The files a holder may have open.</param>
    internal static RetryWatch Watch(string subject, Action<WaitTold> told, TimeSpan firstWait, TimeProvider clock, IReadOnlyList<string> files)
        => new(subject, told, firstWait, Bound: null, clock) { Held = true, Holder = () => HoldersOf(files) };

    /// <summary>
    /// The other processes that have one of <paramref name="files"/> open, as a line names them: <c>pid 4242 (MsMpEng)</c>. Windows
    /// alone says, and of the files alone; null where no system says, or none has.
    /// </summary>
    /// <param name="files">The files.</param>
    private static string? HoldersOf(IReadOnlyList<string> files)
        => OperatingSystem.IsWindows() && files.SelectMany(WindowsHolds.Others).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } others
            ? Output.ReportText.Listed(others, "and")
            : null;

    /// <summary>A try another open's hold refused, as <paramref name="why"/> says it: made again once it lets go (<see cref="OnceFree"/>).</summary>
    /// <typeparam name="T">What the act would have come to.</typeparam>
    /// <param name="why">The refusal's own words.</param>
    /// <param name="after">How long to wait before the next try; null for twice the wait before (<see cref="RetryTry{T}.Passing"/>).</param>
    internal static RetryTry<T> Held<T>(string why, TimeSpan? after = null) => new RetryTry<T>.Passing($"another program holds it ({why.TrimEnd('.')})", after);

    /// <summary>Puts <paramref name="outer"/> back as the stop of the work, as it is disposed.</summary>
    private sealed class StopPutBack(CancellationToken outer) : IDisposable
    {
        public void Dispose() => WorkStop.Value = outer;
    }
}

/// <summary>
/// What a wait for another open's hold on a file, given no stop of its own, waits until (<see cref="FileHolds.OnceFree"/>):
/// the caller's explicit choice, where none means two things - the work's stop for a wait like any other, and no stop for a
/// record of what happened, as a put given none stands (<see cref="IFileSystem.WriteAtomic"/>).
/// </summary>
public enum GivenNone
{
    /// <summary>The stop of the work it is made for (<see cref="FileHolds.StopOf"/>): its command's, its session's cut-off.</summary>
    TheWorksStop,

    /// <summary>The holder's letting go, whatever stop came: the wait of a record of what happened, which no stop may lose.</summary>
    Stands,
}
