using System.Globalization;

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
/// what it would be without visits. On disk the same id names the instance's directory, with an item's brackets
/// written <c>@</c>: <c>rounds#2.items@2.fix#3.review.correctness</c>. Deterministic, so nothing allocates
/// directory names.
/// </para>
/// <para>
/// A segment carries at most two marks, in one order: its visit first, then the iteration or the item that visit
/// holds, outer to inner - a <c>repeat</c> run again is <c>rounds+2#1</c>, a <c>forEach</c> expanded anew
/// <c>items+2[0]</c> (<c>items+2@0</c> on disk). The other order (<c>rounds#1+2</c>) is refused naming the right one,
/// and a mark written twice (<c>+2+3</c>, <c>#1#2</c>), or an iteration beside an item, is refused.
/// </para>
/// <para>
/// Pure text rules, nothing more: the scheduler that counts the iterations, items and visits is its own, and this
/// class only owns how one of its instances is said. A segment's name is spelt as a step's is
/// (<see cref="FlowScope.IsWellFormedName"/>) and each count as an index is (<see cref="WorkflowExpressions.WholeNumber"/>),
/// each rule written once.
/// </para>
/// </remarks>
public static class FlowInstanceId
{
    /// <summary>Whether <paramref name="id"/> is an instance id as this class spells one.</summary>
    /// <param name="id">An id, as written in a run's records.</param>
    public static bool IsWellFormed(string id) => Problem(id) is null;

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
    /// Which visit of its step the well-formed id <paramref name="id"/> holds: the visit of its own segment, from 1 where
    /// none is written.
    /// </summary>
    /// <param name="id">The instance id, well formed.</param>
    public static int VisitOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return Marked(id[(id.LastIndexOf('.') + 1)..]).Visit;
    }

    /// <summary>
    /// The id of a member's visit <paramref name="visit"/>, from the id its first visit has (<paramref name="first"/>): that
    /// id itself for the first, and <c>+n</c> after it from the second - <c>fix+2</c> of <c>fix</c> at 2. The one spelling of
    /// a visit the engine gives a member it makes and the status of a run's records names a raise the resume makes by.
    /// </summary>
    /// <param name="first">The id of the member's first visit, well formed.</param>
    /// <param name="visit">The visit, from 1.</param>
    public static string OfVisit(string first, int visit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(first);
        ArgumentOutOfRangeException.ThrowIfLessThan(visit, 1);

        return visit == 1 ? first : $"{first}+{visit.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// <paramref name="name"/> beside <paramref name="of"/>, in the scope an instance's id or a declaration's path names -
    /// as a handler is its source's sibling: <c>rounds#2.fix</c> beside <c>rounds#2.build+2</c>, <c>rounds.fix</c> beside
    /// <c>rounds.build</c>, and <c>fix</c> beside a step of the top.
    /// </summary>
    /// <param name="of">An instance's id or a declaration's path.</param>
    /// <param name="name">The name of the step beside it.</param>
    public static string SiblingOf(string of, string name)
    {
        ArgumentNullException.ThrowIfNull(of);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return of.LastIndexOf('.') is >= 0 and var dot ? $"{of[..dot]}.{name}" : name;
    }

    /// <summary>
    /// What the well-formed id <paramref name="id"/> is as a member of its scope: the scope's id - everything before its own
    /// segment, empty at the top - its own segment's name, and its visit, from 1 where none is written.
    /// </summary>
    /// <param name="id">The instance id, well formed.</param>
    internal static (string Scope, string Name, int Visit) MemberOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var dot = id.LastIndexOf('.');
        var (name, visit, _, _) = Marked(id[(dot + 1)..]);

        return (dot < 0 ? string.Empty : id[..dot], name, visit);
    }

    /// <summary>
    /// The path of the declaration <paramref name="id"/> is an instance of: each segment's name, its marks gone -
    /// <c>rounds.items.fix</c> of <c>rounds#2.items[0].fix+2</c>.
    /// </summary>
    /// <param name="id">An instance id.</param>
    public static string PathOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return string.Join(".", id.Split('.').Select(segment => segment.IndexOfAny(Marks) is >= 0 and var first ? segment[..first] : segment));
    }

    /// <summary>
    /// The item's instance <paramref name="id"/> is a step of, or is: the id through its last item segment, everything
    /// after it that belongs to the one <c>forEach</c> use - the pipeline one item of it runs - gone; null where no item is
    /// marked, for no <c>forEach</c> holds it. <c>rounds#2.items[2].fix#3.review.correctness</c> is a step of
    /// <c>rounds#2.items[2]</c>, as every step of that item's use is, folds and checkpoints among them. Which work item
    /// that instance carries, and which others carry it too, is for the run's steps to say (<see cref="FlowItems"/>).
    /// </summary>
    /// <param name="id">An instance id, well formed.</param>
    public static string? ItemOrNone(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var segments = id.Split('.');
        var last = -1;

        for (var at = 0; at < segments.Length; at++)
        {
            if (segments[at].Contains('[', StringComparison.Ordinal))
            {
                last = at;
            }
        }

        return last < 0 ? null : string.Join(".", segments.Take(last + 1));
    }

    /// <summary>
    /// Whether two well-formed ids are visits of one step of one work item: the same, but for each visit and each
    /// iteration written after the innermost item - an iteration or a visit outside it may hold another item at the same
    /// place, so there they must match. <c>rounds#1.items[0].fix#2.revise.rework</c> and
    /// <c>rounds#1.items[0].fix#1.revise.rework</c> are; <c>rounds#2.items[0].fix#1.revise.rework</c> is not of them.
    /// </summary>
    /// <param name="one">An instance id, well formed.</param>
    /// <param name="other">Another.</param>
    public static bool SameStep(string one, string other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return string.Equals(Lineage(one), Lineage(other), StringComparison.Ordinal);
    }

    /// <summary>
    /// How two well-formed ids are ordered by the group instances around them, read segment by segment from the root: at
    /// the first segment both name alike but mark otherwise, <paramref name="earlier"/> comes first where its visit, then
    /// its iteration, is the lower - every step of that group instance ended before the other's began - and never where
    /// its item is another of the same <c>forEach</c>, which runs beside it; two visits of one step are ordered by their
    /// visits alike. Null where the two share every group instance around them and are steps of their own, which only
    /// their declarations can order (<see cref="FlowGraph.Waits"/>). <c>fix#1.gate</c> comes before <c>fix#2.commit</c>,
    /// <c>items[0].fold</c> neither before nor after <c>items[1].commit</c>, and <c>gate</c> and <c>commit</c> are null.
    /// </summary>
    /// <param name="earlier">An instance id, well formed.</param>
    /// <param name="later">Another.</param>
    public static bool? Precedes(string earlier, string later)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(later);

        var one = earlier.Split('.');
        var other = later.Split('.');

        for (var at = 0; at < one.Length && at < other.Length; at++)
        {
            var (name, visit, iteration, item) = Marked(one[at]);
            var (otherName, otherVisit, otherIteration, otherItem) = Marked(other[at]);

            if (!string.Equals(name, otherName, StringComparison.Ordinal))
            {
                return null;
            }

            if (visit != otherVisit)
            {
                return visit < otherVisit;
            }

            if (iteration != otherIteration)
            {
                return iteration < otherIteration;
            }

            if (item != otherItem)
            {
                return false;
            }
        }

        // The same instance, which comes neither before nor after itself.
        return false;
    }

    /// <summary>Whether <paramref name="id"/> is a later visit of the member <paramref name="earlier"/> is a visit of, in the same scope.</summary>
    /// <param name="id">The id of a member's visit, well formed.</param>
    /// <param name="earlier">Another id, well formed.</param>
    internal static bool IsLaterVisit(string id, string earlier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(earlier);

        return LoopOf(id) is null
            && LoopOf(earlier) is null
            && MemberOf(id) is var (scope, name, visit)
            && MemberOf(earlier) is var (otherScope, otherName, otherVisit)
            && scope == otherScope
            && name == otherName
            && visit > otherVisit;
    }

    /// <summary>
    /// The loop's own visit that opened <paramref name="id"/>, an item of a <c>forEach</c> or an iteration of a
    /// <c>repeat</c>: <c>rounds#2.items+2</c> of <c>rounds#2.items+2[0]</c>; null where it is neither.
    /// </summary>
    /// <param name="id">The instance id, well formed.</param>
    internal static string? LoopOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return id.IndexOfAny(['[', '#'], id.LastIndexOf('.') + 1) is >= 0 and var mark ? id[..mark] : null;
    }

    /// <summary>The id of the item at <paramref name="index"/> of a <c>forEach</c>'s own visit: <c>items+2[0]</c> of <c>items+2</c> at 0.</summary>
    /// <param name="loop">The id of the visit, well formed.</param>
    /// <param name="index">The item's index, from 0.</param>
    internal static string ItemAt(string loop, int index) => $"{loop}[{index.ToString(CultureInfo.InvariantCulture)}]";

    /// <summary>The id of iteration <paramref name="iteration"/> of a <c>repeat</c>'s own visit: <c>rounds+2#1</c> of <c>rounds+2</c> at 1.</summary>
    /// <param name="loop">The id of the visit, well formed.</param>
    /// <param name="iteration">The iteration, from 1.</param>
    internal static string IterationAt(string loop, int iteration) => $"{loop}#{iteration.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The iteration of a <c>repeat</c> the well-formed id <paramref name="id"/>'s own segment holds; null where it holds none.</summary>
    /// <param name="id">The instance id, well formed.</param>
    internal static int? IterationOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return Marked(id[(id.LastIndexOf('.') + 1)..]).Iteration;
    }

    /// <summary>
    /// The id of the same <c>repeat</c>'s instance at <paramref name="iteration"/>: <paramref name="id"/>, a well-formed id
    /// whose own segment holds an iteration, with that iteration written anew - <c>rounds+2#1</c> of <c>rounds+2#3</c> at 1.
    /// </summary>
    /// <param name="id">The instance id, well formed, its own segment an iteration's.</param>
    /// <param name="iteration">The iteration, from 1.</param>
    internal static string WithIteration(string id, int iteration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var at = id.LastIndexOf('.') + 1;
        var (name, visit, _, _) = Marked(id[at..]);

        return $"{id[..at]}{name}{(visit > 1 ? $"+{visit.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}#{iteration.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>One segment's name and its marks: its visit, from 1 where none is written, and the iteration or the item it holds, where it holds one.</summary>
    private static (string Name, int Visit, int? Iteration, int? Item) Marked(string segment)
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

    /// <summary>The id with each visit and iteration written after its innermost item taken out: what <see cref="SameStep"/> compares.</summary>
    private static string Lineage(string id)
    {
        var segments = id.Split('.');
        var item = Array.FindLastIndex(segments, segment => segment.Contains('['));

        return string.Join('.', segments.Select((segment, at) => at <= item ? segment : segment[..(segment.IndexOfAny(Marks) is >= 0 and var mark ? mark : segment.Length)]));
    }

    /// <summary>
    /// The id as it names a directory of the run's store: the same text, with each item's brackets written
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

    /// <summary>
    /// The id a directory of the run's store names: the same text, with each item's <c>@</c> written in brackets.
    /// The name is not checked here; <see cref="Problem"/> owns that refusal, over the id it returns.
    /// </summary>
    /// <param name="name">A directory name, as the store spells it.</param>
    public static string IdOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return string.Join(
            ".",
            name.Split('.').Select(segment => segment.Contains('@')
                ? $"{segment.Replace("@", "[")}]"
                : segment));
    }
}
