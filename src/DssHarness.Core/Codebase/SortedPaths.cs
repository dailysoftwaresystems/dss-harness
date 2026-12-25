using System.Collections.Immutable;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A tree's paths - relative, with forward separators - held in ordinal order, and what lies beneath a path found as one
/// range of them: '/' sorts just before '0', so the paths beneath a path are those from it with '/' after it up to, and
/// not including, it with '0' after it, which is a name of its own. A sync by paths finds what it takes from the paths it
/// was given (<see cref="Taken"/>), and the sync log what a sync that took a path owes no more
/// (<see cref="CodeGraphSyncLine.OwedOf"/>), each by that range alone, never a look at any other path.
/// </summary>
internal static class SortedPaths
{
    /// <summary>No path, in ordinal order.</summary>
    public static ImmutableSortedSet<string> None { get; } = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    /// <summary><paramref name="paths"/> in ordinal order, made once.</summary>
    /// <param name="paths">The paths.</param>
    public static ImmutableSortedSet<string> Of(IEnumerable<string> paths) => ImmutableSortedSet.CreateRange(StringComparer.Ordinal, paths);

    /// <summary>
    /// Each path of <paramref name="paths"/> beneath <paramref name="path"/>, in order, a step each (<see cref="Work.Step"/>):
    /// the first found by one look in the set, the rest read on from it while they lie beneath, so it costs what lies beneath
    /// the path and nothing of the rest.
    /// </summary>
    /// <param name="paths">The paths, in ordinal order.</param>
    /// <param name="path">The path.</param>
    public static IEnumerable<string> Beneath(ImmutableSortedSet<string> paths, string path)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(path);

        if (!ReferenceEquals(paths.KeyComparer, StringComparer.Ordinal))
        {
            throw new ArgumentException("the paths are held in ordinal order, or no range of them is what lies beneath a path", nameof(paths));
        }

        return Range(paths, path + "/", path + "0");
    }

    /// <summary>
    /// <paramref name="asked"/>, each path taken whole: itself where it names a path of <paramref name="listed"/> - what git
    /// lists of the paths asked - or of <paramref name="kept"/> - what the tree keeps - and every path beneath it either
    /// holds, in order, those <paramref name="kept"/> holds and git lists none of among them: a directory moved or deleted
    /// whole, and one a file of its name replaced. One that names nothing, at it or beneath it, stays, as a file gone. A path
    /// asked that lies beneath another asked is taken with it: what lies beneath both is looked at once. Each path asked is a
    /// step, and each path beneath one asked one for each set that holds it; the rest of either set is never looked at.
    /// </summary>
    /// <param name="asked">The paths asked, each once.</param>
    /// <param name="listed">What git lists of them, in ordinal order.</param>
    /// <param name="kept">What the tree keeps, in ordinal order.</param>
    public static List<string> Taken(IReadOnlyList<string> asked, ImmutableSortedSet<string> listed, ImmutableSortedSet<string> kept)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(kept);

        var nested = Nested(asked);
        var taken = new List<string>();
        var given = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in asked)
        {
            Work.Step();
            var names = listed.Contains(path) || kept.Contains(path);

            // What lies beneath it lies beneath the path asked it lies beneath, and is taken with that one: it is asked
            // only whether anything does, so a path that names nothing anywhere stays.
            if (nested.Contains(path))
            {
                if ((names || !(Beneath(listed, path).Any() || Beneath(kept, path).Any())) && given.Add(path))
                {
                    taken.Add(path);
                }

                continue;
            }

            List<string> beneath = [.. Merged(Beneath(listed, path), Beneath(kept, path))];

            foreach (var each in names || beneath.Count == 0 ? [path, .. beneath] : beneath)
            {
                if (given.Add(each))
                {
                    taken.Add(each);
                }
            }
        }

        return taken;
    }

    /// <summary>
    /// The paths of <paramref name="asked"/> that lie beneath another of them, found in one pass over them in order, a step
    /// each. The paths a path lies beneath come before it, each still open - its range not yet passed - and one passed never
    /// opens again. Every open path begins with the one open below it, so the path met begins with each: it lies beneath
    /// the last open where '/' follows that one in it, and otherwise exactly where the last open lies beneath another, the
    /// two agreeing on every character up to it. A name that only extends the last open one's - <c>src/App.Tests</c> after
    /// <c>src/App</c>, which sorts between it and what lies beneath it - is told so by what that one was told, never by
    /// looking past it, and never by closing it: a path beneath <c>src/App</c> met later still finds it open.
    /// </summary>
    /// <param name="asked">The paths, each once.</param>
    private static HashSet<string> Nested(IReadOnlyList<string> asked)
    {
        var nested = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<(string Path, string Past, bool Beneath)>();

        foreach (var path in asked.Order(StringComparer.Ordinal))
        {
            Work.Step();

            while (open.TryPeek(out var above) && string.CompareOrdinal(path, above.Past) >= 0)
            {
                open.Pop();
            }

            var beneath = open.TryPeek(out var last)
                && (last.Beneath || (path.Length > last.Path.Length && path[last.Path.Length] == '/'));

            if (beneath)
            {
                nested.Add(path);
            }

            open.Push((path, path + "0", beneath));
        }

        return nested;
    }

    /// <summary>The paths of <paramref name="paths"/> from <paramref name="from"/> up to, not including, <paramref name="past"/>, a step each.</summary>
    private static IEnumerable<string> Range(ImmutableSortedSet<string> paths, string from, string past)
    {
        var at = paths.IndexOf(from);

        for (at = at < 0 ? ~at : at; at < paths.Count && string.CompareOrdinal(paths[at], past) < 0; at++)
        {
            Work.Step();
            yield return paths[at];
        }
    }

    /// <summary><paramref name="one"/> and <paramref name="other"/>, each in ordinal order, as one sequence in that order, a path both hold once.</summary>
    private static IEnumerable<string> Merged(IEnumerable<string> one, IEnumerable<string> other)
    {
        using var left = one.GetEnumerator();
        using var right = other.GetEnumerator();
        var hasLeft = left.MoveNext();
        var hasRight = right.MoveNext();

        while (hasLeft || hasRight)
        {
            var order = !hasRight ? -1 : !hasLeft ? 1 : string.CompareOrdinal(left.Current, right.Current);

            yield return order <= 0 ? left.Current : right.Current;
            hasLeft = order <= 0 ? left.MoveNext() : hasLeft;
            hasRight = order >= 0 ? right.MoveNext() : hasRight;
        }
    }
}
