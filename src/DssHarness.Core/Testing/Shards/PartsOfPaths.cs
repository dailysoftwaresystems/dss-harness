namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Which files a runner that chooses them by a part of their paths chooses with another: each whose path, below a
/// directory that holds both, holds the other's whole path below it, whatever its case. Which directory a runner reads
/// them below is its configuration's, so every one that holds both is read: a file is tied to each it may choose, and to
/// some it does not.
/// </summary>
/// <remarks>
/// The paths below each directory are looked for in each other at once, by one automaton of them all (Aho and Corasick's),
/// in a time that grows with their length and no more, however many there are.
/// </remarks>
internal static class PartsOfPaths
{
    /// <summary>Each pair of files of which the first may choose the second with itself, and every pair they lead to.</summary>
    /// <param name="paths">The files' paths, each once, with <c>/</c> between and none before.</param>
    public static IEnumerable<(string Chosen, string With)> Of(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var below = new Dictionary<string, List<(string Path, string Rest)>>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            // Below nothing, and below each directory on its way.
            for (var from = 0; ; from = path.IndexOf('/', from) + 1)
            {
                if (!below.TryGetValue(path[..from], out var held))
                {
                    below[path[..from]] = held = [];
                }

                held.Add((path, path[from..].ToLowerInvariant()));

                if (path.IndexOf('/', from) < 0)
                {
                    break;
                }
            }
        }

        return below.Values.Where(held => held.Count > 1).SelectMany(In);
    }

    /// <summary>The pairs of one directory's files.</summary>
    private static IEnumerable<(string Chosen, string With)> In(IReadOnlyList<(string Path, string Rest)> files)
    {
        var nodes = new List<Node> { new() };

        foreach (var (path, rest) in files)
        {
            var node = nodes[0];

            foreach (var letter in rest)
            {
                if (!node.Next.TryGetValue(letter, out var at))
                {
                    at = nodes.Count;
                    nodes.Add(new Node());
                    node.Next[letter] = at;
                }

                node = nodes[at];
            }

            // Two paths that differ in their case alone choose each other.
            if (node.Ends is { } alike)
            {
                yield return (alike, path);
            }

            node.Ends ??= path;
        }

        var waiting = new Queue<int>(nodes[0].Next.Values);

        while (waiting.TryDequeue(out var at))
        {
            foreach (var (letter, next) in nodes[at].Next)
            {
                var back = nodes[at].Back;

                while (back != 0 && !nodes[back].Next.ContainsKey(letter))
                {
                    back = nodes[back].Back;
                }

                nodes[next].Back = nodes[back].Next.GetValueOrDefault(letter);
                nodes[next].Within = nodes[nodes[next].Back].Ends ?? nodes[nodes[next].Back].Within;
                waiting.Enqueue(next);
            }
        }

        foreach (var (path, rest) in files)
        {
            var at = 0;

            foreach (var letter in rest)
            {
                while (at != 0 && !nodes[at].Next.ContainsKey(letter))
                {
                    at = nodes[at].Back;
                }

                at = nodes[at].Next.GetValueOrDefault(letter);

                // The longest that ends here: every shorter one that does is a part of it, and is told with it.
                if ((nodes[at].Ends == path ? nodes[at].Within : nodes[at].Ends ?? nodes[at].Within) is { } part)
                {
                    yield return (part, path);
                }
            }
        }
    }

    /// <summary>A place in the automaton: what every path that begins alike has been read up to.</summary>
    private sealed class Node
    {
        public Dictionary<char, int> Next { get; } = [];

        /// <summary>Where the longest shorter beginning that ends what was read is; the start where none does.</summary>
        public int Back { get; set; }

        /// <summary>The path that is whole here.</summary>
        public string? Ends { get; set; }

        /// <summary>The longest path that is whole in the end of what was read, and is not all of it.</summary>
        public string? Within { get; set; }
    }
}
