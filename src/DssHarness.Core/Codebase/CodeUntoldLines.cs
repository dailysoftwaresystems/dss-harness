namespace DssHarness.Core.Codebase;

/// <summary>
/// Whether a file's change holds a line no declaration it tells holds. A change is told by its declarations
/// (<see cref="CodebaseGraphChanges.Compared"/>), and lines of a file belong to none - an import, a comment above a
/// declaration, a statement of the file's own where nothing stands for the file's top - or to one that moved as it was,
/// which is told as no change: neither may pass for a file that changed nothing else.
/// </summary>
/// <remarks>
/// A changed line is held by each declaration whose own lines it is, by the one rule of who holds a line
/// (<see cref="CodeHeldLines"/>) that told the declarations: one added or changed holds a line that is new, one changed or
/// taken out a line that was taken out. A blank line outside every declaration counts only where the run of blank lines it
/// is in stands apart from each declaration and from the file's ends, for one beside a declaration is how declarations are
/// set apart. Each side's lines are gone through once, and each told declaration's own lines once: work linear in them.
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
        var holding = new CodeHeldLines(nodes);

        // Where each declaration's span, and each told one's own lines, begin and end: one count each, summed once.
        var (spans, tells) = (new int[lines.Count + 2], new int[lines.Count + 2]);

        foreach (var node in nodes)
        {
            var (start, end) = (Math.Max(node.Start, 1), Math.Min(node.End, lines.Count));

            if (start > end)
            {
                continue;
            }

            spans[start]++;
            spans[end + 1]--;

            if (told.Contains(node.Id.Whole()))
            {
                foreach (var (first, last) in holding.Of(node).Runs(start, end))
                {
                    tells[first]++;
                    tells[last + 1]--;
                }
            }
        }

        var (inside, held) = (new bool[lines.Count + 2], new bool[lines.Count + 1]);

        for (int line = 1, spanned = 0, telling = 0; line <= lines.Count; line++)
        {
            spanned += spans[line];
            telling += tells[line];
            inside[line] = spanned > 0;
            held[line] = telling > 0;
        }

        for (var line = 1; line <= lines.Count; line++)
        {
            if (inside[line] || !string.IsNullOrWhiteSpace(lines[line - 1]))
            {
                continue;
            }

            // The whole run of blank lines from here, each outside every declaration, is judged once.
            var end = line;

            while (end < lines.Count && !inside[end + 1] && string.IsNullOrWhiteSpace(lines[end]))
            {
                end++;
            }

            var beside = line == 1 || end == lines.Count || inside[line - 1] || inside[end + 1];
            Array.Fill(held, beside, line, end - line + 1);
            line = end;
        }

        return held;
    }
}
