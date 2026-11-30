using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a leg's tests are asked to be split: into how many shards, and - where only one is run here, as each job of a CI
/// matrix runs its own - which. The one owner of what may be asked, on the command line and by a workflow's step.
/// </summary>
/// <param name="Shards">
/// How many shards. A bound on how many of the leg's test processes run beside each other, and no promise of as many: a leg
/// whose tests make fewer units has one shard for each.
/// </param>
/// <param name="Shard">
/// Which of them alone is run, from one: dealt by counts, which every machine that deals the same tests agrees on.
/// <see langword="null"/> where every one is.
/// </param>
public sealed record ShardSplit(int Shards, int? Shard = null)
{
    /// <summary>The option, and without its dashes the key, that says how many shards a leg's tests run in.</summary>
    public const string ShardsOption = "--shards";

    /// <summary>The option that says which shard alone is run.</summary>
    public const string ShardOption = "--shard";

    /// <summary>The option that would give each shard its own instance of its leg's set-ups.</summary>
    public const string IsolatedOption = "--isolated-shards";

    /// <summary>A step's key that says how many shards its legs' tests run in.</summary>
    public const string ShardsKey = "shards";

    /// <summary>A step's key that would give each shard its own instance of its leg's set-ups.</summary>
    public const string IsolatedKey = "isolatedShards";

    /// <summary>What asking for each shard's own instances of its leg's set-ups is answered.</summary>
    public const string IsolatedUnsupported
        = "is not supported yet: every shard of a leg runs over the one instance of each of its set-ups, so leave it out";

    /// <summary>
    /// What was asked as a leg's tests are run by it; <see langword="null"/> where nothing is split - no count was given, or
    /// one shard, which is every test in one process as without it.
    /// </summary>
    /// <param name="shards">The count given; <see langword="null"/> where none was.</param>
    /// <param name="shard">The one shard given; <see langword="null"/> where none was.</param>
    /// <param name="isolated">Whether each shard's own instances of its leg's set-ups were asked for.</param>
    /// <exception cref="HarnessException">What was asked is no split, which names what is wrong with it.</exception>
    public static ShardSplit? Of(int? shards, int? shard, bool isolated)
    {
        if (Problem(shards, shard, isolated) is { } problem)
        {
            throw new HarnessException(HarnessExit.UsageError, problem);
        }

        return shards > ShardDealer.Fewest ? new ShardSplit(shards.Value, shard) : null;
    }

    private static string? Problem(int? shards, int? shard, bool isolated)
    {
        if (shards is { } count && !ShardDealer.Holds(count))
        {
            return $"{ShardsOption} must be {CountAllowed}, found {count}.";
        }

        if (shard is not null && shards is null)
        {
            return $"{ShardOption} says which of {ShardsOption} is run, so give {ShardsOption} with it.";
        }

        if (shard is { } only && (only < 1 || only > shards))
        {
            return $"{ShardOption} must be one of the {shards} shard(s) {ShardsOption} gives, from 1 to {shards}, found {only}: no unit is ever in another.";
        }

        return isolated switch
        {
            true when shards is null => $"{IsolatedOption} says how {ShardsOption} share their leg's set-ups, so it is given only with {ShardsOption}.",
            true => $"{IsolatedOption} {IsolatedUnsupported}.",
            _ => null,
        };
    }

    /// <summary>The counts a split may ask for, as a refusal says them.</summary>
    public static string CountAllowed => $"an integer from {ShardDealer.Fewest} to {ShardDealer.Most}";
}
