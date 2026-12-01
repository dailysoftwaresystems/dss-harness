namespace DssHarness.Core.Codebase;

/// <summary>
/// Whether a file's change holds a line no declaration it tells holds. A change is told by its declarations
/// (<see cref="CodebaseGraphChanges.Compared"/>), and lines of a file belong to none - an import, a comment above a
/// declaration, a statement of the file's own - or to one that moved as it was, which is told as no change: neither may
/// pass for a file that changed nothing else.
/// </summary>
/// <remarks>
/// A changed line is held by the innermost declaration that spans it: one added or changed holds a line that is new, one
/// changed or taken out a line that was taken out. A blank line outside every declaration counts only where the run of
/// blank lines it is in stands apart from each declaration and from the file's ends, for one beside a declaration is how
/// declarations are set apart. Each side's lines are gone through once, whatever the declarations nest.
/// </remarks>
internal static class CodeUntoldLines
{
    /// <summary>Whether any line of <paramref name="hunks"/> is held by no declaration of <paramref name="told"/>.</summary>
    /// <param name="before">The declarations of the file as it was.</param>
    /// <param name="beforeLines">Its lines as it was.</param>
    /// <param name="after">The declarations of the file as it was made.</param>
    /// <param name="afterLines">Its lines as it was made.</param>
    /// <param name="hunks">Where the two differ (<see cref="CodeLineDiff.Hunks"/>).</param>
    /// <param name="told">The declarations the change tells.</param>
    public static bool Any(
        IReadOnlyList<ExtractNode> before,
        IReadOnlyList<string> beforeLines,
        IReadOnlyList<ExtractNode> after,
        IReadOnlyList<string> afterLines,
        IReadOnlyList<CodeLineHunk> hunks,
        IReadOnlyList<CodeChangedNode> told)
    {
        if (hunks.Count == 0)
        {
            return false;
        }

        var now = Held(after, afterLines, [.. told.Where(node => node.Change != CodeChanges.Removed).Select(node => node.Id)]);
        var then = Held(before, beforeLines, [.. told.Where(node => node.Change != CodeChanges.Added).Select(node => node.Id)]);

        return hunks.Any(hunk => Enumerable.Range(hunk.Start, hunk.Count).Any(line => !now[line]) || Enumerable.Range(hunk.From, hunk.Taken).Any(line => !then[line]));
    }

    /// <summary>For each line of one side, from 1: whether it counts as told, held by a declaration of <paramref name="told"/> or blank beside one.</summary>
    private static bool[] Held(IReadOnlyList<ExtractNode> nodes, IReadOnlyList<string> lines, HashSet<string> told)
    {
        var telling = new HashSet<ExtractNode>(nodes.Where(node => told.Contains(node.Id.Whole())), ReferenceEqualityComparer.Instance);
        var innermost = Innermost(nodes, lines.Count);
        var held = new bool[lines.Count + 1];

        for (var line = 1; line <= lines.Count; line++)
        {
            if (innermost[line] is { } node)
            {
                held[line] = telling.Contains(node);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(lines[line - 1]))
            {
                continue;
            }

            // The whole run of blank lines from here, each outside every declaration, is judged once.
            var end = line;

            while (end < lines.Count && innermost[end + 1] is null && string.IsNullOrWhiteSpace(lines[end]))
            {
                end++;
            }

            var beside = line == 1 || end == lines.Count || innermost[line - 1] is not null || innermost[end + 1] is not null;
            Array.Fill(held, beside, line, end - line + 1);
            line = end;
        }

        return held;
    }

    /// <summary>
    /// For each line of one side, from 1: the innermost of <paramref name="nodes"/> that spans it, or null where none does.
    /// </summary>
    private static ExtractNode?[] Innermost(IReadOnlyList<ExtractNode> nodes, int lines)
    {
        var innermost = new ExtractNode?[lines + 1];
        var opening = new Queue<ExtractNode>(nodes.OrderBy(node => node.Start).ThenByDescending(node => node.End));
        var open = new Stack<ExtractNode>();

        for (var line = 1; line <= lines; line++)
        {
            while (opening.Count > 0 && opening.Peek().Start <= line)
            {
                open.Push(opening.Dequeue());
            }

            while (open.Count > 0 && open.Peek().End < line)
            {
                open.Pop();
            }

            innermost[line] = open.Count > 0 ? open.Peek() : null;
        }

        return innermost;
    }
}
