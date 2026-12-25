using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How one instance of a step is named among a run's instances: the step's name, and each group's around it, with
/// what tells the instances apart - a <c>repeat</c>'s iteration (<c>#</c>, from 1), a <c>forEach</c>'s item
/// (<c>[</c>n<c>]</c>, from 0) and a step's visits (<c>+</c>, from 2) - in one path from the run's root.
/// </summary>
/// <remarks>
/// <para>
/// <c>rounds#2.items[2].fix#3.review.correctness</c> is the <c>correctness</c> step of the <c>review</c> block, in
/// the third iteration of <c>fix</c>, of the third item of <c>items</c>, in the second iteration of
/// <c>rounds</c>. A visit is written only from the second, so every id of a step the run was never sent back to is
/// what it would be without visits. It is what a person, a prompt and <c>--json</c> read of an instance, and the id itself
/// in a run an earlier release began; a run this build begins names the instance by a key, made of the same marks
/// (<see cref="FlowInstanceTree"/>). Deterministic, so a step's directory is named with nothing stored, one length however
/// deep: by the key, and, of an instance spelt, by a digest of its spelling (<see cref="OrchestratorLayout.StepDirectoryName"/>),
/// the spelling whole in the step's record; a release up to 0.7.2 named the directory by the spelling itself, an item's
/// brackets written <c>@</c> - <c>rounds#2.items@2.fix#3.review.correctness</c> (<see cref="DirectoryOf"/>) - and what it
/// kept is read there.
/// </para>
/// <para>
/// A segment carries at most two marks, in one order: its visit first, then the iteration or the item that visit
/// holds, outer to inner - a <c>repeat</c> run again is <c>rounds+2#1</c>, a <c>forEach</c> expanded anew
/// <c>items+2[0]</c> (<c>items+2@0</c> on disk). The other order (<c>rounds#1+2</c>) is refused naming the right one,
/// and a mark written twice (<c>+2+3</c>, <c>#1#2</c>), or an iteration beside an item, is refused.
/// </para>
/// <para>
/// Pure text rules, nothing more: the scheduler that counts the iterations, items and visits is its own, and this
/// class only owns how one of its instances is spelt - and that a key is no spelling (<see cref="IsKey"/>). A segment's
/// name is spelt as a step's is (<see cref="FlowScope.IsWellFormedName"/>) and each count as an index is
/// (<see cref="WorkflowExpressions.WholeNumber"/>), each rule written once. What a spelling says of an instance's place
/// among the others - its scope, its visit, its item, its order - is answered by the one owner of those questions, the
/// run's instances as a tree of links (<see cref="FlowInstanceTree"/>), which reads a spelt id segment by segment.
/// </para>
/// </remarks>
public static class FlowInstanceId
{
    /// <summary>Whether <paramref name="id"/> is an instance id as this class spells one.</summary>
    /// <param name="id">An id, as written in a run's records.</param>
    public static bool IsWellFormed(string id) => Problem(id) is null;

    /// <summary>
    /// Whether <paramref name="id"/> names an instance in a form a run's records name one: a key, as a run this build
    /// begins names it (<see cref="IsKey"/>), or a spelling, as an earlier release's did (<see cref="IsWellFormed"/>).
    /// Which of the run's instances it names, if any, is the run's instances' to say (<see cref="FlowInstanceTree.Reads"/>).
    /// </summary>
    /// <param name="id">An id, as written in a run's records.</param>
    public static bool IsId(string id) => IdProblem(id) is null;

    /// <summary>Why <paramref name="id"/> names an instance in neither form a run's records name one (<see cref="IsId"/>); null where it names one in either.</summary>
    /// <param name="id">An id, as written in a run's records or given to a command.</param>
    public static string? IdProblem(string id) => IsKey(id) ? null : Problem(id);

    /// <summary>
    /// Why <paramref name="id"/> is not an instance id, or <see langword="null"/> where it is: a segment is not a
    /// step's name, an iteration, item or visit is written where nothing takes it or counted from nowhere, or a
    /// segment's marks are written twice or with the visit after what it holds.
    /// </summary>
    /// <param name="id">An id, as written in a run's records.</param>
    public static string? Problem(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return "an id is a step's name, with the groups around it";
        }

        if (id.StartsWith('.') || id.EndsWith('.') || id.Contains(".."))
        {
            return "an id is step names joined by '.', each once";
        }

        foreach (var segment in id.Split('.'))
        {
            if (SegmentProblem(segment) is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    /// <summary>
    /// Why one segment is not a step's name with the marks it may carry - a visit, then an iteration or an item - or
    /// <see langword="null"/> where it is.
    /// </summary>
    private static string? SegmentProblem(string segment)
    {
        var shape = $"'{segment}': a segment of an id is a step's name, then at most a visit (+n) and an iteration (#n) or an item ([n]), in that order";
        var first = segment.IndexOfAny(Marks);
        var name = first < 0 ? segment : segment[..first];

        if (!FlowScope.IsWellFormedName(name))
        {
            return shape;
        }

        var marks = new List<(char Mark, string Written)>();

        for (var at = first; at >= 0 && at < segment.Length;)
        {
            var mark = segment[at];

            if (mark == '[')
            {
                var close = segment.IndexOf(']', at + 1);

                if (close < 0)
                {
                    return $"'{segment}': an item is written [n], an index from 0";
                }

                marks.Add(('[', segment[(at + 1)..close]));
                at = close + 1;
            }
            else if (mark is '#' or '+')
            {
                // The count runs to the next mark; the character after this one is always the count's, so a sign
                // written there is a count written another way, never a second mark.
                var next = at + 2 > segment.Length ? -1 : segment.IndexOfAny(Marks, at + 2);
                var end = next < 0 ? segment.Length : next;

                marks.Add((mark, segment[(at + 1)..end]));
                at = end;
            }
            else
            {
                // Anything after an item's closing bracket that starts no mark.
                return shape;
            }
        }

        foreach (var (mark, written) in marks)
        {
            if (WorkflowExpressions.WholeNumber(written) is not { } count)
            {
                return mark switch
                {
                    '#' => $"'{segment}': an iteration is written #n, from 1",
                    '[' => $"'{segment}': an item is written [n], an index from 0",
                    _ => $"'{segment}': a visit is written +n, from 2",
                };
            }

            if (mark == '#' && count < 1)
            {
                return $"'{segment}': an iteration is counted from 1";
            }

            if (mark == '+' && count < 2)
            {
                return $"'{segment}': the first visit of a step is its id without a visit, and the second is written +2";
            }
        }

        return marks switch
        {
            [] or [_] or [('+', _), (not '+', _)] => null,

            // A visit holds its iterations or items, so it is written first: the other order is refused, naming the right one.
            [(not '+' and var inner, var held), ('+', var visit)] =>
                $"'{segment}': a visit is written before the iteration or item it holds: '{name}+{visit}{(inner == '#' ? $"#{held}" : $"[{held}]")}'",
            _ => shape,
        };
    }

    /// <summary>The characters that begin a mark: a visit's, an iteration's and an item's.</summary>
    private static readonly char[] Marks = ['+', '#', '['];

    /// <summary>
    /// Whether <paramref name="id"/> is a key, as a run this build begins names an instance (<see cref="FlowInstanceTree"/>):
    /// the <see cref="OrchestratorLayout.StepDirectoryMark"/> and the first <see cref="OrchestratorLayout.StepDirectoryDigits"/>
    /// digits of a digest, as its owner tells them (<see cref="FileContentHash.SpellsPrefix"/>) - never a spelling, for a
    /// spelling begins with a step's name, a lower-case letter.
    /// </summary>
    /// <param name="id">An id, as written in a run's records.</param>
    public static bool IsKey(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return id.Length == OrchestratorLayout.StepDirectoryMark.Length + OrchestratorLayout.StepDirectoryDigits
            && id.StartsWith(OrchestratorLayout.StepDirectoryMark, StringComparison.Ordinal)
            && FileContentHash.SpellsPrefix(id.AsSpan(OrchestratorLayout.StepDirectoryMark.Length));
    }

    /// <summary>
    /// The key <paramref name="text"/> makes, in the one form a key has (<see cref="IsKey"/>): the mark and the first so many
    /// lower-case hexadecimal digits of the SHA-256 digest of its UTF-8 bytes. The one digest every key is made by - an
    /// instance's, of the key it stands in and its own mark (<see cref="FlowInstanceTree"/>), and the name of the directory
    /// of one spelt, of its id (<see cref="OrchestratorLayout.StepDirectoryName"/>) - so every release reads what it made.
    /// </summary>
    /// <param name="text">What the key is made of.</param>
    internal static string KeyOf(string text)
        => OrchestratorLayout.StepDirectoryMark + FileContentHash.OfText(text)[..OrchestratorLayout.StepDirectoryDigits];

    /// <summary>
    /// One well-formed segment's name and its marks: its visit, from 1 where none is written, and the iteration or the item
    /// it holds, where it holds one - the one reading of a segment's marks, which a tree reads a spelling by.
    /// </summary>
    /// <param name="segment">One segment of a spelt id, well formed.</param>
    internal static (string Name, int Visit, int? Iteration, int? Item) MarksOf(string segment)
    {
        var first = segment.IndexOfAny(Marks);
        var name = first < 0 ? segment : segment[..first];
        var visit = 1;
        int? iteration = null;
        int? item = null;

        for (var at = first; at >= 0 && at < segment.Length;)
        {
            var mark = segment[at];
            var end = mark == '[' ? segment.IndexOf(']', at + 1) : segment.IndexOfAny(Marks, at + 1) is >= 0 and var next ? next : segment.Length;
            var count = WorkflowExpressions.WholeNumber(segment[(at + 1)..end]);

            switch (mark)
            {
                case '+':
                    visit = count ?? 1;
                    break;
                case '#':
                    iteration = count;
                    break;
                default:
                    item = count;
                    break;
            }

            at = mark == '[' ? end + 1 : end;
        }

        return (name, visit, iteration, item);
    }

    /// <summary>
    /// The id as a release up to 0.7.2 named the directory of its instance in the run's store, which a run that release
    /// began keeps (<see cref="OrchestratorLayout.InstancePlace"/>): the same text, with each item's brackets written
    /// <c>@</c> - an item is a segment's last mark, so <c>items+2[0]</c> is <c>items+2@0</c>. The id is not checked
    /// here; <see cref="Problem"/> owns that refusal.
    /// </summary>
    /// <param name="id">An id, as written in a run's records.</param>
    public static string DirectoryOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return string.Join(
            ".",
            id.Split('.').Select(segment => segment.Contains('[')
                ? segment.Replace("[", "@").Replace("]", string.Empty)
                : segment));
    }
}
