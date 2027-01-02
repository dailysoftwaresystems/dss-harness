using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// What a sync raises where a file it reads cannot be taken for what the tree holds - one that moved as it was read, and one
/// that is there and could not be read - and where a copy it makes could not be written, or what it no longer needs could
/// not be removed from it. The one maker of each, for the reading of a tree, the reading of what a copy holds, the carrying
/// of each file, its writing into the copy and each removal from it alike, here or at a host, so the same file refuses the
/// same way wherever the sync met it.
/// </summary>
internal static class SyncRefusals
{
    /// <summary>
    /// The refusal of the tree at <paramref name="root"/>, which moved while it was read: <paramref name="path"/> in it
    /// <paramref name="what"/> (<see cref="LegExit.InputsMoved"/>).
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="path">What moved, relative to the tree, with forward separators.</param>
    /// <param name="what">What became of it: that it was written, appeared or went.</param>
    /// <param name="cause">What the system raised, where it was found by that.</param>
    public static HarnessException MovedAsRead(string root, string path, string what, Exception? cause = null) => new(
        LegExit.InputsMoved,
        $"'{root}' changed while it was read: '{ReportText.Printable(path)}' {what}. Let it settle, then run again.",
        cause);

    /// <summary>The refusal of a tree that is not there to be read (<see cref="LegExit.InputsMoved"/>).</summary>
    /// <param name="root">The tree.</param>
    /// <param name="cause">What the system raised, where it was found by that.</param>
    public static HarnessException Gone(string root, Exception? cause = null)
        => new(LegExit.InputsMoved, $"'{root}' is no longer there to be read. Let it settle, then run again.", cause);

    /// <summary>
    /// The refusal of a file that is there and could not be read (<see cref="HarnessException.Unmeasured"/>): what
    /// <paramref name="said"/> opens it with, then why - another program's hold on it said as one, anything else in the
    /// system's words - and what to wait for. It says neither that the tree moved nor that anything failed: none of the
    /// work the copy was for was run, and the same run again, once the file can be read, does it whole. A link at the file or
    /// on its way, which no reading goes through, is no failure of the machine: the copy is refused (<see cref="Refusal"/>,
    /// <see cref="HarnessExit.Refused"/>).
    /// </summary>
    /// <param name="said">What could not be done of which file, as a clause with no stop of its own.</param>
    /// <param name="raised">What was caught: what the system raised, or a reader's refusal that carries it.</param>
    /// <param name="left">What is left of the copy, as a sentence of its own; <see langword="null"/> where nothing was written.</param>
    public static HarnessException Unread(string said, Exception raised, string? left = null)
        => Refusal(said, raised, left, "Run again once it can be read.");

    /// <summary>
    /// The refusal of a copy a file could not be written into - its root, its marker, a piece of the history kept in its
    /// repository, a piece of a file, a whole file, one put in place from its pieces - for another program's hold on what is
    /// there, a full disk or the system's refusal, here or at a host alike (<see cref="HarnessException.Unmeasured"/>), said as
    /// <see cref="Unread"/> says a file that could not be read: what <paramref name="said"/> opens it with, then why, then what
    /// to wait for. Nothing of it failed: none of the work the copy was for was run, and the same run again, once the copy can
    /// be written, does it whole. A link on the way, or something the sync does not manage of the other kind at the path - a
    /// file where the tree has a directory, a directory where it has a file - is no failure of the machine: the copy is refused
    /// (<see cref="Refusal"/>).
    /// </summary>
    /// <param name="said">What could not be done of which file, as a clause with no stop of its own.</param>
    /// <param name="raised">What the system raised.</param>
    /// <param name="left">
    /// What the work had already changed in the copy before it could not go on - directories renamed before a rename refused -
    /// as a sentence said after why; <see langword="null"/> where nothing was.
    /// </param>
    public static HarnessException Unwritten(string said, Exception raised, string? left = null)
        => Refusal(said, raised, left, "Run again once it can be written.");

    /// <summary>
    /// The refusal of a copy that what a sync no longer needs in it could not be removed from - a file the tree no longer has,
    /// a directory a deletion emptied, the pieces of a file whose carrying stopped, an earlier
    /// pack of its history kept aside - for another program's hold on it or the system's refusal, here or at a host alike
    /// (<see cref="HarnessException.Unmeasured"/>), said as <see cref="Unwritten"/> says a write: what <paramref name="said"/>
    /// opens it with, then why, then what to wait for. A removal is a write of the copy as any other, so nothing of it failed
    /// either; and a link on the way, which no removal goes through, is no failure of the machine: the copy is refused
    /// (<see cref="Refusal"/>).
    /// </summary>
    /// <param name="said">What could not be removed of which copy, as a clause with no stop of its own.</param>
    /// <param name="raised">What the system raised.</param>
    /// <param name="left">
    /// What the work had already removed before it could not go on - the directories a walk up took below the one it could
    /// not - as a sentence said after why; <see langword="null"/> where nothing was.
    /// </param>
    public static HarnessException Unremoved(string said, Exception raised, string? left = null)
        => Refusal(said, raised, left, "Run again once it can be removed.");

    /// <summary>
    /// The one maker of the refusal of a file a sync could not read, write or remove, for every door (<see cref="Unread"/>,
    /// <see cref="Unwritten"/>, <see cref="Unremoved"/>), so the one question each answers - whether running again can do what
    /// this could not - has one owner. A link at the file or on its way (<see cref="LinkOnTheWayException"/>), which the sync
    /// never goes through, something of the other kind at the path - a file on the way where a directory is to be
    /// (<see cref="NoDirectoryOnTheWayException"/>), a directory where a file is to be (<see cref="HeldIsADirectoryException"/>),
    /// which the copy's manifest does not name, so the sync does not remove it before it writes there
    /// (<see cref="SyncPlan.Displaced"/>) - and what was put at a directory's name since it was held, which a rename by that
    /// name took in its place on Linux and macOS (a link as one on the way, anything else
    /// <see cref="NotTheHeldDirectoryException"/>), are what the same run meets again, put there by a leg's work or kept by
    /// <c>sync.neverTransfer</c>: <paramref name="said"/>, then what stands there, and the copy is refused
    /// (<see cref="Unmade"/>, <see cref="HarnessExit.Refused"/>), the other kind's remedy said - a link the same, said in its
    /// own words: no command failed, and the run ends there. Anything else is the machine's: said, then why -
    /// another program's hold on the file said as one, anything else in the system's words - then <paramref name="left"/> and
    /// what to wait for, <paramref name="again"/> or that program's letting it go, and the work is unmeasured. Each is told by
    /// what ended the write itself (<see cref="TemporaryBeside.Ending"/>), and what that write made and could not take back is
    /// said after why (<see cref="TemporaryBeside.Left"/>): a file left beside it never makes a hold or a link something else.
    /// </summary>
    private static HarnessException Refusal(string said, Exception raised, string? left, string again)
    {
        var cause = TemporaryBeside.Ending(raised is HarnessException { InnerException: { } carried } ? carried : raised);
        var then = $"{(TemporaryBeside.Left(raised) is { } beside ? KnownCauses.ThenMet(beside) : string.Empty)}{(left is null ? string.Empty : $" {left}")}";

        if (cause is LinkOnTheWayException)
        {
            return Unmade($"{said}: {ReportText.Sentence(cause.Message)}{then}", cause);
        }

        if (cause is NoDirectoryOnTheWayException or HeldIsADirectoryException or NotTheHeldDirectoryException or HistoryElsewhereException)
        {
            return Unmade($"{said}: {ReportText.Sentence(cause.Message)}{then} Remove what is there, then run again.", raised);
        }

        if (cause is WorkTreeElsewhereException)
        {
            return Unmade($"{said}: {ReportText.Sentence(cause.Message)}{then} Take that setting out, then run again.", raised);
        }

        var (why, wait) = cause is IOException refusal && FileHolds.HeldElsewhere(refusal)
            ? ($"another program holds it ({cause.Message.TrimEnd().TrimEnd('.')}).", "Run again once that program has let it go.")
            : (ReportText.Sentence(cause.Message), again);

        return new HarnessException(LegExit.InputsMoved, $"{said}: {why}{then} {wait}", raised) { Unmeasured = true };
    }

    /// <summary>
    /// The one maker of the refusal of a copy that could not be made for a cause that is no command's failure and no failure of
    /// the machine: what was in the way, <paramref name="said"/> whole - a link the copy holds on the way to a file or at its
    /// '.git', or one at or on the way to the tree's configuration, a file on the way to the copy's root, something put at a
    /// directory's name since a rename of it held it, a '.git' file keeping the copy's history outside it or a '.git'
    /// directory whose <c>commondir</c> leads elsewhere, that holds a link or whose configuration names another work tree, something the sync does not manage of the other kind where the tree
    /// has a file or a directory (<see cref="Refusal"/>), git that could not answer in the tree (<see cref="AskedOfTheTreeAsync"/>),
    /// git that failed run on the copy - making it a repository, taking its history, its index (<see cref="RunOnTheCopyAsync"/>) - a copy that
    /// does not hold what was read once it was written (<c>SyncService.VerifyAsync</c>), a tree, or what a run kept, spelling
    /// one place two ways its file system finds as one (<c>SyncService.SpeltTwice</c>), or what a read out of a copy meets where it names a file or a
    /// directory - nothing there, the other kind, a link on the way where none is followed, a place the isolation hides, a
    /// directory holding no file to bring back (<see cref="LocalSyncTransport"/>'s reads and listings,
    /// <c>SyncService.ListedForPullAsync</c>). A file that changed while it was read is <see cref="ChangedAsRead"/>'s, and a
    /// tree that moved under the <c>sync</c> command is read where that command ends (<c>SyncService.EndOf</c>). Refused
    /// (<see cref="HarnessExit.Refused"/>): a refusal of the run,
    /// which a leg on the copy ends with nothing of it run (<see cref="KnownCauses.RefusalOfTheRun"/>), never a leg's
    /// <c>failed</c>, whose code (<see cref="HarnessExit.CommandFailed"/>) is a wrapped command's failure alone. A file of the
    /// copy or of the tree that could not be read, written or removed is the machine's, and stays unmeasured
    /// (<see cref="Unread"/>, <see cref="Unwritten"/>, <see cref="Unremoved"/>).
    /// </summary>
    /// <param name="said">What was in the way, and the remedy where there is one, as sentences of their own.</param>
    /// <param name="cause">What it was found by, where anything was raised.</param>
    /// <param name="noFile">
    /// What a read out of a copy - a pull's, a log brought back - found at the path it named
    /// where no file is (<see cref="HarnessException.NoFile"/>), so whoever answers a file gone since its tree was read asks
    /// that, never the code; <see cref="NoFileReason.None"/> for every other cause.
    /// </param>
    public static HarnessException Unmade(string said, Exception? cause = null, NoFileReason noFile = NoFileReason.None)
        => new(HarnessExit.Refused, said, cause) { NoFile = noFile };

    /// <summary>
    /// The one maker of the refusal of a file that changed while it was read to be carried, out of a tree or a copy, here or
    /// at a host: it ended before what it held as it was opened, or its pieces are not together what the first said of it.
    /// No command failed, so it is refused as what stands in a copy's way (<see cref="Unmade"/>,
    /// <see cref="HarnessExit.Refused"/>) and marked (<see cref="HarnessException.Changed"/>), so a reader of a run's tree
    /// answers it as the tree that moved (<see cref="MovedAsRead"/>, <c>SyncService.CarriedAsync</c>) by the mark, never by
    /// the code.
    /// </summary>
    /// <param name="said">Which file changed, where and how it was found, as sentences of their own.</param>
    /// <param name="cause">What the system raised, where it was found by that.</param>
    public static HarnessException ChangedAsRead(string said, Exception? cause = null)
        => new(HarnessExit.Refused, said, cause) { Changed = true };

    /// <summary>
    /// What git answers asked in the tree at <paramref name="root"/> as it is read for its copies - what it ignores, whether a
    /// rule still covers a path, its HEAD and history, its status, where its repository keeps what it packs, a pack of its
    /// history, whether it holds the commit a copy's HEAD names - through the one owner of git asked there: git's failure,
    /// as the git client raises it (<see cref="GitFailure.Exit"/>), refuses the copy, its words kept whole
    /// (<see cref="GitAnsweredAsync"/>) - no command the copy was for failed; every other failure passes as it was raised.
    /// Every ask of git in the tree for its copies goes through it, so none keeps a try of its own.
    /// </summary>
    /// <typeparam name="T">What git answers.</typeparam>
    /// <param name="root">The tree.</param>
    /// <param name="ask">Asks git in the tree, and nothing else that could fail in its code.</param>
    /// <exception cref="HarnessException">git could not answer there, refused (<see cref="HarnessExit.Refused"/>); or what else <paramref name="ask"/> raised, as it was raised.</exception>
    public static Task<T> AskedOfTheTreeAsync<T>(string root, Func<Task<T>> ask)
        => GitAnsweredAsync(ask, $"No copy of '{root}' can be made until git answers there.");

    /// <summary>
    /// What git answers run on the copy at <paramref name="root"/> - through its door to git, the one look for every command
    /// (<see cref="LocalSyncTransport"/>'s): making it a repository, reading its history, whether it is a repository of its
    /// own, taking the history it was sent - the pack indexed, its HEAD moved, the commit and all it names held after - and
    /// its index - through the one owner of git run there: git's failure, as the git client raises it
    /// (<see cref="GitFailure.Exit"/>), is what stands in the copy's way, refused naming the copy with git's words
    /// (<see cref="GitAnsweredAsync"/>) - no command the copy was for failed, and the same run meets it again; every other failure
    /// passes as it was raised. Every git run on a copy goes through it, here or at a host's agent alike, so none keeps a
    /// try of its own.
    /// </summary>
    /// <typeparam name="T">What git answers.</typeparam>
    /// <param name="root">The copy.</param>
    /// <param name="run">Runs git on the copy, and nothing else that could fail in its code.</param>
    /// <exception cref="HarnessException">git failed there, refused (<see cref="HarnessExit.Refused"/>); or what else <paramref name="run"/> raised, as it was raised.</exception>
    public static Task<T> RunOnTheCopyAsync<T>(string root, Func<Task<T>> run)
        => GitAnsweredAsync(run, $"The copy at '{root}' cannot be made until git answers there.");

    /// <summary>
    /// What <paramref name="git"/> answers, git's failure (<see cref="HarnessException.GitFailed"/>) refusing the copy it was
    /// for, its words kept whole and <paramref name="until"/> after them (<see cref="Unmade"/>); every other failure passes as
    /// it was raised. The one reading of git's failure as a copy is made, in the tree (<see cref="AskedOfTheTreeAsync"/>) and
    /// on the copy (<see cref="RunOnTheCopyAsync"/>) alike.
    /// </summary>
    /// <param name="git">Runs git, and nothing else that could fail in its code.</param>
    /// <param name="until">Which copy cannot be made until git answers, as a sentence of its own.</param>
    private static async Task<T> GitAnsweredAsync<T>(Func<Task<T>> git, string until)
    {
        ArgumentNullException.ThrowIfNull(git);

        try
        {
            return await git().ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.GitFailed)
        {
            throw Unmade($"{ReportText.Sentence(ex.Message)} {until}", ex);
        }
    }
}

/// <summary>
/// What a copy's '.git' directory holds that has git keep the copy's history elsewhere: a <c>commondir</c> leading anywhere
/// but to that directory itself (<see cref="Agents.Isolation.AgentIsolation.LeadsToItself(IFileSystem, string)"/>),
/// which git reads first of any repository and which then has it keep the objects, refs and packs in the repository it
/// names - a linked worktree's, outside the copy. One naming the directory itself, as a leg's isolated run leaves it, keeps
/// them there and passes. Something that is not the sync's own at a place of the copy, refused as one: the copy is refused
/// naming it (<see cref="SyncRefusals.Unmade"/>), with the remedy of removing it.
/// </summary>
/// <param name="path">What names the other repository.</param>
public sealed class HistoryElsewhereException(string path)
    : IOException($"'{path}' has git keep the copy's history in the repository it names, outside the copy")
{
    /// <summary>What names the other repository.</summary>
    public string Path { get; } = path;
}

/// <summary>
/// A configuration of a copy's '.git' directory that names another place as its work tree (<see cref="Git.GitOwnReach.WorkTreeElsewhere"/>), so git would write what it checks out
/// there, and this tool started in the copy would build there: the copy is refused naming it (<see cref="SyncRefusals.Unmade"/>), with the remedy of taking the setting out.
/// </summary>
/// <param name="path">The configuration file.</param>
/// <param name="named">The place, as it names it.</param>
public sealed class WorkTreeElsewhereException(string path, string named)
    : IOException($"'{path}' names '{ReportText.Printable(named)}' as the work tree (core.worktree), outside the copy")
{
    /// <summary>The configuration file.</summary>
    public string Path { get; } = path;
}
