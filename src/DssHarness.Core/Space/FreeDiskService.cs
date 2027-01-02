using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>What of this machine's repositories takes room and may go, and the deletion of what a person chose of it.</summary>
public interface IFreeDiskService : IUseCase
{
    /// <summary>Looks at every repository this tool ran in on this machine, and at those below <paramref name="folders"/>, and keeps what it found as a listing of its own.</summary>
    /// <param name="folders">Folders to look for repositories below, beside those recorded.</param>
    /// <param name="unusedDays">The days an item must not have been used to be recommended.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <param name="asked">The other machines to look at beside this one, by their names or <see cref="SpaceMachines.All"/>; none for this one alone.</param>
    /// <param name="copies">On a host, the copies it keeps for the machine asking, which are looked in too.</param>
    /// <param name="measured">Whether what this process measured for its last listing still counts, as right after the person marked a repository.</param>
    /// <exception cref="HarnessException">The record of the repositories does not read, or the listing could not be kept; or a machine is named that no repository declares.</exception>
    Task<FreeDiskListing> ListAsync(IReadOnlyList<string> folders, int unusedDays, CancellationToken cancellationToken = default, IReadOnlyList<string>? asked = null, IReadOnlyList<SpaceCopy>? copies = null, bool measured = false);

    /// <summary>Deletes the items <paramref name="ids"/> name of the listing <paramref name="token"/> names, each looked at again right before it goes.</summary>
    /// <param name="token">The listing.</param>
    /// <param name="ids">The items, each by its id in that listing.</param>
    /// <param name="cancellationToken">Stops the deletion between two items.</param>
    /// <exception cref="HarnessException">
    /// The listing is none of this machine's, is older than a day, or a repository was marked since; or an id names none of its
    /// items, or one that is in use. Nothing was deleted then.
    /// </exception>
    Task<FreeDiskRemoved> RemoveAsync(string token, IReadOnlyList<string> ids, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IFreeDiskService"/>
/// <remarks>
/// It decides nothing of how a thing goes: each kind has one owner, which finds its items, says what holds one, and removes it under
/// the lock that work takes. What is here is what they share: which repositories are looked in, the listing a deletion is
/// asked by, and the order things go in.
/// </remarks>
public sealed class FreeDiskService(
    MachineRepositories repositories,
    IHarnessContextLoader contextLoader,
    IRepositoryTrees trees,
    RunRecordsSpace runs,
    BuildsSpace builds,
    KeptCopiesSpace keptCopies,
    SyncedCopiesSpace syncedCopies,
    CheckoutsSpace checkouts,
    WorktreesSpace worktrees,
    OrchestratorsSpace orchestrators,
    BuildOutputsSpace outputs,
    RepositoryLoss loss,
    SharedSpace shared,
    SpaceMachines machines,
    HostPlaces places,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output,
    TimeProvider clock,
    Func<string> listings) : IFreeDiskService
{
    /// <summary>The command, as it is typed and as it reports.</summary>
    public const string CommandName = "free-disk";

    /// <summary>The days an item must not have been used to be recommended, where the person names none.</summary>
    public const int DefaultUnusedDays = 14;

    /// <summary>How long a listing may be acted on: what it says of a machine at work is old by then.</summary>
    public static readonly TimeSpan ListingStands = TimeSpan.FromDays(1);

    /// <summary>
    /// The directory <paramref name="platform"/>'s machine keeps its listings in, each a file by its token: one never takes the
    /// place of another, for several may be asked of a machine at once - two names of one host, two machines, a person and their agent.
    /// </summary>
    /// <param name="platform">Tells this machine from every other.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string ListingsFor(IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);

        return UserState.File(Path.GetFileNameWithoutExtension(UserState.MachineFileName(CommandName, platform.MachineId.Id)));
    }

    /// <inheritdoc/>
    public async Task<FreeDiskListing> ListAsync(IReadOnlyList<string> folders, int unusedDays, CancellationToken cancellationToken = default, IReadOnlyList<string>? asked = null, IReadOnlyList<SpaceCopy>? copies = null, bool measured = false)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentOutOfRangeException.ThrowIfNegative(unusedDays);

        var now = clock.GetUtcNow();
        var unread = new List<string>();
        var recorded = repositories.All();
        var roots = recorded.ToDictionary(repository => repository.Root, repository => repository.Kept, StringComparer.FromComparison(platform.PathComparison));

        var told = new HashSet<string>(StringComparer.FromComparison(platform.PathComparison));
        var gone = new List<(string Path, SpaceCopy Copy)>();

        // The machine whose copies these are says of each whether its repository is kept, for the person marked it there.
        foreach (var copy in copies ?? [])
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(places.Of(copy.Path)));

            if (!fileSystem.IsDirectoryOrUnlooked(path))
            {
                continue;
            }

            told.Add(path);
            roots.Remove(path);

            if (copy.Gone)
            {
                gone.Add((path, copy));
            }
            else
            {
                roots[path] = copy.Kept;
            }
        }

        var rulesOf = (bool? kept) => new SpaceRules(now, TimeSpan.FromDays(unusedDays), kept) { Measures = _measures };
        var each = new ConcurrentBag<Looked>();

        _measures = measured ? _measures : new FolderMeasures();

        // Side by side, for each is a git or two to wait for, and as they are found: what is known is measured while the folders are
        // looked through still, and the largest is told as it is met.
        using var progress = new Progress(output, clock);

        await Parallel.ForEachAsync(PlacesAsync(roots, told, folders, unread, cancellationToken), Together(cancellationToken), async (place, stop) =>
        {
            progress.Begun(place.Root);

            var one = await LookedAtAsync(place.Root, place.Kept, told.Contains(place.Root), rulesOf, progress.Met, stop).ConfigureAwait(false);

            each.Add(one);
            progress.Done(one);
        }).ConfigureAwait(false);

        var ordered = each.OrderBy(one => one.Repository.Root, StringComparer.Ordinal).ToList();
        var lent = new Dictionary<string, string>(StringComparer.FromComparison(platform.PathComparison));

        // Each repository by its place, as it is spelt and as its links lead: what is borrowed is named by either.
        var standing = new Dictionary<string, string>(lent.Comparer);

        foreach (var root in ordered.Select(one => one.Repository.Root))
        {
            standing[root] = root;
            await LookedAsync($"where '{root}' leads", unread, () =>
            {
                standing.TryAdd(Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(root)), root);
                return Task.CompletedTask;
            }).ConfigureAwait(false);
        }

        var known = standing.Keys.ToHashSet(lent.Comparer);

        foreach (var root in ordered.Select(one => one.Repository.Root))
        {
            await LookedAsync($"what '{root}' borrows", unread, () =>
            {
                foreach (var lender in loss.BorrowedBy(root).Select(objects => OuterOf(objects, known)).OfType<string>().Select(place => standing[place]).Where(lender => !string.Equals(lender, root, platform.PathComparison)))
                {
                    lent.TryAdd(lender, root);
                }

                return Task.CompletedTask;
            }).ConfigureAwait(false);
        }

        var found = new List<SpaceItem>();
        var looked = new List<FreeDiskRepository>();

        foreach (var one in ordered)
        {
            unread.AddRange(one.Unread);
            found.AddRange(one.Items
                .Select(item => item is { Kind: SpaceKind.Repository, Standing: SpaceStanding.Listed } && lent.TryGetValue(item.Path, out var borrower)
                    ? item with { Standing = SpaceStanding.InUse, Why = CheckoutsSpace.Lent(borrower) }
                    : item)
                .OrderByDescending(item => item.Bytes ?? 0).ThenBy(item => item.Path, StringComparer.Ordinal));
            looked.Add(one.Repository);
        }

        foreach (var (path, copy) in gone)
        {
            var whole = await WholeCopyAsync(
                path,
                item => item with { Kind = SpaceKind.HostCopy, What = "the copy of a tree that is gone from the machine it was synced from", Name = copy.Path },
                rulesOf(copy.Kept),
                unread,
                cancellationToken).ConfigureAwait(false);

            found.Add(whole);
            looked.Add(new FreeDiskRepository(path, copy.Kept, whole.Bytes ?? 0) { Told = true });
        }

        // What is no repository's is nobody's to mark: weighed as though it were of one not kept.
        await LookedAsync("the workflow cache", unread, async () =>
        {
            if (await shared.WorkflowsAsync(rulesOf(false), cancellationToken).ConfigureAwait(false) is { } workflows)
            {
                found.Add(workflows);
            }
        }).ConfigureAwait(false);

        var elsewhere = await machines.ListAsync(asked ?? [], looked, platform.MachineId.Id, unusedDays, cancellationToken).ConfigureAwait(false);

        await LookedAsync("the listings made before", unread, () =>
        {
            RemovePast(now);
            return Task.CompletedTask;
        }).ConfigureAwait(false);

        var listing = new FreeDiskListing(Guid.NewGuid().ToString("N"), platform.MachineId.Id, now, unusedDays, looked, AsTheirRepositories(found, looked), unread)
        {
            Machines = [.. elsewhere.Select(machine => machine.Listing is { } there ? machine with { Listing = there with { Items = AsTheirRepositories(there.Items, looked) } } : machine)],
        };

        var file = ListingFile(listing.Token);

        MachineWideFile.Written($"The listing '{file}'", "Nothing can be deleted by it until it can be.", () =>
        {
            fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            JsonStateFile.Write(fileSystem, file, listing, CancellationToken.None);
        });

        return listing;
    }

    /// <summary>Removes each listing that may not be acted on any more, so that no more are kept than were made in a day.</summary>
    private void RemovePast(DateTimeOffset now)
    {
        if (!fileSystem.IsDirectoryOrUnlooked(listings()))
        {
            return;
        }

        foreach (var file in fileSystem.EnumerateWrittenFiles(listings()).Where(file => now.UtcDateTime - file.LastWriteTimeUtc >= ListingStands).ToList())
        {
            fileSystem.DeleteFile(file.Path);
        }
    }

    /// <summary>What this process measured for its last listing.</summary>
    private FolderMeasures _measures = new();

    /// <summary>What one place came to.</summary>
    private sealed record Looked(FreeDiskRepository Repository, IReadOnlyList<SpaceItem> Items, IReadOnlyList<string> Unread, bool Copy);

    /// <summary>
    /// Each place to look at, once, as it is known: the repositories recorded and the copies another machine told of, then each found
    /// below the folders as the walk of them goes, then the copies a sync made that stand beside any of them.
    /// </summary>
    private async IAsyncEnumerable<(string Root, bool? Kept)> PlacesAsync(
        IReadOnlyDictionary<string, bool?> known,
        IReadOnlySet<string> told,
        IReadOnlyList<string> folders,
        List<string> unread,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var comparer = StringComparer.FromComparison(platform.PathComparison);
        var given = known.Keys.ToHashSet(comparer);

        foreach (var (root, kept) in known.OrderBy(repository => repository.Key, StringComparer.Ordinal))
        {
            yield return (root, kept);
        }

        foreach (var folder in folders)
        {
            await foreach (var root in RepositoriesBelowAsync(Path.GetFullPath(folder), unread, cancellationToken).ConfigureAwait(false))
            {
                if (!told.Contains(root) && given.Add(root))
                {
                    yield return (root, null);
                }
            }
        }

        foreach (var place in syncedCopies.Beside([.. given, .. told], comparer, unread, cancellationToken))
        {
            if (!told.Contains(place) && given.Add(place))
            {
                yield return (place, null);
            }
        }
    }

    /// <summary>What <paramref name="root"/> holds: of a repository each item, and it whole; of a copy a sync made, which nobody told of, the one item it is - made again by the next sync of its tree, and nobody's here to keep.</summary>
    private async Task<Looked> LookedAtAsync(string root, bool? kept, bool told, Func<bool?, SpaceRules> rulesOf, Action<IReadOnlyList<SpaceItem>> met, CancellationToken cancellationToken)
    {
        var unread = new List<string>();
        SyncedCopyOrigin? origin = null;

        if (!told)
        {
            await LookedAsync($"the marker of '{root}'", unread, () =>
            {
                origin = syncedCopies.OriginOf(root);
                return Task.CompletedTask;
            }).ConfigureAwait(false);
        }

        if (origin is not null)
        {
            var whole = await WholeCopyAsync(
                root,
                item => item with
                {
                    Kind = SpaceKind.SyncedCopy,
                    What = $"a copy{(origin.Tree is { } tree ? $" of '{tree}'" : string.Empty)} synced here{(origin.MadeBy is { } by ? $" from {by}" : string.Empty)}, which nothing that asked names",
                    MadeFrom = origin.Tree,
                },
                rulesOf(kept ?? false),
                unread,
                cancellationToken).ConfigureAwait(false);

            return new Looked(new FreeDiskRepository(root, kept ?? false, whole.Bytes ?? 0) { Told = true }, [whole], unread, Copy: true);
        }

        var rules = rulesOf(kept);
        var items = await ItemsOfAsync(root, rules, unread, cancellationToken, met: met).ConfigureAwait(false);

        await LookedAsync($"'{root}'", unread, async () => items = [.. items, await checkouts.RepositoryAsync(root, items, rules, cancellationToken).ConfigureAwait(false)]).ConfigureAwait(false);

        return new Looked(new FreeDiskRepository(root, kept, BytesOf(items)) { Told = told }, items, unread, Copy: false);
    }

    /// <summary>What a listing says while it looks: each item among the largest met so far, at once, and every few seconds how far it is and where it has been the longest.</summary>
    private sealed class Progress : IDisposable
    {
        private const int LargestSaid = 10;

        private static readonly TimeSpan Every = TimeSpan.FromSeconds(5);

        private readonly Lock _gate = new();
        private readonly PriorityQueue<string, long> _largest = new();
        private readonly List<string> _within = [];
        private readonly IHarnessOutput _output;
        private readonly ITimer _timer;
        private int _done;

        public Progress(IHarnessOutput output, TimeProvider clock)
        {
            _output = output;
            _timer = clock.CreateTimer(_ => Far(), null, Every, Every);
        }

        public void Begun(string place)
        {
            lock (_gate)
            {
                _within.Add(place);
            }
        }

        public void Met(IReadOnlyList<SpaceItem> items)
        {
            lock (_gate)
            {
                foreach (var item in items.Where(item => item.Standing != SpaceStanding.InUse).OrderByDescending(item => item.Bytes ?? 0))
                {
                    if (item.Bytes is not { } bytes || bytes == 0 || (_largest.Count == LargestSaid && _largest.TryPeek(out _, out var least) && bytes <= least))
                    {
                        break;
                    }

                    if (_largest.Count == LargestSaid)
                    {
                        _ = _largest.Dequeue();
                    }

                    _largest.Enqueue(item.Path, bytes);
                    _output.Info(CommandName, $"found {DiskSpace.Size(bytes)}: {item.What}, '{item.Path}'");
                }
            }
        }

        public void Done(Looked one)
        {
            Met([.. one.Items.Where(item => item.Kind is SpaceKind.Repository or SpaceKind.SyncedCopy)]);

            lock (_gate)
            {
                _done++;
                _ = _within.Remove(one.Repository.Root);
            }
        }

        public void Dispose() => _timer.Dispose();

        private void Far()
        {
            lock (_gate)
            {
                _output.Info(CommandName, $"looked in {ReportText.Counted(_done, "repository")} so far{(_within is [var oldest, ..] ? $", now in '{oldest}'" : string.Empty)}");
            }
        }
    }

    /// <inheritdoc/>
    public async Task<FreeDiskRemoved> RemoveAsync(string token, IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
    {
        var (listing, chosen) = Chosen(token, ids);

        // Side by side: each machine deletes on disks of its own.
        var elsewhere = Task.WhenAll(listing.Machines
            .Select(machine => (Machine: machine, Items: chosen.Where(choice => choice.Host == machine.Host).Select(choice => choice.Item).ToList()))
            .Where(machine => machine.Items.Count > 0)
            .Select(machine => machines.RemoveAsync(machine.Machine, machine.Items, listing.Repositories, cancellationToken)));
        var here = await RemovedHereAsync([.. chosen.Where(choice => choice.Host is null).Select(choice => choice.Item)], listing, cancellationToken).ConfigureAwait(false);
        var there = await elsewhere.ConfigureAwait(false);

        return new FreeDiskRemoved(
            [.. here.Removals, .. there.SelectMany(removed => removed.Removals)],
            there.Append(here).All(removed => removed.FreedBytes is not null) ? there.Append(here).Sum(removed => removed.FreedBytes) : null) { Of = listing };
    }

    /// <summary>The items <paramref name="ids"/> name of the listing <paramref name="token"/> names, each once, where all of them may be deleted by it.</summary>
    /// <param name="token">The listing.</param>
    /// <param name="ids">The items, each by its id in that listing.</param>
    /// <exception cref="HarnessException">As <see cref="RemoveAsync"/> says; nothing was deleted.</exception>
    public (FreeDiskListing Listing, IReadOnlyList<SpaceChoice> Chosen) Chosen(string token, IReadOnlyList<string> ids)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentNullException.ThrowIfNull(ids);

        var listing = Standing(token);
        var byId = listing.Choices().ToDictionary(choice => choice.Id, StringComparer.Ordinal);

        if (ids.Where(id => !byId.ContainsKey(id)).ToList() is { Count: > 0 } unknown)
        {
            throw new HarnessException(HarnessExit.UsageError, $"The listing has no item {ReportText.Listed([.. unknown.Select(id => $"'{id}'")], "or")}. Nothing was deleted.");
        }

        var chosen = ids.Distinct(StringComparer.Ordinal).Select(id => byId[id]).ToList();

        if (chosen.Select(choice => choice.Item).FirstOrDefault(item => item.Standing == SpaceStanding.InUse) is { } inUse)
        {
            throw new HarnessException(HarnessExit.Refused, $"'{inUse.Path}' cannot be deleted: {inUse.Why}. Nothing was deleted.");
        }

        return (listing, chosen);
    }

    private async Task<FreeDiskRemoved> RemovedHereAsync(IReadOnlyList<SpaceItem> chosen, FreeDiskListing listing, CancellationToken cancellationToken)
    {
        if (chosen.Count == 0)
        {
            return new FreeDiskRemoved([], 0);
        }

        // The outermost first: what lies in it goes with it, and is said as gone with it.
        var ordered = chosen.OrderBy(item => item.Path.Length).ThenBy(item => item.Path, StringComparer.Ordinal).ToList();
        var before = Rooms(ordered);
        var removals = new List<SpaceRemoval>();
        var gone = new HashSet<string>(StringComparer.FromComparison(platform.PathComparison));

        foreach (var item in ordered)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                removals.Add(new SpaceRemoval(item, Gone: false, "the command was stopped before it"));
                continue;
            }

            if (OuterOf(item.Path, gone) is { } with)
            {
                removals.Add(new SpaceRemoval(item, Gone: true, $"it went with '{with}'"));
                continue;
            }

            output.Info(CommandName, $"deleting {item.What}: '{item.Path}'");

            var removal = await RemovedAsync(item, listing, cancellationToken).ConfigureAwait(false);

            removals.Add(removal);

            if (removal.Gone && HoldsItsFolder(item))
            {
                gone.Add(item.Path);
            }
        }

        return new FreeDiskRemoved(removals, Freed(before));
    }

    private static readonly char[] Separators = ['/', '\\'];

    private string ListingFile(string token) => Path.Combine(listings(), $"{token}.json");

    /// <summary>The listing <paramref name="token"/> names, where it may be acted on still.</summary>
    internal FreeDiskListing Standing(string token)
    {
        const string Again = "List again and choose from that listing. Nothing was deleted.";

        // What is no token of a listing's is no file's name either.
        var kept = Guid.TryParseExact(token, "N", out _)
            ? MachineWideFile.Read<FreeDiskListing>(fileSystem, ListingFile(token), ex => $"The listing '{ListingFile(token)}' could not be read: {ReportText.Sentence(ex.Message)}", Again)
            : null;

        if (kept is null || !string.Equals(kept.Token, token, StringComparison.Ordinal) || !string.Equals(kept.Machine, platform.MachineId.Id, StringComparison.Ordinal))
        {
            throw new HarnessException(HarnessExit.Refused, $"'{token}' names no listing that stands on this machine. {Again}");
        }

        if (clock.GetUtcNow() - kept.MadeUtc >= ListingStands)
        {
            throw new HarnessException(HarnessExit.Refused, $"The listing was made {SpaceRules.Day(kept.MadeUtc)}, more than a day ago. {Again}");
        }

        var marks = repositories.All().ToDictionary(repository => repository.Root, repository => repository.Kept, StringComparer.FromComparison(platform.PathComparison));

        return kept.Repositories.FirstOrDefault(repository => !repository.Told && marks.GetValueOrDefault(repository.Root) != repository.Kept) is { } marked
            ? throw new HarnessException(HarnessExit.Refused, $"Whether you keep '{marked.Root}' was changed since the listing. {Again}")
            : kept;
    }

    private async Task<SpaceRemoval> RemovedAsync(SpaceItem item, FreeDiskListing listing, CancellationToken cancellationToken)
    {
        try
        {
            // A copy a sync made is no repository of its own to load settings of: git may know none there.
            var layout = item.Kind is SpaceKind.SyncedCopy or SpaceKind.HostCopy ? new HarnessLayout(item.Path, item.Path) : await LayoutOfAsync(item.Repository, cancellationToken).ConfigureAwait(false);

            return item.Kind switch
            {
                SpaceKind.Run => await runs.RemoveAsync(item.Tree, item, HeldApart(item, listing), listing.MadeUtc, TimeSpan.FromDays(listing.UnusedDays), cancellationToken).ConfigureAwait(false),
                SpaceKind.Build => await builds.RemoveAsync(layout, item.Tree, item, $"as '{CommandName}' was asked to", cancellationToken).ConfigureAwait(false),
                SpaceKind.LegCopy or SpaceKind.MutationWorker => await keptCopies.RemoveAsync(layout, item.Tree, item, cancellationToken).ConfigureAwait(false),
                SpaceKind.Worktree => await worktrees.RemoveAsync(item, cancellationToken).ConfigureAwait(false),
                SpaceKind.Orchestrator => await orchestrators.RemoveAsync(layout, item, cancellationToken).ConfigureAwait(false),
                SpaceKind.Graph => shared.RemoveGraph(item),
                SpaceKind.BuildOutput => await outputs.RemoveAsync(layout, item.Tree, item, cancellationToken).ConfigureAwait(false),
                SpaceKind.Cache => await shared.PruneAsync(item, listing.UnusedDays, cancellationToken).ConfigureAwait(false),
                SpaceKind.GitWorktree => await WorktreeRemovedAsync(item, listing, cancellationToken).ConfigureAwait(false),
                SpaceKind.Repository => await RepositoryRemovedAsync(item, listing, cancellationToken).ConfigureAwait(false),
                SpaceKind.SyncedCopy => await syncedCopies.RemoveAsync(item, cancellationToken).ConfigureAwait(false),
                SpaceKind.HostCopy => new SpaceRemoval(item, Gone: false, "only the machine it was synced from can order its removal"),
                _ => throw new InvalidOperationException($"no owner removes an item of the kind '{item.Kind}'"),
            };
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ConfigException or ProgramStartException)
        {
            return new SpaceRemoval(item, Gone: false, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>The runs of the tree of <paramref name="item"/> something held as <paramref name="listing"/> was made, each an item of its own there and none of this one's.</summary>
    private HashSet<string> HeldApart(SpaceItem item, FreeDiskListing listing)
        => listing.Items
            .Where(one => one is { Kind: SpaceKind.Run, Name: null } && string.Equals(one.Tree, item.Tree, StringComparison.Ordinal))
            .Select(one => one.Path)
            .ToHashSet(StringComparer.FromComparison(platform.PathComparison));

    /// <summary>Removes a worktree of git's own where nothing would be lost with it still, what is made in it looked for again.</summary>
    private async Task<SpaceRemoval> WorktreeRemovedAsync(SpaceItem item, FreeDiskListing listing, CancellationToken cancellationToken)
    {
        var unread = new List<string>();
        var now = await ItemsOfAsync(item.Repository, new SpaceRules(clock.GetUtcNow(), TimeSpan.FromDays(listing.UnusedDays), Kept: null), unread, cancellationToken, only: item.Path).ConfigureAwait(false);

        return now.FirstOrDefault(one => one.Standing == SpaceStanding.InUse) is { } inUse ? new SpaceRemoval(item, Gone: false, $"'{inUse.Path}' in it cannot go: {inUse.Why}")
            : unread.Count > 0 ? new SpaceRemoval(item, Gone: false, unread[0].TrimEnd('.'))
            : await checkouts.RemoveWorktreeAsync(item, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes a whole repository where nothing of it holds it still, all of it looked for again; what could not be looked at holds it.</summary>
    private async Task<SpaceRemoval> RepositoryRemovedAsync(SpaceItem item, FreeDiskListing listing, CancellationToken cancellationToken)
    {
        var unread = new List<string>();
        var rules = new SpaceRules(clock.GetUtcNow(), TimeSpan.FromDays(listing.UnusedDays), Kept: null);
        var now = await ItemsOfAsync(item.Path, rules, unread, cancellationToken).ConfigureAwait(false);

        return unread.Count > 0
            ? new SpaceRemoval(item, Gone: false, unread[0].TrimEnd('.'))
            : await checkouts.RemoveRepositoryAsync(item, now, rules, listing.Repositories.Select(repository => repository.Root).Where(root => fileSystem.IsDirectoryOrUnlooked(root)), cancellationToken).ConfigureAwait(false);
    }

    private async Task<HarnessLayout> LayoutOfAsync(string repository, CancellationToken cancellationToken)
        => repository.Length == 0 ? new HarnessLayout(string.Empty, string.Empty)
            : (await ContextOfAsync(repository, cancellationToken).ConfigureAwait(false))?.Layout ?? new HarnessLayout(repository, repository);

    /// <summary>The repository's settings; <see langword="null"/> where this tool was never set up in it.</summary>
    private async Task<HarnessContext?> ContextOfAsync(string root, CancellationToken cancellationToken)
    {
        try
        {
            return await contextLoader.LoadAsync(root, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.NotInitialized)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<SpaceItem>> ItemsOfAsync(string root, SpaceRules rules, List<string> unread, CancellationToken cancellationToken, string? only = null, Action<IReadOnlyList<SpaceItem>>? met = null)
    {
        var items = new List<SpaceItem>();
        HarnessContext? context = null;

        // One whose settings do not read is looked in as one never set up is, and said.
        await LookedAsync($"'{root}'", unread, async () => context = await ContextOfAsync(root, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);

        var main = new RepositoryTree(root, RepositoryTree.MainCheckout);
        IReadOnlyList<RepositoryTree> gits = [];

        if (context is null)
        {
            // Its worktrees' outputs as its own: a worktree says what it holds beside them.
            await LookedAsync($"git's worktrees of '{root}'", unread, async () => gits = [.. (await checkouts.TreesAsync(root, cancellationToken).ConfigureAwait(false)).Select(path => new RepositoryTree(path, $"git worktree {Path.GetFileName(path)}"))]).ConfigureAwait(false);

            foreach (var tree in gits.Prepend(main).Where(Asked))
            {
                await LookedAsync($"the build outputs of '{tree.Root}'", unread, async () => Take(await outputs.FindAsync(new HarnessLayout(root, root), root, tree, rules, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
            }

            await OfGitAsync().ConfigureAwait(false);
            return items;
        }

        var layout = context.Layout;
        RepositoryTreesFound? listed = null;

        await LookedAsync($"the trees of '{root}'", unread, async () => listed = await trees.HereAsync(context, here: null, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);

        if (listed is null)
        {
            return items;
        }

        if (listed.Unlisted is { } unlisted)
        {
            unread.Add($"Not every tree of '{root}' could be listed: {unlisted}.");
        }

        // What lies in a leg's copy goes with that copy, which is an item of its own.
        foreach (var tree in listed.Trees.Where(tree => !tree.LegCopy && Asked(tree)))
        {
            await LookedAsync($"the runs of '{tree.Root}'", unread, () => Added(runs.Find(root, tree.Root, rules, cancellationToken))).ConfigureAwait(false);
            await LookedAsync($"the builds of '{tree.Root}'", unread, async () => Take(await builds.FindAsync(layout, root, tree, rules, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
            await LookedAsync($"the copies kept in '{tree.Root}'", unread, async () => Take(await keptCopies.FindAsync(layout, root, tree, rules, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
            await LookedAsync($"the build outputs of '{tree.Root}'", unread, async () => Take(await outputs.FindAsync(layout, root, tree, rules, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
            await LookedAsync($"the graph of '{tree.Root}'", unread, () => Added(shared.Graph(root, tree, rules, cancellationToken) is { } graph ? [graph] : [])).ConfigureAwait(false);
        }

        if (only is not null)
        {
            return items;
        }

        await LookedAsync($"the worktrees of '{root}'", unread, async () => Take(await worktrees.FindAsync(root, rules, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
        await OfGitAsync().ConfigureAwait(false);
        await LookedAsync($"the orchestrators of '{root}'", unread, () => Added(orchestrators.Find(layout, rules, cancellationToken))).ConfigureAwait(false);

        return items;

        Task OfGitAsync() => LookedAsync($"git's worktrees of '{root}'", unread, async () => Take(only is null ? await checkouts.WorktreesAsync(root, [.. items], rules, cancellationToken).ConfigureAwait(false) : []));

        // Where one tree alone is asked of, no other is looked in.
        bool Asked(RepositoryTree tree) => only is null || string.Equals(Path.TrimEndingDirectorySeparator(tree.Root), Path.TrimEndingDirectorySeparator(only), platform.PathComparison);

        void Take(IEnumerable<SpaceItem> each)
        {
            IReadOnlyList<SpaceItem> some = [.. each];

            items.AddRange(some);
            met?.Invoke(some);
        }

        Task Added(IEnumerable<SpaceItem> each)
        {
            Take(each);
            return Task.CompletedTask;
        }
    }

    /// <summary>Does <paramref name="look"/>; one that meets what it cannot read is said in <paramref name="unread"/>, and the look goes on elsewhere.</summary>
    private static async Task LookedAsync(string what, List<string> unread, Func<Task> look)
    {
        try
        {
            await look().ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is ConfigException or ProgramStartException)
        {
            // A program not started among them: the folder it was to work in went meanwhile.
            unread.Add($"{char.ToUpperInvariant(what[0])}{what[1..]} could not all be looked at: {ReportText.Sentence(ex.Message)}");
        }
    }

    /// <summary>
    /// Each repository's main checkout, and each copy a sync made, at or below <paramref name="folder"/>, looked for through no link
    /// and in none found, level by level with the folders of one level side by side; said as it goes, for a folder may hold many.
    /// </summary>
    private async IAsyncEnumerable<string> RepositoriesBelowAsync(string folder, List<string> unread, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IReadOnlyList<string> level = [Path.TrimEndingDirectorySeparator(folder)];
        var looked = 0;

        output.Info(CommandName, $"looking for repositories below '{folder}'");

        while (level.Count > 0)
        {
            var each = new (bool Found, IReadOnlyList<string> Below, string? Unread)[level.Count];

            await Parallel.ForEachAsync(Enumerable.Range(0, level.Count), Together(cancellationToken), (at, _) =>
            {
                each[at] = LookedIn(level[at]);

                if (Interlocked.Increment(ref looked) % FoldersSaidEach == 0)
                {
                    output.Info(CommandName, $"looked in {looked.ToString(CultureInfo.InvariantCulture)} folders below '{folder}'");
                }

                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);

            unread.AddRange(each.Select(one => one.Unread).OfType<string>());

            foreach (var root in level.Where((_, at) => each[at].Found))
            {
                yield return root;
            }

            level = [.. each.SelectMany(one => one.Below)];
        }
    }

    /// <summary>After how many folders a walk says how far it is.</summary>
    private const int FoldersSaidEach = 20_000;

    private static ParallelOptions Together(CancellationToken cancellationToken)
        => new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancellationToken };

    private (bool Found, IReadOnlyList<string> Below, string? Unread) LookedIn(string directory)
    {
        try
        {
            // One listing answers both questions: a .git that is a file is a worktree's or a submodule's, whose repository is another place's.
            var below = fileSystem.EnumerateDirectories(directory).ToList();
            var names = below.Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);

            return names.Contains(GitFile.Name) || (names.Contains(HarnessLayout.DirectoryName) && syncedCopies.IsMarked(directory))
                ? (true, [], null)
                : (false, [.. below.Where(child => !fileSystem.IsLink(child))], null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (false, [], $"'{directory}' could not be looked in: {ReportText.Sentence(ex.Message)}");
        }
    }

    /// <summary>What <paramref name="choices"/> hold together, on whichever machines, each byte once.</summary>
    /// <param name="choices">The items.</param>
    public long BytesOf(IEnumerable<SpaceChoice> choices) => choices.GroupBy(choice => choice.Host).Sum(machine => BytesOf(machine.Select(choice => choice.Item)));

    /// <summary>What <paramref name="items"/> of one machine hold together, each byte once: an item in another's folder is counted with that one.</summary>
    /// <param name="items">The items.</param>
    public long BytesOf(IEnumerable<SpaceItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var total = 0L;
        var outer = new HashSet<string>(StringComparer.FromComparison(platform.PathComparison));

        foreach (var item in items.OrderBy(item => item.Path.Length))
        {
            var inside = OuterOf(item.Path, outer) is not null;

            if (!inside && HoldsItsFolder(item))
            {
                outer.Add(item.Path);
            }

            total += inside ? 0 : item.Bytes ?? 0;
        }

        return total;
    }

    /// <summary>
    /// The copy at <paramref name="path"/> as one item, whole: held where any work in it is, as an item of its own would be.
    /// </summary>
    private async Task<SpaceItem> WholeCopyAsync(string path, Func<SpaceItem, SpaceItem> named, SpaceRules rules, List<string> unread, CancellationToken cancellationToken)
    {
        var measure = rules.Measures.Of(fileSystem, path, cancellationToken);
        var held = (await ItemsOfAsync(path, rules, unread, cancellationToken).ConfigureAwait(false)).FirstOrDefault(item => item.Standing == SpaceStanding.InUse);
        var item = named(new SpaceItem(
            path,
            SpaceKind.HostCopy,
            path,
            "a copy",
            measure.Bytes,
            measure.LastWrittenUtc,
            SpaceStanding.InUse,
            held is null ? "no command needs it any more" : $"'{held.Path}' in it cannot go: {held.Why}")
        {
            Unread = measure.Unread,
        });

        return held is null ? rules.Weighed(item) : item;
    }

    /// <summary>
    /// <paramref name="items"/>, a copy synced from a tree of one of <paramref name="here"/> weighed by that repository's mark too:
    /// what the person keeps, or never decided on, is recommended nowhere, under whatever name a host has it.
    /// </summary>
    private static IReadOnlyList<SpaceItem> AsTheirRepositories(IReadOnlyList<SpaceItem> items, IReadOnlyList<FreeDiskRepository> here)
    {
        // In any case of letters: a name taken for another's here only takes a recommendation back.
        var held = here.Where(repository => !repository.Told && repository.Kept != false)
            .GroupBy(repository => repository.Root, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Kept, StringComparer.OrdinalIgnoreCase);
        var roots = held.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return [.. items.Select(item => item is { Kind: SpaceKind.SyncedCopy, Standing: SpaceStanding.Recommended, MadeFrom: { } tree }
            && (roots.TryGetValue(tree, out var root) ? root : OuterOf(tree, roots)) is { } of
                ? item with { Standing = SpaceStanding.Listed, Why = held[of] == true ? $"you keep '{of}', which it is a copy of" : $"you have not said yet whether you keep '{of}', which it is a copy of" }
                : item)];
    }

    /// <summary>Whether all below the item's place is of it: not so of what is only some of a folder's entries, as a tree's old runs and the workflows no run used.</summary>
    private static bool HoldsItsFolder(SpaceItem item) => item is not ({ Kind: SpaceKind.Cache } or { Kind: SpaceKind.Run, Name: not null });

    /// <summary>The one of <paramref name="folders"/> that <paramref name="path"/> lies in; <see langword="null"/> where it lies in none.</summary>
    private static string? OuterOf(string path, IReadOnlySet<string> folders)
    {
        // By either separator, for the paths of another machine are spelt as it spells them.
        for (var end = path.LastIndexOfAny(Separators); end > 0; end = path.LastIndexOfAny(Separators, end - 1))
        {
            if (folders.Contains(path[..end]))
            {
                return path[..end];
            }
        }

        return null;
    }

    private Dictionary<string, long>? Rooms(IEnumerable<SpaceItem> items)
    {
        var rooms = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (DiskSpace.Measure(fileSystem, item.Tree.Length > 0 ? item.Tree : item.Path).Space is not { } room)
            {
                return null;
            }

            rooms[room.Filesystem] = room.FreeBytes;
        }

        return rooms;
    }

    private long? Freed(Dictionary<string, long>? before)
    {
        if (before is null)
        {
            return null;
        }

        var freed = 0L;

        foreach (var (filesystem, free) in before)
        {
            if (DiskSpace.Measure(fileSystem, filesystem).Space is not { } room)
            {
                return null;
            }

            freed += room.FreeBytes - free;
        }

        // Something else wrote meanwhile: less than nothing is not what this freed.
        return Math.Max(0, freed);
    }
}
