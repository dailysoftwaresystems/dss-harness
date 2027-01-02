using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The git directories of each tree an isolated agent works over, as git named them before the agent's launch: every later
/// git of this tool's own in that tree's root runs with them given (<c>GIT_DIR</c>, <c>GIT_COMMON_DIR</c>,
/// <c>GIT_WORK_TREE</c>), never with what the tree's own files say then - a worktree's <c>.git</c> file, a linked
/// worktree's <c>commondir</c> and <c>gitdir</c> - so a redirection written into any of them by a command leads nowhere.
/// Held for this process's life; the isolation seals those files too, so a later process reads them as they were.
/// </summary>
/// <remarks>
/// Given in the root alone (<see cref="Of"/>): in a directory below the tree, git finds the repository as it would - the
/// tree's own, or another made there (<see cref="Above"/> says which, for a question to be asked over the tree's mirror, or a
/// submodule's, or none).
/// <para>
/// A tree is pinned in every process of the tool's while a launch that pinned it runs: this process's own pins, and each
/// tree a live launch of another process pinned, as its record names it (<see cref="GitWorkRecords.Pinned"/>), this
/// process's own first where both name a tree - so a git of a process that launches nothing, the person's own in another
/// terminal among them, meets a tree another process's launch's work writes over its mirror too, never as it stands.
/// </para>
/// <para>
/// Whether the work writes a pinned git directory is every launch's fact, not this process's alone: each launch records what
/// it seals and what its work writes (<see cref="GitWorkRecords"/>) before its work starts, and a pin is answered with its git
/// directory mirrored as one the work writes unless every live launch of every process's seals it, as the records stand each
/// time a pin is answered - read once for each change of them (<see cref="GitWorkRecords.Seals"/>).
/// </para>
/// </remarks>
/// <param name="records">The records every process's launches keep; none where left out, and then a pin says what this process's launches pinned alone.</param>
/// <param name="held">The marks of the trees the isolation this process runs in was made over; this process's own where left out (<see cref="HeldTrees.OfThisProcess"/>).</param>
public sealed class GitDirectoryPins(GitWorkRecords? records = null, IReadOnlySet<string>? held = null)
{
    private readonly ConcurrentDictionary<string, GitDirectoryPin> _pins = new(PathCase.Comparer);

    /// <summary>The mark of each tree this process's launches pin (<see cref="MarkOf"/>).</summary>
    private readonly ConcurrentDictionary<string, string> _marks = new(PathCase.Comparer);

    /// <summary>The marks of the trees the isolation this process runs in was made over.</summary>
    private readonly IReadOnlySet<string> _held = held ?? HeldTrees.OfThisProcess;

    /// <summary>
    /// The mark a launch of this process records with <paramref name="tree"/> and gives what runs in its isolation (<see cref="HeldTrees"/>): one for each tree, for
    /// this process's life, so its record grows by none for a later launch.
    /// </summary>
    /// <param name="tree">The tree's root, absolute.</param>
    public string MarkOf(string tree) => _marks.GetOrAdd(Key(tree), _ => HeldTrees.NewMark());

    /// <summary>The records every process's launches keep (<see cref="GitWorkRecords"/>); null where none is kept.</summary>
    public GitWorkRecords? Records { get; } = records;

    /// <summary>
    /// The directory every mirror's place's lock is kept in (<see cref="MirrorLock"/>): the isolation's own, beside the records
    /// every process keeps, which every launch hides (<see cref="GitWorkRecords.Locks"/>); where no records are kept - pins
    /// made by hand, as a test makes them, which no launch of any process records - one of this process's own, under the
    /// temporary directory of <paramref name="files"/>, named by nothing another process could tell.
    /// </summary>
    /// <param name="files">The file system the mirrors are made through.</param>
    public string LocksIn(IFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return Records?.Locks ?? Path.Join(files.TemporaryDirectory, ProcessLocks);
    }

    /// <summary>The name of the directory of the mirrors' locks of a process that keeps no records (<see cref="LocksIn"/>).</summary>
    private static readonly string ProcessLocks = "dssharness-mirror-locks-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Pins <paramref name="tree"/>'s git directories as git named them, with whether the launch's work writes the one that
    /// holds its configuration (<paramref name="writesGitDirectory"/>): once a launch of this process has, the pin says so for
    /// the process's life, whatever a later launch's work writes (<see cref="GitDirectoryPin.GitMirrored"/>); and the places
    /// every launch's work writes, gathered (<see cref="GitDirectoryPin.Written"/>).
    /// </summary>
    /// <param name="tree">The tree's root, absolute.</param>
    /// <param name="gitDirectory">Its own git directory.</param>
    /// <param name="commonDirectory">The common directory it shares.</param>
    /// <param name="hidden">The places the launch's isolation hides, for the mirror made of the tree to leave a link into them out of (<see cref="FileSystem.TreeMirror"/>); none where left out.</param>
    /// <param name="written">The places the launch's work writes, each whole as the system names it; not known where null, and then every place is taken for one it writes.</param>
    /// <param name="writesGitDirectory">Whether the launch's work writes the git directory that holds the tree's configuration: its common one.</param>
    /// <param name="sealsAlternates">Whether the launch's isolation keeps its work from the file that names the stores the repository borrows objects from (<see cref="GitDirectoryPin.AlternatesSealed"/>).</param>
    public void Pin(string tree, string gitDirectory, string commonDirectory, IReadOnlyList<IsolatedPath>? hidden = null, IReadOnlyList<string>? written = null, bool writesGitDirectory = false, bool sealsAlternates = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(commonDirectory);

        var key = Key(tree);
        var pinned = new GitDirectoryPin(key, gitDirectory, commonDirectory) { Hidden = hidden ?? [], Written = written, GitMirrored = writesGitDirectory, AlternatesSealed = sealsAlternates };

        _pins.AddOrUpdate(
            key,
            pinned,
            (_, was) => string.Equals(was.GitDirectory, gitDirectory, PathCase.Compared) && string.Equals(was.CommonDirectory, commonDirectory, PathCase.Compared)
                ? pinned with
                {
                    GitMirrored = writesGitDirectory || was.GitMirrored,
                    AlternatesSealed = sealsAlternates && was.AlternatesSealed,
                    Written = was.Written is { } before && written is not null ? [.. before.Union(written, PathCase.Comparer)] : null,
                }
                : pinned);
    }

    /// <summary>
    /// Whether this process runs inside an isolation a launch of the tool's made: the system says it is isolated, and that launch gave it the marks of its trees
    /// (<see cref="HeldTrees"/>), so neither a variable nor a file alone says so to a process outside. What it runs that isolation holds, the tool's git as the work's own.
    /// </summary>
    internal bool Inside => _held.Count > 0;

    /// <summary>The trees whose git directories the tool laid in this process (<see cref="IGitClient.Laid"/>), as they are keyed.</summary>
    private readonly ConcurrentDictionary<string, bool> _laid = new(PathCase.Comparer);

    /// <summary>Notes that the tool laid the git directory of the tree at <paramref name="tree"/> just now (<see cref="IGitClient.Laid"/>), and records the tree for every later process (<see cref="MadeTrees"/>).</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    /// <param name="lender">The git directory of the repository whose objects it borrows, whole.</param>
    /// <returns>Whether it is recorded: not by a process inside an isolation of the tool's (<see cref="Inside"/>), which may not write there, and whose trees that isolation holds.</returns>
    /// <exception cref="HarnessException">It could not be recorded.</exception>
    internal bool Lay(string tree, string lender)
    {
        if (!Inside)
        {
            Records?.Made?.Add(tree, lender);
        }

        _laid[Key(tree)] = true;

        return !Inside;
    }

    /// <summary>Forgets the tree at <paramref name="tree"/>, which is gone (<see cref="IGitClient.TakenAway"/>).</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    internal void TakenAway(string tree)
    {
        _ = _laid.TryRemove(Key(tree), out _);

        if (!Inside)
        {
            Records?.Made?.Remove(tree);
        }
    }

    /// <summary>Notes that the deletion of the tree at <paramref name="tree"/> begins (<see cref="MadeTrees.DeletionBegins"/>).</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    /// <param name="main">The main checkout it is a tree of.</param>
    /// <param name="address">Its address there.</param>
    /// <returns>Whether it is noted: not by a process inside an isolation of the tool's, nor where no record is kept or nothing tells the directory.</returns>
    /// <exception cref="HarnessException">It could not be.</exception>
    internal bool DeletionBegins(string tree, string main, string address) => !Inside && Records?.Made?.DeletionBegins(tree, main, address) == true;

    /// <summary>Whether the deletion of the tree at <paramref name="tree"/> began and was not finished (<see cref="MadeTrees.DeletionBegan"/>).</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    /// <param name="main">The main checkout.</param>
    /// <param name="address">Its address there.</param>
    internal bool DeletionBegan(string tree, string main, string address) => !Inside && Records?.Made?.DeletionBegan(tree, main, address) == true;

    /// <summary>The git directory whose objects the tree at <paramref name="tree"/> borrows, where the tool's own record names it as one it made (<see cref="MadeTrees.LenderOf"/>); null where it does not.</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    internal string? LenderOf(string tree) => Records?.Made?.LenderOf(tree);

    /// <summary>The git directories whose objects a tree pinned here borrows though no launch pinned their repository (<see cref="PinLeft"/>): a mirror's alternates may name them, and no git is met by them.</summary>
    private readonly ConcurrentDictionary<string, bool> _lenders = new(PathCase.Comparer);

    /// <summary>
    /// Pins the tree at <paramref name="tree"/>, one the tool made and work of a process that ended ran in, as a launch of this process that writes it and its git
    /// directory would, but that nothing runs: its gits go over its mirror, which borrows the objects of <paramref name="lender"/>.
    /// </summary>
    /// <param name="tree">The tree's root, absolute.</param>
    /// <param name="lender">The git directory of the repository whose objects it borrows, whole; empty where none is known.</param>
    /// <exception cref="HarnessException">The place of the mirrors' locks could not be made.</exception>
    internal void PinLeft(string tree, string lender)
    {
        Records?.MakeLocks();

        if (lender.Length > 0)
        {
            _lenders[Key(lender)] = true;
        }

        var gitDirectory = Path.Combine(tree, ".git");
        Pin(tree, gitDirectory, gitDirectory, written: [tree], writesGitDirectory: true);
    }

    /// <summary>Whether the tool laid the git directory of the tree at <paramref name="tree"/> in this process: what a launch of this process ran there since, its pin says.</summary>
    /// <param name="tree">The tree's root, absolute.</param>
    internal bool LaidHere(string tree) => _laid.ContainsKey(Key(tree));

    /// <summary>The pin of the tree whose root is <paramref name="directory"/>; null where none is pinned there.</summary>
    /// <param name="directory">The directory git is run in.</param>
    public GitDirectoryPin? Of(string directory)
        => string.IsNullOrWhiteSpace(directory) || !Pinned().TryGetValue(Key(directory), out var pin) || pin.Held ? null : Recorded(pin);

    /// <summary>
    /// What a question in <paramref name="directory"/> meets of the pinned trees: the pin of the tree whose root it is, or,
    /// where it is below one, of the deepest such - unless a <c>.git</c> stands in <paramref name="directory"/> or in a
    /// directory below that tree on the way to it, which git asked there would find first, the deepest of them. Each is read
    /// by the tool, through handles from the tree's root, never through a link and never waiting on what is no regular file
    /// (<see cref="IFileSystem.Hold"/>), and judged against the pin in force where it stands (<see cref="Judged"/>): a file
    /// that names, as git reads one (<see cref="GitFile.Followed"/>), a git directory the isolation seals with the pinned
    /// ones - a submodule's, strictly inside the modules directory of the pinned git directory or of its common one, or a
    /// linked worktree's of the pinned repository, in its common directory's record of its worktrees - is a tree of its
    /// own, pinned there to that git directory (<see cref="GitPinnedAt.Pin"/>), and a <c>.git</c> deeper still is judged
    /// against it; a git directory of its own - a repository of its own, as an orchestrator's agent's is, made by the tool
    /// below the main checkout, or one the work made - is the work's to write, so a tree of its own pinned with its git
    /// directory mirrored as one the work writes (<see cref="GitDirectoryPin.GitMirrored"/>): asked over a mirror of its own,
    /// that git directory's configuration made by the tool, never as it stands, and a submodule's of such a repository, by
    /// its <c>.git</c> file, the same; and any other - a link, a file that names a git
    /// directory elsewhere, one larger than git reads, one that cannot be read, a linked worktree's of a repository whose git
    /// directory is mirrored - is none the tool made or pinned, the work's, where no git of the tool's runs, a question, a
    /// writer or a verb that opens no name of the work tree, which git there would run with what that <c>.git</c> leads to
    /// (<see cref="GitPinnedAt.Refused"/>). Neither where no pinned tree is there, or the isolation this process runs in holds it (<see cref="Holds"/>).
    /// </summary>
    /// <param name="directory">The directory the question is asked in.</param>
    /// <param name="fileSystem">Holds the directories on the way, and reads a <c>.git</c> file met there.</param>
    public GitPinnedAt Above(string directory, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (string.IsNullOrWhiteSpace(directory))
        {
            return default;
        }

        var key = Key(directory);
        var pinned = Pinned();

        if (pinned.TryGetValue(key, out var exact))
        {
            return exact.Held ? default : new GitPinnedAt(Recorded(exact), null);
        }

        if (Deepest(pinned, key) is not { Held: false } below)
        {
            return default;
        }

        // A submodule's git directory itself, which no .git leads to from there: a repository with no work tree, as a git that
        // asks of it alone runs in it (GitClient.RunInRepositoryAsync). One inside a submodule's own is judged by the pin of that
        // submodule where one is pinned by itself, as Seals judges it: a git directory the one names is never one the other refuses.
        if (InModules(below, key) && ModulesPin(key) is { } holds)
        {
            return Alone(holds, key);
        }

        // One of a repository met on the way, which no launch pinned - an agent's whose work ran without the isolation - the same.
        var met = Between(Recorded(below), key, fileSystem);

        return met.Pin is { } own && InModules(own, key) ? Alone(own, key) : met;
    }

    /// <summary>The submodule's git directory <paramref name="key"/> of the repository <paramref name="of"/> pins, as a tree of its own: its git directory mirrored where that one's is.</summary>
    private static GitPinnedAt Alone(GitDirectoryPin of, string key)
        => new(new GitDirectoryPin(key, key, key) { Hidden = of.Hidden, Written = of.Written, GitMirrored = of.GitMirrored, From = of.From ?? of }, null);

    /// <summary>
    /// <paramref name="pin"/> with its git directory mirrored as one the work writes where this process's launches pinned it
    /// so, or where the launches of every process's do not all seal it (<see cref="GitWorkRecords.Seals"/>); as pinned where
    /// no record is kept.
    /// </summary>
    private GitDirectoryPin Recorded(GitDirectoryPin pin)
        => pin.GitMirrored || Records is not { } kept || kept.Seals(pin.CommonDirectory) ? pin : pin with { GitMirrored = true };

    /// <summary>
    /// Whether <paramref name="directory"/> is a pinned tree's root or a directory below one, by what the paths say alone:
    /// where a git of the tool's meets a tree an isolated agent works over. Not one the isolation this process runs in was made over (<see cref="Holds"/>).
    /// </summary>
    /// <param name="directory">The directory git is run in.</param>
    public bool Covers(string directory)
        => !string.IsNullOrWhiteSpace(directory) && Innermost(Pinned(), Key(directory)) is { Held: false };

    /// <summary>The root of the pinned tree <paramref name="directory"/> is in, the innermost, where <see cref="Covers"/> says it is in one; null otherwise.</summary>
    /// <param name="directory">A directory, whole.</param>
    internal string? TreeOver(string directory)
        => !string.IsNullOrWhiteSpace(directory) && Innermost(Pinned(), Key(directory)) is { Held: false } pin ? pin.Tree : null;

    /// <summary>
    /// Whether <paramref name="place"/> is in a tree the isolation this process runs in was made over, or in a git directory of one, by what the paths say
    /// alone: a git of the tool's there runs over it as it stands, as the work's own git does, for that isolation holds the one as it holds the other. A tree another launch
    /// pins inside it is that launch's; where another pins the same tree, it is held here all the same.
    /// </summary>
    /// <param name="place">A directory a git runs in, or one its options name.</param>
    public bool Holds(string place)
        => _held.Count > 0 && !string.IsNullOrWhiteSpace(place) && Key(place) is var key && Pinned() is var pinned
            && (GitHolding(pinned, key) ?? Innermost(pinned, key)) is { Held: true };

    /// <summary>The pin whose git directory, its own or its common one, <paramref name="key"/> is or is in, the deepest such, one held here before another of the same; null where none.</summary>
    private static GitDirectoryPin? GitHolding(IReadOnlyDictionary<string, GitDirectoryPin> pinned, string key)
        => pinned.Values
            .SelectMany(pin => new[] { (Pin: pin, Directory: pin.GitDirectory), (Pin: pin, Directory: pin.CommonDirectory) })
            .Where(one => AtOrBelow(one.Directory, key))
            .OrderByDescending(one => (Key(one.Directory).Length, one.Pin.Held))
            .Select(one => one.Pin)
            .FirstOrDefault();

    /// <summary>The pinned tree <paramref name="key"/> is the root of, or else the deepest it is below; null where none.</summary>
    private static GitDirectoryPin? Innermost(IReadOnlyDictionary<string, GitDirectoryPin> pinned, string key)
        => pinned.TryGetValue(key, out var exact) ? exact : Deepest(pinned, key);

    /// <summary>
    /// Whether <paramref name="place"/> is a pinned tree's root or below one, or a pinned git directory - the tree's own or
    /// its common one - or below one, by what the paths say alone, weighed as a check that refuses weighs a path
    /// (<see cref="RefusingPlaces"/>), in any letter case or Unicode form and by both names macOS gives what is on its data
    /// volume: a place a git of the tool's never names itself
    /// (<c>--git-dir</c>, <c>--work-tree</c>, <c>-C</c>), as git would open it as it stands - the work's to write -
    /// rather than over the mirror the tool gives it (<see cref="GitMirrors.MeetAsync"/>).
    /// </summary>
    /// <param name="place">A directory a git's own option names.</param>
    public bool Reaches(string place)
    {
        if (string.IsNullOrWhiteSpace(place) || Holds(place))
        {
            return false;
        }

        var pinned = Pinned().Values.Where(pin => !pin.Held).SelectMany(pin => new[] { pin.Tree, pin.GitDirectory, pin.CommonDirectory });

        return RefusingPlaces.Of(pinned.Select(one => Key(one))).Holding(Key(place)) is not null;
    }

    /// <summary>
    /// The root of the pinned tree whose git directory - its own or its common one - <paramref name="place"/> is or is below,
    /// by what the paths say alone, the deepest git directory where several hold it; null where none does: the repository
    /// whose objects a store of a question's own reads beside its own (<see cref="GitMirrors.MeetAsync"/>).
    /// </summary>
    /// <param name="place">A directory of objects git is given.</param>
    public string? TreeHolding(string place)
    {
        if (string.IsNullOrWhiteSpace(place))
        {
            return null;
        }

        var key = Key(place);
        string? tree = null;
        var deepest = -1;

        foreach (var pin in Pinned().Values.Where(pin => !pin.Held))
        {
            foreach (var directory in (ReadOnlySpan<string>)[pin.GitDirectory, pin.CommonDirectory])
            {
                if (AtOrBelow(directory, key) && Key(directory).Length > deepest)
                {
                    (tree, deepest) = (pin.Tree, Key(directory).Length);
                }
            }
        }

        return tree;
    }

    /// <summary>
    /// What the work of every live launch writes as it stands now (<see cref="WrittenPlaces"/>), weighed as a check that
    /// refuses weighs a path (<see cref="WorkWritten"/>): a place asked of it both as spelt and whole as the system names it,
    /// every link on the way followed (<see cref="GitWorkRecords.Whole"/>) - as each launch names the places its work writes -
    /// so a place reached through a link, a home reached through one, is the place it is
    /// (<see cref="Writing"/>, <see cref="WorkWrites"/>); a directory a walk looks a name up in as the walk reached
    /// it, which no link on the way leads to.
    /// </summary>
    internal WorkWritten Written() => new(WrittenPlaces(), Records is { } kept ? place => kept.Whole(Key(place)) : null);

    /// <summary>
    /// Whether any live launch's work - of this process's or of any other's - may write <paramref name="directory"/>, whole:
    /// where a place it writes holds it, in any letter case or Unicode form (<see cref="Writing"/>), or where a launch's work writes every place, as one
    /// without the isolation does, or where where a place it writes leads cannot be told: written, the answer that refuses
    /// (<see cref="WorkWritten.Holds(string)"/>). The one answer to "does the work write here" that every reader asks - an alternate of a
    /// mirror, an include of a configuration (<see cref="FileSystem.TreeMirror"/>), the guard on the work's repositories - so
    /// none answers it from one launch's pin alone.
    /// </summary>
    /// <param name="directory">A directory, whole.</param>
    public bool WorkWrites(string directory) => Writing(directory).Writes;

    /// <summary>
    /// <see cref="WorkWrites"/> with its cause (<see cref="WorkWritten.Told"/>): written, with the place a launch's work writes
    /// that holds it, the innermost - weighed as <see cref="Written"/> weighs a path, as spelt and whole as the system names
    /// it, in any letter case or Unicode form, by both names macOS gives what is on its data volume - or with none, where a
    /// launch names none of what its work writes and so every place is taken for one it writes; not written; or - where where
    /// <paramref name="directory"/> leads cannot be told - written, the answer that refuses, with why, so what a refusal built
    /// on it says is the cause that held. A repository a git finds or is named where it is written that no pinned tree covers
    /// (<see cref="Covers"/>) is the work's own - one it may make at any time, its configuration and hooks its to write - which
    /// no git of the tool's runs in, where a place named holds it or that cannot be told (<see cref="GitMirrors.InTheWorks"/>).
    /// </summary>
    /// <param name="directory">A directory, whole: one a git of the tool's starts in, or one its own options name.</param>
    public WrittenAnswer Writing(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return Written().Told(directory);
    }

    /// <summary>
    /// The hold of other processes' launches on <paramref name="places"/>, where a git refused at one of them would not be
    /// were this process's launches the only ones: what the pins and the records say of a place - the tree it is met in,
    /// whether that one's git directory is the work's, whether the work may write it - is asked with every process's and with
    /// this one's alone, and any that says otherwise is theirs. Null where the refusal stands on this process's own launches,
    /// whose pins last as long as it does, or where that cannot be told.
    /// </summary>
    /// <param name="places">Where git was to run, and each place its options name, whole.</param>
    /// <param name="fileSystem">Reads what stands on the way.</param>
    internal LaunchHold? HeldByOthers(IReadOnlyList<string> places, IFileSystem fileSystem)
    {
        if (Records is not { } records)
        {
            return null;
        }

        try
        {
            if (records.HoldOf(places) is not { } hold)
            {
                return null;
            }

            var alone = new GitDirectoryPins(records.OfThisProcess(), _held);

            foreach (var (tree, pin) in _pins)
            {
                alone._pins[tree] = pin;
            }

            return places.Any(place => Said(this, place) != Said(alone, place)) ? hold : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return null;
        }

        (string? Tree, bool Mirrored, bool Refused, bool Written) Said(GitDirectoryPins pins, string place)
            => pins.Above(place, fileSystem) is var at ? (at.Pin?.Tree, at.Pin?.GitMirrored is true, at.Refused is not null, pins.WorkWrites(place)) : default;
    }

    /// <summary>
    /// <see cref="WorkWrites"/> as <paramref name="pins"/> answer it, where a reader is given any: none known where it is
    /// given none - a reader made with no launch's pins, as a test or another composition makes one.
    /// </summary>
    /// <param name="pins">The pins; null where none are given.</param>
    /// <param name="directory">A directory, whole.</param>
    public static bool WorkWritesOf(GitDirectoryPins? pins, string directory) => pins is not null && pins.WorkWrites(directory);

    /// <summary>
    /// What the work of each live launch writes, as each says it: every pin's of this process's (<see cref="GitDirectoryPin.Written"/>),
    /// every pin of another process's live launches - those of a tree this process pins too among them, which keep what their
    /// work writes though this process's own pin of the tree is the one met (<see cref="Pinned"/>) - and every live record's
    /// (<see cref="GitWorkRecords.Writes"/>). A list of whole places, or null where every place is taken for one the work
    /// writes. Linear in the pins and the records; the records read once for each change of them.
    /// </summary>
    private IEnumerable<IReadOnlyList<string>?> WrittenPlaces()
    {
        foreach (var pin in _pins.Values)
        {
            yield return pin.Written;
        }

        if (Records is not { } records)
        {
            yield break;
        }

        foreach (var pin in records.Pinned())
        {
            yield return pin.Written;
        }

        foreach (var writes in records.Writes())
        {
            yield return writes;
        }
    }

    /// <summary>
    /// Whether the path <paramref name="key"/> is <paramref name="directory"/> or below it, both as <see cref="Key"/> spells
    /// them, compared as the system compares names where it chooses among places (<see cref="PathCase.Compared"/>);
    /// a check that refuses weighs both as the one owner of that weighs a path instead (<see cref="RefusingPlaces"/>).
    /// </summary>
    private static bool AtOrBelow(string directory, string key)
        => Key(directory) is var root && (string.Equals(root, key, PathCase.Compared) || key.StartsWith(root + Path.DirectorySeparatorChar, PathCase.Compared));

    /// <summary>
    /// Whether <paramref name="gitDirectory"/> is a submodule's git directory strictly inside the modules directory of a
    /// pinned git directory or of its common one (<see cref="InModules"/>), by what the paths say alone: one the isolation
    /// seals with the pinned ones, which the work never writes, and so one a git of the tool's may name itself
    /// (<c>--git-dir</c>) and ask as it stands - as the deletion of a worktree asks each submodule's repository whether it
    /// holds work found nowhere else. Not one of a repository whose git directory the work writes, for whether every launch
    /// over it sealed that one's modules is not known (<see cref="Mirrors"/>).
    /// </summary>
    /// <param name="gitDirectory">A git directory a git's own option names.</param>
    public bool Seals(string gitDirectory) => ModulesPin(gitDirectory) is { GitMirrored: false };

    /// <summary>
    /// Whether <paramref name="gitDirectory"/> is a submodule's, as <see cref="Seals"/> tells one, of a repository whose git
    /// directory the work writes: asked in that directory, over a mirror of it, and never named to a git. The repository need
    /// not be pinned itself: one that stands below a pinned tree, as an agent's does whose work ran without the isolation, is met
    /// there as a git started in it meets it (<see cref="Above"/>).
    /// </summary>
    /// <param name="gitDirectory">A git directory, whole.</param>
    /// <param name="fileSystem">Holds the directories on the way to it.</param>
    public bool Mirrors(string gitDirectory, IFileSystem fileSystem)
        => Above(gitDirectory, fileSystem).Pin is { GitMirrored: true } pin && string.Equals(pin.GitDirectory, Key(gitDirectory), PathCase.Compared) && string.Equals(pin.Tree, pin.GitDirectory, PathCase.Compared);

    /// <summary>The <c>.git</c> files of the linked worktrees git listed of a repository before any work of this process's wrote its git directory, by its common directory.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _linked = new(PathCase.Comparer);

    /// <summary>
    /// Keeps <paramref name="gitFiles"/>, the <c>.git</c> files of the linked worktrees git listed of the repository of
    /// <paramref name="commonDirectory"/> while no work wrote it, with those kept of it before: for a launch over it once a work
    /// does (<see cref="LinkedOf"/>).
    /// </summary>
    internal void KeepLinked(string commonDirectory, IEnumerable<string> gitFiles)
        => _linked.AddOrUpdate(Key(commonDirectory), _ => [.. gitFiles], (_, was) => [.. was.Union(gitFiles, PathCase.Comparer)]);

    /// <summary>What <see cref="KeepLinked"/> kept of the repository of <paramref name="commonDirectory"/>; none where it kept nothing.</summary>
    internal IReadOnlyList<string> LinkedOf(string commonDirectory) => _linked.GetValueOrDefault(Key(commonDirectory)) ?? [];

    /// <summary>The checkouts of other repositories git listed in a tree before any work of this process's wrote it, by the tree: each with the git directory its <c>.git</c> file named.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _others = new(PathCase.Comparer);

    /// <summary>
    /// Keeps <paramref name="others"/>, the checkouts of other repositories that stood in <paramref name="tree"/> before the first
    /// work of this process's over it (<see cref="OtherCheckouts"/>): what stands there since may be the work's. The first kept stays.
    /// </summary>
    internal void KeepOthers(string tree, IReadOnlyDictionary<string, string> others) => _ = _others.TryAdd(Key(tree), others);

    /// <summary>What <see cref="KeepOthers"/> kept of <paramref name="tree"/>; null where it kept nothing yet.</summary>
    internal IReadOnlyDictionary<string, string>? OthersOf(string tree) => _others.GetValueOrDefault(Key(tree));

    /// <summary>What the work of each launch of this process that has not ended writes, by a number of its own.</summary>
    private readonly Dictionary<long, IReadOnlyList<string>> _working = [];

    /// <summary>What the work of each launch writes, once as it began and once as it ended, in that order.</summary>
    private readonly List<IReadOnlyList<string>> _changes = [];

    /// <summary>For each tree asked of, how many of <see cref="_changes"/> were weighed for it, and the last that writes in it, counted from one.</summary>
    private readonly Dictionary<string, (int Weighed, int Last)> _weighed = new(PathCase.Comparer);

    /// <summary>
    /// Takes up that work which writes <paramref name="places"/> begins now, and gives back what says that it has ended: until then a
    /// tree it writes is never settled (<see cref="Settled"/>).
    /// </summary>
    internal Action Working(IReadOnlyList<string> places)
    {
        IReadOnlyList<string> keys = [.. places.Select(Key)];
        int number;

        lock (_changes)
        {
            _changes.Add(keys);
            number = _changes.Count;
            _working[number] = keys;
        }

        return () =>
        {
            lock (_changes)
            {
                if (_working.Remove(number))
                {
                    _changes.Add(keys);
                }
            }
        };
    }

    /// <summary>
    /// Which work of this process last began or ended that writes in <paramref name="tree"/>, where none goes on there now, in this
    /// process or another: what was read of the tree at one answer stands while the answer does. Null where some goes on, or may.
    /// Each launch is weighed once for each tree; another process's, whose records go with it, by the file of them, which each writes anew.
    /// </summary>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="apart">Trees below it whose work is weighed apart.</param>
    internal SettledWork? Settled(string tree, IReadOnlySet<string> apart)
    {
        var key = Key(tree);
        var records = Records?.Standing();

        if (Records is { } kept && (kept.OutsideProcesses().Count > 0 || kept.Pinned().Any(pin => pin.Written is not { } writes || Reaches(writes.Select(Key)))))
        {
            return null;
        }

        lock (_changes)
        {
            var (weighed, last) = _weighed.GetValueOrDefault(key);

            for (; weighed < _changes.Count; weighed++)
            {
                last = Reaches(_changes[weighed]) ? weighed + 1 : last;
            }

            _weighed[key] = (weighed, last);

            return _working.Values.Any(Reaches) ? null : new SettledWork(last, records);
        }

        bool Reaches(IEnumerable<string> places) => places.Any(place =>
            AtOrBelow(place, key) || (AtOrBelow(key, place) && !apart.Any(other => AtOrBelow(other, place))));
    }

    /// <summary>The trees pinned below <paramref name="tree"/>, each by its whole path.</summary>
    internal IReadOnlySet<string> Below(string tree)
        => Pinned().Keys.Where(other => PathContainment.IsBelow(Key(tree), other, PathCase.Compared)).ToHashSet(PathCase.Comparer);

    /// <summary>The processes that still run and whose work ran without the isolation, this one among them (<see cref="GitWorkRecords.OutsideProcesses"/>).</summary>
    internal IReadOnlyList<int> OutsideProcesses => Records?.OutsideProcesses() ?? [];

    /// <summary>
    /// Whether the tree whose root is <paramref name="directory"/> is pinned with a git directory no launch's work writes, and
    /// is mirrored as one it writes only for work that ran without the isolation (<see cref="GitWorkRecords.UnsealedByWorkOutsideAlone"/>).
    /// </summary>
    /// <param name="directory">The directory git is run in.</param>
    public bool MirroredForWorkOutsideAlone(string directory)
        => !string.IsNullOrWhiteSpace(directory) && Pinned().TryGetValue(Key(directory), out var pin) && pin is { GitMirrored: false, Held: false }
            && Records is { } kept && kept.UnsealedByWorkOutsideAlone(pin.CommonDirectory);

    /// <summary>
    /// The main checkout of the repository of the tree at <paramref name="tree"/>, where that is pinned and the work writes its git
    /// directory, whose worktrees no git lists: the pinned tree the repository's git directory is the own one of
    /// (<see cref="CheckoutOf"/>). Null where git is to be asked: no such tree is pinned, or its main checkout is not.
    /// </summary>
    /// <param name="tree">The tree's root, whole.</param>
    internal (string Checkout, string CommonDirectory)? MainOfWritten(string tree)
        => Of(tree) is { GitMirrored: true } pin && CheckoutOf(pin.CommonDirectory) is { } checkout ? (checkout, pin.CommonDirectory) : null;

    /// <summary>
    /// The pinned tree whose own git directory, and the one its repository's worktrees share, <paramref name="gitDirectory"/> is:
    /// the main checkout of that repository, as git named the one for the other before the launch. Null where none is pinned to it.
    /// </summary>
    /// <param name="gitDirectory">A git directory, whole.</param>
    public string? CheckoutOf(string gitDirectory)
    {
        if (string.IsNullOrWhiteSpace(gitDirectory))
        {
            return null;
        }

        var key = Key(gitDirectory);

        return Pinned().Values
            .Where(pin => !pin.Held && string.Equals(Key(pin.GitDirectory), key, PathCase.Compared) && string.Equals(Key(pin.CommonDirectory), key, PathCase.Compared))
            .Select(pin => pin.Tree)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>
    /// The tree whose own <c>.git</c> <paramref name="gitFile"/> is, where a git asked in that tree meets it as one pinned, or
    /// as one judged below a pinned one (<see cref="Above"/>): asked there, and its <c>.git</c> never named to a git. Null where
    /// it is no <c>.git</c>, no pinned tree is there, or the <c>.git</c> is one the tool neither made nor pinned.
    /// </summary>
    /// <param name="gitFile">The path, whole.</param>
    /// <param name="fileSystem">Holds the directories on the way to it.</param>
    public string? TreeOf(string gitFile, IFileSystem fileSystem)
        => string.Equals(Path.GetFileName(gitFile), GitFile.Name, PathCase.Compared) && Path.GetDirectoryName(gitFile) is { } tree
            && Above(tree, fileSystem).Pin is { } pin && string.Equals(pin.Tree, Key(tree), PathCase.Compared)
                ? tree
                : null;

    /// <summary>The pin, as every process's launches record it, that keeps <paramref name="gitDirectory"/> in its modules directory, the deepest; null where none does.</summary>
    private GitDirectoryPin? ModulesPin(string gitDirectory)
        => !string.IsNullOrWhiteSpace(gitDirectory) && Key(gitDirectory) is var key
            && Pinned().Values
                .Where(pin => !pin.Held)
                .Select(pin => (Pin: pin, Holds: ModulesOf(pin).Where(modules => PathContainment.IsBelow(modules, key, PathCase.Compared)).Select(modules => modules.Length).DefaultIfEmpty(0).Max()))
                .Where(one => one.Holds > 0)
                .OrderByDescending(one => (one.Holds, one.Pin.GitMirrored))
                .Select(one => one.Pin)
                .FirstOrDefault() is { } pin
                ? Recorded(pin)
                : null;

    /// <summary>
    /// Whether <paramref name="whole"/> is strictly inside the modules directory of <paramref name="pin"/>'s git directory
    /// or of its common one, where a submodule's git directory is kept: the one rule of it, for a <c>.git</c> file met below a
    /// tree (<see cref="Judged"/>) and for a git directory named itself (<see cref="Seals"/>).
    /// </summary>
    private static bool InModules(GitDirectoryPin pin, string whole)
        => ModulesOf(pin).Any(modules => PathContainment.IsBelow(modules, whole, PathCase.Compared));

    /// <summary>The modules directories of <paramref name="pin"/>: its git directory's, and its common one's.</summary>
    private static string[] ModulesOf(GitDirectoryPin pin) => [Path.Join(pin.GitDirectory, Modules), Path.Join(pin.CommonDirectory, Modules)];

    /// <summary>The deepest tree of <paramref name="pinned"/> <paramref name="key"/> is below, by what the paths say alone; null where none.</summary>
    private static GitDirectoryPin? Deepest(IReadOnlyDictionary<string, GitDirectoryPin> pinned, string key)
    {
        GitDirectoryPin? below = null;

        foreach (var pin in pinned.Values)
        {
            if (key.StartsWith(pin.Tree + Path.DirectorySeparatorChar, PathCase.Compared)
                && (below is null || pin.Tree.Length > below.Tree.Length))
            {
                below = pin;
            }
        }

        return below;
    }

    /// <summary>
    /// What a question in <paramref name="key"/>, below <paramref name="pin"/>'s tree, meets: each directory on the way held
    /// from the tree's root by its handle, and each <c>.git</c> met judged against the pin in force where it stands
    /// (<see cref="Judged"/>): a repository of its own's pin, its git directory mirrored, among them; once a <c>.git</c> is
    /// refused, none deeper is judged, and the refusal stands.
    /// </summary>
    private GitPinnedAt Between(GitDirectoryPin pin, string key, IFileSystem fileSystem)
    {
        var met = new GitPinnedAt(pin, null);
        var at = pin.Tree;
        HeldDirectory? held = null;

        try
        {
            held = fileSystem.Hold(pin.Tree, pin.Tree, make: false);

            foreach (var name in key[(pin.Tree.Length + 1)..].Split(Path.DirectorySeparatorChar))
            {
                var next = held.Below(name, make: false);
                held.Dispose();
                held = next;
                at = Path.Join(at, name);

                if (met.Pin is { } inForce && held.KindOf(GitFile.Name) is not PathKind.None)
                {
                    met = Judged(inForce, held, at);
                    met = met.Pin is { } judged ? met with { Pin = Recorded(judged) } : met;
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Refusing(at, $"what stands on the way to '{key}' could not be told: {ex.Message.TrimEnd('.')}");
        }
        finally
        {
            held?.Dispose();
        }

        return met;
    }

    /// <summary>
    /// The <c>.git</c> of <paramref name="held"/>, at <paramref name="at"/>, judged against <paramref name="pin"/>: a file
    /// that names a git directory strictly inside a modules directory of the pin's is a submodule's tree, pinned to that git
    /// directory, its own common one; one that names a git directory in the pin's common directory's record of its
    /// worktrees, one level down, is a linked worktree's of the pinned repository, pinned to it and the pin's common
    /// directory; a git directory of its own is a repository of its own, pinned to it with that git directory mirrored -
    /// each with the pin's hidden places and the launch's tree it is met below (<see cref="GitDirectoryPin.From"/>); a
    /// submodule's of a repository whose git directory is mirrored is mirrored with it, asked over a mirror of its own with
    /// a configuration the tool made, as whether every launch sealed it is not known; such a repository's linked worktree,
    /// and anything else, is refused.
    /// </summary>
    /// <exception cref="IOException">It could not be read, or is no regular file.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    private static GitPinnedAt Judged(GitDirectoryPin pin, HeldDirectory held, string at)
    {
        var from = pin.From ?? pin;

        switch (held.KindOf(GitFile.Name))
        {
            case PathKind.Directory:
                // A repository of its own: its git directory is the work's to write, so the mirror holds it, made safe.
                var own = Path.Join(at, GitFile.Name);
                return new GitPinnedAt(new GitDirectoryPin(at, own, own) { Hidden = pin.Hidden, Written = pin.Written, GitMirrored = true, From = from }, null);
            case PathKind.Link:
                return Refusing(at, "a .git that is a link");
        }

        using var content = new MemoryStream();

        using (var read = held.OpenRead(GitFile.Name))
        {
            var chunk = new byte[4096];
            int got;

            while ((got = read.Read(chunk)) > 0)
            {
                content.Write(chunk, 0, got);

                if (content.Length > GitFile.Largest)
                {
                    return Refusing(at, "a .git file larger than git reads");
                }
            }
        }

        if (GitFile.Followed(content.GetBuffer().AsSpan(0, (int)content.Length)) is not { } spelled
            || Execution.SpeltPath.Whole(spelled, at) is not { } whole)
        {
            return Refusing(at, "a .git file that names no git directory");
        }

        if (InModules(pin, whole))
        {
            return new GitPinnedAt(new GitDirectoryPin(at, whole, whole) { Hidden = pin.Hidden, Written = pin.Written, GitMirrored = pin.GitMirrored, From = from }, null);
        }

        if (pin.GitMirrored)
        {
            return Refusing(at, "a .git file below a repository of its own that names no submodule's git directory of that one's, whose linked worktrees the tool mirrors none of");
        }

        var worktrees = Path.Join(pin.CommonDirectory, Worktrees);

        if (PathContainment.IsBelow(worktrees, whole, PathCase.Compared)
            && string.Equals(Path.GetDirectoryName(whole), worktrees, PathCase.Compared))
        {
            return new GitPinnedAt(new GitDirectoryPin(at, whole, pin.CommonDirectory) { Hidden = pin.Hidden, Written = pin.Written, From = from }, null);
        }

        return Refusing(at, $"a .git file that names '{whole}', no submodule's or linked worktree's git directory of the tree's");
    }

    /// <summary>The directory a git directory keeps its submodules' git directories in.</summary>
    private const string Modules = "modules";

    /// <summary>The directory a common directory keeps the git directories of its linked worktrees in.</summary>
    private const string Worktrees = "worktrees";

    /// <summary>A git of the tool's at <paramref name="at"/> refused for <paramref name="why"/>, said whole.</summary>
    private static GitPinnedAt Refusing(string at, string why)
        => new(null, $"a .git stands at '{at}' that the tool neither made nor pinned ({why}): it is the work's, and no git of the tool's runs where it leads");

    /// <summary>
    /// The object directories of the repositories pinned, and of those a tree pinned here borrows from (<see cref="PinLeft"/>), each its common directory's, once however many pins name it -
    /// spelt as the least of their spellings, ordinal, and in that order - with whether any live launch's work may write it, judged of it alone
    /// whichever pins name it: a git directory the work's holding it (<see cref="GitDirectoryPin.GitMirrored"/>, as every
    /// process's launches record it), or a place the work writes holding it (<see cref="WorkWrites"/>); and the place it is
    /// held from, the nearest to it the work cannot replace (<see cref="AnchorOf"/>): what a mirrored git directory's
    /// alternates may name (<see cref="FileSystem.TreeMirror"/>) - as named where no live launch's work writes it, else the
    /// mirror's own of it. Each store judged in time linear in the places written and the git directories the work's, at
    /// each directory its path climbs. The person's is the file a store names others by where every pin of its repository says so
    /// (<see cref="GitObjectStore.AlternatesSealed"/>).
    /// </summary>
    internal IReadOnlyList<GitObjectStore> ObjectStores
    {
        get
        {
            var pins = Pinned().Values.Select(Recorded).ToList();
            var writes = WritesIn(pins);
            var unsealed = pins.Where(pin => !pin.AlternatesSealed).Select(pin => Key(pin.CommonDirectory)).ToHashSet(PathCase.Comparer);
            var sealing = pins.Where(pin => pin.AlternatesSealed).Select(pin => Key(pin.CommonDirectory)).Where(common => !unsealed.Contains(common)).ToHashSet(PathCase.Comparer);

            return [.. pins.Select(pin => pin.CommonDirectory).Concat(_lenders.Keys)
                .Select(common => Path.Join(common, "objects"))
                .GroupBy(objects => objects, PathCase.Comparer)
                .Select(one => one.Min(StringComparer.Ordinal)!)
                .Order(StringComparer.Ordinal)
                .Select(objects => new GitObjectStore(objects, AnchorOf(objects, writes), writes(objects)) { AlternatesSealed = sealing.Contains(Path.GetDirectoryName(Key(objects))!) })];
        }
    }

    /// <summary>Whether the work may write in a directory, whole: a place it writes holding it, or a git directory of its own among those of <paramref name="pins"/>, each as every process's launches record it.</summary>
    private Func<string, bool> WritesIn(IEnumerable<GitDirectoryPin> pins)
    {
        var mirrored = RefusingPlaces.Of(pins.Where(pin => pin.GitMirrored).SelectMany(pin => new[] { Key(pin.GitDirectory), Key(pin.CommonDirectory) }));

        return directory => WorkWrites(directory) || mirrored.Holding(Key(directory)) is not null;
    }

    /// <summary>
    /// The object directory <paramref name="objects"/> where it is a submodule's of a pinned repository - the <c>objects</c> of
    /// a git directory strictly inside a pinned one's modules directory, at any depth (<see cref="InModules"/>), by what the
    /// paths say alone - judged as every store is (<see cref="ObjectStores"/>); null where it is none: what an agent's
    /// submodule borrows, the main checkout's of the same name, and nothing else an alternates file may come to name.
    /// </summary>
    /// <param name="objects">An object directory, whole.</param>
    internal GitObjectStore? SubmoduleStoreOf(string objects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objects);

        var key = Key(objects);

        if (Path.GetFileName(key) != "objects" || Path.GetDirectoryName(key) is not { } gitDirectory
            || (ModulesPin(gitDirectory) is null && !_lenders.Keys.Any(lender => PathContainment.IsBelow(Path.Join(lender, Modules), gitDirectory, PathCase.Compared))))
        {
            return null;
        }

        var writes = WritesIn(Pinned().Values.Select(Recorded));

        return new GitObjectStore(key, AnchorOf(key, writes), writes(key));
    }

    /// <summary>
    /// The place <paramref name="objects"/> is held from: the nearest to it whose own entry the work cannot replace - itself
    /// where the work may write none of the directory it stands in, else the highest of the directories at or above it each
    /// standing in one the work may write: the tree of a repository the work writes, whichever pin names its objects, and
    /// the store itself where the work writes none of it. Below it every name is held by its handle, never through a link
    /// (<see cref="FileSystem.TreeMirror"/>), so a link the work put on the way is met, never followed; it itself, and the
    /// way to it, the person's, opened as they stand.
    /// </summary>
    /// <param name="objects">The object directory, whole.</param>
    /// <param name="writes">Whether the work may write in a directory, whole.</param>
    private static string AnchorOf(string objects, Func<string, bool> writes)
    {
        var anchor = Path.TrimEndingDirectorySeparator(objects);

        while (Path.GetDirectoryName(anchor) is { } parent && writes(parent))
        {
            anchor = parent;
        }

        return anchor;
    }

    /// <summary>
    /// Whether a git of the tool's over <paramref name="pin"/>'s tree, as it stands, would read objects a live launch's work
    /// may write through its alternates (<c>objects/info/alternates</c>, read by its handle, a pipe refused unopened, each
    /// line made whole from the object directory as the system names it, as git resolves one) - along the whole chain git
    /// follows, each store's own alternates read in turn, every store once, as deep as it goes
    /// (<see cref="GitAlternatesWalk"/>): a store that is a pinned repository's object directory the work may write
    /// (<see cref="ObjectStores"/>), or another place the work writes (<see cref="WorkWrites"/>) - or alternates that cannot be
    /// read, said as such. Such a tree is met over its mirror on every system, whose alternates name the mirror's objects in
    /// their stead (<see cref="FileSystem.TreeMirror"/>), never the real directory.
    /// </summary>
    /// <param name="pin">The pin met.</param>
    /// <param name="fileSystem">Holds the git directories and reads the files.</param>
    internal bool BorrowsWritten(GitDirectoryPin pin, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var alternates = Path.Join(pin.CommonDirectory, "objects", GitAlternates.Information, GitAlternates.FileName);
        byte[]? bytes;
        string? information;

        try
        {
            bytes = GitDirectoryFiles.Read(() => GitDirectoryFiles.Held(fileSystem, pin.Tree, alternates, WorkWrites), GitAlternates.FileName, out information);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }

        if (bytes is null)
        {
            return false;
        }

        var stores = GitObjectStore.ByObjects(ObjectStores);

        try
        {
            var named = GitAlternates.Named(bytes, Path.GetDirectoryName(information!)!);
            var walk = new GitAlternatesWalk(
                whole => (stores.GetValueOrDefault(whole) ?? SubmoduleStoreOf(whole))?.Written ?? WorkWrites(whole),
                store => GitDirectoryFiles.Read(() => fileSystem.Hold(store, Path.Join(store, GitAlternates.Information), make: false), GitAlternates.FileName, out var held) is { } read
                    ? (read, Path.GetDirectoryName(held!)!)
                    : null);

            walk.Walk(named);

            return named.Any(store => walk.ReachOf(store) is not null);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>
    /// The configuration file of each git directory pinned that the isolation seals (<see cref="GitDirectoryPin.GitMirrored"/>
    /// not, as every process's launches record it): the person's own, whole, which an include of a configuration the tool
    /// makes of a repository of its own carries whole (<see cref="FileSystem.TreeMirror"/>).
    /// </summary>
    internal IReadOnlyList<string> SealedConfigurations
        => [.. Pinned().Values.Select(Recorded).Where(pin => !pin.GitMirrored).Select(pin => Path.Join(pin.CommonDirectory, "config")).Distinct(PathCase.Comparer)];

    /// <summary>
    /// Every pin in force, by its tree's key: this process's own, and each tree a live launch of another process of the tool's
    /// pinned, as its record names it (<see cref="GitWorkRecords.Pinned"/>) - this process's own where both name a tree, and of the others one the isolation this
    /// process runs in was made over (<see cref="GitDirectoryPin.Held"/>) before another's of the same tree.
    /// Linear in the pins; the records read once for each change of them.
    /// </summary>
    private IReadOnlyDictionary<string, GitDirectoryPin> Pinned()
    {
        if (Records?.Pinned() is not { Count: > 0 } recorded)
        {
            return _pins;
        }

        var pinned = new Dictionary<string, GitDirectoryPin>(_pins, PathCase.Comparer);

        foreach (var (pin, held) in recorded.Select(pin => (Pin: pin, Held: pin.Mark is { } mark && _held.Contains(mark))).OrderByDescending(one => one.Held))
        {
            var key = Key(pin.Tree);
            pinned.TryAdd(key, new GitDirectoryPin(key, pin.GitDirectory, pin.CommonDirectory) { Hidden = pin.Hidden, Written = pin.Written, GitMirrored = pin.WritesGit, AlternatesSealed = true, Held = held });
        }

        return pinned;
    }

    /// <summary>A directory as the pins are kept by: whole, with no separator at its end - compared as the system compares names (<see cref="PathCase.Compared"/>), the one rule the mirrors and their locks keep too.</summary>
    private static string Key(string directory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
}

/// <summary>
/// What the work of the live launches writes, as it stood when asked (<see cref="GitDirectoryPins.Written"/>), weighed as a
/// check that refuses weighs a path (<see cref="RefusingPlaces"/>) - in any letter case or Unicode form on every system, and
/// by both names macOS gives what is on its data volume, at every depth, a place at or above the volume's name included:
/// the one answer to whether the work writes a place. A place given whole is weighed both as spelt and as the system names it, every link on
/// the way followed; a directory a walk looks a name up in (<see cref="OpenedPath.LookedIn"/>) as the walk reached it, with
/// no link on the way to it, a name at a time from where the one above it stands - so whether any directory on a path's way
/// is one the work writes is told in steps linear in the path, however many times the walk looks in one and however many
/// places are written. Every place is, where a launch names none of what its work writes.
/// </summary>
internal sealed class WorkWritten
{
    /// <summary>Whether a launch's work writes every place, naming none of them.</summary>
    private readonly bool _every;

    /// <summary>Each place a launch's work writes, told by itself.</summary>
    private readonly RefusingPlaces _places;

    /// <summary>A place whole as the system names it, every link on the way followed; null where nothing resolves one.</summary>
    private readonly Func<string, string>? _whole;

    /// <summary>Where each directory a walk reached stands among the places; made where first asked.</summary>
    private RefusingPlaces.Walk? _walked;

    /// <summary>Weighs what <paramref name="written"/> says.</summary>
    /// <param name="written">What the work of each live launch writes: a list of whole places, or null where it writes every place.</param>
    /// <param name="whole">A place whole as the system names it, every link on the way followed; null where a place is weighed as spelt alone.</param>
    public WorkWritten(IEnumerable<IReadOnlyList<string>?> written, Func<string, string>? whole = null)
    {
        ArgumentNullException.ThrowIfNull(written);

        var places = new List<string>();

        foreach (var each in written)
        {
            if (each is null)
            {
                _every = true;
            }
            else
            {
                places.AddRange(each);
            }
        }

        _places = RefusingPlaces.Of(places);
        _whole = whole;
    }

    /// <summary>Nothing written: what a reader given no launch's pins weighs by.</summary>
    public static WorkWritten None => new([]);

    /// <summary>
    /// The place a launch's work writes that <paramref name="place"/> is or is below, the innermost - as spelt, else whole as
    /// the system names it; null where it is in none, a launch that names none of what its work writes adding none.
    /// </summary>
    /// <param name="place">A place, whole.</param>
    /// <exception cref="IOException">It is in none as spelt, and where it leads cannot be told (<see cref="GitWorkRecords.Whole"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">It is in none as spelt, and a step on its way this process may not pass.</exception>
    public string? Holding(string place)
        => _places.IsEmpty ? null : _places.Holding(place) ?? (_whole is { } whole ? _places.Holding(whole(place)) : null);

    /// <summary>
    /// Whether any live launch's work may write <paramref name="place"/>, with its cause: written, held by it, where a place it
    /// writes holds it (<see cref="Holding"/>); where where it leads cannot be told, written, the answer that refuses, with why
    /// (<see cref="WrittenAnswer.CannotBeTold"/>) - where a launch's work writes every place too, as whether a place another
    /// names holds it is not known; else written where a launch's work writes every place, naming none; and not written.
    /// </summary>
    /// <param name="place">A place, whole.</param>
    public WrittenAnswer Told(string place)
    {
        string? holding;

        try
        {
            holding = Holding(place);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return WrittenAnswer.CannotBeTold(place, ex.Message);
        }

        return holding is not null ? WrittenAnswer.HeldBy(holding) : _every ? WrittenAnswer.Written : WrittenAnswer.Unwritten;
    }

    /// <summary>Whether any live launch's work may write <paramref name="place"/> (<see cref="Told"/>): written where that cannot be told.</summary>
    /// <param name="place">A place, whole.</param>
    public bool Holds(string place) => Told(place).Writes;

    /// <summary>
    /// Whether any live launch's work may write <paramref name="directory"/>, a directory a walk looked a name up in: where
    /// it stands found from where the one above it stood, a name at a time (<see cref="RefusingPlaces.Walk"/>).
    /// </summary>
    /// <param name="directory">A directory a walk reached, with no link on the way to it.</param>
    public bool Holds(WalkedPath directory) => _every || (_walked ??= _places.Walked()).Holding(directory) is not null;
}

/// <summary>
/// Whether any live launch's work may write a place (<see cref="GitDirectoryPins.Writing"/>): written, not written, or -
/// where where it leads cannot be told - written, the answer that refuses, carrying why, so a refusal built on it says the
/// cause that held, in the one wording of it (<see cref="CannotBeTold"/>).
/// </summary>
public readonly record struct WrittenAnswer
{
    /// <summary>Makes an answer.</summary>
    private WrittenAnswer(bool writes, string? untold, string? holding)
    {
        Writes = writes;
        Untold = untold;
        Holding = holding;
    }

    /// <summary>Whether the work may write the place: true where it does, and where that cannot be told.</summary>
    public bool Writes { get; }

    /// <summary>Where whether the work writes the place cannot be told, that said whole (<see cref="CannotBeTold"/>); null where it can.</summary>
    public string? Untold { get; }

    /// <summary>
    /// The place a launch's work writes that holds the place asked, the innermost; null where none does - where the work
    /// writes none of it, where a launch naming none of what its work writes writes every place, or where that cannot be told.
    /// </summary>
    public string? Holding { get; }

    /// <summary>The work writes the place, no place named holding it: a launch names none of what its work writes, so every place is taken for one it writes.</summary>
    public static WrittenAnswer Written => new(true, null, null);

    /// <summary>The work writes none of the place.</summary>
    public static WrittenAnswer Unwritten => new(false, null, null);

    /// <summary>The work writes the place, <paramref name="holding"/> a place it writes that holds it.</summary>
    /// <param name="holding">The innermost place a launch's work writes that holds it, whole.</param>
    public static WrittenAnswer HeldBy(string holding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(holding);

        return new(true, null, holding);
    }

    /// <summary>The work writes the place, or writes none of it, as <paramref name="writes"/> says.</summary>
    /// <param name="writes">Whether it writes the place.</param>
    public static WrittenAnswer Of(bool writes) => writes ? Written : Unwritten;

    /// <summary>
    /// Whether the work writes <paramref name="place"/> cannot be told, for <paramref name="why"/>: written, the answer that
    /// refuses, said as <c>whether an isolated agent's work writes '&lt;place&gt;' cannot be told (&lt;why&gt;)</c> - the one
    /// wording of it, which every refusal and note that meets it says.
    /// </summary>
    /// <param name="place">The place asked, whole.</param>
    /// <param name="why">Why where it leads cannot be told, as the system or the walk said it; a full stop at its end left out.</param>
    public static WrittenAnswer CannotBeTold(string place, string why)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(why);

        return new(true, $"whether an isolated agent's work writes '{place}' cannot be told ({why.TrimEnd('.')})", null);
    }
}

/// <summary>What work last changed that can have written a tree (<see cref="GitDirectoryPins.Settled"/>): what was read of the tree at one stands while this is the same.</summary>
/// <param name="Last">The last launch of this process that began or ended and writes there, by its number.</param>
/// <param name="Records">How the file every process records its launches in stands; null where there is none.</param>
internal readonly record struct SettledWork(long Last, FileStanding? Records);

/// <summary>A pinned repository's object directory, with the place it is held from (<see cref="GitDirectoryPins.ObjectStores"/>).</summary>
/// <param name="Objects">The object directory, whole: its common directory's <c>objects</c>.</param>
/// <param name="Anchor">
/// The place it is held from, at or above it: the nearest to it whose own entry the work cannot replace, below which every
/// name is held by its handle, never through a link.
/// </param>
/// <param name="Written">Whether any live launch's work may write it: an alternate naming it then names the mirror's own of it.</param>
internal sealed record GitObjectStore(string Objects, string Anchor, bool Written)
{
    /// <summary>Whether the stores its own <c>info/alternates</c> names are the person's, whose file no work writes though it may write the store (<see cref="GitDirectoryPin.AlternatesSealed"/>).</summary>
    public bool AlternatesSealed { get; init; }

    /// <summary>
    /// <paramref name="stores"/>, each by its object directory whole with no separator at its end, by the one rule of whether
    /// two paths are one place (<see cref="PathCase.Comparer"/>): what a directory a line of alternates names is
    /// looked up in at one step, never by a scan of them - the first of the stores where two spell one place.
    /// </summary>
    /// <param name="stores">The stores.</param>
    public static IReadOnlyDictionary<string, GitObjectStore> ByObjects(IEnumerable<GitObjectStore> stores)
    {
        ArgumentNullException.ThrowIfNull(stores);

        var byObjects = new Dictionary<string, GitObjectStore>(PathCase.Comparer);

        foreach (var store in stores)
        {
            byObjects.TryAdd(Path.TrimEndingDirectorySeparator(store.Objects), store);
        }

        return byObjects;
    }
}

/// <summary>What a git of the tool's in a directory meets of the pinned trees (<see cref="GitDirectoryPins.Above"/>).</summary>
/// <param name="Pin">The pin it runs under: the tree's own, or a submodule's, a linked worktree's or a repository of its own's below it; null where none.</param>
/// <param name="Refused">Why no git of the tool's runs there, said whole; null where one may.</param>
public readonly record struct GitPinnedAt(GitDirectoryPin? Pin, string? Refused);

/// <summary>One tree's git directories, pinned (<see cref="GitDirectoryPins"/>).</summary>
/// <param name="Tree">The tree's root.</param>
/// <param name="GitDirectory">Its own git directory.</param>
/// <param name="CommonDirectory">The common directory it shares.</param>
public sealed record GitDirectoryPin(string Tree, string GitDirectory, string CommonDirectory)
{
    /// <summary>The places the isolation of the launch that pinned the tree hides: a mirror of the tree leaves a link into one out (<see cref="FileSystem.TreeMirror"/>).</summary>
    public IReadOnlyList<IsolatedPath> Hidden { get; init; } = [];

    /// <summary>
    /// Whether its git directory - the one that holds its configuration, its common one - is the work's own to write: a
    /// repository of its own below a pinned tree, and a launch's tree whose work writes it (<see cref="GitDirectoryPins.Pin"/>),
    /// an agent's own repository and a main checkout a side-task works over among them. The mirror of it then holds a
    /// configuration the tool made of the work's, never the work's as it stands, and the git directories of its submodules
    /// - each asked over a mirror of its own - and the records of its linked worktrees not at all; else the configuration is the person's, sealed, kept whole (<see cref="FileSystem.TreeMirror"/>).
    /// </summary>
    public bool GitMirrored { get; init; }

    /// <summary>
    /// Whether the isolation of every launch that pinned the tree keeps its work from <c>objects/info/</c> of its common directory, as each
    /// launch's does (<see cref="Agents.Isolation.AgentIsolation.GitPlacesAsync"/>), whatever else of that directory the work writes: the stores
    /// <c>alternates</c> names there are then the person's own, or the tool's. Never of a repository met below a pinned tree.
    /// </summary>
    public bool AlternatesSealed { get; init; }

    /// <summary>
    /// The places the work of the launches that pinned the tree writes, each whole as the system names it; null where not
    /// known, and then every place is taken for one the work writes - one launch's say, which the one answer to whether any
    /// live launch's work writes a place gathers with every other's (<see cref="GitDirectoryPins.WorkWrites"/>).
    /// </summary>
    public IReadOnlyList<string>? Written { get; init; }

    /// <summary>
    /// The launch's pin this one was met below (<see cref="GitDirectoryPins.Above"/>); null for a launch's own. A mirror of a
    /// repository whose git directory is mirrored is kept in that pin's mirror's place, which the isolation seals.
    /// </summary>
    public GitDirectoryPin? From { get; init; }

    /// <summary>Whether the isolation this process runs in was made over the tree by the launch that pinned it, so the tool's git meets it as it stands there (<see cref="GitDirectoryPins.Holds"/>).</summary>
    public bool Held { get; init; }

    /// <summary>
    /// Two pins are equal whose three paths are, whose git directories are mirrored alike, and whose hidden places and
    /// places written are the same sequences, place for place - the launch's pin each was met below being what its paths
    /// come from. The equality a record makes would compare <see cref="Hidden"/> by what it refers to, and two collections
    /// that hold the same - two empties above all, an array and a read-only list, as a collection expression makes them -
    /// refer to two things: a pin is compared by what it holds.
    /// </summary>
    /// <param name="other">Another pin.</param>
    public bool Equals(GitDirectoryPin? other)
        => other is not null
            && string.Equals(Tree, other.Tree, StringComparison.Ordinal)
            && string.Equals(GitDirectory, other.GitDirectory, StringComparison.Ordinal)
            && string.Equals(CommonDirectory, other.CommonDirectory, StringComparison.Ordinal)
            && GitMirrored == other.GitMirrored
            && AlternatesSealed == other.AlternatesSealed
            && Held == other.Held
            && Hidden.SequenceEqual(other.Hidden)
            && (Written is null ? other.Written is null : other.Written is not null && Written.SequenceEqual(other.Written, StringComparer.Ordinal));

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = HashCode.Combine(Tree, GitDirectory, CommonDirectory, GitMirrored);

        foreach (var place in Hidden)
        {
            hash = HashCode.Combine(hash, place);
        }

        return hash;
    }
}
