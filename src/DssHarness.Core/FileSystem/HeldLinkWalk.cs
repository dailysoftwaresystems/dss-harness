using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The walk of the links along a path a name at a time, by handles (<see cref="HeldDirectory"/>): each directory on the way
/// held, each name opened in the one before it as itself, each link read as itself and followed as the system follows it,
/// and each step asked whether it is hidden - by its name before anything is opened, and by the name the system keeps for
/// what was opened. Where the walk ends, what it holds answers what is asked (<see cref="HeldReach"/>): so what a path is judged
/// to lead to is what is then asked of, by the very handle that was judged, and nothing put on the way since reaches
/// anything - a link to another machine among it, which is never followed to tell what it is.
/// </summary>
/// <remarks>
/// <para>
/// The one walk of links: whoever asks where a path leads walks it so with nothing hidden (<see cref="LinkPaths"/>), and
/// what hides places walks it judging each step (<see cref="DssHarness.Core.Agents.Isolation.HiddenPlaces"/>). A link is followed as the
/// system follows one, taking what a path and a link say as <see cref="Walking.Put(string, bool)"/> takes them: on Linux and macOS a name at a
/// time from the directory the link is in, a <c>..</c> the directory the one held stands in now - the directory above
/// where the names before it led, through every link among them, and not the name before it taken off; from what is no
/// directory they reach nothing, and so does the walk, whatever follows - on Windows a whole one from its root, made
/// whole by what it says alone, and one from where it is from the directory the link is in, as Windows reads the link: a
/// <c>..</c> taken off with the name before it, those past its own names off the link's directory as the walk reached it,
/// back to the very place the walk stood at there (<see cref="Walking.Climb"/>). On Windows a name a path or a link
/// spells that Windows may take as a short one is walked, where the walk names no place, as the name the directory it
/// is in keeps for what is there - asked of that entry once it is found - so where a path leads is never answered by a
/// short name a comparison by one spelling would read as another place; one whose long name cannot be asked is untold.
/// The path asked about is made whole
/// first, its own <c>..</c> taken off with the name before it: whoever asks where it leads asks the system of it made
/// whole too; a path handed the system as it stands, by a program that opens it - git opening a repository it is given -
/// is walked as the system takes it (<see cref="Opening"/>). One it cannot follow is neither a hidden place nor one that is
/// not, as the system may still follow it: it is untold, raised naming the link (<see cref="UntoldPathException"/>) - one
/// that says what is no path here (<see cref="Nowhere"/>, the one owner), as one whose bytes are no UTF-8, one gone or no
/// longer a link since it was opened, and one whose target this process may not read, or that could not be read for any
/// other fault. Two ends alone lead nowhere (<see cref="KnownCauses.LeadsNowhere"/>): links that lead round to one still
/// being followed (<see cref="LinkCycleException"/>), the system meeting the same cycle and opening nothing there either,
/// and a text that is no path the system takes, or holds a name no entry can have (<see cref="NoPathException"/>), by which
/// it opens nothing. Each end the walk meets is raised only once the pass that checks what it took holds, as an answer is
/// (<see cref="Walking.Run"/>).
/// </para>
/// <para>
/// Each directory on the way - on Windows the root the walk begins at too, which can be a share's - is held to be listed
/// where this process may, else by the weakest open the system offers that still holds it as itself, on Linux by that
/// open every time (<see cref="HeldDirectory.Pass(string)"/>, <see cref="IHeldNative.OpenAnchor"/>): one this process
/// may search and not list - which the system passes all the same - is held to look names up in, as the system looks
/// them up, and a link in it read and followed. Where none
/// holds it, nothing past it is let through as it is spelt: where the path leads is untold, raised naming the place the
/// walk could not see past (<see cref="UntoldPathException"/>) - a directory not held with names still to walk below it,
/// an entry whose standing this process may not look up, a <c>..</c> out of a directory it may not pass, a root it may
/// not hold or cannot hold otherwise, the directory a <c>..</c> leads to where no open holds one, a place an open fails at
/// for a fault of the system's own - a device that does not answer, too many files open - and a link whose target
/// it may not read - as whether a link lies past it, which the system may still follow, cannot be told; and so is a root
/// whose name the system gives cannot be taken where the walk names each place, and such a volume where the walk hides
/// nothing (<see cref="HeldDirectory.Named"/>) - a name that leads elsewhere, that cannot be walked, or whose place cannot
/// be told from every other, as on a volume that keeps no file's number - and, where the walk hides nothing, a volume a
/// link mounts that cannot be held, and a path from a root its text cannot place, which has no root to hold
/// (<see cref="HidesWhatItCannotWalk"/>). A caller never takes one for anything else - a place as spelt, no link, a
/// failure to read: whoever asks where the path leads to tell whether it is let through refuses it, naming the place.
/// Where nothing is there, nothing is past it to follow: the rest is as it is spelt, as the system finds nothing either.
/// </para>
/// <para>
/// One walk of a path for each question, each name it is handed opened once - and each the walk took once more, by the
/// pass that checks them (<see cref="Walking.Check"/>): what was asked before stands for nothing now. A link met
/// again on the way, through another that leads through it, is followed once - what it led to kept, held, until the walk's
/// handles are let go - so links that lead through each other however many times are followed as many times as there are
/// links. What is still to be walked is on a stack of its own.
/// </para>
/// <para>
/// Each place the walk reaches is a path it makes a name at a time (<see cref="WalkedPath"/>): the place above and one
/// name, each made once in a walk - a root by its text, a name below a place by that place and the name - so a place met
/// again, through a link or a <c>..</c>, is the very one met before, and what is known of it is found by it, never by
/// its text. Its text is made where something is said of it alone: what the walk ends at, a link it tells, a fault.
/// Every text the walk makes - a place's, a path made whole (<see cref="Whole"/>), the names it splits a path or a link
/// into (<see cref="Walking.Put(string, bool)"/>) - is a step for each of its characters (<see cref="Work.Text"/>), so its work is pinned
/// linear by its steps, a text made again where it is made once among them.
/// Each step is judged by its name and where the place above stands (<see cref="Hides"/>), never by the path again.
/// </para>
/// <para>
/// So is each place told as the system names it, where the walk asks that (<see cref="NamesEachPlace"/>): a root by the
/// name the system gives it, once, taken only once that name, walked back by name as the system follows it - a folder a
/// volume is mounted in followed into that volume - leads to the very root held (<see cref="HeldDirectory.Named"/>); each
/// directory entered, and a file beside a hidden one, by the place above as it was
/// told and the name the directory it is in keeps for it (<see cref="HeldDirectory.KeptNameOf"/>), asked of that entry
/// alone; a <c>..</c> as the directory the walk took at the place above the one it stands at, by the name it was told
/// there - what the <c>..</c> opens held to be that one as it is opened, and checked with every place taken before the walk
/// answers - and never by the system's name for what it opens; above a borrowed start, where the walk took nothing, by the
/// start's own path walked from its root as any path is (<see cref="Walking.Climb"/>), the start itself checked to stand at
/// that path in every walk, whether it went above it or not (<see cref="Walking.Borrowed"/>). The system is asked one
/// name a step - on Windows the whole
/// path it names the entry by only where this process may not list the directory the entry is in, the one step that costs
/// the path's length rather than the name's - and a name it keeps is judged as any step is: one it takes for another where
/// a path is asked for is hidden, as the whole path told would be asked of by another name. A kept name that cannot be
/// asked is raised, never taken for the one asked.
/// </para>
/// <para>
/// Where the walk names each place, each it takes - a root, a volume, each directory entered and not hidden, a borrowed
/// start, and a file it opens to read (<see cref="Read"/>) - is recorded once, by the path the walk judged it at, with
/// what tells it from every other (<see cref="HeldDirectory.Identity"/>); one that cannot be told so is raised, never
/// judged. One taken again at a path recorded - a name stepped down to again, a <c>..</c> back to the directory taken above,
/// a file opened where a directory was taken - is held to the one recorded there as it is taken, and another raised as moved
/// while it was judged (<see cref="Walking.Retaken"/>): one read a take. Those paths form a tree. Before the walk answers
/// anything, hidden or not, and before any end it met leaves it - a cycle, a link it cannot follow, a step it may not
/// pass - one pass opens every name recorded
/// again from the directory its path is in, as itself - the borrowed start's own path walked from its root - and tells
/// what is there as the one taken was (<see cref="Walking.Check"/>): each opened once, so the pass is linear in what was
/// recorded and the start's depth, and a name at a time, so
/// no path is too deep for it. One that leads elsewhere, to nothing, or through what is no directory is raised as moved
/// while it was judged, and one that cannot be told so as that: the walk judges a place only where it still stands when
/// the walk answers, and answers by the very handle its name led to as it was taken. A place moved and moved back again
/// between its take and the pass is judged where the pass finds it, as
/// the system's own open would find it then: the race any look before an open runs.
/// </para>
/// </remarks>
internal abstract class HeldLinkWalk
{
    /// <summary>The name of the directory above.</summary>
    private const string Above = "..";

    /// <summary>The name of the directory it is in.</summary>
    private const string Here = ".";

    /// <summary>Holds <paramref name="root"/>, the root of a path or of what a link says: the one place opened as it is.</summary>
    /// <param name="root">A root, whole.</param>
    /// <exception cref="IOException">It could not be held.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not hold it.</exception>
    protected abstract HeldDirectory HoldRoot(string root);

    /// <summary>
    /// Whether <paramref name="spelt"/> says a place that nothing is asked of, not even to make it whole, as another machine
    /// is: it is hidden, as it is spelt.
    /// </summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    protected abstract bool IsElsewhere(string spelt);

    /// <summary><paramref name="spelt"/> made whole by what it says alone: what the walk counts as it asks it (<see cref="Whole"/>).</summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole; null for the one this process is in.</param>
    protected abstract string MadeWhole(string spelt, string? directory);

    /// <summary>
    /// Whether a step is hidden, told by its name alone, before anything is asked of it: each is judged once the place above
    /// it was, so it may be judged by its last name and where the place above stands.
    /// </summary>
    /// <param name="step">The step, with no link on the way to it, as the walk made it.</param>
    /// <param name="named">The step, in the directory above it as the system names that.</param>
    protected abstract bool Hides(WalkedPath step, WalkedPath named);

    /// <summary>Whether what the system names <paramref name="named"/> is hidden.</summary>
    /// <param name="named">A whole path, as the system names it.</param>
    protected abstract bool Holds(WalkedPath named);

    /// <summary>Whether a file in the directory the system names <paramref name="directory"/> is told by the name the system gives it, as one beside a hidden file is.</summary>
    /// <param name="directory">A directory, as the system names it.</param>
    protected abstract bool NamedBeside(WalkedPath directory);

    /// <summary>
    /// Whether each place the walk reaches is told as the system names it - a root by the name the system gives it, each
    /// directory entered by the name the one it is in keeps for it, asked of that entry alone, and the directory a
    /// <c>..</c> leads to by the name it was told at where the walk took it - as a walk that judges what is hidden by those
    /// names needs, each place it takes recorded and checked before it answers (<see cref="Walking.Check"/>); else by the
    /// names the walk reached it by, nothing recorded. A volume mounted by its number is told by the system's name for it
    /// either way, as its number says nothing of where it is - checked as a root's is (<see cref="HeldDirectory.Named"/>).
    /// </summary>
    protected virtual bool NamesEachPlace => true;

    /// <summary>
    /// Whether a place this walk cannot go on from - a path, or what a link says, from a root its text cannot place, and a
    /// volume a link mounts by its number that cannot be held or named - is hidden, as a walk that hides places hides what
    /// it cannot judge; else, where nothing is hidden, it is raised, so nothing on it or past it is taken as it is spelt,
    /// which the system may still follow.
    /// </summary>
    protected virtual bool HidesWhatItCannotWalk => true;

    /// <summary>
    /// Told each of the two directories above where a walk ended, once the pass has checked that every place it took stands: a walk can keep it, to begin a later look there (<see cref="OnFrom"/>).
    /// </summary>
    /// <param name="place">The directory, with no link on the way to it.</param>
    /// <param name="named">Where it is, as the system names it.</param>
    /// <param name="identity">What tells it from every other.</param>
    protected virtual void Judged(WalkedPath place, WalkedPath named, byte[] identity)
    {
    }

    /// <summary>
    /// Where <paramref name="path"/> leads, held: from a hidden place on, as it is spelt, which is what is said of a path
    /// where nothing is, so nobody learns from it whether something is.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <param name="telling">
    /// Told each link the walk follows: once, as it ends following it, by where the link is and where it leads; none where
    /// nobody asks.
    /// </param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way with names still below it that no open holds, an
    /// entry whose standing this process may not look up, a <c>..</c> out of a directory it may not pass, a root it may not
    /// hold or cannot hold otherwise, the directory a <c>..</c> leads to where no open holds one, a place that could not be
    /// opened for a fault of the system's, a link whose target could not be read or that leads to no place that can be
    /// followed (<see cref="Nowhere"/>); the name the system gives a root, where the walk names each place, or a volume, where it hides
    /// nothing, that could not be taken (<see cref="HeldDirectory.Named"/>); and, where the walk hides nothing, a volume a
    /// link mounts that cannot be held, a path or what a link says from a root its text cannot place, and, on Windows, a
    /// name that may be a short one whose long name could not be asked.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other (<see cref="LinkCycleException"/>); a text on the way is no path the
    /// system takes (<see cref="NoPathException"/>); where the walk names each place, a place it took moved while it was
    /// judged, or whether it did cannot be told (<see cref="Walking.Check"/>); or the name a directory keeps for an entry on the way could not be asked.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask the name a directory keeps for an entry on the way.</exception>
    public HeldReach To(string path, bool itself, Action<string, string>? telling = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Walked(path, () =>
        {
            var walk = new Walking(this, path, itself, borrowed: null, telling);

            return walk.Run(walk.Begin(IsElsewhere(path) ? path : Whole(path, null)));
        });
    }

    /// <summary>
    /// Where the system opens <paramref name="spelt"/>, handed it as it stands, read from <paramref name="from"/> where it is
    /// not whole, held: its names taken as the system takes them (<see cref="Opening"/>) - from a hidden place on,
    /// as it is spelt; but where a <c>..</c> is still to be taken past one, which only what lies in it could place, no place
    /// is said. A <c>..</c> of its own after what is no directory, by which Linux and macOS reach nothing, leads back to the
    /// directory that is in, as its text says (<see cref="Walking.Over"/>): where it leads once the names before it are
    /// made, as a line that makes them first then finds it, the rest as spelt as below what is no directory.
    /// </summary>
    /// <param name="spelt">The path, as it is handed the system.</param>
    /// <param name="from">The directory a path that is not whole is read from, whole.</param>
    /// <param name="lookingIn">
    /// Told each directory the walk looks a name up in, as the walk made it (<see cref="OpenedPath.LookedIn"/>); none where
    /// nobody asks.
    /// </param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way with names still below it that no open holds, an
    /// entry whose standing this process may not look up, a <c>..</c> out of a directory it may not pass, a root it may not
    /// hold or cannot hold otherwise, the directory a <c>..</c> leads to where no open holds one, a place that could not be
    /// opened for a fault of the system's, a link whose target could not be read or that leads to no place that can be
    /// followed (<see cref="Nowhere"/>); the name the system gives a root, where the walk names each place, or a volume, where it hides
    /// nothing, that could not be taken (<see cref="HeldDirectory.Named"/>); and, where the walk hides nothing, a volume a
    /// link mounts that cannot be held, a path or what a link says from a root its text cannot place, and, on Windows, a
    /// name that may be a short one whose long name could not be asked.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other (<see cref="LinkCycleException"/>); a text on the way is no path the
    /// system takes (<see cref="NoPathException"/>); where the walk names each place, a place it took moved while it was
    /// judged, or whether it did cannot be told (<see cref="Walking.Check"/>); or the name a directory keeps for an entry on the way could not be asked. Or a <c>..</c> is still to be taken past a hidden place.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask the name a directory keeps for an entry on the way.</exception>
    public HeldReach Opened(string spelt, string from, Action<WalkedPath>? lookingIn = null)
    {
        ArgumentNullException.ThrowIfNull(spelt);
        ArgumentNullException.ThrowIfNull(from);

        return Walked(spelt, () =>
        {
            var walk = new Walking(this, spelt, itself: false, borrowed: null, lookingIn: lookingIn, opening: true);
            var (begun, after) = Opening(spelt, from);

            // Counted as every walk counts what it puts: nothing of it is asked about itself, and a directory no open holds
            // with names still below it is raised where met (Step), never walked past as it is spelt. The path's own names -
            // all of a whole one - each '..' among them taken back over what is no directory (Up).
            walk.Put(after, own: true);

            return walk.Run(walk.Begin(begun, own: Path.IsPathRooted(spelt)));
        });
    }

    /// <summary>
    /// Where the entry <paramref name="name"/> of <paramref name="directory"/> leads, its links followed: the walk begun at a
    /// directory already held and judged, which this borrows and never lets go.
    /// </summary>
    /// <param name="directory">The directory, held.</param>
    /// <param name="path">Its path, as the walk reached it.</param>
    /// <param name="named">Its path, as the system names it.</param>
    /// <param name="name">One name in it.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named: a directory on the way with names still below it that no open holds, an
    /// entry whose standing this process may not look up, a <c>..</c> out of a directory it may not pass, a root it may not
    /// hold or cannot hold otherwise, the directory a <c>..</c> leads to where no open holds one, a place that could not be
    /// opened for a fault of the system's, a link whose target could not be read or that leads to no place that can be
    /// followed (<see cref="Nowhere"/>); the name the system gives a root, where the walk names each place, or a volume, where it hides
    /// nothing, that could not be taken (<see cref="HeldDirectory.Named"/>); and, where the walk hides nothing, a volume a
    /// link mounts that cannot be held, a path or what a link says from a root its text cannot place, and, on Windows, a
    /// name that may be a short one whose long name could not be asked.
    /// </exception>
    /// <exception cref="IOException">
    /// The links on the way lead round to each other (<see cref="LinkCycleException"/>); a text on the way is no path the
    /// system takes (<see cref="NoPathException"/>); where the walk names each place, a place it took moved while it was
    /// judged, or whether it did cannot be told (<see cref="Walking.Check"/>); or the name a directory keeps for an entry on the way could not be asked.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask the name a directory keeps for an entry on the way.</exception>
    public HeldReach From(HeldDirectory directory, string path, string named, string name)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(named);

        var entry = Work.Text(Path.Join(path, name));

        return Walked(entry, () =>
        {
            var walk = new Walking(this, entry, itself: false, borrowed: directory);

            walk.Put(name);

            return walk.Run(walk.Borrowing(path, named));
        });
    }

    /// <summary>
    /// Where <paramref name="path"/> leads, as <see cref="To"/> walks it, and the file there opened to read, by the directory
    /// the walk holds it in, as itself (<see cref="HeldDirectory.OpenRead"/>): opened before the walk answers, held as it is
    /// opened to what the walk took at its path before, where it took something - a directory there raises it as moved
    /// (<see cref="Walking.Retaken"/>) - so the pass that checks each place the walk took checks the file opened too
    /// (<see cref="Walking.Check"/>), and what is read is what stood where the walk judged it when the walk answered. Nothing
    /// is opened where the path is hidden, or leads to what is no file.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <exception cref="IOException">
    /// As <see cref="To"/> raises, or the file could not be opened, or is no regular file, or what tells it from every other
    /// cannot be read.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">As <see cref="To"/> raises, or this process may not read the file.</exception>
    public HeldReach Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Walked(path, () =>
        {
            var walk = new Walking(this, path, itself: false, borrowed: null, reading: true);

            return walk.Run(walk.Begin(IsElsewhere(path) ? path : Whole(path, null)));
        });
    }

    /// <summary>
    /// Where <paramref name="names"/> below <paramref name="judged"/> lead, as a walk of the whole path from its root tells it, of a directory such a walk judged before (<see cref="Judged"/>):
    /// <paramref name="path"/>, with no link on it, named so by the system, and not hidden. The walk begins there as at a root, and it is held again by that path in the pass, as a root is
    /// (<see cref="HoldRoot"/>), so one that stands elsewhere by then, or another there, is raised as moved. The directory is the walk's from here on.
    /// </summary>
    /// <param name="judged">The directory, held now, told to be the one judged.</param>
    /// <param name="path">Its whole path.</param>
    /// <param name="names">The names below it, parted as this system parts them.</param>
    /// <param name="itself">Whether a link at the last is asked about itself.</param>
    /// <param name="reading">Whether a file there is opened to be read.</param>
    protected HeldReach OnFrom(HeldDirectory judged, string path, string names, bool itself, bool reading)
    {
        ArgumentNullException.ThrowIfNull(judged);

        var entry = Work.Text(Path.Join(path, names));

        return Walked(entry, () =>
        {
            var walk = new Walking(this, entry, itself, borrowed: null, reading: reading);

            walk.Put(names);

            return walk.Run(walk.BeginningAt(judged, path));
        });
    }

    /// <summary>
    /// What <paramref name="walking"/> answers of <paramref name="path"/>: where the walk refuses a text on the way as no path
    /// - one the system takes as none, or a name no entry can have - raised as what it is (<see cref="NoPathException"/>),
    /// as the system's own refusal of such a name is, naming the path and why. So a caller that asks whether the path leads nowhere
    /// (<see cref="DssHarness.Core.Results.KnownCauses.LeadsNowhere"/>) lets it through as one that does, every other takes it
    /// as it takes any undecided answer, as hidden or refused, naming it - the watch of a phase's inputs leaves its span
    /// unanswered for - and none lets it out as a fault of its own arguments, on a thread where nothing is there to take it.
    /// So is a path made whole with no walk (<see cref="LinkPaths.Whole(string)"/>).
    /// </summary>
    internal static T Walked<T>(string path, Func<T> walking)
    {
        try
        {
            return walking();
        }
        catch (ArgumentException ex) when (ex is not ArgumentNullException)
        {
            throw new NoPathException($"Where '{path}' leads cannot be told: its text is no path the system takes ({ex.Message}).", ex);
        }
    }

    /// <summary>
    /// Where a walk of <paramref name="spelt"/>, handed the system as it stands and read from <paramref name="from"/> where
    /// it is not whole, begins: the path its names are walked from first (<see cref="Whole"/> makes it so where it is made
    /// whole), and the names walked after them. Linux and macOS take each name in turn, as <c>open</c> and <c>chdir</c>
    /// do, a <c>..</c> among them the directory above where the names before it led, through every link among them, as a
    /// <c>..</c> a link says is taken: so one that is not whole is walked after <paramref name="from"/>, and a whole one
    /// from its root, its <c>..</c> kept. Windows makes the whole of it whole first, each <c>..</c> taken off with the name
    /// before it, as Win32 makes a path whole before it opens one. Where it begins is judged as a path asked about is, a
    /// place said by its spelling alone to be elsewhere among it.
    /// </summary>
    /// <param name="spelt">The path, as it is handed the system.</param>
    /// <param name="from">The directory a path that is not whole is read from, whole.</param>
    private (string Begun, string After) Opening(string spelt, string from)
    {
        if (OperatingSystem.IsWindows())
        {
            return (Whole(spelt, from), string.Empty);
        }

        return Path.IsPathRooted(spelt) ? (spelt, string.Empty) : (Whole(from, null), spelt);
    }

    /// <summary>
    /// <paramref name="spelt"/> made whole (<see cref="MadeWhole"/>), a step for each character of it (<see cref="Work.Text"/>),
    /// as every text the walk makes is counted - the names it splits a path or a link into (<see cref="Walking.Put(string, bool)"/>), a
    /// place's text (<see cref="WalkedPath.Text"/>) - so its work is pinned linear by its steps, the texts it makes among them.
    /// </summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole; null for the one this process is in.</param>
    private string Whole(string spelt, string? directory) => Work.Text(MadeWhole(spelt, directory));

    /// <summary>
    /// What the walk of <paramref name="path"/> raises where the link at <paramref name="step"/> leads to no place it can
    /// follow (<see cref="LinkTargetKind.NoPlace"/>): untold, by the link's own path alone, nothing past it read - never
    /// taken for a place that is not there, nor for one that is or is not hidden, as the system may still follow it: Linux
    /// follows the bytes of one that are no UTF-8, which no text here spells. The walk raises it too where a link it opened
    /// is gone or no longer a link since.
    /// </summary>
    /// <param name="path">The path walked.</param>
    /// <param name="step">The link, with no link on the way to it.</param>
    internal static UntoldPathException Nowhere(string path, string step)
        => new(path, step, "is a link that leads to no place that can be followed");

    /// <summary>Where the names so far led.</summary>
    /// <param name="Path">Where, with no link on the way, as the walk made it.</param>
    /// <param name="Named">The same as the system names it, where the walk asked that.</param>
    /// <param name="Hidden">Whether that is in a hidden place, or beyond one.</param>
    /// <param name="Kind">What is there: nothing, a file, a directory, or a link asked about itself.</param>
    /// <param name="Directory">The directory there, held; null where none is, or it could not be held.</param>
    /// <param name="Parent">The directory the entry there is in, held; null at a root, or where it was not reached as an entry.</param>
    /// <param name="Name">The entry's name there.</param>
    /// <param name="Over">
    /// Where the walk stood before, where it reached this below what is no directory: where a <c>..</c> of a path's own,
    /// opened as it stands, takes it back (<see cref="Walking.Over"/>).
    /// </param>
    /// <param name="Anchor">The directory held that this stands below, where it was reached so: held for as long as the walk is below it.</param>
    private sealed record Place(WalkedPath Path, WalkedPath Named, bool Hidden, PathKind Kind, HeldDirectory? Directory = null, HeldDirectory? Parent = null, string? Name = null, Place? Over = null, HeldDirectory? Anchor = null);

    /// <summary>
    /// A place a walk took where it names each place (<see cref="Walking"/>): what tells it from every other, read as it was
    /// taken; the name the system gives it, as the walk told it; and, for one held again by no name in another the walk
    /// took, how it is - a root or a volume by the text it was held by, the borrowed start by its handle.
    /// </summary>
    /// <param name="Identity">What tells it from every other (<see cref="HeldDirectory.Identity"/>).</param>
    /// <param name="Named">Where it is, as the system names it, as the walk told it.</param>
    /// <param name="Root">The text a root or a volume was held by; null for any other.</param>
    /// <param name="Borrowed">The borrowed start's handle, where it is that; null for any other.</param>
    private sealed record Taken(byte[] Identity, WalkedPath Named, string? Root, HeldDirectory? Borrowed);

    /// <summary>
    /// A directory the checking pass holds (<see cref="Walking.Check"/>): whether it is the pass's own to let go, the names
    /// taken in it, and how many of them it has checked.
    /// </summary>
    private sealed class Frame(HeldDirectory held, bool owned, List<WalkedPath>? below) : IDisposable
    {
        /// <summary>The directory, held.</summary>
        public HeldDirectory Held => held;

        /// <summary>The names taken in it, the one with the most taken below it last; null where none is.</summary>
        public List<WalkedPath>? Below => below;

        /// <summary>How many of <see cref="Below"/> are checked.</summary>
        public int Next { get; set; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (owned)
            {
                held.Dispose();
            }
        }
    }

    /// <summary>
    /// One walk: what is still to be walked, the links being followed, and what each link followed led to, held; each link
    /// followed told to <paramref name="telling"/>, and each directory a name is looked up in to <paramref name="lookingIn"/>,
    /// where something asks; and, for a path opened as it stands (<paramref name="opening"/>), no place said past a hidden
    /// one where a <c>..</c> is still to be taken; and, for a path read (<paramref name="reading"/>), the file it leads to
    /// opened before the walk answers. Each place it reaches made once (<see cref="Placed"/>): a root by its text, a name
    /// below a place by that place and the name.
    /// </summary>
    private sealed class Walking(
        HeldLinkWalk walk,
        string path,
        bool itself,
        HeldDirectory? borrowed,
        Action<string, string>? telling = null,
        Action<WalkedPath>? lookingIn = null,
        bool opening = false,
        bool reading = false)
    {
        private readonly HashSet<WalkedPath> _following = [];
        private readonly Dictionary<WalkedPath, Place> _known = [];
        private readonly HashSet<HeldDirectory> _kept = [];
        private readonly Dictionary<string, WalkedPath> _roots = new(StringComparer.Ordinal);
        private readonly Dictionary<(WalkedPath Above, string Name), WalkedPath> _names = [];

        /// <summary>
        /// On Windows, each directory the walk stood at and held, by the path it reached it at, its handles kept until the
        /// walk's are let go (<see cref="Stood"/>): where a link that says a <c>..</c> from where it is leads back to, as
        /// Windows takes one off the link's directory by its names (<see cref="Said"/>) - the very place reached there, never
        /// walked to from the root again, and never by what a <c>..</c> opens, which on Windows is no name and out of a
        /// volume's root mounted on a folder is not the folder's directory.
        /// </summary>
        private readonly Dictionary<WalkedPath, Place> _places = [];

        /// <summary>
        /// Each place the walk took where it names each place (<see cref="NamesEachPlace"/>), by the path it judged it at -
        /// a root, a volume, each directory entered and not hidden, a borrowed start, a file opened to read - with what tells
        /// it from every other, read as it was first taken (<see cref="Take"/>), to which each later take at its path is held
        /// (<see cref="Retaken"/>). Their paths form a tree, each below the one its
        /// path is in, which the pass checks before the walk answers (<see cref="Check"/>), and by which a <c>..</c> goes back
        /// to the directory the walk took there (<see cref="Up"/>).
        /// </summary>
        private readonly Dictionary<WalkedPath, Taken> _taken = [];

        /// <summary>
        /// What is still to be walked, the first on top: each name, and the mark of each link being followed, by its path as
        /// the walk made it - put by <see cref="Put(string, bool)"/> and <see cref="Mark"/> alone, so every name on it is counted
        /// (<see cref="Names"/>) - and whether a name is the path's own, opened as it stands (<see cref="Up"/>).
        /// </summary>
        private readonly Stack<(string Name, WalkedPath? Followed, bool Own)> _rest = new();

        /// <summary>How many names are still to be walked, the marks of links being followed not among them.</summary>
        public int Names { get; private set; }

        /// <summary>
        /// Puts the names of <paramref name="names"/> before the rest of the walk, the first on top, each <c>.</c> left out,
        /// and counts them (<see cref="Names"/>): the one way the walk takes what a path or a link says - each name it makes
        /// a step for each of its characters (<see cref="Work.Text"/>).
        /// </summary>
        /// <param name="names">A path, or what a link says, without its root; or one name.</param>
        /// <param name="own">Whether they are a path's own names, opened as it stands, not what a link says.</param>
        public void Put(string names, bool own = false) => Put(names.Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries), own);

        /// <summary><see cref="Put(string, bool)"/> of <paramref name="names"/>, a path's names already split, in order.</summary>
        private void Put(IReadOnlyList<string> names, bool own = false)
        {
            for (var each = names.Count - 1; each >= 0; each--)
            {
                var name = Work.Text(names[each]);

                if (name != Here)
                {
                    _rest.Push((name, null, own));
                    Names++;
                }
            }
        }

        /// <summary>Marks the link at <paramref name="step"/> as being followed until the names it says are walked, uncounted.</summary>
        private void Mark(WalkedPath step) => _rest.Push((string.Empty, step, false));

        /// <summary>
        /// The root of <paramref name="whole"/>, as this system reads it (<see cref="PlatformPaths.Root"/>), the names below it
        /// put before the rest. One from a root its text cannot place - the object manager's own, a pipe's - is nothing this
        /// walk can hold or walk: hidden whole where the walk hides what it cannot walk, else raised
        /// (<see cref="HidesWhatItCannotWalk"/>), so where the system leads from it is never answered as it is spelt.
        /// </summary>
        /// <param name="whole">The path, whole.</param>
        /// <param name="own">Whether its names are a path's own, opened as it stands (<see cref="Put(string, bool)"/>).</param>
        public Place Begin(string whole, bool own = false)
        {
            if (PlatformPaths.Root(whole) is not { } root)
            {
                var spelt = WalkedPath.Whole(whole);

                return CannotWalk(spelt, spelt, () => Unplaced(spelt));
            }

            Put(NamesBelow(whole, root), own);
            var top = Rooted(root);

            // Asked of it whole too: a name alone can say a device.
            return walk.IsElsewhere(whole) ? new Place(top, top, Hidden: true, PathKind.None) : Root(top);
        }

        /// <summary>
        /// <paramref name="whole"/> as the walk makes a place: its root (<see cref="PlatformPaths.Root"/>) and each name below
        /// it, every one made once in the walk; as it is spelt where its text places no root.
        /// </summary>
        public WalkedPath Placed(string whole)
        {
            if (PlatformPaths.Root(whole) is not { } root)
            {
                return WalkedPath.Whole(whole);
            }

            var at = Rooted(root);

            foreach (var name in NamesBelow(whole, root).Select(Work.Text))
            {
                at = Then(at, name);
            }

            return at;
        }

        /// <summary>
        /// The names below <paramref name="root"/> in <paramref name="whole"/>, which it begins, split as the walk splits what a
        /// path says (<see cref="Put(string, bool)"/>) - what is below the root made once, a step for each of its characters
        /// (<see cref="Work.Text"/>): the one split of a whole path, where a walk begins (<see cref="Begin"/>), where it makes
        /// a place of one (<see cref="Placed"/>) and where it walks on from a volume a link says by its number
        /// (<see cref="Following"/>).
        /// </summary>
        private static string[] NamesBelow(string whole, string root)
            => Work.Text(whole[root.Length..]).Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>
        /// Where a walk from the borrowed directory begins: at <paramref name="whole"/> as the walk makes a place
        /// (<see cref="Placed"/>), <paramref name="named"/> as the system names it, and taken there (<see cref="Take"/>) - the
        /// pass checks that path still leads to it, in every walk (<see cref="Borrowed"/>).
        /// </summary>
        public Place Borrowing(string whole, string named)
        {
            var start = new Place(Placed(whole), WalkedPath.Whole(named), Hidden: false, PathKind.Directory, borrowed);

            Take(start.Path, borrowed!, start.Named);

            return start;
        }

        /// <summary>Where a walk begins at a directory judged before (<see cref="OnFrom"/>): held as a root is, by its whole path.</summary>
        public Place BeginningAt(HeldDirectory judged, string whole)
        {
            var start = new Place(Placed(whole), WalkedPath.Whole(whole), Hidden: false, PathKind.Directory, judged);

            try
            {
                Take(start.Path, judged, start.Named, whole);
            }
            catch
            {
                judged.Dispose();
                throw;
            }

            return start;
        }

        /// <summary>The root <paramref name="root"/>, made once in the walk.</summary>
        private WalkedPath Rooted(string root)
        {
            if (!_roots.TryGetValue(root, out var top))
            {
                _roots[root] = top = WalkedPath.Whole(root);
            }

            return top;
        }

        /// <summary>The name <paramref name="name"/> below <paramref name="above"/>, made once in the walk.</summary>
        private WalkedPath Then(WalkedPath above, string name)
        {
            if (!_names.TryGetValue((above, name), out var step))
            {
                _names[(above, name)] = step = above.Then(name);
            }

            return step;
        }

        /// <summary>
        /// Walks from <paramref name="start"/> to where the rest leads, and what is held there. No end leaves the walk before
        /// the pass (<see cref="Check"/>), as no answer is given before it: one it raises - links that lead round to each
        /// other, a link it cannot follow, a step it may not pass, a place moved as it was taken - is raised only once every
        /// place it took is checked to stand where it was judged, and where one is not, that is raised in its place, as what
        /// moved may be what the end was met through. Where the walk begins (<see cref="Begin"/>, <see cref="Borrowing"/>), the
        /// root or the start is the one place taken, and taken last, so an end met there, before this, has taken nothing.
        /// </summary>
        public HeldReach Run(Place start)
        {
            var at = start;
            FileStream? opened = null;
            var checking = false;

            try
            {
                Stood(at);

                while (!at.Hidden && _rest.TryPop(out var next))
                {
                    if (next.Followed is { } followed)
                    {
                        _following.Remove(followed);
                        _known[followed] = at;
                        telling?.Invoke(followed.Text, at.Path.Text);
                        Keep(at.Directory);
                        Keep(at.Parent);
                        Keep(at.Anchor);
                        continue;
                    }

                    Names--;

                    if (next.Name != Above)
                    {
                        lookingIn?.Invoke(at.Path);
                    }

                    at = Moved(at, next.Name == Above ? Up(at, next.Own) : Step(at, next.Name));
                    Stood(at);
                }

                var hidden = at.Hidden;

                // Past a hidden place nothing is walked, so a '..' still to be taken there leads where only what lies in it
                // could tell: a path opened as it stands is placed nowhere, never as though the '..' were not there.
                if (hidden && opening && _rest.Any(one => one.Followed is null && one.Name == Above))
                {
                    throw new IOException($"'{path}' goes on by '..' past '{at.Path.Text}', a hidden place, and where it then leads cannot be told.");
                }

                if (reading && !hidden && at is { Kind: PathKind.File, Parent: { } parent, Name: { } name })
                {
                    var file = opened = parent.OpenRead(name);

                    if (walk.NamesEachPlace)
                    {
                        Record(at.Path, IdentityOf(() => parent.IdentityOf(file, name), at.Path), at.Named);
                    }
                }

                // Nothing is answered - hidden or not - before every place the walk took is checked to stand where it was judged.
                checking = true;
                Check();

                for (var (above, each) = (at.Path.Above, 0); !hidden && above is not null && each < 2; (above, each) = (above.Above, each + 1))
                {
                    if (_taken.TryGetValue(above, out var stood))
                    {
                        walk.Judged(above, stood.Named, stood.Identity);
                    }
                }

                var reach = new HeldReach(
                    hidden ? Work.Text(Path.Join([at.Path.Text, .. _rest.Where(one => one.Followed is null && one.Name != Above).Select(one => one.Name)])) : at.Path.Text,
                    at.Named.Text,
                    hidden,
                    hidden ? PathKind.None : at.Kind,
                    hidden ? null : at.Directory,
                    hidden ? null : at.Parent,
                    hidden ? null : at.Name,
                    [.. Owned(hidden ? null : at)],
                    opened);

                if (hidden)
                {
                    Let(at.Directory);
                    Let(at.Parent);
                    Let(at.Anchor);
                }

                return reach;
            }
            catch (Exception ended)
            {
                if (ended is LinkCycleException round)
                {
                    round.Following = [.. _following.Select(link => link.Text)];
                }
                else if (ended is UntoldPathException untold)
                {
                    untold.Following = [.. _following.Select(link => link.Text)];
                }

                opened?.Dispose();
                Let(at.Directory);
                Let(at.Parent);
                Let(at.Anchor);

                foreach (var kept in _kept)
                {
                    kept.Dispose();
                }

                // An end met before the pass is raised only where the pass holds; else what moved is raised in its place.
                if (!checking)
                {
                    Check();
                }

                throw;
            }
        }

        /// <summary>
        /// The one checking pass, made before the walk answers anything, hidden or not, where it names each place: every name
        /// the walk took (<see cref="_taken"/>) opened again, as itself, from the directory its path is in - a root or a volume
        /// held again by the text it was held by, and the borrowed start by its own handle once its own path, walked from its
        /// root, is checked to lead to it (<see cref="Borrowed"/>) - and what is there told from every other as the one taken
        /// was. Each is opened once, and the start's path walked once, so the pass is linear in what was taken and the start's
        /// depth; a name at a time, so no path is too deep for it; and with each directory's heaviest name - the one with the most
        /// taken below it - opened last, once that directory is let go, so it holds no more directories at once than the
        /// steps of a path each to a name with at most half of what is below the one above. One whose name leads elsewhere,
        /// to nothing, or to what is no directory where one was taken is raised as moved while it was judged
        /// (<see cref="MovedAway"/>), and one whose place cannot be told as that (<see cref="Untellable"/>): what the walk
        /// judged stands only where it still stands as the walk answers.
        /// </summary>
        private void Check()
        {
            var below = new Dictionary<WalkedPath, List<WalkedPath>>();
            var tops = new List<WalkedPath>();

            foreach (var (place, taken) in _taken)
            {
                if (taken.Root is not null || taken.Borrowed is not null)
                {
                    tops.Add(place);
                }
                else if (place.Above is { } above && _taken.ContainsKey(above))
                {
                    if (!below.TryGetValue(above, out var names))
                    {
                        below[above] = names = [];
                    }

                    names.Add(place);
                }
                else
                {
                    // Taken below no place the walk took, which no take makes - each name is taken in a directory taken first,
                    // and a root, a volume and the borrowed start are held by their own - so nothing tells it stands: raised.
                    throw MovedAway(place);
                }
            }

            // How many are taken at each and below, read back from the end of an order that puts each after the one above it.
            var order = new List<WalkedPath>(_taken.Count);
            var pending = new Stack<WalkedPath>(tops);

            while (pending.TryPop(out var next))
            {
                order.Add(next);

                foreach (var name in below.GetValueOrDefault(next) ?? [])
                {
                    pending.Push(name);
                }
            }

            var weight = new Dictionary<WalkedPath, int>(order.Count);

            for (var each = order.Count - 1; each >= 0; each--)
            {
                var names = below.GetValueOrDefault(order[each]);
                var heaviest = 0;
                var sum = 1;

                for (var one = 0; names is not null && one < names.Count; one++)
                {
                    sum += weight[names[one]];
                    heaviest = weight[names[one]] > weight[names[heaviest]] ? one : heaviest;
                }

                if (names is not null)
                {
                    (names[heaviest], names[^1]) = (names[^1], names[heaviest]);
                }

                weight[order[each]] = sum;
            }

            var frames = new Stack<Frame>();

            try
            {
                foreach (var top in tops)
                {
                    var taken = _taken[top];

                    frames.Push(taken.Root is { } root
                        ? new Frame(Again(top, taken, () => walk.HoldRoot(root)), owned: true, below.GetValueOrDefault(top))
                        : new Frame(Borrowed(top, taken.Borrowed!, taken.Identity), owned: false, below.GetValueOrDefault(top)));

                    while (frames.TryPeek(out var frame))
                    {
                        if (frame.Below is not { } names || frame.Next == names.Count)
                        {
                            frames.Pop().Dispose();
                            continue;
                        }

                        var name = names[frame.Next++];
                        var under = below.GetValueOrDefault(name);
                        var again = under is null ? null : Again(name, _taken[name], () => frame.Held.Pass(name.Name).Directory);

                        if (under is null)
                        {
                            Leaf(frame.Held, name);
                        }

                        // The heaviest last: the directory above let go before it is walked.
                        if (frame.Next == names.Count)
                        {
                            frames.Pop().Dispose();
                        }

                        if (again is not null)
                        {
                            frames.Push(new Frame(again, owned: true, under));
                        }
                    }
                }
            }
            finally
            {
                while (frames.TryPop(out var frame))
                {
                    frame.Dispose();
                }
            }
        }

        /// <summary>
        /// The directory taken at <paramref name="place"/>, held again by <paramref name="hold"/>, where it is still the one
        /// taken (<see cref="Taken.Identity"/>); raised as moved where nothing - or what is no directory - is there now, or
        /// another is, and as untellable where what tells it cannot be read.
        /// </summary>
        private HeldDirectory Again(WalkedPath place, Taken taken, Func<HeldDirectory?> hold)
        {
            HeldDirectory? held;

            try
            {
                held = hold();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                throw Untellable(place, ex);
            }

            if (held is null)
            {
                throw MovedAway(place);
            }

            try
            {
                return IdentityOf(held.Identity, place).AsSpan().SequenceEqual(taken.Identity) ? held : throw MovedAway(place);
            }
            catch
            {
                held.Dispose();
                throw;
            }
        }

        /// <summary>
        /// <paramref name="start"/>, the borrowed start taken at <paramref name="place"/>, where its own path, walked by name
        /// from its root once (<see cref="HeldDirectory.Unled(string, byte[])"/>), still leads to what
        /// <paramref name="identity"/> tells, as it was taken - in every walk, whether it went
        /// above the start or not, and however it came back to it: raised as moved where the path leads elsewhere, to nothing,
        /// or through what is no directory, and as untellable where it cannot be walked. So what was taken below it is checked
        /// from its handle, and a start moved with its name since it was judged - into a hidden place, or one the work writes -
        /// is never answered at its old path.
        /// </summary>
        private HeldDirectory Borrowed(WalkedPath place, HeldDirectory start, byte[] identity)
        {
            string? why;

            try
            {
                why = start.Unled(place.Text, identity);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                throw Untellable(place, ex);
            }

            return why is null ? start : throw MovedAway(place, new IOException(why));
        }

        /// <summary>
        /// Checks the entry at <paramref name="place"/> in <paramref name="parent"/>, below which nothing was taken, without
        /// opening it (<see cref="HeldDirectory.IdentityOf(string)"/>): raised as moved where nothing is there now, or another
        /// is, and as untellable where what tells it cannot be read.
        /// </summary>
        private void Leaf(HeldDirectory parent, WalkedPath place)
        {
            byte[]? now;

            try
            {
                now = parent.IdentityOf(place.Name);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw Untellable(place, ex);
            }

            if (now is null || !now.AsSpan().SequenceEqual(_taken[place].Identity))
            {
                throw MovedAway(place);
            }
        }

        /// <summary>
        /// Takes <paramref name="held"/>, the directory at <paramref name="place"/>, where the walk names each place
        /// (<see cref="Record"/>): told from every other by its handle, and raised where it cannot be.
        /// </summary>
        private void Take(WalkedPath place, HeldDirectory held, WalkedPath named, string? root = null)
        {
            if (walk.NamesEachPlace)
            {
                Record(place, IdentityOf(held.Identity, place), named, root, held == borrowed ? held : null);
            }
        }

        /// <summary>
        /// Records <paramref name="place"/>, taken where the walk names each place (<see cref="_taken"/>), told from every other
        /// by <paramref name="identity"/>: held again by the text <paramref name="root"/> where it is a root or a volume, and by
        /// <paramref name="start"/> where it is the borrowed start. One taken there before keeps what it was taken as, and what
        /// is taken again is held to it (<see cref="Retaken"/>): another - the one there swapped between, or a file opened where
        /// a directory was taken - is raised as moved while it was judged.
        /// </summary>
        private void Record(WalkedPath place, byte[] identity, WalkedPath named, string? root = null, HeldDirectory? start = null)
        {
            if (!walk.NamesEachPlace)
            {
                return;
            }

            if (_taken.TryGetValue(place, out var taken))
            {
                Retaken(taken, identity, place);
            }
            else
            {
                _taken[place] = new Taken(identity, named, root, start);
            }
        }

        /// <summary>
        /// Holds <paramref name="identity"/>, read of a handle the walk took where it took <paramref name="taken"/> before, to
        /// what was taken there first: raised as <paramref name="moved"/> moved while it was judged where it is another. The one
        /// comparison made as a place is taken - a name stepped down to again, a <c>..</c> back to the directory taken above, a
        /// file opened where something was taken - one read a take, so linear in the takes; with the pass that checks every
        /// name again before the walk answers (<see cref="Check"/>), every handle the walk answers with is the one its name led
        /// to, both as it was taken and as the walk answers.
        /// </summary>
        private void Retaken(Taken taken, byte[] identity, WalkedPath moved)
        {
            if (!identity.AsSpan().SequenceEqual(taken.Identity))
            {
                throw MovedAway(moved);
            }
        }

        /// <summary>
        /// What tells <paramref name="place"/> from every other, as <paramref name="read"/> reads it: raised where it cannot be
        /// read, or this system cannot say (<see cref="Untellable"/>), as nothing then tells whether it moved.
        /// </summary>
        private byte[] IdentityOf(Func<byte[]?> read, WalkedPath place)
        {
            byte[]? identity;

            try
            {
                identity = read();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw Untellable(place, ex);
            }

            return identity ?? throw Untellable(place, null);
        }

        /// <summary>
        /// What the walk raises where <paramref name="place"/>, taken, is not the one taken when the walk answers - its name
        /// leads elsewhere, to nothing, or to what is no directory where one was taken (<see cref="Check"/>): nothing judged
        /// by it is answered.
        /// </summary>
        private IOException MovedAway(WalkedPath place, Exception? why = null)
            => new($"Where '{path}' leads cannot be told: '{place.Text}' moved while it was judged.", why);

        /// <summary>
        /// What the walk raises where what tells <paramref name="place"/> from every other cannot be read, or this system
        /// cannot say - so whether it moved while the walk judged it cannot be told: nothing judged by it is answered.
        /// </summary>
        private IOException Untellable(WalkedPath place, Exception? why)
            => new($"Where '{path}' leads cannot be told: whether '{place.Text}' moved while it was judged cannot be told, as what tells it from every other cannot be read.", why);

        private Place Step(Place at, string name)
        {
            var step = Then(at.Path, name);
            var named = at.Named.Then(name);

            // What is known of a link is where it leads, which is not what is asked of one asked about itself.
            var asked = itself && Names == 0;

            if (!asked && _known.TryGetValue(step, out var led))
            {
                return led;
            }

            // Asked of its name first: what is there is asked about only where that is not hidden.
            if (walk.Hides(step, named))
            {
                return new Place(step, named, Hidden: true, PathKind.None);
            }

            // Below what is no directory - nothing, a file - nothing is, as the system finds nothing there either: the rest as it
            // is spelt, the directory held above it kept, which a '..' of a path's own goes back to (Over). A directory no open
            // holds never comes this far with names left below it: it was raised where met.
            if (at.Directory is not { } held)
            {
                return new Place(step, named, Hidden: false, PathKind.None, Over: at, Anchor: at.Parent ?? at.Anchor);
            }

            HeldDirectory? below;
            PathKind kind;
            UnauthorizedAccessException? denied = null;

            try
            {
                (below, kind) = held.Pass(name);
            }
            catch (UnauthorizedAccessException ex)
            {
                // Held by no open the system offers this process: what it is told by how it stands, and nothing below it.
                (below, kind, denied) = (null, KindOrUntold(held, step), ex);
            }
            catch (IOException ex) when (!KnownCauses.LeadsNowhere(ex))
            {
                throw Unopened(step, ex);
            }

            Place? longer;

            try
            {
                longer = kind is PathKind.None ? null : ByItsLongName(at, held, name, step, named);
            }
            catch
            {
                below?.Dispose();
                throw;
            }

            if (longer is not null)
            {
                below?.Dispose();
                return longer;
            }

            return kind switch
            {
                PathKind.Directory when below is not null => Entered(below, step, named, held, name),
                PathKind.Directory when Names > 0 => throw Unpassed(step, denied),
                PathKind.Link => Linked(at, held, step, named, name, asked),
                PathKind.File => Filed(held, step, named, name),
                _ => new Place(step, named, walk.Holds(named), kind, Parent: held, Name: name),
            };
        }

        /// <summary>
        /// The step to the entry <paramref name="name"/> of <paramref name="held"/> walked as the name the directory keeps for
        /// it (<see cref="HeldDirectory.KeptNameOf"/>) - the system's own answer, asked of that entry once it is found there -
        /// where the walk names no place and <paramref name="name"/> is one Windows may take as a short name
        /// (<see cref="Agents.Policy.WindowsNames.IsShortName"/>) for an entry kept by another: so where a path leads is never
        /// answered by a short name, which a comparison by one spelling would read as another place - a tree's, a hidden one -
        /// as a path made whole by the runtime never is either (<see cref="MadeWhole"/>). Where the walk names each place it
        /// judges each by the name kept for it already (<see cref="Told"/>). One whose long name cannot be asked cannot be
        /// told: what it stands for is untold, naming it, never taken as spelt. Under a WSL distribution's mount of its Windows
        /// machine's files the same, which finds an entry by its short name as Windows does (<see cref="HeldDirectory.KeptNameOf"/>),
        /// so both systems tell one place by one name. Null where the name is the one kept, no short name, or on macOS, whose
        /// volumes keep none.
        /// </summary>
        /// <exception cref="UntoldPathException">The name is a short one whose long name could not be asked.</exception>
        private Place? ByItsLongName(Place at, HeldDirectory held, string name, WalkedPath step, WalkedPath named)
        {
            if (walk.NamesEachPlace
                || OperatingSystem.IsMacOS()
                || !Agents.Policy.WindowsNames.IsShortName(name))
            {
                return null;
            }

            string kept;

            try
            {
                kept = held.KeptNameOf(name, step);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw new UntoldPathException(path, step.Text, "is a name Windows may take as a short one, whose long name could not be asked, so what it stands for cannot be told", ex);
            }

            return string.Equals(kept, name, StringComparison.Ordinal) ? null : Step(at, kept);
        }

        /// <summary>
        /// What the entry at <paramref name="step"/> - its name in <paramref name="held"/>, which no open the system offers
        /// this process holds - is by how it stands; untold, naming the directory above it, where this process may not look
        /// that up either, and naming the entry where the look failed (<see cref="Unopened"/>): whether a link is there,
        /// which the system may follow, cannot be told.
        /// </summary>
        private PathKind KindOrUntold(HeldDirectory held, WalkedPath step)
        {
            try
            {
                return held.KindOf(step.Name);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UntoldPathException(path, (step.Above ?? step).Text, $"is a directory this process may not look up '{step.Name}' in, so whether a link is there cannot be told", ex);
            }
            catch (IOException ex) when (!KnownCauses.LeadsNowhere(ex))
            {
                throw Unopened(step, ex);
            }
        }

        /// <summary>
        /// What the walk raises where what is at <paramref name="step"/> could not be opened or looked up for a fault of the
        /// system's own - a device that does not answer, a share gone, too many files open - not for want of a right
        /// (<see cref="Unpassed"/>), nor for a name no entry can have, by which nothing is there
        /// (<see cref="NoPathException"/>): untold, the place named and the fault said, as another open of it, a program's,
        /// may still find a link there and follow it.
        /// </summary>
        private UntoldPathException Unopened(WalkedPath step, IOException why)
            => new(path, step.Text, $"is a place that could not be opened ({why.Message.TrimEnd('.')}), so whether a link is there cannot be told", why);

        /// <summary>
        /// Where the walk cannot go on at <paramref name="step"/>: the place hidden where the walk hides what it cannot walk,
        /// else what <paramref name="raised"/> makes raised (<see cref="HidesWhatItCannotWalk"/>) - the one choice every such
        /// place is answered by.
        /// </summary>
        /// <param name="step">The place, as the walk reached it.</param>
        /// <param name="named">The place, as the system names it.</param>
        /// <param name="raised">What is raised where the walk hides nothing.</param>
        private Place CannotWalk(WalkedPath step, WalkedPath named, Func<Exception> raised)
            => walk.HidesWhatItCannotWalk ? new Place(step, named, Hidden: true, PathKind.None) : throw raised();

        /// <summary>
        /// What the walk raises where it cannot go on past <paramref name="directory"/> as the system would - a directory no
        /// open the system offers this process holds, with names still to walk below it, or one it may not take a <c>..</c>
        /// out of: untold, the directory named, and nothing past it let through as it is spelt, as the system may still
        /// pass through it and follow a link below.
        /// </summary>
        private UntoldPathException Unpassed(WalkedPath directory, Exception? why)
            => new(path, directory.Text, "is a directory this process may not pass through, so a link past it cannot be followed", why);

        /// <summary>
        /// A directory entered, held: told as the system names it where the walk names each place (<see cref="Told"/>) - a
        /// name the system cannot be asked is raised, the directory let go - else by the name the walk reached it by
        /// (<see cref="NamesEachPlace"/>); and, where it is not hidden, taken (<see cref="Take"/>).
        /// </summary>
        private Place Entered(HeldDirectory below, WalkedPath step, WalkedPath named, HeldDirectory parent, string name)
        {
            WalkedPath told;

            try
            {
                told = walk.NamesEachPlace ? Told(parent, name, step, named) : named;
            }
            catch
            {
                below.Dispose();
                throw;
            }

            if (IsHidden(told, named))
            {
                below.Dispose();
                return new Place(step, told, Hidden: true, PathKind.None);
            }

            try
            {
                Take(step, below, told);
            }
            catch
            {
                below.Dispose();
                throw;
            }

            return new Place(step, told, Hidden: false, PathKind.Directory, below, parent, name);
        }

        /// <summary>A file, as the system names it where one beside it is hidden, which a short name or another spelling can stand for (<see cref="Told"/>).</summary>
        private Place Filed(HeldDirectory parent, WalkedPath step, WalkedPath named, string name)
        {
            var told = walk.NamedBeside(named.Parent ?? named) ? Told(parent, name, step, named) : named;

            return new Place(step, told, IsHidden(told, named), PathKind.File, Parent: parent, Name: name);
        }

        /// <summary>
        /// The entry <paramref name="name"/> of <paramref name="parent"/> as the system names it: the place above as it was
        /// told, and the name <paramref name="parent"/> keeps for the entry (<see cref="HeldDirectory.KeptNameOf"/>) -
        /// <paramref name="named"/> itself where that is the name asked. A name that cannot be asked is raised, never taken
        /// for the one asked: a short name, or another spelling, would be judged by the name it stands for alone.
        /// </summary>
        /// <exception cref="UnauthorizedAccessException">This process may not ask it.</exception>
        /// <exception cref="IOException">It could not be asked, or nothing is there now.</exception>
        private static WalkedPath Told(HeldDirectory parent, string name, WalkedPath step, WalkedPath named)
        {
            var kept = parent.KeptNameOf(name, step);

            return string.Equals(kept, name, StringComparison.Ordinal) ? named : named.Above!.Then(kept);
        }

        /// <summary>
        /// Whether what the system names <paramref name="told"/> is hidden: by where it stands, where it is
        /// <paramref name="named"/>, which was judged by its name already; else judged as any step is, by its name too - one
        /// the system takes for another where a path is asked for is the name of no place that could be told.
        /// </summary>
        private bool IsHidden(WalkedPath told, WalkedPath named) => told == named ? walk.Holds(told) : walk.Hides(told, told);

        /// <summary>A link: itself, where it is asked about; a volume mounted there, as the system names it; else followed.</summary>
        private Place Linked(Place at, HeldDirectory parent, WalkedPath step, WalkedPath named, string name, bool asked)
        {
            LinkTarget target;

            try
            {
                // Read as the walk spells it, as what it says from where it is is told from the root that is on: below a volume
                // reached by its number the directory held is spelt by that number, by which Windows takes nothing off a name. One no
                // longer there, or no longer a link, was put there since it was opened: where it leads cannot be told.
                target = parent.LinkOf(name, step) ?? new LinkTarget(step.Text, LinkTargetKind.NoPlace);
            }
            catch (UnauthorizedAccessException ex)
            {
                // The system can still follow it, so where it leads, and where a path through it does, is untold: raised, naming
                // the link, where more than the link itself is asked about.
                target = asked ? new LinkTarget(step.Text, LinkTargetKind.NoPlace) : throw new UntoldPathException(path, step.Text, "is a link whose target this process may not read", ex);
            }
            catch (IOException ex)
            {
                // Read by another open, the system's as it follows the link, it may lead anywhere: the same.
                target = asked ? new LinkTarget(step.Text, LinkTargetKind.NoPlace) : throw new UntoldPathException(path, step.Text, $"is a link whose target could not be read ({ex.Message.TrimEnd('.')})", ex);
            }

            if (target.Kind == LinkTargetKind.MountedVolume)
            {
                return Mounted(target, step, named, parent, name, asked);
            }

            if (asked)
            {
                return new Place(step, named, Hidden: false, PathKind.Link, Parent: parent, Name: name);
            }

            // Where one this walk cannot follow leads cannot be told - hidden or not - as the system may follow it: raised by the
            // one owner of what both walks raise at a link that says what is no path here, where a cycle is, so every directory
            // held is let go.
            if (target.Kind == LinkTargetKind.NoPlace)
            {
                throw Nowhere(path, step.Text);
            }

            if (!_following.Add(step))
            {
                throw new LinkCycleException(path, step.Text);
            }

            Mark(step);

            // A whole target begins again at its root - judged as the path asked about is (<see cref="Begin"/>): a device's is
            // nowhere, as a share's is on Windows, where it is made whole by what it says alone first, as the path asked about
            // is. A relative one is walked on from the link's directory, each step judged: on Windows its '..' read off its
            // names first (Said), on Linux and macOS each taken where the walk then stands (Up).
            if (target.Kind == LinkTargetKind.Whole)
            {
                return Begin(OperatingSystem.IsWindows() && !walk.IsElsewhere(target.Path) ? walk.Whole(target.Path, directory: null) : target.Path);
            }

            if (OperatingSystem.IsWindows())
            {
                return Said(at, target.Path);
            }

            Put(target.Path);

            return at;
        }

        /// <summary>
        /// Where a link on Windows in the directory <paramref name="at"/> that says <paramref name="said"/> from where it is
        /// leads, as Windows follows one (<see cref="PlatformPaths.WindowsLinkSays"/>): each <c>..</c> taken off with the name
        /// before it, those past its own names taken off the link's directory as the walk reached it - with no link on the way,
        /// where the links before it led - never past its root, and one from the root of no drive from the root that directory
        /// is on; its names walked from there, each step judged. The place a <c>..</c> leads back to is the one the walk
        /// reached there (<see cref="Climb"/>), so a link is followed from where it is, never by the path to it spelt from the
        /// root again: the walk grows as its names do, however many links it follows.
        /// </summary>
        private Place Said(Place at, string said)
        {
            var (fromRoot, names, climbs) = PlatformPaths.WindowsLinkSays(Work.Text(said));
            var from = fromRoot ? at.Path.Top : at.Path;

            for (var each = 0; each < climbs && from.Above is { } above; each++)
            {
                from = above;
            }

            Put(names);

            return from == at.Path ? at : Climb(from);
        }

        /// <summary>
        /// A volume mounted where a link says one by its number, which says nothing of where it is: its root held by that
        /// number and told by the name the system gives it - one the system does not name hidden - and the names the link
        /// says after it walked from there, as any link's are. Asked about itself, the link is what is asked of, told by where
        /// it leads, walked apart.
        /// </summary>
        private Place Mounted(LinkTarget target, WalkedPath step, WalkedPath named, HeldDirectory parent, string name, bool asked)
        {
            // What the link says starts with Windows' own \??\, which a path opened by Win32 spells \\?\; its root read as every
            // root is (PlatformPaths.Root), and one that names no volume by its number hidden, as nothing on it can be walked.
            var spelt = Work.Text(string.Concat(@"\\?\", target.Path.AsSpan(4)));

            if (PlatformPaths.Root(spelt) is not { } root)
            {
                return CannotWalk(step, named, () => Unwalked(step, null, "is a link to a volume whose root its text cannot place"));
            }

            var volume = Volume(root, step, named);

            if (volume.Hidden)
            {
                return volume;
            }

            if (asked)
            {
                using var led = new Walking(walk, path, itself: false, borrowed: null).Following(volume, root, spelt);

                return led.Hidden
                    ? new Place(step, named, Hidden: true, PathKind.None)
                    : new Place(step, WalkedPath.Whole(led.Named), Hidden: false, PathKind.Link, Parent: parent, Name: name);
            }

            if (!_following.Add(step))
            {
                Let(volume.Directory);
                throw new LinkCycleException(path, step.Text);
            }

            Mark(step);
            Put(NamesBelow(spelt, root));

            return volume;
        }

        /// <summary>
        /// Walks from <paramref name="start"/>, a volume held by the text <paramref name="root"/> that
        /// <paramref name="whole"/> begins, through the names below it (<see cref="NamesBelow"/>), and what is held where they
        /// lead: the volume taken in this walk too (<see cref="Take"/>), so what is taken below it is checked from it.
        /// </summary>
        public HeldReach Following(Place start, string root, string whole)
        {
            try
            {
                Take(start.Path, start.Directory!, start.Named, root);
            }
            catch
            {
                Let(start.Directory);
                throw;
            }

            Put(NamesBelow(whole, root));

            return Run(start);
        }

        /// <summary>
        /// The root of a volume by its number, held, as the system names it, that name checked to lead to it
        /// (<see cref="HeldDirectory.Named"/>); hidden as <paramref name="step"/> where that is hidden, and where it cannot
        /// be held or its name cannot be taken - raised instead where this walk hides nothing
        /// (<see cref="HidesWhatItCannotWalk"/>).
        /// </summary>
        private Place Volume(string root, WalkedPath step, WalkedPath named)
        {
            HeldDirectory held;

            try
            {
                held = walk.HoldRoot(root);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                return CannotWalk(step, named, () => Unwalked(step, ex, "is a link to a volume this process could not hold"));
            }

            string told;

            try
            {
                told = held.FinalPath();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                held.Dispose();
                return CannotWalk(step, named, () => Unnamed(step, ex));
            }

            var spelt = WalkedPath.Whole(told);

            if (walk.Holds(spelt))
            {
                held.Dispose();
                return new Place(step, spelt, Hidden: true, PathKind.None);
            }

            var placed = Placed(told);

            try
            {
                Take(placed, held, spelt, root);
            }
            catch
            {
                held.Dispose();
                throw;
            }

            return new Place(placed, spelt, Hidden: false, PathKind.Directory, held);
        }

        /// <summary>
        /// The directory <paramref name="at"/> stands in, held, where it is a directory held; and a root's own. After what is
        /// no directory, a link's <c>..</c> reaches nothing, as the system's does - the walk stays where it is - and a path's
        /// own, opened as it stands (<paramref name="own"/>), leads back to the directory that is in, as the path's text says
        /// (<see cref="Over"/>). Where the walk names each place, the directory the
        /// walk took at the place above, by the name it was told there - never the system's name for what the <c>..</c> opens
        /// - what the <c>..</c> opens held to be that one as it is opened (<see cref="Retaken"/>): where it is another,
        /// <paramref name="at"/> stands elsewhere now, and is raised as moved; and its name checked again before the walk
        /// answers, as every place taken is (<see cref="Check"/>).
        /// Above where the walk took nothing - a borrowed start - the place above is walked to from its root
        /// (<see cref="Climb"/>). Where the walk names no place it judges none, and the place is the one above the one it
        /// took.
        /// </summary>
        private Place Up(Place at, bool own)
        {
            if (at.Directory is not { } held)
            {
                return own ? Over(at) : at;
            }

            // One name up, read from the root as every root is read (PlatformPaths.AboveEnd, through WalkedPath.Parent): at a
            // root it stays, nothing asked of the system, which opens none there by that name on Windows.
            if (at.Path.Parent is not { } above)
            {
                return at;
            }

            var spelt = at.Named.Parent ?? at.Named;
            Taken? taken = null;

            if (walk.NamesEachPlace && !_taken.TryGetValue(above, out taken))
            {
                return Climb(above);
            }

            HeldDirectory up;

            try
            {
                up = held.Up();
            }
            catch (UnauthorizedAccessException ex)
            {
                // Not to be taken out of by any open the system offers this process: nothing past it as it is spelt.
                throw Unpassed(at.Path, ex);
            }
            catch (IOException ex)
            {
                // Standing in no directory that could be held - gone while the walk stood in it: nothing past it as spelt.
                throw Unwalked(above, ex);
            }

            if (taken is not null)
            {
                try
                {
                    // What the '..' opened is the directory taken above, or the one the walk stands in was moved from it since.
                    Retaken(taken, IdentityOf(up.Identity, above), at.Path);
                }
                catch
                {
                    up.Dispose();
                    throw;
                }

                return new Place(above, taken.Named, Hidden: false, PathKind.Directory, up);
            }

            if (walk.Holds(spelt))
            {
                up.Dispose();
                return new Place(above, spelt, Hidden: true, PathKind.None);
            }

            return new Place(above, spelt, Hidden: false, PathKind.Directory, up);
        }

        /// <summary>
        /// Where a <c>..</c> of a path's own, opened as it stands, takes the walk from <paramref name="at"/>, which is no
        /// directory held: back to where it stood before it went below what is no directory; from an entry of a directory
        /// held, that directory; else the place above by its text, nothing of it held, the rest as spelt. A root's is itself.
        /// Linux and macOS reach nothing by such a <c>..</c>: this is where it leads once the names before it are made, as a
        /// line that makes them first then finds it.
        /// </summary>
        private Place Over(Place at)
        {
            if (at.Over is { } over)
            {
                return over;
            }

            var above = at.Path.Parent;
            var spelt = at.Named.Parent;

            return above is null || spelt is null ? at
                : at.Parent is { } parent ? new Place(above, spelt, Hidden: false, PathKind.Directory, parent)
                : new Place(above, spelt, walk.Holds(spelt), PathKind.None);
        }

        /// <summary>
        /// <paramref name="above"/>, a directory above where the walk stands: on Windows the very place the walk stood at
        /// there, held still (<see cref="Stood"/>); else - above where the walk took anything, the borrowed start or the
        /// root of a volume it reached by its number - walked to as any path is: from the nearest place above it the walk
        /// stood at, or else from its root (<see cref="Begin"/>), each name judged and taken, the names still to walk after
        /// them, never by what a <c>..</c> out of the start opens. So each name above is walked once in a walk, however many
        /// climb to it. The start itself is checked to stand at its own path by the pass, in every walk
        /// (<see cref="Borrowed"/>).
        /// </summary>
        private Place Climb(WalkedPath above)
        {
            var at = above;
            Place? stood;

            while (!_places.TryGetValue(at, out stood) && at.Above is { } up)
            {
                Put(at.Name);
                at = up;
            }

            return stood ?? Begin(at.Text);
        }

        /// <summary>
        /// Records <paramref name="at"/>, where the walk now stands, on Windows, where it is a directory held and not hidden
        /// (<see cref="_places"/>): its handles kept until the walk's are let go, so a <c>..</c> a link says leads back to it
        /// (<see cref="Climb"/>). The first place reached at a path stays the one recorded.
        /// </summary>
        private void Stood(Place at)
        {
            if (!OperatingSystem.IsWindows() || at.Hidden || at.Directory is null || !_places.TryAdd(at.Path, at))
            {
                return;
            }

            Keep(at.Directory);
            Keep(at.Parent);
            Keep(at.Anchor);
        }

        /// <summary>
        /// A root, held, as the system names it where the walk names each place, that name checked to lead to it
        /// (<see cref="HeldDirectory.Named"/>). One where the system finds nothing - no such drive, no such directory - has
        /// nothing past it to follow, as the system finds nothing either; one it cannot hold otherwise, or whose name cannot be
        /// taken where the walk names each place (<see cref="Unnamed"/>), is raised, naming it, never walked past as it is
        /// spelt.
        /// </summary>
        private Place Root(WalkedPath root)
        {
            HeldDirectory held;

            try
            {
                held = walk.HoldRoot(root.Text);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException)
            {
                return new Place(root, root, walk.Holds(root), PathKind.None);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw Unpassed(root, ex);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                throw Unwalked(root, ex);
            }

            WalkedPath told;

            try
            {
                told = walk.NamesEachPlace ? WalkedPath.Whole(held.FinalPath()) : root;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                held.Dispose();
                throw Unnamed(root, ex);
            }
            catch
            {
                held.Dispose();
                throw;
            }

            if (walk.Holds(told))
            {
                held.Dispose();
                return new Place(root, told, Hidden: true, PathKind.None);
            }

            try
            {
                Take(root, held, told, root.Text);
            }
            catch
            {
                held.Dispose();
                throw;
            }

            return new Place(root, told, Hidden: false, PathKind.Directory, held);
        }

        /// <summary>
        /// What the walk raises where it cannot go on from <paramref name="place"/> by anything it can hold - a root it
        /// cannot hold, a volume mounted by its number that cannot be held where it hides nothing
        /// (<see cref="HidesWhatItCannotWalk"/>), the directory a <c>..</c> leads to where no open holds one: untold, the
        /// place named as <paramref name="what"/> says it is, and nothing past it taken as it is spelt.
        /// </summary>
        private UntoldPathException Unwalked(WalkedPath place, Exception? why, string what = "is a directory this process could not hold")
            => new(path, place.Text, $"{what}, so nothing past it can be followed", why);

        /// <summary>
        /// What the walk raises where the name the system gives <paramref name="place"/>, held, cannot be taken - the system
        /// would not name it, or the name leads elsewhere, cannot be walked, or its place cannot be told from every
        /// other (<see cref="HeldDirectory.Named"/>) - for a root where the walk names each place, and for a volume
        /// mounted by its number where the walk hides nothing (<see cref="HidesWhatItCannotWalk"/>): the place named, and
        /// why, and nothing past it judged by the name it was asked by, as a short name or another spelling would be judged
        /// by the name it stands for alone: untold.
        /// </summary>
        private UntoldPathException Unnamed(WalkedPath place, Exception why)
            => new(path, place.Text, $"is a place whose name the system gives cannot be taken ({why.Message.TrimEnd('.')}), so nothing past it can be judged", why);

        /// <summary>
        /// What the walk raises where it hides nothing (<see cref="HidesWhatItCannotWalk"/>) and begins at
        /// <paramref name="place"/>, from a root its text cannot place (<see cref="PlatformPaths.Root"/>): no root to hold,
        /// so nothing on it can be walked, and where the system leads from it is never taken to be the path as it is spelt:
        /// untold.
        /// </summary>
        private UntoldPathException Unplaced(WalkedPath place)
            => new(path, place.Text, "is from a root its text cannot place, so nothing on it can be followed");

        /// <summary><paramref name="to"/>, the handles of <paramref name="from"/> it does not hold let go.</summary>
        private Place Moved(Place from, Place to)
        {
            foreach (var handle in new[] { from.Directory, from.Parent, from.Anchor })
            {
                if (handle is not null && handle != to.Directory && handle != to.Parent && handle != to.Anchor)
                {
                    Let(handle);
                }
            }

            return to;
        }

        /// <summary>Keeps <paramref name="handle"/> for as long as the walk's handles are held, as what a link followed led to.</summary>
        private void Keep(HeldDirectory? handle)
        {
            if (handle is not null && handle != borrowed)
            {
                _kept.Add(handle);
            }
        }

        /// <summary>Lets <paramref name="handle"/> go, unless it is borrowed or kept.</summary>
        private void Let(HeldDirectory? handle)
        {
            if (handle is not null && handle != borrowed && !_kept.Contains(handle))
            {
                handle.Dispose();
            }
        }

        /// <summary>Every handle the walk still holds that is its own: what it kept, and what it ends at.</summary>
        private IEnumerable<HeldDirectory> Owned(Place? at)
            => _kept.Concat([at?.Directory, at?.Parent, at?.Anchor]).OfType<HeldDirectory>().Where(handle => handle != borrowed).Distinct();
    }
}

/// <summary>
/// Where a walk of a path led (<see cref="HeldLinkWalk"/>), and what it holds there: the directory reached, and the one the
/// entry reached is in, which answer what is asked of it. Lets every handle of the walk go once disposed.
/// </summary>
internal sealed class HeldReach : IDisposable
{
    private readonly IReadOnlyList<HeldDirectory> _owned;

    /// <summary>A reach, owning <paramref name="owned"/>.</summary>
    /// <param name="path">Where the path leads; from a hidden place on, as it is spelt.</param>
    /// <param name="named">The same as the system names it, where the walk asked that.</param>
    /// <param name="hidden">Whether it is in a hidden place, or beyond one.</param>
    /// <param name="kind">What is there: nothing - so where it is hidden - a file, a directory, or a link asked about itself.</param>
    /// <param name="directory">The directory there, held; null where none is, or it could not be held.</param>
    /// <param name="parent">The directory the entry there is in, held; null at a root.</param>
    /// <param name="name">The entry's name there.</param>
    /// <param name="owned">Every handle the reach lets go once disposed.</param>
    /// <param name="opened">The file there, opened to read, where the walk was asked to (<see cref="HeldLinkWalk.Read"/>); its caller's to dispose.</param>
    public HeldReach(string path, string named, bool hidden, PathKind kind, HeldDirectory? directory, HeldDirectory? parent, string? name, IReadOnlyList<HeldDirectory> owned, FileStream? opened = null)
    {
        Opened = opened;
        Path = path;
        Named = named;
        Hidden = hidden;
        Kind = kind;
        Directory = directory;
        Parent = parent;
        Name = name;
        _owned = owned;
    }

    /// <summary>Where the path leads, with no link on the way; from a hidden place on, as it is spelt.</summary>
    public string Path { get; }

    /// <summary>The same as the system names it, where the walk asked that.</summary>
    public string Named { get; }

    /// <summary>Whether it is in a hidden place, or beyond one.</summary>
    public bool Hidden { get; }

    /// <summary>What is there: nothing - so where it is hidden - a file, a directory, or a link asked about itself.</summary>
    public PathKind Kind { get; }

    /// <summary>The directory there, held; null where none is, or it could not be held.</summary>
    public HeldDirectory? Directory { get; }

    /// <summary>The directory the entry there is in, held; null at a root, or where the walk did not reach it as an entry.</summary>
    public HeldDirectory? Parent { get; }

    /// <summary>The entry's name in <see cref="Parent"/>.</summary>
    public string? Name { get; }

    /// <summary>
    /// The file there, opened to read before the walk answered (<see cref="HeldLinkWalk.Read"/>), so checked with every place
    /// the walk took; null where the walk opened none. Never let go with the reach: its caller's to dispose.
    /// </summary>
    public FileStream? Opened { get; }

    /// <summary>
    /// How what is there stands itself, a link as the link, read by what holds it: the entry in the directory it is in, or a
    /// directory reached as no entry by its own handle; null where nothing is there, or it is hidden.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public HeldStanding? Standing()
        => Hidden || Kind == PathKind.None ? null
            : Parent is { } parent && Name is { } name ? parent.StandingOf(name)
            : Directory?.Standing();

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var handle in _owned)
        {
            handle.Dispose();
        }
    }
}
