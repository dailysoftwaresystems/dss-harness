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
/// An attribute is told by its name, since no reference is resolved: a framework's own, with <c>Attribute</c> after it or
/// not; one whose class the file declares, by what that class is built on; and, on a method no other attribute marks a
/// test, one that ends as a framework's does - <c>WindowsFact</c>. Which framework it is follows from the namespace
/// written before it, else from its name, then from the other attributes of its method and its parameters, then from
/// the file's usings, as far as each tells; where none does, each it may be is said.
/// </para>
/// <para>
/// An attribute hands its declaration on unless it is one of the frameworks' own, which a test says itself, or one the
/// base library only describes a declaration by, to its compiler, its debugger or its reader (<see cref="Describes"/>).
/// Everything else - a route, a command, a serializer's name, one the repository declares - is read by code that finds
/// what carries it, so none of those is a list of names.
/// </para>
/// </remarks>
/// <param name="root">The file's syntax.</param>
/// <param name="usings">Every using directive of the file, its namespaces' among them.</param>
/// <param name="constant">The text an attribute's argument says, where it is a constant the file writes out.</param>
internal sealed class CSharpMarks(CompilationUnitSyntax root, IReadOnlyList<UsingDirectiveSyntax> usings, Func<ExpressionSyntax?, string?> constant)
{
    /// <summary>The property of a data attribute that says the type whose member its cases are.</summary>
    public const string MemberType = "MemberType";

    /// <summary>The property xUnit's and MSTest's attributes title a test by, and MSTest's a row.</summary>
    private const string DisplayName = "DisplayName";

    /// <summary>The property xUnit's data titles a test by, for each case it gives.</summary>
    private const string TestDisplayName = "TestDisplayName";

    /// <summary>What an attribute's class is named by and its use leaves out.</summary>
    private const string Suffix = "Attribute";

    private const string TestClass = "TestClass";

    private const string TestFixture = "TestFixture";

    /// <summary>The frameworks read here, in the order a test says them.</summary>
    private static readonly string[] Frameworks = [CodeTestFrameworks.XUnit, CodeTestFrameworks.NUnit, CodeTestFrameworks.MSTest];

    /// <summary>The properties of the frameworks' data attributes that say a text to a reader: a title, a label, a category, why a case is not run.</summary>
    private static readonly HashSet<string> Texts = new(StringComparer.Ordinal) { "Category", DisplayName, "IgnoreMessage", "Label", "Skip", TestDisplayName };

    /// <summary>The properties of the frameworks' data attributes that name a member beside their cases - what says whether those are run, or titles each - with the one that says its type.</summary>
    private static readonly Dictionary<string, string> Beside = new(StringComparer.Ordinal)
    {
        ["SkipUnless"] = "SkipType",
        ["SkipWhen"] = "SkipType",
        ["DynamicDataDisplayName"] = "DynamicDataDisplayNameDeclaringType",
    };

    /// <summary>The frameworks' attributes by name, and the runtime's that marks what it runs for a whole module.</summary>
    private static readonly Dictionary<string, Meant> Attributes = new(StringComparer.Ordinal)
    {
        ["Fact"] = new(Role.Test, CodeTestFrameworks.XUnit),
        ["Theory"] = new(Role.Test | Role.Cases, CodeTestFrameworks.XUnit, CodeTestFrameworks.NUnit),
        ["InlineData"] = new(Role.Cases | Role.Row, CodeTestFrameworks.XUnit),
        ["MemberData"] = new(Role.Cases | Role.Source, CodeTestFrameworks.XUnit),
        ["ClassData"] = new(Role.Cases | Role.Source, CodeTestFrameworks.XUnit),
        ["Collection"] = new(Role.None, CodeTestFrameworks.XUnit),
        ["CollectionDefinition"] = new(Role.None, CodeTestFrameworks.XUnit),
        ["Trait"] = new(Role.None, CodeTestFrameworks.XUnit),
        ["TestCaseOrderer"] = new(Role.None, CodeTestFrameworks.XUnit),
        ["TestMethodOrderer"] = new(Role.None, CodeTestFrameworks.XUnit),
        ["TestClassOrderer"] = new(Role.None, CodeTestFrameworks.XUnit),
        ["TestCollectionOrderer"] = new(Role.None, CodeTestFrameworks.XUnit),

        ["Test"] = new(Role.Test, CodeTestFrameworks.NUnit),
        ["TestCase"] = new(Role.Test | Role.Cases | Role.Row, CodeTestFrameworks.NUnit),
        ["TestCaseSource"] = new(Role.Test | Role.Cases | Role.Source, CodeTestFrameworks.NUnit),
        ["Combinatorial"] = new(Role.Test | Role.Cases, CodeTestFrameworks.NUnit),
        ["Pairwise"] = new(Role.Test | Role.Cases, CodeTestFrameworks.NUnit),
        ["Sequential"] = new(Role.Test | Role.Cases, CodeTestFrameworks.NUnit),
        ["Values"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["ValueSource"] = new(Role.Source, CodeTestFrameworks.NUnit),
        ["Random"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["Datapoint"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["Datapoints"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["DatapointSource"] = new(Role.Around, CodeTestFrameworks.NUnit),
        [TestFixture] = new(Role.None, CodeTestFrameworks.NUnit),
        ["TestFixtureSource"] = new(Role.Source, CodeTestFrameworks.NUnit),
        ["SetUpFixture"] = new(Role.Project, CodeTestFrameworks.NUnit),
        ["SetUp"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["TearDown"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["OneTimeSetUp"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["OneTimeTearDown"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["TestFixtureSetUp"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["TestFixtureTearDown"] = new(Role.Around, CodeTestFrameworks.NUnit),
        ["Apartment"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["Explicit"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["FixtureLifeCycle"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["NonParallelizable"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["Parallelizable"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["SingleThreaded"] = new(Role.None, CodeTestFrameworks.NUnit),
        ["TestOf"] = new(Role.None, CodeTestFrameworks.NUnit),

        ["TestMethod"] = new(Role.Test, CodeTestFrameworks.MSTest),
        ["DataTestMethod"] = new(Role.Test | Role.Cases, CodeTestFrameworks.MSTest),
        ["DataRow"] = new(Role.Cases | Role.Row, CodeTestFrameworks.MSTest),
        ["DataSource"] = new(Role.Cases, CodeTestFrameworks.MSTest),
        ["DynamicData"] = new(Role.Cases | Role.Source, CodeTestFrameworks.MSTest),
        [TestClass] = new(Role.Type, CodeTestFrameworks.MSTest),
        ["TestInitialize"] = new(Role.Around, CodeTestFrameworks.MSTest),
        ["TestCleanup"] = new(Role.Around, CodeTestFrameworks.MSTest),
        ["ClassInitialize"] = new(Role.Around, CodeTestFrameworks.MSTest),
        ["ClassCleanup"] = new(Role.Around, CodeTestFrameworks.MSTest),
        ["AssemblyInitialize"] = new(Role.Project, CodeTestFrameworks.MSTest),
        ["AssemblyCleanup"] = new(Role.Project, CodeTestFrameworks.MSTest),
        ["GlobalTestInitialize"] = new(Role.Project, CodeTestFrameworks.MSTest),
        ["GlobalTestCleanup"] = new(Role.Project, CodeTestFrameworks.MSTest),
        ["DeploymentItem"] = new(Role.None, CodeTestFrameworks.MSTest),
        ["DoNotParallelize"] = new(Role.None, CodeTestFrameworks.MSTest),
        ["ExpectedException"] = new(Role.None, CodeTestFrameworks.MSTest),
        ["TestCategory"] = new(Role.None, CodeTestFrameworks.MSTest),
        ["TestProperty"] = new(Role.None, CodeTestFrameworks.MSTest),

        ["Ignore"] = new(Role.None, CodeTestFrameworks.NUnit, CodeTestFrameworks.MSTest),
        ["ModuleInitializer"] = new(Role.Project),
    };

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
        ("Test", new Meant(Role.Test, Frameworks)),
    ];

    /// <summary>
    /// The base library's attributes that only describe what carries them - to the compiler, the runtime's loading of it, a
    /// debugger, an analyzer or a reader - by namespace: no code finds a declaration by one to call it or make it.
    /// </summary>
    private static readonly HashSet<string> Describes = new(StringComparer.Ordinal)
    {
        // System
        "AttributeUsage", "CLSCompliant", "ContextStatic", "Flags", "LoaderOptimization", "MTAThread", "NonSerialized", "Obsolete", "STAThread", "ThreadStatic",

        // System.CodeDom.Compiler, System.Reflection and System.Text.RegularExpressions
        "GeneratedCode", "DefaultMember", "Obfuscation", "GeneratedRegex",

        // System.ComponentModel
        "Browsable", "Category", "DefaultValue", "Description", "DesignerCategory", "DesignerSerializationVisibility", "DisplayName", "EditorBrowsable",

        // System.Diagnostics
        "Conditional", "DebuggerBrowsable", "DebuggerDisableUserUnhandledExceptions", "DebuggerDisplay", "DebuggerHidden", "DebuggerNonUserCode",
        "DebuggerStepThrough", "DebuggerStepperBoundary", "DebuggerTypeProxy", "DebuggerVisualizer", "StackTraceHidden",

        // System.Diagnostics.CodeAnalysis and System.Diagnostics.Contracts
        "AllowNull", "ConstantExpected", "DisallowNull", "DoesNotReturn", "DoesNotReturnIf", "DynamicDependency", "DynamicallyAccessedMembers",
        "ExcludeFromCodeCoverage", "Experimental", "FeatureGuard", "FeatureSwitchDefinition", "MaybeNull", "MaybeNullWhen", "MemberNotNull",
        "MemberNotNullWhen", "NotNull", "NotNullIfNotNull", "NotNullWhen", "Pure", "RequiresAssemblyFiles", "RequiresDynamicCode",
        "RequiresUnreferencedCode", "SetsRequiredMembers", "StringSyntax", "SuppressMessage", "UnconditionalSuppressMessage", "UnscopedRef",

        // System.Runtime.CompilerServices
        "AsyncIteratorMethodBuilder", "AsyncMethodBuilder", "CollectionBuilder", "CompilerFeatureRequired", "CompilerGenerated", "EnumeratorCancellation",
        "Extension", "IndexerName", "InlineArray", "InterpolatedStringHandler", "InterpolatedStringHandlerArgument", "IsReadOnly", "IsUnmanaged",
        "MethodImpl", "Nullable", "NullableContext", "OverloadResolutionPriority", "PreserveBaseOverrides", "RequiredMember", "SkipLocalsInit",
        "SpecialName", "TupleElementNames", "TypeForwardedFrom", "UnsafeAccessor", "UnsafeAccessorType",

        // System.Runtime.InteropServices
        "BestFitMapping", "DefaultDllImportSearchPaths", "DefaultParameterValue", "DllImport", "FieldOffset", "In", "LibraryImport", "MarshalAs", "Optional",
        "Out", "PreserveSig", "StructLayout", "SuppressGCTransition", "UnmanagedCallConv", "UnmanagedFunctionPointer",

        // System.Runtime.Versioning
        "ComponentGuarantees", "NonVersionable", "ObsoletedOSPlatform", "RequiresPreviewFeatures", "ResourceConsumption", "ResourceExposure",
        "SupportedOSPlatform", "SupportedOSPlatformGuard", "UnsupportedOSPlatform", "UnsupportedOSPlatformGuard",

        // System.Security
        "SecurityCritical", "SecuritySafeCritical", "SecurityTransparent", "SuppressUnmanagedCodeSecurity",
    };

    /// <summary>The frameworks whose namespaces the file uses.</summary>
    private readonly HashSet<string> _used = usings.Select(directive => FrameworkOf(CSharpExtractor.Written(directive.NamespaceOrType))).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>What each class of the file is built on first, each by its name as an attribute's use writes it.</summary>
    private readonly Dictionary<string, string> _bases = Bases(root);

    /// <summary>What each attribute whose name is no framework's was found to mean, so a chain of classes of any length is read once.</summary>
    private readonly Dictionary<string, Meant?> _meant = new(StringComparer.Ordinal);

    /// <summary>The name <paramref name="attribute"/> is written by, with no namespace, type arguments or <c>Attribute</c> at its end; <see langword="null"/> where the file is cut inside it.</summary>
    /// <param name="attribute">The attribute.</param>
    public static string? NameOf(AttributeSyntax attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return CSharpExtractor.NameOf(attribute.Name) is { } named ? Short(CSharpExtractor.Plain(named.Name)) : null;
    }

    /// <summary>Whether <paramref name="property"/>, one of a data attribute's, says a text to a reader, and so names no member; none does where it is none.</summary>
    /// <param name="property">The property's name, where an argument gives one.</param>
    public static bool IsText(string? property) => property is not null && Texts.Contains(property);

    /// <summary>The property of a data attribute that says the type of the member <paramref name="property"/> names; <see langword="null"/> where that names none beside its cases.</summary>
    /// <param name="property">The property's name, where an argument gives one.</param>
    public static string? TypedBy(string? property) => property is null ? null : Beside.GetValueOrDefault(property);

    /// <summary>Whether <paramref name="property"/>, one of a data attribute's, says the type of a member named beside its cases (<see cref="TypedBy"/>), and so none of theirs.</summary>
    /// <param name="property">The property's name, where an argument gives one.</param>
    public static bool IsTypeBeside(string? property) => property is not null && Beside.ContainsValue(property);

    /// <summary>
    /// What a runner lists <paramref name="method"/> by where its attributes mark it a test, with its own tags alone;
    /// <see langword="null"/> where none does.
    /// </summary>
    /// <param name="method">The method.</param>
    public ExtractTest? Listed(MethodDeclarationSyntax method)
    {
        ArgumentNullException.ThrowIfNull(method);

        var own = Of(method.AttributeLists).ToList();
        var tests = own.Where(attribute => attribute.Is(Role.Test)).ToList();

        // A name that only ends as a framework's is one where nothing else marks the test: [Fact, UnitTest] is xUnit's.
        if (tests.Count == 0)
        {
            tests = [.. own.Where(attribute => attribute.Meant is null).Select(attribute => attribute with { Meant = EndsAs(attribute.Name) }).Where(attribute => attribute.Is(Role.Test))];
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
        var rows = own.Where(attribute => attribute.Is(Role.Row)).ToList();
        var only = rows.Count == 1 && !own.Exists(attribute => attribute.Is(Role.Source)) ? CaseTitle(rows[0]) : null;

        return new ExtractTest(frameworks)
        {
            Name = method.Identifier.ValueText,
            Title = only ?? DataTitle(own) ?? tests.Select(Title).FirstOrDefault(title => title is not null),
            Cases = only is null && (method.ParameterList.Parameters.Count > 0 || tests.Concat(own).Any(attribute => attribute.Is(Role.Cases))),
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

        // NUnit makes a generic class's tests of the types its fixture attribute says, one it inherits among them.
        var closes = (_used.Count == 0 || _used.Contains(CodeTestFrameworks.NUnit))
            && (own.Exists(Fills) || (part.BaseList is { Types.Count: > 0 } bases && CSharpExtractor.NameOf(bases.Types[0].Type) is { } first && !CSharpExtractor.LooksLikeInterface(first.Name)));

        type.Abstract |= part is InterfaceDeclarationSyntax || part.Modifiers.Any(SyntaxKind.AbstractKeyword);
        type.Static |= part.Modifiers.Any(SyntaxKind.StaticKeyword);
        type.Partial |= part.Modifiers.Any(SyntaxKind.PartialKeyword);
        type.Open |= isClass && generic;
        type.Closed |= closes;
        type.Test |= own.Exists(attribute => attribute.Is(Role.Type) || attribute.Name.EndsWith(TestClass, StringComparison.Ordinal));
        type.WithProject |= own.Exists(attribute => attribute.Is(Role.Project));
        type.Found |= IsFound(part.AttributeLists);
        type.Tags = type.Tags.With(Tags(part.AttributeLists));

        // Whether a fixture attribute says types, or arguments they follow from.
        static bool Fills(Attributed attribute)
            => attribute.Name == "TestFixtureSource"
                || (attribute.Name == TestFixture && (CSharpExtractor.NameOf(attribute.Syntax.Name) is { } named && named.Name.Contains('`', StringComparison.Ordinal)
                    || (attribute.Syntax.ArgumentList?.Arguments.Any(argument => argument.NameEquals is null || argument.NameEquals.Name.Identifier.ValueText == "TypeArgs") ?? false)));
    }

    /// <summary>
    /// Whether what makes, unmakes or runs the type that holds <paramref name="member"/> runs it too: a constructor, a
    /// finalizer, what disposes of a value or begins it asynchronously, and what a framework runs around its tests. A
    /// value's own field or property is made so too, where it is given one as it is declared: its extractor says that.
    /// </summary>
    /// <param name="member">The member.</param>
    public bool IsAround(BaseMethodDeclarationSyntax member) => member switch
    {
        ConstructorDeclarationSyntax or DestructorDeclarationSyntax => true,
        MethodDeclarationSyntax method => IsAround(method.AttributeLists) || (!method.Modifiers.Any(SyntaxKind.StaticKeyword) && method.Identifier.ValueText switch
        {
            "Dispose" or "DisposeAsync" => true,
            "InitializeAsync" => method.ParameterList.Parameters.Count == 0,
            _ => false,
        }),
        _ => false,
    };

    /// <summary>Whether an attribute of <paramref name="lists"/> has a framework run what carries it around its type's tests, or read it for them.</summary>
    /// <param name="lists">A declaration's attributes.</param>
    public bool IsAround(SyntaxList<AttributeListSyntax> lists) => Of(lists).Any(attribute => attribute.Is(Role.Around));

    /// <summary>Whether an attribute of <paramref name="lists"/> has what carries it run for the whole project.</summary>
    /// <param name="lists">A declaration's attributes.</param>
    public bool IsProject(SyntaxList<AttributeListSyntax> lists) => Of(lists).Any(attribute => attribute.Is(Role.Project));

    /// <summary>Whether an attribute of <paramref name="lists"/> hands what carries it to code that does not name it.</summary>
    /// <param name="lists">A declaration's attributes.</param>
    public bool IsFound(SyntaxList<AttributeListSyntax> lists) => Of(lists).Any(IsOther);

    /// <summary>
    /// The attributes of <paramref name="lists"/> that name where the cases of what carries them are: a framework's own that
    /// do and, where <paramref name="others"/> says so, each that is none's, which may.
    /// </summary>
    /// <param name="lists">A declaration's attributes.</param>
    /// <param name="others">Whether an attribute no framework declares counts, as it does on a test.</param>
    public IEnumerable<AttributeSyntax> Sources(SyntaxList<AttributeListSyntax> lists, bool others)
        => Of(lists).Where(attribute => attribute.Is(Role.Source) || (others && IsOther(attribute))).Select(attribute => attribute.Syntax);

    /// <summary>Whether <paramref name="attribute"/> is none of the frameworks', and more than a description of what carries it.</summary>
    private static bool IsOther(Attributed attribute) => attribute.Meant is null && !Describes.Contains(attribute.Name);

    /// <summary>The tags <paramref name="lists"/> put on a test or on every test of a type, where each is a constant: a trait's name and value, a category.</summary>
    private List<string> Tags(SyntaxList<AttributeListSyntax> lists)
    {
        var tags = new List<string>();

        foreach (var attribute in Of(lists))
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
        => attributes.Where(attribute => attribute.Is(Role.Row | Role.Source) && attribute.Meant is { Frameworks: [CodeTestFrameworks.XUnit] })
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
    {
        foreach (var attribute in lists.SelectMany(list => list.Attributes))
        {
            if (CSharpExtractor.NameOf(attribute.Name) is { } named && Short(CSharpExtractor.Plain(named.Name)) is var name)
            {
                yield return new Attributed(attribute, name, named.Qualifier, MeantBy(name));
            }
        }
    }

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

    /// <summary><paramref name="name"/> without <c>Attribute</c> at its end, where more stands before it.</summary>
    private static string Short(string name)
        => name.Length > Suffix.Length && name.EndsWith(Suffix, StringComparison.Ordinal) ? name[..^Suffix.Length] : name;

    /// <summary>What a framework's attribute is to a test.</summary>
    [Flags]
    private enum Role
    {
        /// <summary>One of its framework's, and nothing more that is read.</summary>
        None = 0,

        /// <summary>Its method is a test.</summary>
        Test = 1,

        /// <summary>Its method is run as several cases.</summary>
        Cases = 2,

        /// <summary>It is one of the cases itself.</summary>
        Row = 4,

        /// <summary>Its arguments name where the cases are.</summary>
        Source = 8,

        /// <summary>Its type is one whose tests are run.</summary>
        Type = 16,

        /// <summary>What carries it is run around its type's tests, or read for them.</summary>
        Around = 32,

        /// <summary>What carries it is run for the whole project.</summary>
        Project = 64,
    }

    /// <summary>What an attribute means: what it is to a test, and the frameworks that have one of its name.</summary>
    private sealed record Meant(Role Role, params string[] Frameworks);

    /// <summary>An attribute as it is written.</summary>
    /// <param name="Syntax">The attribute.</param>
    /// <param name="Name">Its name (<see cref="NameOf"/>).</param>
    /// <param name="Qualifier">What is written before its name.</param>
    /// <param name="Meant">What it means; none where it is no framework's.</param>
    private sealed record Attributed(AttributeSyntax Syntax, string Name, string? Qualifier, Meant? Meant)
    {
        /// <summary>Whether it is <paramref name="role"/> to a test.</summary>
        public bool Is(Role role) => Meant is not null && (Meant.Role & role) != Role.None;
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

    /// <summary>Whether an attribute marks it a type whose tests are run.</summary>
    public bool Test { get; set; }

    /// <summary>Whether it holds a test in this file.</summary>
    public bool HoldsTest { get; set; }

    /// <summary>Whether it is run for the whole project.</summary>
    public bool WithProject { get; set; }

    /// <summary>Whether an attribute hands it to code that does not name it.</summary>
    public bool Found { get; set; }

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
            Unmade = Abstract || Static,
            WithProject = WithProject,
            Found = Found && !Test && !HoldsTest && !WithProject,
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
