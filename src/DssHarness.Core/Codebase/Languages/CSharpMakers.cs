using System.Globalization;
using System.Runtime.CompilerServices;
using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Where code that names a type makes a value of it, as one compilation binds it: the one owner of it. A <c>new</c> does, and
/// so does what the type is handed to that says it makes one. By its declaration: a type parameter with a <c>new()</c> or a
/// <c>struct</c> constraint; one, or a parameter a <c>typeof</c> is given to, with the annotation by which code says it uses a
/// type's constructors (<see cref="Annotation"/>), which the libraries write for the trimmer; one of a method of code outside
/// the repository that gives a value of it where it was given none (<see cref="ComesOut"/>), as a deserializer does. By what its
/// code does: a type parameter of the repository's own that it hands on to one of these, at any remove, by itself or by what
/// answers it. And by what no declaration says: the few attributes and types of the libraries that make what they are given
/// (<see cref="CSharpLibraries.MakesGiven"/>), a test framework's fixtures first. Any other type parameter - a list's, a task's,
/// a function's - names what it is given and makes none of it, and so does the type a declaration is of, what a static member is
/// named on and any other <c>typeof</c>.
/// </summary>
/// <remarks>
/// What a deserializer gives is filled: whatever the type it is given is of is made with it, at any depth
/// (<c>List&lt;Order&gt;</c>), and so with what a mapper gives and what any other gives that says it reads types by reflection, where any other maker makes that type alone. What a generic's code hands on, its declaration does
/// not say; so the file that declares it shows which of its type parameters are made (<see cref="ExtractSurfaceKinds.Makes"/>),
/// and where that changes every file is bound again. Each name and each type parameter is told once, however many ask: a step
/// each name of the files that declare what is asked of, and one each member of the types that may answer it.
/// </remarks>
internal sealed class CSharpMakers
{
    /// <summary>The attribute's full name: what of a type the code a parameter is of uses by reflection.</summary>
    private const string Annotation = "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute";

    /// <summary>The full name of the attribute by which code says it reads, by reflection, types its signature does not say it uses.</summary>
    private const string Reflecting = "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute";

    /// <summary>The annotation's values that name a constructor: its public one of no parameter, its public ones and the rest (<c>DynamicallyAccessedMemberTypes</c>).</summary>
    private const int Constructors = 0x7;

    private static readonly ConditionalWeakTable<Compilation, CSharpMakers> Held = [];
    private static readonly Fact Yes = new(all: true) { Known = true };
    private static readonly Fact No = new(all: false) { Known = false };

    private readonly Compilation _compilation;
    private readonly Lock _telling = new();
    private readonly Dictionary<ITypeParameterSymbol, Made> _parameters = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<SyntaxNode, Made> _names = [];
    private readonly HashSet<SyntaxTree> _read = [];
    private readonly Dictionary<INamedTypeSymbol, (IReadOnlySet<ISymbol> Own, bool Inherited)> _answered = new(SymbolEqualityComparer.Default);
    private Dictionary<IMethodSymbol, List<IMethodSymbol>>? _answers;

    private CSharpMakers(Compilation compilation) => _compilation = compilation;

    /// <summary>Those of <paramref name="compilation"/>, one for all who ask of it.</summary>
    /// <param name="compilation">A compilation.</param>
    public static CSharpMakers Of(Compilation compilation) => Held.GetValue(compilation, static of => new CSharpMakers(of));

    /// <summary>Whether <paramref name="site"/>, a name <paramref name="model"/> binds to a type, stands where a value of that type is made.</summary>
    /// <param name="model">The model of the file.</param>
    /// <param name="site">The name.</param>
    public bool Makes(SemanticModel model, SyntaxNode site)
    {
        lock (_telling)
        {
            return Told(FactAt(model, site).Makes);
        }
    }

    /// <summary>Whether a value of the type <paramref name="parameter"/> is given is made: by what its declaration says, or by what the repository's code that declares or answers it hands it on to.</summary>
    /// <param name="parameter">A type parameter.</param>
    public bool Makes(ITypeParameterSymbol parameter)
    {
        lock (_telling)
        {
            return Told(FactOf(parameter).Makes);
        }
    }

    /// <summary>Whether what the type <paramref name="parameter"/> is given is of is made with it, at any depth, as a deserializer fills what it gives.</summary>
    /// <param name="parameter">A type parameter.</param>
    public bool Fills(ITypeParameterSymbol parameter)
    {
        lock (_telling)
        {
            return Told(FactOf(parameter).Fills);
        }
    }

    /// <summary>
    /// What a file shows of <paramref name="parameters"/>, those of <paramref name="declared"/>, a type or a method it declares: which are made and
    /// which are filled, by their places; whether it answers another, whose type parameters are made as its are - of a type, whether
    /// one it inherits answers an interface's for it -; and which of its
    /// name it is. Null where none is made and it answers none.
    /// </summary>
    /// <param name="declared">A type or a method.</param>
    /// <param name="parameters">Its type parameters.</param>
    public string? Shown(ISymbol declared, IReadOnlyList<ITypeParameterSymbol> parameters)
    {
        var made = Places(Makes);
        var filled = Places(Fills);
        var answers = Answers(declared);

        return made.Length + filled.Length == 0 && !answers ? null
            : $"{made}/{filled}{(answers ? Answering : string.Empty)} {FileContentHash.HalfOf(FileContentHash.OfText(declared.GetDocumentationCommentId() ?? declared.Name))}";

        bool Answers(ISymbol one)
        {
            lock (_telling)
            {
                return one switch
                {
                    IMethodSymbol method => method.IsGenericMethod && (method.IsOverride || AnsweredBy(method.ContainingType).Own.Contains(method.PartialDefinitionPart ?? method)),
                    INamedTypeSymbol type => AnsweredBy(type).Inherited,
                    _ => false,
                };
            }
        }

        string Places(Func<ITypeParameterSymbol, bool> told)
            => string.Join(',', parameters.Where(told).Select(parameter => parameter.Ordinal.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>What <see cref="Shown"/> says of a method that answers another, and of a type that answers one by what it inherits.</summary>
    internal const string Answering = "!";

    /// <summary>Whether <paramref name="argument"/>, a type's description given to <paramref name="member"/>, is given where a value of the type is made.</summary>
    /// <param name="argument">The argument.</param>
    /// <param name="member">What it is given to.</param>
    public static bool Takes(IArgumentOperation argument, ISymbol? member)
        => CSharpLibraries.MakesGiven(member) || CSharpLibraries.FillsGiven(member) || (argument.Parameter is { } parameter && Annotated(parameter.OriginalDefinition));

    /// <summary>The types a <c>typeof</c> names in <paramref name="value"/>, given somewhere: itself, each of those a conditional, a switch or a <c>??</c> takes one of, or each an array holds.</summary>
    /// <param name="value">A value.</param>
    public static IEnumerable<ITypeSymbol> DescribedBy(IOperation? value)
    {
        var open = new Stack<IOperation?>([value]);

        while (open.TryPop(out var at))
        {
            Work.Step();

            switch (at)
            {
                case ITypeOfOperation described:
                    yield return described.TypeOperand;
                    break;

                case IConversionOperation converted:
                    open.Push(converted.Operand);
                    break;

                case IParenthesizedOperation inner:
                    open.Push(inner.Operand);
                    break;

                case IConditionalOperation either:
                    open.Push(either.WhenFalse);
                    open.Push(either.WhenTrue);
                    break;

                case ICoalesceOperation either:
                    open.Push(either.WhenNull);
                    open.Push(either.Value);
                    break;

                case IArrayCreationOperation { Initializer: { } held }:
                    foreach (var one in held.ElementValues)
                    {
                        open.Push(one);
                    }

                    break;

                case not null when CSharpLater.IsCollection(at):
                    foreach (var one in CSharpLater.ElementsOf(at))
                    {
                        open.Push(one);
                    }

                    break;

                case ISwitchExpressionOperation either:
                    foreach (var arm in either.Arms)
                    {
                        open.Push(arm.Value);
                    }

                    break;
            }
        }
    }

    /// <summary>Whether <paramref name="site"/>, a name of a type, is what a member is named on (<c>Shape.Count()</c>).</summary>
    /// <param name="site">The name.</param>
    public static bool NamedOn(SyntaxNode site) => Whole(site) is { Parent: MemberAccessExpressionSyntax access } on && access.Expression == on;

    /// <summary>
    /// Whether <paramref name="site"/>, a name of a structure, stands where values of it come to be with no constructor run: what an
    /// array a <c>new</c> makes is of, or a <c>default</c>.
    /// </summary>
    /// <param name="site">The name.</param>
    public static bool Holds(SyntaxNode site) => Whole(site).Parent is ArrayCreationExpressionSyntax or StackAllocArrayCreationExpressionSyntax or DefaultExpressionSyntax;

    /// <summary>Whether <paramref name="symbol"/> - a parameter, a field, a property or a type parameter - says that the constructors of the type it is given are used.</summary>
    private static bool Annotated(ISymbol symbol)
        => symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == Annotation
            && attribute.ConstructorArguments is [{ Kind: TypedConstantKind.Enum, Value: int members }] && (members & Constructors) != 0);

    private Made FactOf(ITypeParameterSymbol parameter)
    {
        var of = (parameter.ReducedFrom ?? parameter).OriginalDefinition;

        // The two parts of a partial method are one, said by the part that declares it.
        if (of.DeclaringMethod?.PartialDefinitionPart is { } defined)
        {
            of = defined.TypeParameters[of.Ordinal];
        }

        if (!_parameters.TryGetValue(of, out var fact))
        {
            var said = of.HasConstructorConstraint || of.HasValueTypeConstraint || of.HasUnmanagedTypeConstraint || Annotated(of);
            var outside = CSharpBinder.Outside(of);
            var method = outside ? of.DeclaringMethod : null;
            var given = method is not null && ComesOut(method, of);
            var filled = method is not null && (CSharpLibraries.FillsGiven(method) || (given && (Reflects(method) || CSharpLibraries.Maps(method))));

            _parameters[of] = fact = outside
                ? new Made(said || given || filled || CSharpLibraries.MakesGiven((ISymbol?)method ?? of.DeclaringType) ? Yes : No, filled ? Yes : No)
                : new Made(said ? Yes : new Fact(all: false) { Of = of }, new Fact(all: false) { Of = of, Filling = true });
        }

        return fact;
    }

    /// <summary>Whether <paramref name="method"/>, or the type that declares it, says it reads types by reflection (<see cref="Reflecting"/>), and so fills what it gives.</summary>
    private static bool Reflects(IMethodSymbol method)
        => new ISymbol[] { method, method.ContainingType }.Any(symbol => symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == Reflecting));

    /// <summary>
    /// Whether <paramref name="method"/>, of code outside the repository, gives a value of the type its type parameter
    /// <paramref name="parameter"/> is given where it was given none, so it made it, or had it made: it returns one, at once or as
    /// what a task ends with, or hands one to a function it is given; or its signature says it reads types by reflection
    /// (<see cref="Reflects"/>). Not where what it returns is a place that stands already, by reference, or one of the
    /// few members that give one that stood, or none (<see cref="CSharpLibraries.Stands"/>); nor where it is given what may hold
    /// one - anything of the type, a function that returns one - or what may be one: an <c>object</c> - but a mapper's, which it
    /// makes another of (<see cref="CSharpLibraries.Maps"/>) -, or code it runs that takes nothing, whose exception it may give back; or
    /// code that tells of one whether it is one looked for, which stood before it was asked. An expression is never run on one made.
    /// </summary>
    private static bool ComesOut(IMethodSymbol method, ITypeParameterSymbol parameter)
    {
        var result = method.ReturnType;
        var gives = Is(result is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: [var ended], ContainingNamespace: var within } && within.ToDisplayString() == "System.Threading.Tasks" ? ended : result);

        if (method.ReturnsByRef || method.ReturnsByRefReadonly || CSharpLibraries.Stands(method))
        {
            return false;
        }

        foreach (var given in method.Parameters)
        {
            Work.Step();
            var written = given.Type is INamedTypeSymbol { Name: "Expression", TypeArguments: [INamedTypeSymbol { TypeKind: TypeKind.Delegate }] };
            var type = written ? ((INamedTypeSymbol)given.Type).TypeArguments[0] : given.Type;

            if (type is INamedTypeSymbol { DelegateInvokeMethod: { } invoked })
            {
                if (Of(invoked.ReturnType) || invoked.Parameters.IsEmpty)
                {
                    return false;
                }

                if (!written && invoked.Parameters.Any(taken => Of(taken.Type)))
                {
                    if (invoked.ReturnType.SpecialType == SpecialType.System_Boolean)
                    {
                        return false;
                    }

                    gives = true;
                }
            }
            else if (given.RefKind == RefKind.Out)
            {
                gives |= Of(type);
            }
            else if ((type.SpecialType == SpecialType.System_Object && !CSharpLibraries.Maps(method)) || type.TypeKind == TypeKind.Dynamic || Of(type))
            {
                return false;
            }
        }

        return gives || Reflects(method);

        bool Is(ITypeSymbol type) => SymbolEqualityComparer.Default.Equals(type, parameter);

        bool Of(ITypeSymbol type)
        {
            var open = new Stack<ITypeSymbol>([type]);

            while (open.TryPop(out var at))
            {
                Work.Step();

                if (Is(at))
                {
                    return true;
                }

                if (at is IArrayTypeSymbol array)
                {
                    open.Push(array.ElementType);
                }

                for (var one = at as INamedTypeSymbol; one is not null; one = one.ContainingType)
                {
                    foreach (var argument in one.TypeArguments)
                    {
                        open.Push(argument);
                    }
                }
            }

            return false;
        }
    }

    /// <summary>
    /// What <paramref name="site"/> says: of a type argument, that its type parameter is made and that what it is given to stands
    /// where it is, or that either is filled - out of each list of type arguments in turn, each name told once. An interface of
    /// code outside the repository that says it makes one (<c>IOptions&lt;Order&gt;</c>) is answered by that code, wherever it is named.
    /// </summary>
    private Made FactAt(SemanticModel model, SyntaxNode site)
    {
        var inside = new Stack<(SyntaxNode At, Made Parameter, bool Answered)>();
        Made? fact = null;

        for (var at = site; fact is null;)
        {
            Work.Step();

            if (_names.TryGetValue(at, out fact))
            {
                break;
            }

            var whole = Whole(at);

            if (whole.Parent is not TypeArgumentListSyntax { Parent: GenericNameSyntax generic } list)
            {
                _names[at] = fact = new Made(NamesOnly(model, whole) ? No : Yes, whole.Parent is TypeOfExpressionSyntax described && CSharpLibraries.FillsGiven(TakerOf(GivenTo(model, described))) ? Yes : No);
                break;
            }

            var (parameter, answered) = Given(model, generic, list.Arguments.IndexOf((TypeSyntax)whole));
            inside.Push((at, parameter, answered));

            // A type nested in the generic stands where the whole name does; its static members run what the generic is given.
            SyntaxNode over = generic;

            while (Whole(over) is { Parent: QualifiedNameSyntax qualified } left && qualified.Left == left)
            {
                over = qualified;
            }

            if (NamedOn(over))
            {
                fact = new Made(Yes, No);
                break;
            }

            at = over;
        }

        while (inside.TryPop(out var one))
        {
            var filled = Any(one.Parameter.Fills, fact.Fills);
            _names[one.At] = fact = new Made(Any(one.Answered ? one.Parameter.Makes : Both(one.Parameter.Makes, fact.Makes), filled), filled);
        }

        return fact;
    }

    private static Fact Both(Fact one, Fact other)
        => one.Known == false || other.Known == false ? No : one.Known == true ? other : other.Known == true ? one : new Fact(all: true) { Needs = [one, other] };

    private static Fact Any(Fact one, Fact other)
        => one.Known == true || other.Known == true ? Yes : one.Known == false ? other : other.Known == false ? one : new Fact(all: false) { Needs = [one, other] };

    /// <summary>What is said of the type argument <paramref name="at"/> <paramref name="generic"/> is given: by each declaration its compiler takes it for; and whether code outside the repository answers what it is given to.</summary>
    private (Made Parameter, bool Answered) Given(SemanticModel model, GenericNameSyntax generic, int at)
    {
        var info = CSharpBinder.Named(model, generic);
        var made = new Made(No, No);
        var answered = false;

        foreach (var symbol in info.Symbol is { } bound ? [bound] : info.CandidateSymbols)
        {
            // An attribute's name is bound to the constructor that makes it.
            var parameters = symbol switch
            {
                IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: var type } => type.TypeParameters,
                IMethodSymbol method => method.TypeParameters,
                INamedTypeSymbol type => type.TypeParameters,
                _ => [],
            };

            if (at < parameters.Length)
            {
                var one = FactOf(parameters[at]);
                made = new Made(Any(made.Makes, one.Makes), Any(made.Fills, one.Fills));
                answered |= symbol is INamedTypeSymbol { TypeKind: TypeKind.Interface } face && CSharpBinder.Outside(face);
            }
        }

        return (made, answered);
    }

    /// <summary>Whether <paramref name="fact"/> holds: what it needs is gone through to its end by a list of its own, and each that holds tells those that need it.</summary>
    private bool Told(Fact fact)
    {
        if (fact.Known is { } known)
        {
            return known;
        }

        var met = new List<Fact> { fact };
        var missing = new Dictionary<Fact, int> { [fact] = 0 };
        var asking = new Dictionary<Fact, List<Fact>>();
        var held = new Stack<Fact>();

        for (var next = 0; next < met.Count; next++)
        {
            var at = met[next];
            var needs = NeedsOf(at);
            missing[at] = at.All ? needs.Count : 1;

            foreach (var need in needs)
            {
                Work.Step();

                if (need.Known == false)
                {
                    continue;
                }

                (asking.TryGetValue(need, out var by) ? by : asking[need] = []).Add(at);

                if (missing.TryAdd(need, 0))
                {
                    if (need.Known == true)
                    {
                        held.Push(need);
                    }
                    else
                    {
                        met.Add(need);
                    }
                }
            }
        }

        while (held.TryPop(out var holds))
        {
            foreach (var by in asking.GetValueOrDefault(holds) ?? [])
            {
                Work.Step();

                if (--missing[by] == 0)
                {
                    by.Known = true;
                    held.Push(by);
                }
            }
        }

        foreach (var one in met)
        {
            one.Known ??= false;
            one.Needs = [];
        }

        return fact.Known == true;
    }

    /// <summary>
    /// What <paramref name="fact"/> needs: of a type parameter, what each file that declares it hands it on to, and, of one of a member
    /// others answer, what each that does makes of its own. One of a member that has no code and that nothing the compilation reads
    /// answers is told by its signature alone, as a library's is (<see cref="ComesOut"/>).
    /// </summary>
    private IReadOnlyList<Fact> NeedsOf(Fact fact)
    {
        if (fact is { Of: { } parameter, Asked: false })
        {
            fact.Asked = true;
            var method = parameter.DeclaringMethod;

            foreach (var part in new ISymbol?[] { (ISymbol?)method ?? parameter.DeclaringType, method?.PartialImplementationPart }.OfType<ISymbol>())
            {
                foreach (var tree in part.DeclaringSyntaxReferences.Select(reference => reference.SyntaxTree))
                {
                    Read(tree, parameter);
                }
            }

            if (method is { IsStatic: false } or { IsAbstract: true } && (method.IsAbstract || method.IsVirtual || method.IsOverride))
            {
                var answers = AnswersOf(method);
                fact.Needs.AddRange(answers.Select(answer => FactOf(answer.TypeParameters[parameter.Ordinal])).Select(made => fact.Filling ? made.Fills : made.Makes));

                if (answers.Count == 0 && method.IsAbstract && !fact.Filling && ComesOut(method, parameter))
                {
                    fact.Needs.Add(Yes);
                }
            }
        }

        return fact.Needs;
    }

    /// <summary>Each generic method of the repository's the compilation reads that answers <paramref name="method"/>: overrides it, or is what a type answers an interface's with.</summary>
    private List<IMethodSymbol> AnswersOf(IMethodSymbol method)
        => [.. new[] { _compilation }.Concat(_compilation.References.OfType<CompilationReference>().Select(reference => reference.Compilation))
            .SelectMany(compilation => Of(compilation).Answers().GetValueOrDefault(method) ?? []).Distinct<IMethodSymbol>(SymbolEqualityComparer.Default)];

    private Dictionary<IMethodSymbol, List<IMethodSymbol>> Answers()
    {
        if (Volatile.Read(ref _answers) is { } held)
        {
            return held;
        }

        var answers = new Dictionary<IMethodSymbol, List<IMethodSymbol>>(SymbolEqualityComparer.Default);
        var open = new Stack<INamespaceOrTypeSymbol>([_compilation.Assembly.GlobalNamespace]);

        while (open.TryPop(out var at))
        {
            Work.Step();

            foreach (var inner in at is INamespaceSymbol space ? space.GetMembers() : at.GetTypeMembers().Cast<INamespaceOrTypeSymbol>())
            {
                open.Push(inner);
            }

            if (at is not INamedTypeSymbol type)
            {
                continue;
            }

            foreach (var method in Work.Each(type.GetMembers()).OfType<IMethodSymbol>().Where(method => method is { IsGenericMethod: true, OverriddenMethod: not null }))
            {
                Add(method.OverriddenMethod!, method);
            }

            foreach (var (asked, answer) in CSharpBinder.Mapped(type, contract => !CSharpBinder.Outside(contract)))
            {
                if (asked is IMethodSymbol { IsGenericMethod: true } method && answer is IMethodSymbol by)
                {
                    Add(method, by);
                }
            }
        }

        return Interlocked.CompareExchange(ref _answers, answers, null) ?? answers;

        void Add(IMethodSymbol asked, IMethodSymbol answer)
        {
            if (!CSharpBinder.Outside(answer))
            {
                (answers.TryGetValue(asked.OriginalDefinition, out var those) ? those : answers[asked.OriginalDefinition] = []).Add(answer.OriginalDefinition);
            }
        }
    }

    /// <summary>
    /// The methods of <paramref name="type"/> that answer a generic one of an interface of the repository's for it, and whether one it
    /// inherits does, which no word of that method's says; told once a type, in a step each member of each interface it lists.
    /// </summary>
    private (IReadOnlySet<ISymbol> Own, bool Inherited) AnsweredBy(INamedTypeSymbol type)
    {
        if (!_answered.TryGetValue(type, out var told))
        {
            var answers = CSharpBinder.Mapped(type, contract => !CSharpBinder.Outside(contract)).Where(pair => pair.Asked is IMethodSymbol { IsGenericMethod: true }).Select(pair => pair.Answer.OriginalDefinition).ToHashSet<ISymbol>(SymbolEqualityComparer.Default);
            _answered[type] = told = (answers, answers.Any(answer => !SymbolEqualityComparer.Default.Equals(answer.ContainingType, type)));
        }

        return told;
    }

    /// <summary>Holds of each type parameter the file <paramref name="tree"/> hands on - as a type argument, by a <c>typeof</c>, or in the type a <c>new()</c> takes from where it stands - what it is handed to, once a file.</summary>
    private void Read(SyntaxTree tree, ITypeParameterSymbol asked)
    {
        if (!_read.Add(tree))
        {
            return;
        }

        var compilation = _compilation.ContainsSyntaxTree(tree) ? _compilation
            : (asked.ContainingAssembly as ISourceAssemblySymbol)?.Compilation is { } its && its.ContainsSyntaxTree(tree) ? its
            : _compilation.References.OfType<CompilationReference>().Select(reference => reference.Compilation).FirstOrDefault(other => other.ContainsSyntaxTree(tree));

        if (compilation is null)
        {
            return;
        }

        var root = tree.GetRoot();
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var parameter in root.DescendantNodes().OfType<TypeParameterSyntax>())
        {
            Work.Step();
            names.Add(parameter.Identifier.ValueText);
        }

        var model = compilation.GetSemanticModel(tree);

        foreach (var node in root.DescendantNodes())
        {
            Work.Step();

            if (node is IdentifierNameSyntax name && names.Contains(name.Identifier.ValueText) && Whole(name).Parent is TypeArgumentListSyntax or TypeOfExpressionSyntax
                && model.GetSymbolInfo(name).Symbol is ITypeParameterSymbol handed)
            {
                Needs(handed, FactAt(model, name));
            }
            else if (node is ImplicitObjectCreationExpressionSyntax && model.GetTypeInfo(node).Type is INamedTypeSymbol made)
            {
                foreach (var (type, fact) in Within(made))
                {
                    if (type is ITypeParameterSymbol within)
                    {
                        Needs(within, fact);
                    }
                }
            }
        }

        void Needs(ITypeParameterSymbol parameter, Made made)
        {
            if (CSharpBinder.Outside(parameter))
            {
                return;
            }

            var fact = FactOf(parameter);

            if (fact.Makes.Known is null)
            {
                fact.Makes.Needs.Add(made.Makes);
            }

            if (fact.Fills.Known is null)
            {
                fact.Fills.Needs.Add(made.Fills);
            }
        }
    }

    /// <summary>Each type the made <paramref name="type"/>, or one it is built on, is given, at any depth, with whether it is made there.</summary>
    private IEnumerable<(ITypeSymbol Type, Made Made)> Within(INamedTypeSymbol type)
    {
        var open = new Stack<(INamedTypeSymbol Type, Made Made)>();

        for (var of = type; of is not null; of = of.BaseType)
        {
            open.Push((of, new Made(Yes, No)));
        }

        while (open.TryPop(out var at))
        {
            for (var of = at.Type; of is not null; of = of.ContainingType)
            {
                for (var index = 0; index < of.TypeArguments.Length; index++)
                {
                    Work.Step();
                    var parameter = FactOf(of.TypeParameters[index]);
                    var filled = Any(parameter.Fills, at.Made.Fills);
                    var made = new Made(Any(Both(parameter.Makes, at.Made.Makes), filled), filled);
                    var given = of.TypeArguments[index];

                    while (given is IArrayTypeSymbol array)
                    {
                        given = array.ElementType;
                    }

                    yield return (given, made);

                    if (given is INamedTypeSymbol named && made.Makes.Known != false)
                    {
                        open.Push((named, made));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Each type a value of which is made with what <paramref name="made"/> makes, a call or a <c>new</c> as its compiler binds it,
    /// whether or not a word there names it: each type argument of the member it calls whose type parameter is made, and what
    /// each such, and the type a <c>new</c> makes with those it is built on, is given in turn.
    /// </summary>
    /// <param name="made">What makes them: a method called, or the type a <c>new</c> makes.</param>
    public IReadOnlyList<INamedTypeSymbol> MadeWith(ISymbol made)
    {
        lock (_telling)
        {
            var types = new List<INamedTypeSymbol>();

            if (made is INamedTypeSymbol type)
            {
                Add(Within(type));
            }
            else if (made is IMethodSymbol method)
            {
                for (var index = 0; index < method.TypeArguments.Length; index++)
                {
                    var given = method.TypeArguments[index];
                    var parameter = FactOf(method.TypeParameters[index]);

                    while (given is IArrayTypeSymbol array)
                    {
                        given = array.ElementType;
                    }

                    if (given is not INamedTypeSymbol named || !Told(parameter.Makes))
                    {
                        continue;
                    }

                    types.Add(named);
                    var filled = Told(parameter.Fills);
                    Add(Within(named).Where(one => !filled || one.Type is INamedTypeSymbol).Select(one => filled ? (one.Type, new Made(Yes, Yes)) : one));
                }
            }

            return types;

            void Add(IEnumerable<(ITypeSymbol Type, Made Made)> within) => types.AddRange(within.Where(one => Told(one.Made.Makes)).Select(one => one.Type).OfType<INamedTypeSymbol>());
        }
    }

    /// <summary>The whole of the type <paramref name="site"/> names a part of: with what qualifies it, and as a nullable, an array, a pointer, a reference or a tuple is of it.</summary>
    private static SyntaxNode Whole(SyntaxNode site)
    {
        var type = site;

        while (type.Parent is { } around && around switch
        {
            QualifiedNameSyntax qualified => qualified.Right == type,
            MemberAccessExpressionSyntax access => access.Name == type,
            AliasQualifiedNameSyntax alias => alias.Name == type,
            NullableTypeSyntax nullable => nullable.ElementType == type,
            ArrayTypeSyntax array => array.ElementType == type,
            PointerTypeSyntax pointer => pointer.ElementType == type,
            RefTypeSyntax reference => reference.Type == type,
            ScopedTypeSyntax scoped => scoped.Type == type,
            TupleElementSyntax part => part.Type == type,
            TupleTypeSyntax => true,
            _ => false,
        })
        {
            type = around;
        }

        return type;
    }

    /// <summary>
    /// Whether <paramref name="type"/>, a type as it is written whole (<see cref="Whole"/>) and no type argument, stands where it
    /// makes no value of it (<see cref="ExtractReference.MakesNone"/>): the type a declaration is of - a parameter's, a
    /// return's, a field's, a property's, an event's or a variable's type, a local's, a loop's, a catch's, an <c>out</c> one's, a
    /// query's range variable's; the type a cast, an <c>as</c>, an <c>is</c> or a pattern gives or tests a value as; what a
    /// static member, or a type nested in it, is named on; a constraint; what an array a <c>new</c> makes is of, and
    /// a <c>default</c>, which run no constructor (<see cref="Holds"/>); and a <c>typeof</c>, but one given where a value of it is made.
    /// </summary>
    private static bool NamesOnly(SemanticModel model, SyntaxNode type)
    {
        return type.Parent switch
        {
            MemberAccessExpressionSyntax access => access.Expression == type,
            QualifiedNameSyntax qualified => qualified.Left == type,
            TypeOfExpressionSyntax described => !Describes(model, described),
            ArrayCreationExpressionSyntax or StackAllocArrayCreationExpressionSyntax or DefaultExpressionSyntax or SizeOfExpressionSyntax => true,
            TypeConstraintSyntax => true,
            ParameterSyntax parameter => parameter.Type == type,
            VariableDeclarationSyntax declaration => declaration.Type == type,
            MethodDeclarationSyntax method => method.ReturnType == type,
            LocalFunctionStatementSyntax function => function.ReturnType == type,
            DelegateDeclarationSyntax declared => declared.ReturnType == type,
            OperatorDeclarationSyntax operation => operation.ReturnType == type,
            ConversionOperatorDeclarationSyntax conversion => conversion.Type == type,
            ParenthesizedLambdaExpressionSyntax lambda => lambda.ReturnType == type,
            BasePropertyDeclarationSyntax property => property.Type == type,
            ForEachStatementSyntax loop => loop.Type == type,
            CatchDeclarationSyntax caught => caught.Type == type,
            DeclarationExpressionSyntax declared => declared.Type == type,
            FromClauseSyntax clause => clause.Type == type,
            JoinClauseSyntax clause => clause.Type == type,
            CastExpressionSyntax cast => cast.Type == type,
            BinaryExpressionSyntax binary => binary.Right == type && (binary.IsKind(SyntaxKind.AsExpression) || binary.IsKind(SyntaxKind.IsExpression)),
            DeclarationPatternSyntax pattern => pattern.Type == type,
            TypePatternSyntax pattern => pattern.Type == type,
            ConstantPatternSyntax pattern => pattern.Expression == type,
            RecursivePatternSyntax pattern => pattern.Type == type,
            _ => false,
        };
    }

    /// <summary>Whether a value of the type <paramref name="described"/> names is made where it is given: an argument of a parameter, or what a field or a property is given, that says so.</summary>
    private static bool Describes(SemanticModel model, TypeOfExpressionSyntax described)
    {
        var given = GivenTo(model, described);

        return given switch
        {
            IArgumentOperation argument => Takes(argument, TakerOf(argument)),
            ISimpleAssignmentOperation { Target: IMemberReferenceOperation target } => CSharpLibraries.MakesGiven(target.Member.ContainingType) || Annotated(target.Member.OriginalDefinition),
            _ => false,
        };
    }

    /// <summary>What a type's description is given to: an argument, a store or other code, past the conversions, the choices and the arrays it is given through.</summary>
    private static IOperation? GivenTo(SemanticModel model, TypeOfExpressionSyntax described)
    {
        var at = model.GetOperation(described)?.Parent;

        while (at is IConversionOperation or IParenthesizedOperation or IConditionalOperation or ICoalesceOperation or ISwitchExpressionArmOperation or ISwitchExpressionOperation
            or IArrayInitializerOperation or IArrayCreationOperation || CSharpLater.IsCollection(at))
        {
            Work.Step();
            at = at.Parent;
        }

        return at;
    }

    /// <summary>The method or the constructor <paramref name="given"/>, an argument, is given to; null of anything else.</summary>
    private static IMethodSymbol? TakerOf(IOperation? given)
        => given is IArgumentOperation argument ? (argument.Parent as IInvocationOperation)?.TargetMethod ?? (argument.Parent as IObjectCreationOperation)?.Constructor : null;

    /// <summary>What is asked of one type parameter, or of one name: that a value of it is made, and that what it is of is made with it.</summary>
    private sealed record Made(Fact Makes, Fact Fills);

    /// <summary>One thing asked: whether all it needs holds, or any of it.</summary>
    private sealed class Fact(bool all)
    {
        public bool All { get; } = all;

        /// <summary>Whether it holds; null while it is not told.</summary>
        public bool? Known { get; set; }

        /// <summary>The type parameter of the repository's it is of; null of a place.</summary>
        public ITypeParameterSymbol? Of { get; init; }

        /// <summary>Whether, of a type parameter, it is that what it is given is filled.</summary>
        public bool Filling { get; init; }

        /// <summary>Whether what it needs was looked for.</summary>
        public bool Asked { get; set; }

        public List<Fact> Needs { get; set; } = [];
    }
}
