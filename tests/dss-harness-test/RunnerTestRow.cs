using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What a runner lists one test of an extract by (<see cref="ExtractTest"/>), as one value a test compares whole.
/// </summary>
/// <param name="Id">The test's id.</param>
/// <param name="Frameworks">Its frameworks, joined by a comma.</param>
/// <param name="Name">Its name.</param>
/// <param name="Groups">The titles of its groups, joined by <c> > </c>, one code makes a <c>?</c>.</param>
/// <param name="Title">Its title.</param>
/// <param name="Cases">Whether it has several cases.</param>
/// <param name="ByType">Whether only a test type runs it.</param>
/// <param name="Tags">Its tags, joined by a comma.</param>
internal sealed record RunnerTestRow(string Id, string Frameworks, string? Name, string? Groups = null, string? Title = null, bool Cases = false, bool ByType = false, string? Tags = null)
{
    /// <summary>What a runner lists each test of <paramref name="extract"/> by, in the order of its nodes.</summary>
    public static IReadOnlyList<RunnerTestRow> Of(FileExtract extract)
        =>
        [
            .. extract.Nodes.Where(node => node.Listed is not null).Select(node => new RunnerTestRow(
                node.Id.Whole(),
                string.Join(',', node.Listed!.Frameworks),
                node.Listed.Name,
                node.Listed.Groups is { } groups ? string.Join(" > ", groups.Select(group => group ?? "?")) : null,
                node.Listed.Title,
                node.Listed.Cases,
                node.Listed.ByType,
                node.Listed.Tags is { } tags ? string.Join(',', tags) : null)),
        ];
}
