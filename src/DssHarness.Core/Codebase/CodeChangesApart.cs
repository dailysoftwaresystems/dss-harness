using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase;

/// <summary>
/// Which of what a file's change tells is proved to be its own, where another changed the file too: each has one piece at
/// least that stands apart from all the other made of the file (<see cref="SequenceApart"/>), whatever else the two
/// changed alike or on top of each other.
/// </summary>
/// <remarks>
/// A declaration is held to the other's by its id, wherever in the file each stands, so one that moved is still held to
/// itself: one added is the change's own where the other declares none of its name, one taken out where the other still
/// declares it, and one changed where a piece of it that stands apart was changed among its own lines, a declaration
/// inside it parting them and being no part of them. What of the file no declaration tells is held to the whole of the
/// other's file, line by line.
/// </remarks>
internal static class CodeChangesApart
{
    /// <summary>The ids of the declarations <paramref name="told"/> names that are proved the change's own, and whether what it says of the file itself is.</summary>
    /// <param name="told">What the change tells.</param>
    /// <param name="hunks">Where the file differs (<see cref="CodeLineDiff.Hunks"/>).</param>
    /// <param name="before">The file as it was, for the change and the other alike.</param>
    /// <param name="after">The file as the change made it.</param>
    /// <param name="other">The file as the other made it.</param>
    public static (IReadOnlySet<string> Nodes, bool Own) Of(CodeComparedFile told, IReadOnlyList<CodeLineHunk> hunks, CodeFileRead before, CodeFileRead after, CodeFileRead other)
    {
        var (was, made, others) = (CodebaseGraphChanges.Declared(before.Extract), CodebaseGraphChanges.Declared(after.Extract), CodebaseGraphChanges.Declared(other.Extract));

        return (Nodes(), Own());

        HashSet<string> Nodes()
        {
            if (told.Nodes.Count == 0)
            {
                return [];
            }

            var declares = others.Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
            var (wasHeld, madeHeld, othersHeld) = (new CodeHeldLines(was), new CodeHeldLines(made), new CodeHeldLines(others));

            return
            [
                .. told.Nodes
                    .Where(node => node.Change switch
                    {
                        CodeChanges.Added => !declares.Contains(node.Id),
                        CodeChanges.Removed => declares.Contains(node.Id),
                        _ => SequenceApart.Of(
                            [.. wasHeld.Pieces(node.Id, before.Lines)],
                            [.. madeHeld.Pieces(node.Id, after.Lines)],
                            [.. othersHeld.Pieces(node.Id, other.Lines)],
                            piece => piece.Inner is not null).Any,
                    })
                    .Select(node => node.Id),
            ];
        }

        bool Own()
        {
            if (told.Own is not (CodeChanges.Changed, { } kind))
            {
                return false;
            }

            var apart = SequenceApart.Of(before.Lines, after.Lines, other.Lines);

            return kind != CodeFileChanges.Outside
                ? apart.Any
                : CodeUntoldLines.Any(
                    was,
                    before.Lines,
                    made,
                    after.Lines,
                    [.. hunks.Where(hunk => apart.Holds(hunk.From - 1, hunk.Taken, hunk.Start - 1, hunk.Count))],
                    told.Nodes);
        }
    }
}

/// <summary>One side of a file's change as it was read: its extract, where one was made, and its lines; neither, where it holds no file.</summary>
/// <param name="Extract">What an implementation read of it.</param>
/// <param name="Lines">Its lines.</param>
internal sealed record CodeFileRead(FileExtract? Extract, IReadOnlyList<string> Lines)
{
    /// <summary>No file.</summary>
    public static CodeFileRead None { get; } = new(null, []);
}
