using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// A submodule of a tree a sync carries, as each copy is given it: a repository of its own there, its HEAD at the commit it
/// is at here and its index holding its files, which the index of the repository it is in records as git records one.
/// </summary>
/// <param name="Path">Its directory, from the tree's root, with forward separators.</param>
/// <param name="Commit">
/// The commit it is at here - its own HEAD's, so one moved here shows as moved there - or the one the tree records, where it
/// is not checked out or names none yet.
/// </param>
internal sealed record TreeSubmodule(string Path, string Commit)
{
    /// <summary>The submodule it is in, by its path; empty where it is the tree's own.</summary>
    public string In { get; init; } = string.Empty;

    /// <summary>
    /// Whether no index records it: another repository standing in the tree. A copy is given it as a submodule is given, but
    /// with every commit behind its HEAD and every tag, for nothing says where git there could fetch them from; and the index of the repository it is in there says nothing of it, as here, where git finds it untracked.
    /// </summary>
    public bool Alone { get; init; }

    /// <summary>
    /// What its repository in a copy is asked to hold, how much as the tree's own is; <see langword="null"/> where it is not
    /// checked out here, and a copy is given its empty directory alone.
    /// </summary>
    public GitHistoryWanted? History { get; init; }

    /// <summary>The packs of that history made for the copies; <see langword="null"/> where it names no commit.</summary>
    public HistoryPacks? Packs { get; init; }

    /// <summary>Every file its index in a copy is to hold, from the tree's root: those carried, but what it is told to ignore.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary><paramref name="path"/>, a file or a submodule in it, by its path from this one's own root.</summary>
    /// <param name="path">A path below it, from the tree's root.</param>
    public string Below(string path) => path[(Path.Length + 1)..];
}

/// <summary>The submodules of a tree a sync carries, each after the one it is in, and the files that are in none.</summary>
/// <param name="All">The submodules.</param>
/// <param name="Own">Every file carried that is in no submodule: what the index of the copy's own repository holds.</param>
internal sealed record TreeSubmodules(IReadOnlyList<TreeSubmodule> All, IReadOnlyList<string> Own)
{
    /// <summary>What the index of the repository of <paramref name="path"/>, or the copy's own where it is empty, records as submodules: each by its path from there and its commit.</summary>
    /// <param name="path">A submodule's path, or nothing.</param>
    public IReadOnlyDictionary<string, string> RecordedIn(string path)
        => _recorded.GetValueOrDefault(path) ?? [];

    private readonly Dictionary<string, Dictionary<string, string>> _recorded = All
        .Where(submodule => !submodule.Alone)
        .GroupBy(submodule => submodule.In, StringComparer.Ordinal)
        .ToDictionary(
            held => held.Key,
            held => held.ToDictionary(submodule => held.Key.Length == 0 ? submodule.Path : submodule.Path[(held.Key.Length + 1)..], submodule => submodule.Commit, StringComparer.Ordinal),
            StringComparer.Ordinal);

    /// <summary>
    /// Reads the submodules of the tree at <paramref name="root"/> as its copies are given them: each its index, or that of a
    /// submodule in it, records (<see cref="RecordedSubmodules"/>), but those the sync withholds; and every other repository in
    /// the tree, which no index records. A directory that holds files and in which git finds no repository of its own crosses
    /// as those files, a submodule's among them. Linear in the files, the submodules and what their indexes list.
    /// </summary>
    /// <param name="git">Asked in the tree, and in each submodule of its HEAD.</param>
    /// <param name="fileSystem">Finds each repository.</param>
    /// <param name="identity">This process, whose packs are its own.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="index">What the tree's own index lists.</param>
    /// <param name="files">What a sync carries of it.</param>
    /// <param name="repositories">Every directory of it that holds a <c>.git</c> of its own, as the disk spells it (<see cref="SyncManifest.Repositories"/>).</param>
    /// <param name="exclusions">What the sync withholds.</param>
    /// <param name="whole">Whether every commit behind each HEAD is asked for (<c>sync.history</c>), or that one alone.</param>
    /// <param name="warn">Says what was passed over.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">git could not answer, or a submodule's repository could not be read: no copy can be made.</exception>
    public static Task<TreeSubmodules> ReadAsync(
        IGitClient git,
        IFileSystem fileSystem,
        IProcessIdentity identity,
        string root,
        IReadOnlyList<GitIndexEntry> index,
        SyncManifest files,
        IReadOnlyList<string> repositories,
        SyncExclusions exclusions,
        bool whole,
        Action<string> warn,
        CancellationToken cancellationToken)
        => SyncRefusals.AskedOfTheTreeAsync(
            root,
            async () =>
            {
                var paths = files.Paths.ToList();
                var names = files.NamesIgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                var found = await RecordedSubmodules
                    .OfIndexAsync(git, fileSystem, root, index, warn, path => !exclusions.IsWithheldFromTransfer(path), cancellationToken, repositories, names)
                    .ConfigureAwait(false);

                if (found.Count == 0)
                {
                    return new TreeSubmodules([], paths);
                }

                // The index's spelling of a directory is the disk's but where the disk finds a name in any case: the files are
                // carried under the disk's.
                var spelt = repositories.DistinctBy(path => path, names).ToDictionary(path => path, path => path, names);
                string Spelt(string path) => spelt.GetValueOrDefault(path) ?? path;

                // Where git finds a repository of its own: asked in any other, it answers for the one around it.
                var repositoryOfItsOwn = new HashSet<string>(names);
                var recorded = new List<RecordedSubmodule>();

                foreach (var submodule in OnePlaceEach(found, Spelt, names, warn))
                {
                    if (submodule.Repository is not null && spelt.ContainsKey(submodule.Path) && await IsAtAsync(submodule.Path).ConfigureAwait(false))
                    {
                        repositoryOfItsOwn.Add(submodule.Path);
                    }
                    else if (submodule.Alone)
                    {
                        continue;
                    }

                    recorded.Add(submodule);
                }

                var held = Grouped(paths, [.. recorded.Select(submodule => Spelt(submodule.Path))], files.NamesIgnoreCase);
                var own = held[string.Empty];
                var read = new List<TreeSubmodule>();
                var asked = new NestedRepositoryFiles(git, fileSystem, root, warn);

                foreach (var submodule in recorded)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var path = Spelt(submodule.Path);
                    var within = Spelt(submodule.In);
                    var carried = held[path];

                    if (submodule.Repository is not { } repository || !repositoryOfItsOwn.Contains(submodule.Path))
                    {
                        if (carried.Count == 0)
                        {
                            read.Add(new TreeSubmodule(path, submodule.Commit) { In = within });
                        }
                        else
                        {
                            // Files with no repository to say anything of them: recorded as files, so git there and a build's
                            // inputs see one of them change, which a submodule's entry alone would never show.
                            held[within].AddRange(carried);
                        }

                        continue;
                    }

                    var directory = Path.Combine(root, path);
                    var history = await git.DescribeHistoryAsync(directory, whole || submodule.Alone, cancellationToken, ofASubmodule: true).ConfigureAwait(false);

                    held[path] = await UnignoredAsync(asked, submodule, repository, path, carried, files.NamesIgnoreCase, cancellationToken).ConfigureAwait(false);
                    read.Add(new TreeSubmodule(path, history.Commit ?? submodule.Commit)
                    {
                        In = within,
                        Alone = submodule.Alone,
                        History = history,
                        Packs = history.Commit is null ? null : new HistoryPacks(git, fileSystem, identity, directory, history, warn),
                    });
                }

                return new TreeSubmodules([.. read.Select(submodule => submodule with { Files = held[submodule.Path] })], own);

                async Task<bool> IsAtAsync(string path)
                {
                    try
                    {
                        return await NestedRepository.IsAtAsync(git, fileSystem, Path.Combine(root, path), cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        throw SyncRefusals.Unread($"whether '{ReportText.Printable(path)}' is a repository of its own could not be looked at", ex);
                    }
                }
            });

    /// <summary>
    /// <paramref name="found"/> with one for each directory of the disk: an index of a system that tells <c>Lib</c> from
    /// <c>lib</c> records two submodules where this disk holds one directory, which is the one spelt as the disk spells it,
    /// or else the first. The other is said, and left out.
    /// </summary>
    private static List<RecordedSubmodule> OnePlaceEach(IReadOnlyList<RecordedSubmodule> found, Func<string, string> spelt, StringComparer names, Action<string> warn)
    {
        var at = new Dictionary<string, RecordedSubmodule>(names);

        foreach (var submodule in found)
        {
            if (!at.TryGetValue(submodule.Path, out var before))
            {
                at.Add(submodule.Path, submodule);
                continue;
            }

            var kept = string.Equals(submodule.Path, spelt(submodule.Path), StringComparison.Ordinal) ? submodule : before;
            var left = kept == before ? submodule : before;

            at[submodule.Path] = kept;
            warn($"the index records the submodules '{ReportText.Printable(kept.Path)}' and '{ReportText.Printable(left.Path)}', which are one directory here: a copy is given the first alone");
        }

        return [.. found.Where(submodule => ReferenceEquals(at[submodule.Path], submodule))];
    }

    /// <summary>
    /// <paramref name="carried"/> but what the submodule is told to ignore: recorded in its index, a file its own rules leave
    /// out would show there as one added. Asked only where a file of it is not in its index here.
    /// </summary>
    private static async Task<List<string>> UnignoredAsync(
        NestedRepositoryFiles asked,
        RecordedSubmodule submodule,
        NestedRepository repository,
        string path,
        List<string> carried,
        bool ignoreCase,
        CancellationToken cancellationToken)
    {
        var names = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var tracked = submodule.Index.Select(entry => $"{path}/{entry.Path}").ToHashSet(names);

        if (carried.TrueForAll(tracked.Contains))
        {
            return carried;
        }

        IReadOnlyList<GitName> listed;

        try
        {
            listed = await asked.ListIgnoredAsync(repository, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"what the submodule '{ReportText.Printable(path)}' ignores could not be read", ex);
        }

        var ignored = listed.Where(name => name.IsUtf8).Select(name => $"{path}/{name.Text}").ToList();
        var alone = ignored.Where(name => !name.EndsWith('/')).ToHashSet(names);

        // Its files below no directory left out whole, and not left out themselves.
        return [.. Grouped(carried, [.. ignored.Where(name => name.EndsWith('/')).Select(name => name[..^1])], ignoreCase)[string.Empty].Where(file => !alone.Contains(file))];
    }

    /// <summary>
    /// <paramref name="paths"/> by the deepest of <paramref name="directories"/> each is below, and by nothing where it is
    /// below none: one pass over the two in one order, each path held to the directory it is found in alone, however many
    /// there are and however deep they nest.
    /// </summary>
    /// <param name="paths">The files.</param>
    /// <param name="directories">The directories, each with a list of its own in the answer, an empty one among them.</param>
    /// <param name="ignoreCase">Whether names are found in any case.</param>
    internal static Dictionary<string, List<string>> Grouped(IReadOnlyList<string> paths, IReadOnlyList<string> directories, bool ignoreCase)
    {
        var (order, comparison) = ignoreCase
            ? (StringComparer.OrdinalIgnoreCase, StringComparison.OrdinalIgnoreCase)
            : (StringComparer.Ordinal, StringComparison.Ordinal);
        var grouped = new Dictionary<string, List<string>>(StringComparer.Ordinal) { [string.Empty] = [] };

        foreach (var directory in directories)
        {
            grouped.TryAdd(directory, []);
        }

        // Ended by its separator, a directory comes right before what is below it, and nothing else comes between.
        var next = new Queue<string>(directories.Select(directory => directory + "/").Order(order));
        var around = new Stack<string>();

        foreach (var path in paths.Order(order))
        {
            while (next.TryPeek(out var directory) && order.Compare(directory, path) <= 0)
            {
                Leave(directory);
                around.Push(next.Dequeue());
            }

            Leave(path);
            grouped[around.TryPeek(out var deepest) ? deepest[..^1] : string.Empty].Add(path);
        }

        return grouped;

        void Leave(string path)
        {
            while (around.TryPeek(out var directory) && !path.StartsWith(directory, comparison))
            {
                around.Pop();
            }
        }
    }
}
