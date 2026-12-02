using DssHarness.Core.Yaml;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the nodes of a YAML file as written mean (<see cref="YamlWritten"/>): what an alias names, the keys a mapping
/// writes and the mappings it merges. The one reading of them, of the file's keys and of its references alike.
/// </summary>
internal static class YamlNodes
{
    /// <summary>The name a merge key merges by where it merges a mapping written in its own place.</summary>
    public const string MergeKey = "<<";

    /// <summary>What <paramref name="node"/> is: an alias's node, or itself; null for an alias that names nothing.</summary>
    public static YamlWritten? Resolve(YamlWritten? node) => node?.Kind == YamlWrittenKind.Alias ? node.Target : node;

    /// <summary>Whether <paramref name="key"/> is a merge key: a plain <c>&lt;&lt;</c>, never a quoted one.</summary>
    public static bool IsMerge(YamlWritten key) => key is { Kind: YamlWrittenKind.Scalar, Plain: true, Value: MergeKey };

    /// <summary>The keys <paramref name="node"/>, a mapping, writes itself, each with its value, in the order written: each a scalar, a merge key never. A node of another kind writes none.</summary>
    public static IEnumerable<(YamlWritten Key, YamlWritten Value)> Entries(YamlWritten node)
    {
        for (var at = 0; node.Kind == YamlWrittenKind.Mapping && at + 1 < node.Children.Count; at += 2)
        {
            if (node.Children[at] is { Kind: YamlWrittenKind.Scalar, Value: not null } key && !IsMerge(key))
            {
                yield return (key, node.Children[at + 1]);
            }
        }
    }

    /// <summary>
    /// What <paramref name="node"/> merges, each once, in the order written, with the name it is merged by - an alias's
    /// anchor's, else <see cref="MergeKey"/> - and the node it is merged on: a mapping, what each of its merge keys holds;
    /// and a list, each mapping in it. A merge key holds a mapping, by itself or as an alias, or a list: one written there
    /// is each mapping in it, and one an alias names is itself, so what is in it is merged from it once, however many
    /// mappings merge it. A list in a list is never merged. The one rule of what a merge merges.
    /// </summary>
    public static IEnumerable<(YamlWritten Merged, string Name, YamlWritten At)> MergesOf(YamlWritten node)
    {
        IEnumerable<(YamlWritten Merged, string Name, YamlWritten At)> merges = node.Kind switch
        {
            YamlWrittenKind.Sequence => node.Children.Select(item => Merge(item, item)).Where(merge => merge.Merged.Kind == YamlWrittenKind.Mapping),
            YamlWrittenKind.Mapping => Enumerable.Range(0, node.Children.Count / 2)
                .Select(pair => (Key: node.Children[2 * pair], Value: node.Children[(2 * pair) + 1]))
                .Where(pair => IsMerge(pair.Key))
                .SelectMany(pair => pair.Value.Kind == YamlWrittenKind.Sequence ? MergesOf(pair.Value) : [Merge(pair.Value, pair.Key)])
                .Where(merge => merge.Merged.Kind is YamlWrittenKind.Mapping or YamlWrittenKind.Sequence),
            _ => [],
        };

        return merges.DistinctBy(merge => merge.Merged);

        // An alias that names nothing is merged as itself, which is neither a mapping nor a list.
        static (YamlWritten Merged, string Name, YamlWritten At) Merge(YamlWritten value, YamlWritten at)
            => value.Kind == YamlWrittenKind.Alias ? (value.Target ?? value, value.Value!, value) : (value, MergeKey, at);
    }
}

/// <summary>
/// The keys of one YAML file's mappings, those their merges give them among them: each mapping, and each list merged by an
/// alias, is looked in once for a name, however many merge it and however often it is asked for.
/// </summary>
internal sealed class YamlMembers
{
    /// <summary>What each mapping, and each list one merges, was found to have under each name asked of it, or of one that merges it.</summary>
    private readonly Dictionary<(YamlWritten Node, string Name), (YamlWritten Key, YamlWritten Value)?> _found = [];

    /// <summary>
    /// The key <paramref name="name"/> of <paramref name="mapping"/> with its value: the first the mapping writes itself,
    /// else the first of what it merges (<see cref="YamlNodes.MergesOf"/>), in order, theirs in turn, on a stack of its own
    /// - an alias names only what is whole before it, so none comes round to itself; <see langword="null"/> where none
    /// holds it.
    /// </summary>
    /// <param name="mapping">The mapping.</param>
    /// <param name="name">The key's name.</param>
    public (YamlWritten Key, YamlWritten Value)? Find(YamlWritten mapping, string name)
    {
        var pending = new Stack<YamlWritten>([mapping]);

        while (pending.TryPeek(out var looked))
        {
            if (_found.ContainsKey((looked, name)))
            {
                pending.Pop();
                continue;
            }

            (YamlWritten Key, YamlWritten Value)? own = null;

            foreach (var entry in YamlNodes.Entries(looked))
            {
                if (entry.Key.Value == name)
                {
                    own = entry;
                    break;
                }
            }

            var merged = own is null ? YamlNodes.MergesOf(looked).Select(merge => merge.Merged).ToList() : [];
            var waiting = merged.Where(other => !_found.ContainsKey((other, name))).ToList();

            // Found once each it merges is.
            waiting.ForEach(pending.Push);

            if (waiting.Count == 0)
            {
                _found[(looked, name)] = own ?? merged.Select(other => _found[(other, name)]).FirstOrDefault(there => there is not null);
            }
        }

        return _found[(mapping, name)];
    }
}
