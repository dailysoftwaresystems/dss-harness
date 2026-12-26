namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The order each class looks a member up in, by the language's own rule (C3) over the bases its checker bound, and so which member
/// answers a call of another's: what a checker that tells where a name is declared, and no class's order, leaves to be told. A
/// class outside the repository is in no order: no member of it is linked. One whose bases have no order together, which Python
/// refuses to make, has none. An order is written out for a class of several bases alone, for it is told by theirs together.
/// </summary>
/// <remarks>
/// That is an exception to the linear rule the owner named (2026-12-25): the classes of several bases, times the classes of their
/// orders and those classes' functions, for each such class has an order of its own. A class of one base costs a step, and one for each
/// of its functions, however long the line it stands in (<see cref="Tell"/>).
/// </remarks>
/// <param name="basesOf">The classes of the repository a class names as its bases, in its order, by the class's node's id.</param>
/// <param name="functionsOf">The functions of a class, by its node's id: each its name and its node's id.</param>
internal sealed class PythonOrders(Func<string, IReadOnlyList<string>> basesOf, Func<string, IReadOnlyDictionary<string, string>> functionsOf)
{
    // The order of each class of several bases, which is told by theirs together; one of a single base has that base's after itself.
    private readonly Dictionary<string, IReadOnlyList<string>> _orders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ready = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Type, string Name, bool Past), string?> _first = [];

    /// <summary>
    /// The first member <paramref name="name"/> of the class <paramref name="type"/>'s order, <paramref name="past"/> of those after
    /// itself; null where none declares it. It is asked for beforehand (<see cref="Tell"/>) wherever many are.
    /// </summary>
    public string? FirstOf(string type, string name, bool past)
    {
        if (!_first.TryGetValue((type, name, past), out var first))
        {
            Tell([(type, name, past)]);
            first = _first[(type, name, past)];
        }

        return first;
    }

    /// <summary>
    /// Finds every member of <paramref name="asked"/> together: each line of classes of one base is gone down once from the class it
    /// begins at, with the nearest member of each name at hand, so a step for each class and each function of the lines, and one
    /// for each asked, however long a line is. Past a class of several bases a member is looked for along its order.
    /// </summary>
    /// <param name="asked">Each class and name, and whether the class itself is passed over.</param>
    public void Tell(IEnumerable<(string Type, string Name, bool Past)> asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var open = new Dictionary<string, List<(string Type, string Name, bool Past)>>(StringComparer.Ordinal);
        var built = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var heads = new List<string>();

        foreach (var one in Work.Each(asked).Where(one => _first.TryAdd(one, null)))
        {
            var several = basesOf(one.Type).Count > 1;

            if (one.Past && (several || basesOf(one.Type).Count == 0))
            {
                _first[one] = several ? Along(one.Type, one.Name, 1) : null;
                continue;
            }

            var at = one.Past ? basesOf(one.Type)[0] : one.Type;
            (open.TryGetValue(at, out var waiting) ? waiting : open[at] = []).Add(one);

            if (!built.TryAdd(at, []))
            {
                continue;
            }

            string? head = at;

            while (head is not null && basesOf(head) is [var above])
            {
                Work.Step();
                var known = built.TryGetValue(above, out var under);

                if (!known)
                {
                    built[above] = under = [];
                }

                under!.Add(head);
                head = known ? null : above;
            }

            if (head is not null)
            {
                heads.Add(head);
            }
        }

        var nearest = new Dictionary<string, Stack<string>>(StringComparer.Ordinal);
        var pending = new Stack<(string Type, string Head, bool Left)>(heads.Select(head => (head, head, false)));

        while (pending.TryPop(out var at))
        {
            Work.Step();
            var functions = functionsOf(at.Type);

            if (at.Left)
            {
                foreach (var name in Work.Each(functions.Keys))
                {
                    nearest[name].Pop();
                }

                continue;
            }

            foreach (var (name, member) in Work.Each(functions))
            {
                (nearest.TryGetValue(name, out var held) ? held : nearest[name] = new()).Push(member);
            }

            foreach (var one in Work.Each(open.GetValueOrDefault(at.Type) ?? []))
            {
                _first[one] = nearest.TryGetValue(one.Name, out var held) && held.TryPeek(out var member) ? member : basesOf(at.Head).Count > 1 ? Along(at.Head, one.Name, 1) : null;
            }

            pending.Push(at with { Left = true });

            foreach (var under in Work.Each(built[at.Type]))
            {
                pending.Push((under, at.Head, false));
            }
        }
    }

    /// <summary>The first member <paramref name="name"/> of a class of several bases, past the first <paramref name="skipped"/> of its order.</summary>
    private string? Along(string type, string name, int skipped)
        => Work.Each(OrderOf(type)).Skip(skipped).Select(each => functionsOf(each).GetValueOrDefault(name)).FirstOrDefault(member => member is not null);

    /// <summary>Each function of the class <paramref name="type"/>'s order with the one that stands before it, as <see cref="MypyAnswers.Answering"/> says them.</summary>
    /// <param name="type">The class.</param>
    public IEnumerable<(string Called, string Answers)> Answering(string type)
    {
        var single = basesOf(type).Count < 2;

        if (single)
        {
            foreach (var (name, member) in Work.Each(functionsOf(type)).Where(function => !Makers.Contains(function.Key)))
            {
                if (FirstOf(type, name, past: true) is { } called)
                {
                    yield return (called, member);
                }
            }

            yield break;
        }

        var before = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (name, member) in OrderOf(type).SelectMany(each => Work.Each(functionsOf(each))).Where(function => !Makers.Contains(function.Key)))
        {
            if (before.TryGetValue(name, out var answers))
            {
                yield return (member, answers);
            }

            before[name] = member;
        }
    }

    /// <summary>The functions that make a value or a class, which are called through the class made and none it is built on.</summary>
    internal static readonly HashSet<string> Makers = new(StringComparer.Ordinal) { "__init__", "__new__", "__init_subclass__" };

    /// <summary>The classes a member of <paramref name="type"/> is looked for in, itself first; itself alone where its bases have no order together, or come round to it.</summary>
    public IReadOnlyList<string> OrderOf(string type)
    {
        ArgumentNullException.ThrowIfNull(type);

        // The orders of the classes of several bases it is built on before its own, on a stack of its own however long a line is.
        var open = new Stack<(string Type, bool Read)>([(type, false)]);

        while (open.TryPop(out var at))
        {
            Work.Step();
            var bases = basesOf(at.Type);

            if (at.Read)
            {
                _orders[at.Type] = [at.Type, .. bases.Select(Line).ToList() is var lines && lines.TrueForAll(line => line is not null) ? Merged([.. lines.OfType<IReadOnlyList<string>>(), bases]) : []];
                continue;
            }

            if (!_ready.Add(at.Type))
            {
                continue;
            }

            if (bases.Count > 1)
            {
                open.Push((at.Type, true));
            }

            foreach (var each in bases.Where(each => !_ready.Contains(each)))
            {
                open.Push((each, false));
            }
        }

        return Line(type) ?? [type];
    }

    /// <summary>The order of a class, by the line of single bases it begins and the order kept of the class of several that ends it; null where it comes round to itself.</summary>
    private List<string>? Line(string type)
    {
        var line = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var at = type; ; at = basesOf(at)[0])
        {
            Work.Step();

            if (!seen.Add(at))
            {
                return null;
            }

            if (basesOf(at).Count > 1)
            {
                return _orders.TryGetValue(at, out var order) ? [.. line, .. Work.Each(order)] : null;
            }

            line.Add(at);

            if (basesOf(at).Count == 0)
            {
                return line;
            }
        }
    }

    /// <summary>The orders of a class's bases and the bases themselves as one: each time the first that stands behind none in any of them; none where none is left that does.</summary>
    private static List<string> Merged(IReadOnlyList<IReadOnlyList<string>> orders)
    {
        var behind = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var name in orders.SelectMany(order => Work.Each(order.Skip(1))))
        {
            behind[name] = behind.GetValueOrDefault(name) + 1;
        }

        var (heads, merged) = (new int[orders.Count], new List<string>());

        while (true)
        {
            var next = Enumerable.Range(0, orders.Count).Where(order => heads[order] < orders[order].Count).Select(order => orders[order][heads[order]]).ToList();

            if (next.Count == 0)
            {
                return merged;
            }

            if (next.Find(name => behind.GetValueOrDefault(name) == 0) is not { } taken)
            {
                return [];
            }

            merged.Add(taken);

            for (var order = 0; order < orders.Count; order++)
            {
                Work.Step();

                if (heads[order] < orders[order].Count && orders[order][heads[order]] == taken && ++heads[order] < orders[order].Count)
                {
                    behind[orders[order][heads[order]]]--;
                }
            }
        }
    }
}
