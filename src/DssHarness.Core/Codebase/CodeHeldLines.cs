namespace DssHarness.Core.Codebase;

/// <summary>
/// Which declaration of a file holds each of its lines: the innermost that spans it. The file's lines are gone through
/// once, however its declarations nest.
/// </summary>
internal static class CodeHeldLines
{
    /// <summary>For each line, from 1: the innermost of <paramref name="nodes"/> that spans it, or null where none does.</summary>
    /// <param name="nodes">The file's declarations.</param>
    /// <param name="lines">How many lines the file has.</param>
    /// <param name="begun">Told each declaration in the order they begin, with the innermost around it there; null where none is.</param>
    public static ExtractNode?[] Innermost(IReadOnlyList<ExtractNode> nodes, int lines, Action<ExtractNode, ExtractNode?>? begun = null)
    {
        var innermost = new ExtractNode?[lines + 1];
        var opening = new Queue<ExtractNode>(nodes.OrderBy(node => node.Start).ThenByDescending(node => node.End));
        var open = new Stack<ExtractNode>();

        ExtractNode? Around(int line)
        {
            while (open.Count > 0 && open.Peek().End < line)
            {
                open.Pop();
            }

            return open.Count > 0 ? open.Peek() : null;
        }

        for (var line = 1; line <= lines; line++)
        {
            while (opening.Count > 0 && opening.Peek().Start <= line)
            {
                begun?.Invoke(opening.Peek(), Around(line));
                open.Push(opening.Dequeue());
            }

            innermost[line] = Around(line);
        }

        return innermost;
    }

    /// <summary>
    /// What each of <paramref name="nodes"/> holds itself, by its id and in order: each line of its own, and each
    /// declaration inside it, by its id alone, where that begins. Nothing of one that holds no line of its own and no
    /// declaration; a name declared more than once in the file holds what each of them does.
    /// </summary>
    /// <param name="nodes">The file's declarations.</param>
    /// <param name="lines">Its lines.</param>
    public static ILookup<string, CodeHeldPiece> Own(IReadOnlyList<ExtractNode> nodes, IReadOnlyList<string> lines)
    {
        var begun = new Queue<(ExtractNode Node, ExtractNode? Around)>();
        var innermost = Innermost(nodes, lines.Count, (node, around) => begun.Enqueue((node, around)));
        var held = new List<(ExtractNode By, CodeHeldPiece Piece)>();

        for (var line = 1; line <= lines.Count; line++)
        {
            while (begun.TryPeek(out var next) && next.Node.Start <= line)
            {
                if (begun.Dequeue().Around is { } around)
                {
                    held.Add((around, new CodeHeldPiece(null, next.Node.Id)));
                }
            }

            if (innermost[line] is { } node)
            {
                held.Add((node, new CodeHeldPiece(lines[line - 1], null)));
            }
        }

        return held.ToLookup(one => one.By.Id.Whole(), one => one.Piece, StringComparer.Ordinal);
    }
}

/// <summary>One piece of what a declaration holds itself: a line of its own, or a declaration inside it.</summary>
/// <param name="Line">The line's text; null for a declaration.</param>
/// <param name="Inner">The declaration's id; null for a line.</param>
internal readonly record struct CodeHeldPiece(string? Line, QualifiedName? Inner);
