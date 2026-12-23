using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// The root a link of a tree made in memory is told (<see cref="CodeGraphTreeRoot"/>), which every link is: where a row's
/// files hold no import by the machine's absolute path, the tree may stand anywhere, and stands here.
/// </summary>
internal static class TreeRoots
{
    /// <summary>A tree standing at <c>/tree</c>, its paths compared as written.</summary>
    public static CodeGraphTreeRoot Any { get; } = new("/tree", () => StringComparer.Ordinal);
}
