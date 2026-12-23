using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>A search asked of a file's whole text alone, by the one search of one there is (<see cref="GraphSitesSearch.HeldIn(CodeText, IReadOnlyList{GraphSitesSearch})"/>).</summary>
internal static class GraphSitesSearches
{
    /// <summary>What of its data <paramref name="search"/> finds <paramref name="text"/> to hold; null where it holds none.</summary>
    public static string? HeldIn(this GraphSitesSearch search, CodeText text) => Assert.Single(GraphSitesSearch.HeldIn(text, [search]));
}
