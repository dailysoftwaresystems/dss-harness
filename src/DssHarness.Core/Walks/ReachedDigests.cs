using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Walks;

/// <summary>
/// What tells one state of all a node of a graph reaches from another: a digest of what it holds and of what every node it leads to,
/// however far, holds, each cycle taken as one. Made of the digests of the nodes it leads to, never of a list of all it reaches, so
/// the digests of every node together are linear in the nodes and the ways between them.
/// </summary>
internal static class ReachedDigests
{
    /// <summary>The digest of each node reached from <paramref name="starts"/>. A step a node and a way.</summary>
    /// <param name="starts">The nodes asked of.</param>
    /// <param name="next">The nodes a node leads to.</param>
    /// <param name="holds">What a node holds, by its name.</param>
    public static IReadOnlyDictionary<string, string> Of(IEnumerable<string> starts, Func<string, IEnumerable<string>> next, Func<string, string> holds)
    {
        ArgumentNullException.ThrowIfNull(starts);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(holds);

        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        var ways = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (var set in Components.Of(starts, node => ways[node] = [.. next(node)], StringComparer.Ordinal))
        {
            // Every node it leads to outside itself is told: each set comes after those it leads to.
            var digest = FileContentHash.HalfOf(FileContentHash.OfText(string.Join('\n', set.Select(node => $"{node}\0{holds(node)}").Order(StringComparer.Ordinal)
                .Concat(set.SelectMany(node => Work.Each(ways[node])).Select(node => digests.GetValueOrDefault(node)).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)))));

            foreach (var node in set)
            {
                digests[node] = digest;
            }
        }

        return digests;
    }
}
