using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Execution;

/// <summary>
/// This system's exclusion of one record every process on the machine changes (<see cref="MachineWideFile"/>), held: the
/// mutex of the place the record is at, and - where its path is spelt through a link - the one its spelling names, which a
/// release before this one takes. Made by a take alone (<see cref="Take"/>), which names them itself of the record's path
/// (<see cref="NamesOf"/>), so whoever is handed one holds the record it names - never another's - until it is let go.
/// </summary>
internal sealed class RecordMutex : IDisposable
{
    private readonly Func<CancellationToken, IReadOnlyList<MachineWideHold>> _take;
    private IReadOnlyList<MachineWideHold> _holds;

    private RecordMutex(string path, IReadOnlyList<string> names, Func<CancellationToken, IReadOnlyList<MachineWideHold>> take, CancellationToken cancellationToken)
    {
        Path = path;
        Names = names;
        _take = take;
        _holds = take(cancellationToken);
    }

    /// <summary>The record, as the change that took it spells it.</summary>
    public string Path { get; }

    /// <summary>The names of the mutexes it took and holds, in the order it took them: the record's (<see cref="NamesOf"/>) that its thread did not hold already.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Whether it was let go, after which it guards nothing.</summary>
    public bool Released { get; private set; }

    /// <summary>
    /// The names of the mutexes a change of the record <paramref name="path"/> takes, in the order it takes them: first the
    /// one of the place it is at - its own name in the directory its path leads to, every link, junction and short name on
    /// the way followed (<see cref="PathContainment.PlaceOrSpelling"/>) - which every spelling of the record shares, so one
    /// mutex orders every process's and every thread's change of it; then, where its spelling names another, that one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The spelling's is the name every release before this one takes, kept for good: without it, this one's change of a
    /// record reached through a link would run beside an older release's through that link. One of such a release's through
    /// another spelling, that is not the place's either, is under a mutex nothing here can name, and still does. Each name of a record's place is taken before the
    /// name of any spelling of it, so no two changes of this release each hold what the other waits for.
    /// </para>
    /// <para>
    /// A directory whose way cannot be walked - a place on it no reader sees past, a volume the system gives no name - is
    /// named as it is spelt, as every release before this one names it: a place that only cannot be told stops no change.
    /// Where a volume is mounted at two places, each is a place of its own.
    /// </para>
    /// <para>
    /// Case is always folded, whatever the filesystem says. On a case-sensitive one that can only make two genuinely
    /// different files share a lock, which costs a moment of waiting; the other way round, two spellings of one file would
    /// each believe they held it.
    /// </para>
    /// </remarks>
    /// <param name="fileSystem">Tells where the record's directory leads.</param>
    /// <param name="path">The record; its directory may not be there yet.</param>
    /// <exception cref="HarnessException">
    /// Where the directory leads could not be asked, for a reason that says nothing of where that is: in the code of a file
    /// failure the harness met (<see cref="HarnessExit.FileFailed"/>), the end of every run.
    /// </exception>
    public static IReadOnlyList<string> NamesOf(IFileSystem fileSystem, string path)
        => [.. new[] { NameOf(PlaceOf(fileSystem, path)), NameOf(System.IO.Path.GetFullPath(path)) }.Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The place of the record <paramref name="path"/> its first mutex is named by (<see cref="NamesOf"/>): its own name in the
    /// directory its path leads to, or its path whole as it is spelt where that way cannot be walked - one text for one mutex, but
    /// for letter case, however the record is spelt. The one owner of it: whoever takes several records' mutexes one inside another
    /// orders them by it, as two orders made of the spellings would bring two processes to wait on each other's.
    /// </summary>
    /// <param name="fileSystem">Tells where the record's directory leads.</param>
    /// <param name="path">The record; its directory may not be there yet.</param>
    /// <exception cref="HarnessException">As <see cref="NamesOf"/> says.</exception>
    public static string PlaceOf(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var spelt = System.IO.Path.GetFullPath(path);

        if (System.IO.Path.GetDirectoryName(spelt) is not { } directory)
        {
            return spelt;
        }

        PathPlace place;

        try
        {
            place = PathContainment.PlaceOrSpelling(fileSystem, directory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.InAFileEveryRunDecidesBy(
                ex,
                why => $"Where '{directory}' leads, which the lock on '{path}' is named by, could not be told: {why} Until it can be, that file is not changed.");
        }

        return System.IO.Path.Combine(place.Text, System.IO.Path.GetFileName(spelt));
    }

    /// <summary>The mutex a record at <paramref name="place"/>, whole, is named by.</summary>
    private static string NameOf(string place) => MachineWideMutex.NameFor("file", [place], ignoreCase: true);

    /// <summary>
    /// Takes the mutexes of the record <paramref name="path"/> (<see cref="NamesOf"/>) in turn, waiting for as long as another
    /// process's change of it holds each, or for <paramref name="window"/> over them all where the caller gives a bound of its own:
    /// those the calling thread does not hold already (<paramref name="held"/>), since a wait on one it holds - the hold is
    /// another thread's - would wait on itself for ever. <see langword="null"/>, nothing taken, where it holds the one of the
    /// record's place: a change of the record it makes then goes on inside that hold.
    /// </summary>
    /// <param name="fileSystem">Tells where the record's directory leads.</param>
    /// <param name="path">The record.</param>
    /// <param name="held">The names the calling thread holds already, of whichever records (<see cref="Names"/>).</param>
    /// <param name="window">How long the whole take may wait: <see cref="MachineWideFile.Window"/>, or a bound of the caller's own.</param>
    /// <param name="tell">Told where each wait stands.</param>
    /// <param name="clock">The clock the waits are told on.</param>
    /// <param name="opener">Opens each mutex, and times the waits between two tries of it.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="HarnessException">
    /// Another process held the record for longer than a bound the caller gave allows (<see cref="HarnessExit.Refused"/>), or
    /// where its directory leads could not be asked (<see cref="NamesOf"/>) or a mutex not opened, each the end of every run;
    /// nothing is held.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token ended the wait; nothing is held.</exception>
    public static RecordMutex? Take(
        IFileSystem fileSystem,
        string path,
        IReadOnlySet<string> held,
        TimeSpan window,
        Action<WaitTold> tell,
        TimeProvider clock,
        MutexOpener opener,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(held);

        var names = NamesOf(fileSystem, path);

        if (held.Contains(names[0]))
        {
            return null;
        }

        // Another name this thread holds already is another file's, never waited on by the thread that holds it.
        IReadOnlyList<string> taking = [.. names.Where(name => !held.Contains(name))];

        return new RecordMutex(path, taking, stop => Holds(path, taking, window, tell, clock, opener, stop), cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="work"/>, synchronous, under the mutexes of the record <paramref name="path"/>
    /// (<see cref="NamesOf"/>), taken in turn as <see cref="Take"/> takes them and let go, the last taken first, however the
    /// work ends. One nobody holds is held by the calling thread itself (<see cref="MachineWideMutex.TryHoldHere"/>), which
    /// runs the work and lets it go; only one another holds is waited for, and then held, by a thread of its own, as
    /// <see cref="Take"/> does for all: starting a thread and waiting for it to end at each change of a record is what a
    /// change on a busy machine took most of its time for.
    /// </summary>
    /// <remarks>
    /// No hold leaves this call, so the thread that takes a mutex is the one that lets it go, whatever the work is.
    /// </remarks>
    /// <typeparam name="T">What the work answers: never a task, which its one caller refuses (<see cref="MachineWideFile"/>).</typeparam>
    /// <param name="path">The record.</param>
    /// <param name="names">The mutexes to take, in order: the record's that the calling thread does not hold already.</param>
    /// <param name="window">How long the whole take may wait: <see cref="MachineWideFile.Window"/>, or a bound of the caller's own.</param>
    /// <param name="tell">Told where each wait stands.</param>
    /// <param name="clock">The clock the waits are told on.</param>
    /// <param name="opener">Opens each mutex, and times the waits between two tries of it.</param>
    /// <param name="work">The work.</param>
    /// <param name="cancellationToken">Ends the wait, before the work begins.</param>
    /// <exception cref="HarnessException">As <see cref="Take"/> says; nothing is held, and the work was not begun.</exception>
    /// <exception cref="OperationCanceledException">The token ended the wait; nothing is held, and the work was not begun.</exception>
    public static T Within<T>(
        string path,
        IReadOnlyList<string> names,
        TimeSpan window,
        Action<WaitTold> tell,
        TimeProvider clock,
        MutexOpener opener,
        Func<T> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(work);

        return From(0, TimeSpan.Zero);

        T From(int at, TimeSpan waited)
        {
            if (at == names.Count)
            {
                return work();
            }

            using (var here = MachineWideMutex.TryHoldHere(names[at], $"'{path}'", opener, everyRunDecidesBy: true))
            {
                if (here.Held)
                {
                    return From(at + 1, waited);
                }
            }

            using var hold = Held(path, names[at], waited, window, tell, clock, opener, cancellationToken);

            return From(at + 1, waited + hold.Waited);
        }
    }

    /// <summary>
    /// Lets every mutex go while what the record is changed under besides them is waited for, until they are taken again
    /// (<see cref="TakeAgain"/>): whoever is to let that go may have to change the record for it, and would wait on these. The
    /// thread still counts as holding them, making no other change of the record meanwhile.
    /// </summary>
    public void LetGoMeanwhile()
    {
        var holds = _holds;

        _holds = [];
        LetGo(holds);
    }

    /// <summary>Takes every mutex again, in the order they were taken first, where they were let go meanwhile (<see cref="LetGoMeanwhile"/>); nothing where they are held.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="HarnessException">As <see cref="Take"/> says; nothing is held.</exception>
    /// <exception cref="OperationCanceledException">The token ended the wait; nothing is held.</exception>
    public void TakeAgain(CancellationToken cancellationToken)
    {
        if (_holds.Count == 0)
        {
            _holds = _take(cancellationToken);
        }
    }

    /// <summary>The mutexes <paramref name="taking"/> names taken in turn (<see cref="Take"/>): each held, or none.</summary>
    private static IReadOnlyList<MachineWideHold> Holds(
        string path,
        IReadOnlyList<string> taking,
        TimeSpan window,
        Action<WaitTold> tell,
        TimeProvider clock,
        MutexOpener opener,
        CancellationToken cancellationToken)
    {
        var holds = new List<MachineWideHold>();

        try
        {
            foreach (var name in taking)
            {
                var waited = holds.Aggregate(TimeSpan.Zero, (sum, hold) => sum + hold.Waited);
                holds.Add(Held(path, name, waited, window, tell, clock, opener, cancellationToken));
            }

            return holds;
        }
        catch
        {
            LetGo(holds);
            throw;
        }
    }

    /// <summary>The mutex <paramref name="name"/> of the record <paramref name="path"/>, waited for and held by a thread of its own, the take having waited <paramref name="waited"/> of <paramref name="window"/> already.</summary>
    private static MachineWideHold Held(
        string path,
        string name,
        TimeSpan waited,
        TimeSpan window,
        Action<WaitTold> tell,
        TimeProvider clock,
        MutexOpener opener,
        CancellationToken cancellationToken)
    {
        // The caller's bound is the holds' own: the take ends there with nothing held, as it ends at the token.
        var left = window == Timeout.InfiniteTimeSpan ? window : window > waited ? window - waited : TimeSpan.Zero;
        var end = Waits.ForAsync(
                // The file every run decides by: its mutex the system will not open stops every run alike, said once.
                token => MachineWideMutex.HoldAsync(name, $"'{path}'", left, opener, token, everyRunDecidesBy: true),
                new WaitWatch($"another process's change of '{path}'", tell, Bound: null, clock) { Held = true },
                cancellationToken)
            .GetAwaiter()
            .GetResult();

        if (end.Value is { } held)
        {
            return held;
        }

        cancellationToken.ThrowIfCancellationRequested();

        throw new HarnessException(
            HarnessExit.Refused,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Another {ToolPackage.Id} process has been updating '{path}' for {window.TotalSeconds:0} seconds, so nothing was changed."));
    }

    /// <summary>Lets every mutex go, the last taken first.</summary>
    public void Dispose()
    {
        if (!Released)
        {
            Released = true;
            LetGo(_holds);
        }
    }

    private static void LetGo(IReadOnlyList<MachineWideHold> holds) => EachPart.Done(holds.Reverse().Select(hold => (Action)hold.Dispose));
}
