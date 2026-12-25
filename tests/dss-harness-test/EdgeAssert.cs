using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What a test asserts of a link's edges, each asked through the link's one whole-edge lookup (<see cref="CodeGraphLinked.Holds"/>).
/// A link's edges as the linker makes them are a set in the one order of edges, which reads an edge's place alone, so its
/// own look - the one <c>Assert.Contains</c> takes of a set - finds an edge of the place however sure it is: a row asked so
/// never sees an edge's confidence change.
/// </summary>
internal static class EdgeAssert
{
    /// <summary>
    /// Fails unless <paramref name="linked"/> holds <paramref name="edge"/> whole - its ends, its kind, its line and its
    /// confidence - naming what the link holds at the edge's place where it does not.
    /// </summary>
    /// <param name="edge">The edge the link must hold.</param>
    /// <param name="linked">The link.</param>
    public static void Held(CodeEdge edge, CodeGraphLinked linked)
        => Must.Hold(linked.Holds(edge), $"The link does not hold {edge}; at its place it holds {AtItsPlace(edge, linked)}.");

    /// <summary>
    /// Fails where <paramref name="linked"/> holds an edge at the place of <paramref name="edge"/> - its ends, its kind and
    /// its line - however sure: a row that says an edge is not made says it of every confidence.
    /// </summary>
    /// <param name="edge">The edge whose place the link must leave empty; its confidence is not read.</param>
    /// <param name="linked">The link.</param>
    public static void NoneAt(CodeEdge edge, CodeGraphLinked linked)
        => Assert.DoesNotContain(CodeConfidences.All, confidence => linked.Holds(edge with { Confidence = confidence }));

    /// <summary>What the link holds at the place of <paramref name="edge"/>, said; none said so.</summary>
    private static string AtItsPlace(CodeEdge edge, CodeGraphLinked linked)
        => string.Join(", ", CodeConfidences.All.Where(confidence => linked.Holds(edge with { Confidence = confidence })).Select(confidence => (edge with { Confidence = confidence }).ToString())) is { Length: > 0 } held ? held : "none";
}
