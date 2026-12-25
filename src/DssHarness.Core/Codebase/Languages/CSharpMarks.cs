using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the attributes of a C# file's declarations say of them (<see cref="CSharpExtractor"/>): the tests and what a
/// runner lists each by, the types no runner runs the tests of, what is run around tests and for a whole project, and
/// what hands a declaration to code that does not name it. xUnit's, NUnit's and MSTest's are read.
/// </summary>
/// <remarks>
/// <para>
/// Of a file a compiler binds, an attribute is told by the class the compiler binds it to: the framework's attribute that
/// class is or is built on, each class from its own up, by its documentation id (<see cref="CSharpLibraries.TestAttributes"/>),
/// its framework the one that declares it - a class of the repository's of any file among them - and none of theirs where
/// it is built on none, whatever its name; one the compiler cannot bind there means nothing, never what its name would,
/// and is a doubt of the declaration it is put on (its binder's). Of a file none binds, it is told by its name: a framework's own, with <c>Attribute</c> after it or not; one whose class the file declares, by what that class is
/// built on; and, on a method no other attribute marks a test, one that ends as a framework's does - <c>WindowsFact</c>.
/// Which framework it is follows from the namespace written before it, else from its name, then from the other attributes
/// of its method and its parameters, then from the file's usings, as far as each tells; where none does, each it may be is
/// said.
/// </para>
/// <para>
/// An attribute hands its declaration on unless it is one of the frameworks' own, which a test says itself, or one the
/// base library only describes a declaration by, to its compiler, its debugger or its reader (<see cref="CSharpLibraries.DescribingAttributes"/>):
/// of a file a compiler binds, by its class's documentation id, so one of the repository's of such a name hands on; of one
/// none binds, by the name it is written by.
/// Everything else - a route, a command, a serializer's name, one the repository declares - is read by code that finds
/// what carries it, so none of those is a list of names.
/// </para>
/// </remarks>
/// <param name="root">The file's syntax.</param>
/// <param name="usings">Every using directive of the file, its namespaces' among them.</param>
/// <param name="constant">The text an attribute's argument says, where it is a constant the file writes out.</param>
/// <param name="sites">
/// The binder's reading of the file, where a compiler binds it - its compiler's reading (<see cref="CSharpReadSites.Model"/>),
/// what the classes of the files the binder reads inherit of NUnit's fixture attributes (<see cref="CSharpReadSites.Fixtures"/>),
/// what their attributes built on those give them (<see cref="CSharpReadSites.Arguments"/>) and what their chains of bases
/// answer (<see cref="CSharpReadSites.Bases"/>); null where none does.
/// </param>
internal sealed class CSharpMarks(CompilationUnitSyntax root, IReadOnlyList<UsingDirectiveSyntax> usings, Func<ExpressionSyntax?, string?> constant, CSharpReadSites? sites = null)
{
    /// <summary>The property of a data attribute that says the type whose member its cases are.</summary>
    public const string MemberType = "MemberType";

    /// <summary>The property xUnit's and MSTest's attributes title a test by, and MSTest's a row.</summary>
    private const string DisplayName = "DisplayName";

    /// <summary>The property xUnit's data titles a test by, for each case it gives.</summary>
    private const string TestDisplayName = "TestDisplayName";

    /// <summary>What an attribute's class is named by and its use leaves out: the one owner of it (<see cref="Short"/>, <see cref="Long"/>).</summary>
    private const string Suffix = "Attribute";

    private const string TestClass = "TestClass";

    private const string TestFixture = "TestFixture";

    /// <summary>The frameworks read here, in the order a test says them.</summary>
    private static readonly string[] Frameworks = [CodeTestFrameworks.XUnit, CodeTestFrameworks.NUnit, CodeTestFrameworks.MSTest];

    /// <summary>
    /// The properties of the frameworks' test and data attributes that say a text to a reader: a title, a label, a category,
    /// why a case is not run, xUnit v3's traits (each a trait's name or value).
    /// </summary>
    private static readonly HashSet<string> Texts = new(StringComparer.Ordinal) { "Category", DisplayName, "IgnoreMessage", "Label", "Skip", TestDisplayName, "Traits" };

    /// <summary>
    /// The properties of the frameworks' test and data attributes that name a member beside a test's cases - what says
    /// whether those are run, or titles each - with the one that says its type and the rule its framework finds it by where
    /// one is read (<see cref="CSharpDataRule.XunitSkip"/>: xUnit v3's FactAttribute and DataAttribute, of the releases of
    /// xunit.v3.core it was read of, <see cref="CSharpLibraries.DataLines"/>); none where it is found by its name on the type
    /// said, else the test's.
    /// </summary>
    private static readonly Dictionary<string, (string Type, CSharpDataRule? Rule)> Beside = new(StringComparer.Ordinal)
    {
        ["SkipUnless"] = ("SkipType", CSharpDataRule.XunitSkip),
        ["SkipWhen"] = ("SkipType", CSharpDataRule.XunitSkip),
        ["DynamicDataDisplayName"] = ("DynamicDataDisplayNameDeclaringType", null),
    };

    /// <summary>
    /// The frameworks' attributes and the runtime's that marks what it runs for a whole module by the name each is written
    /// by (<see cref="Written"/>) - the frameworks that declare one of that name together - what a file no compiler binds is
    /// read by: made of <see cref="CSharpLibraries.TestAttributes"/>, the one table of them.
    /// </summary>
    private static readonly Dictionary<string, Meant> Attributes = CSharpLibraries.TestAttributes
        .GroupBy(attribute => Short(CSharpLibraries.ShortOf(attribute.Key)), StringComparer.Ordinal)
        .ToDictionary(
            named => named.Key,
            named => new Meant(
                named.Aggregate(CSharpTestRoles.None, (roles, attribute) => roles | attribute.Value.Roles),
                [.. Frameworks.Where(framework => named.Any(attribute => attribute.Value.Framework == framework))]),
            StringComparer.Ordinal);

    /// <summary>
    /// How the name of an attribute built on one that marks a test ends, and what it is read as: the one it ends with the
    /// name of, but that one that only says it is a test may be built on any framework's.
    /// </summary>
    private static readonly (string Ending, Meant Meant)[] Endings =
    [
        ("Fact", Attributes["Fact"]),
        ("Theory", Attributes["Theory"]),
        ("TestCase", Attributes["TestCase"]),
        ("TestMethod", Attributes["TestMethod"]),
        ("Test", new Meant(CSharpTestRoles.Test, Frameworks)),
    ];

    /// <summary>The names <see cref="CSharpLibraries.DescribingAttributes"/>' attributes are written by: what a file no compiler binds is read by.</summary>
    private static readonly HashSet<string> Described = CSharpLibraries.DescribingAttributes.Select(id => Short(CSharpLibraries.ShortOf(id))).ToHashSet(StringComparer.Ordinal);


    /// <summary>The frameworks whose namespaces the file uses.</summary>
    private readonly HashSet<string> _used = usings.Select(directive => FrameworkOf(CSharpExtractor.Written(directive.NamespaceOrType))).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>What each class of the file is built on first, each by its name as an attribute's use writes it.</summary>
    private readonly Dictionary<string, string> _bases = Bases(root);

    /// <summary>What each attribute whose name is no framework's was found to mean, so a chain of classes of any length is read once.</summary>
    private readonly Dictionary<string, Meant?> _meant = new(StringComparer.Ordinal);

    /// <summary>Each attribute read (<see cref="Read"/>), by its syntax: each bound once however often it is asked of.</summary>
    private readonly Dictionary<AttributeSyntax, Attributed?> _read = [];

    /// <summary>
    /// The name of the framework's attribute <paramref name="attribute"/> is - of a file its compiler binds, the one its class
    /// is or is built on (<see cref="CSharpLibraries.TestAttributes"/>); of one none binds, as it is written (<see cref="Written"/>);
    /// <see langword="null"/> where its compiler binds it to none of theirs, or to none, or the file is cut inside its name.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    public string? FrameworkNameOf(AttributeSyntax attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return Read(attribute) is { } read && (read.Meant is not null || !read.Bound) ? read.Name : null;
    }

    /// <summary>Whether <paramref name="property"/>, one of a data attribute's, says a text to a reader, and so names no member; none does where it is none.</summary>
    /// <param name="property">The property's name, where an argument gives one.</param>
    public static bool IsText(string? property) => property is not null && Texts.Contains(property);

    /// <summary>The property of a data attribute that says the type of the member <paramref name="property"/> names; <see langword="null"/> where that names none beside its cases.</summary>
    /// <param name="property">The property's name, where an argument gives one.</param>
    public static string? TypedBy(string? property) => property is not null && Beside.TryGetValue(property, out var beside) ? beside.Type : null;

    /// <summary>The rule its framework finds the member <paramref name="property"/> names beside a test's cases by (<see cref="TypedBy"/>); none where it is found by its name.</summary>
    /// <param name="property">The property's name.</param>
    public static CSharpDataRule? RuleBeside(string property) => Beside.TryGetValue(property, out var beside) ? beside.Rule : null;

    /// <summary>Whether <paramref name="property"/>, one of a data attribute's, says the type of a member named beside its cases (<see cref="TypedBy"/>), and so none of theirs.</summary>
    /// <param name="property">The property's name, where an argument gives one.</param>
    public static bool IsTypeBeside(string? property) => property is not null && Beside.Values.Any(beside => beside.Type == property);

    /// <summary>
    /// What a runner lists <paramref name="method"/> by where its attributes mark it a test, with its own tags alone;
    /// <see langword="null"/> where none does.
    /// </summary>
    /// <param name="method">The method.</param>
    public ExtractTest? Listed(MethodDeclarationSyntax method)
    {
        ArgumentNullException.ThrowIfNull(method);

        var own = Of(method.AttributeLists).ToList();
        var tests = own.Where(attribute => attribute.Is(CSharpTestRoles.Test)).ToList();

        // A name that only ends as a framework's is one where nothing else marks the test: [Fact, UnitTest] is xUnit's. Of an
        // attribute its compiler binds, its class says it.
        if (tests.Count == 0)
        {
            tests = [.. own.Where(attribute => attribute is { Meant: null, Bound: false }).Select(attribute => attribute with { Meant = EndsAs(attribute.Name) }).Where(attribute => attribute.Is(CSharpTestRoles.Test))];
        }

        if (tests.Count == 0)
        {
            return null;
        }

        var given = method.ParameterList.Parameters.SelectMany(parameter => Of(parameter.AttributeLists));
        var sure = own.Concat(given).Select(Sure).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var found = tests.SelectMany(test => FrameworksOf(test, sure)).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> frameworks = [.. Frameworks.Where(found.Contains)];

        // The one case a test has is the test, and the name it is given is the test's.
        var rows = own.Where(attribute => attribute.Is(CSharpTestRoles.Row)).ToList();
        var only = rows.Count == 1 && !own.Exists(attribute => attribute.Is(CSharpTestRoles.Source)) ? CaseTitle(rows[0]) : null;

        return new ExtractTest(frameworks)
        {
            Name = method.Identifier.ValueText,
            Title = only ?? DataTitle(own) ?? tests.Select(Title).FirstOrDefault(title => title is not null),
            Cases = only is null && (method.ParameterList.Parameters.Count > 0 || tests.Concat(own).Any(attribute => attribute.Is(CSharpTestRoles.Cases))),
            ByType = frameworks.All(framework => framework == CodeTestFrameworks.MSTest),
            Tags = Tags(method.AttributeLists),
        };
    }

    /// <summary>Adds to <paramref name="type"/> what <paramref name="part"/>, the type or a part of it, says of it.</summary>
    /// <param name="type">What the type's parts say together.</param>
    /// <param name="part">The part.</param>
    /// <param name="generic">Whether it, or a type it is declared in, has type parameters.</param>
    public void Add(CSharpTypeMarks type, BaseTypeDeclarationSyntax part, bool generic)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(part);

        var own = Of(part.AttributeLists).ToList();
        var isClass = part is ClassDeclarationSyntax || (part is RecordDeclarationSyntax record && !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword));

        // NUnit makes a generic class's tests of the types a fixture attribute it bears says, one it inherits among them. Of a
        // file its compiler binds, each attribute it bears is read as the compilation binds it - its own, and each its bases
        // give it as reflection gives NUnit a class's attributes (CSharpInheritedAttributes) - never by the file's usings or a
        // name, once a type, and only of a class nothing fills the type parameters of else. Of one none binds, nothing says
        // a fixture attribute of its own or of a class it is built on fills them, and none does.
        var closes = isClass && generic && sites is { } binds && binds.Model.GetDeclaredSymbol(part) is INamedTypeSymbol bound
            && (type.Filled ??= bound.GetAttributes().Concat(binds.Fixtures.Of(bound)).Any(data => FillsTypes(data, binds)));

        type.Abstract |= part is InterfaceDeclarationSyntax || part.Modifiers.Any(SyntaxKind.AbstractKeyword);
        type.Static |= part.Modifiers.Any(SyntaxKind.StaticKeyword);
        type.Partial |= part.Modifiers.Any(SyntaxKind.PartialKeyword);
        type.Open |= isClass && generic;
        type.Closed |= closes;
        type.Test |= own.Exists(attribute => attribute.Is(CSharpTestRoles.Type) || (!attribute.Bound && attribute.Name.EndsWith(TestClass, StringComparison.Ordinal)));
        type.WithProject |= own.Exists(attribute => attribute.Is(CSharpTestRoles.Project));
        type.Tags = type.Tags.With(Tags(part.AttributeLists));

        // Whether a fixture attribute the compiler binds says types, or arguments they follow from - its class NUnit's, or built
        // on it: a source of fixtures; else arguments or TypeArgs given NUnit's own attribute, by the usage, up the chain of
        // constructors it is made by or through the setter of a property of the repository's a named argument sets
        // (CSharpFixtureArguments), or TypeArgs by a named argument that sets NUnit's own property.
        static bool FillsTypes(AttributeData data, CSharpReadSites binds)
        {
            Work.Step();
            return data.AttributeClass is { } made && FrameworkAttributeOf(made, binds.Bases) is ({ } name, _)
                && (name == "TestFixtureSource" || (name == TestFixture && (binds.Arguments.Gives(data)
                    || (CSharpDataSource.FrameworkNamed(data, CSharpFixtureArguments.TypeArgs, binds.Bases) is { } types && CSharpFixtureArguments.Gives(types)))));
        }
    }

    /// <summary>
    /// Whether what makes, unmakes or runs the type that holds <paramref name="member"/> runs it too: a constructor, a
    /// finalizer, what a framework runs around its tests, and, of a file no compiler binds, what disposes of a value or
    /// begins it asynchronously, by its name. A value's own field or property is made so too, where it is given one as it
    /// is declared: its extractor says that. Of a file a compiler binds, no name says it: what answers a contract of code
    /// outside the repository - <see cref="IDisposable"/>, <see cref="IAsyncDisposable"/>, a framework's set-up - is run by
    /// the contract (<see cref="CSharpReadSites.RunsByContract"/>), and what a <c>using</c> or a <c>foreach</c> disposes
    /// by is a call of the code that has it (<see cref="CSharpBinder"/>).
    /// </summary>
    /// <param name="member">The member.</param>
    public bool IsAround(BaseMethodDeclarationSyntax member) => member switch
    {
        ConstructorDeclarationSyntax or DestructorDeclarationSyntax => true,
        MethodDeclarationSyntax method => IsAround(method.AttributeLists) || (sites is null && !method.Modifiers.Any(SyntaxKind.StaticKeyword) && method.Identifier.ValueText switch
        {
            "Dispose" or "DisposeAsync" => true,
            "InitializeAsync" => method.ParameterList.Parameters.Count == 0,
            _ => false,
        }),
        _ => false,
    };

    /// <summary>Whether an attribute of <paramref name="lists"/> has a framework run what carries it around its type's tests, or read it for them.</summary>
    /// <param name="lists">A declaration's attributes.</param>
    public bool IsAround(SyntaxList<AttributeListSyntax> lists) => Of(lists).Any(attribute => attribute.Is(CSharpTestRoles.Around));

    /// <summary>Whether an attribute of <paramref name="lists"/> has what carries it run for the whole project.</summary>
    /// <param name="lists">A declaration's attributes.</param>
    public bool IsProject(SyntaxList<AttributeListSyntax> lists) => Of(lists).Any(attribute => attribute.Is(CSharpTestRoles.Project));

    /// <summary>
    /// Whether <paramref name="attribute"/> marks what carries it for one of .NET's own generators (<see cref="CSharpGenerators.Known"/>):
    /// of a file a compiler binds, by the class it binds it to, as a generator finds the attributes it keys on - that class's
    /// full metadata name one of theirs (<see cref="CSharpGenerators.MarkNames"/>), whatever assembly declares it and whatever
    /// name writes it, and none where it binds it to none, as no generator finds one; of a file none binds, by the name it is
    /// written by (<see cref="CSharpGenerators.Marks"/>).
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    public bool IsForGenerator(AttributeSyntax attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);

        if (Read(attribute) is not { } read)
        {
            return false;
        }

        return sites is not null
            ? read.Class is { } type && CSharpGenerators.MarkNames.Contains(FullMetadataName(type.OriginalDefinition))
            : CSharpGenerators.Marks.Contains(read.Name + Suffix);
    }

    /// <summary>
    /// The full metadata name of <paramref name="type"/>, as a generator keys on an attribute's class: its namespace's parts
    /// joined by '.', then each type it is nested in, outermost first, and its own metadata name, joined by '+'.
    /// </summary>
    private static string FullMetadataName(INamedTypeSymbol type)
    {
        var outermost = type;
        var nested = new List<string> { type.MetadataName };

        while (outermost.ContainingType is { } holder)
        {
            nested.Add(holder.MetadataName);
            outermost = holder;
        }

        var spaces = new List<string>();

        for (var space = outermost.ContainingNamespace; space is { IsGlobalNamespace: false }; space = space.ContainingNamespace)
        {
            spaces.Add(space.MetadataName);
        }

        nested.Reverse();
        spaces.Reverse();
        return string.Join('.', spaces.Append(string.Join('+', nested)));
    }

    /// <summary>
    /// The attributes of <paramref name="lists"/> that name where the cases of what carries them are: a framework's own that
    /// do and, where <paramref name="others"/> says so, each that is none's, which may.
    /// </summary>
    /// <param name="lists">A declaration's attributes.</param>
    /// <param name="others">Whether an attribute no framework declares counts, as it does on a test.</param>
    public IEnumerable<AttributeSyntax> Sources(SyntaxList<AttributeListSyntax> lists, bool others)
        => Of(lists).Where(attribute => attribute.Is(CSharpTestRoles.Source) || (others && IsOther(attribute))).Select(attribute => attribute.Syntax);

    /// <summary>
    /// The attributes of <paramref name="lists"/> that mark a test and name no cases' source (<see cref="Sources"/>): what they
    /// name beside its cases is read of them alone (<see cref="TypedBy"/>) - xUnit v3's SkipUnless and SkipWhen of a test.
    /// </summary>
    /// <param name="lists">A test's attributes.</param>
    public IEnumerable<AttributeSyntax> Marking(SyntaxList<AttributeListSyntax> lists)
        => Of(lists).Where(attribute => attribute.Is(CSharpTestRoles.Test) && !attribute.Is(CSharpTestRoles.Source)).Select(attribute => attribute.Syntax);

    /// <summary>
    /// Whether <paramref name="attribute"/> is none of the frameworks', and more than a description of what carries it: of one
    /// its compiler binds, by its class's id (<see cref="CSharpLibraries.DescribingAttributes"/>); of one none binds, by its name (<see cref="Described"/>).
    /// </summary>
    private static bool IsOther(Attributed attribute)
        => attribute.Meant is null && !(attribute.Bound ? attribute.Id is { } id && CSharpLibraries.DescribingAttributes.Contains(id) : Described.Contains(attribute.Name));

    /// <summary>The tags <paramref name="lists"/> put on a test or on every test of a type, where each is a constant: a trait's name and value, a category.</summary>
    private List<string> Tags(SyntaxList<AttributeListSyntax> lists)
    {
        var tags = new List<string>();

        foreach (var attribute in Of(lists).Where(attribute => attribute.Meant is not null))
        {
            var arguments = attribute.Syntax.ArgumentList?.Arguments.Where(argument => argument.NameEquals is null).Select(argument => Text(argument.Expression)).ToList() ?? [];

            switch (attribute.Name)
            {
                case "Trait" when arguments is [{ Length: > 0 } name, { } value]:
                    tags.Add($"{name}={value}");
                    break;

                case "Category" or "TestCategory" when arguments is [{ Length: > 0 } category]:
                    tags.Add(category);
                    break;
            }
        }

        return tags;
    }

    /// <summary>The title <paramref name="test"/>, the attribute that marks a test, gives it; <see langword="null"/> where it gives none, or code makes it.</summary>
    private string? Title(Attributed test)
        => Given(test, DisplayName)
            ?? (test.Meant is { Frameworks: [CodeTestFrameworks.MSTest] } && Text(test.Syntax.ArgumentList?.Arguments.FirstOrDefault(argument => argument.NameEquals is null)?.Expression) is { Length: > 0 } title ? title : null);

    /// <summary>
    /// The title <paramref name="row"/>, a case of a test, gives it, which is all its runner prints; <see langword="null"/>
    /// where it gives none, a blank one MSTest passes over, or one its runner fills or adds to, as xUnit does to each.
    /// </summary>
    private string? CaseTitle(Attributed row) => row.Meant switch
    {
        { Frameworks: [CodeTestFrameworks.NUnit] } => Given(row, "TestName") is { } name && !name.Contains('{', StringComparison.Ordinal) ? name : null,
        { Frameworks: [CodeTestFrameworks.MSTest] } => Given(row, DisplayName) is { } title && !string.IsNullOrWhiteSpace(title) ? title : null,
        _ => null,
    };

    /// <summary>
    /// The title xUnit prints each case of a test by in the place of the test's own, with what it adds for the case, where
    /// each of <paramref name="attributes"/>, the test's, that is xUnit's data gives that one; <see langword="null"/> where
    /// one gives another or none.
    /// </summary>
    private string? DataTitle(IEnumerable<Attributed> attributes)
        => attributes.Where(attribute => attribute.Is(CSharpTestRoles.Row | CSharpTestRoles.Source) && attribute.Meant is { Frameworks: [CodeTestFrameworks.XUnit] })
            .Select(attribute => Given(attribute, TestDisplayName))
            .Distinct(StringComparer.Ordinal)
            .ToList() is [{ } title] ? title : null;

    /// <summary>The text <paramref name="attribute"/> sets its property <paramref name="name"/> to; <see langword="null"/> where it sets none, an empty one, or code makes it.</summary>
    private string? Given(Attributed attribute, string name)
        => Text(attribute.Syntax.ArgumentList?.Arguments.FirstOrDefault(argument => argument.NameEquals?.Name.Identifier.ValueText == name)?.Expression) is { Length: > 0 } given ? given : null;

    /// <summary>The text <paramref name="expression"/> says, whole, where it is a constant.</summary>
    private string? Text(ExpressionSyntax? expression) => constant(expression) is { } text ? ExtractText.Whole(text) : null;

    /// <summary>The frameworks <paramref name="test"/> may be of: what is written before its name says, else those of its name that <paramref name="sure"/>, its method's other attributes', and the file's usings leave.</summary>
    private IEnumerable<string> FrameworksOf(Attributed test, IReadOnlySet<string> sure)
    {
        if (FrameworkOf(test.Qualifier) is { } said)
        {
            return [said];
        }

        return Left(Left(test.Meant?.Frameworks ?? [], sure), _used);

        // Evidence tells between frameworks the name leaves, and never against them all.
        static string[] Left(string[] frameworks, IReadOnlySet<string> evidence)
            => frameworks.Where(evidence.Contains).ToArray() is { Length: > 0 } left ? left : frameworks;
    }

    /// <summary>The one framework <paramref name="attribute"/> is of; <see langword="null"/> where it is of none or may be of several.</summary>
    private static string? Sure(Attributed attribute) => FrameworkOf(attribute.Qualifier) ?? (attribute.Meant is { Frameworks: [var only] } ? only : null);

    /// <summary>The framework the namespace <paramref name="written"/> is of; <see langword="null"/> where it is none's.</summary>
    private static string? FrameworkOf(string? written)
    {
        return Is("Xunit") ? CodeTestFrameworks.XUnit
            : Is("NUnit") ? CodeTestFrameworks.NUnit
            : Is("Microsoft.VisualStudio.TestTools.UnitTesting") ? CodeTestFrameworks.MSTest
            : null;

        bool Is(string name) => written is not null && written.StartsWith(name, StringComparison.Ordinal) && (written.Length == name.Length || written[name.Length] == '.');
    }

    /// <summary>The attributes of <paramref name="lists"/>, each with what it means.</summary>
    private IEnumerable<Attributed> Of(SyntaxList<AttributeListSyntax> lists)
        => lists.SelectMany(list => list.Attributes).Select(Read).OfType<Attributed>();

    /// <summary>
    /// <paramref name="attribute"/> with what it means: of a file a compiler binds, the framework's attribute the class it binds
    /// it to is or is built on (<see cref="BoundOf"/>), and nothing where it binds it to none, each read once; of a file none
    /// binds, by its name. <see langword="null"/> where the file is cut inside its name.
    /// </summary>
    private Attributed? Read(AttributeSyntax attribute)
    {
        if (_read.TryGetValue(attribute, out var done))
        {
            return done;
        }

        if (Written(attribute) is not ({ } name, var qualifier))
        {
            return _read[attribute] = null;
        }

        if (sites is null)
        {
            return _read[attribute] = new Attributed(attribute, name, qualifier, MeantBy(name));
        }

        // Of a file its compiler binds, one it cannot bind means nothing by its name: its binder says it a doubt of the
        // declaration it is put on, with the compiler's own words (CSharpBinder's CannotBind).
        return _read[attribute] = sites.Model.GetTypeInfo(attribute).Type is INamedTypeSymbol { TypeKind: not TypeKind.Error } type
            ? BoundOf(attribute, name, type, sites.Bases) with { Class = type }
            : new Attributed(attribute, name, null, null, Bound: true);
    }

    /// <summary>
    /// The name <paramref name="attribute"/> is written by, with no namespace, type arguments or <c>Attribute</c> at its end,
    /// and what is written before it; <see langword="null"/> where the file is cut inside it.
    /// </summary>
    private static (string Name, string? Qualifier)? Written(AttributeSyntax attribute)
        => CSharpExtractor.NameOf(attribute.Name) is { } named ? (Short(CSharpExtractor.Plain(named.Name)), named.Qualifier) : null;

    /// <summary>
    /// <paramref name="attribute"/>, which its compiler binds to <paramref name="type"/>, as the framework's attribute that class
    /// is or is built on - each class from its own up, by its documentation id (<see cref="CSharpLibraries.TestAttributes"/>) -
    /// named as that one is; none of theirs, by its written <paramref name="name"/>, where it is built on none.
    /// </summary>
    private static Attributed BoundOf(AttributeSyntax attribute, string name, INamedTypeSymbol type, CSharpBases bases)
        => FrameworkAttributeOf(type, bases) is ({ } framework, { } meant)
            ? new Attributed(attribute, framework, null, meant, Bound: true)
            : new Attributed(attribute, name, null, null, Bound: true) { Id = CSharpLibraries.IdOf(type) };

    /// <summary>
    /// The name and the meaning of the framework's attribute <paramref name="type"/>, an attribute class, is or is built on,
    /// each class from its own up, by its documentation id (<see cref="CSharpLibraries.TestAttributes"/>), as
    /// <paramref name="bases"/> keeps each class's (<see cref="CSharpBases.FirstUp{T}"/>); none where it is built on none.
    /// </summary>
    private static (string? Name, Meant? Meant) FrameworkAttributeOf(INamedTypeSymbol type, CSharpBases bases)
        => bases.FirstUp(type, CSharpLibraries.TestAttributes) is (_, var id, var said)
            ? (Short(CSharpLibraries.ShortOf(id)), new Meant(said.Roles, said.Framework is { } framework ? [framework] : []))
            : (null, null);

    /// <summary>
    /// What the attribute <paramref name="name"/> means: a framework's own by its name, and one whose class the file declares
    /// what the class it is built on does, down a chain of any length on a loop, each class of it known for it;
    /// <see langword="null"/> where it comes to none of them.
    /// </summary>
    private Meant? MeantBy(string name)
    {
        var passed = new List<string>();
        Meant? meant;

        for (var at = name; !Attributes.TryGetValue(at, out meant) && !_meant.TryGetValue(at, out meant);)
        {
            // Known for none until the chain is read, which ends one that comes back to itself.
            _meant[at] = null;
            passed.Add(at);

            if (!_bases.TryGetValue(at, out var on))
            {
                break;
            }

            at = on;
        }

        foreach (var each in passed)
        {
            _meant[each] = meant;
        }

        return meant;
    }

    /// <summary>What an attribute whose name is none of the frameworks' is read as where <paramref name="name"/>, or the class the file builds it on, ends as one that marks a test; <see langword="null"/> where neither does.</summary>
    private Meant? EndsAs(string name)
        => Endings.FirstOrDefault(each => name.EndsWith(each.Ending, StringComparison.Ordinal) || (_bases.TryGetValue(name, out var on) && on.EndsWith(each.Ending, StringComparison.Ordinal))).Meant;

    /// <summary>What each class of the file is built on first, by the first's and its own name as an attribute's use writes them.</summary>
    private static Dictionary<string, string> Bases(CompilationUnitSyntax root)
    {
        var bases = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var declared in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax).OfType<ClassDeclarationSyntax>())
        {
            if (declared.BaseList is { Types.Count: > 0 } list && CSharpExtractor.NameOf(list.Types[0].Type) is { } first)
            {
                bases.TryAdd(Short(declared.Identifier.ValueText), Short(CSharpExtractor.Plain(first.Name)));
            }
        }

        return bases;
    }

    /// <summary><paramref name="name"/> without <c>Attribute</c> at its end, where more stands before it: as a use of the attribute may write it.</summary>
    internal static string Short(string name)
        => name.Length > Suffix.Length && name.EndsWith(Suffix, StringComparison.Ordinal) ? name[..^Suffix.Length] : name;

    /// <summary><paramref name="name"/> with <c>Attribute</c> at its end where a use of the attribute leaves it out: the name its class has.</summary>
    internal static string Long(string name) => name.EndsWith(Suffix, StringComparison.Ordinal) ? name : name + Suffix;

    /// <summary>What an attribute means: what it is to a test, and the frameworks that have one of its name.</summary>
    private sealed record Meant(CSharpTestRoles Role, params string[] Frameworks);

    /// <summary>An attribute as it is written, or as its compiler binds it.</summary>
    /// <param name="Syntax">The attribute.</param>
    /// <param name="Name">Its name (<see cref="Written"/>); of one its compiler binds to a framework's, that one's.</param>
    /// <param name="Qualifier">What is written before its name; none of one its compiler binds.</param>
    /// <param name="Meant">What it means; none where it is no framework's.</param>
    /// <param name="Bound">Whether its file is one a compiler binds: what it means is then its class's, never its name's - nothing where none binds it.</param>
    private sealed record Attributed(AttributeSyntax Syntax, string Name, string? Qualifier, Meant? Meant, bool Bound = false)
    {
        /// <summary>The documentation id of the class its compiler binds it to, where that is no framework's; none otherwise.</summary>
        public string? Id { get; init; }

        /// <summary>The class its compiler binds it to; none where none binds it.</summary>
        public INamedTypeSymbol? Class { get; init; }

        /// <summary>Whether it is <paramref name="role"/> to a test.</summary>
        public bool Is(CSharpTestRoles role) => Meant is not null && (Meant.Role & role) != CSharpTestRoles.None;
    }
}

/// <summary>What the parts of one C# type in a file say of it together, put on its node once each is read (<see cref="CSharpMarks.Add"/>).</summary>
internal sealed class CSharpTypeMarks
{
    /// <summary>Whether it is abstract, or an interface.</summary>
    public bool Abstract { get; set; }

    /// <summary>Whether it is static.</summary>
    public bool Static { get; set; }

    /// <summary>Whether another file may hold a part of it.</summary>
    public bool Partial { get; set; }

    /// <summary>Whether it is a class whose own or whose outer types' type parameters nothing of it fills.</summary>
    public bool Open { get; set; }

    /// <summary>Whether its framework may fill its type parameters.</summary>
    public bool Closed { get; set; }

    /// <summary>Of a type its compiler binds, whether a fixture attribute it bears, its own or one it inherits, says the types its type parameters are filled with: read once of its parts; null till read.</summary>
    public bool? Filled { get; set; }

    /// <summary>Whether an attribute marks it a type whose tests are run.</summary>
    public bool Test { get; set; }

    /// <summary>Whether it holds a test in this file.</summary>
    public bool HoldsTest { get; set; }

    /// <summary>Whether it is run for the whole project.</summary>
    public bool WithProject { get; set; }

    /// <summary>The tags it puts on each of its tests.</summary>
    public CarriedTags Tags { get; set; } = CarriedTags.None;

    /// <summary>
    /// <paramref name="node"/>, the type's, with what its parts say. No runner runs the tests of a type that cannot be
    /// made - abstract, an interface, a class whose type parameters nothing fills - nor has a static one any where it
    /// holds none, and no other file a part of it; xUnit and NUnit run those of a static class. One that holds tests, or
    /// is run for its project, is its framework's, whatever its other attributes are.
    /// </summary>
    /// <param name="node">The type's node.</param>
    public ExtractNode Marked(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return node with
        {
            Test = Test,
            RunsNone = Abstract || (Static && !Partial && !HoldsTest) || (Open && !Closed),
            WithProject = WithProject,
        };
    }

    /// <summary><paramref name="test"/>, a test the type holds, with the type's tags before its own, each once.</summary>
    /// <param name="test">The test's node.</param>
    public ExtractNode Tagged(ExtractNode test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Listed is { } listed ? test with { Listed = listed with { Tags = Tags.With(listed.Tags ?? []).Tags } } : test;
    }
}
