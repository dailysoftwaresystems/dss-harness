namespace DssHarness.Core.Space;

/// <summary>What the disk of one machine holds that may go, as one look found it.</summary>
/// <param name="Token">What names this listing: a deletion is asked by it, so it never acts on another.</param>
/// <param name="Machine">What tells the machine from every other.</param>
/// <param name="MadeUtc">When it was made.</param>
/// <param name="UnusedDays">The days an item must not have been used to be recommended.</param>
/// <param name="Repositories">Each repository looked in, with whether the person keeps it.</param>
/// <param name="Items">Each item found, the largest first of each repository.</param>
/// <param name="Unread">What could not be looked at, and why, each a sentence.</param>
public sealed record FreeDiskListing(
    string Token,
    string Machine,
    DateTimeOffset MadeUtc,
    int UnusedDays,
    IReadOnlyList<FreeDiskRepository> Repositories,
    IReadOnlyList<SpaceItem> Items,
    IReadOnlyList<string> Unread)
{
    /// <summary>What each other machine asked answered, in the order of their names.</summary>
    public IReadOnlyList<SpaceMachine> Machines { get; init; } = [];

    /// <summary>Every item of the listing, this machine's first, each with the id it is chosen by: a host's names the host too.</summary>
    public IReadOnlyList<SpaceChoice> Choices()
        =>
        [
            .. Items.Select(item => new SpaceChoice(null, item, item.IdOn(Machine))),
            .. Machines.SelectMany(machine => (machine.Listing?.Items ?? []).Select(item => new SpaceChoice(machine.Host, item, item.IdOn($"{machine.Listing!.Machine}|{machine.Host}")))),
        ];

    /// <summary>Every repository of the listing with the other machine it is on, none for this one.</summary>
    public IReadOnlyList<(string? Host, FreeDiskRepository Repository)> AllRepositories()
        => [.. Repositories.Select(repository => ((string?)null, repository)), .. Machines.SelectMany(machine => (machine.Listing?.Repositories ?? []).Select(repository => ((string?)machine.Host, repository)))];
}

/// <summary>A repository a listing looked in.</summary>
/// <param name="Root">Its main checkout.</param>
/// <param name="Kept">Whether the person keeps all of it; <see langword="null"/> where they were never asked.</param>
/// <param name="Bytes">What its items hold together, one inside another counted once.</param>
public sealed record FreeDiskRepository(string Root, bool? Kept, long Bytes)
{
    /// <summary>Whether <see cref="Kept"/> is what another machine, whose repository this is a copy of, said of it, and not this one's own mark.</summary>
    public bool Told { get; init; }
}

/// <summary>What a deletion came to.</summary>
/// <param name="Removals">Each item asked for, gone or why not, in the order they were taken up.</param>
/// <param name="FreedBytes">How much more room the disks have than before, as they measure themselves; <see langword="null"/> where one could not be measured.</param>
public sealed record FreeDiskRemoved(IReadOnlyList<SpaceRemoval> Removals, long? FreedBytes)
{
    /// <summary>The listing the items were chosen from; <see langword="null"/> of one machine's part of a deletion.</summary>
    public FreeDiskListing? Of { get; init; }
}
