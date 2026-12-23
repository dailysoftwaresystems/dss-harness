using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What an ask comes to on a leg before it is built, read from the configuration and the tree by what serves the leg's
/// runner (<see cref="UnshardedLegs.ServingOf"/>): the one owner of it for a flow's test step and the command.
/// </summary>
public static class AffectedRunners
{
    /// <summary>
    /// Whether one of <paramref name="legs"/> has its tests run by a runner whose units start programs
    /// (<see cref="ITestShardStrategy.StartsPrograms"/>): the files such a program is made of are asked of the graph then
    /// (<see cref="AffectedAnswer.Files"/>), and never else.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the legs are read against.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="legs">The legs the ask is made for, of <paramref name="config"/>, the configuration that selected them; every one of its legs where none is said.</param>
    public static bool StartPrograms(HarnessConfig config, string tree, IFileSystem files, IEnumerable<LegConfig>? legs = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        return (legs ?? config.Legs.Values).Any(leg => UnshardedLegs.ServingOf(config, tree, files, leg) is [{ StartsPrograms: true }]);
    }

    /// <summary>
    /// Whether <paramref name="ask"/> selects nothing on <paramref name="leg"/>, so it is not built
    /// (<see cref="AffectedAsk.SelectsNothingOf"/>). A leg with no tests to run selects nothing of any.
    /// </summary>
    /// <param name="ask">The ask.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the leg runs in.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="leg">The leg.</param>
    public static bool SelectsNothing(AffectedAsk ask, HarnessConfig config, string tree, IFileSystem files, LegConfig leg)
    {
        ArgumentNullException.ThrowIfNull(ask);

        // What the graph selects something of, and what changed nothing, is told without a look at the leg.
        return ask.SelectsNothing
            && (ask.Answer.Changes.Count == 0 || UnshardedLegs.ServingOf(config, tree, files, leg) is not { } serving || ask.SelectsNothingOf(serving));
    }
}
