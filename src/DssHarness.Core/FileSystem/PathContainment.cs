namespace DssHarness.Core.FileSystem;

/// <summary>Decides whether one path lies beneath another, or is the same path.</summary>
public static class PathContainment
{
    /// <summary>
    /// Whether <paramref name="candidate"/> lies strictly beneath <paramref name="root"/>.
    /// </summary>
    /// <remarks>
    /// Both paths are fully resolved first, so <c>..</c> segments cannot escape, and a
    /// separator is required at the boundary: a bare prefix test would also accept a
    /// sibling whose name merely starts with the same characters. A root is not beneath
    /// itself. This exists to guard a recursive delete, so every doubtful case answers no.
    /// </remarks>
    /// <param name="root">Directory the candidate must be inside.</param>
    /// <param name="candidate">Path being checked.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool IsStrictlyInside(string root, string candidate, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);

        return IsBelow(Whole(root), Whole(candidate), comparison);
    }

    /// <summary>
    /// <see cref="IsStrictlyInside"/> of two paths that are whole already, with no separator after their last name: by what
    /// they say alone, so nothing is asked of where they are.
    /// </summary>
    /// <param name="root">Directory the candidate must be inside, whole.</param>
    /// <param name="candidate">Path being checked, whole.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    internal static bool IsBelow(string root, string candidate, StringComparison comparison)
    {
        if (candidate.Length <= root.Length
            || !candidate.StartsWith(root, comparison))
        {
            return false;
        }

        // A filesystem root such as "C:\" or "/" keeps its separator after trimming, so
        // there the boundary is already the last character of the root itself.
        return IsSeparator(root[^1]) || IsSeparator(candidate[root.Length]);
    }

    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> name the same path, once each is resolved.</summary>
    /// <remarks>
    /// Compared as spelled, links not followed: a caller comparing with a path git resolved resolves its own first.
    /// </remarks>
    /// <param name="left">One path.</param>
    /// <param name="right">The other.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool AreSame(string left, string right, StringComparison comparison)
        => string.Equals(Whole(left), Whole(right), comparison);

    /// <summary>Whether <paramref name="candidate"/> is <paramref name="root"/> itself or lies beneath it.</summary>
    /// <param name="root">The directory.</param>
    /// <param name="candidate">Path being checked.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool IsInsideOrSame(string root, string candidate, StringComparison comparison)
        => AreSame(root, candidate, comparison) || IsStrictlyInside(root, candidate, comparison);

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsSeparator(char character)
        => character == Path.DirectorySeparatorChar || character == Path.AltDirectorySeparatorChar;
}
