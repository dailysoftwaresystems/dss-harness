namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// What one unit named for a work item, given alone after a leg's filter option, chooses of what the leg's runner listed of
/// every such name given together (<see cref="ITestShardStrategy.Named"/>): the units, read as the runner reads its filter;
/// or why that is not read here.
/// </summary>
/// <param name="Units">The units it chooses, none where it chooses none; <see langword="null"/> where that is not read.</param>
/// <param name="Untold">Why what it chooses is not read here; <see langword="null"/> where it is.</param>
public sealed record NamedChoice(IReadOnlyList<TestUnit>? Units, string? Untold)
{
    /// <summary>The name chooses <paramref name="units"/>.</summary>
    /// <param name="units">The units of the listing it chooses.</param>
    public static NamedChoice Of(IEnumerable<TestUnit> units) => new([.. units], null);

    /// <summary>What the name chooses is not read here, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, as a clause.</param>
    public static NamedChoice Unread(string why) => new(null, why);
}
