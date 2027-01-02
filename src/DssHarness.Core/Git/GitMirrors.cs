using System.Collections.Concurrent;
using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Git;

/// <summary>
/// The mirrors of the trees isolated agents work over (<see cref="TreeMirror"/>), one for each tree whose git directories are
/// pinned (<see cref="GitDirectoryPins"/>) and for each submodule of one, and the one way a git of the tool's meets such a
/// tree. A question - a verb that reads the work tree and writes neither it nor the index
/// (<see cref="GitVerbClasses.TreeQuestions"/>) - is never asked over the tree itself, whose files the agents' work
/// writes - a pipe named <c>.gitignore</c>, <c>.gitattributes</c> or <c>.gitmodules</c> holds git for ever (measured: WSL
/// Ubuntu 24.04, git 2.43.0, under <c>bwrap --unshare-pid</c> too) - but over the mirror of it, synced before the question,
/// with the mirror's copy of the tree's index named by <c>GIT_INDEX_FILE</c>, refreshed once where it was made now (measured:
/// 14 ms a status over the refreshed copy, against about 200 ms over the tree's own index after the links moved every
/// file's change time); and no git of the tool's opens a name of the tree's git directories either - a pipe at its
/// <c>HEAD</c>, a ref, <c>packed-refs</c> or its index holds every git that opens it (measured: git 2.43) - but the mirror of
/// them, synced before every git (<see cref="TreeMirror.SyncGit"/>), each regular file linked by its handle and kept only once
/// told regular. So no git process opens a name the work could have written, on Linux and macOS, where an open can wait
/// (<see cref="IHeldNative.WaitsOnOpens"/>). On Windows nothing waits, and a git of the tool's meets a pinned tree as it
/// stands - below its root given the git directories it was judged to be in, never left to find a repository itself
/// (<see cref="Sealed"/>) - but where it would read what the work wrote or write through what it made: in a repository of
/// its own, whose configuration is the work's (<see cref="GitDirectoryPin.GitMirrored"/>), it runs over the mirror of its git
/// directories, the configuration the tool made of the work's in place of the work's, the tree itself its work tree and the
/// index of the mirror of its git directory the one it reads, a question writing none - but a git that writes the tree,
/// which runs over the mirror's work tree too, so no write of it follows what the work swapped in, as such a git does in a
/// tree whose git directories the isolation seals and whose work tree the work writes - a person's linked
/// worktree - over the mirror of the sealed ones (<see cref="GitDirectoryPins.WorkWrites"/>); at a <c>.git</c> the tool neither made nor
/// pinned it is refused; and an init runs in the mirror, made anew for it (<see cref="TreeMirror.Way"/>), and is carried
/// into the tree by the way back, refused where a repository stands where it would make one.
/// </summary>
/// <remarks>
/// <para>
/// Every verb a git of the tool's runs is classed by what it opens, by one owner (<see cref="GitVerbClasses"/>): the questions;
/// the verbs that open no name of the work tree and write nothing, and the forms of a question that read no name of it
/// (<see cref="GitVerbClasses.TreelessReaders"/>, <see cref="GitVerbClasses.ReadingForms"/>), asked over the mirror of the git
/// directories alone, the work tree's synced only where one is asked below its root, so its path from there is the tree's,
/// and nothing carried back; the verbs that open no name of the work tree of their own and may write the git directory
/// (<see cref="GitVerbClasses.TreelessVerbs"/>), run over the mirror of the git directories as a writer is - its work tree
/// neither synced nor listed, as a hash of files outside the tree is (<see cref="HashesNoTreeFile"/>), but where its
/// command line names a file of the tree or a repository at a path in it (<see cref="GitVerbClasses.NamingForms"/>,
/// <see cref="Naming"/>): a reader's or a writer's names then met in the mirror's work tree, synced first and carried back,
/// and one that leads out of the tree from where it is asked - weighed again where git works once the sync is done - or
/// names whole a place the work writes, or one whose way passes through such a place, refused - so that a fetch, a push, a reading of
/// the configuration or of a credential reads the configuration the mirror holds - the person's own, kept whole, where the
/// isolation seals the git directory, and where the work writes it the one the tool made, its remotes carried as data and
/// reached by a transport git counts safe alone (<see cref="GitTransport"/>), running no program the work configured - but
/// a verb of worktrees that writes their records, which name the git directory each worktree's <c>.git</c> leads to, run
/// where it is asked with the tree's pinned git directories, whose records the isolation seals, and refused where the work
/// writes them; an init in the mirror, which the isolation seals, with no git directory given, the repository it makes
/// carried into the tree by the way back, refused where it would make one elsewhere (<see cref="Unmade"/>); and the verbs
/// that write the tree or the index from it (<see cref="GitVerbClasses.TreeWriters"/>), run over
/// the mirror too, with the index of the mirror of the git directory named, every entry the mirror leaves out left out of
/// what stages from the work tree (<see cref="Staged"/>), and what git did to the mirror's work tree and to the mirror of
/// the git directory carried back once it has run, however it ended (<see cref="TreeMirror.SyncBack"/>) - the git
/// directory's by git's own lock protocol, so a git of the work's and the tool's way back exclude each other as two gits
/// do. A verb in none of the four is refused over such a tree, said, and run nowhere (<see cref="KindOf"/>). A git in a
/// directory where a <c>.git</c> stands between it and the tree runs over the mirror of the submodule or the linked worktree
/// it is in, and over a mirror of its own in a repository of its own - whose configuration the mirror makes
/// (<see cref="GitDirectoryPin.GitMirrored"/>) - and is refused where the tool neither made nor pinned the <c>.git</c>
/// (<see cref="GitDirectoryPins.Above"/>). No hook ever runs over a mirror: the one git of the tool's that runs the
/// repository's hooks, a run's commit and push (<see cref="IGitClient.RunWithHooksAsync"/>), runs inside the isolation over
/// the tree itself, and only as a commit or a push in the root of a tree a launch pinned (<see cref="Hooked"/>); every other
/// runs none.
/// </para>
/// <para>
/// Each tree has one lock (<see cref="MirrorLock"/>), in this process as across processes, named by its git directory whole
/// whatever pin led there (<see cref="LockOf"/>) and kept in a directory of the tool's own that every launch's isolation hides
/// (<see cref="GitDirectoryPins.LocksIn"/>), so no launch's work can hold it: a launch's place's holds every mirror kept in it,
/// the nested ones of repositories of their own among them - each held under its own tree's lock beside it, the one a pin
/// of that tree of its own takes - and a submodule's or a linked worktree's place has its own. Held alone by whatever writes
/// a mirror - its hold, its sync, a writer from its sync to its sync back - and beside each other by the gits that read
/// one, until they have run; so nothing syncs into what git is reading or writing, no process finishes another's live sync
/// back or clears a mirror under its git, and a process that finds the place written by another since
/// (<see cref="MirrorLock.Stamp"/>) makes its mirrors again. A git that reads takes its shared hold after its sync's
/// exclusive one, and meets the place again where a holder wrote it between the two otherwise than by a sync
/// (<see cref="MirrorLock.Writes"/>), holding that round's exclusive hold through its git; so what it reads is as fresh as
/// its own sync made it, and it meets the place twice at most. A wait for another's hold is said
/// (<see cref="Waits.Told"/>). The sync back is
/// journaled before its first write; one a crash stopped part way is finished when the mirror is next held, and what it
/// could not carry is said (<see cref="TreeMirror.Finished"/>).
/// </para>
/// <para>
/// The mirror is made the first time a tree is asked about, in its git directory under one name (<see cref="PlaceName"/>),
/// which the isolation hides from the work on every system; a repository of its own's in the place of
/// the launch's tree it is met below, under <see cref="TreeMirror.Below"/>, by its tree's path, that mirror held first; each
/// kept for the life of the process. What a crash left in a place is removed before a mirror is made anew, the place kept.
/// </para>
/// </remarks>
/// <param name="fileSystem">Names where a link leads, for the mirror's links, and reads a <c>.git</c> on the way to a question; the whole file system.</param>
/// <param name="windows">What Windows says of where a place is: which machine a path names, and what a place of this machine really opens.</param>
/// <param name="environment">
/// Reads the environment a git of the tool's inherits, for the home it reads a <c>~</c> as (<see cref="Platform.GitHome"/>);
/// this process's own where none is given.
/// </param>
/// <param name="platform">Says which system git runs on, for how it reads an address (<see cref="GitTransport.Of"/>); this machine where none is given.</param>
public sealed class GitMirrors(IFileSystem fileSystem, IWindowsPlaces windows, Func<string, string?>? environment = null, IHostPlatform? platform = null)
{
    /// <summary>Reads the environment a git of the tool's inherits.</summary>
    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <summary>Says which system git runs on, for how it reads an address (<see cref="GitTransport.Of"/>).</summary>
    private readonly IHostPlatform _platform = platform ?? new HostPlatform();

    /// <summary>What a tree's mirror is called, in the tree's git directory.</summary>
    public const string PlaceName = "dssharness-mirror";

    /// <summary>
    /// The longest path a store of borrowed objects takes in the mirror's place in <paramref name="gitDirectory"/>, made up of the names a mirror is given there: what
    /// <see cref="Worktrees.WorktreeRoom.TooLongForGit"/> holds to what git can follow.
    /// </summary>
    /// <param name="gitDirectory">The git directory the place is in.</param>
    /// <param name="nested">Whether a repository of its own stands below the tree, whose mirror is kept in the same place.</param>
    internal static string LongestStoreIn(string gitDirectory, bool nested)
    {
        var key = new string('0', FileContentHash.HalfLength);
        var place = Path.Join(gitDirectory, PlaceName);

        return Path.Join(nested ? Path.Join(place, TreeMirror.Below, key) : place, TreeMirror.BorrowedRoot, key);
    }

    /// <summary>The longest path of a git directory a mirror's git is given, in the mirror's place in <paramref name="gitDirectory"/>: as <see cref="LongestStoreIn"/>, beside those stores.</summary>
    /// <param name="gitDirectory">The git directory the place is in.</param>
    /// <param name="nested">Whether a repository of its own stands below the tree, whose mirror is kept in the same place.</param>
    internal static string LongestGitDirectoryIn(string gitDirectory, bool nested)
        => Path.Join(Path.GetDirectoryName(Path.GetDirectoryName(LongestStoreIn(gitDirectory, nested))), TreeMirror.GitRoot);

    /// <summary>How the mirrors' places and their locks' files are acted on: this system's own, or what a test stands in for it.</summary>
    internal IHeldNative Native { get; init; } = HeldDirectory.SystemNative;

    /// <summary>
    /// The mirrors made, each by its place - in the git directory of the tree it mirrors - with that tree: a git directory
    /// is one tree's, and a second tree naming the same is asked nothing over the first one's mirror. Keyed as the system
    /// compares names (<see cref="PathCase.Comparer"/>), as the place's lock is named: one place, one mirror.
    /// </summary>
    private readonly ConcurrentDictionary<string, Held> _mirrors = new(PathCase.Comparer);

    /// <summary>
    /// The stamp each locked place (<see cref="MirrorLock"/>) was last given by this process, by the place: where its lock
    /// holds another, another holder wrote the place since. Keyed as the system compares names, as the lock is named.
    /// </summary>
    private readonly ConcurrentDictionary<string, Stamped> _stamps = new(PathCase.Comparer);

    /// <summary>
    /// Told the tree each time a git arrives at the mirror of it while another git holds it, before it waits: the seam a test
    /// orders two gits by, never a time. A wait that lasts is said through the running operation's teller (<see cref="Waits.Told"/>).
    /// </summary>
    internal Action<string>? Waiting { get; init; }

    /// <summary>Whether this process runs inside an isolation, which hides every mirror's place (<see cref="HeldTrees"/>).</summary>
    internal Func<bool> Isolated { get; init; } = HeldTrees.Isolated;

    /// <summary>
    /// Awaited, with the tree, each time a question has let its place's exclusive hold go and before it takes its shared one:
    /// the seam a test makes another holder write the place by, between the two, never a time. Nothing in the tool listens.
    /// </summary>
    internal Func<string, Task>? Between { get; init; }

    /// <summary>
    /// How many times a git let the mirror of <paramref name="tree"/> go, its sync - and a writer's sync back - done: counted,
    /// so a test tells a mirror never let go at once, by a count and never by a wait.
    /// </summary>
    /// <param name="tree">The tree's root, as pinned.</param>
    internal int LetGo(string tree) => _mirrors.Values.Where(held => string.Equals(held.Tree, tree, PathCase.Compared)).Sum(held => held.Released);

    /// <summary>
    /// Whether the command <paramref name="arguments"/> ask for is a question: one that reads the work tree and writes
    /// nothing there and nothing in the index (<see cref="GitVerbClasses.TreeQuestions"/>), so it is asked over the mirror
    /// of a pinned tree, with <c>--no-optional-locks</c>, so that status writes no index.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    public static bool IsQuestion(IReadOnlyList<string> arguments) => KindOf(arguments) is GitVerbKind.Question;

    /// <summary>
    /// Whether the command <paramref name="arguments"/> ask for writes nothing - a question, or one that reads the git
    /// directory alone (<see cref="GitVerbKind.Reader"/>) - so it is asked over a mirror with <c>--no-optional-locks</c>, so
    /// that git refreshes no index there.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="ownObjects">Whether the objects it writes go to a store of the question's own, never the repository's (<see cref="KindOf"/>).</param>
    public static bool WritesNothing(IReadOnlyList<string> arguments, bool ownObjects = false) => KindOf(arguments, ownObjects) is GitVerbKind.Question or GitVerbKind.Reader;

    /// <summary>
    /// Whether the command <paramref name="arguments"/> ask for starts no program a repository's settings name, once it fetches nothing: one that reads the git directory
    /// alone (<see cref="GitVerbKind.Reader"/>) and reaches no remote nor another store's refs, or that lists the worktrees, or reads or writes a setting or a ref. What such a
    /// one could start - a hook, a file-system monitor, the transport of an object it lacks - is turned off in its environment (<see cref="GitOwnSettings"/>), which
    /// outranks every configuration file and whatever one includes, so no setting left there, by a file or an include, adds a program. Every other may run a filter over what
    /// a file holds, or a program that signs, reaches or shows.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    internal static bool StartsNothing(IReadOnlyList<string> arguments)
        => GitHooks.SubcommandAt(arguments) is >= 0 and var at && at < arguments.Count
            && (arguments[at] is "config" or "symbolic-ref" or "update-ref" || Lists(arguments) is true || (KindOf(arguments) is GitVerbKind.Reader && arguments[at] != "ls-remote"))
            && !arguments.Any(word => word == "--alternate-refs" || (arguments[at] == "config" && word is ("--edit" or "-e")) || word.Contains("%(signature", StringComparison.Ordinal) || word.Contains("%G", StringComparison.Ordinal));

    /// <summary>
    /// The class of the verb <paramref name="arguments"/> run, as its owner lists it - a question in a form that reads no
    /// name of the work tree (<see cref="GitVerbClasses.ReadingForms"/>) one that reads the git directory alone, and in a
    /// form that writes objects into the repository's store (<see cref="GitVerbClasses.WritingForms"/>) a writer - null where
    /// it is in none of the lists, or they run none: refused over a pinned tree.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="ownObjects">Whether the objects it writes go to a store of the question's own, never the repository's.</param>
    internal static GitVerbKind? KindOf(IReadOnlyList<string> arguments, bool ownObjects = false)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var at = GitHooks.SubcommandAt(arguments);

        if (at < 0 || at >= arguments.Count || !GitVerbClasses.Kinds.TryGetValue(arguments[at], out var kind))
        {
            return null;
        }

        if (kind is GitVerbKind.Question && !ownObjects && GitVerbClasses.WritingForms.TryGetValue(arguments[at], out var writes) && Writes(arguments, at, writes))
        {
            return GitVerbKind.Writer;
        }

        return kind is GitVerbKind.Question && GitVerbClasses.ReadingForms.TryGetValue(arguments[at], out var options) && ReadsNoTree(arguments, at, options)
            ? GitVerbKind.Reader
            : kind;
    }

    /// <summary>
    /// Whether a word past the verb at <paramref name="at"/> and before a <c>--</c> is the short option
    /// <paramref name="option"/>, given whole or in a cluster of short options (<see cref="GitVerbClasses.WritingForms"/>).
    /// </summary>
    private static bool Writes(IReadOnlyList<string> arguments, int at, char option)
        => arguments.Skip(at + 1)
            .TakeWhile(word => word != "--")
            .Any(word => word.Length > 1 && word[0] == '-' && word[1] != '-' && word.Contains(option, StringComparison.Ordinal));

    /// <summary>
    /// Whether every option of the command <paramref name="arguments"/> give past their verb at <paramref name="at"/> is one of
    /// <paramref name="options"/> - each word that starts with a <c>-</c> before a <c>--</c>, matched whole, or by its start
    /// where the option named ends in <c>=</c>; what it names besides, and every word after a <c>--</c>, read as names.
    /// </summary>
    private static bool ReadsNoTree(IReadOnlyList<string> arguments, int at, IReadOnlyList<string> options)
    {
        foreach (var word in arguments.Skip(at + 1))
        {
            if (word == "--")
            {
                return true;
            }

            if (word.Length > 1 && word[0] == '-'
                && !options.Any(option => option.EndsWith('=') ? word.StartsWith(option, StringComparison.Ordinal) : word == option))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether the command <paramref name="arguments"/> ask for is git's <c>worktree</c>, and how: true for a listing of the
    /// worktrees, which reads their records alone; false for every other form, which writes them; null where it is no verb
    /// of worktrees.
    /// </summary>
    private static bool? Lists(IReadOnlyList<string> arguments)
    {
        var at = GitHooks.SubcommandAt(arguments);

        return at >= 0 && at < arguments.Count && arguments[at] == "worktree" ? arguments.ElementAtOrDefault(at + 1) == "list" : null;
    }

    /// <summary>
    /// Why a git of the tool's that runs the repository's hooks (<see cref="IGitClient.RunWithHooksAsync"/>) is refused where
    /// trees are pinned; null where it runs. It runs over the tree itself, inside the isolation, never over a mirror - a hook
    /// is the repository's code - and so only as a commit or a push in the root of a tree a launch pinned exactly, whose
    /// configuration and hooks the isolation seals, naming no place by its own options (<see cref="NamedPlaces"/>): in a
    /// directory below one - a submodule's, a linked worktree's, a repository of its own's, whose configuration and hooks
    /// may be the work's - or as any other verb, refused, on every system; where no pinned tree is met, as it always did.
    /// </summary>
    /// <param name="pins">The pins; none where null.</param>
    /// <param name="directory">The directory git is run in.</param>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    internal static string? Hooked(GitDirectoryPins? pins, string directory, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (pins is null)
        {
            return null;
        }

        var named = NamedPlaces(arguments, directory);

        if (!pins.Covers(directory) && !named.Any(one => pins.Reaches(one.Place)))
        {
            return null;
        }

        var at = GitGlobalOptions.SubcommandAt(arguments);

        return at >= 0 && arguments[at] is "commit" or "push" && named.Count == 0 && pins.Of(directory) is not null
            ? null
            : $"{RefusedIn(arguments, directory)}: a git of the tool's that runs the repository's hooks "
                + "runs over the tree itself, never over a mirror, and so only as a commit or a push in the root of a tree a launch "
                + "pinned, naming no place by its own options - never below one, in a submodule's, a linked worktree's or a "
                + "repository of its own's directory, whose configuration and hooks may be the work's";
    }

    /// <summary>
    /// The places git's own options among <paramref name="arguments"/> - those before its subcommand, read by their one
    /// grammar (<see cref="GitGlobalOptions"/>) - name for where it works, each by its option and its whole path as git takes
    /// it from <paramref name="directory"/>: each <c>-C</c> first, in order, from where the one before left git, one with no
    /// path changing nothing, as git's does; then <c>--git-dir</c> and <c>--work-tree</c>, in either form, in order, from where
    /// the last <c>-C</c> left it. None where the command names none.
    /// </summary>
    internal static IReadOnlyList<(string Option, string Place)> NamedPlaces(IReadOnlyList<string> arguments, string directory)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var end = GitGlobalOptions.SubcommandAt(arguments) is var at && at >= 0 ? at : arguments.Count;
        var asked = new List<(string Option, string Value)>();

        for (var word = 0; word < end; word++)
        {
            var option = arguments[word];

            if (option is "-C" or "--git-dir" or "--work-tree")
            {
                if (word + 1 < end)
                {
                    asked.Add((option, arguments[++word]));
                }
            }
            else if (option.StartsWith("-C", StringComparison.Ordinal))
            {
                asked.Add(("-C", option[2..]));
            }
            else if (option.StartsWith("--git-dir=", StringComparison.Ordinal) || option.StartsWith("--work-tree=", StringComparison.Ordinal))
            {
                var parts = option.Split('=', 2);
                asked.Add((parts[0], parts[1]));
            }
            else if (GitGlobalOptions.TakesNextWord(option))
            {
                word++;
            }
        }

        var started = directory;
        var named = new List<(string Option, string Place)>();

        foreach (var (option, value) in asked.Where(one => one.Option == "-C" && one.Value.Length > 0))
        {
            started = Path.GetFullPath(value, started);
            named.Add((option, started));
        }

        return [.. named, .. asked.Where(one => one.Option != "-C" && one.Value.Length > 0).Select(one => (one.Option, Path.GetFullPath(one.Value, started)))];
    }

    /// <summary>
    /// How a git of the tool's that runs <paramref name="arguments"/> in <paramref name="directory"/> meets the pinned trees:
    /// where no tree is pinned there, or no mirror is made on this system, as it always did; otherwise over the mirror of the
    /// tree it is in - the tree's own, or the submodule's or linked worktree's it is asked in, or a repository of its own's,
    /// whose configuration the mirror makes (<see cref="GitDirectoryPin.GitMirrored"/>) - its git directories' mirror synced
    /// now and given git by name (<see cref="GitOver.Given"/>): a verb that reads the git directory alone with the mirror's
    /// index of it, the mirror's work tree synced only where it is asked below the tree's root or its command line names a
    /// file of the tree (<see cref="Naming"/>); a question with its copy of
    /// the tree's index, the work tree synced now, the directory asked in and the work tree of a repository nested in the tree
    /// (<paramref name="nested"/>) as they stand in the mirror; a writer, or a verb that may write the git directory, with the
    /// mirror's index of it, staging what the mirror leaves out never (<see cref="Staged"/>), the mirror held for it until its
    /// sync back (<see cref="GitMet.Back"/>), and refused where its command line names what it cannot meet there
    /// (<see cref="Naming"/>); a verb of worktrees that writes their records where it is asked, as it always
    /// did, where the isolation seals them, and refused where the work writes them; an init as a writer, in the mirror with no
    /// git directory given, refused where the repository it makes is not below the tree's root (<see cref="Unmade"/>); a write
    /// of a configuration the tool made,
    /// refused; a git whose own options name where it works (<see cref="NamedPlaces"/>) - which outrank what a mirror gives
    /// git - as it always did where it names a submodule's repository the isolation seals alone
    /// (<see cref="GitDirectoryPins.Seals"/>), and refused where it starts in a pinned tree or names a pinned tree or git
    /// directory (<see cref="GitDirectoryPins.Reaches"/>); a git of a question's own apart from every pinned tree whose store
    /// reads a pinned repository's objects beside its own as a reader of that repository, those objects read over the mirror
    /// of its git directories (<see cref="GitMet.Objects"/>); and a verb in none of the classes, a git whose store would read
    /// objects of a pinned tree no mirror stands in for, or a git where a <c>.git</c> the tool neither made nor pinned stands
    /// between, refused, said - each answer naming the tree and its git directories, never the mirror's
    /// (<see cref="GitMet.Answered"/>). A copy of the index made now is refreshed once, in place, through
    /// <paramref name="refresh"/>, and what the mirror leaves out is marked in it through <paramref name="mark"/>
    /// (<see cref="Unmet"/>): the ways this runs git.
    /// </summary>
    /// <param name="pins">The pins; none where null.</param>
    /// <param name="directory">The directory git is run in.</param>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="nested">The repository nested in the tree whose files a question lists, by the tree's git; none where null.</param>
    /// <param name="index">
    /// The index the caller names for git to read - one of the tool's own, made for the question; none where null. A question
    /// over the tree given one reads it, not the mirror's copy, so what the mirror leaves out is marked in it too
    /// (<see cref="Unmet"/>): each answer then says nothing of what is left out, never that it is gone.
    /// </param>
    /// <param name="objects">
    /// The repository's object directory a store of the question's own reads beside its own, as git named it, where the
    /// objects git writes go to such a store, never the repository's - a form that writes objects is a question then, else a
    /// writer (<see cref="KindOf"/>); none where null.
    /// </param>
    /// <param name="cancellationToken">Stops the sync between entries.</param>
    /// <param name="refresh">Runs git's refresh of the copy over the mirror's work tree; given where git runs over the mirror.</param>
    /// <param name="mark">
    /// Marks in the copy, over the mirror's work tree, each tracked entry at or below one of the paths given - as the system
    /// gave their bytes, one character a byte - as one git leaves unexamined, and unmarks those of the set given, the ones
    /// this tool marked, that are at none of them; answers the set it marked, each as given.
    /// </param>
    /// <param name="indexed">Those of the directories given, by their paths from the tree, the tree's index holds an entry at or below, asked of git over the mirror.</param>
    /// <param name="unentered">Those of the directories given, by their paths from the tree given, that git enters for no question that keeps to its ignore rules, each with the file whose rule says so (<see cref="GitPointers"/>).</param>
    /// <param name="reach">
    /// Asks git what the command line's remotes reach (<see cref="RemotesAsked"/>, <see cref="GitRemotes"/>), in the directory
    /// git is asked in - or, given where git works over a mirror (<see cref="GitOver"/>), there, over it, as git there reads
    /// its configuration - with the remote git's legacy files keep by a name; asked only where the command line asks any,
    /// over a pinned tree: before the sync, and again where what it names is weighed last, under the hold git runs in.
    /// </param>
    /// <param name="say">Says what a sync back a crash left part way, or one after a writer, did not carry to the tree.</param>
    /// <returns>Where git runs over the mirror, or why it is refused; neither where it meets the tree as it always did.</returns>
    /// <exception cref="IOException">The mirror could not be made or synced, or the tree's index not read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not make or read the mirror.</exception>
    /// <exception cref="OperationCanceledException">The sync was stopped.</exception>
    internal async Task<GitMet> MeetAsync(
        GitDirectoryPins? pins,
        string directory,
        IReadOnlyList<string> arguments,
        NestedRepository? nested,
        string? index,
        string? objects,
        CancellationToken cancellationToken,
        Func<GitOver, Task> refresh,
        Func<GitOver, IReadOnlyList<string>, IReadOnlySet<string>, Task<IReadOnlySet<string>>> mark,
        Func<GitOver, IReadOnlyList<string>, Task<IReadOnlySet<string>>> indexed,
        Func<string, IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>> unentered,
        Func<GitRemoteAsk, Func<string, GitLegacyRemote?>, GitOver?, Task<GitRemoteReach>> reach,
        Action<string> say)
    {
        GitMet met;
        var isolated = Isolated();

        try
        {
            met = await MeetingAsync(pins, directory, arguments, nested, index, objects, cancellationToken, refresh, mark, indexed, unentered, reach, say).ConfigureAwait(false);
        }
        catch (Exception ex) when (isolated && KnownCauses.FileFailure(ex))
        {
            // Inside an isolation the mirrors' places and their locks are hidden, so a tree it was not made over is met by no git there.
            return new GitMet(null, $"{RefusedOver(arguments, directory)}: git is asked there over a mirror of the tree alone, and this runs inside an isolation, which keeps the mirrors from what runs in it and "
                + $"does not hold this tree for the launch it was made for ({ReportText.Sentence(ex.Message)}) Run it outside the isolation, or in the tree it was made over");
        }

        var given = met.Arguments ?? arguments;

        // What writes nothing - weighed as the meeting weighed it - is asked over a mirror with --no-optional-locks, so git
        // refreshes no index there.
        return met.Over is not null && WritesNothing(arguments, objects is not null) && !given.Contains("--no-optional-locks", StringComparer.Ordinal)
            ? met with { Arguments = ["--no-optional-locks", .. given] }
            : met;
    }

    /// <inheritdoc cref="MeetAsync"/>
    private async Task<GitMet> MeetingAsync(
        GitDirectoryPins? pins,
        string directory,
        IReadOnlyList<string> arguments,
        NestedRepository? nested,
        string? index,
        string? objects,
        CancellationToken cancellationToken,
        Func<GitOver, Task> refresh,
        Func<GitOver, IReadOnlyList<string>, IReadOnlySet<string>, Task<IReadOnlySet<string>>> mark,
        Func<GitOver, IReadOnlyList<string>, Task<IReadOnlySet<string>>> indexed,
        Func<string, IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>> unentered,
        Func<GitRemoteAsk, Func<string, GitLegacyRemote?>, GitOver?, Task<GitRemoteReach>> reach,
        Action<string> say)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(indexed);
        ArgumentNullException.ThrowIfNull(unentered);
        ArgumentNullException.ThrowIfNull(reach);
        ArgumentNullException.ThrowIfNull(say);

        if (pins is null)
        {
            return default;
        }

        var named = NamedPlaces(arguments, directory);
        var waits = Native.WaitsOnOpens;
        var makes = Makes(arguments);

        // git's own options that name where it works outrank what the tool gives it over a mirror (GitOver.Given), and
        // where it starts: a git so told would open what it names as it stands. A submodule's repository the isolation seals
        // is named itself and asked as it stands; any other such git that meets a pinned tree or its git directories is
        // refused, said.
        if (named.Count > 0)
        {
            if (named.All(one => one.Option != "-C" && pins.Seals(one.Place)))
            {
                return default;
            }

            // The first that names such a place; where the git starts in a pinned tree, whatever it names, the first.
            var reaching = named.FirstOrDefault(one => pins.Reaches(one.Place));

            if (reaching.Option is null && pins.Covers(directory))
            {
                reaching = named[0];
            }

            if (reaching.Option is not null)
            {
                return new GitMet(
                    null,
                    $"{RefusedIn(arguments, directory)}: its own option '{reaching.Option}' names "
                    + $"'{reaching.Place}', and a git so told opens a tree an isolated agent works over, or a git directory of one, "
                    + "as it stands, never over the mirror the tool asks git over there - a git of the tool's names no repository, "
                    + "work tree or directory of such a tree itself, but a submodule's repository the isolation seals");
            }
        }

        // A git of a question's own apart from every pinned tree - in its scratch, with a repository of its own - whose store
        // reads a pinned repository's objects beside its own is met as a reader of that repository at its tree's root: those
        // objects read over the mirror of its git directories, synced now and held until it has run (GitMet.Objects), never
        // where they stand, which the work writes.
        var startedIn = directory;
        var holder = objects is not null && !pins.Covers(directory) ? pins.TreeHolding(objects) : null;
        var apart = holder is not null;
        directory = holder ?? directory;

        if (!pins.Covers(directory))
        {
            return objects is not null && pins.Reaches(objects) ? new GitMet(null, ObjectsUnmet(arguments, startedIn, objects)) : default;
        }

        var pinned = pins.Above(directory, fileSystem);

        // Where no open waits (Windows), a git of the tool's meets a pinned tree as it stands - nothing there holds it - but
        // where it would read what the work wrote, or write through what the work made: in a repository of its own, whose
        // configuration is the work's (GitDirectoryPin.GitMirrored), or at a .git the tool neither made nor pinned, refused;
        // a git that opens names of a sealed tree the work writes (overWritten, below); and an init, which makes a repository
        // in the tree. Each is met as on every system. Below a pinned root git is
        // never left to find its repository itself, which a .git the work made there since the judgement would be: it is
        // given the git directories the judgement found, the sealed ones as they stand (Sealed); at the root they are given
        // as the pins give them (GitOwnSettings.Apply). A sealed tree whose alternates name objects a live launch's work may
        // write is met over its mirror too, whose alternates name the mirror's own of them (GitDirectoryPins.BorrowsWritten).
        var borrows = !waits && !makes && pinned is { Refused: null, Pin: { GitMirrored: false } lending } && pins.BorrowsWritten(lending, fileSystem);
        var kind = apart ? GitVerbKind.Reader : KindOf(arguments, objects is not null);

        // What the command line of a verb that opens no name of the work tree of its own names for it to open - a file, a
        // repository at a path (GitVerbClasses.NamingForms) - meets the sync its names need: a name of the tree over the
        // mirror's work tree, synced and listed as a writer's; one that leads out of the tree from where it is asked, which git
        // over the mirror would find elsewhere, or one named whole in a place the work writes, which git would open as it
        // stands, refused. A git apart names what it opens where it runs, in a repository of its own. The repositories it
        // reaches by its remotes are git's own answer (RemotesAsked, GitRemotes), asked of git here, as this git would be
        // met, only where its command line asks any and the tree is not refused: so a fetch of origin meets the git
        // directories alone where origin's address is not the tree's. A sync may carry a configuration the work changed since,
        // so they are asked again where what it names is weighed last (SyncedAsync), over the mirror git then reads.
        var remotesAsked = apart || pinned.Pin is null ? null : RemotesAsked(arguments);
        var remotesReached = remotesAsked is null || pinned.Pin is not { } reachIn
            ? null
            : await reach(remotesAsked, LegacyOf(reachIn.CommonDirectory), null).ConfigureAwait(false);
        var placing = new GitPlacing(Platform.GitHome.Of(_environment, fileSystem.DirectoryExists), FollowedOn(fileSystem), fileSystem.Opened, fileSystem.KindOf, fileSystem.IsSpecialFile, _platform.Current == PlatformId.Windows);
        var naming = apart || pinned.Pin is not { } namedIn
            ? default
            : Naming(arguments, directory, namedIn.Tree, pins.Written(), remotesReached, placing, namedIn.CommonDirectory);

        // A verb that opens no name of the work tree - a treeless one whose command line names nothing of the tree, and a hash
        // of files of the caller's own outside the tree, read unfiltered - meets the mirror of the git directories alone: the
        // work tree's neither synced nor listed, so a fold that hashes k merged files costs k syncs of the git directory and
        // the tree once, never k times the tree. A verb that reads the git directory alone and names a file of the tree meets
        // the tree's sync as a writer does.
        var opensNoTree = kind is GitVerbKind.Treeless && !naming.Tree || pinned.Pin is { } hashedIn && HashesNoTreeFile(arguments, directory, hashedIn.Tree);
        var readsNamed = naming.Tree && kind is GitVerbKind.Reader;

        // Whether git opens names of the work tree that the work could have swapped a junction in on the way to, where no open
        // waits: a git that writes the tree or what its command line names, or reads a file of the tree its command line names.
        var meetsTree = readsNamed || !opensNoTree && kind is GitVerbKind.Writer or GitVerbKind.Treeless;

        // Where no open waits, such a git in a tree whose git directories the isolation seals and whose work tree the work
        // writes - a person's linked worktree, a submodule's in it (GitDirectoryPins.WorkWrites, the
        // one answer to whether the work writes a place) - meets it over its mirror as in a repository of its own: its work
        // tree the mirror's, what it did carried back through held directories, so no write of it follows what the work
        // swapped in; and so does a git of a verb the tool has not classed, which is refused there as over every mirror. A
        // question there reads the tree itself, with the sealed git directories as they stand.
        var overWritten = !waits && !makes && (kind is null || meetsTree)
            && pinned is { Refused: null, Pin: { GitMirrored: false } sealedWritten } && pins.WorkWrites(sealedWritten.Tree);

        // Such a question over the tree itself has git look at what each .git in it names, to tell whether a repository stands
        // there: at another machine's share, which the work can name in one. Where one does, the question is met over the
        // mirror of the tree as well, which holds none that leads out of it (GitPointers).
        var strays = !waits && !makes && !apart && !opensNoTree && kind is GitVerbKind.Question && GitVerbClasses.LooksForRepositories(arguments, GitHooks.SubcommandAt(arguments))
            && pinned is { Refused: null, Pin: { } walked } && await LeadsAwayAsync(walked, arguments, nested, pins, unentered, cancellationToken).ConfigureAwait(false);

        if (!waits && !makes && !borrows && !overWritten && !strays && !ReadsTheWorks(pinned))
        {
            // As it stands, a repository git reaches in a place the work writes is opened under that repository's
            // configuration and, for a push, its hooks, and a file it names there is the work's to choose: each refused, and
            // each by way of such a place, as over a mirror, on every system.
            if (naming.Standing is { } standing)
            {
                return new GitMet(null, $"{RefusedOver(arguments, directory)}: {standing}");
            }

            return pinned.Pin is { } sealedPin && pins.Of(directory) is null ? new GitMet(Sealed(sealedPin, directory, nested), null) : default;
        }

        switch (kind)
        {
            case null:
                return new GitMet(
                    null,
                    $"{RefusedOver(arguments, directory)}: its verb is "
                    + "none that the tool has classed by what it opens - a question, one that opens no name of the work tree, or one "
                    + "that writes it - and a git of the tool's meets such a tree by a classed verb alone");
        }

        if (pinned.Refused is { } refused)
        {
            return new GitMet(null, refused);
        }

        if (pinned.Pin is not { } pin || (!waits && !makes && !borrows && !overWritten && !strays && !pin.GitMirrored))
        {
            return default;
        }

        // A verb of worktrees that writes their records - which name the git directory each worktree's .git leads to - runs
        // where it is asked with the tree's pinned git directories, whose records the isolation seals: over the mirror, a
        // worktree it made would name the mirror's. Where the work writes them, the tool mirrors no linked worktree, and none
        // runs there.
        var lists = Lists(arguments);

        if (lists is false)
        {
            return pin.GitMirrored ? new GitMet(null, NoWorktree(arguments, directory)) : default;
        }

        // An init makes a repository where it is asked, never in the tree, which the work could write: in the mirror, which the
        // isolation seals, with no git directory given - a mirror's given would stand in for the one it makes - and carried into
        // the tree as every writer's work is, by the way back (TreeMirror.SyncBack), a repository's files by git's own lock
        // protocol; refused where the repository it makes would be anywhere else. Where no work tree is mirrored, the mirror
        // holds no repository the tree holds to make again: one that stands where it would make one is refused.
        var target = string.Empty;

        if (makes && (Unmade(arguments, directory, pin.Tree, out target) ?? Linked(target) ?? (waits ? null : Standing(target))) is { } unmade)
        {
            return new GitMet(
                null,
                $"{RefusedOver(arguments, directory)}: a repository is made "
                + $"there in the tree's mirror, which the isolation seals, and carried into the tree, and {unmade}");
        }

        // The work tree is mirrored where an open can wait; and where none can, for a git that meets the tree's names
        // (meetsTree) in a repository of its own, whose tree the work writes, or in a sealed tree the work writes
        // (overWritten): its writes go to the mirror's work tree and come back through held directories, and what it reads is
        // the mirror's, never through a junction the work swapped in for a directory of its tree, which git's own look at a
        // path and its open of it by name leave room for.
        // So is it for a question in a tree where something would lead git to another machine (strays).
        var mirrorsTree = waits || strays || !makes && (pin.GitMirrored || overWritten) && meetsTree;

        if (NotMet(naming) is { } unnamed)
        {
            return new GitMet(null, $"{RefusedOver(arguments, directory)}: {unnamed}");
        }

        // A repository of its own is mirrored in the place of the launch's tree it is met below, which the isolation hides,
        // that tree's mirror held first: its hold clears what a crash left in the place, nested mirrors among it. One tree,
        // one lock, whatever pin led there - named by its git directory whole as the system names it (LockOf, MirrorLock): a
        // submodule's or a linked worktree's its own, met below a launch's tree or pinned as one; and a nested mirror held
        // under the lock of the place it is kept in, the launch's, and its own tree's lock beside it - the one a pin of that
        // tree of its own takes - so no two gits carry what they did into one tree under two locks.
        var launch = pin.From ?? pin;
        var launchPlace = Path.Join(launch.GitDirectory, PlaceName);
        var nestedOwn = pin is { GitMirrored: true, From: not null };
        var place = nestedOwn
            ? Path.Join(launchPlace, TreeMirror.Below, HeldDirectory.ShortKeyOf(pin.Tree))
            : Path.Join(pin.GitDirectory, PlaceName);
        var locked = LockOf(Native, nestedOwn ? launch.GitDirectory : pin.GitDirectory);
        var treeLock = nestedOwn ? LockOf(Native, pin.GitDirectory) : null;
        var held = HeldFor(pin, place, locked, pins);

        if (!string.Equals(held.Tree, pin.Tree, PathCase.Compared))
        {
            return new GitMet(
                null,
                $"'{pin.GitDirectory}' is the git directory of '{held.Tree}' as well as of '{pin.Tree}', and its mirror is the first's: "
                + $"no git of the tool's is run over '{pin.Tree}'");
        }

        // A verb that reads the git directory alone, a listing of the worktrees among them and a hash of files outside the
        // tree into a store of its own, meets the work tree's mirror only where it is asked below the tree's root, so its path
        // from the root is the tree's, or where its command line names a file of the tree (readsNamed).
        var reads = kind is GitVerbKind.Reader || lists is true || opensNoTree && kind is GitVerbKind.Question;

        // A git that reads the place - a question, a reader - brings the mirror up to date and writes nothing else there.
        var readsAlone = reads || kind is GitVerbKind.Question;

        // Whatever writes a mirror holds its place's lock alone - its hold, its sync, a writer to its sync back - in this
        // process as in another, and a git that reads it holds the lock beside the others that read: nothing syncs into what
        // git is reading or writing, and no process finishes another's live sync back or clears a mirror under its git. A
        // git that reads takes its shared hold once its sync's exclusive one is let go, and where the stamp it then reads
        // counts a holder that wrote the place since its own (MirrorLock.Writes) - a mirror made again, a git that wrote -
        // what it synced is not what git would read, and it meets the place again, holding that round's exclusive hold through
        // its git: no holder comes between, so it meets the place twice at most however many come and go. One that only
        // brought the mirror up to date between - another question's sync - leaves a mirror as fresh as its own, and it reads
        // it: concurrent questions sync once each.
        for (var round = 0; ; round++)
        {
            var exclusive = await MirrorLock.TakeAsync(Native, pins.LocksIn(fileSystem), locked, shared: false, Waits.Told, () => Waiting?.Invoke(pin.Tree), cancellationToken).ConfigureAwait(false);
            MirrorLock? ownHold = null;
            var handed = false;
            long writes;
            GitMet met;

            try
            {
                if (treeLock is not null)
                {
                    ownHold = await MirrorLock.TakeAsync(Native, pins.LocksIn(fileSystem), treeLock, shared: false, Waits.Told, () => Waiting?.Invoke(pin.Tree), cancellationToken).ConfigureAwait(false);
                }

                // Where another holder wrote the place since this process last did, what this process's mirrors of it knew is no
                // more - its walk's records, its copy of the index, a nested mirror's very directories - and each is made again;
                // the stamp written anew now, so every other holder knows the same of its own, counting a write where a mirror is
                // made - none held yet, or one dropped just now - or the git writes.
                var stamps = _stamps.GetOrAdd(locked, _ => new Stamped());

                // So is one whose place is gone: its repository was taken away, and one stands at its path again.
                var dropped = !string.Equals(exclusive.Stamp, stamps.Last, StringComparison.Ordinal)
                    || (held.GitPath is { } mirrored && fileSystem.KindOf(mirrored) != PathKind.Directory);

                if (dropped)
                {
                    foreach (var one in _mirrors.Values.Where(one => string.Equals(one.Locked, locked, PathCase.Compared)))
                    {
                        one.Drop();
                    }
                }

                var launchHeld = nestedOwn ? HeldFor(launch, launchPlace, locked, pins) : null;
                stamps.Last = exclusive.Restamp(writes: !held.Holds || launchHeld is { Holds: false } || !readsAlone);
                writes = exclusive.Writes;

                // A git that writes the tree through the launch's mirror writes it for whoever knows it by its own place too: a mirror of its own, and a removal that asks what wrote it since (WritesAsync).
                if (!readsAlone)
                {
                    _ = ownHold?.Restamp(writes: true);
                }

                if (launchHeld is not null)
                {
                    _ = launchHeld.Mirror();
                    HeldDirectory.Hold(Native, launchPlace, Path.Join(launchPlace, TreeMirror.Below), make: true).Dispose();
                }

                var holds = new PlaceHolds(exclusive, ownHold);
                met = await MetAsync(held.Mirror(), holds, last: round > 0).ConfigureAwait(false);
                handed = met.Back is not null;

                // A git that reads, meeting the place again, holds this round's hold through its git.
                if (!handed && round > 0 && (met.Over is not null || met.Objects is not null))
                {
                    handed = true;
                    met = met with
                    {
                        Back = () =>
                        {
                            holds.Dispose();
                            held.Let();
                            return null;
                        },
                    };
                }
            }
            finally
            {
                if (!handed)
                {
                    ownHold?.Dispose();
                    exclusive.Dispose();
                    held.Let();
                }
            }

            // A git that reads the mirror holds its place's lock beside the others that read, until it has run: one apart, which
            // reads its objects alone, among them.
            if ((met.Over is null && met.Objects is null) || handed)
            {
                return met;
            }

            if (Between is { } between)
            {
                await between(pin.Tree).ConfigureAwait(false);
            }

            var reading = await MirrorLock.TakeAsync(Native, pins.LocksIn(fileSystem), locked, shared: true, Waits.Told, () => Waiting?.Invoke(pin.Tree), cancellationToken).ConfigureAwait(false);
            var readingHanded = false;

            // The hold is let go on every way out but the one that hands it to git's run - a refusal, another's write between,
            // and a fault or a stop while what the command line names is weighed again, its repositories asked of git anew.
            try
            {
                if (reading.Writes == writes)
                {
                    // Another's sync may have come between this one's and the hold: what the command line names is weighed again
                    // where git works, which nothing changes now until git has run.
                    if (met is { Over: { } over, Answered: { } answers } && await SyncedAsync(over, answers, last: true).ConfigureAwait(false) is { } unsynced)
                    {
                        return new GitMet(null, unsynced);
                    }

                    readingHanded = true;

                    return met with
                    {
                        Back = () =>
                        {
                            reading.Dispose();
                            return null;
                        },
                    };
                }
            }
            finally
            {
                if (!readingHanded)
                {
                    reading.Dispose();
                }
            }
        }

        // What the command line names, read from where git is asked or the tree's top, git reads where it works - over the
        // mirror, the mirror's work tree as the sync left it, whose names the work cannot change; else the tree as it stands
        // then (NotMet) - so it is weighed there, never by the tree as it stood before the sync: once the sync is done and the
        // hold is git's through its run, and again by a git that reads once it holds the place beside others, as another's
        // sync may come between. The repositories it reaches are asked again where it is weighed last, under the hold git runs
        // in (last) - over the mirror git reads, whose configuration the sync may have carried changed since they were first
        // asked - and one that is now of the tree, where none was when the tool chose how to sync the tree's mirror, refused,
        // as no sync was chosen for it. Why it cannot be met, said as git's answers name the tree; null where it can.
        async Task<string?> SyncedAsync(GitOver over, GitAnswered answered, bool last)
        {
            var reached = last && remotesAsked is not null
                ? await reach(remotesAsked, LegacyOf(over.CommonDirectory), over).ConfigureAwait(false)
                : remotesReached;
            var weighed = Naming(arguments, over.Directory, over.WorkTree, pins.Written(), reached, placing, over.CommonDirectory, synced: true);

            return (NotMet(weighed) ?? (mirrorsTree && weighed.Tree && !naming.Tree ? ReachedAnew : null)) is { } refused
                ? $"{RefusedOver(arguments, directory)}: {answered.Of(refused, null)}"
                : null;
        }

        // Why what the command line names cannot be met where git works: over the mirror's work tree - the tree mirrored, or an
        // init's (MetAsync's GitOver) - held to it; over the tree itself, where its names stand as the work leaves them, as it
        // stands: a place the work writes, or one reached by way of one, wherever it is read from.
        string? NotMet((bool Tree, string? Refused, string? Standing) weighed) => mirrorsTree || makes ? weighed.Refused : weighed.Standing;

        // 'last': whether git runs under this round's hold whatever it is, a second round's.
        async Task<GitMet> MetAsync(TreeMirror mirror, PlaceHolds exclusive, bool last)
        {
            // What a sync back a crash left part way could not carry, said once.
            if (!held.FinishedTold)
            {
                held.FinishedTold = true;

                foreach (var left in mirror.Finished)
                {
                    say(NotCarried(pin.Tree, left));
                }
            }

            mirror.SyncGit(cancellationToken, pin.GitMirrored);

            // The work tree is mirrored where it is (mirrorsTree). Elsewhere git is given the tree itself, and an init the
            // mirror's work tree made anew holding the directories on the way to where it is asked and to what it makes.
            var synced = mirrorsTree && (!(reads || opensNoTree) || readsNamed || Relative(directory).Length > 0);

            if (synced)
            {
                mirror.Sync(cancellationToken);
            }
            else if (!waits && makes && mirror.Way([Below(directory) ?? string.Empty, Below(target) ?? string.Empty]) is [var reached, _]
                && reached != (Below(directory) ?? string.Empty).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Length)
            {
                return new GitMet(
                    null,
                    $"{RefusedOver(arguments, directory)}: a repository is made "
                    + "there in the tree's mirror, and the way to it holds a link, a hidden place or what is no directory, which the mirror holds none of");
            }

            // What a configuration the tool made does not carry that a reader of the repository would miss, said once a set.
            Narrowed(held, mirror, pin.Tree, say);

            // A configuration the tool made - the work's made safe, or the person's made whole - is the tool's file: a write
            // would answer done, and no sync back carries it.
            if ((pin.GitMirrored || mirror.ConfigurationMade) && WritesConfiguration(arguments))
            {
                return new GitMet(
                    null,
                    $"{RefusedOver(arguments, directory)}: it writes a "
                    + "configuration, and git there reads the one the tool made of the repository's, which no write reaches");
            }

            // The tool mirrors no linked worktree of a repository of its own, and leaves the records of its linked worktrees
            // out, which are the work's: a listing of its worktrees is answered over the mirror only where it records none, as
            // an agent's repository does, whose worktrees/ the isolation made empty to seal it.
            if (lists is true && pin.GitMirrored && mirror.LeavesARecordOut())
            {
                return new GitMet(null, NoWorktree(arguments, directory)) { WorktreesUntold = true };
            }

            if (InMirror(directory) is not { } asked)
            {
                return new GitMet(null, $"'{directory}' is not in the tree '{pin.Tree}', whose mirror a git of the tool's is run over");
            }

            // An index the caller named at or below a pinned git directory is the one of the same name in that directory's
            // mirror: git opens no name of a pinned git directory, and what it writes there comes back by the way back.
            var callerIndex = index is null ? null : Mapped(index, pin.GitDirectory, mirror.GitDirectoryPath) ?? Mapped(index, pin.CommonDirectory, mirror.GitPath);

            // The objects a store of the question's own reads beside its own, the repository's, as the mirror of its git
            // directories holds them: git opens no name of a pinned git directory, nor of a pinned tree, whatever the caller named.
            var alternate = objects is null ? null : Mapped(objects, pin.GitDirectory, mirror.GitDirectoryPath) ?? Mapped(objects, pin.CommonDirectory, mirror.GitPath);

            if (objects is not null && alternate is null && pins.Reaches(objects))
            {
                return new GitMet(null, ObjectsUnmet(arguments, startedIn, objects));
            }

            // A git apart reads the mirror's objects alone, where it runs, with its repository its own.
            if (apart)
            {
                return new GitMet(null, null) { Objects = alternate };
            }

            // Every answer as the tree's and its git directories': the mirror's work tree and the mirrors of the git directories
            // named by either spelling - as made, and as the system names each, which git names a directory by - as the tree's
            // own, and each copy of a file the configuration includes as that file, the longest first.
            using var top = HeldDirectory.Hold(Native, mirror.Path, mirror.Path, make: false);
            using var common = HeldDirectory.Hold(Native, mirror.GitPath, mirror.GitPath, make: false);
            using var own = HeldDirectory.Hold(Native, mirror.GitDirectoryPath, mirror.GitDirectoryPath, make: false);
            // A listing names the main worktree by the common directory: its parent where that is called .git, which the mirror
            // of it is not, and the directory itself otherwise. Read here as git says it of the tree's own.
            var shared = lists is true && Path.GetFileName(pin.CommonDirectory) == ".git" ? Path.GetDirectoryName(pin.CommonDirectory)! : pin.CommonDirectory;
            var answered = new GitAnswered(
            [
                new(mirror.Path, pin.Tree), new(top.FinalPath(), pin.Tree),
                new(mirror.GitPath, shared), new(common.FinalPath(), shared),
                new(mirror.GitDirectoryPath, pin.GitDirectory), new(own.FinalPath(), pin.GitDirectory),
                .. mirror.Included,
                .. mirror.Borrowed,
            ]);

            // Where git works over the mirror: the git directories' mirrors, the index of the one of the tree's own git directory;
            // the mirror's work tree where it is mirrored, or an init's, and the tree itself where it is not.
            var over = mirrorsTree || makes
                ? new GitOver(mirror.Path, asked, Path.Join(mirror.GitDirectoryPath, Index), mirror.GitDirectoryPath, mirror.GitPath, pin.GitMirrored, makes)
                : new GitOver(pin.Tree, directory, Path.Join(mirror.GitDirectoryPath, Index), mirror.GitDirectoryPath, mirror.GitPath, pin.GitMirrored);

            // Another tree of the repository inside this one is told from this one's own files, as the index holds none of them.
            if (synced)
            {
                mirror.StandIn(mirror.WorktreesInside is [_, ..] inside ? await indexed(over, inside).ConfigureAwait(false) : System.Collections.ObjectModel.ReadOnlySet<string>.Empty);
            }

            // Weighed last here where git runs under this hold - a writer's, handed through its git, or a second round's; a first
            // round's reader, a question among them, is weighed again once it holds the place beside others.
            if (await SyncedAsync(over, answered, last || (!reads && kind is GitVerbKind.Writer or GitVerbKind.Treeless)).ConfigureAwait(false) is { } unsynced)
            {
                return new GitMet(null, unsynced);
            }

            if (reads)
            {
                return new GitMet(over, null) { Answered = answered, Index = callerIndex, Objects = alternate };
            }

            if (kind is GitVerbKind.Writer or GitVerbKind.Treeless)
            {
                // Over the mirror, every entry the mirror leaves out left out of what stages from the work tree, and what git did
                // carried back to the tree and to its git directory. Weighed against what git can name of it alone: nothing
                // inside a git directory the mirror holds is a path.
                var leftOut = mirror.LeftOut;
                var staging = Staged(arguments, mirror.LeftOutNamed, Relative(directory), mirror.Pathspecs);

                if (staging.Refused is { } unstaged)
                {
                    return new GitMet(null, unstaged);
                }

                // The mirror's work tree is weighed only where git works over it: never for a verb that opens no name of it,
                // nor where git is given the tree itself.
                var baseline = mirror.Listed(cancellationToken, tree: !opensNoTree && (mirrorsTree || makes));

                return new GitMet(over, null)
                {
                    Answered = answered,
                    Index = callerIndex,
                    Objects = alternate,
                    Arguments = staging.Arguments,
                    Before = staging.Before,
                    Back = () => Back(held, exclusive, mirror, baseline, leftOut, pin.Tree, fileSystem, say),
                };
            }

            // Where the tree itself is git's work tree, a question reads the index of the mirror of its git directory - the
            // tree's own, linked, whose files no link moved - and writes none (--no-optional-locks); a nested repository's files
            // are listed from the tree itself, by the index the caller names.
            if (!mirrorsTree)
            {
                LeftOutSaid(held, mirror, pin.Tree, fileSystem, say);

                return new GitMet(nested is null ? over : over with { WorkTree = nested.WorkTree, IndexPath = nested.Index }, null) { Answered = answered, Index = callerIndex, Objects = alternate };
            }

            var copy = mirror.TakeIndex();
            over = over with { Directory = mirror.Path, IndexPath = copy.Path };

            // What the mirror leaves out is never answered as gone: marked in the copy before its refresh, which then leaves
            // it too, and in an index the caller names for the tree, which git then reads instead; and said.
            await Unmet(held, mirror, copy.Fresh, over, nested is null ? callerIndex ?? index : null, pin.Tree, fileSystem, mark, say).ConfigureAwait(false);

            if (copy.Fresh)
            {
                await refresh(over).ConfigureAwait(false);
            }

            if (nested is null)
            {
                return new GitMet(over with { Directory = asked }, null) { Answered = answered, Index = callerIndex, Objects = alternate };
            }

            // A nested repository's files listed by the tree's git: its work tree as the mirror holds it, and the index the
            // caller names - a copy of its own, or the repository's own, a submodule's, which the tool never writes. Nothing is
            // marked in it: a nested listing lists the index's entries as it holds them (ls-files --cached, --stage) and only
            // the files it does not hold from the work tree, so an entry the mirror leaves out is listed as the index holds it.
            return InMirror(nested.WorkTree) is { } nestedTree
                ? new GitMet(over with { Directory = asked, WorkTree = nestedTree, IndexPath = nested.Index }, null) { Answered = answered, Index = callerIndex, Objects = alternate }
                : new GitMet(null, $"the repository at '{nested.WorkTree}' is not in the tree '{pin.Tree}', whose mirror a question of the tool's is asked over");

            // A path of the tree as it stands in the mirror; null where it is no path of the tree.
            string? InMirror(string path)
                => Below(path) is { } below ? below.Length == 0 ? mirror.Path : Path.GetFullPath(Path.Join(mirror.Path, below)) : null;
        }

        // Why an init may not make its repository at 'at' where no work tree is mirrored: a repository stands there, which the
        // mirror does not hold - the init would make one anew, and the way back carry it over that one's files.
        string? Standing(string at)
            => pins.Above(at, fileSystem).Pin is { } there && string.Equals(there.Tree, at, PathCase.Compared)
                ? $"'{at}' holds a repository already, which no mirror holds where no open waits, so none is made there again"
                : null;

        // The way from the tree's root to where an init makes its repository, as the system has it - walked by handles held
        // from the root, never by its names alone (Unmade): a link on it, one the work made, would lead git wherever it leads -
        // into a git directory, out of the tree - over the mirror, which holds the tree's links as links, as where it stands.
        string? Linked(string at)
        {
            try
            {
                return UnfollowedFiles.LinkOnTheWay(fileSystem, pin.Tree, at, itself: true) is { } link
                    ? $"'{link}', on the way to '{at}', is a link, which git would follow wherever it leads - into a git directory, or out of the tree"
                    : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A file failure the harness met in the tree it mirrors is its own, never git's refusal over the mirror.
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"the way to '{at}', where git would make a repository in the tree's mirror, could not be held from the tree's root: {why}");
            }
        }

        // A path of the tree from its root, by its names; null where it is no path of the tree.
        string? Below(string path)
        {
            var below = Path.GetRelativePath(pin.Tree, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));

            return below == "." ? string.Empty
                : below.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(below) ? null
                : below;
        }

        // The directory asked in from the tree's root, its names parted by '/'.
        string Relative(string path) => PathContainment.Forward(Below(path) ?? string.Empty);
    }

    /// <summary>
    /// Why a git of the tool's is refused that starts in, or whose own options name (<see cref="NamedPlaces"/>), a place an
    /// isolated launch's work writes that no pinned tree covers (<see cref="GitDirectoryPins.Writing"/>,
    /// <see cref="WrittenAnswer.Holding"/>), or one where that
    /// cannot be told, as where it leads cannot - hooked or not, met over a mirror or not; null where it meets none. A
    /// repository git finds or is named there is the work's own - one it may make there at any time, its configuration and
    /// hooks its to write - which no git of the tool's runs in: the one rule every git of the tool's meets before any other
    /// (<see cref="GitClient"/>), so no caller runs one there. A launch whose work runs without the isolation refuses none by
    /// itself, though its work is taken to write every place where a git directory is sealed or an object store trusted
    /// (<see cref="GitDirectoryPins.WorkWrites"/>): under <c>preferred</c> the work's own commands run with the user's whole
    /// rights already, and under <c>required</c> nothing the agent writes is built, tested or run, and no tool of its writes
    /// a <c>.git</c> at any depth (<see cref="Agents.Policy.AgentPolicy.GitsOwnRule"/>).
    /// </summary>
    /// <param name="pins">The pins; none where null.</param>
    /// <param name="directory">The directory git is run in.</param>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    internal static string? InTheWorks(GitDirectoryPins? pins, string directory, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (pins is null)
        {
            return null;
        }

        foreach (var place in (IEnumerable<string>)[directory, .. NamedPlaces(arguments, directory).Select(one => one.Place)])
        {
            // One the isolation this process runs in was made over is met as the work's own git meets it there, held as it is.
            if (pins.Covers(place) || pins.Holds(place))
            {
                continue;
            }

            var written = pins.Writing(place);

            // Where it leads cannot be told, so whether the work writes it cannot be: refused, as one it writes is, saying so.
            if (written.Untold is { } untold)
            {
                return $"{RefusedIn(arguments, directory)}: {untold}, and no git of the tool's runs where the work may make a "
                    + "repository of its own";
            }

            if (written.Holding is { } holding)
            {
                return $"{RefusedIn(arguments, directory)}: '{place}' is at or below '{holding}', a "
                    + "place an isolated agent's work writes that no pinned tree covers - a repository git finds or is named there "
                    + "is the work's own, which it may make at any time, its configuration and hooks the work's to write, and no "
                    + "git of the tool's runs in one";
            }
        }

        return null;
    }

    /// <summary>
    /// Why a git whose store of the question's own would read <paramref name="objects"/> beside its own is refused: a place of
    /// a tree an isolated agent works over, or of its git directories, that no mirror of the repository it is met for stands
    /// in for - git would open it as the work left it.
    /// </summary>
    private static string ObjectsUnmet(IReadOnlyList<string> arguments, string directory, string objects)
        => $"{RefusedIn(arguments, directory)}: the objects its store of the question's own would read "
            + $"beside its own are '{objects}', a place of a tree an isolated agent works over that no mirror of the repository it "
            + "is met for stands in for, which git would open as the work left it";

    /// <summary>
    /// <paramref name="path"/> under the same name in <paramref name="mirror"/> where it is at or below
    /// <paramref name="directory"/>, as the system compares names; null where it is not.
    /// </summary>
    private static string? Mapped(string path, string directory, string mirror)
    {
        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.TrimEndingDirectorySeparator(directory);

        return PathContainment.IsInsideOrSame(root, whole, PathCase.Compared)
            ? Path.Join(mirror, Path.GetRelativePath(root, whole) is "." ? string.Empty : Path.GetRelativePath(root, whole))
            : null;
    }

    /// <summary>
    /// Where a git below the root of <paramref name="pin"/>'s tree runs where no work tree is mirrored and its git directories
    /// are sealed: the tree itself its work tree, in <paramref name="directory"/>, with the pin's git directories and index
    /// as they stand given by name (<see cref="GitOver.Given"/>), so git finds no repository itself - a nested repository's
    /// listing (<paramref name="nested"/>) its work tree and the index the caller names.
    /// </summary>
    private static GitOver Sealed(GitDirectoryPin pin, string directory, NestedRepository? nested)
    {
        var over = new GitOver(pin.Tree, directory, Path.Join(pin.GitDirectory, Index), pin.GitDirectory, pin.CommonDirectory);

        return nested is null ? over : over with { WorkTree = nested.WorkTree, IndexPath = nested.Index };
    }

    /// <summary>
    /// Whether a git met at <paramref name="at"/> would read what the work wrote: in a repository of its own, whose
    /// configuration is the work's (<see cref="GitDirectoryPin.GitMirrored"/>), or at a <c>.git</c> the tool neither made nor
    /// pinned (<see cref="GitPinnedAt.Refused"/>).
    /// </summary>
    private static bool ReadsTheWorks(GitPinnedAt at) => at.Refused is not null || at.Pin is { GitMirrored: true };

    /// <summary>The options of <c>git hash-object</c> that open no name of the work tree, nor read any rule from it.</summary>
    private static readonly HashSet<string> HashingAlone = ["-w", "--no-filters", "--literally", "--stdin"];

    /// <summary>
    /// Whether <paramref name="arguments"/> run <c>git hash-object</c>, in <paramref name="directory"/>, of files that open no
    /// name of the tree <paramref name="tree"/>: read unfiltered (<c>--no-filters</c>), so no attribute file of the work tree
    /// is read; each named on the command line whole and outside the tree, or the bytes read from the input; and no option but
    /// those (<see cref="HashingAlone"/>) and <c>-t</c> with its type. Paths read from the input are named nowhere to weigh, so a
    /// hash that reads them is none.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="tree">The pinned tree's root.</param>
    internal static bool HashesNoTreeFile(IReadOnlyList<string> arguments, string directory, string tree)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var at = GitHooks.SubcommandAt(arguments);

        if (at < 0 || at >= arguments.Count || arguments[at] != "hash-object")
        {
            return false;
        }

        var unfiltered = false;
        var stdin = false;
        var files = 0;
        var paths = false;

        for (var i = at + 1; i < arguments.Count; i++)
        {
            var word = arguments[i];

            if (!paths && word == "--")
            {
                paths = true;
            }
            else if (!paths && word == "-t" && i + 1 < arguments.Count)
            {
                i++;
            }
            else if (!paths && word.StartsWith('-'))
            {
                if (!HashingAlone.Contains(word))
                {
                    return false;
                }

                unfiltered |= word == "--no-filters";
                stdin |= word == "--stdin";
            }
            else if (!Path.IsPathFullyQualified(word)
                || PathContainment.IsInsideOrSame(Path.TrimEndingDirectorySeparator(tree), Path.GetFullPath(word, directory), PathCase.Compared))
            {
                return false;
            }
            else
            {
                files++;
            }
        }

        return unfiltered && (files > 0 || stdin);
    }

    /// <summary>
    /// The remote git's legacy files keep by a name in the repository whose common directory is <paramref name="common"/>
    /// (<see cref="GitRemotes.Legacy"/>) - a pinned tree's, or its mirror's, which git over the mirror reads: its
    /// <c>remotes/&lt;name&gt;</c> and <c>branches/&lt;name&gt;</c>, each held by its handle as every file of a git directory
    /// the tool reads is (<see cref="GitDirectoryFiles"/>), read where a name is asked; none by a name the system names no
    /// file by, as git opens none; null where one is there and could not be read, which leaves what the name reaches unknown.
    /// </summary>
    private Func<string, GitLegacyRemote?> LegacyOf(string common)
        => name =>
        {
            if (HeldDirectory.NotOneNameHere(name))
            {
                return new GitLegacyRemote(false, []);
            }

            try
            {
                return GitRemotes.Legacy(directory => GitDirectoryFiles.Read(() => fileSystem.Hold(common, Path.Join(common, directory), make: false), name, out _));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        };

    /// <summary>
    /// What the command line <paramref name="arguments"/> asks of git's remotes, by its verb's grammar
    /// (<see cref="GitRepositoryWords"/>, <see cref="NamesOf"/>): git's own options before the verb; each word that names a
    /// repository, with how git looks it up - a configured remote or group alone where an option says so; the option given
    /// that reaches every remote; and where no word names one - or, for a <c>remote update</c>, whatever its words - what
    /// git reaches then. Null where it reaches none by them: a verb that reaches no repository, a subcommand not listed, or
    /// one that names none and reaches none by default.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    internal static GitRemoteAsk? RemotesAsked(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var at = GitHooks.SubcommandAt(arguments);

        if (at < 0 || at >= arguments.Count || !GitVerbClasses.NamingForms.TryGetValue(arguments[at], out var form) || form.Repository is null)
        {
            return null;
        }

        var named = NamesOf(arguments, at, form);
        GitRemoteWord[] words = [.. named.Names.Where(one => one.Lookup is not null).Select(one => new GitRemoteWord(one.Option, one.Name, one.Lookup!.Value))];
        var unnamed = named.Grammar?.Unnamed is GitRemoteDefault.Update || (words.Length == 0 && named.All is null)
            ? named.Grammar?.Unnamed ?? GitRemoteDefault.None
            : GitRemoteDefault.None;

        return words.Length == 0 && named.All is null && unnamed is GitRemoteDefault.None
            ? null
            : new GitRemoteAsk([.. arguments.Take(at)], words, unnamed, named.All, ByDefault: named.Grammar?.All is { Count: > 0 }, Push: named.Grammar?.Push is true);
    }

    /// <summary>
    /// What the names the command line <paramref name="arguments"/> gives a verb that opens no name of the work tree of its
    /// own to open (<see cref="GitVerbClasses.NamingForms"/>) need of a git of the tool's asked in <paramref name="directory"/>
    /// in the tree <paramref name="tree"/>: whether one is a name of the tree - git, run over the tree's mirror, then opens
    /// the mirror's, synced first and carried back - or the verb opens one whatever it names; why one cannot be met over the
    /// mirror, null where each can: a file's name that leads out of the tree from where git reads it - where it is asked, or
    /// the tree's top, as the form says (<see cref="GitNamedForm.From"/>), each weighed - or out of the directory of the git
    /// directory it is read from there; a repository's path out of the tree from its top, where git reads one, which git over
    /// the mirror would find elsewhere, or one git's opening of a repository takes in the mirror for what the mirror holds as
    /// the work's own files - a file not named <c>.git</c>, a directory not named <c>.git</c> that holds a <c>HEAD</c>, a
    /// link the tool did not follow; never a <c>.git</c> file the mirror judged (<see cref="GitPlaced.Entered"/>) - each placed where the system opens it (<see cref="GitLocalPlace"/>); a file named
    /// that leads to a FIFO, a device or a socket, told without opening it, which git would wait on or read what no file
    /// holds; a file named whole in a place the work writes
    /// (<paramref name="written"/>), which git would open as it stands; a repository it reaches given whole in such a
    /// place - any place git may open for it - which git opens as it stands under that repository's configuration and, for
    /// a push, its hooks; either, too, where a directory the work writes is on its way, whose names the work can change
    /// after any check, so where git opens it is the work's; a form that lets its input name what it opens; a file or a
    /// repository at a place the tool cannot work out; and repositories it reaches that are not known; and why one cannot be
    /// met as it stands, where git meets the tree so - the tree itself, never its mirror: a file it names or a repository it
    /// reaches in a place the work writes, or by way of one, wherever it is read from - the tree among them - a repository's
    /// said as over a mirror, a form that lets its input name what it opens, one at a place the tool cannot work out, or
    /// repositories it reaches that are not known, or a file that leads to a FIFO, a device or a socket. A name of a place no
    /// work writes, by no way the work writes, is git's to open as it stands, given whole - and, as it stands, read from where
    /// git reads it. Weighed again where git works once a sync is done (<paramref name="synced"/>) - over the mirror, its
    /// work tree as the sync left it, whose names the work cannot change - what is read from where git is asked or the
    /// tree's top is held to the work tree there, and what is read from a directory of the git directory to the mirror's of
    /// it. The input
    /// (<c>-</c>) a file option names - a repository named so is a path, as git reads it - and a word git's grammar reads
    /// as no repository - a refspec, a pattern, a subcommand's word (<see cref="GitRepositoryWords"/>) - name nothing; the
    /// repositories it reaches are the addresses git itself gives its remotes (<paramref name="reached"/>,
    /// <see cref="GitRemotes"/>), one git reaches by another transport than a path on this machine
    /// (<see cref="GitTransport.Of"/>) naming none.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="directory">The directory git is asked in, in the tree.</param>
    /// <param name="tree">The pinned tree's root.</param>
    /// <param name="written">
    /// What the work of the live launches writes (<see cref="GitDirectoryPins.Written"/>): each place git may open weighed
    /// whole, and each directory on the way to it as the walk reached it, a name at a time.
    /// </param>
    /// <param name="reached">
    /// What git reaches by the command line's remotes (<see cref="RemotesAsked"/>, <see cref="GitRemotes.Reached"/>); null
    /// where git was not asked, which leaves them unknown where the command line asks any.
    /// </param>
    /// <param name="placing">
    /// How the places git opens for a repository it reaches as a path, or a file it names, are worked out
    /// (<see cref="GitLocalPlace"/>): each is weighed - read from the tree's top, where git reads a relative repository's, or
    /// from where the form says git reads a file's - and one the tool cannot place is refused.
    /// </param>
    /// <param name="common">
    /// The common git directory git reads where it is asked: a name a form reads from a directory of it
    /// (<see cref="GitNameBase.GitDirectory"/>) is read from there, and held to it.
    /// </param>
    /// <param name="synced">
    /// Whether the names are weighed again where git works once a sync is done - <paramref name="directory"/>,
    /// <paramref name="tree"/> and <paramref name="common"/> where git is asked, its work tree and its common directory, over
    /// the mirror the mirror's, whose common directory (<see cref="TreeMirror.GitPath"/>) the mirror's own <c>.git</c> at its
    /// top leads a repository's opening to, as git there is given them; false for the tree before the sync.
    /// </param>
    internal static (bool Tree, string? Refused, string? Standing) Naming(IReadOnlyList<string> arguments, string directory, string tree, WorkWritten written, GitRemoteReach? reached, GitPlacing placing, string common, bool synced = false)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(placing);
        ArgumentNullException.ThrowIfNull(common);

        var at = GitHooks.SubcommandAt(arguments);

        if (at < 0 || at >= arguments.Count || !GitVerbClasses.NamingForms.TryGetValue(arguments[at], out var form))
        {
            return (false, null, null);
        }

        if (form.Always)
        {
            return (true, null, null);
        }

        var mirrorGit = synced ? common : null;
        var top = Path.TrimEndingDirectorySeparator(tree);
        var inTree = false;
        string? mirrored = null;
        string? standing = null;

        foreach (var (option, given, lookup, read) in NamesOf(arguments, at, form).Names)
        {
            if (option is not null && form.Unweighed?.Contains(option, StringComparer.Ordinal) is true)
            {
                var unweighed = $"its option '{option}' lets its input name the files it opens, which the tool cannot weigh";

                return (inTree, mirrored ?? unweighed, standing ?? unweighed);
            }

            // A repository's word names the addresses git gives it, weighed below.
            if (lookup is null)
            {
                Weighed(given, option is null ? $"it names '{given}'" : $"its option '{option}' names '{given}'", read);
            }
        }

        if (RemotesAsked(arguments) is null)
        {
            return (inTree, mirrored, standing);
        }

        if (reached is not { Unknown: null })
        {
            var unknown = $"which repositories it reaches is not known: {reached?.Unknown ?? "git was not asked"}";

            return (inTree, unknown, unknown);
        }

        foreach (var (address, said) in reached.Addresses)
        {
            if (address.Length == 0 || GitTransport.Of(address, placing.GitOnWindows) != "file")
            {
                continue;
            }

            // Every place git may open for it, worked out as git works it out (GitLocalPlace): one it cannot place refused.
            var placed = GitLocalPlace.Of(address, top, placing, mirrorGit);

            if (placed.Unplaced is { } why)
            {
                var unplaced = $"{said}, which git opens at a place the tool cannot work out: {why}";
                standing ??= unplaced;
                mirrored ??= unplaced;

                continue;
            }

            var opened = AsItStands(placed, said, ", under that repository's configuration and, for a push, its hooks");
            standing ??= opened;

            // Given whole, git opens it where it stands over a mirror too; read from the tree's top, the mirror's of it -
            // weighed whatever an earlier one said, for one that stays in the tree is met in its mirror - where git's opening
            // of a repository there takes what the mirror holds by its rules of a git directory alone (GitPlaced.Entered).
            var weighed = placed.Relative
                ? Held(placed, said, "its top, where git reads a path it reaches", "path", ofTree: true) ?? (placed.Entered is { } entered ? $"{said}, and {entered}" : null)
                : opened;
            mirrored ??= weighed;
        }

        return (inTree, mirrored, standing);

        // Where git opens a path as it stands is the work's to choose where it is a place the work writes, or is reached by
        // way of one: the work can change a name there after any check - a link put or turned, a '..' after it then landing
        // where the work likes. A place where whether the work writes it cannot be told is refused as one it writes, saying
        // so (WrittenAnswer.CannotBeTold), after any place or way known written, the cause that holds for certain.
        string? AsItStands(GitPlaced placed, string said, string after)
        {
            string? untold = null;

            foreach (var place in placed.Places)
            {
                var answer = written.Told(place);

                if (answer.Untold is null && answer.Writes)
                {
                    return $"{said}, a place an isolated agent's work writes, which git would open as it stands{after}";
                }

                untold ??= answer.Untold;
            }

            return placed.Ways.FirstOrDefault(written.Holds) is { } way
                ? $"{said}, whose way passes through '{way.Text}', a place an isolated agent's work writes, so where git would open it as it stands is the work's to choose{after}"
                : untold is not null
                    ? $"{said}, and {untold}, so where git would open it as it stands may be the work's to choose{after}"
                    : null;
        }

        // A path git reads from where it is asked, from the tree's top or from a directory of the git directory, which git over
        // the mirror reads in the mirror's: every place it may open there within it - the tree, or that directory - or refused;
        // but, over the mirror as the sync left it, the mirror of the git directories its own .git leads a repository's
        // opening to, which git there is given. Only one held to the tree is of it (ofTree).
        string? Held(GitPlaced placed, string said, string from, string noun, bool ofTree)
        {
            var outOf = new[] { placed.Whole! }
                .Concat(placed.Places.Where(place => mirrorGit is null || !PathContainment.IsInsideOrSame(mirrorGit, place, PathCase.Compared)))
                .FirstOrDefault(place => !PathContainment.IsInsideOrSame(placed.Top!, place, PathCase.Compared));

            if (outOf is null)
            {
                inTree |= ofTree;

                return null;
            }

            var within = ofTree ? "the tree" : $"'{placed.Top}'";

            return mirrorGit is null
                ? $"{said}, which leads to '{outOf}', out of {within} from {from}, and git runs over the tree's mirror, where that {noun} leads elsewhere - a {noun} out of the tree is given whole"
                : $"{said}, which leads to '{outOf}' where git works, as it stands now, out of {(ofTree ? "its work tree" : within)} from {from} - a {noun} out of the tree is given whole";
        }

        // A name the tree's mirror meets, read from where the form says git reads it (GitNameBase) - each, where it is not
        // whole - or a place git opens as it stands, given whole: placed as a repository's path is (GitLocalPlace.File). Over
        // the tree itself git opens it where it stands, whatever it is read from - weighed whatever an earlier one said, for
        // one that stays in the tree is met in its mirror.
        void Weighed(string name, string named, GitNameBase read)
        {
            if (name.Length == 0 || name == "-")
            {
                return;
            }

            var bases = new List<(string From, string Said, string Remark, bool OfTree)>();

            if (read.HasFlag(GitNameBase.Asked))
            {
                bases.Add((directory, "where it is asked", " - a file of the tree is named from where git is asked, so git opens it over the tree's mirror", true));
            }

            if (read.HasFlag(GitNameBase.Top))
            {
                bases.Add((top, "its top, where git reads that name", " - a file of the tree is named from its top, so git opens it over the tree's mirror", true));
            }

            if (read.HasFlag(GitNameBase.GitDirectory) && form.Relative is { } moved)
            {
                var within = Path.Join(common, moved.Directory.Replace('/', Path.DirectorySeparatorChar));
                bases.Add((within, "there, where git reads that name", string.Empty, false));
            }

            // Weighed from each place git may read it from: a whole name is read from none of them (GitLocalPlace.File), so it
            // is the one place from each, said as the first says it, with the remark that base adds after a whole name.
            foreach (var (from, said, remark, ofTree) in bases)
            {
                var placed = GitLocalPlace.File(name, from, ofTree ? top : from, placing);

                if (placed.Unplaced is { } why)
                {
                    var unplaced = $"{named}, which git opens at a place the tool cannot work out: {why}";
                    standing ??= unplaced;
                    mirrored ??= unplaced;

                    continue;
                }

                var special = Special(placed, named);
                standing ??= AsItStands(placed, named, string.Empty) ?? special;

                var weighed = placed.Relative ? Held(placed, named, said, "name", ofTree) : AsItStands(placed, named, remark);
                mirrored ??= weighed ?? special;
            }
        }

        // A name that leads to a FIFO, a device or a socket, told without opening it: git would wait on it, or read what no
        // file holds - over the mirror or the tree as it stands; one the tool cannot tell, refused.
        string? Special(GitPlaced placed, string named)
        {
            try
            {
                return placed.Places.FirstOrDefault(placing.Special) is { } place
                    ? $"{named}, which leads to '{place}', a FIFO, a device or a socket, which git would wait on or read what no file holds"
                    : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A file failure the harness met looking at the place is its own, never git's refusal over the mirror.
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"{named}: whether the place git opens it at is a FIFO, a device or a socket could not be told: {why}");
            }
        }
    }

    /// <summary>
    /// The path a <c>.git</c> file at a path says, as git's <c>read_gitfile</c> reads one (<see cref="GitFile.Followed"/>), read
    /// through <paramref name="files"/> as git opens it, a link on the way followed; null where no file is there, or one git
    /// takes for no path. Where it leads is the system's to say, from where git reads it (<see cref="GitLocalPlace"/>).
    /// </summary>
    /// <param name="files">Reads it.</param>
    /// <exception cref="IOException">It could not be read, or it names a path that is no UTF-8.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static Func<string, string?> FollowedOn(IFileSystem files)
        => path =>
        {
            if (!files.IsFileOrUnlooked(path))
            {
                return null;
            }

            using var opened = files.OpenRead(path);

            // One byte past what git reads tells a file git refuses from one it reads whole.
            var buffer = new byte[GitFile.Largest + 1];
            var length = 0;
            int got;

            while (length < buffer.Length && (got = opened.Read(buffer.AsSpan(length))) > 0)
            {
                length += got;
            }

            return GitFile.Followed(buffer.AsSpan(0, length));
        };


    /// <summary>
    /// The names <paramref name="arguments"/> give past their verb at <paramref name="at"/> as <paramref name="form"/> reads
    /// them (<see cref="GitNamedForm"/>), each with the option that names it - null for an operand - and how git looks it up
    /// where it names a repository, null where it names a file; and each option that lets the input name what the verb
    /// opens (<see cref="GitNamedForm.Unweighed"/>), with an empty name. A form of repositories names, besides its options',
    /// the operands its grammar reads as one (<see cref="GitRepositoryWords"/>) - counted past the values its options take, its
    /// subcommand read first where it has them - after every option, as git reads its options wherever they stand; and where
    /// one of them, before its operands or after, makes each a configured remote or group alone, every operand, so looked
    /// up; with the grammar its words were read by and the option given that reaches every remote - of such an option and
    /// its negation (<c>--no-</c> and its name, or any start of it, as git's parse-options reads one), the last given
    /// winning. Where a word starts the name of an option that takes a value without being it, which git takes for that
    /// option only where no other option it knows starts so, the operands' count from there is not known, and every operand
    /// from there on is weighed as one, whatever its options say. Linear in the words. The one reader of what the command
    /// line of a verb that opens no name of the work tree of its own names for it to open
    /// (<see cref="GitVerbClasses.NamingForms"/>).
    /// </summary>
    /// <param name="arguments">git's words, its verb at <paramref name="at"/>.</param>
    /// <param name="at">Where its verb stands.</param>
    /// <param name="form">The verb's form.</param>
    private static GitNames NamesOf(IReadOnlyList<string> arguments, int at, GitNamedForm form)
    {
        var from = form.From;
        var operands = false;
        var grammar = form.Repository;
        var counted = 0;
        string? all = null;
        var configured = false;
        var unsure = false;
        bool? relative = null;
        var names = new List<GitNamed>();
        var repositories = new List<(GitNamed Named, bool Counted)>();

        for (var i = at + 1; i < arguments.Count; i++)
        {
            var word = arguments[i];

            if (operands || word.Length < 2 || word[0] != '-')
            {
                if (form.Operands)
                {
                    names.Add(new GitNamed(null, word, null, from));
                }

                // A subcommand's word names nothing: it chooses the grammar of the words after it, a subcommand not listed none.
                if (grammar is { Subcommands: { } subcommands })
                {
                    grammar = subcommands.GetValueOrDefault(word);
                    counted = 0;
                }
                else if (grammar is not null)
                {
                    // Each operand, with whether the count makes it one: an option given anywhere may make every one so.
                    repositories.Add((new GitNamed(null, word, grammar.Lookup, from), unsure || counted == grammar.At || (grammar.Every && counted > grammar.At)));
                    counted++;
                }
            }
            else if (word is "--" or "--end-of-options")
            {
                operands = true;
            }
            else if (word[1] == '-')
            {
                // A long option, read to its exact extent - up to a '=' or the word's end - and taken for the entry of the form
                // its verb's parser reads it as (GitNamedForm.EntryOf): a whole name first, then a start where the parser
                // takes one; an option git reads whole as itself, though a listed one starts with it, names nothing.
                var name = word.Split('=', 2)[0];
                var entry = form.EntryOf(name);

                if (entry.Itself)
                {
                    continue;
                }

                if (entry.Unweighed is { } unweighed)
                {
                    names.Add(new GitNamed(unweighed, string.Empty, null, from));
                }
                else if (entry.Option is { } option)
                {
                    if (word.Length > name.Length)
                    {
                        Give(option, word[(name.Length + 1)..]);
                    }
                    else if (i + 1 < arguments.Count)
                    {
                        Give(option, arguments[++i]);
                    }
                }
                else if (entry.Relative is { } moving)
                {
                    // The option that moves where git reads the moved options' names from, or its negation: the last given wins.
                    relative = moving;
                }
                else if (grammar?.All?.FirstOrDefault(one => one.Length > 2 && one.StartsWith(name, StringComparison.Ordinal)) is { } every)
                {
                    all = every;
                }
                else if (grammar?.Configured?.Any(one => one.Length > 2 && one.StartsWith(name, StringComparison.Ordinal)) is true)
                {
                    configured = true;
                }
                else if (GitOptionSpelling.Negated(name) is { } negated && grammar?.All?.Any(one => one.Length > 2 && one.StartsWith(negated, StringComparison.Ordinal)) is true)
                {
                    // Its negation, as git's parse-options reads one of a whole name or any start of it: the last given wins.
                    all = null;
                }
                else if (GitOptionSpelling.Negated(name) is { } unset && grammar?.Configured?.Any(one => one.Length > 2 && one.StartsWith(unset, StringComparison.Ordinal)) is true)
                {
                    configured = false;
                }
                else if (word.Length == name.Length && grammar?.Unsure?.Any(one => one.Length > 2 && one.StartsWith(name, StringComparison.Ordinal)) is true)
                {
                    // Its value the next word for one git and glued alone for another: the count from here is not known.
                    unsure = true;
                }
                else if (word.Length == name.Length && grammar?.Valued.Contains(name, StringComparer.Ordinal) is true)
                {
                    // Its value the next word, which names nothing - an operand, where the count is not known.
                    i += unsure ? 0 : 1;
                }
                else if (word.Length == name.Length && grammar?.Valued.Any(one => one.StartsWith(name, StringComparison.Ordinal)) is true)
                {
                    // A start of such an option's name: the next word its value or an operand, as git's other options decide.
                    unsure = true;
                }
            }
            else
            {
                // A cluster of short options: the first that names takes the rest of the word, or the next word; so does the first
                // that takes a value naming nothing.
                for (var letter = 1; letter < word.Length; letter++)
                {
                    if (form.Options.FirstOrDefault(option => option.Name.Length == 2 && option.Name[1] == word[letter]) is { } option)
                    {
                        if (letter + 1 < word.Length)
                        {
                            Give(option, word[(letter + 1)..]);
                        }
                        else if (i + 1 < arguments.Count)
                        {
                            Give(option, arguments[++i]);
                        }

                        break;
                    }

                    all = grammar?.All?.FirstOrDefault(one => one.Length == 2 && one[1] == word[letter]) ?? all;
                    configured |= grammar?.Configured?.Any(one => one.Length == 2 && one[1] == word[letter]) is true;

                    if (grammar?.Unsure?.Any(one => one.Length == 2 && one[1] == word[letter]) is true)
                    {
                        // Its value the rest of the word where glued; alone, the next word its value for one git and an
                        // operand for another, so the count from here is not known.
                        unsure |= letter + 1 == word.Length;

                        break;
                    }

                    if (grammar?.Valued.Any(one => one.Length == 2 && one[1] == word[letter]) is true)
                    {
                        if (letter + 1 == word.Length && !unsure)
                        {
                            i++;
                        }

                        break;
                    }
                }
            }
        }

        names.AddRange(configured
            ? repositories.Select(one => one.Named with { Lookup = GitWordLookup.Configured })
            : repositories.Where(one => one.Counted).Select(one => one.Named));

        return new GitNames(names, grammar, all, configured);

        // A name an option gives, as git reads it: a pair's file after its first ':' - none where it has none, which git
        // refuses before it opens anything, and '-' a file of that name, never the input - and an OPT_FILENAME's past a
        // leading ':(optional)'; read from where the form says, or, for a name --relative-marks moves, as the last of it or of
        // its negation before it says - from both where neither was given, as the input may have said it.
        void Give(GitNamedOption option, string value)
        {
            var name = value;

            if (option.Value == GitOptionValue.Paired)
            {
                var colon = value.IndexOf(':', StringComparison.Ordinal);

                if (colon < 0)
                {
                    return;
                }

                name = value[(colon + 1)..] is var file && file == "-" ? "./-" : file;
            }
            else if (option.Value == GitOptionValue.FileNamed && value.StartsWith(OptionalFile, StringComparison.Ordinal))
            {
                name = value[OptionalFile.Length..];
            }

            var read = option.Moved
                ? relative switch
                {
                    true => GitNameBase.GitDirectory,
                    false => GitNameBase.Asked,
                    null => GitNameBase.Asked | GitNameBase.GitDirectory,
                }
                : from;

            names.Add(new GitNamed(option.Name, name, grammar?.Lookup, read));
        }
    }

    /// <summary>What git's parse-options passes over at the start of a file's name it reads as one (<see cref="GitOptionValue.FileNamed"/>).</summary>
    private const string OptionalFile = ":(optional)";

    /// <summary>
    /// Why a git is refused whose repositories, asked again once the tree's mirror was synced, are now of the tree, which none
    /// was when the tool chose how to sync that mirror for it (<see cref="MeetAsync"/>).
    /// </summary>
    private const string ReachedAnew = "the repositories it reaches, asked again once the tree's mirror was synced, are now of the tree, which none was when the tool chose how to sync that mirror for it";

    /// <summary>What a command line names past its verb (<see cref="NamesOf"/>).</summary>
    /// <param name="Names">Each name, in order: the options' and the files', then the repositories'.</param>
    /// <param name="Grammar">The grammar its repositories' words were read by - a subcommand's where it has them; null where none.</param>
    /// <param name="All">The option given with which git reaches every remote; null where none is.</param>
    /// <param name="Configured">Whether an option given makes git take each operand for a configured remote or group alone.</param>
    private sealed record GitNames(IReadOnlyList<GitNamed> Names, GitRepositoryWords? Grammar, string? All, bool Configured);

    /// <summary>One name a command line gives (<see cref="NamesOf"/>).</summary>
    /// <param name="Option">The option that names it; null for an operand.</param>
    /// <param name="Name">The name, as git opens it; empty for an option that lets the input name what the verb opens.</param>
    /// <param name="Lookup">How git looks it up where it names a repository - its grammar's; null where it names a file.</param>
    /// <param name="Read">Where git reads a file's name that is not whole from (<see cref="GitNamedForm.From"/>), each weighed.</param>
    private readonly record struct GitNamed(string? Option, string Name, GitWordLookup? Lookup, GitNameBase Read);

    /// <summary>Whether the command <paramref name="arguments"/> ask for is git's <c>init</c>, which makes a repository where it is asked.</summary>
    private static bool Makes(IReadOnlyList<string> arguments)
    {
        var at = GitHooks.SubcommandAt(arguments);

        return at >= 0 && at < arguments.Count && arguments[at] == "init";
    }

    /// <summary>The options of <c>git init</c> that take the next word as their value, where it is not given after a <c>=</c>.</summary>
    private static readonly HashSet<string> InitValued = ["-b", "--initial-branch", "--object-format", "--ref-format"];

    /// <summary>The options of <c>git init</c> that take no value, or one after a <c>=</c> alone.</summary>
    private static readonly HashSet<string> InitBare = ["-q", "--quiet", "--bare", "--shared", "--no-shared"];

    /// <summary>
    /// Why the <c>git init</c> <paramref name="arguments"/> ask for in <paramref name="directory"/>, below the pinned tree
    /// <paramref name="tree"/>, cannot be made in its mirror and carried in, said as the end of a refusal that names the place;
    /// null where it can: the repository it makes - the directory it names, from <paramref name="directory"/>, or that one -
    /// strictly below the tree's root, every option one that makes it there and reads nothing of the tree's. Refused: the
    /// tree's root, whose git directory it would make again; a place outside the tree, or named from the root of the file
    /// system, which no mirror stands in for; a place at or below a git directory, the tree's or a nested repository's, which
    /// the way back would carry the repository into; a git directory made elsewhere (<c>--separate-git-dir</c>); a template,
    /// read from a place the work could have written - an empty one, which copies nothing, alone given; and a word none of these.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="directory">The directory it is run in, whole.</param>
    /// <param name="tree">The pinned tree's root, whole.</param>
    /// <param name="target">The directory it makes the repository in, whole, as named; <paramref name="directory"/> until a word names one.</param>
    internal static string? Unmade(IReadOnlyList<string> arguments, string directory, string tree, out string target)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

        string? named = null;
        var words = arguments.Skip(GitHooks.SubcommandAt(arguments) + 1).ToList();

        for (var at = 0; at < words.Count; at++)
        {
            var word = words[at];
            var option = word.Split('=', 2)[0];

            if (named is null && word == "--" && at + 1 < words.Count)
            {
                named = words[++at];
            }
            else if (option is "--template")
            {
                var template = word.Contains('=', StringComparison.Ordinal) ? word[(option.Length + 1)..] : at + 1 < words.Count ? words[++at] : string.Empty;

                if (template.Length > 0)
                {
                    return $"--template names '{template}', a place the work could have written, whose files it would copy";
                }
            }
            else if (option is "--separate-git-dir")
            {
                return "--separate-git-dir would make its git directory outside the mirror";
            }
            else if (InitValued.Contains(option))
            {
                at += word.Contains('=', StringComparison.Ordinal) ? 0 : 1;
            }
            else if (word.StartsWith('-') && !InitBare.Contains(option))
            {
                return $"'{word}' is no option of git init the tool knows";
            }
            else if (!word.StartsWith('-') && named is null)
            {
                named = word;
            }
            else if (!word.StartsWith('-'))
            {
                return $"'{word}' is a second place to make it";
            }
        }

        if (named is not null && Path.IsPathRooted(named))
        {
            return $"'{named}' names it from the root of the file system, where no mirror stands in for the tree";
        }

        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(named ?? ".", directory));
        var root = Path.TrimEndingDirectorySeparator(tree);

        if (string.Equals(target, root, PathCase.Compared))
        {
            return $"'{target}' is the tree's root, whose git directory it would make again";
        }

        if (!PathContainment.IsStrictlyInside(root, target, PathCase.Compared))
        {
            return $"'{target}' is outside the tree";
        }

        // At or below a git directory - the tree's own, or a nested repository's on the way - it would make a repository
        // inside one, which the way back carries in as that directory's own files: a submodule's or a worktree's record git
        // and the isolation then take for one they made.
        var names = Path.GetRelativePath(root, target).Split(Path.DirectorySeparatorChar);

        for (var at = 0; at < names.Length; at++)
        {
            if (string.Equals(names[at], GitFile.Name, PathCase.Compared))
            {
                return $"'{target}' is inside the git directory '{Path.Join([root, .. names[..(at + 1)]])}', which it would make a repository in";
            }
        }

        return null;
    }

    /// <summary>
    /// How every refusal of a git command line in a directory begins: <c>'git &lt;args&gt;' is refused in '&lt;dir&gt;'</c>,
    /// the one owner of the words, which each refusal goes on from with why.
    /// </summary>
    private static string RefusedIn(IEnumerable<string> arguments, string directory) => $"'git {string.Join(' ', arguments)}' is refused in '{directory}'";

    /// <summary>How a refusal in a tree an isolated agent works over begins (<see cref="RefusedIn"/>).</summary>
    private static string RefusedOver(IEnumerable<string> arguments, string directory) => $"{RefusedIn(arguments, directory)}, a tree an isolated agent works over";

    /// <summary>Why a verb of worktrees is refused in a repository whose git directory the work writes, said whole.</summary>
    private static string NoWorktree(IReadOnlyList<string> arguments, string directory)
        => $"{RefusedIn(arguments, directory)}, in a repository whose git directory the work writes, "
            + "which an isolated agent works over: the tool mirrors no linked worktree of it, and the records of its linked worktrees are "
            + "the work's, which its mirror leaves out";

    /// <summary>What the tree's index is called in its git directory.</summary>
    private const string Index = "index";

    /// <summary>The words of <c>git config</c> that write, as an option or as a subcommand.</summary>
    private static readonly HashSet<string> ConfigurationWrites =
        ["--add", "--unset", "--unset-all", "--replace-all", "--rename-section", "--remove-section", "-e", "--edit", "set", "unset", "rename-section", "remove-section", "edit"];

    /// <summary>The options of <c>git config</c> whose value is the next word where none follows an <c>=</c>.</summary>
    private static readonly HashSet<string> ConfigurationValued = ["--file", "-f", "--blob", "--type", "--default", "--comment", "--value"];

    /// <summary>
    /// Whether <paramref name="arguments"/> run <c>git config</c> in a form that may write: every form but a reading one - the
    /// <c>get</c> and <c>list</c> subcommands, an option of the <c>--get</c> family or <c>-l</c>/<c>--list</c> with no word
    /// that writes, or one key named alone - so a form not known is taken as one that writes.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    internal static bool WritesConfiguration(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var at = GitHooks.SubcommandAt(arguments);

        if (at < 0 || at >= arguments.Count || arguments[at] != "config")
        {
            return false;
        }

        if (arguments.ElementAtOrDefault(at + 1) is "get" or "list")
        {
            return false;
        }

        var reads = false;
        var named = 0;

        for (var i = at + 1; i < arguments.Count; i++)
        {
            var word = arguments[i];

            if (ConfigurationWrites.Contains(word))
            {
                return true;
            }

            if (word.StartsWith("--get", StringComparison.Ordinal) || word is "-l" or "--list")
            {
                reads = true;
            }
            else if (word.StartsWith('-'))
            {
                if (!word.Contains('=', StringComparison.Ordinal) && ConfigurationValued.Contains(word))
                {
                    i++;
                }
            }
            else
            {
                named++;
            }
        }

        return !reads && named != 1;
    }

    /// <summary>What the last walk of each tree told (<see cref="GitPointers"/>), one of all of it apart from one of what git's ignore rules let git enter, with the work it stands for.</summary>
    private readonly ConcurrentDictionary<(string Tree, bool Whole), (SettledWork Work, bool Away)> _walked = new();

    /// <summary>What git answered of the directories of each tree it does not enter, by the tree.</summary>
    private readonly ConcurrentDictionary<string, UnenteredDirectories> _unentered = new(PathCase.Comparer);

    /// <summary>
    /// Whether something in <paramref name="pin"/>'s tree would lead the git of <paramref name="arguments"/> to another machine: walked where that
    /// git goes, and again only where work may have written the tree since, and each time while some goes on (<see cref="GitDirectoryPins.Settled"/>).
    /// </summary>
    private async Task<bool> LeadsAwayAsync(GitDirectoryPin pin, IReadOnlyList<string> arguments, NestedRepository? nested, GitDirectoryPins pins, Func<string, IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>> unentered, CancellationToken cancellationToken)
    {
        // A repository inside is listed by rules its caller names, which are not the tree's.
        var whole = nested is not null || GitVerbClasses.EntersIgnored(arguments, GitHooks.SubcommandAt(arguments));
        var root = nested?.WorkTree ?? pin.Tree;
        var apart = pins.Below(root);
        var settled = pins.Settled(root, apart);

        if (settled is { } stands && _walked.TryGetValue((root, whole), out var known) && known.Work == stands)
        {
            return known.Away;
        }

        var away = await GitPointers.LeadingAwayAsync(fileSystem, root, apart, pins.Writing, whole ? null : directories => unentered(root, directories), _unentered.GetOrAdd(root, _ => new(fileSystem, root, pin.GitDirectory, pin.CommonDirectory, pins.WorkWrites)), cancellationToken).ConfigureAwait(false) is not null;

        if (settled is { } work)
        {
            _walked[(root, whole)] = (work, away);
        }

        return away;
    }

    /// <summary>
    /// The mirror of <paramref name="pin"/>'s tree and git directories at <paramref name="place"/>, held once for the process:
    /// made the first time it is asked for, its configuration made where the work writes the git directory, its alternates
    /// kept where they name a repository <paramref name="pins"/> pins, or one the work cannot write where the isolation seals
    /// the git directory.
    /// </summary>
    private Held HeldFor(GitDirectoryPin pin, string place, string locked, GitDirectoryPins pins)
        => _mirrors.GetOrAdd(place, _ => new Held(pin.Tree, locked, () => TreeMirror.Hold(Native, new HiddenPlaces(fileSystem, windows, pin.Hidden, []), pin.Tree, pin.GitDirectory, place, pin.GitMirrored, () => pins.ObjectStores, pin.CommonDirectory, pins.Writing, (pin.From ?? pin).Tree, () => pins.SealedConfigurations, platform: _platform, submoduleObjects: pins.SubmoduleStoreOf,
            others: (directory, named) => OtherCheckouts.Is(fileSystem, pins, pin.Tree, pin.CommonDirectory, new NestedRepository(directory, named)))));

    /// <summary>How many holders wrote the place of the mirror of the tree at <paramref name="tree"/> (<see cref="IGitClient.MirrorWritesAsync"/>), read beside the gits that read it.</summary>
    /// <param name="pins">Where the locks are kept.</param>
    /// <param name="tree">The tree's root, as the system names it.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    internal async Task<long> WritesAsync(GitDirectoryPins pins, string tree, CancellationToken cancellationToken)
    {
        using var hold = await HeldAsync(pins, tree, shared: true, cancellationToken).ConfigureAwait(false);

        return hold?.Writes ?? 0;
    }

    /// <summary>
    /// The hold of the mirror of the tree at <paramref name="tree"/> alone, for the tree's removal (<see cref="IGitClient.HoldMirrorAsync"/>): the lock every git of the tool's over it takes,
    /// stamped as written, so whoever waits for it makes what it knew of the mirror again. Let go of unstamped where another holder wrote the place since <paramref name="writes"/>, so the look taken again finds its
    /// mirror as that holder left it, and writes none itself.
    /// </summary>
    /// <param name="pins">Where the locks are kept.</param>
    /// <param name="tree">The tree's root, as the system names it.</param>
    /// <param name="writes">What <see cref="WritesAsync"/> answered; null where nothing is to be told by it.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    internal async Task<(bool Written, IDisposable? Hold)> HoldAloneAsync(GitDirectoryPins pins, string tree, long? writes, CancellationToken cancellationToken)
    {
        var hold = await HeldAsync(pins, tree, shared: false, cancellationToken).ConfigureAwait(false);
        var kept = false;

        try
        {
            if (writes is { } before && (hold?.Writes ?? 0) != before)
            {
                return (true, null);
            }

            _ = hold?.Restamp(writes: true);
            kept = true;

            return (false, hold);
        }
        finally
        {
            if (!kept)
            {
                hold?.Dispose();
            }
        }
    }

    /// <summary>The lock of the mirror of the tree at <paramref name="tree"/>, taken; null where no git of the tool's can meet one.</summary>
    private async Task<MirrorLock?> HeldAsync(GitDirectoryPins pins, string tree, bool shared, CancellationToken cancellationToken)
    {
        var gitDirectory = Path.Combine(tree, ".git");
        var locks = pins.LocksIn(fileSystem);

        // Inside an isolation the locks are hidden, and that isolation holds the tree.
        return pins.Inside || fileSystem.KindAtName(gitDirectory) != PathKind.Directory || fileSystem.KindOf(Path.GetDirectoryName(locks)!) != PathKind.Directory
            ? null
            : await MirrorLock.TakeAsync(Native, locks, LockOf(Native, gitDirectory), shared, Waits.Told, waiting: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The place whose lock holds the mirror of the tree whose git directory is <paramref name="gitDirectory"/>
    /// (<see cref="MirrorLock.PathOf"/>): the place a pin of that tree of its own keeps its mirror in, the git directory whole
    /// as the system names it, every link on the way followed - so every route to one tree, a pin of its own or one met below
    /// a launch's tree, under any spelling, takes the one lock.
    /// </summary>
    /// <param name="native">How the git directory is held.</param>
    /// <param name="gitDirectory">The tree's own git directory.</param>
    /// <exception cref="IOException">The git directory could not be held, or the system would not name it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open it.</exception>
    internal static string LockOf(IHeldNative native, string gitDirectory)
    {
        using var held = HeldDirectory.Hold(native, gitDirectory, gitDirectory, make: false);

        return Path.Join(held.FinalPath(), PlaceName);
    }

    /// <summary>
    /// The one place an answer over a mirror is made to say nothing of what the mirror leaves out, never that it is gone:
    /// each entry of the copy of the tree's index at a path the mirror leaves out (<see cref="TreeMirror.LeftOutPaths"/>) or
    /// below one is marked in the copy as an entry git leaves unexamined in the work tree (git's skip-worktree), so no
    /// question - a status, a difference, a listing of what changed - answers it removed, and a caller that stages from an
    /// answer never stages a removal it did not make; an entry this tool marked that the mirror holds again is unmarked; one
    /// the tree's own index marks is left as it is. Marked again where the copy was made now (<paramref name="fresh"/>) or
    /// what is left out changed, through <paramref name="mark"/>, the git that marks it; and what is left out said once for
    /// each set of it, each entry by its path and why: the doubt the answers carry, for git answers an entry left out as
    /// the index holds it, and one the index does not hold not at all. An index the caller names for the tree
    /// (<paramref name="index"/>) is the one git then reads, not the copy: one of the tool's own, made for that question
    /// alone, so each entry left out is marked in it too, every time, and nothing of it is ever unmarked.
    /// </summary>
    private static async Task Unmet(
        Held held,
        TreeMirror mirror,
        bool fresh,
        GitOver over,
        string? index,
        string tree,
        IFileSystem fileSystem,
        Func<GitOver, IReadOnlyList<string>, IReadOnlySet<string>, Task<IReadOnlySet<string>>> mark,
        Action<string> say)
    {
        // Each path as the system gave its bytes, one character a byte, as git lists the copy's entries for the marking.
        List<string> paths = [.. mirror.LeftOutPaths().Select(path => Encoding.Latin1.GetString(path)).Order(StringComparer.Ordinal)];
        var set = string.Join('\0', paths);

        if (fresh)
        {
            // The copy was made anew from the tree's index: nothing of this tool's is marked in it.
            held.Marked = new HashSet<string>(StringComparer.Ordinal);
        }

        if (fresh || !string.Equals(set, held.MarkedFor, StringComparison.Ordinal))
        {
            if (paths.Count > 0 || held.Marked.Count > 0)
            {
                held.Marked = await mark(over, paths, held.Marked).ConfigureAwait(false);
            }

            held.MarkedFor = set;
        }

        if (index is not null && paths.Count > 0)
        {
            await mark(over with { IndexPath = index }, paths, new HashSet<string>(StringComparer.Ordinal)).ConfigureAwait(false);
        }

        LeftOutSaid(held, mirror, tree, fileSystem, say);
    }

    /// <summary>
    /// Says what the mirror leaves out, each entry by its path and why, in the order of their paths - those in a git directory
    /// the mirror holds among them, which git names none of, but for what the isolation itself put there, which is no news to
    /// anyone (<see cref="AgentIsolation.IsOfItsMaking"/>): once for each set of it, the doubt a question's answers carry.
    /// </summary>
    private static void LeftOutSaid(Held held, TreeMirror mirror, string tree, IFileSystem fileSystem, Action<string> say)
    {
        var leftOut = mirror.LeftOut.Where(left => !AgentIsolation.IsOfItsMaking(fileSystem, Path.Combine(tree, left.Path))).OrderBy(left => left.Path, StringComparer.Ordinal).ToList();
        var told = string.Join('\n', leftOut.Select(left => $"{left.Path}\0{left.Why}"));

        if (!string.Equals(told, held.Told, StringComparison.Ordinal))
        {
            held.Told = told;

            if (leftOut.Count > 0)
            {
                say($"git's answers over the mirror of '{tree}' say nothing of what stands at the {ReportText.Counted(leftOut.Count, "entry")} "
                    + "the mirror leaves out: git answers each as the tree's index holds it, never as gone, and one the index does not "
                    + "hold not at all - " + string.Join(", ", leftOut.Select(left => $"'{left.Path}' ({left.Why})")));
            }
        }
    }

    /// <summary>
    /// Says what each configuration the tool made of a git directory the mirror holds does not carry that a reader of the
    /// repository would miss (<see cref="TreeMirror.Narrowed"/>), each by its path and what, in the order of their paths:
    /// once for each set of it, as the mirror is synced for every git.
    /// </summary>
    private static void Narrowed(Held held, TreeMirror mirror, string tree, Action<string> say)
    {
        var narrowed = mirror.Narrowed.OrderBy(one => one.Path, StringComparer.Ordinal).ToList();
        var told = string.Join('\n', narrowed.Select(one => $"{one.Path}\0{one.Why}"));

        if (string.Equals(told, held.NarrowedTold, StringComparison.Ordinal))
        {
            return;
        }

        held.NarrowedTold = told;

        if (narrowed.Count > 0)
        {
            say($"git over the mirror of '{tree}' reads the configuration the tool made of each git directory there, which runs no program the work "
                + "configured, and leaves out what a reader of the repository would miss - " + string.Join(", ", narrowed.Select(one => $"'{one.Path}': {one.Why}")));
        }
    }

    /// <summary>A step of a sync back not applied, said with the tree it is of (<see cref="TreeMirror.SyncBack"/>).</summary>
    private static string NotCarried(string tree, LeftOutOf left)
        => left.Path.Length == 0
            ? $"'{tree}': {left.Why}"
            : $"'{left.Path}' of '{tree}' is left as it is, not as git left it over the mirror: {left.Why}";

    /// <summary>
    /// Carries to the tree what a writer did over its mirror (<see cref="TreeMirror.SyncBack"/>), says each entry not
    /// carried, and the entries the mirror leaves out, which git never met and which stay as they are; then lets the mirror
    /// go for the next git. Where nothing could be carried, the failure answered: a file failure the harness met in its own
    /// mirror, said through its one owner (<see cref="KnownCauses.UnplacedInOtherWords"/>), never git's refusal.
    /// </summary>
    /// <returns>What could not be carried to the tree, in its own code; null where it was, but for what is said.</returns>
    private static HarnessException? Back(Held held, PlaceHolds exclusive, TreeMirror mirror, MirrorListing baseline, IReadOnlyList<LeftOutOf> leftOut, string tree, IFileSystem fileSystem, Action<string> say)
    {
        try
        {
            foreach (var left in mirror.SyncBack(baseline))
            {
                say(NotCarried(tree, left));
            }

            // A submodule's or a linked worktree's git directory is left out of every mirror, and is asked over its own or not at
            // all, and what the isolation put in one is its own: no news to anyone. What else is, is said once for each set of it,
            // as a question's is (LeftOutSaid).
            var unmet = leftOut.Where(left => left.Why != TreeMirror.OthersOut && !AgentIsolation.IsOfItsMaking(fileSystem, Path.Combine(tree, left.Path))).ToList();
            var told = string.Join('\n', unmet.Select(left => $"{left.Path}\0{left.Why}"));

            if (!string.Equals(told, held.UnmetTold, StringComparison.Ordinal))
            {
                held.UnmetTold = told;

                if (unmet.Count > 0)
                {
                    say($"git met none of the {unmet.Count} entries of '{tree}' its mirror leaves out, which stay as they are: "
                        + string.Join(", ", unmet.Select(left => $"'{left.Path}' ({left.Why})")));
                }
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return KnownCauses.UnplacedInOtherWords(ex, why => $"what git wrote over the mirror of '{tree}' could not be carried to it: {why}");
        }
        finally
        {
            exclusive.Dispose();
            held.Let();
        }
    }

    /// <summary>The options of <c>commit</c> whose value is the next word where none follows an <c>=</c>.</summary>
    private static readonly HashSet<string> CommitValued =
        ["--message", "--file", "--reuse-message", "--reedit-message", "--template", "--author", "--date", "--fixup", "--squash", "--trailer", "--cleanup"];

    /// <summary>The options of <c>add</c> whose value is the next word where none follows an <c>=</c>.</summary>
    private static readonly HashSet<string> AddValued = ["--chmod", "--pathspec-from-file"];

    /// <summary>
    /// How a command that stages from the work tree - <c>add</c>, <c>commit</c> - runs over a mirror that leaves entries out
    /// (<paramref name="leftOut"/>), which git over the mirror would read as gone and stage as removed. Where it names no path
    /// of its own and stages the whole tree - <c>add -A</c>, <c>add -u</c>, <c>commit -a</c> - it is given every path of the
    /// tree but those (<see cref="TreeMirror.Pathspecs"/>), <c>--literal-pathspecs</c> taken off, as no path of its own is
    /// left to keep literal, and <c>commit -a</c> is run as <c>add -u</c> so given, then <c>commit</c> without its
    /// <c>-a</c>. Where it names paths, it is refused where one of them is an entry left out, or a directory above one, or,
    /// read as a pattern, may match one; and where it reads its paths from a file of its own. Any other command, or one over a
    /// mirror that leaves nothing out, runs as asked.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="leftOut">What the mirror leaves out that git can name (<see cref="TreeMirror.LeftOutNamed"/>), each by its path from the tree's root.</param>
    /// <param name="below">The directory git runs in, from the tree's root, its names parted by <c>/</c>: where a path it names is from.</param>
    /// <param name="pathspecs">Writes the file of every path but those left out, and names it.</param>
    internal static Staging Staged(IReadOnlyList<string> arguments, IReadOnlyList<LeftOutOf> leftOut, string below, Func<string> pathspecs)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(leftOut);
        ArgumentNullException.ThrowIfNull(pathspecs);

        var at = GitHooks.SubcommandAt(arguments);

        if (leftOut.Count == 0 || at < 0 || at >= arguments.Count)
        {
            return new Staging(arguments, null, null);
        }

        // A stash saves every change of the work tree - a left-out entry's as a removal - and names none of its own to weigh;
        // its other forms read a stash alone.
        if (arguments[at] == "stash")
        {
            return arguments.ElementAtOrDefault(at + 1) is not { } form || form is "push" or "save" or "create" || form.StartsWith('-')
                ? new Staging(arguments, null, $"'git {string.Join(' ', arguments)}' saves every change of the work tree, and the mirror of the tree leaves entries out, which git over it would save as removed: it is refused")
                : new Staging(arguments, null, null);
        }

        var index = new LeftOutIndex(leftOut);

        if (arguments[at] is "update-index" or "rm" or "mv")
        {
            return NamedAlone(arguments, at, below, index);
        }

        if (arguments[at] is not ("add" or "commit"))
        {
            return new Staging(arguments, null, null);
        }

        var commit = arguments[at] == "commit";
        var interactive = false;
        var literal = arguments.Take(at).Contains("--literal-pathspecs", StringComparer.Ordinal);
        var named = new List<string>();
        var kept = new List<string>();
        var all = false;
        var whole = false;

        for (var i = at + 1; i < arguments.Count; i++)
        {
            var word = arguments[i];

            if (word == "--")
            {
                named.AddRange(arguments.Skip(i + 1));
                kept.AddRange(arguments.Skip(i));
                break;
            }

            if (word.StartsWith("--pathspec-from-file", StringComparison.Ordinal))
            {
                return new Staging(arguments, null, $"'git {string.Join(' ', arguments)}' reads its paths from a file of its own, and the mirror of the tree leaves entries out, which git over it would stage as removed: it is refused");
            }

            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                if (commit && word == "--all")
                {
                    all = true;
                    continue;
                }

                whole |= word is "--all" or "--update" or "--no-ignore-removal";
                interactive |= word is "--patch" or "--interactive" or "--edit";
                kept.Add(word);

                if (!word.Contains('=', StringComparison.Ordinal) && (commit ? CommitValued : AddValued).Contains(word) && i + 1 < arguments.Count)
                {
                    kept.Add(arguments[++i]);
                }

                continue;
            }

            if (word.Length > 1 && word[0] == '-')
            {
                if (!commit)
                {
                    whole |= word.Contains('A', StringComparison.Ordinal) || word.Contains('u', StringComparison.Ordinal);
                    interactive |= word.AsSpan(1).IndexOfAny("pie") >= 0;
                    kept.Add(word);
                    continue;
                }

                // A cluster of commit's short options: its -a taken out; a letter that takes a value takes the rest of the
                // cluster, or the next word where it ends it, and one whose value is optional takes the rest alone.
                var letters = new System.Text.StringBuilder("-");
                var next = false;

                for (var j = 1; j < word.Length; j++)
                {
                    var letter = word[j];

                    if (letter == 'a')
                    {
                        all = true;
                        continue;
                    }

                    interactive |= letter == 'p';
                    letters.Append(letter);

                    if ("mFCct".Contains(letter, StringComparison.Ordinal))
                    {
                        next = j == word.Length - 1;
                        letters.Append(word.AsSpan(j + 1));
                        break;
                    }

                    if ("Su".Contains(letter, StringComparison.Ordinal))
                    {
                        letters.Append(word.AsSpan(j + 1));
                        break;
                    }
                }

                if (letters.Length > 1)
                {
                    kept.Add(letters.ToString());
                }

                if (next && i + 1 < arguments.Count)
                {
                    kept.Add(arguments[++i]);
                }

                continue;
            }

            named.Add(word);
            kept.Add(word);
        }

        if (named.Count > 0)
        {
            return named.FirstOrDefault(name => Meets(name, literal, below, index)) is { } meeting
                ? new Staging(arguments, null, MeetsLeftOut(meeting, arguments))
                : new Staging(arguments, null, null);
        }

        // Hunks picked from every change of the work tree: a left-out entry's offered as a removal, none named to weigh.
        if (interactive)
        {
            return new Staging(arguments, null, Unnamed(arguments));
        }

        if (commit ? !all : !whole)
        {
            return new Staging(arguments, null, null);
        }

        var file = pathspecs();
        string[] own = [.. arguments.Take(at).Where(word => word != "--literal-pathspecs")];
        string[] given = ["add", .. commit ? ["-u"] : Array.Empty<string>(), $"--pathspec-from-file={file}", "--pathspec-file-nul"];

        return commit
            ? new Staging([.. arguments.Take(at), "commit", .. kept], given, null)
            : new Staging([.. own, .. given, .. kept], null, null);
    }

    /// <summary>Why a writer that names <paramref name="named"/>, which is or may hold an entry left out, is refused.</summary>
    private static string MeetsLeftOut(string named, IReadOnlyList<string> arguments)
        => $"'{named}', which 'git {string.Join(' ', arguments)}' names, is or may hold an entry the mirror of the tree leaves out, which git over it would stage as removed: it is refused";

    /// <summary>Why a writer that stages from the work tree paths it does not name is refused.</summary>
    private static string Unnamed(IReadOnlyList<string> arguments)
        => $"'git {string.Join(' ', arguments)}' stages from the work tree paths it does not name, and the mirror of the tree leaves entries out, which git over it would stage as removed: it is refused";

    /// <summary>
    /// The options of <c>git update-index</c> that set or clear a flag of each path it is given and stage nothing of it: the
    /// object each entry records is left as it is, so no name of the work tree is read (git's <c>mark_valid_only</c> and
    /// <c>mark_skip_worktree_only</c>).
    /// </summary>
    private static readonly HashSet<string> FlagsAlone = ["--skip-worktree", "--no-skip-worktree", "--assume-unchanged", "--no-assume-unchanged"];

    /// <summary>
    /// The options of <c>git update-index</c> that stage from the work tree, or write entries, beside the flags they are
    /// given: with any of them a path read from the input may stage what the mirror leaves out.
    /// </summary>
    private static readonly HashSet<string> StagingOptions = ["--add", "--remove", "--force-remove", "--refresh", "--really-refresh", "--again", "-g", "--index-info", "--cacheinfo", "--chmod", "--info-only", "--replace"];

    /// <summary>
    /// How a verb that stages the paths it names alone - <c>update-index</c>, <c>rm</c>, <c>mv</c> - runs over a mirror that
    /// leaves entries out: refused where a path it names is or may hold one (<see cref="Meets"/>), and where it stages paths
    /// it does not name - <c>--again</c>, which stages again each entry the index holds otherwise than its commit, and paths
    /// read from its input or a file; but paths read from its input to set or clear a flag alone
    /// (<see cref="FlagsAlone"/>), which stages nothing of them; as asked otherwise.
    /// </summary>
    private static Staging NamedAlone(IReadOnlyList<string> arguments, int at, string below, LeftOutIndex index)
    {
        var literal = arguments.Take(at).Contains("--literal-pathspecs", StringComparer.Ordinal);
        var paths = false;
        var input = false;
        var flags = false;
        var stages = false;

        for (var i = at + 1; i < arguments.Count; i++)
        {
            var word = arguments[i];

            if (!paths && word == "--")
            {
                paths = true;
                continue;
            }

            if (!paths && word.StartsWith('-'))
            {
                if (word is "--again" or "-g" || word.StartsWith("--pathspec-from-file", StringComparison.Ordinal))
                {
                    return new Staging(arguments, null, Unnamed(arguments));
                }

                input |= word == "--stdin";
                flags |= FlagsAlone.Contains(word);
                stages |= StagingOptions.Contains(word.Split('=', 2)[0]);
                continue;
            }

            if (Meets(word, literal, below, index))
            {
                return new Staging(arguments, null, MeetsLeftOut(word, arguments));
            }
        }

        // Paths read from the input are named nowhere to weigh: only a flag set or cleared on each, staging nothing, runs.
        return input && (arguments[at] != "update-index" || !flags || stages)
            ? new Staging(arguments, null, Unnamed(arguments))
            : new Staging(arguments, null, null);
    }

    /// <summary>
    /// Whether the path <paramref name="named"/>, from <paramref name="below"/>, is an entry of <paramref name="index"/>, a
    /// directory above one - the tree's root among them - or a path below one, which the mirror holds nothing of; or, where
    /// it is no literal path, a pattern that may match one. A lookup in the index for the path and for each directory above
    /// it: linear in the path's length, whatever the mirror leaves out.
    /// </summary>
    private static bool Meets(string named, bool literal, string below, LeftOutIndex index)
    {
        if (!literal && (named.StartsWith(':') || named.AsSpan().IndexOfAny("*?[") >= 0))
        {
            return true;
        }

        var parts = new List<string>(below.Split('/', StringSplitOptions.RemoveEmptyEntries));

        foreach (var part in named.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return true;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return index.Meets(string.Join('/', parts));
    }

    /// <summary>
    /// What a mirror leaves out (<see cref="TreeMirror.LeftOutNamed"/>), as <see cref="Meets"/> looks a path up in it: each
    /// entry's path, and each directory above one, in two sets compared as the system compares names - made once for a
    /// command, each entry's names once, so the paths a command names cost their own length each, never the entries left out
    /// over again.
    /// </summary>
    private sealed class LeftOutIndex
    {
        private readonly HashSet<string> _entries;
        private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _entriesBySpan;
        private readonly HashSet<string> _above;

        public LeftOutIndex(IReadOnlyList<LeftOutOf> leftOut)
        {
            var comparer = StringComparer.FromComparison(PathCase.Compared);

            _entries = new HashSet<string>(comparer);
            _above = new HashSet<string>(comparer);

            foreach (var left in leftOut)
            {
                _entries.Add(left.Path);

                for (var slash = left.Path.IndexOf('/', StringComparison.Ordinal); slash > 0; slash = left.Path.IndexOf('/', slash + 1))
                {
                    _above.Add(left.Path[..slash]);
                }
            }

            _entriesBySpan = _entries.GetAlternateLookup<ReadOnlySpan<char>>();
        }

        /// <summary>
        /// Whether <paramref name="path"/>, from the tree's root, is an entry left out, a directory above one - the root, an
        /// empty path, where anything is left out - or a path below one.
        /// </summary>
        public bool Meets(string path)
        {
            if (_entries.Count > 0 && (path.Length == 0 || _entries.Contains(path) || _above.Contains(path)))
            {
                return true;
            }

            for (var slash = path.IndexOf('/', StringComparison.Ordinal); slash > 0; slash = path.IndexOf('/', slash + 1))
            {
                if (_entriesBySpan.Contains(path.AsSpan(0, slash)))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// A mirror made - by <paramref name="Made"/> the first time it is asked for, and again at the next ask where that failed,
    /// as a failure kept would refuse the tree every git for the process's life, or where another holder of its place wrote it
    /// since (<see cref="Drop"/>) - with the tree it mirrors and the place whose lock holds it (<paramref name="Locked"/>,
    /// <see cref="MirrorLock"/>): its own, or, for a repository of its own's kept in a launch's place, that place.
    /// </summary>
    private sealed record Held(string Tree, string Locked, Func<TreeMirror> Made)
    {
        private readonly Lock _making = new();
        private TreeMirror? _mirror;
        private int _released;

        /// <summary>The mirror, made now where none was made yet.</summary>
        /// <exception cref="IOException">It could not be made; the next ask makes it again.</exception>
        /// <exception cref="UnauthorizedAccessException">This process may not make it; the next ask tries again.</exception>
        public TreeMirror Mirror()
        {
            lock (_making)
            {
                return _mirror ??= Made();
            }
        }

        /// <summary>
        /// Lets the mirror made go, so the next ask makes it again (<see cref="TreeMirror.Hold"/>), and what was marked and
        /// what a finish said with it: another holder of its place wrote the place since (<see cref="MirrorLock.Stamp"/>), and
        /// nothing this process knew of the mirror stands.
        /// </summary>
        public void Drop()
        {
            lock (_making)
            {
                _mirror = null;
            }

            FinishedTold = false;
            Marked = new HashSet<string>(StringComparer.Ordinal);
            MarkedFor = null;
        }

        /// <summary>Where the mirror made holds the git directory (<see cref="TreeMirror.GitPath"/>); null where none is made.</summary>
        public string? GitPath
        {
            get
            {
                lock (_making)
                {
                    return _mirror?.GitPath;
                }
            }
        }

        /// <summary>How many times a git let the mirror go (<see cref="Let"/>).</summary>
        public int Released => Volatile.Read(ref _released);

        /// <summary>Whether a mirror is made - none before the first ask, nor after a <see cref="Drop"/> - so the next ask makes none.</summary>
        public bool Holds
        {
            get
            {
                lock (_making)
                {
                    return _mirror is not null;
                }
            }
        }

        /// <summary>Counts a git's letting the mirror go, its lock let go: the count a test orders gits by.</summary>
        public void Let() => Interlocked.Increment(ref _released);

        /// <summary>Whether what a pending sync back left was said (<see cref="TreeMirror.Finished"/>).</summary>
        public bool FinishedTold { get; set; }

        /// <summary>The entries of the copy of the index this tool marked as unexamined, each as git lists it (<see cref="Unmet"/>).</summary>
        public IReadOnlySet<string> Marked { get; set; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The set of paths left out the marks were made for, joined; null before any.</summary>
        public string? MarkedFor { get; set; }

        /// <summary>What was left out when it was last said, each entry by its path and why, joined; null before any.</summary>
        public string? Told { get; set; }

        /// <summary>What a writer met none of when it was last said (<see cref="Back"/>), each entry by its path and why, joined; null before any.</summary>
        public string? UnmetTold { get; set; }

        /// <summary>What the configurations the tool made did not carry when it was last said (<see cref="Narrowed"/>), joined; null before any.</summary>
        public string? NarrowedTold { get; set; }
    }
}

/// <summary>
/// The exclusive holds a git of the tool's takes of its place: the lock of the place it is kept in, and, for a nested mirror,
/// its own tree's lock beside it (<see cref="GitMirrors.LockOf"/>) - let go together, its own tree's first.
/// </summary>
/// <param name="place">The hold of the place's lock.</param>
/// <param name="tree">The hold of a nested mirror's own tree's lock; none where null.</param>
internal sealed class PlaceHolds(MirrorLock place, MirrorLock? tree) : IDisposable
{
    /// <summary>Lets both go.</summary>
    public void Dispose()
    {
        tree?.Dispose();
        place.Dispose();
    }
}

/// <summary>The stamp a place's lock was last given by this process (<see cref="MirrorLock.Restamp"/>); null before any.</summary>
internal sealed class Stamped
{
    /// <summary>The stamp, as <see cref="MirrorLock.Stamp"/> reads it; null before any.</summary>
    public string? Last { get; set; }
}

/// <summary>How a git of the tool's meets a pinned tree (<see cref="GitMirrors.MeetAsync"/>).</summary>
/// <param name="Over">Where it runs over the mirror; null where it meets the tree as it always did, or is refused.</param>
/// <param name="Refused">Why it runs nowhere, said whole; null where it runs.</param>
internal readonly record struct GitMet(GitOver? Over, string? Refused)
{
    /// <summary>Whether it is refused for the records of the linked worktrees alone, which the mirror leaves out as the work's to write.</summary>
    public bool WorktreesUntold { get; init; }

    /// <summary>The arguments it runs with instead of those asked (<see cref="GitMirrors.Staged"/>); null where those.</summary>
    public IReadOnlyList<string>? Arguments { get; init; }

    /// <summary>The command, from its subcommand, run before it over the mirror where it is split in two (<c>commit -a</c>); null where none.</summary>
    public IReadOnlyList<string>? Before { get; init; }

    /// <summary>
    /// Lets the mirror go once git has run, however it ended - what a writer did over it carried back to the tree first - and
    /// answers what could not be carried, a file failure the harness met in its own mirror in its own code, or null. Null
    /// where git meets no mirror.
    /// </summary>
    public Func<HarnessException?>? Back { get; init; }

    /// <summary>How each answer of git over the mirror names the tree (<see cref="GitAnswered.Of"/>); null where git meets no mirror.</summary>
    public GitAnswered? Answered { get; init; }

    /// <summary>
    /// The index the caller named, as git over the mirror is to name it: one at or below a pinned git directory under the
    /// same name in the mirror of that directory, which the way back carries as every file of it - git opens no name of a
    /// pinned git directory, whatever the caller named; null where the caller named none, or one elsewhere, given as named.
    /// </summary>
    public string? Index { get; init; }

    /// <summary>
    /// The objects a store of the question's own reads beside its own, as git is to name them: the repository's, in the mirror
    /// of its git directories - never a pinned git directory (<c>GIT_ALTERNATE_OBJECT_DIRECTORIES</c>); null where the caller
    /// gave none, or where git meets no mirror and they are given as named. A git apart from every pinned tree is given these
    /// alone, with no <see cref="Over"/>, and the mirror held until it has run (<see cref="Back"/>).
    /// </summary>
    public string? Objects { get; init; }
}

/// <summary>
/// The one place an answer of a git over a mirror is made to name the tree and its git directories, never the mirror's
/// (<see cref="Of"/>): a path git names whole - <c>rev-parse --show-toplevel</c>, <c>--git-dir</c>, <c>--git-common-dir</c>,
/// <c>--absolute-git-dir</c> and <c>--git-path</c>, a message naming a repository - would else name the mirror's work tree or
/// the mirror of a git directory, which no caller can use and which are the tool's.
/// </summary>
/// <param name="Spellings">
/// Each spelling git may name a directory of the mirror by - as the tool made it, and as the system names it - with the
/// tree's own directory it stands for: the mirror's work tree for the tree, the mirror of the common directory for the common
/// directory, the mirror of the tree's own git directory for that one.
/// </param>
internal sealed record GitAnswered(IReadOnlyList<KeyValuePair<string, string>> Spellings)
{
    /// <summary>
    /// <paramref name="text"/>, an answer of git over the mirror, with each mention of a directory of the mirror by one of
    /// <see cref="Spellings"/> - one that starts no deeper in another path and ends there, or goes on below it, and no name
    /// that merely starts or ends the same - as the directory it stands for, the longest spelling first, so one that holds
    /// another is taken whole; each spelling as <paramref name="encoding"/> reads its bytes, as the answer was read, and also
    /// as git spells a path where the system's separator is no slash - each separator a slash, as git prints an alternate or
    /// a git directory on Windows - standing for the directory spelt the same way: linear in the answer's length for each
    /// spelling.
    /// </summary>
    /// <param name="text">The answer, as read.</param>
    /// <param name="encoding">How the answer was read; UTF-8 where null.</param>
    public string Of(string text, Encoding? encoding)
    {
        ArgumentNullException.ThrowIfNull(text);

        var spellings = Path.DirectorySeparatorChar == '/'
            ? Spellings
            : [.. Spellings, .. Spellings.Select(pair => new KeyValuePair<string, string>(Slashed(pair.Key), Slashed(pair.Value)))];

        foreach (var (spelled, real) in spellings.DistinctBy(pair => pair.Key, StringComparer.Ordinal).OrderByDescending(pair => pair.Key.Length))
        {
            var from = encoding is null ? spelled : encoding.GetString(Encoding.UTF8.GetBytes(spelled));
            var into = encoding is null ? real : encoding.GetString(Encoding.UTF8.GetBytes(real));

            if (from.Length == 0 || !text.Contains(from, StringComparison.Ordinal))
            {
                continue;
            }

            var mapped = new StringBuilder(text.Length);
            var at = 0;

            for (var found = text.IndexOf(from, StringComparison.Ordinal); found >= 0; found = text.IndexOf(from, at, StringComparison.Ordinal))
            {
                var after = found + from.Length;
                var whole = (found == 0 || !(Named(text[found - 1]) || text[found - 1] == '/')) && (after == text.Length || !Named(text[after]));

                mapped.Append(text, at, found - at).Append(whole ? into : from);
                at = after;
            }

            text = mapped.Append(text, at, text.Length - at).ToString();
        }

        return text;
    }

    /// <summary>Whether <paramref name="character"/> may go on a name past where a spelling of the mirror starts or ends: then it is another name's.</summary>
    private static bool Named(char character) => char.IsLetterOrDigit(character) || character is '.' or '-' or '_';

    /// <summary><paramref name="path"/> as git spells it, each of the system's separators a slash.</summary>
    private static string Slashed(string path) => PathContainment.Forward(path);
}

/// <summary>How a command that stages from the work tree runs over a mirror (<see cref="GitMirrors.Staged"/>).</summary>
/// <param name="Arguments">The arguments it runs with.</param>
/// <param name="Before">The command, from its subcommand, run before it; null where none.</param>
/// <param name="Refused">Why it is refused, said whole; null where it runs.</param>
internal readonly record struct Staging(IReadOnlyList<string> Arguments, IReadOnlyList<string>? Before, string? Refused);

/// <summary>Where a git over a pinned tree's mirror runs (<see cref="GitMirrors.MeetAsync"/>).</summary>
/// <param name="WorkTree">
/// The mirror's work tree, or a nested repository's in it, to name by <c>GIT_WORK_TREE</c>; the tree itself, or the nested
/// repository's, where no work tree is mirrored (<see cref="IHeldNative.WaitsOnOpens"/>).
/// </param>
/// <param name="Directory">The directory to run git in: the one asked about, as it stands in the mirror, or as it stands where no work tree is mirrored.</param>
/// <param name="IndexPath">
/// The index to name by <c>GIT_INDEX_FILE</c>: the mirror's copy of the tree's index for a question, the caller's copy of a
/// nested repository's, or the index of the mirror of the tree's own git directory.
/// </param>
/// <param name="GitDirectory">The mirror of the tree's own git directory, to name by <c>GIT_DIR</c>.</param>
/// <param name="CommonDirectory">The mirror of the common directory the tree shares, to name by <c>GIT_COMMON_DIR</c>.</param>
/// <param name="Made">
/// Whether the work writes the git directory, so the configuration the mirror holds is one the tool made of the work's
/// (<see cref="GitDirectoryPin.GitMirrored"/>): git then reaches a remote by a transport it counts safe alone
/// (<see cref="GitTransport.Allowed"/>).
/// </param>
/// <param name="Makes">
/// Whether it is an init, which makes a repository in <see cref="Directory"/> of the mirror: no git directory, work tree or
/// index of the mirror's given to it, which it would take for the one it makes.
/// </param>
internal readonly record struct GitOver(string WorkTree, string Directory, string IndexPath, string GitDirectory, string CommonDirectory, bool Made = false, bool Makes = false)
{
    /// <summary>
    /// Gives a git that runs over the mirror where it works, the one place that is given - for a question as for the refresh
    /// of the copy of the index: <c>GIT_DIR</c> the mirror of the tree's own git directory, <c>GIT_COMMON_DIR</c> the mirror
    /// of its common one, so git opens no name of either itself, and <c>GIT_WORK_TREE</c> the mirror's work tree, which git
    /// ranks above a <c>core.worktree</c> any configuration names and above a discovery through the mirror's <c>.git</c> link,
    /// so neither leads git to the tree itself - the one way the work tree is given; and the index to name by
    /// <c>GIT_INDEX_FILE</c>, which the one owner of an index of the tool's
    /// sets: <paramref name="index"/> where the caller named one, else <see cref="IndexPath"/>. No housekeeping starts over a
    /// mirror (<see cref="GitOwnSettings.NoHousekeeping"/>), whatever a configuration says: a <c>gc --auto</c> after a commit
    /// would repack and prune the objects of a git directory the mirror holds, and the sync back would carry what it removed.
    /// Where the configuration the mirror holds is one the tool made of the work's (<see cref="Made"/>), the transports git may use are named by
    /// <c>GIT_ALLOW_PROTOCOL</c>, which outranks every configuration, the user's own rewrites of an address among it: those it
    /// counts safe alone (<see cref="GitTransport.Allowed"/>), so no address the work wrote, or a rewrite makes of one, runs a
    /// program; and no object is fetched as it is read (<c>GIT_NO_LAZY_FETCH</c>): a partial clone of the work's would else
    /// reach the remote the work named from any question that reads an object it lacks, past what the caller asked.
    /// </summary>
    /// <param name="environment">The command's environment, the inherited git variables already cleared.</param>
    /// <param name="index">The index the caller named; none where null.</param>
    /// <returns>The index to name; for an init (<see cref="Makes"/>), only the one the caller named, as nothing of the mirror's is given it.</returns>
    internal string? Given(IDictionary<string, string?> environment, string? index)
    {
        ArgumentNullException.ThrowIfNull(environment);

        GitOwnSettings.Added(environment, GitOwnSettings.NoHousekeeping);

        if (Makes)
        {
            return index;
        }

        environment["GIT_DIR"] = GitDirectory;
        environment["GIT_COMMON_DIR"] = CommonDirectory;
        environment["GIT_WORK_TREE"] = WorkTree;

        if (Made)
        {
            environment[GitOwnSettings.ProtocolsVariable] = GitTransport.Allowed;
            environment[GitOwnSettings.NoLazyFetchVariable] = "1";
        }

        return index ?? IndexPath;
    }
}
