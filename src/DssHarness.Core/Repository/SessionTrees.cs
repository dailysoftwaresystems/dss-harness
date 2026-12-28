using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Repository;

/// <summary>
/// Where an engine session's trees are, as git placed them: each tree's layout - the tree and the main checkout it belongs
/// to (<see cref="RepositoryLocator"/>) - its git directory (<see cref="LocationAsync"/>), the directory its repository
/// keeps its objects in (<see cref="ObjectsAsync"/>) and, for an agent's repository, the mark it carries where its main
/// checkout lends it its objects (<see cref="LentMarkOf"/>), whether its configuration has git ignore case
/// (<see cref="IgnoresCaseAsync"/>) and what its index holds (<see cref="IndexAsync"/>), each found once in the session and kept for the rest of it
/// (<see cref="EngineSession"/>), for the run's main checkout and each agent's tree cannot move while the engine holds the
/// run. What a context's every load asks of git - the tree's top, the repository's worktrees, the main checkout's git
/// directory, an agent's repository's mark - and what the worktree services ask of where a tree keeps its things is then
/// asked once per tree, never at every layer a step's work passes through; the configuration is read where it always is
/// (<see cref="HarnessContextLoader"/>), for it is the tree's file. A command holds its own the same way, for as long as it
/// runs (<see cref="BeginCommand"/>), where no session stands in its place: what it asked of a tree to load it, it does not
/// ask again to check it.
/// </summary>
/// <remarks>
/// <para>
/// Only a tree's own root is kept: a directory inside a tree may become a tree of its own - a copy made in the tree's
/// <c>.legs</c> - and what was kept for it would answer for the outer tree after.
/// </para>
/// <para>
/// A tree the session makes, deletes or makes again is dropped (<see cref="Forget"/>) by the one owner of the making and
/// the deleting of trees (<see cref="Worktrees.WorktreeService"/>), so the next asking finds it anew.
/// </para>
/// <para>
/// A fact is served only while the root it was kept for still holds its own <c>.git</c>
/// (<see cref="WorktreeInspector.HoldsOwnGitOrUnlooked"/>), looked at as it is served: a <c>.git</c> taken away by anything but that
/// owner - a person, another command - leaves a directory git answers for by whatever repository encloses it, and the
/// fact is dropped, so the asking finds what the directory is now, and finds it anew should a <c>.git</c> be put back.
/// </para>
/// <para>
/// And only while the files of the tree's own git directory that git and the tool read it from hold what they held before it
/// was asked (<see cref="StampOf"/>): each fact is kept with that, taken before its own question, and read again as it is
/// served. They lie where an agent's work, a hook or another command may write; one of them changed drops the fact, and git
/// is asked again.
/// </para>
/// </remarks>
public sealed class SessionTrees
{
    private readonly ConcurrentDictionary<string, Kept<HarnessLayout>> _layouts;
    private readonly ConcurrentDictionary<string, Kept<GitLocation>> _locations;
    private readonly ConcurrentDictionary<string, Kept<string>> _objects;
    private readonly ConcurrentDictionary<string, Kept<AgentRepositoryMark>> _agents;
    private readonly ConcurrentDictionary<string, Kept<(bool Ignores, string By)>> _ignoreCase;
    private readonly ConcurrentDictionary<string, Kept<KeptIndex>> _indexes;

    /// <summary>What git listed of a tree's index, as bytes, and the digest of the index file it listed.</summary>
    private sealed record KeptIndex(string Digest, byte[] Listed);

    /// <summary>A fact git told of a tree, and what the files it was read from held before it was asked.</summary>
    private sealed record Kept<T>(T Fact, TreeStamp Stamp);

    private SessionTrees()
    {
        var byRoot = PathCase.Comparer;
        _layouts = new ConcurrentDictionary<string, Kept<HarnessLayout>>(byRoot);
        _locations = new ConcurrentDictionary<string, Kept<GitLocation>>(byRoot);
        _objects = new ConcurrentDictionary<string, Kept<string>>(byRoot);
        _agents = new ConcurrentDictionary<string, Kept<AgentRepositoryMark>>(byRoot);
        _ignoreCase = new ConcurrentDictionary<string, Kept<(bool Ignores, string By)>>(byRoot);
        _indexes = new ConcurrentDictionary<string, Kept<KeptIndex>>(byRoot);
    }

    private static readonly AsyncLocal<CommandScope?> Command = new();

    /// <summary>
    /// Holds where the trees of the command that follows in the calling flow are, for that work and every task it starts,
    /// until it is disposed: the one owner of a command's life begins it (<see cref="Application.CommandSession"/>). A
    /// command another serves, as the host's agent serves a request, holds its own.
    /// </summary>
    public static IDisposable BeginCommand()
    {
        var scope = new CommandScope();
        Command.Value = scope;

        return scope;
    }

    private static SessionTrees? OfCommand() => Command.Value?.Trees;

    /// <summary>What <see cref="BeginCommand"/> began: a command's trees until it ends, and none after.</summary>
    private sealed class CommandScope : IDisposable
    {
        private SessionTrees? _trees = new();

        public SessionTrees? Trees => Volatile.Read(ref _trees);

        public void Dispose() => Volatile.Write(ref _trees, null);
    }

    /// <summary>
    /// The session's own, the calling work's (<see cref="EngineSession.Of{T}"/>), or its command's outside a session
    /// (<see cref="BeginCommand"/>); null outside both. Its trees are kept
    /// by the one rule of whether two paths are one place (<see cref="PathCase.Comparer"/>), as every place the
    /// tool tells apart is.
    /// </summary>
    public static SessionTrees? OfSession()
        => EngineSession.Of(() => new SessionTrees()) ?? OfCommand();

    /// <summary>
    /// Drops everything the calling work's session, and the command it runs in, know of a tree at <paramref name="path"/> or
    /// below it: the tree there is being made, deleted or made again. Nothing outside both.
    /// </summary>
    /// <param name="path">The tree's path.</param>
    public static void Forget(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        foreach (var known in new[] { OfSession(), OfCommand() }.OfType<SessionTrees>().Distinct())
        {
            known.Drop(known._layouts, path);
            known.Drop(known._locations, path);
            known.Drop(known._objects, path);
            known.Drop(known._agents, path);
            known.Drop(known._ignoreCase, path);
            known.Drop(known._indexes, path);
        }
    }

    /// <summary>
    /// The mark the tree at <paramref name="path"/> carries, where the session found it marked as an agent's repository
    /// and borrowing the objects of the main checkout its mark names (<see cref="KeepLentMark"/>) and the tree still holds
    /// its <c>.git</c>; null where it found none.
    /// </summary>
    /// <param name="path">The tree's root.</param>
    /// <param name="fileSystem">Looks for the tree's <c>.git</c>.</param>
    public AgentRepositoryMark? LentMarkOf(string path, IFileSystem fileSystem)
        => Served(_agents, path, fileSystem, out var mark) ? mark : null;

    /// <summary>
    /// Keeps that the tree at <paramref name="path"/> carries <paramref name="mark"/> and borrows the objects of the main
    /// checkout it names, as git answered the one that found it: the locator (<see cref="RepositoryLocator"/>) or the
    /// telling of an agent's repository (<see cref="Worktrees.AgentRepositories.IsAtAsync"/>), each of which then asks
    /// neither again of the tree.
    /// </summary>
    /// <param name="path">The tree's root.</param>
    /// <param name="mark">Its mark, as its configuration file holds it.</param>
    /// <param name="objects">The object directory git found it borrowing: kept only where the tree's own file names it, for a borrowing through another repository's file is that file's to change.</param>
    /// <param name="stamp">What the tree's own files held before its mark was read and git asked (<see cref="StampOf"/>); null where nothing may be kept.</param>
    internal void KeepLentMark(string path, AgentRepositoryMark mark, string objects, TreeStamp? stamp)
    {
        ArgumentNullException.ThrowIfNull(mark);

        if (stamp is not null && stamp.Borrows(objects))
        {
            _agents[Whole(path)] = new Kept<AgentRepositoryMark>(mark, stamp);
        }
    }

    /// <summary>
    /// Keeps what the making of the agent's repository at <paramref name="path"/> proved of it before it answered: its mark,
    /// that it borrows the objects of the main checkout the mark names, and where git places it.
    /// </summary>
    /// <param name="path">The tree's root.</param>
    /// <param name="proved">What the making proved.</param>
    internal void KeepMade(string path, AgentRepositoryProof proved)
    {
        ArgumentNullException.ThrowIfNull(proved);

        _agents[Whole(path)] = new Kept<AgentRepositoryMark>(proved.Mark, proved.Stamp);
        _locations[Whole(path)] = new Kept<GitLocation>(proved.Location, proved.Stamp);
    }

    /// <summary>
    /// What the files of the git directory of the tree at <paramref name="path"/> hold that what is kept of it is read from,
    /// told before git is asked; null where one cannot be read, or where git reads another repository's for it, and nothing
    /// is kept then: every asking asks git.
    /// </summary>
    /// <remarks>
    /// <para>
    /// git names no list of them: it tells where each setting comes from (<c>git config --show-origin</c>), not what it read
    /// to find a repository. They are, in the <c>.git</c> directory: <c>HEAD</c>, without which it is none; <c>commondir</c>,
    /// read first, which leads git to another repository's configuration, refs and objects - with one that names anything
    /// but the directory itself, as the isolation makes it (<see cref="AgentIsolation.ItsOwnDirectory"/>), nothing is kept; <c>config</c>, which holds the mark and may name the work tree, and
    /// <c>config.worktree</c>, read over it where it says so; and <c>objects/info/alternates</c>, which names the objects it
    /// borrows. A file the configuration includes is none of them: git finds a repository and its work tree by those two
    /// alone, following no include, and the mark is read so too (<see cref="AgentRepositoryMark.Read"/>).
    /// </para>
    /// <para>
    /// With them goes where the directory is: a <c>.git</c> that is a link is followed, as git follows it, and one put in its
    /// place that holds the same is told apart. Of a linked worktree it is its <c>.git</c> file; the rest of its files are in
    /// the main checkout's git directory.
    /// </para>
    /// </remarks>
    /// <param name="path">The tree's root.</param>
    /// <param name="fileSystem">Reads the files.</param>
    internal static TreeStamp? StampOf(string path, IFileSystem fileSystem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var root = Whole(path);
        var git = Path.Combine(root, GitFile.Name);

        try
        {
            if (fileSystem.KindOf(git) is PathKind.File)
            {
                return Read(git, out _) is { } pointer ? new TreeStamp($"{GitFile.Name} {FileContentHash.Of(pointer)}", string.Empty) : null;
            }

            if (Read(Path.Combine(git, "HEAD"), out _) is not { } head || !IsHead(head))
            {
                return null;
            }

            // The one the isolation makes, naming the directory itself, leads nowhere; where any other does is not walked here.
            if (Read(Path.Combine(git, AgentIsolation.CommonDirectoryFile), out _) is { } common
                && Encoding.UTF8.GetString(common).TrimEnd('\r', '\n') != AgentIsolation.ItsOwnDirectory.TrimEnd('\r', '\n'))
            {
                return null;
            }

            if (Read(Path.Combine(git, "config"), out var directory) is not { } configuration)
            {
                return null;
            }

            return new TreeStamp(
                $"{directory}\n{FileContentHash.Of(configuration)} {Of("config.worktree")}",
                Read(Path.Combine(git, "objects", "info", "alternates"), out _) is { } alternates ? Encoding.UTF8.GetString(alternates) : string.Empty);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }

        string Of(string file) => Read(Path.Combine(git, file), out _) is { } bytes ? FileContentHash.Of(bytes) : "-";

        byte[]? Read(string file, out string? directory)
            => GitDirectoryFiles.Read(() => GitDirectoryFiles.Held(fileSystem, root, file, workWrites: _ => false), Path.GetFileName(file), out directory);
    }

    /// <summary>Whether git takes a directory whose <c>HEAD</c> holds <paramref name="bytes"/> for a repository's: it names a ref below <c>refs/</c>, or a commit.</summary>
    private static bool IsHead(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes);

        return text.StartsWith("ref:", StringComparison.Ordinal)
            ? text["ref:".Length..].TrimStart().StartsWith("refs/", StringComparison.Ordinal)
            : GitObjectId.IsWhole(text.Trim());
    }

    /// <summary>
    /// Where <paramref name="directory"/> sits in its repository and its git directory, as <paramref name="ask"/> asks git:
    /// the session's where it asked it of the same tree's root before and the root still holds its <c>.git</c>, else asked
    /// now - and kept where the directory is a tree's root (its prefix empty). Asked each time outside a session.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="fileSystem">Looks for the root's <c>.git</c>.</param>
    /// <param name="ask">Asks git (<see cref="IGitClient.GetLocationAsync"/>).</param>
    public static async Task<GitLocation?> LocationAsync(string directory, IFileSystem fileSystem, Func<Task<GitLocation?>> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        var known = OfSession();

        if (known is not null && Served(known._locations, directory, fileSystem, out var held))
        {
            return held;
        }

        var stamp = known is null ? null : StampOf(directory, fileSystem);
        var location = await ask().ConfigureAwait(false);

        if (known is not null && stamp is not null && location is { Prefix.Length: 0 })
        {
            known._locations[Whole(directory)] = new Kept<GitLocation>(location, stamp);
        }

        return location;
    }

    /// <summary>
    /// The object directory of the repository whose checkout is <paramref name="mainCheckout"/>, as <paramref name="ask"/>
    /// asks git: the session's where it asked it before and the checkout still holds its <c>.git</c>, else asked now and
    /// kept. Asked each time outside a session.
    /// </summary>
    /// <param name="mainCheckout">The checkout.</param>
    /// <param name="fileSystem">Looks for the checkout's <c>.git</c>.</param>
    /// <param name="ask">Asks git (<see cref="AgentRepositoryMark.ObjectsOfAsync"/>).</param>
    public static async Task<string> ObjectsAsync(string mainCheckout, IFileSystem fileSystem, Func<Task<string>> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        var known = OfSession();

        if (known is not null && Served(known._objects, mainCheckout, fileSystem, out var held))
        {
            return held;
        }

        var stamp = known is null ? null : StampOf(mainCheckout, fileSystem);
        var objects = await ask().ConfigureAwait(false);

        if (known is not null)
        {
            known.KeepObjects(mainCheckout, objects, stamp);
        }

        return objects;
    }

    /// <summary>
    /// Keeps <paramref name="objects"/> as the object directory of the repository whose checkout is
    /// <paramref name="mainCheckout"/>, as git spelled it to a question that asked it with others (<see cref="ObjectsAsync"/>).
    /// </summary>
    /// <param name="mainCheckout">The checkout.</param>
    /// <param name="objects">Its object directory, absolute.</param>
    /// <param name="stamp">What the checkout's own files held before git was asked (<see cref="StampOf"/>); null where nothing may be kept.</param>
    internal void KeepObjects(string mainCheckout, string objects, TreeStamp? stamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objects);

        if (stamp is not null)
        {
            _objects[Whole(mainCheckout)] = new Kept<string>(objects, stamp);
        }
    }

    /// <summary>
    /// Whether git ignores case in the tree at <paramref name="tree"/>, as <paramref name="ask"/> asks it: the session's where
    /// it asked before and the tree's own configuration files hold what they held, else asked now. Kept only where those say it
    /// themselves (<see cref="Saying"/>), so no file but them can have git answer otherwise. Asked each time outside a session.
    /// </summary>
    /// <param name="tree">The tree's root.</param>
    /// <param name="fileSystem">Reads the tree's configuration.</param>
    /// <param name="ask">Asks git (<see cref="IGitClient.IgnoresCaseAsync"/>).</param>
    public static async Task<bool> IgnoresCaseAsync(string tree, IFileSystem fileSystem, Func<Task<bool>> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        var known = OfSession();
        var by = known is null ? null : Saying(tree, fileSystem, "core.ignorecase");

        if (by is not null && Served(known!._ignoreCase, tree, fileSystem, out var held) && held.By == by)
        {
            return held.Ignores;
        }

        var stamp = by is null ? null : StampOf(tree, fileSystem);
        var ignores = await ask().ConfigureAwait(false);

        if (stamp is not null && Saying(tree, fileSystem, "core.ignorecase") == by)
        {
            known!._ignoreCase[Whole(tree)] = new Kept<(bool Ignores, string By)>((ignores, by!), stamp);
        }

        return ignores;
    }

    /// <summary>
    /// What git lists of the whole index of the tree at <paramref name="tree"/>, as <paramref name="ask"/> asks it: the session's
    /// where the index file holds, byte for byte, what it held as git listed it, else asked now. An index says all git lists
    /// of it - each entry, its marks, and by their own digests the objects - so the same
    /// file has the same answer whoever wrote it, and a change of one entry has it asked again. Asked each time outside a session,
    /// of a linked worktree, whose index is not its own <c>.git</c>'s, of one that may leave files out of a sparse checkout
    /// (<see cref="IndexDigest"/>), and where the file changed as git was asked.
    /// </summary>
    /// <param name="tree">The tree's root.</param>
    /// <param name="fileSystem">Reads the index.</param>
    /// <param name="ask">Asks git: each byte it writes a character of its own.</param>
    internal static async Task<string> IndexAsync(string tree, IFileSystem fileSystem, Func<Task<string>> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        var known = OfSession();
        var digest = known is null ? null : IndexDigest(tree, fileSystem);

        if (digest is not null && Served(known!._indexes, tree, fileSystem, out var held) && held.Digest == digest)
        {
            return Encoding.Latin1.GetString(held.Listed);
        }

        var stamp = digest is null ? null : StampOf(tree, fileSystem);
        var listed = await ask().ConfigureAwait(false);

        if (stamp is not null && IndexDigest(tree, fileSystem) == digest)
        {
            known!._indexes[Whole(tree)] = new Kept<KeptIndex>(new KeptIndex(digest!, Encoding.Latin1.GetBytes(listed)), stamp);
        }

        return listed;
    }

    /// <summary>
    /// The digest of the index file in the <c>.git</c> directory of the tree at <paramref name="tree"/>, where that file alone says what git lists; null where there is
    /// none, it cannot be read, or it may mark an entry as left out of a sparse checkout: of such an entry git lists the mark only while no file stands at its path.
    /// An index of version 2 has no room for that mark, but may be split from a part that has: a <c>link</c>, then its size, whose first byte is zero.
    /// </summary>
    private static string? IndexDigest(string tree, IFileSystem fileSystem)
        => OfItsOwn(tree, fileSystem, "index") is { } bytes && bytes.AsSpan().StartsWith("DIRC\0\0\0\u0002"u8) && bytes.AsSpan().IndexOf("link\0"u8) < 0 ? FileContentHash.Of(bytes) : null;

    /// <summary>
    /// The digest of the configuration files of the tree at <paramref name="tree"/> that say <paramref name="name"/>: its own, and each that one includes
    /// by a whole path, as an agent's repository includes the main checkout's. Null where they do not say it themselves, so another file may; or where which files git
    /// reads cannot be told so - an include on a condition, by a relative path or within an included file, a configuration of the worktree's own, a file that does not read.
    /// </summary>
    private static string? Saying(string tree, IFileSystem fileSystem, string name)
    {
        var read = new StringBuilder();
        var said = false;

        if (OfItsOwn(tree, fileSystem, "config") is not { } own || EntriesOf(own) is not { } entries || entries.Any(entry => entry.Name == "extensions.worktreeconfig"))
        {
            return null;
        }

        foreach (var entry in entries.Where(entry => entry.Section == "include"))
        {
            if (entry is not { Key: "path", Value: { } path } || !Path.IsPathFullyQualified(path) || Included(path) is not { } included || EntriesOf(included) is not { } its || its.Any(one => one.Section == "include"))
            {
                return null;
            }
        }

        return said ? FileContentHash.OfText(read.ToString()) : null;

        IReadOnlyList<GitConfigEntry>? EntriesOf(byte[] bytes)
        {
            try
            {
                var entries = GitConfigText.Read(Encoding.UTF8.GetString(bytes));
                said |= entries.Any(entry => entry.Name == name);
                _ = read.Append(FileContentHash.Of(bytes)).Append('\n');
                return entries.Any(entry => entry.Section == "includeif") ? null : entries;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        byte[]? Included(string path)
        {
            try
            {
                using var file = fileSystem.OpenRead(path);
                using var bytes = new MemoryStream();
                file.CopyTo(bytes);
                return bytes.ToArray();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }
    }

    /// <summary>What <paramref name="file"/> in the <c>.git</c> directory of the tree at <paramref name="tree"/> holds; null where the tree has none, or it cannot be read.</summary>
    private static byte[]? OfItsOwn(string tree, IFileSystem fileSystem, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            return GitDirectoryFiles.Read(fileSystem, Whole(tree), Path.Combine(Whole(tree), GitFile.Name, file), workWrites: _ => false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The layout of the tree whose root is <paramref name="directory"/>, where the session found it and the root still
    /// holds its <c>.git</c>; null where it did not.
    /// </summary>
    /// <param name="directory">The directory a location starts from.</param>
    /// <param name="fileSystem">Looks for the root's <c>.git</c>.</param>
    public HarnessLayout? Find(string directory, IFileSystem fileSystem)
        => Served(_layouts, directory, fileSystem, out var layout) ? layout : null;

    /// <summary>
    /// Whether the session found <paramref name="directory"/> to be a main checkout, and it still holds its <c>.git</c>: a
    /// tree whose own main checkout is itself - so no bare repository, and no agent's repository, which names another.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="fileSystem">Looks for the directory's <c>.git</c>.</param>
    public bool IsMainCheckout(string directory, IFileSystem fileSystem)
        => Find(directory, fileSystem) is { } layout && PathContainment.AreSame(layout.RepositoryRoot, layout.MainCheckoutRoot, PathCase.Compared);

    /// <summary>
    /// The layout of the agent's tree whose root is <paramref name="directory"/>, made of what the session was told of it
    /// already, git asked nothing: its mark, lent by a main checkout the session located (<see cref="LentMarkOf"/>), and its
    /// git directory, asked at that root (<see cref="LocationAsync"/>) and named <c>.git</c> beneath it, whose directory above
    /// is the root as git spells it. Null where the session lacks any of them.
    /// </summary>
    /// <param name="directory">The directory a location starts from.</param>
    /// <param name="fileSystem">Looks for the roots' <c>.git</c>.</param>
    public HarnessLayout? AgentTreeOf(string directory, IFileSystem fileSystem)
        => LentMarkOf(directory, fileSystem) is { } lent
            && IsMainCheckout(lent.MainCheckout, fileSystem)
            && Served(_locations, directory, fileSystem, out var location)
            && string.Equals(Path.GetFileName(location.GitDirectory), ".git", StringComparison.Ordinal)
            && Path.GetDirectoryName(location.GitDirectory) is { } root
            && PathContainment.AreSame(root, directory, PathCase.Compared)
                ? new HarnessLayout(root, lent.MainCheckout)
                : null;

    /// <summary>Keeps <paramref name="layout"/>, found from <paramref name="directory"/>, where that directory is the tree's own root.</summary>
    /// <param name="directory">The directory the location started from.</param>
    /// <param name="layout">What git placed there.</param>
    /// <param name="stamp">What the tree's own files held before it was located (<see cref="StampOf"/>); null where nothing may be kept.</param>
    internal void Keep(string directory, HarnessLayout layout, TreeStamp? stamp)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (stamp is not null && PathContainment.AreSame(directory, layout.RepositoryRoot, PathCase.Compared))
        {
            _layouts[Whole(directory)] = new Kept<HarnessLayout>(layout, stamp);
        }
    }

    /// <summary>
    /// Whether <paramref name="facts"/> hold one for the root <paramref name="path"/> that can be served: kept, the root
    /// still holding its own <c>.git</c>, and the files it was read from holding what they held before it was asked
    /// (<see cref="StampOf"/>). One that cannot is dropped - that one, never one kept for the root meanwhile - so the root is
    /// asked anew from here on.
    /// </summary>
    private static bool Served<T>(ConcurrentDictionary<string, Kept<T>> facts, string path, IFileSystem fileSystem, [MaybeNullWhen(false)] out T fact)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var root = Whole(path);
        fact = default;

        if (!facts.TryGetValue(root, out var kept))
        {
            return false;
        }

        if (WorktreeInspector.HoldsOwnGitOrUnlooked(fileSystem, root) && kept.Stamp == StampOf(root, fileSystem))
        {
            fact = kept.Fact;
            return true;
        }

        _ = facts.TryRemove(new KeyValuePair<string, Kept<T>>(root, kept));
        return false;
    }

    private void Drop<T>(ConcurrentDictionary<string, T> facts, string path)
    {
        foreach (var root in facts.Keys)
        {
            if (PathContainment.IsInsideOrSame(path, root, PathCase.Compared))
            {
                _ = facts.TryRemove(root, out _);
            }
        }
    }

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}

/// <summary>What the files of a tree's git directory held that what a session keeps of it is read from (<see cref="SessionTrees.StampOf"/>).</summary>
/// <param name="Files">Where the directory is, and the digest of each file but the one below.</param>
/// <param name="Alternates">Its <c>objects/info/alternates</c>, whole; empty where it has none.</param>
internal sealed record TreeStamp(string Files, string Alternates)
{
    /// <summary>Whether the tree's own file names <paramref name="objects"/>, whole, as the tool writes it, among the object directories it borrows from.</summary>
    /// <param name="objects">The object directory.</param>
    public bool Borrows(string objects)
        => Alternates.Split('\n').Any(line => Path.IsPathFullyQualified(line) && PathContainment.AreSame(line, objects, PathCase.Compared));
}
