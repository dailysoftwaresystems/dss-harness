using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Execution;

/// <summary>
/// Serialises one file's read-decide-write across every process on the machine.
/// </summary>
/// <remarks>
/// The run lock, a log directory's owner, a machine's heavy-leg slots and the set-ups its legs hold are each decided by
/// reading a file, deciding, and writing it back. Two runs that each read "free" would each write
/// themselves in, and both would believe they held it. A named mutex is the machine-wide lock .NET offers on Windows, Linux and macOS alike,
/// and it is the same mechanism the anchor registries are changed under.
/// </remarks>
internal static class MachineWideFile
{
    /// <summary>
    /// How long one change of a file every run decides by - the run lock, a log directory's owner, the heavy legs admitted
    /// onto a machine - waits for another process's change of it: for as long as that process holds it, and no bound of
    /// the code's own. A process that ends holding it lets it go by the system's own hand, so a wait for a dead holder ends
    /// as it ends; one for a live holder busy for minutes - a disk that stalls, a machine that sleeps - waits for it, said
    /// after five seconds and then every five minutes (<see cref="WaitWatch.Held"/>) to whoever the operation tells its waits to.
    /// </summary>
    public static readonly TimeSpan Window = Timeout.InfiniteTimeSpan;

    /// <summary>
    /// What <paramref name="path"/> holds, read by every state file's rules (<see cref="JsonStateFile"/>), or
    /// <see langword="null"/> where nothing is there.
    /// </summary>
    /// <remarks>
    /// Asked what is there rather than whether a file is, which answers no for a file this process may not look at, or
    /// could not look at just then: a record read as absent from it would be written over. A file that cannot be looked
    /// at or read, holds a shape this build does not know - a member it needs left out included - or holds null, is
    /// refused as <paramref name="refusal"/> says it, never read as absent: that is exactly the reading that lets two
    /// processes proceed. One another program's open holds that moment - a scanner's, an indexer's - is read once it lets
    /// go, the wait told (<see cref="FileHolds.OnceFree"/>), for a hold that passes is no reason to refuse a run; a stop of
    /// the work ends that wait, and the hold is then why it could not be read.
    /// </remarks>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file.</param>
    /// <param name="refusal">Says the refusal, from why the file could not be read.</param>
    /// <param name="remedy">
    /// What to do about a file that does not read as this build's JSON, said after its refusal (<see cref="Damaged"/>) - and
    /// only there: a file the disk would not give is one nothing says is damaged, which whoever holds it or the disk itself
    /// may give again, so no refusal of one tells anyone to remove it.
    /// </param>
    /// <exception cref="HarnessException">
    /// The file could not be read, in the code of a file failure the harness met (<see cref="HarnessExit.FileFailed"/>),
    /// marked as the end of every run (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>); or not as this build's JSON
    /// (<see cref="HarnessExit.Refused"/>). Either is marked as a file that could not be read (<see cref="Unread"/>).
    /// </exception>
    public static T? Read<T>(IFileSystem fileSystem, string path, Func<Exception, string> refusal, string remedy)
        where T : class
        => ReadBy<T>(fileSystem, path, refusal, remedy, holds: false);

    /// <summary>The one read of both (<see cref="Read{T}"/>, <see cref="ReadHolds{T}"/>), told whether what it reads is what processes <paramref name="holds"/>.</summary>
    private static T? ReadBy<T>(IFileSystem fileSystem, string path, Func<Exception, string> refusal, string remedy, bool holds)
        where T : class
        => Refused<T>(fileSystem, path, refusal, remedy, holds, out var value) is { } refused ? throw refused : value;

    /// <summary>
    /// The refusal <see cref="ReadHolds{T}"/> would raise of <paramref name="path"/>, unraised, for whoever keeps what it says and refuses, or
    /// answers otherwise, where it is asked; <see langword="null"/> where it was read, or holds nothing.
    /// </summary>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file.</param>
    /// <param name="refusal">Says the refusal, from why the file could not be read.</param>
    /// <param name="remedy">What to do about a file that does not read as this build's JSON.</param>
    /// <param name="value">What it holds; <see langword="null"/> where nothing is there, it holds nothing, or it is refused.</param>
    public static HarnessException? RefusedHolds<T>(IFileSystem fileSystem, string path, Func<Exception, string> refusal, string remedy, out T? value)
        where T : class
        => Refused(fileSystem, path, refusal, remedy, holds: true, out value);

    /// <summary>The refusal of <paramref name="path"/> as <see cref="ReadBy{T}"/> raises it, or what it holds.</summary>
    private static HarnessException? Refused<T>(IFileSystem fileSystem, string path, Func<Exception, string> refusal, string remedy, bool holds, out T? value)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentException.ThrowIfNullOrWhiteSpace(remedy);

        var read = ReadOnceFree<T>(fileSystem, path);
        value = read.Value;

        if (read.Unread is not { } unread)
        {
            return null;
        }

        string? stands = null;

        if (holds && PowerCuts.Ended(fileSystem, path, unread, out stands))
        {
            return null;
        }

        var refused = KnownCauses.FileFailure(unread)
            ? KnownCauses.InAFileEveryRunDecidesBy(unread, _ => refusal(unread))
            : new HarnessException(HarnessExit.Refused, Damaged(stands is null ? refusal(unread) : $"{refusal(unread)} {stands}", remedy), unread);

        Unreads.AddOrUpdate(refused, refused);
        return refused;
    }

    /// <summary>
    /// What <paramref name="path"/>, a record of what processes hold, holds: read and refused as <see cref="Read{T}"/> does it,
    /// but one a power cut left as zeros before this machine last started holds nothing, for whatever it named has ended with
    /// the machine (<see cref="PowerCuts.Ended"/>).
    /// </summary>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file.</param>
    /// <param name="refusal">Says the refusal, from why the file could not be read.</param>
    /// <param name="remedy">What to do about a file that does not read as this build's JSON.</param>
    /// <exception cref="HarnessException">As <see cref="Read{T}"/> raises it.</exception>
    public static T? ReadHolds<T>(IFileSystem fileSystem, string path, Func<Exception, string> refusal, string remedy)
        where T : class
        => ReadBy<T>(fileSystem, path, refusal, remedy, holds: true);

    /// <summary>What one read of a file gave: what it holds, null where nothing is there, or why it could not be read.</summary>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="Value">What it holds.</param>
    /// <param name="Unread">Why it could not be read.</param>
    public sealed record Reading<T>(T? Value, Exception? Unread)
        where T : class;

    /// <summary>
    /// Reads <paramref name="path"/> as <see cref="TryRead{T}"/> does, once no other program's open of it forbids that, the
    /// wait told: a stop of the work ends the wait, and the file is then read once more as it is, a hold on it being why it
    /// could not be read (<see cref="FileHolds.OrAtOnce"/>).
    /// </summary>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file.</param>
    /// <param name="clock">Times the wait; the system's where null.</param>
    /// <param name="cancellationToken">The stop of the wait; the work's where none is given.</param>
    public static Reading<T> ReadOnceFree<T>(IFileSystem fileSystem, string path, TimeProvider? clock = null, CancellationToken cancellationToken = default)
        where T : class
    {
        return FileHolds.OrAtOnce(
            () => FileHolds.OnceFree<Reading<T>>(
                $"'{path}' to be read",
                () => AsItIs() is var read && FileHolds.HeldWhy(read.Unread) is { } why ? FileHolds.Held<Reading<T>>(why) : new RetryTry<Reading<T>>.Done(read),
                Waits.Told,
                clock ?? TimeProvider.System,
                cancellationToken,
                files: [path]),
            AsItIs);

        Reading<T> AsItIs() => TryRead<T>(fileSystem, path, out var value, out var unread) ? new(value, null) : new(null, unread);
    }

    /// <summary>The refusals <see cref="Read{T}"/> raised, held as long as each is: what tells a file that could not be read from any other failure (<see cref="Unread"/>).</summary>
    private static readonly ConditionalWeakTable<HarnessException, HarnessException> Unreads = new();

    /// <summary>
    /// Whether <paramref name="raised"/> is the refusal of a file every run decides by that could not be read, or not as this
    /// build's JSON, as <see cref="Read{T}"/> raised it - told by the one reader that raises it, never by its code or its
    /// words, which a write that failed (<see cref="Written"/>), a claim that could not be made or was left, or a tree the
    /// file's entries could not be keyed by share. A test of the exception alone, nothing on the disk.
    /// </summary>
    /// <param name="raised">One end, as it was raised: never several raised together, which whoever asks reads part by part (<see cref="KnownCauses.EachIs"/>).</param>
    public static bool Unread(Exception raised) => raised is HarnessException refused && Unreads.TryGetValue(refused, out _);

    /// <summary>
    /// The refusal of a file every run decides by that does not read as this build's JSON, said whole: why, then what to do
    /// about it (<see cref="Read{T}"/>).
    /// </summary>
    /// <param name="refusal">Why it does not read, as its reader says it.</param>
    /// <param name="remedy">What to do about it.</param>
    public static string Damaged(string refusal, string remedy) => $"{refusal} {remedy}";

    /// <summary>
    /// Reads what <paramref name="path"/> holds as <see cref="Read{T}"/> does, for a caller that goes on where the
    /// file cannot be read, and says so, rather than stop.
    /// </summary>
    /// <remarks>
    /// What counts as a file that cannot be read is decided here alone, for both: <see cref="Read{T}"/> refuses exactly
    /// what this answers <see langword="false"/> for, from the same failure.
    /// </remarks>
    /// <typeparam name="T">What the file holds.</typeparam>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file.</param>
    /// <param name="value">What the file holds, or <see langword="null"/> where nothing is there or it could not be read.</param>
    /// <param name="unread">Why the file could not be read, or <see langword="null"/> where it was read or nothing is there.</param>
    /// <returns>
    /// Whether the file was read, or nothing is there to read; <see langword="false"/> where a file is there and could
    /// not be looked at or read, or not as this build's JSON.
    /// </returns>
    public static bool TryRead<T>(IFileSystem fileSystem, string path, out T? value, [NotNullWhen(false)] out Exception? unread)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            value = fileSystem.KindOf(path) == PathKind.None
                ? null
                : JsonStateFile.Read<T>(fileSystem, path)
                    ?? throw new JsonException("it holds null");
            unread = null;

            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Removed between the look and the read: nothing is there to read, as where the look found none.
            value = null;
            unread = null;

            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            value = null;
            unread = ex;

            return false;
        }
    }

    /// <summary>
    /// Does <paramref name="write"/>, and ends in the code of a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>) when it could not be done: a file every run decides by
    /// that nobody can write stops every run alike - a directory an earlier run under sudo left to
    /// root, a disk that is full - and is no defect in this tool, nor a refusal of what was asked; marked so
    /// (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), a leg that meets it ends the run, never failed.
    /// </summary>
    /// <param name="file">The file, as the refusal names it: <c>The run lock '...'</c>.</param>
    /// <param name="consequence">Why nothing may run until it can be written.</param>
    /// <param name="write">The write.</param>
    /// <exception cref="HarnessException">The write failed, with the reason the system gave (<see cref="HarnessExit.FileFailed"/>).</exception>
    public static void Written(string file, string consequence, Action write)
    {
        ArgumentNullException.ThrowIfNull(write);

        try
        {
            write();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.InAFileEveryRunDecidesBy(ex, why => $"{file} could not be written: {why} {consequence}");
        }
    }

    /// <summary>
    /// Changes one small record, written whole under its own machine-wide step, so two processes changing it at once both
    /// count: what each history a machine keeps of its units, and what it remembers of its legs, are changed by.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">Reads and writes it.</param>
    /// <param name="path">Its file, whose directory is made where it is not there.</param>
    /// <param name="said">The file, as a failure to write it names it.</param>
    /// <param name="consequence">What follows where it could not be written.</param>
    /// <param name="change">What it becomes of what is kept - null where nothing is there, or it could not be read; null to leave it as it is.</param>
    /// <param name="unread">
    /// Says the refusal of a record that cannot be read, for one whose loss would mislead; <see langword="null"/> where such
    /// a record begins again.
    /// </param>
    /// <exception cref="HarnessException">It could not be written, or read where <paramref name="unread"/> refuses that.</exception>
    public static void Keep<T>(IFileSystem fileSystem, string path, string said, string consequence, Func<T?, T?> change, Func<Exception, string>? unread = null)
        where T : class
        => Update(fileSystem, path, Window, () =>
        {
            var kept = unread is not null ? Read<T>(fileSystem, path, unread, "Remove that file: the next run writes it again.")
                : TryRead<T>(fileSystem, path, out var read, out _) ? read : null;

            if (change(kept) is { } changed)
            {
                Written(said, consequence, () =>
                {
                    fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);
                    JsonStateFile.Write(fileSystem, path, changed, CancellationToken.None);
                });
            }

            return 0;
        });

    /// <summary>
    /// Runs <paramref name="work"/> with no other process inside the same file's update, waiting for another process's
    /// update of it as <see cref="Update{T}(IFileSystem, string, TimeSpan, Action{WaitTold}, TimeProvider, Func{T}, CancellationToken)"/>
    /// does, told to the running operation's teller (<see cref="Waits.Told"/>) on the system's clock, and ended by nothing
    /// but the bound it is given.
    /// </summary>
    /// <param name="fileSystem">Tells where the file's directory leads, which the mutex is named by (<see cref="NameFor"/>).</param>
    /// <param name="path">The file being updated, which names the mutex.</param>
    /// <param name="window">
    /// How long to wait for another process's update: <see cref="Window"/>, for as long as that process holds it, or a
    /// bound of the caller's own. A held lock is refused at once, and a taken heavy-leg slot is waited for between updates,
    /// never inside one: what waits here is another process's rewrite of the file.
    /// </param>
    /// <param name="work">The read, the decision and the write.</param>
    /// <exception cref="HarnessException">Another process held the file for longer than a bound the caller gave allows.</exception>
    public static T Update<T>(IFileSystem fileSystem, string path, TimeSpan window, Func<T> work)
        => Update(fileSystem, path, window, Waits.Told, TimeProvider.System, work, CancellationToken.None);

    /// <summary>
    /// Runs <paramref name="work"/> as <see cref="Update{T}(IFileSystem, string, TimeSpan, Func{T})"/> does, and says what it gave to
    /// say afterwards once the file is let go - and only where the work was done, since a line about a change that was
    /// never written would be untrue. The change stands by then, so a line that cannot be said never leaves what it took
    /// with a caller that was never told it: each other line is still said, what the change took is given back
    /// (<paramref name="giveBack"/>), and the line's failure is raised once it is.
    /// </summary>
    /// <remarks>
    /// Said while the file is held, a line would hold every other process's change of it for as long as the line took
    /// to write: a console whose window has text selected in it, or a pipe nobody reads, takes as long as it likes, and
    /// every process waiting to change the file would wait on it.
    /// </remarks>
    /// <param name="fileSystem">Tells where the file's directory leads, which the mutex is named by (<see cref="NameFor"/>).</param>
    /// <param name="path">The file being updated, which names the mutex.</param>
    /// <param name="window">How long to wait for another process's update: <see cref="Window"/>, for as long as it holds it.</param>
    /// <param name="work">The read, the decision and the write, given where to leave what is to be said afterwards.</param>
    /// <param name="giveBack">
    /// Gives back what the change took, told by its answer, where a line said of it could not be: the caller, raised that
    /// failure, never has the answer to give it back by. <see langword="null"/> where the change took nothing that its
    /// caller does not already hold.
    /// </param>
    /// <exception cref="HarnessException">Another process held the file for longer than a bound the caller gave allows.</exception>
    public static T Update<T>(IFileSystem fileSystem, string path, TimeSpan window, Func<Action<Action>, T> work, Action<T>? giveBack)
        => Update(fileSystem, path, window, work, giveBack, claim: null);

    /// <summary>
    /// Runs <paramref name="work"/> as <see cref="Update{T}(IFileSystem, string, TimeSpan, Func{Action{Action}, T}, Action{T}?)"/> does,
    /// under <paramref name="claim"/> as well where one is given: for a record every system of the machine changes, whose
    /// mutex is each system's own (<see cref="SystemsClaim"/>). A change made inside another's work - one file's record
    /// changed while another's is held - hands what it has to say, and what it took to give back where that could not be
    /// said, to the outermost change, said once that lets go of its file and claim: never while any is held. So is another's
    /// file left at the claim's place (<see cref="SystemsClaim.Claimed.Another"/>), whether the change stood or failed. A claim that
    /// could not be removed as the change ended (<see cref="ClaimLeftException"/>) is raised there too, as a line that could
    /// not be said is: the change stands, so it is never read as one that failed, and what it took is given back, its caller
    /// never told it took it - unless <paramref name="beside"/> makes the one answer that says both.
    /// </summary>
    /// <param name="fileSystem">Tells where the file's directory leads, which the mutex is named by (<see cref="NameFor"/>).</param>
    /// <param name="path">The file being updated, which names the mutex and the claim.</param>
    /// <param name="window">How long to wait for another process's update: <see cref="Window"/>, for as long as it holds it.</param>
    /// <param name="work">The read, the decision and the write, given where to leave what is to be said afterwards.</param>
    /// <param name="giveBack">Gives back what the change took where a line said of it could not be, or where <paramref name="claim"/> was left as it ended; <see langword="null"/> where it took nothing its caller does not hold.</param>
    /// <param name="claim">The claim every system of the machine takes the file's change under; <see langword="null"/> for a file of this system alone.</param>
    /// <param name="beside">
    /// The answer that says both what the change came to and what was met once it stood - a line that could not be said, a claim
    /// left - once what it took is given back: for a change whose answer must not be lost to either, a take refused naming
    /// who holds it among them (<see cref="RunLock"/>); raised by it where the answer holds nothing to keep, and always where
    /// it is <see langword="null"/>. Asked of the outermost change alone, which says what every change inside it met.
    /// </param>
    /// <exception cref="HarnessException">
    /// Another process held the file for longer than a bound the caller gave allows, the claim could not be taken, or the
    /// claim could not be removed as the change ended (<see cref="ClaimLeftException"/>, <see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    public static T Update<T>(
        IFileSystem fileSystem,
        string path,
        TimeSpan window,
        Func<Action<Action>, T> work,
        Action<T>? giveBack,
        SystemsClaim? claim,
        Func<T, Exception, T>? beside = null)
        => Update(fileSystem, path, window, work, giveBack, claim, beside, Waits.Told, TimeProvider.System, MutexOpener.OfTheSystem, CancellationToken.None);

    /// <summary>
    /// The one change of a file every other <c>Update</c> here is a call of: <see cref="Update{T}(IFileSystem, string, TimeSpan, Func{Action{Action}, T}, Action{T}?, SystemsClaim?, Func{T, Exception, T}?)"/>
    /// with each wait told to <paramref name="tell"/> on <paramref name="clock"/>, the mutex's ended by
    /// <paramref name="cancellationToken"/>, and the mutex opened through <paramref name="opener"/> - so what a change has to say,
    /// what it meets at its claim's place and the claim it leaves are kept by one owner, with one hand-off to the outermost
    /// change of the thread, whichever of them was asked.
    /// </summary>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="fileSystem">Tells where the file's directory leads, which the mutex is named by (<see cref="NameFor"/>).</param>
    /// <param name="path">The file being updated, which names the mutex and the claim.</param>
    /// <param name="window">How long to wait for another process's update of this system.</param>
    /// <param name="work">The read, the decision and the write, given where to leave what is to be said afterwards.</param>
    /// <param name="giveBack">Gives back what the change took where a line said of it could not be, or where <paramref name="claim"/> was left as it ended.</param>
    /// <param name="claim">The claim every system of the machine takes the file's change under, taken once this system's mutex is held and let go before it, the mutex let go between two tries of one waited for (<see cref="RecordMutex.LetGoMeanwhile"/>): the mutex orders this system's processes, the claim the systems of the machine; <see langword="null"/> for a file of this system alone.</param>
    /// <param name="beside">The answer that says both what the change came to and what was met once it stood.</param>
    /// <param name="tell">Told where each wait stands, and of another's file left at the claim's place once the file is let go.</param>
    /// <param name="clock">The clock the waits are told on.</param>
    /// <param name="opener">
    /// Opens this system's mutex of the file, and times the waits between two tries of it: the system's, or what a test stands
    /// in for it. One the system will not open stops every run alike (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), said
    /// once, for every file changed here: those every run decides by - the run lock, a log directory's owner, the heavy legs
    /// admitted onto a machine and the set-ups its legs hold - and every other changed through it alike (the workflow cache's
    /// records, an orchestration store's sections, a machine's dispatch queue and claims).
    /// </param>
    /// <param name="cancellationToken">Ends the mutex's wait, before the work begins; the claim's wait is ended by the work's stop as well.</param>
    /// <exception cref="HarnessException">
    /// Another process held the file for longer than a bound the caller gave allows, the claim could not be taken, or removed as
    /// the change ended - raised beside what the work raised, never in its place - or the mutex could not be opened: each a
    /// failure that ends every run.
    /// </exception>
    /// <exception cref="OperationCanceledException">A stop ended a wait; nothing was changed.</exception>
    internal static T Update<T>(
        IFileSystem fileSystem,
        string path,
        TimeSpan window,
        Func<Action<Action>, T> work,
        Action<T>? giveBack,
        SystemsClaim? claim,
        Func<T, Exception, T>? beside,
        Action<WaitTold> tell,
        TimeProvider clock,
        MutexOpener opener,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        var afterwards = new List<Action>();
        var outer = Outermost.Value;
        var handed = outer ?? [];

        // The outermost change of this thread keeps what every change inside it has to say: said once the last file and
        // claim are let go, never while one is held (a change of one file's record inside another's, RunLock.Take's).
        Outermost.Value = handed;

        T answer;
        Func<Exception>? left;
        var stood = false;

        try
        {
            (answer, left) = Changed(
                fileSystem,
                path,
                window,
                tell,
                clock,
                () =>
                {
                    var worked = work(afterwards.Add);
                    stood = true;

                    return worked;
                },
                // Among this change's own lines where it stood; where it failed, whose own are never said, among those that are.
                another => (stood ? afterwards : handed).Add(() => tell(another)),
                cancellationToken,
                claim,
                opener);
        }
        catch (Exception ex) when (outer is null && handed.Count > 0)
        {
            // This change failed, so what it had to say of itself is never said; the changes inside it stood, so theirs is -
            // said once this thread holds no change, as on success: a give-back a line that cannot be said runs is a change
            // of its own then, never one handing its lines to the list being said. Raised as it came, beside whatever
            // saying them raises.
            Outermost.Value = outer;
            ExceptionDispatchInfo.Throw(EachPart.Met(ex, handed)!);
            throw;
        }
        finally
        {
            Outermost.Value = outer;
        }

        if (outer is not null && afterwards.Count == 0 && left is null)
        {
            return answer;
        }

        if (outer is not null)
        {
            // Handed whole to the outermost change: its lines said there in turn, and where one could not be, what this
            // change took given back with the outermost's own.
            outer.Add(() =>
            {
                if (Said(afterwards, left, giveBack, answer) is { } unsaid)
                {
                    ExceptionDispatchInfo.Throw(unsaid);
                }
            });

            return answer;
        }

        // Theirs first, as each was made first; where any could not be said, what this change took is given back too, its
        // caller never told it took it.
        if (Said([.. handed, .. afterwards], left, giveBack, answer) is not { } met)
        {
            return answer;
        }

        if (beside is null)
        {
            ExceptionDispatchInfo.Throw(met);
        }

        return beside(answer, met);
    }

    /// <summary>
    /// Says <paramref name="line"/> once every file this thread is changing is let go - at once where it changes none: whoever
    /// reads what the tool prints may stop reading, and a line written while a record is held would then hold it from every
    /// other process for as long. Said whether the change stood or failed, for it tells what was met, not what was changed.
    /// </summary>
    /// <param name="line">Says the line.</param>
    internal static void Afterwards(Action line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (Outermost.Value is { } handed)
        {
            handed.Add(line);
        }
        else
        {
            line();
        }
    }

    /// <summary>
    /// Says each of <paramref name="lines"/> in turn whatever came before it, and answers what could not be said, the claim
    /// <paramref name="left"/> after them, together once, in one step - work linear in how many lines there are
    /// (<see cref="EachPart.Met"/>) - once what the change took is given back by <paramref name="giveBack"/>, what that met
    /// last; <see langword="null"/> where every line was said and no claim left. The claim is said once the give-back is done,
    /// as it then stands: giving back changes the record again, which removes it.
    /// </summary>
    private static Exception? Said<T>(IReadOnlyList<Action> lines, Func<Exception>? left, Action<T>? giveBack, T answer)
    {
        var unsaid = EachPart.Met(null, lines);

        if (unsaid is null && left is null)
        {
            return null;
        }

        var gaveBack = giveBack is null ? null : EachPart.Met(null, () => giveBack(answer));

        return EachPart.Met(
            unsaid,
            () =>
            {
                if (left is not null)
                {
                    ExceptionDispatchInfo.Throw(left());
                }
            },
            () =>
            {
                if (gaveBack is not null)
                {
                    ExceptionDispatchInfo.Throw(gaveBack);
                }
            });
    }

    /// <summary>
    /// Runs <paramref name="work"/> with no other process inside the same file's update: the one wait every update of a
    /// file every run decides by waits through. Another process's update is waited for for as long as that process holds
    /// the file, or for <paramref name="window"/> where the caller gives a bound of its own: the system lets go a mutex
    /// whose holder ended holding it, so the wait ends where the holder lets go or dies, never at a number of the code's
    /// own. It is told as every wait for what is held here is (<see cref="WaitWatch.Held"/>), as waiting
    /// for another process's change of the file by its path, and ended by <paramref name="cancellationToken"/>.
    /// </summary>
    /// <remarks>
    /// The mutex is held by the calling thread itself, which runs the work, synchronous, and lets it go
    /// (<see cref="RecordMutex.Within{T}"/>); one another holds is waited for, and then held, by a thread of its own
    /// (<see cref="MachineWideMutex.HoldAsync(string, string, TimeSpan, CancellationToken, bool)"/>), as is every mutex of a
    /// change made under a claim, which lets it go between two tries (<see cref="RecordMutex.LetGoMeanwhile"/>). Work that
    /// answers a task would go on once the file is let go, guarded by nothing: it is refused before anything is taken. A work
    /// under a file's update that updates the same file again, however it spells its path, goes on inside the hold it runs
    /// under, as a mutex its own thread held was taken again at once.
    /// </remarks>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="fileSystem">Tells where the file's directory leads, which the mutex is named by (<see cref="NameFor"/>).</param>
    /// <param name="path">The file being updated, which names the mutex.</param>
    /// <param name="window">How long to wait for another process's update: <see cref="Window"/>, for as long as it holds it, or a bound of the caller's own.</param>
    /// <param name="tell">Told where the wait stands, in the one form a wait is told in (<see cref="WaitTold.Line"/>).</param>
    /// <param name="clock">The clock the wait is told on.</param>
    /// <param name="work">The read, the decision and the write.</param>
    /// <param name="cancellationToken">Ends the wait, before the work begins.</param>
    /// <exception cref="HarnessException">Another process held the file for longer than a bound the caller gave allows.</exception>
    /// <exception cref="OperationCanceledException">The token ended the wait; nothing was changed.</exception>
    public static T Update<T>(IFileSystem fileSystem, string path, TimeSpan window, Action<WaitTold> tell, TimeProvider clock, Func<T> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Nothing of its own to say afterwards nor to give back, and a file of this system alone.
        return Update(fileSystem, path, window, _ => work(), giveBack: null, claim: null, beside: null, tell, clock, MutexOpener.OfTheSystem, cancellationToken);
    }

    /// <summary>
    /// The change itself, held: <paramref name="work"/> run with no other change of the file beside it, under this
    /// system's mutex of it and <paramref name="claim"/>, with what it answered, and - where it was done and only the claim
    /// could not then be removed - the failure of that removal (<see cref="ClaimLeftException"/>), <see langword="null"/>
    /// otherwise: a change that stands, for its caller to raise as that, said as the claim stands when it is asked, with
    /// nothing held (<see cref="SystemsClaim.Claimed.AsItStands"/>). Where the work raised, the claim's failure is raised beside it. Another's file left at the claim's place is handed to <paramref name="another"/>, whatever the work came to,
    /// for its caller to say once this has let the file go: never said here, where the file is held.
    /// </summary>
    private static (T Answer, Func<Exception>? ClaimLeft) Changed<T>(
        IFileSystem fileSystem,
        string path,
        TimeSpan window,
        Action<WaitTold> tell,
        TimeProvider clock,
        Func<T> work,
        Action<WaitTold> another,
        CancellationToken cancellationToken,
        SystemsClaim? claim,
        MutexOpener opener)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(tell);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(opener);

        // No type argument can be told to be no task, so each is asked here, the one door of every change.
        if (Awaited<T>.IsTask)
        {
            throw new ArgumentException($"A change of '{path}' answers a {typeof(T).Name}, which goes on once its lock is let go: work under a record's lock is synchronous.", nameof(work));
        }

        var held = HeldHere.Value!;

        if (claim is null)
        {
            var names = RecordMutex.NamesOf(fileSystem, path);

            // As below: a change of this file inside one of it goes on inside that hold.
            if (held.Contains(names[0]))
            {
                return (work(), null);
            }

            IReadOnlyList<string> taking = [.. names.Where(name => !held.Contains(name))];

            return (
                RecordMutex.Within(
                    path,
                    taking,
                    window,
                    tell,
                    clock,
                    opener,
                    () =>
                    {
                        held.UnionWith(taking);

                        try
                        {
                            return work();
                        }
                        finally
                        {
                            held.ExceptWith(taking);
                        }
                    },
                    cancellationToken),
                null);
        }

        using var mutex = RecordMutex.Take(fileSystem, path, held, window, tell, clock, opener, cancellationToken);

        // A work under this file's hold that updates the file again - by whichever spelling of its path - goes on inside the
        // hold, as a mutex its thread holds is taken again at once.
        if (mutex is null)
        {
            return (work(), null);
        }

        held.UnionWith(mutex.Names);

        try
        {
            var claimed = claim.Take(mutex, tell, clock, cancellationToken);
            var done = default(T)!;
            var worked = false;
            Func<Exception>? left = null;

            // The claim removed whatever the work raised, and a removal that fails raised beside the work's own failure,
            // never in its place (EachPart.Done).
            EachPart.Done(
                () =>
                {
                    done = work();
                    worked = true;
                },
                () =>
                {
                    try
                    {
                        claimed.Dispose();
                    }
                    catch (HarnessException ex) when (KnownCauses.Answerable(ex) && worked && ClaimLeftException.Alone(ex))
                    {
                        left = claimed.AsItStands;
                    }

                    if (claimed.Another is { } standing)
                    {
                        another(standing);
                    }
                });

            return (done, left);
        }
        finally
        {
            held.ExceptWith(mutex.Names);
        }
    }

    /// <summary>Whether an answer of type <typeparamref name="T"/> is work still under way.</summary>
    /// <typeparam name="T">What a change's work answers.</typeparam>
    private static class Awaited<T>
    {
        /// <summary>Whether it is a task of either kind.</summary>
        public static readonly bool IsTask = typeof(Task).IsAssignableFrom(typeof(T))
            || typeof(T) == typeof(ValueTask)
            || (typeof(T).IsGenericType && typeof(T).GetGenericTypeDefinition() == typeof(ValueTask<>));
    }

    /// <summary>
    /// The files whose work under an update (<see cref="Update{T}(IFileSystem, string, TimeSpan, Action{WaitTold}, TimeProvider, Func{T}, CancellationToken)"/>)
    /// runs on this thread now, by their mutex's name: the work is synchronous, so the thread it runs on is the one that
    /// asks again.
    /// </summary>
    private static readonly ThreadLocal<HashSet<string>> HeldHere = new(() => new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// What the outermost change running on this thread has to say once it lets every file and claim go
    /// (<see cref="Update{T}(IFileSystem, string, TimeSpan, Func{Action{Action}, T}, Action{T}?, SystemsClaim?, Func{T, Exception, T}?)"/>), where one runs:
    /// a change inside it hands its own lines there, so nothing is said while any file or claim is held.
    /// </summary>
    private static readonly ThreadLocal<List<Action>?> Outermost = new(() => null);

    /// <summary>
    /// The name of the mutex every update of the file takes: one per file, whatever links, junctions and - on Windows - short
    /// names lead to its directory (<see cref="RecordMutex.NamesOf"/>).
    /// </summary>
    /// <param name="fileSystem">Tells where the file's directory leads.</param>
    /// <param name="path">The file being updated.</param>
    /// <exception cref="HarnessException">Where its directory leads could not be asked, as <see cref="RecordMutex.NamesOf"/> says.</exception>
    internal static string NameFor(IFileSystem fileSystem, string path) => RecordMutex.NamesOf(fileSystem, path)[0];
}
