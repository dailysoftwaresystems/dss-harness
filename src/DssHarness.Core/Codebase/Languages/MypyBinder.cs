namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Makes of what mypy answered of a run what each reference of the run's files is bound to: the declaration of the graph's mypy says
/// a name reaches, by the file and the name mypy knows it by, or the one outside the repository; and nothing, with a doubt said at
/// its line, where mypy does not know what a member is reached through, or its answers are not as many as the names. No reference is
/// bound by its name alone. What mypy's references leave out is asked of its records of names: a name an annotation holds, and the
/// member a method stands in place of. Which member answers a call of another's is an edge between the two.
/// </summary>
/// <param name="answers">What mypy answered.</param>
/// <param name="pathOf">The file mypy names so, by its path from the tree's root, where the graph links it; null where it does not.</param>
/// <param name="extractOf">The extract the graph holds of a file, by its path.</param>
/// <param name="held">The folder of the project a file takes the module of a first name from, by the file's path; null where it takes it from none.</param>
/// <param name="bytes">Whether mypy's columns count bytes on every line, not on those of ASCII alone.</param>
internal sealed class MypyBinder(MypyAnswers answers, Func<string, string?> pathOf, Func<string, FileExtract?> extractOf, Func<string, string, string?> held, bool bytes)
{
    /// <summary>The kind of the marks it makes: a reference mypy says of no declaration.</summary>
    internal const string Untyped = "untyped-value";

    /// <summary>The whole name of the class unittest runs the tests of what is built on it.</summary>
    internal const string TestCase = "unittest.case.TestCase";

    /// <summary>The name of what a condition on the platform asks, as mypy's references say it: it looks at the code of one platform alone.</summary>
    internal const string OfPlatform = "sys.platform";

    /// <summary>What a condition asks that mypy answers itself, looking at none of the code the answer leaves out; asked in code already left out, of no known type.</summary>
    private static readonly HashSet<string> Conditions = new(StringComparer.Ordinal) { OfPlatform, "*.platform", "sys.version_info", "*.version_info", "typing.TYPE_CHECKING", "typing_extensions.TYPE_CHECKING" };

    /// <summary>Whether <paramref name="reference"/> is of the platform the code runs on.</summary>
    internal static bool AsksPlatform(MypyReference reference) => reference.Target is OfPlatform or "*.platform";

    /// <summary>
    /// One file bound as mypy answered of it for each of several platforms, together: each reference bound to what each binds it to, for
    /// code of one platform runs there alone, each edge of any, and a doubt where each has it, as what one does not look at another does.
    /// </summary>
    /// <param name="bound">The file as each binds it, its references in one order.</param>
    public static FileExtract Together(IReadOnlyList<FileExtract> bound)
    {
        ArgumentNullException.ThrowIfNull(bound);

        if (bound is [var only])
        {
            return only;
        }

        var edges = bound.SelectMany(one => Work.Each(one.Edges ?? [])).Distinct().ToList();
        var marks = bound.Skip(1).Select(one => Work.Each(one.Dynamic).Select(mark => (mark.Line, mark.Why, mark.Kind)).ToHashSet()).ToList();

        return bound[0] with
        {
            Nodes = [.. Work.Each(bound[0].Nodes.Index()).Select(node => bound.Any(one => one.Nodes[node.Index].TestBase) ? node.Item with { TestBase = true } : node.Item)],
            References = [.. Work.Each(bound[0].References.Index()).Select(reference => Joined([.. bound.Select(one => one.References[reference.Index])]))],
            Edges = edges.Count > 0 ? edges : null,
            Dynamic = [.. Work.Each(bound[0].Dynamic).Where(mark => marks.TrueForAll(other => other.Contains((mark.Line, mark.Why, mark.Kind))))],
        };

        static ExtractReference Joined(IReadOnlyList<ExtractReference> each)
            => each.FirstOrDefault(one => one.Targets is { Count: > 0 }) is { } first
                ? first with
                {
                    Targets = [.. each.SelectMany(one => one.Targets ?? []).Distinct(StringComparer.Ordinal)],
                    Constructor = each.Any(one => one.Constructor is not null) ? [.. each.SelectMany(one => one.Constructor ?? []).Distinct(StringComparer.Ordinal)] : null,
                }
                : each[0];
    }

    /// <summary>The nodes of each file asked for, by their names from its module.</summary>
    private readonly Dictionary<string, ILookup<string, ExtractNode>> _nodes = new(StringComparer.Ordinal);

    /// <summary>The file at <paramref name="path"/> bound: a step a reference, and those <see cref="MypyAnswers.Answering"/> says.</summary>
    /// <param name="path">The file's path from the tree's root.</param>
    /// <param name="module">The name mypy knows it by.</param>
    /// <param name="extract">What its reader read of it.</param>
    /// <param name="text">Its text, as that read it.</param>
    public FileExtract Bind(string path, string module, FileExtract extract, string text)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(extract);
        ArgumentNullException.ThrowIfNull(text);

        var own = NamedIn(path);
        var name = ModuleOf(extract);
        var byId = extract.Nodes.ToLookup(node => node.Id);
        var references = answers.ReferencesOf(module) ?? throw new MypyAnswerException(module, "mypy checked no such module");
        var chains = PythonChains.Of(text);
        var (told, unfit) = chains.Told(references, bytes);
        var condition = Work.Each(references).Where(reference => Conditions.Contains(reference.Target)).Select(reference => reference.Line).DefaultIfEmpty(int.MaxValue).Min();
        var imported = new Lazy<HashSet<string>>(() => Work.Each(extract.Imports).SelectMany(import => (import.Show ?? []).Append(import.Prefix ?? string.Empty)).ToHashSet(StringComparer.Ordinal));
        var marks = new SortedDictionary<(int Line, string Why), ExtractDynamic>();
        var bound = new List<ExtractReference>(extract.References.Count);

        foreach (var reference in extract.References)
        {
            Work.Step();
            bound.Add(reference with { Targets = [], Perhaps = null, Constructor = null, MakesNone = false, Implied = false } is var plain && Of(plain) is { } declared
                ? Reaching(plain, declared)
                : plain);
        }

        return extract with
        {
            Bound = true,
            Nodes = [.. extract.Nodes.Select(Typed)],
            References = bound,
            Edges = Answering() is { Count: > 0 } edges ? edges : null,
            Dynamic = [.. extract.Dynamic.Where(mark => mark.Kind is not (Untyped or PythonFixtures.Unbound) && !CodeGraphResolverMarks.IsOne(mark.Kind)), .. marks.Values],
        };

        // What the reference names; null where it is nothing the graph holds or counts.
        MypyDeclaration? Of(ExtractReference reference)
        {
            // The class a method's receiver is made of again is the class around the method.
            if (reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } id } && reference.Kind == CodeEdgeKinds.Instantiates)
            {
                return new(module, path, Under(id));
            }

            if (reference.Kind == CodeEdgeKinds.Overrides)
            {
                return Under(reference.From) is var member && member.LastIndexOf('.') is > 0 and var dot ? answers.Overridden(module, member[..dot], member[(dot + 1)..]) : null;
            }

            if (PythonFixtures.Asks(reference))
            {
                return null;
            }

            // A string that names a declaration by its module's name and its own.
            if (reference.At is not { } at)
            {
                return reference.Qualifier is { Kind: CodeQualifierKinds.Prefix, Name: { } prefix } && prefix.Whole() is ['"', .., '"'] written
                    ? Named($"{written[1..^1].Replace('/', '.')}.{reference.Name}", reference)
                    : reference.Qualifier?.Kind == CodeQualifierKinds.Value ? Unknown(reference)
                    : reference.Kind == CodeEdgeKinds.References ? Unsaid(reference, "a function's own import gives it, of which mypy records nothing")
                    : null;
            }

            if (told.TryGetValue(at, out var target))
            {
                return target.StartsWith("*.", StringComparison.Ordinal) ? Unknown(reference) : Named(target, reference);
            }

            if (unfit.Contains(at))
            {
                return Unsaid(reference, !bytes && chains.IsWide(reference.Line) ? "this mypy counts the columns of a line that holds more than ASCII in no way this reader knows" : "mypy's answers for the line are not as many as its names");
            }

            return reference.Kind == CodeEdgeKinds.References ? Annotated(reference, at)
                : reference.Qualifier is { Kind: CodeQualifierKinds.This } ? null
                : reference.Qualifier is null || (PythonChains.WrittenTo(text, at) is { } chain && !chain.Contains('.', StringComparison.Ordinal)) ? Alone(reference)
                : Unknown(reference);
        }

        // A name alone mypy says nothing of is one a function around it declares, else what mypy's records of names say it is where it is written - as Protocol, a base of a class -, else is said: the reader names none of a
        // function's own values. Where a condition mypy answers itself stands before it, one the module gives may be of code the answer leaves out, which mypy never looks at.
        MypyDeclaration? Alone(ExtractReference reference)
            => Around(reference, reference.Name) is { } inner ? inner : reference.Line > condition && (imported.Value.Contains(reference.Name) || answers.DeclarationNamed(module, string.Empty, reference.Name) is { Module: not "builtins" })
                ? Unsaid(reference, "mypy says nothing of it, as of all code that a condition on the version of Python, on the platform or on a type checker's run leaves out")
                : Written(reference, reference.Name) ?? Unsaid(reference, "mypy says nothing of it");

        MypyDeclaration? Unknown(ExtractReference reference) => Unsaid(reference, "it is reached through a value whose type mypy does not know");

        MypyDeclaration? Unsaid(ExtractReference reference, string why)
        {
            if (!reference.Probe)
            {
                var mark = new ExtractDynamic(reference.Line, $"{reference.Name}, bound to nothing: {why}", Untyped);
                marks.TryAdd((mark.Line, mark.Why), mark);
            }

            return null;
        }

        // The declaration of a whole name mypy says; one of a class that declares no such member is none. A name an import gave that mypy could not follow is what its module declares of it beside that import, which
        // stands where the import does not: the function an except ImportError makes.
        MypyDeclaration? Named(string target, ExtractReference reference)
            => answers.DeclarationOf(target) is { } declared ? declared
                : answers.ValueOf(target) is { } value && FileOf(value) is { } file && NamedIn(file)[value.Name].Any() ? value
                : reference.Name.StartsWith("__", StringComparison.Ordinal) ? null
                : Unsaid(reference, $"mypy finds no declaration of {target}");

        // A name of a type expression, which mypy's references say nothing of: a class of a function around it, else as its records of names say.
        MypyDeclaration? Annotated(ExtractReference reference, int at)
        {
            if (PythonChains.WrittenTo(text, at) is not { } written)
            {
                return Unknown(reference);
            }

            if (Around(reference, written) is { } inner)
            {
                return inner;
            }

            return Written(reference, written) ?? Unsaid(reference, "mypy's records hold no such name");
        }

        // What mypy's records say a name is where the reference writes it: of the class whose body it is in, else of the module.
        MypyDeclaration? Written(ExtractReference reference, string written)
        {
            var from = byId[reference.From].FirstOrDefault();
            var body = from is null || (from.Kind == CodeNodeKinds.Member && !reference.Around && from.SubKind is not ("field" or "constant")) ? null
                : from.Kind == CodeNodeKinds.Type ? from
                : from.Parent is { } holder ? byId[holder].FirstOrDefault(node => node.Kind == CodeNodeKinds.Type) : null;

            return answers.DeclarationNamed(module, body is null ? string.Empty : Under(body.Id), written);
        }

        // What a function around the reference declares of the name, of which mypy exports nothing: what stands in a function's body sees the functions' names around it, and no class's.
        MypyDeclaration? Around(ExtractReference reference, string written)
        {
            var from = byId[reference.From].FirstOrDefault();

            for (var around = from is { Kind: CodeNodeKinds.Member, SubKind: not ("field" or "constant" or "module") } && !reference.Around ? from : from?.Parent is { } parent ? byId[parent].FirstOrDefault() : null;
                around is not null;
                around = around.Parent is { } above ? byId[above].FirstOrDefault() : null)
            {
                Work.Step();

                if (around.Kind == CodeNodeKinds.Member && own[$"{Under(around.Id)}.{written}"].Any())
                {
                    return new(module, path, $"{Under(around.Id)}.{written}");
                }
            }

            return null;
        }

        // The reference bound to what is declared: a node of the graph's, or what stands outside the repository.
        ExtractReference Reaching(ExtractReference reference, MypyDeclaration declared)
        {
            if (FileOf(declared) is { } file)
            {
                // A module's name alone names no declaration.
                if (declared.Name.Length == 0)
                {
                    return reference;
                }

                // A name declared more than once - overloads and the function they are of, a property and what sets it, a function of each branch of a condition - is each of them.
                if (NamedIn(file)[declared.Name].ToList() is not [var node, ..] nodes)
                {
                    marks.TryAdd((reference.Line, reference.Name), new(reference.Line, $"{reference.Name}: '{file}' declares it as {declared.Name}, which no declaration of the graph is", CodeGraphResolverMarks.Unplaced));
                    return reference;
                }

                // What is called says whether that makes a value, and no letter its name begins with.
                var called = reference.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates;
                var makes = called && node.Kind == CodeNodeKinds.Type;
                return reference with { Kind = !called ? reference.Kind : makes ? CodeEdgeKinds.Instantiates : CodeEdgeKinds.Calls, Targets = [.. nodes.Select(one => one.Id.Whole())], Constructor = makes ? Constructor(declared) : null };
            }

            // A module of the project's the file's own path gives, which mypy took from its library: what it says is of another.
            var first = declared.Module.Split('.')[0];

            if (held(path, first) is not null)
            {
                _ = Unsaid(reference, $"mypy reads the module {first} from '{declared.Path}', and the file's own path gives the project's");
                return reference;
            }

            return reference with { Targets = [CodeGraphOutside.Of(first, declared.Name.Length > 0 ? $"{declared.Module}.{declared.Name}" : declared.Module)] };
        }

        IReadOnlyList<string> Constructor(MypyDeclaration type)
            => (answers.DeclarationOf($"{type.Module}.{type.Name}.__init__") is { } made && FileOf(made) is { } file ? NamedIn(file)[made.Name].Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal).ToList() : []);

        List<ExtractEdge> Answering()
        {
            var edges = new List<ExtractEdge>();

            foreach (var (called, answering, type) in answers.Answering(module, file => pathOf(file) is not null))
            {
                if (own[type].FirstOrDefault() is { } at && IdOf(called) is { } from && FileOf(answering) is { } file)
                {
                    foreach (var to in NamedIn(file)[answering.Name].Where(node => node.Id.Whole() != from))
                    {
                        edges.Add(new(from, to.Id.Whole(), CodeEdgeKinds.Dispatches, file == path ? to.Start : at.Start));
                    }
                }
            }

            return edges;
        }

        // A class its bases may make a TestCase, as its reader says, is one where mypy finds that among them, whoever declares them.
        ExtractNode Typed(ExtractNode node)
            => node is { TestByType: true, Kind: CodeNodeKinds.Type } && answers.IsBuiltOn(module, Under(node.Id), TestCase) is var tested && tested != node.TestBase ? node with { TestBase = tested } : node;

        string Under(QualifiedName id) => byId[id].FirstOrDefault() is { } node ? NameOf(node, name) : string.Empty;
    }

    /// <summary>The file of <paramref name="declared"/>, by its path from the tree's root; null where the graph links it not.</summary>
    private string? FileOf(MypyDeclaration declared) => pathOf(declared.Path);

    private string? IdOf(MypyDeclaration declared) => FileOf(declared) is { } file ? NamedIn(file)[declared.Name].FirstOrDefault()?.Id.Whole() : null;

    /// <summary>The nodes of the file at <paramref name="path"/> by their names from its module.</summary>
    private ILookup<string, ExtractNode> NamedIn(string path)
    {
        if (!_nodes.TryGetValue(path, out var nodes))
        {
            var extract = extractOf(path) ?? new FileExtract([]);
            var module = ModuleOf(extract);
            _nodes[path] = nodes = Work.Each(extract.Nodes).ToLookup(node => NameOf(node, module), StringComparer.Ordinal);
        }

        return nodes;
    }

    /// <summary>The name the graph gives the module of a file: its one namespace's.</summary>
    private static string ModuleOf(FileExtract extract) => extract.Nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Namespace)?.Qualified.Whole() ?? string.Empty;

    /// <summary>The name of <paramref name="node"/> from its file's module <paramref name="module"/>, the classes and the functions it stands in before it, joined by dots; empty for the module's own.</summary>
    private static string NameOf(ExtractNode node, string module)
    {
        var whole = node.Qualified.Whole();
        return whole.StartsWith($"{module}.", StringComparison.Ordinal) ? whole[(module.Length + 1)..] : string.Empty;
    }
}
