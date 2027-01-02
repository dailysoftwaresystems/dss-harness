using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Space;

/// <summary>What a listed item is, and so who removes it.</summary>
public enum SpaceKind
{
    /// <summary>The records and logs of one run.</summary>
    Run,

    /// <summary>A leg's build directory in one tree.</summary>
    Build,

    /// <summary>A copy of a tree a leg works in.</summary>
    LegCopy,

    /// <summary>A copy of a tree a sweep of mutation arms works in.</summary>
    MutationWorker,

    /// <summary>A worktree, with all that is kept in it.</summary>
    Worktree,

    /// <summary>A worktree git records that this tool did not make.</summary>
    GitWorktree,

    /// <summary>A whole repository.</summary>
    Repository,

    /// <summary>An orchestrator whose run ended, but the evidence its agents kept.</summary>
    Orchestrator,

    /// <summary>A checkout's codebase graph.</summary>
    Graph,

    /// <summary>What a build of the repository's own tools wrote, which git ignores.</summary>
    BuildOutput,

    /// <summary>A whole copy a host keeps of a tree that is gone from the machine it was synced from.</summary>
    HostCopy,

    /// <summary>A whole copy a sync made here, told by its marker, that no settings and no record name to the machine asked.</summary>
    SyncedCopy,

    /// <summary>What this tool keeps for every repository of the machine's user, to have it at hand.</summary>
    Cache,
}

/// <summary>Whether an item is to go.</summary>
public enum SpaceStanding
{
    /// <summary>Nothing holds it, it can be made again or is of no more use, and it was long not used.</summary>
    Recommended,

    /// <summary>It may be chosen, and is not recommended, for the reason its line says.</summary>
    Listed,

    /// <summary>Something holds it, or it holds work kept nowhere else: it cannot be chosen.</summary>
    InUse,
}

/// <summary>Something of a repository, or of the machine's user, that takes room on the disk.</summary>
/// <param name="Repository">The repository's main checkout; empty for what is no one repository's.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Path">Where it lies.</param>
/// <param name="What">What it is, as its line says it.</param>
/// <param name="Bytes">What its files hold; <see langword="null"/> where they could not all be read (<see cref="Unread"/>).</param>
/// <param name="LastUsedUtc">When it was last written, as far as its files or records say.</param>
/// <param name="Standing">Whether it is to go.</param>
/// <param name="Why">Why it is recommended, or is not.</param>
public sealed record SpaceItem(string Repository, SpaceKind Kind, string Path, string What, long? Bytes, DateTimeOffset? LastUsedUtc, SpaceStanding Standing, string Why)
{
    /// <summary>How many characters of its hash an item is named by.</summary>
    private const int IdLength = 12;

    /// <summary>What kept its files from being counted; <see langword="null"/> where all were.</summary>
    public string? Unread { get; init; }

    /// <summary>The tree it is kept in; empty for what is no one tree's.</summary>
    public string Tree { get; init; } = string.Empty;

    /// <summary>The tree a sync made it from, as the machine that synced it spells it; <see langword="null"/> for what is no copy, or whose marker names none.</summary>
    public string? MadeFrom { get; init; }

    /// <summary>The name its own commands know it by - a worktree's address, an orchestrator's name -; <see langword="null"/> for what has only a place.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// The name it is chosen by, made of the machine, the repository, its kind and its place alone: the same in every listing for as
    /// long as it is the same thing, and never another's, however the listings between changed.
    /// </summary>
    /// <param name="machine">What tells the machine from every other (<see cref="Platform.IHostPlatform.MachineId"/>).</param>
    public string IdOn(string machine) => FileContentHash.OfText($"{machine}\n{Repository}\n{Kind}\n{Path}\n{Name}")[..IdLength];
}

/// <summary>What the removal of one item came to.</summary>
/// <param name="Item">The item.</param>
/// <param name="Gone">Whether it went, whole.</param>
/// <param name="Why">What kept it, or part of it; <see langword="null"/> where it went whole.</param>
public sealed record SpaceRemoval(SpaceItem Item, bool Gone, string? Why)
{
    /// <summary>The other machine it is on; <see langword="null"/> for this one.</summary>
    public string? Host { get; init; }

    /// <summary>Whether it was left because only a person may choose it (<see cref="FreeDiskService"/>): told with the others of its kind in one line, never each by itself.</summary>
    public bool ToBeChosen { get; init; }
}

/// <summary>An item of a listing as it is chosen.</summary>
/// <param name="Host">The other machine it is on; <see langword="null"/> for the one the listing was made on.</param>
/// <param name="Item">The item.</param>
/// <param name="Id">The name it is chosen by, which no item of any other machine has.</param>
public sealed record SpaceChoice(string? Host, SpaceItem Item, string Id);
