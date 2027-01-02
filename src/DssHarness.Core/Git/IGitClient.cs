using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// Access to git. Wraps the git command line rather than a library binding: the
/// harness depends on git's own worktree semantics, and git is already a hard
/// prerequisite of every repository it serves.
/// </summary>
/// <remarks>
/// Every path this interface returns comes from git in one resolved form, with symbolic
/// links followed, so paths from different calls can be compared with each other. A path
/// the caller typed is only ever used to tell git where to start.
/// </remarks>
public interface IGitClient
{
    /// <summary>The trees whose git directories are pinned while isolated work writes there, which this client's git is run by; null where it keeps none.</summary>
    GitDirectoryPins? Pins => null;

    /// <summary>
    /// Whether git is not known missing: a usable git executable on PATH, or one whose place a look made before it starts
    /// cannot establish - the PATH listing an entry that is no whole path, which git's own start reads from where it starts
    /// (<see cref="Processes.IProcessRunner.Locate(string)"/>) and says it is not found there where it is not.
    /// </summary>
    bool IsInstalled();

    /// <summary>Whether <paramref name="directory"/> is inside a work tree.</summary>
    /// <exception cref="HarnessException">
    /// git could not inspect the directory, for example because it refuses a repository
    /// owned by another user. That is not the same answer as "not a repository".
    /// </exception>
    Task<bool> IsRepositoryAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Root of the work tree containing <paramref name="directory"/>, or <see langword="null"/>
    /// when it is not inside a repository. For a linked worktree this is the worktree's own
    /// root, not the main checkout. Read as git spells it, made whole by the one reading of a directory
    /// (<see cref="Platform.PlatformPaths.MadeWhole"/>).
    /// </summary>
    /// <exception cref="HarnessException">git could not inspect the directory, or answered a place no reader can tell - no whole path, or a form Windows reads
    /// as another place - which is never trimmed into another.</exception>
    Task<string?> GetRepositoryRootAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="GetRepositoryRootAsync"/>, and how far below that root <paramref name="directory"/> is, as <see cref="GitLocation.Prefix"/> tells it, by one git for both.
    /// </summary>
    /// <param name="directory">The directory git is asked in.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">As <see cref="GetRepositoryRootAsync"/>.</exception>
    Task<(string Root, string Prefix)?> GetRepositoryRootAndPrefixAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The top of the work tree git tells of at <paramref name="directory"/>, read as <see cref="GetRepositoryRootAsync"/>
    /// reads it, or <see langword="null"/> where it is inside no repository or git tells of no work tree there - a bare
    /// repository, or a git directory itself, which git answers by refusing to run outside a work tree. Only those answers are no work tree: every other failure is refused in its own words.
    /// </summary>
    /// <exception cref="HarnessException">git could not inspect the directory, or answered a place no reader can tell - no whole path, or a form Windows reads
    /// as another place - which is never trimmed into another.</exception>
    Task<string?> GetWorkTreeTopAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The repository's main worktree, even when <paramref name="directory"/> is inside a
    /// linked one, or <see langword="null"/> when it is not inside a repository - or when git
    /// names a git directory as the main worktree that records no checkout, as one made with
    /// --separate-git-dir does not, and <paramref name="directory"/> is in a linked worktree of
    /// it, where nothing says which checkout is the main one. This is where gitignored harness
    /// state (ssh secrets, the run lock) actually lives.
    /// </summary>
    /// <exception cref="HarnessException">
    /// git could not inspect the directory, or lists a main worktree no reader can tell (<see cref="UnplacedWorktree"/>),
    /// or answers such a place for its checkout - or, where the main worktree is a git directory recording none, lists a
    /// linked worktree no reader can tell, which may be the tree asked from.
    /// </exception>
    Task<GitWorktree?> GetMainWorktreeAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="GetMainWorktreeAsync(string, CancellationToken)"/> for whoever asked git for the top of the work tree at
    /// <paramref name="directory"/> already: where git lists that very place as the main worktree, it is the main checkout,
    /// and git is asked nothing more of it. With it comes the list of the repository's worktrees it was told from, so whoever needs both asks git once; null as there.
    /// </summary>
    /// <param name="directory">The directory git is asked in.</param>
    /// <param name="top">The top of the work tree at <paramref name="directory"/>, as <see cref="GetRepositoryRootAsync"/> answered it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    Task<(GitWorktree Main, GitWorktreeList Listed)?> GetMainWorktreeAsync(string directory, string top, CancellationToken cancellationToken = default);

    /// <summary>Whether the work tree has uncommitted changes, including untracked files.</summary>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    Task<bool> IsDirtyAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Porcelain status entries, one per changed path; a rename or copy is one entry, with its new path and the one it
    /// was made from. Untracked files and changed submodules are listed even where configuration would hide them; an
    /// untracked directory is one entry, and an ignored file is none. A file the disk spells otherwise than the index is
    /// one entry, under the index's name, save the names <see cref="IndexedInAnotherCaseAsync"/> keeps.
    /// </summary>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="GetStatusAsync(string, CancellationToken)"/>, with what lies under each of <paramref name="leftOut"/> left out,
    /// as git's own exclusion leaves it (<c>:(top,exclude,literal)</c>): an untracked directory holding nothing else is then no
    /// entry, and one holding more is still one. For a tree's own copies of another's - the copies hosts keep in it - which are
    /// no work of the tree's.
    /// </summary>
    /// <param name="directory">The work tree's top.</param>
    /// <param name="leftOut">Directories in it, each as this machine spells it, under <paramref name="directory"/>.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every path the work tree at <paramref name="directory"/> changes, as git names it: modified, staged or deleted;
    /// each file of an untracked directory, git's ignore rules followed - which a walk of the directory would not
    /// follow; and both the new and the old path of a rename or a copy. Asked with <c>-z</c>, so no path is ever
    /// quoted, and without git's optional locks, so asking writes nothing. A file the disk spells otherwise than the index
    /// is named once, under the index's name, save the names <see cref="IndexedInAnotherCaseAsync"/> keeps.
    /// </summary>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="ReadStatusAsync(string, CancellationToken)"/>, with what lies under each of <paramref name="leftOut"/> left
    /// out, as <see cref="GetStatusAsync(string, IReadOnlyList{string}, CancellationToken)"/> leaves it out - one spelling of
    /// that exclusion for both: no path under one is named. For a tree's own copies of another's - the copies hosts keep in
    /// an agent's worktree - which are no change of the tree's.
    /// </summary>
    /// <param name="directory">The work tree's top.</param>
    /// <param name="leftOut">Directories in it, each as this machine spells it, under <paramref name="directory"/>.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="GetStatusAsync(string, IReadOnlyList{string}, CancellationToken)"/> answers and the commit the tree's
    /// HEAD names (<see cref="ResolveCommitAsync"/>), told by one git: the commit is the one the changes staged are changes
    /// against, never one HEAD moved to between two questions.
    /// </summary>
    /// <param name="directory">The work tree's top.</param>
    /// <param name="leftOut">Directories in it, each as this machine spells it, under <paramref name="directory"/>.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    async Task<GitStatusAtHead> GetStatusAtHeadAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => new(
            await GetStatusAsync(directory, leftOut, cancellationToken).ConfigureAwait(false),
            await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// What <see cref="ReadStatusAsync(string, CancellationToken)"/> answers and the commit the tree's HEAD names, told by one
    /// git as <see cref="GetStatusAtHeadAsync"/> tells them.
    /// </summary>
    /// <param name="directory">The work tree's top.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    async Task<GitStatusAtHead> ReadStatusAtHeadAsync(string directory, CancellationToken cancellationToken = default)
        => new(
            await ReadStatusAsync(directory, cancellationToken).ConfigureAwait(false),
            await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// <see cref="ReadStatusAtHeadAsync(string, CancellationToken)"/>, with what lies under each of <paramref name="leftOut"/> left
    /// out, as <see cref="ReadStatusAsync(string, IReadOnlyList{string}, CancellationToken)"/> leaves it out.
    /// </summary>
    /// <param name="directory">The work tree's top.</param>
    /// <param name="leftOut">Directories in it, each as this machine spells it, under <paramref name="directory"/>.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not read the status.</exception>
    async Task<GitStatusAtHead> ReadStatusAtHeadAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => new(
            await ReadStatusAsync(directory, leftOut, cancellationToken).ConfigureAwait(false),
            await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Every tracked path whose working state under <paramref name="directory"/> differs from what <paramref name="commit"/>
    /// holds - its content, compared as git status compares it, the index's line-ending rules among them, or its mode
    /// where the repository trusts modes - its deletion included. An untracked file is not listed. Nothing is written.
    /// A set to ask of a path: a name that is not UTF-8 is no path this tool can ask about, and is not in it -
    /// <see cref="ListNamesChangedSinceAsync"/> lists every name.
    /// </summary>
    /// <exception cref="HarnessException">git could not compare the work tree with the commit.</exception>
    Task<IReadOnlySet<string>> ListChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="ListChangedSinceAsync"/> answers, every name as git holds it: a name that is not UTF-8 among them, for
    /// a caller that takes each name listed as a path to work with, and refuses one it cannot open.
    /// </summary>
    /// <exception cref="HarnessException">git could not compare the work tree with the commit.</exception>
    Task<IReadOnlyList<GitName>> ListNamesChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every name the index marks as one git need not look at - assume-unchanged or skip-worktree, whoever marked it - whose file, link or submodule is otherwise than the index
    /// holds it, its deletion included: what no status and no diff of the work tree lists. A file a sparse checkout left out is no change. The marks
    /// stand as they are: nothing is written.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not list the index or compare the files.</exception>
    Task<IReadOnlyList<GitName>> ListMarkedNamesChangedAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every path whose entry differs between the commits <paramref name="from"/> and <paramref name="to"/> - its content,
    /// its mode, its addition or its deletion, a submodule's commit among them - each name as git holds it: a rename is its
    /// two names. Neither the work tree nor the index is read. Nothing is written.
    /// </summary>
    /// <exception cref="HarnessException">git could not compare the two commits: one this repository does not hold, for one.</exception>
    Task<IReadOnlyList<GitName>> ListNamesChangedBetweenAsync(string directory, string from, string to, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <paramref name="commit"/> holds at each of <paramref name="paths"/>: a file and its blob, a directory, a
    /// submodule's entry and the commit it names - whether or not this repository holds that commit, on every version of
    /// git - or nothing. One git process for them all, and one listing of the commit where git could not read one of them
    /// by its object: a path the commit does not hold, or a submodule's entry naming a commit this repository does not.
    /// </summary>
    /// <exception cref="HarnessException">
    /// git could not read the commit, answer for every path, or read a file the commit lists.
    /// </exception>
    Task<IReadOnlyDictionary<string, GitHeld>> HeldAtAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The entry <paramref name="commit"/> holds at each of <paramref name="paths"/> - its mode among it, which says
    /// whether a file can be run and whether it is a symbolic link - asked for those paths alone; a path the commit holds
    /// nothing at is in no answer.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="paths">Paths from the repository's root, with forward separators, as git names them, each read literally.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not list the commit.</exception>
    Task<IReadOnlyDictionary<string, GitEntry>> ListEntriesAtAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What the history of <paramref name="tip"/> held at each of <paramref name="paths"/>, newest first: every version
    /// found among every commit of it that changed any of them - a commit a merge dropped among them, since what it held
    /// was still that history's - each with a commit that holds it there. The whole history is read, by git's own walk,
    /// which visits each commit once: no number of commits stops it, so no version is left unread for being old.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="tip">The commit whose history is read, or a name of it, read as <see cref="ResolveCommitAsync"/> reads it.</param>
    /// <param name="paths">Paths from the repository's root, with forward separators, as git names them, each read literally.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not walk the history, or answer for every commit and path.</exception>
    Task<GitPathHistory> ListHeldInHistoryAsync(
        string directory,
        string tip,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The commits <paramref name="tips"/> reach that no ref does, neither one of this repository's, its HEAD among them, nor
    /// one of a repository it borrows objects from as git finds that one's, nor one of <paramref name="kept"/>, each with its parents. A tip the store holds no more is passed over.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="tips">Commit ids, any number of them.</param>
    /// <param name="kept">What the refs of the repository it borrows objects from name, asked of that one (<see cref="RefCommits"/>); none where git's own finding of them does.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list them.</exception>
    Task<IReadOnlyList<GitCommitParents>> ListBeyondEveryRefAsync(string directory, IReadOnlyList<string> tips, IReadOnlyList<string> kept, CancellationToken cancellationToken = default);

    /// <summary>
    /// What each of <paramref name="changes"/> changed, file by file, in their order: a commit against the one it is told to be
    /// compared with, or against the one it was made on. One that changed no file answers none.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="changes">Each commit's id - no merge's, unless compared with one - and the commit it is compared with; null for the one it was made on, or for nothing where it began a history.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not compare them, or answered in a shape this build cannot read.</exception>
    Task<IReadOnlyList<IReadOnlyList<GitFilePatch>>> ListFilePatchesAsync(
        string directory,
        IReadOnlyList<(string Commit, string? Before)> changes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The change each commit of the history of <paramref name="tip"/> made to each of <paramref name="paths"/>, but those the
    /// history of any of <paramref name="leftOut"/> holds, as <see cref="GitFilePatch.Patches"/> tells one: the same where the
    /// file, its modes, and the lines before and after are, spaces among them, whatever else the file holds; and, of a file git
    /// writes no lines of, where the blobs are. One walk of it. A merge's own change is not among them, nor one of a path that
    /// holds a line break.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="tip">A commit id.</param>
    /// <param name="leftOut">Commit ids, any number of them.</param>
    /// <param name="paths">Paths from the repository's root, with forward separators, as git names them, each read literally.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not walk the history.</exception>
    Task<IReadOnlySet<string>> ListPatchesAsync(
        string directory,
        string tip,
        IReadOnlyList<string> leftOut,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Every rename of the file at <paramref name="path"/> in the history of <paramref name="tip"/>, newest first: the
    /// file followed back across each, as <c>git log --follow</c> follows one file, so the path it had before a rename is
    /// where its older history is read. A path-limited walk (<see cref="ListHeldInHistoryAsync"/>) stops where the file was
    /// renamed, for the name it had then is outside the path; a rename to or from a name that is not UTF-8 ends the list,
    /// since the history before it cannot be asked for by name.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="tip">The commit whose history is read, or a name of it.</param>
    /// <param name="path">The file's path at <paramref name="tip"/>, from the repository's root, with forward separators, read literally.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not walk the history, or answered in a shape this build cannot read.</exception>
    Task<IReadOnlyList<GitRename>> ListRenamesAsync(
        string directory,
        string tip,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The blob each of <paramref name="paths"/> would be stored as at its own path in the work tree at
    /// <paramref name="directory"/>, in the same order: the one <c>git add</c> would record for its bytes as they stand -
    /// read through the clean filters and the line-ending rules of that path, its line endings kept where the work tree's
    /// index holds the path with carriage returns, as git keeps them, and never the entry's blob for a file the index
    /// marks unchanged. Nothing in the repository is written - neither its index nor its objects.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="paths">Files in it, relative to the root, with forward separators.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not read a file, a filter of its path failed, or the path's attributes cannot be told to git.</exception>
    Task<IReadOnlyList<string>> ListStagedIdsAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Each of <paramref name="contents"/> as git would store it at <paramref name="path"/> in the work tree at
    /// <paramref name="directory"/>, in the same order: a blob's bytes as they are, and a file's or bytes in hand as
    /// <c>git add</c> would record them were they the file there - through the clean filters and the line-ending rules of
    /// that path, their line endings kept where the work tree's index holds the path with carriage returns, as git keeps
    /// them. Nothing in the repository is written - neither its index nor its objects.
    /// </summary>
    /// <param name="directory">The work tree's root, whose attributes and configuration say how the path is stored.</param>
    /// <param name="path">The path whose rules apply, relative to the root, with forward separators.</param>
    /// <param name="contents">The contents to read.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not read one of them as it would store it: a filter that failed, a blob it does not hold, or attributes of the path that cannot be told to it.</exception>
    Task<IReadOnlyList<byte[]>> ReadStagedAsync(string directory, string path, IReadOnlyList<GitContent> contents, CancellationToken cancellationToken = default);

    /// <summary>
    /// The bytes git would write into the work tree at <paramref name="directory"/> for <paramref name="staged"/> checked
    /// out at <paramref name="path"/>: the smudge filters and the line-ending rules of that path applied. Nothing in the
    /// repository is written.
    /// </summary>
    /// <param name="directory">The work tree's root, whose attributes and configuration say how the path is checked out.</param>
    /// <param name="path">The path whose rules apply, relative to the root, with forward separators.</param>
    /// <param name="staged">The bytes as git stores them.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not check them out: a filter that failed, for one.</exception>
    Task<byte[]> ReadCheckedOutAsync(string directory, string path, byte[] staged, CancellationToken cancellationToken = default);

    /// <summary>
    /// Three versions of the file at <paramref name="path"/> merged as <c>git merge-file</c> merges them, over files on
    /// disk and git's store, whatever their size: each brought to the form git stores it in at that path - a blob as it
    /// is, a file or bytes in hand through the path's clean filters and line-ending rules - and merged in that form.
    /// Clean, the merged text is written into the repository's objects, as git writes any object, and named by its blob
    /// id, with how many hunks each side changed; in conflict, every conflict counted by its markers and shown whole,
    /// each side under its name and what both held between them; or not merged at all, in git's own words - a version git
    /// could not bring to the form it stores among them, a filter that failed on it - which is an answer and no failure of
    /// the question. No content passes through this process's memory but the lines of the conflicts it shows.
    /// </summary>
    /// <param name="directory">The work tree's root, whose attributes and configuration say how the path is stored.</param>
    /// <param name="path">The path whose rules apply, relative to the root, with forward separators.</param>
    /// <param name="versions">What both sides held, the side the merge is made into, and the side merged in, in that order.</param>
    /// <param name="names">What the three are called in a conflict's markers.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <param name="said">What says the character set of the file where its bytes do not: the lines of its conflicts, where they are not all UTF-8, are shown in it; null where nothing does.</param>
    /// <exception cref="HarnessException">git could not be run, or the versions could not be written for it to read.</exception>
    Task<GitTextMerge> MergeAsync(string directory, string path, IReadOnlyList<GitContent> versions, GitMergeNames names, CancellationToken cancellationToken = default, Func<CharacterSet?>? said = null);

    /// <summary>
    /// Hands <paramref name="use"/> the file git would write into the work tree at <paramref name="directory"/> for
    /// <paramref name="blob"/> checked out at <paramref name="path"/> - the path's smudge filters and line-ending rules
    /// applied, and the file one that can be run where <paramref name="executable"/> says so and the platform keeps such
    /// a bit - in a directory of the question's own, removed once <paramref name="use"/> has answered: a merged file of
    /// any size reaches its trees through a file on disk, never through this process's memory. Nothing in the work tree,
    /// its index or the repository is written.
    /// </summary>
    /// <typeparam name="T">What <paramref name="use"/> answers.</typeparam>
    /// <param name="directory">The work tree's root, whose attributes and configuration say how the path is checked out.</param>
    /// <param name="path">The path whose rules apply, relative to the root, with forward separators.</param>
    /// <param name="blob">The blob, as git stores it, which the repository's objects hold.</param>
    /// <param name="executable">Whether the file is written as one that can be run.</param>
    /// <param name="use">Reads the file, given its path; the file is gone once it answers.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not check it out: a filter that failed, or a blob it does not hold.</exception>
    Task<T> CheckedOutAsync<T>(string directory, string path, string blob, bool executable, Func<string, Task<T>> use, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands <paramref name="use"/> the directory under which git wrote each of <paramref name="files"/>, at its own path,
    /// as it would write it into the work tree at <paramref name="directory"/> - as <see cref="CheckedOutAsync"/> writes
    /// one, none of them made one that can be run - in a directory of the question's own, removed once
    /// <paramref name="use"/> has answered; with each git cannot check out, and why: a filter it requires that failed on
    /// the file, or a blob it does not hold, costs no other file. Two git processes where it can check them all out, and a
    /// few more where it cannot, however many the files and however many of those it cannot. One checked out through a
    /// filter it requires whose one process serves every file is said not to be where any file is not and the filter left
    /// it as git stores it, for nothing then tells that from one it failed on.
    /// </summary>
    /// <typeparam name="T">What <paramref name="use"/> answers.</typeparam>
    /// <param name="directory">The work tree's root, whose attributes and configuration say how each path is checked out.</param>
    /// <param name="files">Each path, relative to the root with forward separators and once, with the blob checked out there.</param>
    /// <param name="use">
    /// Reads the files, given the directory they are under and, by its path, why each that could not be checked out was
    /// not, whatever is at that path; they are gone once it answers.
    /// </param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not be asked: an entry it refuses, or a failure that is of no one file.</exception>
    Task<T> CheckedOutTogetherAsync<T>(
        string directory,
        IReadOnlyList<(string Path, string Blob)> files,
        Func<string, IReadOnlyDictionary<string, string>, Task<T>> use,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands <paramref name="use"/> a file holding the bytes of <paramref name="blob"/> as git stores them, unpacked by git
    /// itself, which converts nothing, in a directory of the question's own removed once <paramref name="use"/> has
    /// answered: a blob of any size is read from a file on disk, never through this process's memory.
    /// </summary>
    /// <typeparam name="T">What <paramref name="use"/> answers.</typeparam>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="blob">The blob's id.</param>
    /// <param name="use">Reads the file, given its path; the file is gone once it answers.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git holds no such blob, or could not be asked.</exception>
    Task<T> UnpackedAsync<T>(string directory, string blob, Func<string, Task<T>> use, CancellationToken cancellationToken = default);

    /// <summary>
    /// The objects <paramref name="objects"/> names, in order, each as its bytes, read by one git process;
    /// <see langword="null"/> for one that is no blob git can read.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="objects">Blob ids, or names git reads as one, none holding a line break.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not answer.</exception>
    Task<IReadOnlyList<byte[]?>> ReadBlobsAsync(string directory, IReadOnlyList<string> objects, CancellationToken cancellationToken = default);

    /// <summary>
    /// The size in bytes of each blob <paramref name="objects"/> names, in order, asked of one git process without reading
    /// any; <see langword="null"/> for one that is no blob git holds.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="objects">Blob ids, or names git reads as one, none holding a line break.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not answer, or answered other than it was asked.</exception>
    Task<IReadOnlyList<long?>> ReadBlobSizesAsync(string directory, IReadOnlyList<string> objects, CancellationToken cancellationToken = default);

    /// <summary>
    /// What git's attributes declare for each of <paramref name="paths"/> in the work tree at <paramref name="directory"/>:
    /// for each path, each of <paramref name="attributes"/> with what <c>git check-attr</c> answers for it - its value, or
    /// one of <see cref="GitAttributes"/>. Asked of git rather than parsed: git's own precedence between patterns,
    /// directories and the repository's info attributes is the answer, and a second reading of it would be a second answer.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="attributes">The attributes to ask about.</param>
    /// <param name="paths">Paths relative to the root, with forward separators, whether or not a file is there.</param>
    /// <param name="unread">
    /// What git failing to answer leaves undone, as its refusal says it after "git check-attr failed, so"; null says that
    /// what the attributes declare for the paths could not be read.
    /// </param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not answer.</exception>
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ReadAttributesAsync(
        string directory,
        IReadOnlyList<string> attributes,
        IReadOnlyList<string> paths,
        string? unread = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every worktree attached to the repository, the main worktree first: each as git printed it
    /// (<see cref="GitWorktree.Spelled"/>), never trimmed, its place made whole by the one reading of a directory
    /// (<see cref="Platform.PlatformPaths.MadeWhole"/>); one that reading makes none of is handed out apart
    /// (<see cref="UnplacedWorktree"/>), never trimmed into another place, for its reader to refuse
    /// (<see cref="GitWorktreeList.EachPlaced"/>) or say (<see cref="GitWorktreeList.Said"/>).
    /// </summary>
    /// <exception cref="HarnessException">git could not list them.</exception>
    Task<GitWorktreeList> ListWorktreesAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Where <paramref name="directory"/> sits in its repository, or <see langword="null"/> when it is
    /// not inside one: its git directory read as git spells it, made whole by the one reading of a directory
    /// (<see cref="Platform.PlatformPaths.MadeWhole"/>).
    /// </summary>
    /// <exception cref="HarnessException">git could not inspect the directory, or answered a place no reader can tell - no whole path, or a form Windows reads
    /// as another place - which is never trimmed into another.</exception>
    Task<GitLocation?> GetLocationAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="GetLocationAsync"/> answers of <paramref name="directory"/> and the commit its HEAD names
    /// (<see cref="ResolveCommitAsync"/>), null for each git answers none of: asked of one git, and of one each where that one
    /// could not answer both.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">As <see cref="GetLocationAsync"/> and <see cref="ResolveCommitAsync"/>.</exception>
    async Task<(GitLocation? Location, string? Head)> GetLocationAtHeadAsync(string directory, CancellationToken cancellationToken = default)
        => (await GetLocationAsync(directory, cancellationToken).ConfigureAwait(false), await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// The index entries below <paramref name="directory"/>, with paths relative to it, and the flags
    /// that can hide an edit from status, as <c>ls-files --stage -v -z</c> lists them - a conflicted path once
    /// for each of its stages - without taking the index's lock.
    /// </summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="nested">The repository in its work tree whose index is listed instead, by its own root.</param>
    /// <exception cref="HarnessException">git could not read the index, or listed what this build cannot read.</exception>
    Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, CancellationToken cancellationToken = default, NestedRepository? nested = null);

    /// <summary>
    /// What the index lists of <paramref name="paths"/> alone, as <see cref="ListIndexAsync(string, CancellationToken, NestedRepository?)"/>
    /// lists every entry: each path named as it is spelt, never read as a pattern, and given in batches no command line
    /// outgrows.
    /// </summary>
    /// <param name="directory">The directory git runs in, which the paths are relative to.</param>
    /// <param name="paths">The paths, with forward separators.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not read the index, or listed what this build cannot read.</exception>
    Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether git takes whether a file can be run from the file itself in the work tree at <paramref name="directory"/>: the
    /// platform keeps it with a file, and the repository trusts it (<c>core.filemode</c>, which git sets false as it makes a
    /// repository on a file system that keeps none). Never on Windows. The one owner of whether what the files of a place say
    /// of it means anything, asked once for a place: of a directory that is no repository's top, the nearest repository that
    /// holds it answers; and where none does, its files are believed, for nothing looked at says otherwise.
    /// </summary>
    /// <param name="directory">A directory of the work tree, or one in no repository.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    Task<bool> TrustsExecutableAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which files the index of the work tree at <paramref name="directory"/>, and that of each repository nested in it,
    /// record as ones that can be run, where git goes by that record; <see langword="null"/> where it goes by each file's own
    /// bit (<see cref="TrustsExecutableAsync"/>). A file in conflict is recorded as its own side's entry is, else as what
    /// both came from, else as the other side's: the entry git itself keeps the mode of.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="own">What its own index lists (<see cref="ListIndexAsync(string, CancellationToken, NestedRepository?)"/>), as the asker was told it.</param>
    /// <param name="nested">Each directory below it that holds a <c>.git</c> of its own, by its path from it with forward separators.</param>
    /// <param name="cancellationToken">Cancels the git processes: one listing for each repository nested.</param>
    Task<RecordedExecutable?> RecordedExecutableAsync(string directory, IReadOnlyList<GitIndexEntry> own, IReadOnlyCollection<string> nested, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the index of the repository at <paramref name="directory"/> hold exactly <paramref name="paths"/>:
    /// each one's bytes as they stand on disk, and no entry they do not name. A path with no file at it is
    /// not held.
    /// </summary>
    /// <param name="directory">The top of the repository's own work tree.</param>
    /// <param name="paths">The files the index is to hold, relative to <paramref name="directory"/>, with forward separators.</param>
    /// <param name="executable">
    /// The files among them that can be run, recorded so where git does not go by a file's own bit
    /// (<see cref="TrustsExecutableAsync"/>); where it does, each is recorded as it stands.
    /// </param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <param name="submodules">
    /// The submodules the index is to record besides, each by its path and the commit it is at; none where null. None of
    /// <paramref name="paths"/> is below one.
    /// </param>
    /// <exception cref="HarnessException">
    /// <paramref name="directory"/> is not the top of a repository of its own, git could not read the files or
    /// write the index, or a lock on the index is there that is not provably one this tool's own sync left.
    /// </exception>
    /// <remarks>
    /// For a tree whose files some other process placed, and whose index is its record of which files
    /// are its own: a copy a sync made has its files written and none of them staged, and everything that
    /// reads "the files git tracks" there then reads none. The bytes are read through no filter and no
    /// line-ending conversion, so a filter the machine cannot run stops nothing, and the index is built whole
    /// beside the one git reads and put in its place by git's own lock protocol: a lock another git holds, or
    /// may, is refused naming it - git records no holder, so none is proved stopped - and one a sync of this
    /// tool's own left between its two renames, proved its own by the record it wrote first, is let go.
    /// </remarks>
    Task IndexExactlyAsync(string directory, IReadOnlyCollection<string> paths, IReadOnlySet<string> executable, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? submodules = null);

    /// <summary>
    /// Makes the work tree at <paramref name="directory"/>, and its index, hold at each of <paramref name="paths"/> what
    /// <paramref name="commit"/> holds there, written through git's own filters and line-ending rules, and removes each
    /// one it does not hold: <c>git checkout --no-overlay</c>, every path read literally. No other path is touched, and
    /// HEAD does not move.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="paths">Paths relative to the root, with forward separators, as git names them.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not write them.</exception>
    Task CheckOutAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which of <paramref name="paths"/> the work tree at <paramref name="directory"/> holds as <paramref name="commit"/>
    /// holds them, each a file there: compared as git status would compare them were the commit's entry the index's - the
    /// content through the clean filters and the line-ending rules, and the mode where the repository trusts modes -
    /// whatever the work tree's own index says of the path, nothing included. A path the commit holds no file at is in no
    /// answer. Nothing in the repository is written.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="paths">Paths relative to the root, with forward separators, as git names them.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not list the commit or compare the files.</exception>
    Task<IReadOnlySet<string>> ListHeldAsAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the HEAD of the work tree at <paramref name="directory"/> - the branch it is on, where it is on one - and its
    /// index to <paramref name="commit"/>, and leaves every file in the work tree as it is: <c>git reset --mixed</c>.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not move them.</exception>
    Task ResetToAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>The index file git uses for the work tree at <paramref name="directory"/>, as an absolute path.</summary>
    /// <exception cref="HarnessException">git could not say.</exception>
    Task<string> GetIndexFileAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Where git keeps the file <paramref name="name"/> below its git directory for the work tree at
    /// <paramref name="directory"/> (<c>git rev-parse --git-path</c>): git's answer as it spells it, never trimmed, made
    /// whole by the one reading of a place git prints (from <paramref name="directory"/>, where git answers relative to it).
    /// </summary>
    /// <param name="directory">The work tree git is asked in.</param>
    /// <param name="name">The name below the git directory: <c>info/exclude</c>.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">
    /// git could not say, answered nothing, or answered a place no reader can tell - no whole path, or a form Windows reads
    /// as another place - which is never trimmed into another.
    /// </exception>
    Task<string> GetGitFileAsync(string directory, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which files marked assume-unchanged or skip-worktree differ from the index, as status would
    /// see them without the marks, line-ending rules included. The marks are cleared in
    /// <paramref name="indexCopy"/>, a copy of the work tree's index that git may change, never in the
    /// index itself. The paths are relative to <paramref name="directory"/>, and must exist on disk.
    /// </summary>
    /// <exception cref="HarnessException">git could not answer.</exception>
    Task<IReadOnlyList<string>> FindEditedFilesAsync(
        string directory,
        string indexCopy,
        IReadOnlyList<string> assumedUnchanged,
        IReadOnlyList<string> skipWorktree,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The git directory of the repository at <paramref name="path"/>, or of the one a .git file there
    /// points to, or <see langword="null"/> when <paramref name="path"/> is neither: read as git spells it, made whole by
    /// the one reading of a directory (<see cref="Platform.PlatformPaths.MadeWhole"/>).
    /// </summary>
    /// <exception cref="HarnessException">
    /// git could not look, or answered a place no reader can tell - no whole path, or a form Windows reads as another
    /// place - which is never trimmed into another.
    /// </exception>
    Task<string?> ResolveGitDirectoryAsync(string directory, string path, CancellationToken cancellationToken = default);

    /// <summary>How many commits <c>git rev-list</c> selects from <paramref name="revisions"/>.</summary>
    /// <exception cref="HarnessException">git could not walk the history.</exception>
    Task<int> CountCommitsAsync(
        string directory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null);

    /// <summary>
    /// Each commit between <paramref name="from"/> and <paramref name="to"/> that touched one of
    /// <paramref name="paths"/>, renames followed - a rename names the path it moved to - as
    /// <c>git log --name-status --find-renames</c> reads them: one commit and one path a pair, a
    /// path touched twice by one commit twice. What asks is the class-closure check, which counts
    /// the hands a home felt: every pair names whose hand it was, so the item's own commits are
    /// left out by the one that reads them.
    /// </summary>
    /// <param name="directory">The repository.</param>
    /// <param name="from">The commit the count starts after; null for every commit <paramref name="to"/> stands on.</param>
    /// <param name="to">The commit it counts to.</param>
    /// <param name="paths">The paths counted, from the tree's root with forward separators.</param>
    /// <param name="comparison">
    /// How a path git names is matched to one of <paramref name="paths"/>: as the machine compares paths, so where it does
    /// not tell case apart a path asked in another case than git's is counted - each pair names the path as git does.
    /// </param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <exception cref="HarnessException">git could not walk the history.</exception>
    Task<IReadOnlyList<GitTouch>> CountTouchesAsync(
        string directory,
        string? from,
        string to,
        IReadOnlyList<string> paths,
        StringComparison comparison,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="CountCommitsAsync"/> answers, asked of the repository whose git directory is
    /// <paramref name="gitDirectory"/>, without its work tree, which may be gone: a submodule's
    /// repository after its checkout was removed, for one. Whoever's its configuration is, nothing is fetched that it lacks.
    /// </summary>
    /// <exception cref="HarnessException">git could not walk the history.</exception>
    Task<int> CountRepositoryCommitsAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null);

    /// <summary>
    /// How many of the commits <see cref="CountRepositoryCommitsAsync"/> counts were committed by the person whose git this is: by the address git would commit
    /// with in that repository now, in any case. None where git has none there, as it commits nothing then. The address is compared here and told to nobody.
    /// </summary>
    /// <param name="gitDirectory">The repository's git directory.</param>
    /// <param name="revisions">The commits, as <c>git rev-list</c> takes them.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="kept">Commits left out, with all each reaches.</param>
    /// <exception cref="HarnessException">git could not walk the history.</exception>
    Task<int> CountCommittedHereAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null);

    /// <summary>
    /// Whether the repository whose git directory is <paramref name="gitDirectory"/> names a stash, whose commits are never
    /// read, nor fetched where they are not there.
    /// </summary>
    /// <exception cref="HarnessException">git could not look.</exception>
    Task<bool> HasStashAsync(string gitDirectory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether a path is ignored by git's ignore rules: by the rules alone, whether git tracks it or not - or, where
    /// <paramref name="asTheIndexHolds"/>, as git reads it for a status, a path the index tracks never ignored.
    /// </summary>
    /// <param name="directory">The work tree.</param>
    /// <param name="path">The path, relative to it.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <param name="asTheIndexHolds">Whether a path the index tracks reads as not ignored, as git itself reads it.</param>
    /// <exception cref="HarnessException">git could not say.</exception>
    Task<bool> IsIgnoredAsync(string directory, string path, CancellationToken cancellationToken = default, bool asTheIndexHolds = false);

    /// <summary>
    /// Whether the repository at <paramref name="directory"/> ignores case in the names of its paths: its
    /// <c>core.ignorecase</c>, which git sets where the file system it was made on does, and false where it is not set.
    /// </summary>
    /// <exception cref="HarnessException">git could not read the configuration.</exception>
    Task<bool> IgnoresCaseAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which of <paramref name="untracked"/> - files git status called untracked, by their paths from the top of the tree -
    /// are a file the index holds under another spelling, where the repository at <paramref name="directory"/> says by its
    /// core.ignorecase that it heeds case: there git lists a file the disk spells otherwise than its index twice, changed
    /// under the index's name and untracked under the disk's, though the directory holds one file. Decided file by file, as
    /// each directory compares names: one is that file only where every directory the two spell differently lists the
    /// untracked spelling alone and does not tell names apart by case; a new file beside a tracked one a directory tells
    /// apart, or beside a tracked one deleted, is not, nor is a name whose differing part holds a character outside ASCII,
    /// which may be composed otherwise in Unicode on disk than git gives it. Empty where the repository says it ignores
    /// case: git already finds such a name in its index. An untracked
    /// directory, named as one entry, is never among them. git's ignore rules are left as the repository has them.
    /// </summary>
    /// <exception cref="HarnessException">git could not read the configuration or the index.</exception>
    Task<IReadOnlySet<string>> IndexedInAnotherCaseAsync(string directory, IReadOnlyCollection<string> untracked, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which rule decides each of <paramref name="paths"/> in the work tree at
    /// <paramref name="directory"/>, whether or not the path exists or is tracked.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="paths">Paths relative to that root, with forward separators.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <returns>
    /// One decision per path, in the order asked. A path git would not answer about - one beyond a symbolic
    /// link - where it can answer about the work tree at all, says why in <see cref="IgnoreDecision.Unanswered"/>.
    /// </returns>
    /// <exception cref="HarnessException">git could not answer about the work tree at all, or answered in another form or about other paths.</exception>
    /// <remarks>
    /// git's own answer rather than a reading of the rules: what a rule matches depends on its file's
    /// directory, on every rule before and after it, and on whether a directory above the path is
    /// already excluded, where no re-include reaches. Asked without the index, so a tracked file is
    /// judged by the rules alone. git names no re-include that matched a directory above the path, and
    /// matches a rule ending in <c>/</c> against the path itself only where it is a directory that
    /// exists - never a link to one.
    /// </remarks>
    Task<IReadOnlyList<IgnoreDecision>> ExplainIgnoredAsync(
        string directory,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Which of <paramref name="paths"/> git ignores in the work tree at <paramref name="directory"/>, as <c>git add</c>
    /// judges them, whether or not a file is there: a file git tracks is never ignored, whatever the rules say, and a path
    /// git will not answer about - one below a submodule, or beyond a symbolic link - is one <c>git add</c> refuses too,
    /// and none it ignores.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="paths">Paths relative to that root, with forward separators.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not answer about the work tree at all: an unknown answer is never "nothing ignored".</exception>
    Task<IReadOnlySet<string>> FindIgnoredAsync(
        string directory,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The full id of the commit <paramref name="reference"/> names, or <see langword="null"/> when it
    /// names none.
    /// </summary>
    /// <exception cref="HarnessException">git could not answer at all.</exception>
    Task<string?> ResolveCommitAsync(string directory, string reference, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="ResolveCommitAsync"/> answers of each of <paramref name="references"/>, in their order: asked of one
    /// git, however many they are, and of none where there are none.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="references">The references, each a whole ref's name.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not answer at all.</exception>
    async Task<IReadOnlyList<string?>> ResolveCommitsAsync(string directory, IReadOnlyList<string> references, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(references);

        var commits = new List<string?>(references.Count);

        foreach (var reference in references)
        {
            commits.Add(await ResolveCommitAsync(directory, reference, cancellationToken).ConfigureAwait(false));
        }

        return commits;
    }

    /// <summary>
    /// Deletes each of <paramref name="references"/>; one that is not there is deleted already, as git takes it. Asked of one
    /// git, which deletes all of them or none, and of one each where it deleted none, so one that cannot be deleted keeps no
    /// other.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="references">The refs, by their whole names.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>Each that could not be deleted, with why; empty where every one is gone.</returns>
    async Task<IReadOnlyList<(string Ref, string Why)>> DeleteRefsAsync(string directory, IReadOnlyList<string> references, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(references);

        var left = new List<(string Ref, string Why)>();

        foreach (var reference in references)
        {
            var deleted = await RunAsync(directory, ["update-ref", "-d", reference], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!deleted.Succeeded)
            {
                left.Add((reference, deleted.FailureMessage));
            }
        }

        return left;
    }

    /// <summary>
    /// The parents <paramref name="commit"/>'s own object names, in its order - none for a root commit - as the object
    /// holds them: no graft, no shallow boundary and no replacement stands in their place.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not read the commit: one this repository does not hold, for one.</exception>
    Task<IReadOnlyList<string>> ParentsOfAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every ref of the repository's, by its full name in git's order, with the object it names - a tag's own object peeled
    /// to what the tag names. HEAD is no ref of these: it is the work tree's own.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list them.</exception>
    Task<IReadOnlyList<GitRef>> ListRefsAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The full id of every commit the repository holds whose id begins with <paramref name="prefix"/>, in order, read from
    /// its objects alone: git lists each object whose id begins with it (<c>rev-parse --disambiguate</c>), reading no ref's
    /// name, so a branch spelled in hex never stands in for one, and one question of the kind of them all keeps each that is
    /// itself a commit - a tree, a blob or a tag's own object left out. None where no commit's id begins with it, or where it
    /// is shorter than the 4 digits git lists by or longer than the repository's ids.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="prefix">A run of the hex digits 0-9 and a-f.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="ArgumentException"><paramref name="prefix"/> is empty, or holds what is no such digit.</exception>
    /// <exception cref="HarnessException">git could not list them, or answered other than it was asked.</exception>
    Task<IReadOnlyList<string>> ListCommitsStartingAsync(string directory, string prefix, CancellationToken cancellationToken = default);

    /// <summary>
    /// Where the history of <paramref name="first"/> parts from that of <paramref name="others"/>: the full id, as
    /// <see cref="ResolveCommitAsync"/> returns one, of the best common ancestor <c>git merge-base</c> names - which is
    /// <paramref name="first"/> itself where it is an ancestor of them - or <see langword="null"/> where they share no
    /// history and the clone is known to hold all of it. Several others are read as git reads them, as the commit merging
    /// them all would be: HEAD and each commit an unfinished merge brings in, for one. In a shallow clone whose history
    /// may stop before they part, a commit another's own object names as a parent is still that answer.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="first">A commit, or a name of one, read as <see cref="ResolveCommitAsync"/> reads it.</param>
    /// <param name="others">At least one commit, or name of one, each read as <see cref="ResolveCommitAsync"/> reads it.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">
    /// git could not answer: a name that names no commit, for one, or a shallow clone whose history may stop before they
    /// part, or one that cannot say whether it holds the whole history, which are never answered as histories that share
    /// nothing.
    /// </exception>
    Task<string?> MergeBaseAsync(string directory, string first, IReadOnlyList<string> others, CancellationToken cancellationToken = default);

    /// <summary>The branch the HEAD at <paramref name="directory"/> is on, as git names it short, or <see langword="null"/> where it is on none - a detached HEAD.</summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not answer.</exception>
    Task<string?> GetBranchAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The commits an unfinished merge in the work tree at <paramref name="directory"/> is bringing into HEAD, as its
    /// MERGE_HEAD records them, or none where no merge is in progress. The work tree then holds what they bring, as far
    /// as git could merge it.
    /// </summary>
    /// <exception cref="HarnessException">git could not say where the record is kept, or it could not be read.</exception>
    Task<IReadOnlyList<string>> ListMergeHeadsAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="GetBranchAsync"/> and <see cref="ListMergeHeadsAsync"/> answer, told by one git where HEAD names a commit; asked
    /// one by one where it names none yet, or where git calls one of the names ambiguous.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not answer, or the record could not be read.</exception>
    async Task<(string? Branch, IReadOnlyList<string> MergeHeads)> GetBranchAndMergeHeadsAsync(string directory, CancellationToken cancellationToken = default)
        => (
            await GetBranchAsync(directory, cancellationToken).ConfigureAwait(false),
            await ListMergeHeadsAsync(directory, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Whether the clone holding <paramref name="directory"/> is shallow, its history cut short, or <see langword="null"/>
    /// where git could not say.
    /// </summary>
    Task<bool?> IsShallowAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// A file's content at <paramref name="commit"/>, or <see langword="null"/> when no file was
    /// there.
    /// </summary>
    /// <param name="directory">The repository's root, which <paramref name="relativePath"/> is relative to.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="relativePath">The file, relative to the repository root.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">
    /// git could not read the commit, or lists the file there and could not read it.
    /// </exception>
    Task<string?> ReadFileAtCommitAsync(
        string directory,
        string commit,
        string relativePath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Each file's content at <paramref name="commit"/>, keyed by its path as given, with
    /// <see langword="null"/> for one that is not a file there. All of them are read by one git
    /// process; a path that names no file costs one listing of the commit more, which is what tells it
    /// from a file git lists and cannot read.
    /// </summary>
    /// <param name="directory">The repository's root, which the paths are relative to.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="relativePaths">The files, relative to the repository root and spelled as git spells them.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">
    /// git could not read the commit, or lists one of the files there and could not read it.
    /// </exception>
    Task<IReadOnlyDictionary<string, string?>> ReadFilesAtCommitAsync(
        string directory,
        string commit,
        IReadOnlyList<string> relativePaths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The files <paramref name="commit"/> holds, from the repository's root: a symbolic link is one;
    /// a directory is not, nor is a submodule's entry, which names a commit in another repository.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list the commit.</exception>
    Task<IReadOnlyList<GitName>> ListFilesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What a repository that shares the objects, the configuration and the sparse patterns of the work tree at <paramref name="directory"/> writes
    /// of <paramref name="commit"/> as it checks it out: of the files its sparse checkout keeps, where it has one, each as git holds it, and one Git LFS
    /// stands a pointer for by the size the pointer names, where the configuration has Git LFS write it. Nothing is fetched for it: a file a partial clone
    /// does not hold is counted apart, for nothing here says its size.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list the commit, its index or its configuration, without fetching.</exception>
    Task<GitCheckOutSize> SizeOfCheckOutAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The files <paramref name="commit"/> holds under <paramref name="path"/>, at any depth, from the repository's root,
    /// each with its entry: a symbolic link is one, its mode saying so; a directory is not, nor is a submodule's entry.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="path">A directory from the repository's root, with forward separators, read literally.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list the commit.</exception>
    Task<IReadOnlyList<GitTreeFile>> ListFilesUnderAtCommitAsync(
        string directory,
        string commit,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands <paramref name="each"/> the bytes of every one of <paramref name="paths"/> at <paramref name="commit"/>, in their
    /// order, each as a stream of its own: all of them read by one git process, whose answer is kept in a file of the
    /// question's own and read from it as each file's stream is read, a block at a time, so no file is ever held whole,
    /// however large it is or the commit. What <paramref name="each"/> leaves unread of a file is skipped. Every path is one
    /// the commit's listing names as a file (<see cref="ListFilesAtCommitAsync"/>).
    /// </summary>
    /// <param name="directory">The repository's root, which the paths are relative to.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="paths">The files, relative to the repository's root and spelled as git spells them.</param>
    /// <param name="each">Handed each file's path, as given, and its bytes; what it raises reaches the caller as it was raised.</param>
    /// <param name="cancellationToken">Cancels the git process and the reading.</param>
    /// <exception cref="HarnessException">git could not read the commit, or one of the files.</exception>
    Task ReadBlobsAtCommitAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        Func<string, Stream, CancellationToken, Task> each,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands <paramref name="each"/> every commit of the history <paramref name="to"/> reaches - but those
    /// <paramref name="from"/> reaches, where it is given - newest first, as git's log lists them; of those that change
    /// <paramref name="paths"/>, where any is given, and with <paramref name="takes"/> of those alone that change a file it takes - a merge, against each
    /// of its parents. Written by git to a file of the question's own and read from it a
    /// commit at a time, so no history is held whole. No program the configuration names to show a change is run
    /// (<see cref="GitOwnSettings.NoDiffPrograms"/>), no signature is checked, and no rename is followed, whatever the
    /// configuration says.
    /// </summary>
    /// <param name="directory">The repository's root, which the paths are relative to.</param>
    /// <param name="from">A commit id whose history is left out; <see langword="null"/> for the whole history.</param>
    /// <param name="to">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="paths">The paths a commit must change to be listed, relative to the repository's root, each taken literally; none for every commit.</param>
    /// <param name="each">Handed each commit; what it raises reaches the caller as it was raised.</param>
    /// <param name="cancellationToken">Cancels the git process and the reading.</param>
    /// <param name="takes">Whether a file a commit changes at or beneath the paths counts, by its name as git holds it: asked of every one; null where each does.</param>
    /// <param name="anyCase">Whether the paths are compared without the case of their ASCII letters, as a tree whose file system folds case holds them.</param>
    /// <exception cref="HarnessException">git could not read the history.</exception>
    Task LogAsync(
        string directory,
        string? from,
        string to,
        IReadOnlyList<string> paths,
        Func<GitCommitEntry, CancellationToken, Task> each,
        CancellationToken cancellationToken = default,
        Func<GitName, bool>? takes = null,
        bool anyCase = false);

    /// <summary>The commit <paramref name="commit"/> as a reader of history is told it: its parents, author, date and message.</summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not read the commit.</exception>
    Task<GitCommitEntry> ReadCommitAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>The id of the tree that holds nothing, in the way the repository names its objects: what a root commit's change is told against.</summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not say how the repository names its objects, or names them in a way this tool does not know.</exception>
    Task<string> EmptyTreeAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every path that differs between <paramref name="from"/> and <paramref name="to"/> - or the work tree, where
    /// <paramref name="to"/> is null - with how: added, deleted, modified, its type changed; a rename as the two paths it
    /// is. Of <paramref name="paths"/> alone, where any is given. Nothing is written.
    /// </summary>
    /// <param name="directory">The repository's root, which the paths are relative to.</param>
    /// <param name="from">A commit id, or a tree's.</param>
    /// <param name="to">A commit id; <see langword="null"/> for the work tree as it stands.</param>
    /// <param name="paths">The paths compared, relative to the repository's root, each taken literally; none for every one.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="anyCase">Whether the paths are compared without the case of their ASCII letters, as a tree whose file system folds case holds them.</param>
    /// <exception cref="HarnessException">git could not compare them.</exception>
    Task<IReadOnlyList<GitChange>> ListChangesAsync(
        string directory,
        string from,
        string? to,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default,
        bool anyCase = false);

    /// <summary>
    /// Hands <paramref name="line"/> each line of the unified diff between <paramref name="from"/> and <paramref name="to"/> -
    /// or the work tree's tracked files, where <paramref name="to"/> is null - of <paramref name="paths"/>, in order: every
    /// file's part, headed <c>diff --git a/name b/name</c>, of each file <paramref name="shows"/> takes by its name, and none
    /// of the others. Written by git to a file of the question's own and read from it a line at a time, so no diff is held
    /// whole, its lines cut at line feeds alone, each read as UTF-8, a carriage return before its feed dropped. No program the
    /// configuration names to show a change is run (<see cref="GitOwnSettings.NoDiffPrograms"/>), no colour is given, no
    /// rename is paired - a rename is its two paths - and a submodule is told by its commits. Nothing else is written.
    /// </summary>
    /// <param name="directory">The repository's root, which the paths are relative to.</param>
    /// <param name="from">A commit id, or a tree's.</param>
    /// <param name="to">A commit id; <see langword="null"/> for the work tree as it stands.</param>
    /// <param name="paths">The paths compared, relative to the repository's root, each taken literally; none for every one.</param>
    /// <param name="shows">Whether a file's part is given, by the file's name as git holds it: asked once a part.</param>
    /// <param name="line">Handed each line given; what it raises reaches the caller as it was raised.</param>
    /// <param name="cancellationToken">Cancels the git process and the reading.</param>
    /// <param name="charsetOf">What says the character set of a file, by its path, where its bytes do not (<see cref="Codebase.ICodebaseGraphService.CharsetsOf"/>): a side of a file whose lines given are not all UTF-8 is read in that; null where all is read as UTF-8.</param>
    /// <param name="anyCase">Whether the paths are compared without the case of their ASCII letters, as a tree whose file system folds case holds them.</param>
    /// <exception cref="HarnessException">git could not compare them, or headed a part in a form this build cannot read.</exception>
    Task DiffAsync(
        string directory,
        string from,
        string? to,
        IReadOnlyList<string> paths,
        Func<GitName, bool> shows,
        Func<string, CancellationToken, ValueTask> line,
        CancellationToken cancellationToken = default,
        Func<string, Func<CharacterSet?>?>? charsetOf = null,
        bool anyCase = false);

    /// <summary>
    /// Hands <paramref name="line"/> each line of the unified diff that takes the first side of each of <paramref name="pairs"/>
    /// to its second, as <see cref="DiffAsync"/> hands a diff's - the files as they are held, through no filter - as if every
    /// first side stood in one tree and every second in another, at its own path. A file one pair took away and another
    /// added byte for byte the same is a rename; one that changed as it moved is a file taken away and one added, for pairing
    /// those compares every such file with every other. Nothing is read or written of the work tree, its index or the
    /// repository's objects: what git needs of its own is in a directory of the question's, gone once it is answered.
    /// </summary>
    /// <param name="directory">The repository's root, whose attributes say which files are no text.</param>
    /// <param name="pairs">Each path once, with both its sides.</param>
    /// <param name="line">Handed each line; what it raises reaches the caller as it was raised.</param>
    /// <param name="cancellationToken">Cancels the git processes and the reading.</param>
    /// <param name="charsetOf">What says the character set of a file, as <see cref="DiffAsync"/> is told it.</param>
    /// <exception cref="HarnessException">git could not compare them, or a side could not be read.</exception>
    Task DiffContentsAsync(string directory, IReadOnlyList<GitContentPair> pairs, Func<string, CancellationToken, ValueTask> line, CancellationToken cancellationToken = default, Func<string, Func<CharacterSet?>?>? charsetOf = null);

    /// <summary>
    /// Hands <paramref name="each"/> every line of <paramref name="path"/> as <paramref name="commit"/> holds it - from
    /// <paramref name="start"/> to <paramref name="end"/>, where they are given - in order, with the commit that last changed
    /// it, its author, its date and its subject. Written by git to a file of the question's own and read from it a line at a
    /// time, so no blame is held whole. No text conversion runs (<see cref="GitOwnSettings.NoDiffPrograms"/>).
    /// </summary>
    /// <param name="directory">The repository's root, which <paramref name="path"/> is relative to.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="path">The file, relative to the repository's root.</param>
    /// <param name="start">The first line, from 1; the file's first where null.</param>
    /// <param name="end">The last line, inclusive; the file's last where null.</param>
    /// <param name="each">Handed each line, as it is read; what it raises reaches the caller as it was raised.</param>
    /// <param name="cancellationToken">Cancels the git process and the reading.</param>
    /// <param name="said">What says the character set of the file where its bytes do not: its lines given, where they are not all UTF-8, are read in it; null where nothing does.</param>
    /// <exception cref="HarnessException">git could not tell: a file the commit does not hold, or lines it does not have, among it.</exception>
    Task BlameAsync(
        string directory,
        string commit,
        string path,
        long? start,
        long? end,
        Func<GitBlameLine, CancellationToken, Task> each,
        CancellationToken cancellationToken = default,
        Func<CharacterSet?>? said = null);

    /// <summary>
    /// The directories <paramref name="commit"/> holds, from the repository's root: every tree, an empty one among them,
    /// and every submodule's entry, which a work tree holds as a directory; never a file nor a symbolic link.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="commit">A commit id, as <see cref="ResolveCommitAsync"/> returns.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list the commit.</exception>
    Task<IReadOnlyList<GitName>> ListDirectoriesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The names a git command lists, in its <c>-z</c> form - separated by NUL, with nothing quoted -
    /// each as git holds it.
    /// </summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">A git command that lists names and nothing else, with <c>-z</c>.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="nested">The repository in its work tree whose files are listed instead, by its own root.</param>
    /// <exception cref="HarnessException">git failed.</exception>
    Task<IReadOnlyList<GitName>> ListNamesAsync(
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        NestedRepository? nested = null);

    /// <summary>
    /// What a copy of the tree at <paramref name="directory"/> is asked to hold so that git answers about HEAD there as
    /// it does here: the commit HEAD names - none, where it names none yet - how this repository names its objects, and
    /// where its own history stops.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="whole">Whether every commit behind HEAD is asked for, or that commit alone.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <param name="ofASubmodule">
    /// Whether the repository is a submodule's, whose configuration may be another's: git then fetches nothing it lacks,
    /// here and as what is answered is packed (<see cref="GitHistoryWanted.OfASubmodule"/>).
    /// </param>
    /// <exception cref="HarnessException">git could not answer.</exception>
    Task<GitHistoryWanted> DescribeHistoryAsync(string directory, bool whole, CancellationToken cancellationToken = default, bool ofASubmodule = false);

    /// <summary>
    /// <see cref="DescribeHistoryAsync(string, bool, CancellationToken, bool)"/> of a tree of the asker's own whose HEAD names <paramref name="commit"/>, as the
    /// same asker was just told with what changed since (<see cref="ReadStatusAtHeadAsync(string, CancellationToken)"/>): the commit is not asked again, so it and the changes are of one moment.
    /// </summary>
    /// <param name="directory">The tree.</param>
    /// <param name="commit">The commit its HEAD names; null where it names none yet.</param>
    /// <param name="whole">Whether every commit behind it is asked for.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    Task<GitHistoryWanted> DescribeHistoryAsync(string directory, string? commit, bool whole, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes, into the directory <paramref name="into"/>, a pack of what <paramref name="wanted"/> asks for: the commit
    /// and all its tree names, and every commit behind it where they are all asked for - less what
    /// <paramref name="leftOut"/>, a commit the other repository holds, already gives it.
    /// </summary>
    /// <param name="directory">A directory inside the repository that holds the commit.</param>
    /// <param name="wanted">What is asked for.</param>
    /// <param name="leftOut">
    /// A commit the pack is for a repository that holds - with every commit behind it where they are all asked for, and
    /// with all its tree names otherwise - or <see langword="null"/> to leave nothing out.
    /// </param>
    /// <param name="into">A directory of the caller's own, made where it is not there.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="tagsHeld">What tags asked for name that the other repository holds with all behind each, left out as well.</param>
    /// <exception cref="HarnessException">
    /// git could not pack it (<see cref="GitFailure.Exit"/>); or its file could not be written - git writes the
    /// pack to its output, and this client writes it to the file as it comes - a file failure the harness met, said naming
    /// the file in its code (<see cref="HarnessExit.FileFailed"/>), never git's.
    /// </exception>
    Task<GitHistoryPack> PackHistoryAsync(
        string directory,
        GitHistoryWanted wanted,
        string? leftOut,
        string into,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? tagsHeld = null);

    /// <summary>
    /// This client, each git of which fetches nothing it lacks (<see cref="GitOwnSettings.FetchNothing"/>): for a repository that is sent what it lacks, as a
    /// submodule's in a copy is.
    /// </summary>
    IGitClient FetchingNothing { get; }

    /// <summary>
    /// Where the HEAD of the repository whose top is <paramref name="directory"/> stands and, where
    /// <paramref name="wanted"/> names a commit, what of it the repository holds. Nothing is written.
    /// </summary>
    /// <param name="directory">The top of the repository's own work tree.</param>
    /// <param name="wanted">What is asked of it, or <see langword="null"/> to ask only where its HEAD stands.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <param name="ours">Whether the tags asked for are to be all it has, as in a repository a sync made; otherwise none of its own is touched.</param>
    /// <exception cref="HarnessException">git could not answer.</exception>
    Task<GitHistoryHeld> ReadHistoryAsync(string directory, GitHistoryWanted? wanted, CancellationToken cancellationToken = default, bool ours = false);

    /// <summary>
    /// <see cref="ReadHistoryAsync"/>, where <paramref name="directory"/> is the top of a repository of its own; null where it is in another's work tree, or in
    /// none. By one git, where its HEAD names a commit.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="wanted">What is asked of it; null for how it stands alone.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <param name="ours">Whether the repository holds nothing of anybody's.</param>
    Task<GitHistoryHeld?> ReadOwnHistoryAsync(string directory, GitHistoryWanted? wanted, CancellationToken cancellationToken = default, bool ours = false);

    /// <summary>
    /// Keeps <paramref name="piece"/>, the bytes of the pack named <paramref name="pack"/> from <paramref name="offset"/>
    /// on, aside in the repository whose top is <paramref name="directory"/>, until <see cref="TakeHistoryAsync"/> takes
    /// the pack whole. A piece at the start begins the pack again, and clears what an earlier one left unfinished.
    /// </summary>
    /// <param name="directory">The top of the repository's own work tree.</param>
    /// <param name="pack">The name git gave the pack, as <see cref="GitHistoryPack.Name"/> has it.</param>
    /// <param name="offset">How many bytes of the pack came before this piece.</param>
    /// <param name="piece">The bytes.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="within">
    /// What every write is held from: the repository's git directory where its <c>.git</c> names one the caller has found to
    /// be the copy's own, and <paramref name="directory"/>, which holds it, where null.
    /// </param>
    /// <exception cref="HarnessException">
    /// The piece does not follow what was kept before it; what an earlier pack left could not be cleared, the refusal of a
    /// copy that what it no longer needs could not be removed from (<see cref="Sync.SyncRefusals.Unremoved"/>); or it could
    /// not be written, the refusal of a copy that could not be written (<see cref="Sync.SyncRefusals.Unwritten"/>). No
    /// object of the repository is touched.
    /// </exception>
    Task ReceiveHistoryAsync(string directory, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default, string? within = null);

    /// <summary>
    /// The hashes of the pieces kept of the pack <paramref name="pack"/> names by a carrying whose connection was lost, from its
    /// start and as far as each follows the last, taken now (<see cref="Sync.ArrivingPieces.Held"/>); every other pack's are removed.
    /// </summary>
    /// <param name="directory">The top of the repository's own work tree.</param>
    /// <param name="pack">The name git gave the pack.</param>
    /// <param name="bytes">How many bytes the pack holds.</param>
    /// <param name="pieceBytes">How many bytes each piece but the last holds.</param>
    /// <param name="cancellationToken">Cancels the git process, and the reading.</param>
    /// <param name="within">As <see cref="ReceiveHistoryAsync"/> takes it.</param>
    /// <exception cref="HarnessException">What is kept could not be read or removed (<see cref="Sync.SyncRefusals.Unwritten"/>).</exception>
    Task<Sync.PiecesHeld> HeldHistoryAsync(string directory, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default, string? within = null);

    /// <summary>
    /// Makes the HEAD of the repository whose top is <paramref name="directory"/> name the commit
    /// <paramref name="taken"/> asks for: takes the pack kept aside for it, records where the repository's history now stops,
    /// walks everything the commit names, and only then moves HEAD - itself, detached, never the branch it was on - where
    /// it names another commit. No branch, tag or commit of the repository is changed, and neither its index nor a file
    /// of its work tree: it gains the objects of the pack, and its record of where its history stops is made true of them.
    /// </summary>
    /// <param name="directory">The top of the repository's own work tree.</param>
    /// <param name="taken">The commit, how much behind it, and the pack kept aside for it.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <param name="within">As <see cref="ReceiveHistoryAsync"/> takes it.</param>
    /// <returns>Where HEAD was before, and whether it was moved.</returns>
    /// <param name="ours">Whether the tags asked for are to be all it has, as in a repository a sync made; otherwise none of its own is touched.</param>
    /// <exception cref="HarnessException">
    /// The pack could not be taken, or the repository does not then hold all the commit names: HEAD is left where it was,
    /// and what the repository took stays, recorded as what it is.
    /// </exception>
    /// <remarks>
    /// What was kept aside is removed either way; where it could not be, a take that succeeded says so
    /// (<see cref="GitHeadMoved.LeftAside"/>), and the next pack sent clears it or says why it cannot.
    /// </remarks>
    Task<GitHeadMoved> TakeHistoryAsync(string directory, GitHistoryTaken taken, CancellationToken cancellationToken = default, string? within = null, bool ours = false);

    /// <summary>
    /// Every path of the tree at <paramref name="directory"/> whose working file is not what the index holds - changed,
    /// gone, conflicted - every path changed in the index alone, its working file the index's
    /// (<see cref="GitWorkingFile.Differs"/> false), and every untracked one git does not ignore, as <c>status --porcelain=v2
    /// -z --untracked-files=all --no-renames</c> lists them, without taking the index's lock. A path marked assume-unchanged
    /// or skip-worktree is not among them: status does not look at its file.
    /// </summary>
    /// <param name="directory">The top of the tree.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git failed, or listed what this build cannot read.</exception>
    Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the working tree's status says of <paramref name="paths"/> alone, as
    /// <see cref="ListWorkingFilesAsync(string, CancellationToken)"/> says it of every path: each path named as it is spelt,
    /// never read as a pattern, and given in batches no command line outgrows.
    /// </summary>
    /// <param name="directory">The top of the tree.</param>
    /// <param name="paths">The paths, relative to the tree's top with forward separators.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git failed, or listed what this build cannot read.</exception>
    Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// What <see cref="ListWorkingFilesAsync(string, CancellationToken)"/> lists and the commit the tree's HEAD names, null
    /// where it names none yet, told by one git, which reads HEAD before it lists: the commit is never newer than the files.
    /// </summary>
    /// <param name="directory">The top of the tree.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not list them.</exception>
    async Task<(IReadOnlyList<GitWorkingFile> Files, string? Head)> ListWorkingFilesAtHeadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var head = await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false);

        return (await ListWorkingFilesAsync(directory, cancellationToken).ConfigureAwait(false), head);
    }

    /// <summary>
    /// The blob id git would store each of <paramref name="paths"/>' working files as, its filters applied, in the same
    /// order - nothing written, no lock taken, the paths given on standard input <see cref="GitClient.HashBatch"/> at a time
    /// - and null for each whose file was not there when git looked: a batch git could not hash is asked again without the
    /// files found gone, and a file at a time only where that fails too, so a file that went while it was hashed fails
    /// nothing but its own answer.
    /// </summary>
    /// <param name="directory">The top of the tree, which the paths are relative to.</param>
    /// <param name="paths">The files.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git failed on a file that is there, or answered what this build cannot read.</exception>
    Task<IReadOnlyList<string?>> HashWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes a repository in <paramref name="directory"/> itself, by a <c>git init</c> started there. The one way the tool makes one: a git that makes its repository looks for
    /// none, so it is not refused for the main checkout around it, where git cannot be told to stop at the worktrees root (<see cref="GitCeilings"/>).
    /// </summary>
    /// <param name="directory">The directory, which is there.</param>
    /// <param name="arguments">git's arguments, <c>init</c> among them.</param>
    /// <param name="cancellationToken">Stops git.</param>
    Task<GitCommandResult> MakeRepositoryAsync(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default);

    /// <summary>
    /// Says that the tool has just laid the git directory of the repository at <paramref name="tree"/>, one it makes for work to run in, which is recorded where no isolated work writes
    /// (<see cref="MadeTrees"/>), and that nothing ran in it since: the gits that finish its making read what the tool wrote. In any other process, and here once a launch pinned it, it is a tree
    /// work of the tool's ran in, whose git directory that work may have written, and is asked as one.
    /// </summary>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="lender">The git directory of the repository whose objects it borrows, whole.</param>
    /// <exception cref="HarnessException">It could not be recorded.</exception>
    void Laid(string tree, string lender);

    /// <summary>Says that the tree at <paramref name="tree"/>, one the tool made (<see cref="Laid"/>), is gone.</summary>
    /// <param name="tree">Where its root was, whole.</param>
    void TakenAway(string tree);

    /// <summary>
    /// Notes, where no isolated work writes and on the disk before it answers, that the deletion of the tree at <paramref name="tree"/> begins, whose every check has passed: a deletion cut off then is finished by
    /// that note (<see cref="DeletionBegan"/>), for git tells nothing of a tree half gone. Gone with the tree (<see cref="TakenAway"/>).
    /// </summary>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="mainCheckoutRoot">The main checkout it is a tree of.</param>
    /// <param name="address">Its address there.</param>
    /// <returns>Whether it is noted: not from inside an isolation of the tool's, nor where the account has no home to keep it in, or the tree's volume tells no directory from another.</returns>
    /// <exception cref="HarnessException">It could not be noted.</exception>
    bool DeletionBegins(string tree, string mainCheckoutRoot, string address);

    /// <summary>Whether the deletion of the very directory at <paramref name="tree"/> as the tree <paramref name="address"/> of <paramref name="mainCheckoutRoot"/> was noted to begin (<see cref="DeletionBegins"/>).</summary>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="address">Its address there.</param>
    /// <exception cref="HarnessException">It could not be told.</exception>
    bool DeletionBegan(string tree, string mainCheckoutRoot, string address);

    /// <summary>
    /// How many gits of the tool's wrote the tree at <paramref name="tree"/> through its mirror, in any process, once whoever has the mirror now let go of it: asked before a last look at the tree, for
    /// <see cref="HoldMirrorAsync"/> to tell one that wrote since.
    /// </summary>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <exception cref="IOException">The lock could not be taken for another reason than its holder.</exception>
    Task<long> MirrorWritesAsync(string tree, CancellationToken cancellationToken);

    /// <summary>
    /// Holds the mirror of the tree at <paramref name="tree"/> alone, once every git of the tool's in any process has let go of it, until the answer is disposed: for the tree's removal, which on Windows
    /// a file such a git has open stops part way. No git of the tool's is to be asked over the tree meanwhile, for it would wait for this.
    /// </summary>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="writes">What <see cref="MirrorWritesAsync"/> answered before the tree was looked at last; null where no look is to be kept true.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>
    /// Whether a git of the tool's wrote the tree since <paramref name="writes"/>, and then nothing is held; else the hold, null where no git of the tool's can meet a mirror of it: the tree has no git directory of its
    /// own, or no launch ever made a place for locks.
    /// </returns>
    /// <exception cref="IOException">The lock could not be taken for another reason than its holder.</exception>
    Task<(bool Written, IDisposable? Hold)> HoldMirrorAsync(string tree, long? writes, CancellationToken cancellationToken);

    /// <summary>
    /// Runs git in a git directory alone, named to it, whose work tree need not be there: a submodule's, in the main
    /// checkout's <c>modules/</c>. It fetches nothing.
    /// </summary>
    /// <param name="gitDirectory">The git directory, whole.</param>
    /// <param name="arguments">git's arguments, none of which reads a work tree.</param>
    /// <param name="cancellationToken">Stops git.</param>
    Task<GitCommandResult> RunInRepositoryAsync(string gitDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default);

    /// <summary>Runs an arbitrary git subcommand, returning its exit code and output.</summary>
    Task<GitCommandResult> RunAsync(
        string directory,
        IReadOnlyList<string> arguments,
        bool echoOutput = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a git subcommand as <see cref="RunAsync"/> does, ended where it has not finished within
    /// <paramref name="limit"/>: what it was asked is then not done, and the result says it timed out
    /// (<see cref="GitCommandResult.TimedOut"/>).
    /// </summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="cancellationToken">Stops git.</param>
    Task<GitCommandResult> RunWithinAsync(
        string directory,
        IReadOnlyList<string> arguments,
        TimeSpan limit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a git subcommand whose hooks are part of what it does - a run's commit, a run's push - with the repository's
    /// hooks run as git runs them: inside <paramref name="isolation"/> where one is given, with <paramref name="values"/>
    /// set in its environment, ended where it has not finished within <paramref name="limit"/>. Every other command this
    /// client runs runs none of the repository's hooks (<see cref="GitHooks"/>).
    /// </summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="isolation">The operating system's isolation it runs inside; null for none.</param>
    /// <param name="values">Variables set in its environment, by name; null for none.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="started">Called once the command itself runs - never for a question asked before it, nor where it could not be started; null for none.</param>
    Task<GitCommandResult> RunWithHooksAsync(
        string directory,
        IReadOnlyList<string> arguments,
        TimeSpan limit,
        ProcessIsolation? isolation,
        IReadOnlyDictionary<string, string>? values,
        CancellationToken cancellationToken = default,
        Action? started = null);

    /// <summary>
    /// Runs a git subcommand that reaches a remote - a listing of its refs, a fetch - with <paramref name="values"/> set in
    /// its environment, where a credential is handed and no command line carries it, and no limit of time: a transfer of any size runs until it ends, or until it is stopped. It runs
    /// none of the repository's hooks.
    /// </summary>
    /// <param name="directory">The directory git runs in.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="values">Variables set in its environment, by name; null for none.</param>
    /// <param name="standardInput">What git reads on its standard input - the objects a fetch asks for by id; null for nothing.</param>
    /// <param name="cancellationToken">Stops git.</param>
    Task<GitCommandResult> RunRemoteAsync(
        string directory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? values,
        string? standardInput,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The credential the helpers git's configuration names give for <paramref name="url"/>, asked as git asks before it
    /// connects (<c>git credential fill</c>) with nobody there to type one; null where none gives one.
    /// </summary>
    /// <param name="directory">The directory whose configuration names the helpers.</param>
    /// <param name="url">The address the credential is for.</param>
    /// <param name="cancellationToken">Stops git.</param>
    Task<GitCredential?> CredentialAsync(string directory, string url, CancellationToken cancellationToken = default);
}

/// <summary>A credential git's helpers gave: the user's name and the password, or the token that stands for it.</summary>
/// <param name="Username">The user's name.</param>
/// <param name="Password">The password or token.</param>
public sealed record GitCredential(string Username, string Password)
{
    /// <summary>The credential written as nothing: a record's text never holds the password.</summary>
    /// <returns>The user's name alone.</returns>
    public override string ToString() => $"GitCredential {{ Username = {Username} }}";
}

/// <summary>One commit of a touch count: which commit touched the path, so the counter can leave out those it knows.</summary>
/// <param name="Commit">The commit's id.</param>
/// <param name="Path">The path it touched, renames followed: the path it moved to.</param>
public sealed record GitTouch(string Commit, string Path);
