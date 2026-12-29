using System.Runtime.ExceptionServices;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// A state file holding a list of entries that every process on the machine decides by - the run lock, the heavy
/// legs admitted onto a machine and the room they claim, the set-ups its legs hold - read, decided on and written back as one step under
/// <see cref="MachineWideFile"/>.
/// </summary>
/// <remarks>
/// One implementation for every such list, so the rules that make one safe hold for all of them: two processes that
/// each read "free" would each write themselves in, so the read and the write are one step; the file is written
/// whole, through the atomic write, so no reader ever sees half of it and a crash never truncates it into a list that
/// appears to hold nothing; and a file the disk would not give ends what reads it in the code of a file failure the
/// harness met, and one that holds a shape this build does not know is refused, each naming it - never read as empty,
/// which is exactly the reading that lets two processes proceed. The work inside the
/// step is synchronous, as everything under a mutex is: a mutex is released by the thread that took it. What the work
/// has to say is said once the file is let go, never while it is held.
/// <para>
/// An entry this process gives back leaves its own reading of the list at once, whether or not the file could be
/// changed just then: every entry names the process that recorded it, and one this process gave back but could not take
/// out would otherwise stand, alive as long as this process is, in front of this process's own later entries.
/// </para>
/// </remarks>
/// <typeparam name="TEntry">One entry, as <see cref="JsonStateFile"/> writes it.</typeparam>
/// <param name="fileSystem">Reads and writes the file.</param>
/// <param name="path">The file.</param>
/// <param name="subject">What the file is, as a refusal begins: <c>The run lock</c>.</param>
/// <param name="consequence">What nothing can do until the file can be read and written, said after a refusal.</param>
/// <param name="unreadable">What to do about a file that is not this build's JSON, said after that refusal.</param>
/// <param name="claim">
/// The claim each change of the file is taken under as well, where every system of the machine changes it - Windows and its
/// WSL (<see cref="SystemsClaim"/>); <see langword="null"/> for a file of this system alone, which its mutex keeps whole.
/// </param>
/// <param name="systems">
/// How each entry names the process that recorded it, and takes the system it runs on, where the file is one a build
/// before systems were recorded reads: each such system kept beside the file (<see cref="RecordedSystems"/>), written before
/// it and told to each entry as it is read; <see langword="null"/> where no entry carries one.
/// </param>
internal sealed class MachineWideList<TEntry>(
    IFileSystem fileSystem,
    string path,
    string subject,
    string consequence,
    string unreadable,
    SystemsClaim? claim = null,
    SystemsBeside<TEntry>? systems = null)
{
    /// <summary>The claim each change is taken under as well, where every system of the machine changes the file.</summary>
    internal SystemsClaim? Claim { get; } = claim;

    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>
    /// The entries this process gave back that the file may still hold, each as it picks its entry out: left out of
    /// every list this process reads, until a change it writes has taken them out of the file too.
    /// </summary>
    private readonly List<Func<TEntry, bool>> _givenBack = [];

    /// <summary>The file, as every refusal names it.</summary>
    public string Path { get; } = System.IO.Path.GetFullPath(path);

    /// <summary>
    /// Reads the list, hands it to <paramref name="change"/> and writes back what that returns, with no other
    /// process in between. Where it returns <see langword="null"/> for the list nothing is written - not the file,
    /// nor a directory for it - so a question asked of a full disk costs no room; but for a file every system of the machine
    /// changes, whose claim is made before it is read, the directory the claim is made in.
    /// </summary>
    /// <param name="change">Decides, from the entries recorded - less those this process gave back - what to write and what to answer.</param>
    /// <exception cref="HarnessException">
    /// The file could not be read or written, a file failure the harness met; or it does not read as this build's JSON, refused
    /// - another process's update of it is waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>).
    /// Or the claim a file every system changes was changed under could not be removed as the change ended
    /// (<see cref="ClaimLeftException"/>, <see cref="HarnessExit.FileFailed"/>): the list was written.
    /// </exception>
    public T Update<T>(Func<IReadOnlyList<TEntry>, (IReadOnlyList<TEntry>? Written, T Answer)> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        return Update((entries, _) => change(entries), giveBack: null);
    }

    /// <summary>
    /// Changes the list as <see cref="Update{T}(Func{IReadOnlyList{TEntry}, ValueTuple{IReadOnlyList{TEntry}, T}})"/> does,
    /// where the change has something to say: said once the file is let go and only where the change wrote its list - a
    /// change that writes nothing, a take refused, says nothing it left. A line that
    /// cannot be said never leaves the list holding what its caller was never told it took: that is given back, and the
    /// line's failure then raised (<see cref="MachineWideFile"/>).
    /// </summary>
    /// <param name="change">
    /// Decides, from the entries recorded - less those this process gave back - what to write and what to answer, and
    /// leaves what it has to say with the action it is given.
    /// </param>
    /// <param name="giveBack">
    /// Gives back what the change took, told by its answer, where a line it left could not be said or the claim it was made
    /// under was left; <see langword="null"/> where it took nothing that its caller does not already hold.
    /// </param>
    /// <param name="beside">
    /// The answer that says both what the change came to and what was met once it stood, for a change whose answer must not be
    /// lost to it (<see cref="MachineWideFile"/>); <see langword="null"/> where what is met is raised.
    /// </param>
    /// <exception cref="HarnessException">
    /// The file could not be read or written, a file failure the harness met; or it does not read as this build's JSON, refused
    /// - another process's update of it is waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>).
    /// Or the claim a file every system changes was changed under could not be removed as the change ended
    /// (<see cref="ClaimLeftException"/>, <see cref="HarnessExit.FileFailed"/>): the list was written.
    /// </exception>
    public T Update<T>(
        Func<IReadOnlyList<TEntry>, Action<Action>, (IReadOnlyList<TEntry>? Written, T Answer)> change,
        Action<T>? giveBack,
        Func<T, Exception, T>? beside = null)
    {
        ArgumentNullException.ThrowIfNull(change);

        // The claim's directory is the claim's to make, at each try of it (SystemsClaim.Take): one made here, before the wait for
        // another process's change, may have gone with its tree by the time this one's turn comes.
        return MachineWideFile.Update(_fileSystem, Path, MachineWideFile.Window, Changed, giveBack, Claim, beside);

        T Changed(Action<Action> afterwards)
        {
            var (standing, leaving) = Standing();

            // What the change has to say is kept until its list is written: a change that writes nothing - a take refused,
            // a question - changed nothing to be said of, so what it would have said is never said.
            var lines = new List<Action>();
            var (written, answer) = change(standing, lines.Add);

            if (written is not null)
            {
                Written(() =>
                {
                    _fileSystem.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);

                    void Record() => JsonStateFile.Write(_fileSystem, Path, written, CancellationToken.None);

                    if (systems is not null)
                    {
                        RecordedSystems.Write(_fileSystem, Path, written.Select(systems.Process), Record, CancellationToken.None);
                    }
                    else
                    {
                        Record();
                    }
                });

                // Written from a list they were left out of, so the file no longer holds them either.
                lock (_givenBack)
                {
                    _givenBack.RemoveAll(leaving.Contains);
                }

                lines.ForEach(afterwards);
            }

            return answer;
        }
    }

    /// <summary>
    /// Answers <paramref name="question"/> from the entries recorded - less those this process gave back - under this system's
    /// mutex of the file alone, writing nothing: not the file, nor a directory, nor the claim a change of a file every system
    /// changes is made under, so a question asked of a full disk - who holds a build directory a removal would free -
    /// costs no room. The file is only ever written whole, so a read between another system's changes of it reads one of
    /// them whole; what the mutex keeps out while the answer is acted on (<c>whileFree</c>) is this system's change of it.
    /// </summary>
    /// <param name="question">Answers from the entries recorded.</param>
    /// <exception cref="HarnessException">
    /// The file could not be read, a file failure the harness met; or it does not read as this build's JSON, refused - another
    /// process's update of it is waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>).
    /// </exception>
    public T Ask<T>(Func<IReadOnlyList<TEntry>, T> question)
    {
        ArgumentNullException.ThrowIfNull(question);

        return MachineWideFile.Update(_fileSystem, Path, MachineWideFile.Window, _ => question(Standing().Standing), giveBack: null);
    }

    /// <summary>The entries recorded less those this process gave back, and the give-backs left out of them.</summary>
    private (IReadOnlyList<TEntry> Standing, List<Func<TEntry, bool>> Leaving) Standing()
    {
        List<Func<TEntry, bool>> leaving;

        lock (_givenBack)
        {
            leaving = [.. _givenBack];
        }

        var recorded = Read();

        return (leaving.Count == 0 ? recorded : [.. recorded.Where(entry => !leaving.Any(ours => ours(entry)))], leaving);
    }

    /// <summary>
    /// Writes back what <paramref name="change"/> makes of the list, as
    /// <see cref="Update{T}(Func{IReadOnlyList{TEntry}, ValueTuple{IReadOnlyList{TEntry}, T}})"/> does, where nothing is
    /// answered but the change itself.
    /// </summary>
    /// <param name="change">Makes, from the entries recorded - less those this process gave back - the list to write.</param>
    /// <exception cref="HarnessException">
    /// The file could not be read or written, a file failure the harness met; or it does not read as this build's JSON, refused
    /// - another process's update of it is waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>).
    /// Or the claim a file every system changes was changed under could not be removed as the change ended
    /// (<see cref="ClaimLeftException"/>, <see cref="HarnessExit.FileFailed"/>): the list was written.
    /// </exception>
    public void Change(Func<IReadOnlyList<TEntry>, IReadOnlyList<TEntry>> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        Update(entries => ((IReadOnlyList<TEntry>?)change(entries), 0));
    }

    /// <summary>
    /// Takes the entries <paramref name="ours"/> picks out of the list: this process's own, which it has done with. They
    /// leave this process's reading of the list at once; where the file cannot be changed just then,
    /// <paramref name="couldNot"/> is told why, and they leave the file with the next change this process makes to it, or
    /// are reclaimed as a dead holder's are once it has ended. Where they left the file and only the claim the change was
    /// made under could not be removed, they are given back, and the claim left is raised as that, never told as a change
    /// that could not be made.
    /// </summary>
    /// <param name="ours">Picks out the entries given back.</param>
    /// <param name="couldNot">
    /// Told why the file could not be changed, where it could not - the work's stop met as the change waited for the claim
    /// another holds among the reasons, said as one, and not thrown.
    /// </param>
    /// <exception cref="HarnessException">
    /// The entries left the file, and the claim it was changed under could not be removed (<see cref="ClaimLeftException"/>,
    /// <see cref="HarnessExit.FileFailed"/>): a caller giving back several files gives back each before it goes on up.
    /// </exception>
    public void GiveBack(Func<TEntry, bool> ours, Action<HarnessException> couldNot)
    {
        ArgumentNullException.ThrowIfNull(ours);
        ArgumentNullException.ThrowIfNull(couldNot);

        lock (_givenBack)
        {
            _givenBack.Add(ours);
        }

        // What was met once the change stood - the claim it was made under left - is the change's answer, told by the one that
        // knows it stood (MachineWideFile.Update): whatever is raised is a change that was not made.
        Exception? left = null;

        try
        {
            left = Update<Exception?>((standing, _) => (standing, null), giveBack: null, beside: (_, met) => met);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            couldNot(ex);
        }
        catch (OperationCanceledException ex) when (KnownCauses.Stop(ex))
        {
            // The work's stop, met as the change waited for the claim another holds: the file could not be changed just
            // then, as any other failure of it, so what gives back each other file goes on and this one is said, never left.
            couldNot(new HarnessException(
                HarnessExit.Cancelled,
                ex is StoppedLeavingException ? ex.Message : "The run was stopped as its change waited for the claim another process holds on the file.",
                ex));
        }

        if (left is not null)
        {
            ExceptionDispatchInfo.Throw(left);
        }
    }

    /// <summary>
    /// Every entry recorded, read as the file stands, each told the system of the process it names where the file beside it
    /// tells one (<see cref="RecordedSystems"/>).
    /// </summary>
    /// <exception cref="HarnessException">The file or the one beside it could not be read, or is not this build's JSON.</exception>
    public IReadOnlyList<TEntry> Read()
    {
        var entries = MachineWideFile.ReadHolds<List<TEntry>>(_fileSystem, Path, Refusal(subject, Path), unreadable) ?? [];

        if (systems is null || entries.Count == 0)
        {
            return entries;
        }

        var told = RecordedSystems.Read(_fileSystem, Path, Refusal($"The file beside {char.ToLowerInvariant(subject[0])}{subject[1..]} '{Path}' that tells the systems of the processes it names,", RecordedSystems.FileOf(Path)));

        return [.. entries.Select(entry => told.Of(systems.Process(entry)) is { } system ? systems.Told(entry, system) : entry)];
    }

    /// <summary>The refusal of <paramref name="file"/>, named as <paramref name="named"/> - this list, or the file beside it - where it cannot be read.</summary>
    private Func<Exception, string> Refusal(string named, string file)
        => ex => ex is JsonException
            ? $"{named} '{file}' is not readable as JSON: {ReportText.Sentence(ex.Message)}"
            : $"{named} '{file}' could not be read: {ReportText.Sentence(ex.Message)} {consequence}";

    /// <summary>
    /// Does <paramref name="write"/>, and ends in the code of a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>), naming the file, when it could not be done.
    /// </summary>
    private void Written(Action write) => MachineWideFile.Written($"{subject} '{Path}'", consequence, write);
}

/// <summary>
/// How an entry of a machine-wide list names the process that recorded it and takes the system that process runs on, kept
/// beside the list (<see cref="RecordedSystems"/>).
/// </summary>
/// <typeparam name="TEntry">One entry.</typeparam>
/// <param name="Process">The process an entry names.</param>
/// <param name="Told">The entry, its process told to run on the system given.</param>
internal sealed record SystemsBeside<TEntry>(Func<TEntry, IRecordedProcess> Process, Func<TEntry, string, TEntry> Told);
