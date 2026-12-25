using System.Collections.Concurrent;
using System.Diagnostics;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Platform;

/// <summary>
/// The machine-wide lock two processes of this tool contend for.
/// </summary>
/// <remarks>
/// A named mutex is the lock .NET offers on Windows, Linux and macOS alike, and everything here that
/// must serialise a read-decide-write across processes takes one: the anchor registries, the run
/// lock, the log owner, the change of an installed program. One implementation, because the two
/// things that go wrong with a mutex — a name that two different subjects share, and an abandoned
/// one read as a failure — go wrong the same way wherever it is used, and a second copy would only
/// fix one of them.
/// <para>
/// On Linux and macOS .NET keeps a named mutex of the user's own in a directory the environment names - <c>XDG_RUNTIME_DIR</c>,
/// <c>TMPDIR</c> on macOS, the home where it names none - so two processes of one user started with different ones, a
/// command over ssh and one of the desktop's session, each take a mutex of their own. So whoever takes the mutex there takes
/// a file besides it (<see cref="MutexFile"/>), below the home the system keeps for the account, which no variable moves: always
/// the mutex first, as a release without the file takes it alone, and let go in the reverse. The two are one lock and one wait
/// (<see cref="MachineWideLock"/>). Where the file cannot be held - no home, one that cannot be written, a file
/// system that keeps no locks - the mutex is held alone, as every release before held it, and that is said once
/// (<see cref="MutexOpener.Alone"/>).
/// </para>
/// </remarks>
public static class MachineWideMutex
{
    /// <summary>
    /// How long the first wait before an open the system failed is tried again lasts; each wait after it lasts twice the
    /// one before, up to <see cref="Waits.SaidEvery"/>.
    /// </summary>
    internal static readonly TimeSpan FirstWait = TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// The name one subject contends under, however its paths are spelled.
    /// </summary>
    /// <param name="prefix">What kind of subject this is, so two kinds never share a name.</param>
    /// <param name="paths">The paths the subject is, in any order.</param>
    /// <param name="ignoreCase">
    /// Whether the paths' case is part of their identity. False on a filesystem that distinguishes
    /// case; true elsewhere, where two spellings name one file and must therefore take one lock.
    /// </param>
    /// <remarks>
    /// Global, so a run started in another terminal session contends for the same subject rather
    /// than quietly getting a lock of its own. The digest is cut to its first sixteen bytes by its owner
    /// (<see cref="FileContentHash.HalfOf"/>), as every version of this tool
    /// cuts it: 128 bits name a subject as surely as the whole digest does, and a version naming the same subject another
    /// way would take a lock of its own beside one an older version holds, so the spelling is kept as it is for good.
    /// </remarks>
    public static string NameFor(string prefix, IEnumerable<string> paths, bool ignoreCase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentNullException.ThrowIfNull(paths);

        var key = string.Join('\n', paths
            .Select(Path.GetFullPath)
            .Select(path => ignoreCase ? path.ToUpperInvariant() : path)
            .Order(StringComparer.Ordinal));

        return $@"Global\dss-harness-{prefix}-" + FileContentHash.HalfOf(FileContentHash.OfText(key));
    }

    /// <summary>Opens the named mutex.</summary>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal.</param>
    /// <exception cref="HarnessException">
    /// The mutex belongs to another user on this machine, or the system refused to open it the same way twice. Reported
    /// rather than worked around: the alternative is proceeding without the lock, which is the state the lock exists to
    /// prevent.
    /// </exception>
    /// <remarks>
    /// An open the system failed with an I/O error is tried again (<see cref="Retrying"/>), a little later each time,
    /// while the system says something new; no count of tries ends it. The one measured is a race: on Linux and macOS the
    /// runtime keeps a named mutex under a directory it creates the first time one is opened, and processes opening theirs
    /// at that moment race to create it. In WSL, 16 processes started together on a fresh <c>/tmp/.dotnet</c>, twenty times
    /// over, failed 54 and then 66 of their 320 openings, the runtime saying a stat of the directory found nothing - a
    /// consumer saw its mkdir find one already there - and none with the retry: the loser finds the directory the next
    /// time it looks. Without it, the leg whose run lost the race ended with an internal error, reported as a host that
    /// could not be reached. An error that lasts - a full disk, a directory nobody may write - says the same the second
    /// time, which ends the tries, and is then said as the file failure the harness met that it is, in its code through its
    /// one owner (<see cref="KnownCauses.UnplacedInOtherWords"/>, 16), never as a refusal: this machine cannot run anything
    /// until it opens, and a machine running a leg for another is one host of many, whose 16 the machine that asked reads as
    /// that host's own failure (<see cref="Execution.LegExit.UnmeasuredAtAHost"/>).
    /// </remarks>
    public static Mutex Open(string name, string subject) => Open(name, subject, MutexOpener.OfTheSystem);

    /// <summary>
    /// Opens a mutex through <paramref name="opener"/> - the system's (<see cref="MutexOpener.OfTheSystem"/>), or what a test
    /// stands in for it - waiting on its clock between tries: the one open of a named mutex of this machine.
    /// </summary>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal.</param>
    /// <param name="opener">Opens the mutex, and times the waits between two tries of it.</param>
    /// <param name="everyRunDecidesBy">
    /// Whether the mutex guards a file every run reads and writes to decide (<see cref="Execution.MachineWideFile"/>): one the
    /// system will not open is then marked the end of every run (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), said
    /// once for the run, never once for each leg that meets it.
    /// </param>
    /// <exception cref="HarnessException">The mutex belongs to another user, or the system refused to open it the same way twice.</exception>
    internal static Mutex Open(string name, string subject, MutexOpener opener, bool everyRunDecidesBy = false)
    {
        ArgumentNullException.ThrowIfNull(opener);

        Exception? failure = null;

        // Opened where it is asked for: a mutex is waited on by the thread that holds it, and the tries are made on the
        // caller's, each wait between them a moment.
        var end = Retrying.RunAsync(
            (_, _) => Task.FromResult(Tried()),
            new RetryWatch($"the lock '{name}' on {subject} to open", static _ => { }, FirstWait, Bound: null, opener.Clock),
            CancellationToken.None).GetAwaiter().GetResult();

        return end.Kind switch
        {
            RetryEndKind.Done => end.Value!,
            RetryEndKind.Final => throw new HarnessException(
                HarnessExit.Refused,
                $"The lock '{name}' on {subject} belongs to another user on this machine, so nothing it guards was read or changed.",
                failure),
            // Tried's file failure, said the same twice, the one other end an unbounded, unstoppable try makes: the failure
            // it carries said, never one made up here.
            RetryEndKind.Repeated => throw Said(
                failure!,
                why => $"The lock '{name}' on {subject} could not be opened, the system refusing it the same way twice, saying: "
                    + $"{why} Nothing it guards was read or changed, and nothing can run on this machine until "
                    + "it opens: fix what the system said, and run the command again."),
            _ => throw new System.Diagnostics.UnreachableException($"An open tried with no bound and no stop ended {end.Kind}."),
        };

        // A file every run decides by marks it the end of every run; any other lock's is the one command's file failure.
        HarnessException Said(Exception met, Func<string, string> words)
            => everyRunDecidesBy ? KnownCauses.InAFileEveryRunDecidesBy(met, words) : KnownCauses.UnplacedInOtherWords(met, words);

        RetryTry<Mutex> Tried()
        {
            try
            {
                return new RetryTry<Mutex>.Done(opener.Create(name));
            }
            catch (UnauthorizedAccessException ex)
            {
                failure = ex;
                return new RetryTry<Mutex>.Final(ex.Message);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // What the system said is the failure and its state alike: said again, it is the same failure, which a
                // further try would meet a third time.
                failure = ex;
                return new RetryTry<Mutex>.Failed(ex.Message, ex.Message);
            }
        }
    }

    /// <summary>The lock <paramref name="name"/>, its mutex opened (<see cref="Open(string, string, MutexOpener, bool)"/>) and nothing of it taken yet.</summary>
    private static MachineWideLock Lock(string name, string subject, MutexOpener opener, bool everyRunDecidesBy = false)
        => new(Open(name, subject, opener, everyRunDecidesBy), opener, name, subject, everyRunDecidesBy);

    /// <summary>Waits for the mutex, treating an abandoned one as taken.</summary>
    /// <param name="mutex">The mutex.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>Whether it was taken, and so must be released.</returns>
    /// <remarks>
    /// <para>
    /// A previous holder that exited while holding it passes ownership to this thread, which is a
    /// success and not a failure: a holder that ended can never let it go, so refusing would lock its
    /// subject until the machine restarts. Taking it promises nothing of what that holder left, which is
    /// each subject's own to tell: a registry, a record, a ledger or an installed program is written by
    /// replacing a whole file, so nothing of theirs is half written; the main tree's lock guards work of
    /// many files, and a fold or a command that ended part way left the tree as it stopped, the fold's
    /// own records saying what it wrote (<c>MainTreeWriteLock</c>).
    /// </para>
    /// <para>
    /// The time is kept by a clock that never steps. On Linux the runtime ends a wait for a named mutex at a deadline on
    /// the wall clock - a robust pthread mutex's timed lock takes no other - and a WSL clock, measured stepping back by
    /// 24.8 seconds and forward again by as much every five seconds, passes that deadline at once: a wait half a second
    /// old ended as though the whole window had passed, and the update was refused as one another process had held the
    /// file through. A wait ended early is waited again for what is left. A step back lengthens a wait by as much, which
    /// only delays giving up on a mutex nobody lets go of.
    /// </para>
    /// </remarks>
    public static bool Wait(Mutex mutex, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(mutex);

        var started = Stopwatch.GetTimestamp();

        return Wait(
            slice =>
            {
                try
                {
                    return mutex.WaitOne(slice);
                }
                catch (AbandonedMutexException)
                {
                    return true;
                }
            },
            timeout,
            () => Stopwatch.GetElapsedTime(started));
    }

    /// <summary>
    /// Takes the mutex <paramref name="name"/> where nobody holds it, for work that awaits while it holds it; or
    /// <see langword="null"/> at once where another holds it.
    /// </summary>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal to open it.</param>
    /// <returns>The hold, which lets the mutex go when it is disposed, from whichever thread disposes it.</returns>
    /// <exception cref="HarnessException">The mutex could not be opened, as <see cref="Open(string, string)"/> says.</exception>
    /// <remarks>
    /// A mutex is released by the thread that took it, and work that awaits may go on on another, so the hold keeps
    /// a thread of its own that takes the mutex, waits to be let go, and releases it (<see cref="MachineWideHold"/>).
    /// A mutex whose holder ended holding it is taken, as <see cref="Wait(Mutex, TimeSpan)"/> takes one.
    /// </remarks>
    public static MachineWideHold? TryHold(string name, string subject) => TryHold(name, subject, MutexOpener.OfTheSystem);

    /// <summary>
    /// Takes the mutex <paramref name="name"/> as <see cref="TryHold(string, string)"/> does, opened through
    /// <paramref name="opener"/>: the system's, or what a test stands in for it.
    /// </summary>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal to open it.</param>
    /// <param name="opener">Opens the mutex, and times the waits between two tries of it.</param>
    /// <returns>The hold; or <see langword="null"/> at once where another holds it.</returns>
    /// <exception cref="HarnessException">The mutex could not be opened, as <see cref="Open(string, string)"/> says.</exception>
    internal static MachineWideHold? TryHold(string name, string subject, MutexOpener opener)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(opener);

        return MachineWideHold.TryTake(name, () => Lock(name, subject, opener));
    }

    /// <summary>
    /// Takes the mutex <paramref name="name"/> on a thread of its own, waiting as long as <paramref name="timeout"/>
    /// allows and <paramref name="cancellationToken"/> leaves it, for work that awaits while it holds it.
    /// </summary>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal to open it.</param>
    /// <param name="timeout">How long the whole wait may last; <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> for as long as the token leaves it.</param>
    /// <param name="cancellationToken">Ends the wait where it has not taken the mutex.</param>
    /// <param name="everyRunDecidesBy">
    /// Whether the mutex guards a file every run reads and writes to decide, which marks one the system will not open the end
    /// of every run (<see cref="Open(string, string, MutexOpener, bool)"/>).
    /// </param>
    /// <returns>
    /// The hold, which says how long it waited (<see cref="MachineWideHold.Waited"/>) and lets the mutex go when it is
    /// disposed, from whichever thread disposes it; or <see langword="null"/> where the wait ended - the token fired, or
    /// the whole of <paramref name="timeout"/> passed - without taking it.
    /// </returns>
    /// <exception cref="HarnessException">The mutex could not be opened, as <see cref="Open(string, string)"/> says.</exception>
    /// <remarks>
    /// A mutex is released by the thread that took it, and work that awaits may go on on another, so the hold keeps
    /// a thread of its own that takes the mutex, waits to be let go, and releases it (<see cref="MachineWideHold"/>).
    /// That thread blocks for the whole of the wait, a slice of at most a second at a time, so the token is seen within a
    /// second of firing; the caller awaits the hold, so nothing of the pool is held while it waits. A mutex whose holder
    /// ended holding it is taken, as <see cref="Wait(Mutex, TimeSpan)"/> takes one.
    /// </remarks>
    public static Task<MachineWideHold?> HoldAsync(string name, string subject, TimeSpan timeout, CancellationToken cancellationToken, bool everyRunDecidesBy = false)
        => HoldAsync(name, subject, timeout, MutexOpener.OfTheSystem, cancellationToken, everyRunDecidesBy);

    /// <summary>
    /// Takes the mutex <paramref name="name"/> as <see cref="HoldAsync(string, string, TimeSpan, CancellationToken, bool)"/>
    /// does, opened through <paramref name="opener"/>: the system's, or what a test stands in for it.
    /// </summary>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal to open it.</param>
    /// <param name="timeout">How long the whole wait may last.</param>
    /// <param name="opener">Opens the mutex, and times the waits between two tries of it.</param>
    /// <param name="cancellationToken">Ends the wait where it has not taken the mutex.</param>
    /// <param name="everyRunDecidesBy">Whether the mutex guards a file every run reads and writes to decide.</param>
    /// <returns>The hold; or <see langword="null"/> where the wait ended without taking it.</returns>
    /// <exception cref="HarnessException">The mutex could not be opened, as <see cref="Open(string, string)"/> says.</exception>
    internal static Task<MachineWideHold?> HoldAsync(string name, string subject, TimeSpan timeout, MutexOpener opener, CancellationToken cancellationToken, bool everyRunDecidesBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(opener);

        return MachineWideHold.TakeAsync(name, () => Lock(name, subject, opener, everyRunDecidesBy), timeout, cancellationToken);
    }

    /// <summary>
    /// Takes the mutex <paramref name="name"/> on the calling thread itself where nobody holds it, for synchronous work this
    /// thread does while it holds it: the answer, which no await and no other thread can be handed, lets it go when it is
    /// disposed, and says whether it holds anything (<see cref="MachineWideHereHold.Held"/>).
    /// </summary>
    /// <remarks>
    /// The system hands a mutex to the thread that holds it as often as it asks, so a second take of it here would be let in
    /// beside the first as though nobody held it: it is refused as the fault of the code that asks. A mutex whose holder
    /// ended holding it is taken, as <see cref="Wait(Mutex, TimeSpan)"/> takes one.
    /// </remarks>
    /// <param name="name">The name, from <see cref="NameFor"/>.</param>
    /// <param name="subject">What is being locked, named in a refusal to open it.</param>
    /// <param name="opener">Opens the mutex, and times the waits between two tries of it.</param>
    /// <param name="everyRunDecidesBy">Whether the mutex guards a file every run reads and writes to decide.</param>
    /// <exception cref="InvalidOperationException">This thread holds the mutex already through this very call; nothing was taken.</exception>
    /// <exception cref="HarnessException">The mutex could not be opened, as <see cref="Open(string, string)"/> says.</exception>
    internal static MachineWideHereHold TryHoldHere(string name, string subject, MutexOpener opener, bool everyRunDecidesBy = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(opener);

        return MachineWideHereHold.Take(name, subject, () => Lock(name, subject, opener, everyRunDecidesBy));
    }

    /// <summary>Waits through <paramref name="waitFor"/>, for as long as <paramref name="timeout"/> allows by <paramref name="elapsed"/>.</summary>
    /// <param name="waitFor">Waits for the mutex for at most the time it is given, and says whether it was taken.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <param name="elapsed">How long has passed since the wait began.</param>
    /// <returns>Whether it was taken.</returns>
    internal static bool Wait(Func<TimeSpan, bool> waitFor, TimeSpan timeout, Func<TimeSpan> elapsed)
    {
        ArgumentNullException.ThrowIfNull(waitFor);
        ArgumentNullException.ThrowIfNull(elapsed);

        while (true)
        {
            var left = timeout - elapsed();

            if (waitFor(left > TimeSpan.Zero ? left : TimeSpan.Zero))
            {
                return true;
            }

            if (elapsed() >= timeout)
            {
                return false;
            }
        }
    }
}

/// <summary>
/// One machine-wide lock as a thread takes it: the mutex, and on Linux and macOS the file besides it (<see cref="MutexFile"/>), taken
/// in that order and let go in the reverse. A type of one thread's, for a mutex is.
/// </summary>
internal sealed class MachineWideLock : IDisposable
{
    private readonly Mutex _mutex;
    private readonly MutexOpener _opener;
    private readonly string _name;
    private readonly string _subject;
    private readonly bool _everyRunDecidesBy;
    private MutexFile? _file;
    private bool _held;

    /// <summary>The lock of <paramref name="mutex"/>, held by nobody here yet.</summary>
    /// <param name="mutex">The mutex, open: this one's to close.</param>
    /// <param name="opener">Names the file besides it, and says where it cannot be held.</param>
    /// <param name="name">The mutex's name.</param>
    /// <param name="subject">What is being locked, named where the wait for another's hold fails.</param>
    /// <param name="everyRunDecidesBy">Whether every run decides by what it locks, which such a failure ends (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>).</param>
    public MachineWideLock(Mutex mutex, MutexOpener opener, string name, string subject, bool everyRunDecidesBy)
        => (_mutex, _opener, _name, _subject, _everyRunDecidesBy) = (mutex, opener, name, subject, everyRunDecidesBy);

    /// <summary>
    /// Waits for the whole lock at most <paramref name="timeout"/>. The mutex taken and its file not, the mutex is kept and the
    /// next wait goes on for the file: whoever holds the file and not this mutex waits for nothing of this one's, so the two never wait for each other.
    /// </summary>
    /// <param name="timeout">How long to wait, for the mutex and the file together.</param>
    /// <returns>Whether the lock is held, until this is disposed.</returns>
    /// <exception cref="HarnessException">Another held the file, and the wait for it failed: the lock is the other's, never held without its file.</exception>
    public bool Wait(TimeSpan timeout)
    {
        var started = Stopwatch.GetTimestamp();

        if (!_held)
        {
            if (!MachineWideMutex.Wait(_mutex, timeout))
            {
                return false;
            }

            _held = true;
            _file = _opener.FileOf(_name);
        }

        try
        {
            return _file is null || _file.Take(timeout - Stopwatch.GetElapsedTime(started));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            if (_file!.AnotherHolds)
            {
                string Said(string why) => $"The lock '{_name}' on {_subject} is held by another process, and the wait for it failed, the system saying: {why} "
                    + "Nothing it guards was read or changed: fix what the system said, and run the command again.";

                throw _everyRunDecidesBy ? KnownCauses.InAFileEveryRunDecidesBy(ex, Said) : KnownCauses.UnplacedInOtherWords(ex, Said);
            }

            _file.Dispose();
            _file = null;
            _opener.Alone(ex.Message);

            return true;
        }
    }

    /// <summary>Lets go of what of it is held, the file first, and closes the mutex.</summary>
    public void Dispose()
    {
        try
        {
            _file?.Dispose();
        }
        finally
        {
            if (_held)
            {
                _held = false;
                _mutex.ReleaseMutex();
            }

            _mutex.Dispose();
        }
    }
}

/// <summary>
/// A machine-wide mutex held by the thread that took it, for synchronous work of that thread
/// (<see cref="MachineWideMutex.TryHoldHere"/>), or the answer that another holds it. A type of the stack alone: it is kept in
/// no field and across no await, so the thread that takes the mutex is the one that lets it go.
/// </summary>
internal readonly ref struct MachineWideHereHold
{
    /// <summary>The names of the mutexes this thread holds so.</summary>
    [ThreadStatic]
    private static HashSet<string>? taken;

    private readonly MachineWideLock? _lock;
    private readonly string _name;

    private MachineWideHereHold(MachineWideLock? taken, string name) => (_lock, _name) = (taken, name);

    /// <summary>Whether the mutex was taken; where another holds it, there is nothing to let go.</summary>
    public bool Held => _lock is not null;

    /// <summary>Looks once at the mutex <paramref name="open"/> opens, taking it where nobody holds it.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="subject">What it locks, named in the refusal of a second take.</param>
    /// <param name="open">Opens it.</param>
    internal static MachineWideHereHold Take(string name, string subject, Func<MachineWideLock> open)
    {
        var names = taken ??= new HashSet<string>(StringComparer.Ordinal);

        if (names.Contains(name))
        {
            throw new InvalidOperationException($"The lock '{name}' on {subject} is asked for again by the thread that holds it, which the system would let in beside itself.");
        }

        var opened = open();
        var held = false;

        try
        {
            held = opened.Wait(TimeSpan.Zero);
        }
        finally
        {
            if (!held)
            {
                opened.Dispose();
            }
        }

        return new MachineWideHereHold(held && names.Add(name) ? opened : null, name);
    }

    /// <summary>Lets the mutex go, where it was taken.</summary>
    public void Dispose()
    {
        if (_lock is null)
        {
            return;
        }

        _ = taken!.Remove(_name);
        _lock.Dispose();
    }
}

/// <summary>
/// A machine-wide mutex held for work that awaits: taken and released by a thread of the hold's own, which keeps it until
/// the hold is disposed.
/// </summary>
/// <remarks>
/// A mutex belongs to the thread that took it, which alone can release it, and the continuation of an await may run on any
/// thread: a mutex taken before an await and released after it is released by a thread that does not hold it, which
/// throws and leaves the mutex held until the process ends. So the thread that takes it here does nothing else, and
/// releases it when it is let go. It is a background thread, so a process that ends holding the mutex is not kept
/// alive by it: the system then passes the mutex on as one its holder ended holding, and the next to wait takes it.
/// </remarks>
public sealed class MachineWideHold : IDisposable
{
    /// <summary>How long a slice of a waiting take waits before the take looks again at its token and its bound.</summary>
    internal static readonly TimeSpan Slice = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The takes a test waits to see begin waiting, by the mutex's name: empty outside tests, so a take that met a holder
    /// finds nothing to tell (<see cref="WaitBegins"/>).
    /// </summary>
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Watched = new(StringComparer.Ordinal);

    private readonly Thread _holder;
    private readonly ManualResetEventSlim _letGo;
    private int _released;

    private MachineWideHold(Thread holder, ManualResetEventSlim letGo, TimeSpan waited)
    {
        _holder = holder;
        _letGo = letGo;
        Waited = waited;
    }

    /// <summary>
    /// How long it took to take the mutex: zero where its first look took it, held by nobody; where that look met a
    /// holder, the time from it to the take, never zero - so a wait however short is told from none.
    /// </summary>
    public TimeSpan Waited { get; }

    /// <summary>Whether the hold has been let go, after which it guards nothing.</summary>
    public bool Released => Volatile.Read(ref _released) != 0;

    /// <summary>Lets the mutex go, and returns once it has been released.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
        {
            return;
        }

        _letGo.Set();
        _holder.Join();
        _letGo.Dispose();
    }

    /// <summary>
    /// Completes once a take of the mutex <paramref name="name"/> has met a holder and begins to wait for it: what a test
    /// awaits before it lets its own hold go, so the take it lets in has waited whatever the machine's load, never a span
    /// of the clock. Asked before the take begins, and answered once, by the first take of that name to wait.
    /// </summary>
    /// <param name="name">The mutex's name, from <see cref="MachineWideMutex.NameFor"/>.</param>
    internal static Task WaitBegins(string name)
        => Watched.GetOrAdd(name, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    /// <summary>
    /// Opens a mutex through <paramref name="open"/> on a thread of its own and takes it where nobody holds it; or
    /// <see langword="null"/> where another does.
    /// </summary>
    /// <param name="name">The mutex's name (<see cref="MachineWideMutex.NameFor"/>).</param>
    /// <param name="open">Opens the mutex, refusing as <see cref="MachineWideMutex.Open(string, string)"/> does.</param>
    /// <exception cref="HarnessException">The mutex could not be opened.</exception>
    /// <remarks>
    /// It blocks on the holding thread's own answer, which that thread gives without the pool: a take that never waits
    /// answers in the moment its thread looks, however busy the pool is.
    /// </remarks>
    internal static MachineWideHold? TryTake(string name, Func<MachineWideLock> open)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(open);

        var (taken, holder, letGo) = Start(name, open, TimeSpan.Zero, CancellationToken.None);

        try
        {
            return Kept(taken.Task.GetAwaiter().GetResult(), holder, letGo);
        }
        catch
        {
            Closed(holder, letGo);
            throw;
        }
    }

    /// <summary>
    /// Opens a mutex through <paramref name="open"/> on a thread of its own and takes it, waiting as long as
    /// <paramref name="timeout"/> allows and <paramref name="cancellationToken"/> leaves it; or <see langword="null"/>
    /// where the wait ended without taking it.
    /// </summary>
    /// <param name="name">The mutex's name (<see cref="MachineWideMutex.NameFor"/>), which a test watching for the take to wait names (<see cref="WaitBegins"/>).</param>
    /// <param name="open">Opens the mutex, refusing as <see cref="MachineWideMutex.Open(string, string)"/> does.</param>
    /// <param name="timeout">The whole of the wait; <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> for as long as the token leaves it.</param>
    /// <param name="cancellationToken">Ends the wait where it has not taken the mutex.</param>
    /// <exception cref="HarnessException">The mutex could not be opened.</exception>
    internal static async Task<MachineWideHold?> TakeAsync(string name, Func<MachineWideLock> open, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(open);

        var (taken, holder, letGo) = Start(name, open, timeout == System.Threading.Timeout.InfiniteTimeSpan ? TimeSpan.MaxValue : timeout, cancellationToken);

        try
        {
            return Kept(await taken.Task.ConfigureAwait(false), holder, letGo);
        }
        catch
        {
            Closed(holder, letGo);
            throw;
        }
    }

    /// <summary>Starts the holding thread of one take: its answer, the thread, and what lets the mutex go once taken.</summary>
    private static (TaskCompletionSource<MachineWideHold?> Taken, Thread Holder, ManualResetEventSlim LetGo) Start(
        string name,
        Func<MachineWideLock> open,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var taken = new TaskCompletionSource<MachineWideHold?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var letGo = new ManualResetEventSlim();
        var holder = new Thread(() => HoldFor(name, open, taken, letGo, timeout, cancellationToken))
        {
            IsBackground = true,
            Name = "machine-wide hold",
        };

        holder.Start();

        return (taken, holder, letGo);
    }

    /// <summary>The hold, where the take took the mutex; where it did not, its thread ended and its signal closed, and null.</summary>
    private static MachineWideHold? Kept(MachineWideHold? hold, Thread holder, ManualResetEventSlim letGo)
    {
        if (hold is null)
        {
            Closed(holder, letGo);
        }

        return hold;
    }

    /// <summary>Waits for the holding thread of a take that holds nothing to end, and closes its signal.</summary>
    private static void Closed(Thread holder, ManualResetEventSlim letGo)
    {
        holder.Join();
        letGo.Dispose();
    }

    /// <summary>
    /// The holding thread: opens the mutex, takes it where nobody holds it and where the wait still allows it, says how
    /// long it waited, and where it did, keeps it until it is let go. Its first look takes a free mutex at once; one that
    /// meets a holder begins to wait, a slice at a time, and tells a test watching for it.
    /// </summary>
    private static void HoldFor(
        string name,
        Func<MachineWideLock> open,
        TaskCompletionSource<MachineWideHold?> taken,
        ManualResetEventSlim letGo,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        MachineWideLock opened;

        try
        {
            opened = open();
        }
        catch (Exception ex)
        {
            taken.SetException(ex);
            return;
        }

        using (opened)
        {
            var started = Stopwatch.GetTimestamp();

            for (var looked = false; ; looked = true)
            {
                bool held;

                try
                {
                    var left = timeout - Stopwatch.GetElapsedTime(started);
                    held = opened.Wait(!looked ? TimeSpan.Zero : left > Slice ? Slice : left > TimeSpan.Zero ? left : TimeSpan.Zero);
                }
                catch (Exception ex)
                {
                    taken.SetException(ex);
                    return;
                }

                var waited = Stopwatch.GetElapsedTime(started);

                if (held)
                {
                    taken.SetResult(new MachineWideHold(Thread.CurrentThread, letGo, !looked ? TimeSpan.Zero : waited > TimeSpan.Zero ? waited : TimeSpan.FromTicks(1)));
                    letGo.Wait();
                    return;
                }

                if (cancellationToken.IsCancellationRequested || waited >= timeout)
                {
                    taken.SetResult(null);
                    return;
                }

                if (!looked && !Watched.IsEmpty && Watched.TryRemove(name, out var watching))
                {
                    watching.TrySetResult();
                }
            }
        }
    }
}
