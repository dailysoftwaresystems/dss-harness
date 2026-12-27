using DssHarness.Core.FileSystem;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a unit's instances of templates come to (<see cref="ClangInstance"/>), each thing they come to once: those that call each other in a ring are one, and so are
/// all that run the same of the tree's code and lead to the same, whatever they are of, for nothing a change reaches through the one is not reached through the other; one that
/// runs nothing itself and leads to one is that one. So what is said grows with what differs, and not with how many types a library's templates are given.
/// </summary>
internal sealed class ClangInstances
{
    private readonly Set?[] _of;
    private readonly Dictionary<string, Set> _sets = new(StringComparer.Ordinal);

    /// <summary>What each of <paramref name="instances"/> that <paramref name="used"/> lead to comes to.</summary>
    /// <param name="instances">The unit's, each leading to others by their places among them.</param>
    /// <param name="used">Those the unit's places use, by their places among them.</param>
    /// <param name="runs">What one runs itself of the tree's code: each node, and how.</param>
    internal ClangInstances(IReadOnlyList<ClangInstance> instances, IEnumerable<int> used, Func<ClangInstance, IEnumerable<(string Node, string Kind)>> runs)
    {
        _of = new Set?[instances.Count];

        // Each ring after all it leads to.
        foreach (var ring in Components.Of(used, at => instances[at].Next))
        {
            Work.Step();
            var next = ring.SelectMany(at => instances[at].Next).Select(to => _of[to]).OfType<Set>().Distinct().OrderBy(set => set.Digest, StringComparer.Ordinal).ToList();
            var own = ring.SelectMany(at => runs(instances[at])).Distinct().OrderBy(run => run.Node, StringComparer.Ordinal).ThenBy(run => run.Kind, StringComparer.Ordinal).ToList();
            var open = ring.SelectMany(at => instances[at].Open).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var shown = ring.Select(at => Brief(instances[at].Shown)).OrderBy(name => name.Length).ThenBy(name => name, StringComparer.Ordinal).First();

            if (own.Count == 0 && open.Count == 0 && next.Count < 2)
            {
                foreach (var at in ring)
                {
                    _of[at] = next.FirstOrDefault();
                }

                continue;
            }

            var digest = FileContentHash.HalfOf(FileContentHash.OfText(string.Join('\n', [.. own.Select(run => $"{run.Kind} {run.Node}"), string.Empty, .. next.Select(set => set.Digest), string.Empty, .. open])));

            if (!_sets.TryGetValue(digest, out var one))
            {
                one = _sets[digest] = new Set(digest, own, next, open) { Shown = shown };
            }
            else if (shown.Length < one.Shown.Length || (shown.Length == one.Shown.Length && string.CompareOrdinal(shown, one.Shown) < 0))
            {
                one.Shown = shown;
            }

            foreach (var at in ring)
            {
                _of[at] = one;
            }
        }
    }

    /// <summary>Each of them, once.</summary>
    internal IReadOnlyCollection<Set> All => _sets.Values;

    /// <summary>What the instance at <paramref name="at"/>, one that is used, comes to; none where that is nothing of the tree's.</summary>
    internal Set? Of(int at) => _of[at];

    /// <summary>The name <paramref name="shown"/> with what its arguments are given left out: <c>same&lt;std::vector&lt;...&gt;, int&gt;</c>.</summary>
    internal static string Brief(string shown)
    {
        var text = new System.Text.StringBuilder(shown.Length);
        var depth = 0;

        for (var at = 0; at < shown.Length; at++)
        {
            var ch = shown[at];
            var isOperator = ch is '<' or '>' && text.Length > 0 && (text[^1] is 'r' or '<' or '>' or '-' or '=') && Named(text);

            if (ch == '<' && !isOperator && ++depth == 2)
            {
                _ = text.Append("<...>");
            }

            if (depth < 2)
            {
                _ = text.Append(ch);
            }

            if (ch == '>' && !isOperator && depth > 0)
            {
                depth--;
            }
        }

        return text.ToString();

        static bool Named(System.Text.StringBuilder text)
        {
            var end = text.Length;

            while (end > 0 && text[end - 1] is '<' or '>' or '-' or '=')
            {
                end--;
            }

            return end >= 8 && text.ToString(end - 8, 8) == "operator";
        }
    }

    /// <summary>What instances come to that come to the same.</summary>
    /// <param name="digest">What tells it from every other: of what it runs, leads to and leaves open.</param>
    /// <param name="runs">What it runs of the tree's code: each node, and how.</param>
    /// <param name="next">What it leads to.</param>
    /// <param name="open">The names it means that nothing says which are.</param>
    internal sealed class Set(string digest, IReadOnlyList<(string Node, string Kind)> runs, IReadOnlyList<Set> next, IReadOnlyList<string> open)
    {
        internal string Digest { get; } = digest;

        internal IReadOnlyList<(string Node, string Kind)> Runs { get; } = runs;

        internal IReadOnlyList<Set> Next { get; } = next;

        internal IReadOnlyList<string> Open { get; } = open;

        /// <summary>The shortest name of the instances it is of.</summary>
        internal required string Shown { get; set; }

        /// <summary>Its node's id, once made.</summary>
        internal string? Id { get; set; }
    }
}
