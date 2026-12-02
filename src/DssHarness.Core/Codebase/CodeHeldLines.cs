namespace DssHarness.Core.Codebase;

/// <summary>
/// What is inside what among one file's declarations, and so which lines each holds itself: the one rule of who holds a
/// line, which a change is told by (<see cref="CodebaseGraphChanges.Compared"/>), a changed line no told declaration holds
/// is found by (<see cref="CodeUntoldLines"/>), what of a declaration two changes made stands apart is read by
/// (<see cref="CodeChangesApart"/>), and a step's read or write meets its declarations by (<c>CodebaseWorkingSet.Met</c>).
/// </summary>
/// <remarks>
/// A declaration is inside the one its file nests it in (<see cref="ExtractNode.Parent"/>), else the type whose scope it is
/// declared in, as what a Vue component's script declares is; a namespace, which is none of them, holds none. All that is
/// declared beside what stands for the file's top (<see cref="ExtractNode.Top"/>) is inside that, but another top. A
/// declaration's own lines are its span less the spans of what is inside it (<see cref="CodeOwnLines"/>), so a line inside
/// one that is not inside it is its own too: a change there is told by both. What is inside what is read once for the
/// file's declarations, and each declaration's own lines are made once for the one it is: work linear in them.
/// </remarks>
internal sealed class CodeHeldLines
{
    private readonly HashSet<QualifiedName> _declared;
    private readonly ILookup<QualifiedName, QualifiedName> _types;
    private readonly ILookup<QualifiedName?, ExtractNode> _held;
    private readonly ILookup<string, ExtractNode> _named;
    private readonly Dictionary<(QualifiedName? In, bool Top), CodeOwnLines> _made = [];

    /// <summary>What is inside what among <paramref name="nodes"/>.</summary>
    /// <param name="nodes">The file's declarations (<see cref="CodebaseGraphChanges.Declared"/>).</param>
    public CodeHeldLines(IReadOnlyList<ExtractNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        _declared = [.. nodes.Select(node => node.Id)];
        _types = nodes.Where(node => node.Kind == CodeNodeKinds.Type).ToLookup(node => node.Qualified, node => node.Id);
        _held = nodes.ToLookup(Holder);
        _named = nodes.ToLookup(node => node.Id.Whole(), StringComparer.Ordinal);
    }

    /// <summary>The own lines of <paramref name="node"/>: its span less the spans of what is inside it.</summary>
    /// <param name="node">One of the file's declarations.</param>
    public CodeOwnLines Of(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        var inside = Inside(node);
        return _made.TryGetValue(inside, out var own) ? own : _made[inside] = new CodeOwnLines(Within(inside).Select(one => (one.Start, one.End)));
    }

    /// <summary>
    /// What each declaration of the id <paramref name="id"/> holds itself, in order: each line of its own, and each
    /// declaration inside it, by its id alone, where that begins within it. Nothing of one that holds no line of its own
    /// and no declaration; a name declared more than once in the file holds what each of them does, in their order.
    /// </summary>
    /// <param name="id">The declaration's id, whole.</param>
    /// <param name="lines">The file's lines.</param>
    public IEnumerable<CodeHeldPiece> Pieces(string id, IReadOnlyList<string> lines)
    {
        foreach (var node in _named[id].OrderBy(node => node.Start))
        {
            var end = Math.Min(node.End, lines.Count);

            // What is inside it where it begins within its span, the outer of two that begin on one line first.
            var begins = new Queue<ExtractNode>(Within(Inside(node)).Where(one => one.Start >= node.Start && one.Start <= end).OrderBy(one => one.Start).ThenByDescending(one => one.End));

            foreach (var (first, last) in Of(node).Runs(node.Start, end))
            {
                for (var line = first; line <= last; line++)
                {
                    while (begins.TryPeek(out var next) && next.Start <= line)
                    {
                        yield return new CodeHeldPiece(null, begins.Dequeue().Id);
                    }

                    yield return new CodeHeldPiece(lines[line - 1], null);
                }
            }

            while (begins.TryDequeue(out var rest))
            {
                yield return new CodeHeldPiece(null, rest.Id);
            }
        }
    }

    /// <summary>What <paramref name="node"/>'s own lines are made less: the declarations it holds, or, of a file's top, those beside it.</summary>
    private (QualifiedName? In, bool Top) Inside(ExtractNode node) => node.Top ? (Holder(node), true) : (node.Id, false);

    /// <summary>The declarations <paramref name="inside"/> names: those held by it, less every top where it is a top's.</summary>
    private IEnumerable<ExtractNode> Within((QualifiedName? In, bool Top) inside) => _held[inside.In].Where(one => !(inside.Top && one.Top));

    /// <summary>What <paramref name="node"/> is inside: the declaration its file nests it in, else the type its scope names but itself; none of a namespace, nor at the top.</summary>
    private QualifiedName? Holder(ExtractNode node)
        => node.Parent is { } parent ? _declared.Contains(parent) ? parent : null
            : node.Scope is { } scope ? _types[scope].FirstOrDefault(type => type != node.Id)
            : null;
}

/// <summary>One piece of what a declaration holds itself: a line of its own, or a declaration inside it.</summary>
/// <param name="Line">The line's text; null for a declaration.</param>
/// <param name="Inner">The declaration's id; null for a line.</param>
internal readonly record struct CodeHeldPiece(string? Line, QualifiedName? Inner);
