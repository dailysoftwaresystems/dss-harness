using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How a test framework finds the member a data source of a test names by its name, as the framework's own code finds it
/// as it runs - read from its assemblies of the releases <see cref="CSharpLibraries.DataLines"/> names.
/// </summary>
public enum CSharpDataRule
{
    /// <summary>
    /// xUnit v2's MemberData: on the type its MemberType says, else the type that declares the test, then each type that one
    /// is built on, nearest first - a public property named so, else a public field, else a method of any access whose
    /// parameters take the arguments it is given, one for each; each of the three found where it is declared nearest, and
    /// used only where it is static. Where no method named so at a type takes them and one there has a default, v2 gives up:
    /// no method past it.
    /// </summary>
    XunitTwo,

    /// <summary>
    /// xUnit v3's MemberData: as v2's, but where MemberType says no type on each class that runs the test - the one that
    /// declares it and each built on it, as a runner reflects the test of each; a property and a method on the interfaces
    /// those have after the types they are built on - each interface's together, as v3 asks them one by one in reflection's
    /// own order (xunit.v3.core's <c>MemberDataAttributeBase.GetTypesForMemberResolution</c>), which no source says; and a
    /// method whose parameters take the arguments it is given and give each after them a default - where more than one at
    /// one type does, the one of as many parameters as arguments, and none where none is.
    /// </summary>
    XunitThree,

    /// <summary>
    /// MSTest's DynamicData of the line whose kinds of source are a property and a method alone: the property, else the
    /// method of no parameters, the kind it says, declared by the type it says, else the type that declares the test - that
    /// type alone - and static; none where more than one method is named so.
    /// </summary>
    MSTest,

    /// <summary>
    /// xUnit v3's SkipUnless and SkipWhen, of a test's attribute or a data attribute's, which its runner reads as it runs the
    /// test: a public property of a public getter, on the type SkipType says, else on the class that runs the test - the one
    /// that declares it and each built on it, as for MemberData - found where it is declared nearest on that type and the types
    /// it is built on, and used only where it is static (xunit.v3.core's <c>XunitTestRunnerBaseContext.SafeGetRuntimeSkipReason</c>:
    /// <c>SkipType ?? TestCase.TestClass.Class</c>, <c>GetProperty</c> public, static, the hierarchy flattened).
    /// </summary>
    XunitSkip,
}

/// <summary>Where an argument of an attribute stands, as its compiler reads it (<see cref="CSharpDataName"/>).</summary>
/// <param name="Parameter">The place of the constructor's parameter it is given to; none (-1) of a named one.</param>
/// <param name="Property">The property or field a named one sets; none of a constructor's.</param>
/// <param name="Item">The place of the item among an array's that holds it; none (-1) where it is no array's.</param>
internal readonly record struct CSharpDataArgument(int Parameter, string? Property, int Item);

/// <summary>A name an attribute of a test gives a member by (<see cref="CSharpDataSource.NamesOf"/>), and how the member is found.</summary>
/// <param name="Name">The name.</param>
/// <param name="At">Where the argument that gives it stands.</param>
/// <param name="Source">What finds the member by its framework's rule, its name given; none where no rule is read.</param>
/// <param name="TypedBy">
/// Of a name a framework's property gives beside a test's cases (<see cref="CSharpMarks.TypedBy"/>), the property that says
/// the type it is on; none of a name of the cases.
/// </param>
internal sealed record CSharpDataName(string Name, CSharpDataArgument At, CSharpDataSource? Source, string? TypedBy)
{
    /// <summary>
    /// Where it is found by its name because its framework's assembly tells no release it is of (<see cref="CSharpLibraries.Untold"/>),
    /// why: a doubt, said; null otherwise.
    /// </summary>
    public string? Untold { get; init; }

    /// <summary>
    /// Whether what it finds only may be what its attribute names (<see cref="ExtractReference.Perhaps"/>): found by its name
    /// where no rule of its framework is read, or a text given an attribute of a constructor of its own, which nothing
    /// says is a name. Never of the member a framework's own attribute names, found by its rule.
    /// </summary>
    public bool Perhaps => Source is null || Text;

    /// <summary>Whether it is a text an attribute of a constructor of its own is given, which may be a name or not.</summary>
    public bool Text { get; init; }
}

/// <summary>What a data source finds (<see cref="CSharpDataSources.Find"/>).</summary>
/// <param name="Found">Each member it may find, once.</param>
/// <param name="Perhaps">
/// Those of them nothing read says it finds: of several that fit alike, which its framework takes by reflection's own
/// order; and what a class that runs no test of its own finds, where each class built on it finds another.
/// </param>
internal readonly record struct CSharpDataFound(IReadOnlyList<ISymbol> Found, IReadOnlyList<ISymbol> Perhaps)
{
    /// <summary>Nothing found.</summary>
    public static CSharpDataFound None { get; } = new([], []);
}

/// <summary>
/// What a data attribute of a test says, as its compiler reads the attribute, of the member its framework finds by a name
/// (<see cref="CSharpDataRule"/>).
/// </summary>
/// <param name="Rule">How its framework finds the member.</param>
/// <param name="Name">
/// The member's name its framework's own constructor is given; none of an attribute of a constructor of its own, whose
/// arguments give the names (<see cref="NamesOf"/>).
/// </param>
/// <param name="Arguments">
/// The type of each argument the member is given - none of a null - as the runner gives them; none where the attribute's
/// constructor tells not which they are, so a method of any parameters may take them.
/// </param>
/// <param name="Said">The type the attribute says the member is of; none where it says none.</param>
/// <param name="Declaring">The type that declares the test.</param>
/// <param name="Kind">Of MSTest's: the kind of member it says, as its enumeration's value - 0 a property, 1 a method; none where its constructor tells not.</param>
/// <param name="Compilation">The compilation of the test's file, whose conversions say what a parameter takes.</param>
internal sealed record CSharpDataSource(CSharpDataRule Rule, string? Name, IReadOnlyList<ITypeSymbol?>? Arguments, INamedTypeSymbol? Said, INamedTypeSymbol? Declaring, int? Kind, Compilation Compilation)
{
    /// <summary>
    /// Each name <paramref name="data"/>, an attribute of a test <paramref name="declaring"/> declares or of that type, gives a
    /// member by, as its compiler reads the attribute - the one owner of which of its arguments name one, read alike for a
    /// test of the attribute's own project and for one another project's class runs:
    /// <list type="bullet">
    /// <item>of a framework's own data attribute whose rule is read (<see cref="CSharpLibraries.DataSourceAttributes"/>), the
    /// member its constructor names, which its rule finds;</item>
    /// <item>of any other, each text among its constructor's arguments and its named ones - each item of an array - that may
    /// be a member's name, found by the rule of the framework's data attribute it is built on where it is built on one, else
    /// by its name on the type it says; never what a framework's property says to a reader (<see cref="CSharpMarks.IsText"/>);</item>
    /// <item>of every attribute, the member a framework's property names beside its cases (<see cref="CSharpMarks.TypedBy"/>):
    /// xUnit v3's SkipUnless and SkipWhen by its rule (<see cref="CSharpDataRule.XunitSkip"/>), on the type SkipType says
    /// where it says one, where the class that declares the property is of a release that rule was read of
    /// (<see cref="CSharpLibraries.Reads"/>); MSTest's DynamicDataDisplayName, and xUnit v3's of another release, by its name
    /// on the type its property says, else the test's.</item>
    /// </list>
    /// A property is a framework's where one of the frameworks' attribute types declares the one the compiler binds the named
    /// argument to (<see cref="CSharpLibraries.DeclaresTestProperties"/>), so a property of the repository's own attribute of
    /// one of those names is read as any other; and the type a named argument says - MemberType, SkipType - is the one the
    /// framework looks on only by that rule too (<see cref="IsFrameworks"/>, <see cref="FrameworkNamed"/>), one that hides the
    /// framework's saying none. What the chains of bases of the attribute's class answer is read of <paramref name="bases"/>.
    /// </summary>
    internal static IEnumerable<CSharpDataName> NamesOf(AttributeData data, INamedTypeSymbol? declaring, Compilation compilation, CSharpBases bases)
    {
        var source = Of(data, declaring, compilation, bases);
        var untold = source is null ? UntoldOf(data.AttributeClass, bases) : null;

        if (source?.Name is { } name)
        {
            var parameters = data.AttributeConstructor?.Parameters ?? [];
            var at = 0;

            while (at < parameters.Length && parameters[at].Type.SpecialType != SpecialType.System_String)
            {
                at++;
            }

            yield return new CSharpDataName(name, new CSharpDataArgument(at, null, -1), source, null);
        }
        else
        {
            for (var at = 0; at < data.ConstructorArguments.Length; at++)
            {
                foreach (var (text, item) in TextsOf(data.ConstructorArguments[at], -1))
                {
                    yield return Named(text, new CSharpDataArgument(at, null, item));
                }
            }
        }

        foreach (var (property, value) in data.NamedArguments)
        {
            Work.Step();
            var framework = IsFrameworks(data, property, bases, out var owner);

            if (framework && CSharpMarks.TypedBy(property) is { } by)
            {
                if (value.Value is string beside && SyntaxFacts.IsValidIdentifier(beside))
                {
                    var said = FrameworkNamed(data, by, bases)?.Value as INamedTypeSymbol;
                    var besides = CSharpMarks.RuleBeside(property);
                    var rule = besides is { } read && CSharpLibraries.Reads(read, owner) ? read : (CSharpDataRule?)null;
                    yield return new CSharpDataName(beside, new CSharpDataArgument(-1, property, -1), rule is { } found ? new CSharpDataSource(found, beside, null, said, declaring, null, compilation) : null, by)
                    {
                        Untold = rule is null && besides is { } unread ? CSharpLibraries.Untold(unread, owner) : null,
                    };
                }

                continue;
            }

            if (source?.Name is not null || (framework && CSharpMarks.IsText(property)))
            {
                continue;
            }

            foreach (var (text, item) in TextsOf(value, -1))
            {
                yield return Named(text, new CSharpDataArgument(-1, property, item));
            }
        }

        CSharpDataName Named(string text, CSharpDataArgument at) => new(text, at, source is null ? null : source with { Name = text }, null) { Untold = untold, Text = true };

        // Each text of the constant that may be a member's name, with the place of the item of the outermost array that holds it.
        static IEnumerable<(string Text, int Item)> TextsOf(TypedConstant constant, int item)
        {
            Work.Step();

            if (constant.Kind == TypedConstantKind.Array)
            {
                for (var at = 0; !constant.IsNull && at < constant.Values.Length; at++)
                {
                    foreach (var text in TextsOf(constant.Values[at], item < 0 ? at : item))
                    {
                        yield return text;
                    }
                }
            }
            else if (constant.Value is string text && SyntaxFacts.IsValidIdentifier(text))
            {
                yield return (text, item);
            }
        }

    }

    /// <summary>
    /// Whether the named argument <paramref name="property"/> of <paramref name="data"/> sets a framework's own property - the
    /// one its compiler binds the name to, the nearest property or field of the name of the attribute's class and the classes
    /// it is built on (<paramref name="owner"/> the type that declares it, as its definition, kept by <paramref name="bases"/>:
    /// <see cref="CSharpBases.Declaring"/>), declared by one of the frameworks' attribute types
    /// (<see cref="CSharpLibraries.DeclaresTestProperties"/>) - which the framework reads; a property of the repository's own
    /// attribute that hides one of those names is not. The one owner of which named arguments a framework reads.
    /// </summary>
    internal static bool IsFrameworks(AttributeData data, string property, CSharpBases bases, out INamedTypeSymbol? owner)
    {
        owner = bases.Declaring(data.AttributeClass, property);
        return CSharpLibraries.DeclaresTestProperties(owner);
    }

    /// <summary>
    /// The value <paramref name="data"/> gives its framework's own property <paramref name="property"/> by a named argument
    /// (<see cref="IsFrameworks"/>); none where it gives none, or the name sets a property of the repository's own attribute.
    /// </summary>
    internal static TypedConstant? FrameworkNamed(AttributeData data, string property, CSharpBases bases)
    {
        foreach (var (name, value) in data.NamedArguments)
        {
            Work.Step();

            if (name == property)
            {
                return IsFrameworks(data, property, bases, out _) ? value : null;
            }
        }

        return null;
    }

    /// <summary>
    /// What <paramref name="data"/>, an attribute of a test <paramref name="declaring"/> declares, says of its data source, where
    /// it is built on an attribute of a framework whose rule is read of the release the compilation binds it to
    /// (<see cref="CSharpLibraries.DataSources"/>, <see cref="CSharpLibraries.DataLines"/>); none otherwise.
    /// </summary>
    private static CSharpDataSource? Of(AttributeData data, INamedTypeSymbol? declaring, Compilation compilation, CSharpBases bases)
    {
        if (RuleOf(data.AttributeClass, bases) is not { } rule)
        {
            return null;
        }

        var own = CSharpLibraries.IdOf(data.AttributeClass) is { } id && CSharpLibraries.DataSourceAttributes.Contains(id);

        if (rule == CSharpDataRule.MSTest)
        {
            string? name = null;
            INamedTypeSymbol? said = null;
            int? kind = null;

            for (var at = 0; own && at < data.ConstructorArguments.Length && at < (data.AttributeConstructor?.Parameters.Length ?? 0); at++)
            {
                var given = data.ConstructorArguments[at];

                switch (data.AttributeConstructor!.Parameters[at].Type)
                {
                    case { SpecialType: SpecialType.System_String }:
                        name = given.Value as string;
                        break;

                    case { TypeKind: TypeKind.Enum }:
                        kind = given.Value as int?;
                        break;

                    case var type when CSharpLibraries.IdOf(type) == CSharpLibraries.TypeType:
                        said = given.Value as INamedTypeSymbol;
                        break;
                }
            }

            return new CSharpDataSource(rule, name, null, said, declaring, kind, compilation);
        }

        var memberType = FrameworkNamed(data, CSharpMarks.MemberType, bases)?.Value as INamedTypeSymbol;

        return own && data.ConstructorArguments is [{ Value: string named }, { Kind: TypedConstantKind.Array } arguments]
            ? new CSharpDataSource(rule, named, [.. arguments.Values.Select(argument => argument.IsNull ? null : argument.Type)], memberType, declaring, null, compilation)
            : new CSharpDataSource(rule, null, null, memberType, declaring, null, compilation);
    }

    /// <summary>
    /// The rule of the first of <paramref name="type"/> and the types it is built on that a framework's data sources are read
    /// by (<see cref="CSharpBases.FirstUp{T}"/>), where its assembly is of a release that rule was read of
    /// (<see cref="CSharpLibraries.Reads"/>); none where none is, or it is of another release.
    /// </summary>
    private static CSharpDataRule? RuleOf(INamedTypeSymbol? type, CSharpBases bases)
        => bases.FirstUp(type, CSharpLibraries.DataSources) is (INamedTypeSymbol at, _, var rule) && CSharpLibraries.Reads(rule, at) ? rule : null;

    /// <summary>
    /// Why the rule of the first of <paramref name="type"/> and the types it is built on that a framework's data sources are read
    /// by is not read where its assembly tells no release it is of (<see cref="CSharpLibraries.Untold"/>); none otherwise.
    /// </summary>
    private static string? UntoldOf(INamedTypeSymbol? type, CSharpBases bases)
        => bases.FirstUp(type, CSharpLibraries.DataSources) is (INamedTypeSymbol at, _, var rule) ? CSharpLibraries.Untold(rule, at) : null;
}

/// <summary>
/// Finds the member a data source names (<see cref="CSharpDataSource"/>) as its framework does as it runs, over the classes
/// each compilation declares. xUnit v3's own-type finding is each class's that runs the test - the one that declares it and
/// each built on it - read once per class that may find otherwise: one that declares a member of the name, or gives itself an
/// interface that does; every other finds what the nearest such one above it finds. Those of a name are kept in the order a
/// walk of the classes enters them, each with where it stands among them, so the ones below a class are a range of them,
/// found with no search (<see cref="Classes.Below"/>); what each class finds of a source is kept, found from what the class it
/// is built on finds of it (<see cref="Nearest"/>), so a chain is read once a source. So the work is the classes' and members'
/// count, what is found, and of each name asked, at most each class once.
/// </summary>
internal sealed class CSharpDataSources
{
    /// <summary>Held while an answer is told or kept: the files of a bind that ask are read and bound side by side, and each answer is told once.</summary>
    private readonly Lock _telling = new();

    private readonly Dictionary<Compilation, Classes> _compilations = [];

    /// <summary>What the chains of bases the finder reads answer, kept for every file the binder reads.</summary>
    private readonly CSharpBases _bases;

    /// <summary>The types a compilation declares in the files the finder looks over.</summary>
    private readonly Func<Compilation, IEnumerable<INamedTypeSymbol>> _declared;

    /// <summary>Whether a tree is of a file the finder looks over.</summary>
    private readonly Func<SyntaxTree, bool> _looked;

    /// <summary>The finder over what <paramref name="declared"/> gives of a compilation, asked of one once, the first time what it declares decides an answer: a bind that asks nothing of one goes through none of its types.</summary>
    /// <param name="declared">The types a compilation declares in the files looked over.</param>
    /// <param name="looked">Whether a tree is of one of those files.</param>
    /// <param name="bases">What the chains of bases of the binder's types answer, kept for every file it reads.</param>
    internal CSharpDataSources(Func<Compilation, IEnumerable<INamedTypeSymbol>> declared, Func<SyntaxTree, bool> looked, CSharpBases bases)
        => (_declared, _looked, _bases) = (declared, looked, bases);

    /// <summary>The classes <paramref name="compilation"/> declares, gone through the first time they are asked for.</summary>
    private Classes ClassesOf(Compilation compilation)
    {
        if (_compilations.TryGetValue(compilation, out var classes))
        {
            return classes;
        }

        classes = new Classes();

        foreach (var type in _declared(compilation))
        {
            Work.Step();

            if (type.TypeKind == TypeKind.Class)
            {
                classes.All.Add(type.OriginalDefinition);
            }
        }

        classes.Walk();
        return _compilations[compilation] = classes;
    }

    /// <summary>The members <paramref name="source"/> names, as its framework finds them, with which of them it only may find; none where it names none.</summary>
    internal CSharpDataFound Find(CSharpDataSource source)
    {
        lock (_telling)
        {
            return Told(source);
        }
    }

    private CSharpDataFound Told(CSharpDataSource source)
    {
        if (source.Name is not { } name)
        {
            return CSharpDataFound.None;
        }

        var start = source.Said ?? source.Declaring;

        if (start is null)
        {
            return CSharpDataFound.None;
        }

        var classes = ClassesOf(source.Compilation);

        return source is { Rule: CSharpDataRule.XunitThree or CSharpDataRule.XunitSkip, Said: null } && classes.Spans.ContainsKey(start.OriginalDefinition)
            ? OnRunners(classes, source, name, start)
            : Together([(Found(classes, source, name, start), true)]);
    }

    /// <summary>What each of <paramref name="finds"/> found, each member once: sure where a class that runs the test finds it alone, never one of several that fit alike.</summary>
    private static CSharpDataFound Together(IReadOnlyList<(IReadOnlyList<ISymbol> Found, bool Runs)> finds)
    {
        var sure = new HashSet<ISymbol>(finds.Where(one => one is { Runs: true, Found.Count: 1 }).Select(one => one.Found[0]), SymbolEqualityComparer.Default);
        List<ISymbol> found = [.. finds.SelectMany(one => one.Found).Distinct(SymbolEqualityComparer.Default)];

        return new CSharpDataFound(found, [.. found.Where(member => !sure.Contains(member))]);
    }

    /// <summary>
    /// What <paramref name="source"/> finds named <paramref name="name"/> where xUnit v3 runs its test: on <paramref name="start"/>
    /// and on each class of the compilation below it that may find otherwise (<see cref="Classes.Below"/>) - each member once,
    /// and only may be found where no class that finds as that one does is made to run a test (<see cref="Classes.Running"/>).
    /// </summary>
    private static CSharpDataFound OnRunners(Classes classes, CSharpDataSource source, string name, INamedTypeSymbol start)
    {
        IReadOnlyList<INamedTypeSymbol> types = [start, .. classes.Below(name, start.OriginalDefinition)];
        var running = classes.Running(types);

        return Together([.. types.Select((type, at) => (Found(classes, source, name, type), running[at]))]);
    }

    /// <summary>
    /// What each test a class of another project declares finds when <paramref name="type"/> runs it: xUnit v3 runs a test on
    /// each class built on the one that declares it, of whatever assembly, and finds a data source's member that says no type
    /// on the class that runs it. Of a class of <paramref name="compilation"/> built on a class of another - one at the edge
    /// of its compilation, every other built on one of its own, which its edge answers for - each such data source of each
    /// test the classes it is built on declare, with what it finds on the class and on each class of the compilation below it
    /// that may find otherwise (<see cref="Classes.Below"/>) - what one only may find left out, which the test's own data source
    /// is. The graph binds every project, so the classes of each that run a
    /// test are found by their own compilation's binding, which is bound again whenever the one that declares the test moves.
    /// </summary>
    internal IReadOnlyList<(IMethodSymbol Test, IReadOnlyList<ISymbol> Found)> Across(Compilation compilation, INamedTypeSymbol type)
    {
        lock (_telling)
        {
            return ToldAcross(compilation, type);
        }
    }

    private IReadOnlyList<(IMethodSymbol Test, IReadOnlyList<ISymbol> Found)> ToldAcross(Compilation compilation, INamedTypeSymbol type)
    {
        // What it is built on tells it of nearly every class, and of the compilation's classes the few others alone are asked.
        if (type.TypeKind != TypeKind.Class || type.BaseType?.OriginalDefinition is not { } on || CSharpBinder.Outside(on)
            || (SymbolEqualityComparer.Default.Equals(on.ContainingAssembly, compilation.Assembly) && on.DeclaringSyntaxReferences.Any(part => _looked(part.SyntaxTree))))
        {
            return [];
        }

        var classes = ClassesOf(compilation);

        if (!classes.Spans.ContainsKey(type.OriginalDefinition))
        {
            return [];
        }

        var across = new List<(IMethodSymbol Test, IReadOnlyList<ISymbol> Found)>();

        for (var link = Inherited(type.BaseType, compilation); link is not null; link = link.Next)
        {
            foreach (var (test, said) in link.Sources)
            {
                Work.Step();
                var source = said with { Compilation = compilation };
                var (found, perhaps) = OnRunners(classes, source, source.Name!, type);

                if (found.Except(perhaps, SymbolEqualityComparer.Default).ToList() is { Count: > 0 } sure)
                {
                    across.Add((test, sure));
                }
            }
        }

        return across;
    }

    /// <summary>The data sources each class asked of declares and inherits (<see cref="Inherited"/>), by its definition, whichever compilation asks; none where it has none.</summary>
    private readonly Dictionary<INamedTypeSymbol, Sourced?> _inherited = new(SymbolEqualityComparer.Default);

    /// <summary>
    /// The members xUnit v3 finds by a name on the class that runs their test where nothing says a type - each name its
    /// MemberData and the SkipUnless or SkipWhen of the test's or a data attribute give, as the one owner reads them
    /// (<see cref="CSharpDataSource.NamesOf"/>), and no text that only may be a name - of the tests
    /// <paramref name="type"/> and each class it is built on declare: those of each class that has any, the nearest first. What a
    /// class declares is the same whichever compilation asks, but for whose conversions an ask reads (<paramref name="compilation"/>,
    /// which <see cref="Across"/> gives each it answers with), so each class's is found once a bind and its bases' kept as they
    /// are: a chain of any depth costs its length, however many projects are built on it, and walking one costs the classes in it
    /// that have any.
    /// </summary>
    private Sourced? Inherited(INamedTypeSymbol? type, Compilation compilation)
    {
        // Code outside the repository declares no test the graph holds, nor does any type it is built on.
        return BaseChains.Folded(type, _inherited, null, Own, byDefinition: true, within: at => !CSharpBinder.Outside(at));

        // The data sources the class declares, before those of the classes it is built on.
        Sourced? Own(INamedTypeSymbol declaring, Sourced? based)
        {
            var own = new List<(IMethodSymbol Test, CSharpDataSource Source)>();

            foreach (var test in declaring.GetMembers().OfType<IMethodSymbol>())
            {
                foreach (var data in test.GetAttributes())
                {
                    Work.Step();

                    foreach (var named in CSharpDataSource.NamesOf(data, declaring, compilation, _bases))
                    {
                        if (!named.Perhaps && named.Source is { Rule: CSharpDataRule.XunitThree or CSharpDataRule.XunitSkip, Said: null } source)
                        {
                            own.Add((test, source));
                        }
                    }
                }
            }

            return own.Count > 0 ? new Sourced(own, based) : based;
        }
    }

    /// <summary>The data sources of the tests of one class, and those of the classes it is built on that have any (<see cref="Inherited"/>).</summary>
    /// <param name="Sources">Each test the class declares with each data source of it.</param>
    /// <param name="Next">Those of the nearest class it is built on that has any; none where none has.</param>
    private sealed record Sourced(IReadOnlyList<(IMethodSymbol Test, CSharpDataSource Source)> Sources, Sourced? Next);

    /// <summary>What <paramref name="source"/> finds on <paramref name="start"/>, kept for each source alike of the compilation.</summary>
    private static IReadOnlyList<ISymbol> Found(Classes classes, CSharpDataSource source, string name, INamedTypeSymbol start)
    {
        var key = $"{(int)source.Rule}|{name}|{source.Kind}|{(source.Arguments is { } given ? string.Join(",", given.Select(type => type?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? "null")) : "*")}";

        if (!classes.Found.TryGetValue(key, out var byStart))
        {
            classes.Found[key] = byStart = new Dictionary<INamedTypeSymbol, IReadOnlyList<ISymbol>>(SymbolEqualityComparer.Default);
        }

        if (!byStart.TryGetValue(start, out var found))
        {
            byStart[start] = found = Finding(classes, key, source, name, start);
        }

        return found;
    }

    /// <summary>What <paramref name="source"/>'s framework finds named <paramref name="name"/> on <paramref name="start"/>, of the source said by <paramref name="key"/>.</summary>
    private static IReadOnlyList<ISymbol> Finding(Classes classes, string key, CSharpDataSource source, string name, INamedTypeSymbol start)
    {
        if (source.Rule == CSharpDataRule.MSTest)
        {
            var staticProperties = Properties(start, name, publicOnly: false).Where(property => property.IsStatic);
            var named = Methods(start, name);

            return source.Kind switch
            {
                0 => [.. staticProperties],
                1 => named is [{ IsStatic: true, Parameters.Length: 0 } one] ? [one] : [],
                _ => [.. staticProperties, .. named.Where(method => method.IsStatic)],
            };
        }

        var three = source.Rule == CSharpDataRule.XunitThree;
        var nearest = Nearest(classes, key, source, name, start);

        // xUnit v3's skip condition: a public property found where it is declared nearest, as reflection's flattened
        // hierarchy finds it - never an interface's - used where it is static and its getter public.
        if (source.Rule == CSharpDataRule.XunitSkip)
        {
            return nearest.Properties is { } conditions
                ? [.. conditions.Where(property => property is { IsStatic: true, GetMethod.DeclaredAccessibility: Accessibility.Public })]
                : [];
        }

        // Each interface asked is a step: the walk the kept answer of a source on a class saves (Found).
        IReadOnlyList<INamedTypeSymbol> faces = three ? start.AllInterfaces : [];

        // A public property, found where it is declared nearest - else, of v3, on any interface, each one's together - used
        // where it is static; else a public field so; else a method.
        if ((nearest.Properties ?? Work.Each(faces).SelectMany(face => Properties(face, name, publicOnly: true)).ToList()).Where(property => property is { IsStatic: true, GetMethod: not null }).ToList() is { Count: > 0 } usable)
        {
            return usable;
        }

        if (nearest.Fields?.Where(field => field.IsStatic).ToList() is { Count: > 0 } statics)
        {
            return statics;
        }

        if (nearest.Methods is { } methods)
        {
            return methods;
        }

        // v3 asks each interface after the types, one by one, in reflection's own order, which no source says
        // (xunit.v3.core's MemberDataAttributeBase.GetTypesForMemberResolution): so what each would give, together.
        return [.. Work.Each(faces).SelectMany(face => Picked(source, [.. Methods(face, name).Where(method => Takes(source, method, three))])).Distinct(SymbolEqualityComparer.Default)];
    }

    /// <summary>
    /// What <paramref name="source"/>'s rule finds named <paramref name="name"/> at the nearest type of <paramref name="type"/>'s
    /// chain - itself, then each it is built on - that declares one of each kind (<see cref="Declared"/>), kept by
    /// <paramref name="key"/>: each type's read of its own members and found from what the type it is built on gives, so each
    /// type of a chain is read once a source.
    /// </summary>
    private static Declared Nearest(Classes classes, string key, CSharpDataSource source, string name, INamedTypeSymbol type)
    {
        if (!classes.Nearest.TryGetValue(key, out var known))
        {
            classes.Nearest[key] = known = new Dictionary<INamedTypeSymbol, Declared>(SymbolEqualityComparer.Default);
        }

        var three = source.Rule == CSharpDataRule.XunitThree;
        return BaseChains.Folded(type, known, Declared.None, Level);

        // What the source finds at level, of what the type it is built on gives.
        Declared Level(INamedTypeSymbol level, Declared nearest)
        {
            var properties = Work.Each(Properties(level, name, publicOnly: true)).ToList();
            var fields = Work.Each(level.GetMembers(name).OfType<IFieldSymbol>().Where(field => field.DeclaredAccessibility == Accessibility.Public)).ToList();
            var named = Methods(level, name);
            var fitting = named.Where(method => Takes(source, method, three)).ToList();

            // A method of any access whose parameters take what it is given, at the nearest type one is declared by that
            // does; v2 gives up where a method named so has a default, as it takes none.
            IReadOnlyList<ISymbol>? methods = fitting.Count > 0 ? Picked(source, fitting)
                : !three && named.Exists(method => method.Parameters.Any(parameter => parameter.IsOptional)) ? []
                : nearest.Methods;
            return new Declared(properties.Count > 0 ? properties : nearest.Properties, fields.Count > 0 ? fields : nearest.Fields, methods);
        }
    }

    /// <summary>
    /// Of the methods of one type that take what <paramref name="source"/> gives, v3 takes, of more than one, the one of as many
    /// parameters as arguments, and gives up where none is; the one taken is used where it is static.
    /// </summary>
    private static IReadOnlyList<ISymbol> Picked(CSharpDataSource source, List<IMethodSymbol> fitting)
    {
        if (source.Rule == CSharpDataRule.XunitThree && fitting.Count > 1 && source.Arguments is { } given)
        {
            fitting = [.. fitting.Where(method => method.Parameters.Length == given.Count)];
        }

        return [.. fitting.Where(method => method.IsStatic)];
    }

    /// <summary>The ordinary methods <paramref name="type"/> declares named <paramref name="name"/>.</summary>
    private static List<IMethodSymbol> Methods(INamedTypeSymbol type, string name)
        => [.. type.GetMembers(name).OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.Ordinary)];

    /// <summary>The properties <paramref name="type"/> declares named <paramref name="name"/>, no indexer, public ones alone where <paramref name="publicOnly"/> says so.</summary>
    private static IEnumerable<IPropertySymbol> Properties(INamedTypeSymbol type, string name, bool publicOnly)
        => type.GetMembers(name).OfType<IPropertySymbol>().Where(property => !property.IsIndexer && (!publicOnly || property.DeclaredAccessibility == Accessibility.Public));

    /// <summary>
    /// Whether <paramref name="method"/>'s parameters take the arguments <paramref name="source"/> gives, as its runner tells
    /// it: each a type the parameter's is assignable from, a null any; one for each, or - of v3 - a default for each after them.
    /// </summary>
    private static bool Takes(CSharpDataSource source, IMethodSymbol method, bool three)
    {
        if (source.Arguments is not { } given)
        {
            return true;
        }

        var parameters = method.Parameters;

        if (three ? parameters.Length < given.Count : parameters.Length != given.Count)
        {
            return false;
        }

        for (var at = 0; at < parameters.Length; at++)
        {
            if (at >= given.Count ? !parameters[at].IsOptional : given[at] is { } type && !Assignable(source.Compilation, type, parameters[at].Type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a value of <paramref name="from"/> is one of <paramref name="to"/> as reflection tells it: the same type, one built
    /// on it or of an interface it has, one boxed to it, or the nullable of it - never a number widened.
    /// </summary>
    private static bool Assignable(Compilation compilation, ITypeSymbol from, ITypeSymbol to)
    {
        if (compilation is not CSharpCompilation csharp)
        {
            return false;
        }

        var conversion = csharp.ClassifyConversion(from, to);

        return conversion.IsIdentity
            || (conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing))
            || (conversion is { IsImplicit: true, IsNullable: true } && to is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable && SymbolEqualityComparer.Default.Equals(nullable.TypeArguments[0], from));
    }

    /// <summary>
    /// What a rule finds of a name at the nearest type of a chain that declares one of each kind: the public properties, the
    /// public fields, and the methods it takes (<see cref="Picked"/>); none of a kind no type of it declares - of v2, none
    /// past a method of the name with a default, where it gives up.
    /// </summary>
    /// <param name="Properties">The public properties of the name the nearest type that declares any declares.</param>
    /// <param name="Fields">The public fields of the name the nearest type that declares any declares.</param>
    /// <param name="Methods">The methods taken at the nearest type whose methods of the name take what is given.</param>
    private sealed record Declared(IReadOnlyList<IPropertySymbol>? Properties, IReadOnlyList<IFieldSymbol>? Fields, IReadOnlyList<ISymbol>? Methods)
    {
        /// <summary>What a chain of no type gives: none of any kind.</summary>
        public static Declared None { get; } = new(null, null, null);
    }

    /// <summary>
    /// The classes one compilation declares, by the order a walk of what each is built on enters them, and the names each may
    /// find otherwise than the class it is built on: those of its members and of the interfaces' members it gives itself.
    /// </summary>
    private sealed class Classes
    {
        /// <summary>Each class the compilation declares, as its definition.</summary>
        public HashSet<INamedTypeSymbol> All { get; } = new(SymbolEqualityComparer.Default);

        /// <summary>Each class's place in the walk: where it is entered, and the last place of the classes built on it.</summary>
        public Dictionary<INamedTypeSymbol, (int In, int Out)> Spans { get; } = new(SymbolEqualityComparer.Default);

        /// <summary>By a name, the classes that may find otherwise by it than the class each is built on (<see cref="Answers"/>).</summary>
        private readonly Dictionary<string, Answers> _answering = new(StringComparer.Ordinal);

        /// <summary>How many of the classes entered up to each place are made to run a test: neither abstract nor static, nor given type parameters nothing fills.</summary>
        private readonly List<int> _made = [0];

        /// <summary>The classes built on each class of the compilation, in the order the walk enters them.</summary>
        private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _built = new(SymbolEqualityComparer.Default);

        /// <summary>What each source of the compilation finds on each type, by what the source says.</summary>
        public Dictionary<string, Dictionary<INamedTypeSymbol, IReadOnlyList<ISymbol>>> Found { get; } = new(StringComparer.Ordinal);

        /// <summary>What each source of the compilation finds at the nearest type of each type's chain that declares one of each kind (<see cref="CSharpDataSources.Nearest"/>), by what the source says.</summary>
        public Dictionary<string, Dictionary<INamedTypeSymbol, Declared>> Nearest { get; } = new(StringComparer.Ordinal);

        /// <summary>Walks the classes, each class built on another of them below it, and names what each may find by.</summary>
        public void Walk()
        {
            var roots = new List<INamedTypeSymbol>();
            var entered = new List<INamedTypeSymbol>();

            foreach (var type in All)
            {
                Work.Step();

                if (type.BaseType?.OriginalDefinition is { } on && All.Contains(on))
                {
                    if (!_built.TryGetValue(on, out var below))
                    {
                        _built[on] = below = [];
                    }

                    below.Add(type);
                }
                else
                {
                    roots.Add(type);
                }
            }

            var place = 0;
            var stack = new Stack<(INamedTypeSymbol Type, int Next)>();

            foreach (var root in roots)
            {
                Spans[root] = (++place, 0);
                entered.Add(root);
                stack.Push((root, 0));

                while (stack.TryPop(out var at))
                {
                    Work.Step();

                    if (_built.GetValueOrDefault(at.Type) is { } below && at.Next < below.Count)
                    {
                        stack.Push((at.Type, at.Next + 1));

                        if (!Spans.ContainsKey(below[at.Next]))
                        {
                            Spans[below[at.Next]] = (++place, 0);
                            entered.Add(below[at.Next]);
                            stack.Push((below[at.Next], 0));
                        }

                        continue;
                    }

                    Spans[at.Type] = (Spans[at.Type].In, place);
                }
            }

            // In the order the walk entered them, so each name's classes are kept in that order as they are met.
            foreach (var type in entered)
            {
                _made.Add(_made[^1] + (type is { IsAbstract: false, IsStatic: false, IsGenericType: false } ? 1 : 0));

                var inherited = type.BaseType?.AllInterfaces.ToHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default) ?? [];
                var names = new HashSet<string>(type.MemberNames, StringComparer.Ordinal);

                foreach (var face in type.AllInterfaces.Where(face => !inherited.Contains(face)))
                {
                    Work.Step();
                    names.UnionWith(face.MemberNames);
                }

                foreach (var name in names)
                {
                    Work.Step();

                    if (!_answering.TryGetValue(name, out var answers))
                    {
                        _answering[name] = answers = new Answers();
                    }

                    answers.At[type] = answers.Classes.Count;
                    answers.Classes.Add((Spans[type].In, type));
                }
            }
        }

        /// <summary>
        /// Of <paramref name="types"/> - a class, then each below it that may find otherwise (<see cref="Below"/>), in the walk's
        /// order - whether any class that finds as each does, itself or one built on it below none of the others, is made to run a
        /// test: one that is not, abstract and hidden by each class built on it, runs none. A step for each.
        /// </summary>
        public IReadOnlyList<bool> Running(IReadOnlyList<INamedTypeSymbol> types)
        {
            var left = new int[types.Count];
            var open = new Stack<(int At, int Out)>();

            for (var at = 0; at < types.Count; at++)
            {
                Work.Step();

                var (first, last) = Spans[types[at].OriginalDefinition];

                while (open.TryPeek(out var above) && above.Out < first)
                {
                    open.Pop();
                }

                left[at] = _made[last] - _made[first - 1];

                if (open.TryPeek(out var holds))
                {
                    left[holds.At] -= left[at];
                }

                open.Push((at, last));
            }

            return [.. left.Select(made => made > 0)];
        }

        /// <summary>
        /// The classes below <paramref name="type"/>, a class of the compilation - built on it, at any depth - that may find
        /// otherwise by <paramref name="name"/>: those of the name after it in the walk's order, as far as the last place of its
        /// span. They start after it where it may find otherwise by the name itself, else at the first of its span that may
        /// (<see cref="FirstBelow"/>) - never by a search, so an ask costs what it finds.
        /// </summary>
        public IEnumerable<INamedTypeSymbol> Below(string name, INamedTypeSymbol type)
        {
            if (!_answering.TryGetValue(name, out var answers) || !Spans.TryGetValue(type, out var span))
            {
                yield break;
            }

            var at = answers.At.TryGetValue(type, out var own) ? own + 1 : FirstBelow(answers, type);

            for (; at >= 0 && at < answers.Classes.Count && answers.Classes[at].In <= span.Out; at++)
            {
                Work.Step();
                yield return answers.Classes[at].Type;
            }
        }

        /// <summary>
        /// Where the first class of <paramref name="type"/>'s span below it that may find otherwise by the name of
        /// <paramref name="answers"/> stands among them - the first of the first branch built on it that holds one, as the walk
        /// entered them; none (-1) where none does. What each class that may not finds is kept, so a name asked of many classes
        /// reads each class of the compilation at most once, down a stack of its own, so a chain of any depth is read.
        /// </summary>
        private int FirstBelow(Answers answers, INamedTypeSymbol type)
        {
            if (answers.First.TryGetValue(type, out var known))
            {
                return known;
            }

            var first = -1;
            var open = new Stack<(INamedTypeSymbol Type, int Next)>();
            open.Push((type, 0));

            while (open.TryPop(out var at))
            {
                Work.Step();

                if (first < 0 && _built.GetValueOrDefault(at.Type) is { } below && at.Next < below.Count)
                {
                    var next = below[at.Next];
                    open.Push((at.Type, at.Next + 1));

                    if (answers.At.TryGetValue(next, out var stands) || answers.First.TryGetValue(next, out stands))
                    {
                        first = stands;
                    }
                    else
                    {
                        open.Push((next, 0));
                    }

                    continue;
                }

                // Each class still open lies above the branch the first was found in, the branches before it holding none.
                answers.First[at.Type] = first;
            }

            return first;
        }

        /// <summary>The classes that may find otherwise by one name than the class each is built on.</summary>
        private sealed class Answers
        {
            /// <summary>Each of them, with its place, in the order the walk entered them.</summary>
            public List<(int In, INamedTypeSymbol Type)> Classes { get; } = [];

            /// <summary>Where each of them stands among them.</summary>
            public Dictionary<INamedTypeSymbol, int> At { get; } = new(SymbolEqualityComparer.Default);

            /// <summary>Of each class of the compilation that may not, found as one is asked: where the first of its span below it that may stands among them; none (-1) where none does (<see cref="FirstBelow"/>).</summary>
            public Dictionary<INamedTypeSymbol, int> First { get; } = new(SymbolEqualityComparer.Default);
        }
    }
}
