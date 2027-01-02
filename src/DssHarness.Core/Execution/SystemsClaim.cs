using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Execution;

/// <summary>
/// The claim that keeps one change of a record every system of a machine changes - Windows and each WSL distribution of
/// it, whose named mutexes are each their own system's (<see cref="MachineWideFile"/>) - whole: a file beside the record,
/// <c>&lt;record&gt;.lock</c> as an append log's claim is named (<see cref="PhysicalAppendFile.ClaimSuffix"/>), placed as every
/// file beside a record is (<see cref="BesideRecord"/>) - the run lock's in its tree's sync pieces directory - made by one
/// create no process of any system makes beside it (<see cref="IFileSystem.CreateNew"/>), born naming its holder, and
/// removed as the change ends - on Windows by the system itself, even where its holder is killed.
/// </summary>
/// <remarks>
/// <para>
/// A claim that stands is its holder's, read from it. A holder of this system that has ended (<see cref="ProcessHolders.Stands(IProcessIdentity, IRecordedProcess)"/>,
/// the one rule every record's holder is judged by) has its claim removed and the claim made again at once, the removal
/// said once as what it is (<see cref="Removal"/>) - never as a wait, nor as another program's hold - as a mutex whose
/// holder ended holding it is taken - one whose maker was killed as it made it among them, as a claim is born
/// whole wherever the file system keeps a second name for a file or takes a rename that never replaces
/// (<see cref="IFileSystem.CreateNew"/>). So has one naming this very process (<see cref="ProcessHolders.IsThisProcess(IProcessIdentity, IRecordedProcess)"/>), said alike,
/// left at its place where its removal failed - a create's take-back, or its removal as it was let go: the record's mutex
/// is held as it is met, so no other change of this process holds it - one that did would hold that mutex, however it spelt
/// the record, and a change inside it goes on inside its hold and never asks for the claim - and waited on, it would be
/// waited on by its own maker for as long as it runs. And so has one a process of this system left there so and runs on,
/// whose hold of it has ended, which its file tells: each claim is held by its open from the moment it is made, says so in itself
/// wherever every other open of its system is told it (<see cref="ClaimHolder.Told"/>), and is let go by the system's own hand
/// as that open ends, however its removal fared. So what is left names a process that lives, holds nothing, and is removed by the
/// first of its system that meets it (<see cref="IFileSystem.RemoveUnheld"/>) - the very file found so, its own hold taken
/// first, never one put at its name since, whichever mutex another process of the system took - and nobody of this system waits
/// on a claim nobody holds: not for a process that itself waits, to give back what it took, on a record the waiter keeps.
/// </para>
/// <para>
/// Every other is waited for, as another program's hold on a file is
/// (<see cref="FileHolds.OnceFree"/>): a live holder - whose claim its open keeps every other from
/// reading on Windows, and which is read and judged elsewhere; one a live process of this system made where its file system keeps no lock,
/// tells none at the claim's place, would not take the words that say so, or refuses the asking, so that nothing says whether it holds it still; one of the other system, which this one cannot ask after; and a claim that cannot be read - made in place, where the file system takes neither, and part-made, its
/// maker live or not, or whole in a shape this build does not read, a later release's - whose holder cannot be told. A wait
/// for a live holder of this system whose open tells it, on a claim that can be read, names no way out: that holder lets the
/// claim go itself - on Windows, where its open keeps the claim from being read, its wait is among the others. Every other
/// such wait names the claim itself, removed once its holder has ended - or, of one that can be read, is known to hold nothing - and what removing it does
/// (<see cref="ProcessHolders.ElsewhereNote(IProcessIdentity, IRecordedProcess, WayOut)"/>, <see cref="BesideRecord.Removing"/>),
/// whatever the asking command: nothing takes a claim it cannot ask after, <c>--force-lock</c> none either - it takes the
/// holders in the way in the records a claim keeps whole, live or not, never the claim - for no look, however many, tells a claim whose holder
/// ended from one a live change holds. The wait is told as every wait for a held file is (<see cref="RetryWatch.Held"/>) and ended by the work's stop, never by a bound
/// of its own.
/// </para>
/// <para>
/// Taken under this system's own mutex of the record (<see cref="MachineWideFile.Update{T}(IFileSystem, string, TimeSpan, Func{Action{Action}, T}, Action{T}?, SystemsClaim?, Func{T, Exception, T}?)"/>),
/// one whatever spelling of the record's path each change is given (<see cref="RecordMutex.NamesOf"/>), which stays for
/// what the claim does not do: this system's processes and threads wait on it, and it keeps the removal of a claim that holds
/// nothing, where its file does not tell so, to one of them at a time - an unlink cannot tell that claim from one another
/// process of the same system made in its place a moment before. It is let go between two tries of a claim that is waited for
/// (<see cref="RecordMutex.LetGoMeanwhile"/>): the process that claim names may have to change the record to remove it.
/// </para>
/// </remarks>
/// <param name="fileSystem">Makes, reads and removes the claim.</param>
/// <param name="identity">This process, which a claim it takes names, and how another holder's liveness is told.</param>
public sealed class SystemsClaim(IFileSystem fileSystem, IProcessIdentity identity)
{
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly IProcessIdentity _identity = identity ?? throw new ArgumentNullException(nameof(identity));

    /// <summary>
    /// Why nothing tells whether a claim that does not say so (<see cref="ClaimHolder.Told"/>) is held, a sentence: no more than it
    /// says, for nothing in it tells which kept the words from it - a file system that keeps no lock, one that tells none at the
    /// claim's place, or a disk that would not take them.
    /// </summary>
    private const string HoldNotSaid = "It does not say that its hold can be told.";

    /// <summary>
    /// The claim of the record <paramref name="path"/>: the file beside it a change of it is made under, placed by the one
    /// owner of such files (<see cref="BesideRecord.FileOf"/>), so a release before this one never lists it in a tree.
    /// </summary>
    /// <param name="path">The record.</param>
    public static string Of(string path) => BesideRecord.FileOf(path, Kind);

    /// <summary>
    /// Why a claim does not read, a sentence. One made at its place stands there empty until its maker has written what it
    /// names, so an empty one is said as that before it is said as what a power cut left (<see cref="ZerosException"/>): its
    /// maker may live.
    /// </summary>
    private static string Unread(Exception unread)
        => unread is ZerosException { Empty: true }
            ? "It is empty: its maker has not written yet whose it is, or ended before it did."
            : ReportText.Sentence(unread.Message);

    /// <summary>What the file beside a record a claim is says it is, as its name says it (<see cref="BesideRecord.FileOf"/>): named as an append log's claim is.</summary>
    public static string Kind { get; } = PhysicalAppendFile.ClaimSuffix[1..];

    /// <summary>
    /// Takes the claim of the record <paramref name="mutex"/> holds, waiting for as long as another holds it, and holds it
    /// until the answer is disposed, which removes it. Reached only by a holder of this system's mutex of the record, which
    /// only its take gives (<see cref="RecordMutex.Take"/>) - refused here where it was let go: a temporary of this system's
    /// a killed maker left (<see cref="Made"/>) and a claim left naming this very process (<see cref="Attempt"/>) are removed
    /// here, which is safe only while no other maker of this system can be making either and no change of this process
    /// holds the claim.
    /// </summary>
    /// <param name="mutex">This system's mutex of the record, held for as long as the claim is (<see cref="MachineWideFile"/>).</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work the record is changed for: it ends a wait, raised as a stop.</param>
    /// <returns>The claim, let go and removed when disposed, which then answers another's found at its place (<see cref="Claimed.Another"/>).</returns>
    /// <exception cref="HarnessException">
    /// The claim, its directory, or a temporary a killed maker of this system left beside it, could not be made or removed for any reason
    /// but another's hold: in the code of a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), the end of
    /// every run (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), as a record every run decides by is. A claim that
    /// stands and cannot be read is never that: it is waited on, as one whose holder cannot be told. So is this system's
    /// identity unread, which the claim names (<see cref="IProcessIdentity.CurrentSystem"/>): raised in its own words.
    /// </exception>
    /// <exception cref="OperationCanceledException">The stop ended a wait for another holder; nothing was taken.</exception>
    /// <exception cref="ArgumentException"><paramref name="mutex"/> was let go already: it guards nothing.</exception>
    internal Claimed Take(RecordMutex mutex, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutex);

        var path = mutex.Path;

        if (mutex.Released)
        {
            throw new ArgumentException($"The claim of '{path}' is taken under this system's mutex of it, held, and that mutex was let go.", nameof(mutex));
        }

        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(clock);

        var claim = Of(path);

        try
        {
            return FileHolds.OnceFree($"the claim '{claim}' on '{path}' to be let go", Tried, told, clock, cancellationToken);
        }
        catch (Exception ex) when (KnownCauses.EachIs(ex, static part => KnownCauses.FileFailure(part)))
        {
            // Several raised together are taken as one is: a create whose take-back of the claim failed beside what it met.
            throw KnownCauses.InAFileEveryRunDecidesBy(
                ex,
                why => $"The claim '{claim}' that keeps each change of '{path}' whole could not be taken: {why} Until it can be, that record is not changed.");
        }

        // Each try under the mutex, and no wait between two: whoever is to let the claim go may have to change the record first.
        RetryTry<Claimed> Tried()
        {
            mutex.TakeAgain(FileHolds.StopOf(cancellationToken));

            var tried = Attempt(claim, path, told);

            if (tried is not RetryTry<Claimed>.Done)
            {
                mutex.LetGoMeanwhile();
            }

            return tried;
        }
    }

    /// <summary>
    /// A try that found the claim <paramref name="claim"/> let go as it was read: made again at once, so one another has taken since
    /// is read and waited on as its holder's - or, where its name is kept by what is no claim, after a wait as for any holder, for asked
    /// again at once it would be asked without a rest: on Windows a file being deleted keeps its name, which takes no other, until the
    /// last handle to it is closed, whoever's that is; and a link that leads to no file keeps its own until it is removed.
    /// </summary>
    private RetryTry<Claimed> LetGo(string claim)
        => FileHolds.BeingDeleted(claim) ? FileHolds.Held<Claimed>($"its claim '{claim}' is being deleted, and keeps its name until every program that has it open closes it")
            : _fileSystem.KindAtNameOrUnlooked(claim) == PathKind.Link ? FileHolds.Held<Claimed>($"a link stands at its claim '{claim}' and leads to no file")
            : FileHolds.Held<Claimed>($"its claim '{claim}' was let go as it was read", TimeSpan.Zero);

    /// <summary>
    /// One try at the claim <paramref name="claim"/> of <paramref name="path"/>: made, naming this process; or, where the one
    /// that stands holds nothing - its holder, of this system, has ended, is this very process, or holds it no longer - removed,
    /// said once to <paramref name="told"/> as a removal (<see cref="Removal"/>), and made again at once; held otherwise. The
    /// directory it is made in is made first, at each try, under the mutex (<see cref="BesideRecord.MakeDirectoryOf"/>): one no run
    /// has made yet - a user's state on a machine the tool never ran on - and one that went with its tree while another process
    /// held the record - a leg copy moved aside as it is removed, which a run sent into it then makes again - alike.
    /// </summary>
    private RetryTry<Claimed> Attempt(string claim, string path, Action<WaitTold> told)
    {
        BesideRecord.MakeDirectoryOf(_fileSystem, path);

        while (true)
        {
            try
            {
                return new RetryTry<Claimed>.Done(new Claimed(_fileSystem, _identity, Made(claim), claim, path));
            }
            catch (FileStandsException)
            {
                // Another's, or one left naming this very process: asked below.
            }

            var removing = WayOut.Removing(claim, BesideRecord.Removing(Kind));

            // A claim its holder could not remove names one that runs on and holds nothing, whose end may never come: it may be
            // waiting on a record this very waiter holds.
            var letGo = removing.When("once it has ended, or is known to hold nothing");

            if (!MachineWideFile.TryRead<ClaimHolder>(_fileSystem, claim, out var holder, out var unread))
            {
                // Never removed: part-made, its maker live or ended, or whole in a later release's shape, nothing in it tells
                // whose it is - so its holder is waited for as one this process cannot ask after.
                return FileHolds.Held<Claimed>(
                    $"its claim '{claim}' cannot be read, so whose it is cannot be told: {Unread(unread)} Nothing here can ask its holder whether it still runs; {removing.Said}");
            }

            if (holder is null)
            {
                return LetGo(claim);
            }

            var found = _identity.Find(holder);

            // One of this very system on the other side of an isolation is told by the file's own hold all the same: the kernel is one.
            var across = !found.Known && ProcessHolders.AcrossIsolation(_identity, holder.System) is not null;

            if (!found.Known && !(across && holder.Told))
            {
                // Never taken, whatever the asking command was given: a claim of the other system whose holder ended reads as one a
                // live change holds, however many looks find it, so the one way out is its removal by whoever knows that holder ended or
                // holds nothing.
                return FileHolds.Held<Claimed>($"{_identity.Name(holder)} holds its claim '{claim}'{_identity.ElsewhereNote(holder, letGo)}");
            }

            // This very process's, left at its place where its removal failed - a create's take-back, or its holder's removal as it
            // was let go: a change of this process that held it would hold the record's mutex, held here. Or a process's that
            // ended. Waited on, either would be for as long as this process runs.
            var ours = _identity.IsThisProcess(holder);
            var ended = found is { Known: true, Id: null };
            var whose = ours ? "this very process, which holds no change of it"
                : ended ? $"{_identity.Name(holder)}, which has ended"
                : $"{_identity.Name(holder)}, whose hold of it has ended";
            var untold = HoldNotSaid;

            if (holder.Told)
            {
                var asked = _fileSystem.RemoveUnheld(claim, contents => holder.Equals(In(contents)));

                switch (asked.End)
                {
                    case UnheldEnd.Removed:
                        told(Removal(claim, path, whose));
                        continue;

                    case UnheldEnd.Held:
                        // Its maker's, reached under another mutex - a way to the record this process cannot walk, another user's - or
                        // one that removes it now.
                        return FileHolds.Held<Claimed>($"{_identity.Name(holder)} holds its claim '{claim}'");

                    case UnheldEnd.NotIt:
                        return LetGo(claim);

                    default:
                        untold = asked.Why!;
                        break;
                }
            }

            if (across)
            {
                return FileHolds.Held<Claimed>($"{_identity.Name(holder)} holds its claim '{claim}', or left it there as its change ended, and which cannot be told: {untold}{_identity.ElsewhereNote(holder, letGo)}");
            }

            if (!ours && !ended)
            {
                // Never removed by what it names alone: this process's mutex of the record may not be the one its holder took.
                return FileHolds.Held<Claimed>(
                    $"{_identity.Name(holder)} holds its claim '{claim}', or left it there as its change ended, and which cannot be told: {untold} It is waited on until that process ends or removes it; "
                        + letGo.Said);
            }

            // Nothing tells its hold, so it goes by its name, under this system's mutex of the record.
            FileHolds.RemoveRecord(_fileSystem, claim);
            told(Removal(claim, path, whose));
        }
    }

    /// <summary>The holder <paramref name="contents"/> of a claim name; <see langword="null"/> where they do not read as one, part-written among them.</summary>
    private static ClaimHolder? In(byte[] contents)
    {
        try
        {
            return JsonSerializer.Deserialize<ClaimHolder>(contents, JsonStateFile.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The one telling of a claim removed as it held nothing (<see cref="WaitTold.Removed"/>), whoever left it:
    /// <paramref name="whose"/> says who did, and why it holds nothing.
    /// </summary>
    /// <param name="claim">The claim removed.</param>
    /// <param name="path">The record it is the claim of.</param>
    /// <param name="whose">Who left it, and why it holds nothing: <c>pid 300, which has ended</c>.</param>
    private static WaitTold Removal(string claim, string path, string whose) => WaitTold.Removed($"the claim '{claim}' on '{path}'", $"it was left by {whose}");

    /// <summary>
    /// The claim <paramref name="claim"/> made, born naming this process (<see cref="IFileSystem.CreateNew"/>): a claim that
    /// stands always names its maker, so one whose maker was killed is taken back as every other ended holder's, never
    /// waited for as one being written.
    /// </summary>
    /// <exception cref="FileStandsException">Another's claim stands there.</exception>
    private FileMade Made(string claim)
    {
        var holder = new ClaimHolder(_identity.CurrentMachine, _identity.CurrentId, _identity.Current, _identity.CurrentSystem);
        var untold = Encoded(holder);
        var told = Encoded(holder with { Told = true });
        var making = Temporary(claim);

        // This system's mutex of the record is held (Take is given its hold), so no other maker of this system makes this
        // temporary now, and the other system's is named apart: one standing was left by a maker of this
        // system that ended making it - off Windows, where the system does not remove it - and goes before the claim is made.
        FileHolds.RemoveRecord(_fileSystem, making);

        // One as long as the other, blanks after the shorter: the one is written over the other.
        return _fileSystem.CreateNew(claim, Filled(untold, told.Length), making, Filled(told, untold.Length));
    }

    /// <summary><paramref name="holder"/> as a claim holds it.</summary>
    private static byte[] Encoded(ClaimHolder holder)
    {
        using var encoded = new MemoryStream();

        JsonStateFile.Encode(encoded, holder);
        return encoded.ToArray();
    }

    /// <summary><paramref name="record"/> with blanks after it, which a reader of it passes over, up to <paramref name="length"/> bytes where it is shorter.</summary>
    private static byte[] Filled(byte[] record, int length) => [.. record, .. Enumerable.Repeat((byte)' ', Math.Max(0, length - record.Length))];

    /// <summary>
    /// The temporary <paramref name="claim"/> is written into first (<see cref="IFileSystem.CreateNew"/>): named by this
    /// system (<see cref="IProcessIdentity.CurrentSystem"/>), so each system has one beside a claim and never touches
    /// another's, and the same each time it is made, so one a killed maker of this system left is found by that name.
    /// </summary>
    private string Temporary(string claim) => TemporaryBeside.For(claim, Encoding.UTF8.GetBytes(_identity.CurrentSystem));

    /// <summary>
    /// A claim this process holds, let go once, as it is first disposed, which removes it: disposed again it looks at nothing,
    /// since another change of this process may hold a claim there by then. A removal that fails is raised in the code of a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), the end of every
    /// run (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), naming the claim left - which nothing holds any more, so this
    /// system's next change of the record, whichever process's, removes it. Until then those of another system of the machine,
    /// which cannot ask after it, wait on it, or until it is removed by hand; and where nothing tells its hold - it does not say
    /// that it is told, or the asking is refused - so do this system's other processes until this one ends or next changes the record. A file its file system tells as another found at its place is judged by what it
    /// names (<see cref="Judged"/>): this claim by another number is removed, and another's is left there, and answered
    /// (<see cref="Another"/>), never told here: the record's mutex is held as the claim is let go.
    /// </summary>
    /// <param name="fileSystem">Reads and removes what stands at the claim's place.</param>
    /// <param name="identity">This process, which the claim names.</param>
    /// <param name="held">The claim's file, open; this claim's alone to let go, which removes it.</param>
    /// <param name="claim">The claim's file, as the failure of its removal names it.</param>
    /// <param name="path">The record it is the claim of.</param>
    internal sealed class Claimed(IFileSystem fileSystem, IProcessIdentity identity, FileMade held, string claim, string path) : IDisposable
    {
        private int _letGo;
        private Exception? _unremoved;

        /// <summary>
        /// The one telling of another's file left at the claim's place as this was disposed (<see cref="WaitTold.Left"/>), for
        /// the change to say once it has let the record go; <see langword="null"/> where none was, and until it is disposed.
        /// </summary>
        public WaitTold? Another { get; private set; }

        /// <summary>Lets the claim go, removing it, as it is first disposed and never again.</summary>
        /// <exception cref="HarnessException">The claim could not be removed (<see cref="ClaimLeftException"/>): it is left.</exception>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _letGo, 1) != 0)
            {
                return;
            }

            try
            {
                held.Dispose();

                if (held.AnotherStands)
                {
                    Another = Judged();
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                _unremoved = ex;
                throw Unremoved(ex, AtItsPlace());
            }
        }

        /// <summary>
        /// The failure of this claim's removal, which its disposal raised, said as the claim stands now: for a change that says it
        /// only once what it took is given back, which is this process's next change of the record where it took anything there,
        /// and removed the claim - said as left then, it would send whoever reads it after a claim that is gone.
        /// </summary>
        /// <exception cref="InvalidOperationException">This claim's removal did not fail.</exception>
        public Exception AsItStands()
            => Unremoved(_unremoved ?? throw new InvalidOperationException($"The removal of the claim '{claim}' did not fail."), AtItsPlace());

        /// <summary>What is said of a claim whose removal failed and which is still at its place, and what follows from it.</summary>
        private const string StillThere =
            "It is left there with nothing holding it, and this system's next change of that record removes it. Until then, those of "
            + "another system of this machine wait on it, or until it is removed by hand.";

        /// <summary>What is said of a claim whose removal failed where nothing is at its place, or what is there can be read and names another holder.</summary>
        private const string Gone = "It is no longer there: a change of the record since removed it.";

        /// <summary>
        /// Why nothing tells whose a claim an open holds at this one's place is, a sentence: another change's, this one gone by then,
        /// or this one, left, with a process that met it asking whether it is held.
        /// </summary>
        private const string HeldThere = "An open holds it: another change's of the record, or that of a process asking whether it is held, to remove it where it is not.";

        /// <summary>
        /// What is said of this claim, whose removal failed, by what stands at its place. The look takes no mutex and waits for
        /// nothing, so a process that waits on this very claim may hold this system's mutex of the record meanwhile: what a change
        /// that stands says is looked at with nothing held (<see cref="AsItStands"/>), what its disposal says under the mutex its
        /// change still holds. Nothing there, or another holder's, and this one is gone; one naming this process that nothing holds
        /// is this claim, left. Of one that cannot be read - a live claim of Windows read from its WSL, or one part-made - of one
        /// an open holds, and of one naming this process whose hold nothing tells, whose it is cannot be told, so it is never said
        /// to be this process's, to be removed by hand, nor to be gone.
        /// </summary>
        private string AtItsPlace()
        {
            if (!MachineWideFile.TryRead<ClaimHolder>(fileSystem, claim, out var holder, out var unread))
            {
                // One an open holds refuses every other on Windows, whoever's that open is.
                return Untold(FileHolds.HeldWhy(unread) is null ? Unread(unread) : HeldThere);
            }

            if (holder is null || !identity.IsThisProcess(holder))
            {
                return Gone;
            }

            var left = false;
            var asked = holder.Told
                ? fileSystem.RemoveUnheld(
                    claim,
                    contents =>
                    {
                        // Asked only of a file nothing holds, and left as it stands: the next change of the record removes it.
                        left = holder.Equals(In(contents));
                        return false;
                    })
                : new UnheldRemoval(UnheldEnd.Untold, HoldNotSaid);

            return asked.End switch
            {
                UnheldEnd.Held => Untold(HeldThere),
                UnheldEnd.Untold => Untold($"{asked.Why} It names this process: where it is the one left, this system's other processes wait on it until this process ends or next changes the record, and those of another system of this machine until a process of this system next changes it; either, until it is removed by hand."),
                _ => left ? StillThere : Gone,
            };
        }

        /// <summary>What is said of a claim whose removal failed where what stands at its place cannot be told, and <paramref name="why"/>, a sentence.</summary>
        private static string Untold(string why) => $"Whether it still stands there, or another's claim does, cannot be told: {why}";

        /// <summary>The failure <paramref name="removal"/> of this claim's removal, said with how it <paramref name="stands"/>.</summary>
        private HarnessException Unremoved(Exception removal, string stands)
            => KnownCauses.InAFileEveryRunDecidesBy(
                new ClaimLeftException(removal),
                why => $"The claim '{claim}' that keeps each change of '{path}' whole could not be removed as the change ended: {why} {stands}");

        /// <summary>
        /// What is said of the file at the claim's place, which its file system tells as another than the one held, once what it
        /// names is read. One naming this very process is this claim: a mount that numbers files by their names - sshfs keeping
        /// hard links, CIFS without the server's numbers - gives the name it was written at and the name it stands at a number
        /// each; and no other change of this process can have made one there, the record's mutex being held. It is removed, and
        /// nothing is said. One naming anyone else, or that cannot be read, is left as it stands and said so;
        /// <see langword="null"/> where nothing is left there to say.
        /// </summary>
        /// <exception cref="IOException">The claim could not be removed.</exception>
        /// <exception cref="UnauthorizedAccessException">This process may not remove it.</exception>
        private WaitTold? Judged()
        {
            if (!MachineWideFile.TryRead<ClaimHolder>(fileSystem, claim, out var holder, out var unread))
            {
                return Left($"it is not the one this process made there, and whose it is cannot be told: {Unread(unread)}");
            }

            if (holder is null)
            {
                return null;
            }

            if (identity.IsThisProcess(holder))
            {
                FileHolds.RemoveRecord(fileSystem, claim);
                return null;
            }

            return Left($"it is not the one this process made there: it names {identity.Name(holder)}");

            WaitTold Left(string why) => WaitTold.Left($"the file at '{claim}'", why);
        }
    }
}

/// <summary>
/// The removal of a claim that failed as the change it kept whole ended (<see cref="SystemsClaim"/>): the change stands as
/// it was made, and only its claim is left at its place. The cause of the failure raised of it, made in the one place a
/// claim is let go, so whoever reads what a change raised tells a change that stands from one that could not be made.
/// </summary>
/// <param name="removal">Why the claim could not be removed.</param>
internal sealed class ClaimLeftException(Exception removal) : IOException(removal.Message, removal)
{
    /// <summary>Whether everything <paramref name="raised"/> was raised together as is a claim left by a change that stands, and nothing else.</summary>
    /// <param name="raised">What was raised.</param>
    public static bool Alone(Exception raised) => KnownCauses.EachIs(raised, one => one is HarnessException { InnerException: ClaimLeftException });
}

/// <summary>Who holds a claim (<see cref="SystemsClaim"/>): what tells whether it still stands, and names it.</summary>
/// <param name="Machine">The machine the holder runs on, by its name.</param>
/// <param name="ProcessId">The holder's process id.</param>
/// <param name="ProcessStamp">What tells that process from another that inherits its id, where its system says it.</param>
/// <param name="System">The system the holder runs on (<see cref="IProcessIdentity.CurrentSystem"/>), whose process table alone tells whether it still runs.</param>
/// <param name="Told">
/// Whether every other open of that system is told, at the claim's place, that its holder holds it, for as long as it does
/// (<see cref="IFileSystem.CreateNew"/>) - so that one nothing holds was left, though its holder runs on.
/// </param>
public sealed record ClaimHolder(string Machine, int ProcessId, string? ProcessStamp, string System, bool Told = false) : IRecordedProcess
{
    /// <summary>Whether the claim still stands (<see cref="ProcessHolders.Stands(IProcessIdentity, IRecordedProcess)"/>). A method, as the record is written as its fields alone.</summary>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    public bool Stands(IProcessIdentity identity) => identity.Stands(this);
}
