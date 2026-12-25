namespace DssHarness.Core.Codebase.Languages;

/// <summary>A call by a test framework's name that the analyzer binds to a function that is none of a framework's.</summary>
/// <param name="Path">The file that writes it.</param>
/// <param name="Node">The node the call was read as.</param>
/// <param name="Kind">What it was read to make: a test or a group.</param>
/// <param name="File">The file of the tree that declares the function; null of one outside the tree.</param>
/// <param name="Function">The function, by id; null of one outside the tree.</param>
internal sealed record DartWrapped(string Path, QualifiedName Node, string Kind, string? File, string? Function);

/// <summary>
/// What each call of a function of the project's own by a test framework's name declares, told once every file is bound: the test or the group that function
/// makes of a framework's - itself, or by another such function it calls so -, by the title the call gives where the function hands that on as it is, and
/// by none that is told where it does not; and of a function that makes none, no test: the code of what the call is written in.
/// </summary>
internal static class DartWrappers
{
    /// <summary>What a call declares.</summary>
    /// <param name="Makes">Whether it makes a test or a group.</param>
    /// <param name="Titled">Whether that is named by the call's own title.</param>
    /// <param name="Cases">Whether the function makes several cases of it.</param>
    private readonly record struct Declares(bool Makes, bool Titled, bool Cases);

    /// <summary>What a function makes, whoever calls it.</summary>
    /// <param name="Makes">Whether it makes a test or a group.</param>
    /// <param name="Titled">The kind of the one it makes by the title it is given; null where it makes several, or titles it itself.</param>
    /// <param name="Cases">Whether it makes several cases of it.</param>
    private readonly record struct Making(bool Makes, string? Titled, bool Cases);

    /// <summary>The extract of each file of <paramref name="calls"/> with what its calls declare, by its path. Each function is told once, however many call it.</summary>
    /// <param name="calls">The calls.</param>
    /// <param name="extractOf">A file's extract, bound.</param>
    public static IReadOnlyDictionary<string, FileExtract> Settled(IReadOnlyList<DartWrapped> calls, Func<string, FileExtract?> extractOf)
    {
        var asked = Work.Each(calls).ToDictionary(call => (call.Path, call.Node));
        var told = new Dictionary<(string File, string Function), Making>();
        var met = new HashSet<(string File, string Function)>();
        var held = new Dictionary<string, ILookup<string, ExtractNode>>(StringComparer.Ordinal);
        var open = new Stack<(string File, string Function)>();

        foreach (var call in calls)
        {
            if (FunctionOf(call) is { } function)
            {
                open.Push(function);
            }

            // Each function one calls is told before it: those met on the way back to themselves make none.
            while (open.TryPeek(out var next))
            {
                Work.Step();

                if (met.Add(next))
                {
                    foreach (var further in MadeBy(next).Select(node => asked.TryGetValue((next.File, node.Id), out var inner) ? FunctionOf(inner) : null).OfType<(string, string)>().Where(further => !met.Contains(further)))
                    {
                        open.Push(further);
                    }

                    continue;
                }

                open.Pop();

                if (!told.ContainsKey(next))
                {
                    told[next] = Told(next);
                }
            }
        }

        return calls.GroupBy(call => call.Path, StringComparer.Ordinal).ToDictionary(file => file.Key, file => With(extractOf(file.Key)!, file.ToDictionary(call => call.Node, call => (call, Of(call)))), StringComparer.Ordinal);

        static (string File, string Function)? FunctionOf(DartWrapped call) => call is { File: { } file, Function: { } function } ? (file, function) : null;

        // What a function makes itself, for whoever calls it.
        IEnumerable<ExtractNode> MadeBy((string File, string Function) function)
        {
            if (!held.TryGetValue(function.File, out var within))
            {
                held[function.File] = within = Work.Each(extractOf(function.File)?.Nodes ?? []).Where(node => node is { Test: true, WithHolder: true, Parent: not null, SubKind: "test" or "testGroup" }).ToLookup(node => node.Parent!.Whole(), StringComparer.Ordinal);
            }

            return Work.Each(within[function.Function]);
        }

        Making Told((string File, string Function) function)
        {
            // One in a file that is not asked now stands as it was settled when that was: its title is its caller's no more where a function between them changes it.
            var made = MadeBy(function)
                .Select(node => (Node: node, Declares: asked.TryGetValue((function.File, node.Id), out var call) ? Of(call) : new Declares(true, true, false)))
                .Where(one => one.Declares.Makes).ToList();

            return made.Count == 0 ? default
                : made is [var one] && one.Node.TitledByCaller && one.Declares.Titled ? new(true, one.Node.SubKind, one.Declares.Cases || one.Node.Listed?.Cases == true)
                : new(true, null, true);
        }

        Declares Of(DartWrapped call)
            => FunctionOf(call) is not { } function || !told.TryGetValue(function, out var making) || !making.Makes ? default
                : making.Titled == call.Kind ? new(true, true, making.Cases) : new(true, false, true);
    }

    /// <summary><paramref name="read"/> with what each of <paramref name="calls"/> declares, and each test in one that gives no title it tells listed by none that holds.</summary>
    private static FileExtract With(FileExtract read, Dictionary<QualifiedName, (DartWrapped Call, Declares Declares)> calls)
    {
        var nodes = new List<ExtractNode>(read.Nodes.Count);
        var plain = new Dictionary<QualifiedName, QualifiedName>();
        var untold = new HashSet<QualifiedName>();

        foreach (var node in read.Nodes)
        {
            Work.Step();
            var made = node;

            if (node.Parent is { } parent && untold.Contains(parent) && node.SubKind is "test" or "testGroup")
            {
                untold.Add(node.Id);
                made = made with { Listed = made.Listed is { } listed ? listed with { Groups = CodeTestNames<string?>.After(null, null) } : null };
            }

            if (calls.TryGetValue(node.Id, out var call))
            {
                if (!call.Declares.Makes)
                {
                    // It runs where what it is written in does, and what it names that code names.
                    plain[node.Id] = node.Parent is { } around && plain.TryGetValue(around, out var further) ? further : node.Parent!;
                    untold.Add(node.Id);
                    made = made with { Test = false, Listed = null, SubKind = "call", WithHolder = true };
                }
                else
                {
                    made = made with { MadeBy = call.Call.Function, Listed = made.Listed is { } own ? own with { Name = call.Declares.Titled ? own.Name : null, Cases = own.Cases || call.Declares.Cases } : null };

                    if (!call.Declares.Titled)
                    {
                        // Kept so for a bind that asks another file alone, which calls the function this is in.
                        made = made with { TitledByCaller = false };
                        untold.Add(node.Id);
                    }
                }
            }

            nodes.Add(made);
        }

        return read with
        {
            Nodes = nodes,
            References = plain.Count == 0 ? read.References
                : [.. read.References.Select(reference => plain.TryGetValue(reference.From, out var holder) ? reference with { From = holder } : reference).Where(reference => reference.At is not null || reference.Targets is not [var to] || to != reference.From.Whole())],
        };
    }
}
