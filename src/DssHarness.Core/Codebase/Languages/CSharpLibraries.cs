using DssHarness.Core.Output;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What C#'s resolver reads of code outside the repository by the symbols its compiler binds - each member by its documentation
/// id, or, of reflection's and the scanners' models, by the documentation id of the type that declares it and its name, every
/// overload alike - never a name the code writes: the one place each library's model is said, read by the reader that fills the bound model
/// (<see cref="CSharpExtractor"/>, <see cref="CSharpBinder"/>) and by the help. A member a model names is one the code calls as
/// the compiler bound it, whatever the code names it by - an inherited member by the type that declares it, an extension by its
/// static class - so a type of the repository's of the same name is never taken for it.
/// </summary>
public static class CSharpLibraries
{
    /// <summary>A search of a directory kept to its own files, by documentation id: one given any other option reads below it too (<see cref="CSharpPaths"/>).</summary>
    public const string TopDirectoryOnly = "F:System.IO.SearchOption.TopDirectoryOnly";

    /// <summary>The separator of a path's names the platform writes, by documentation id: one of a path's separators (<see cref="CSharpPaths"/>).</summary>
    public const string DirectorySeparator = "F:System.IO.Path.DirectorySeparatorChar";

    /// <summary>The other separator of a path's names the platform reads, by documentation id (<see cref="CSharpPaths"/>).</summary>
    public const string AltDirectorySeparator = "F:System.IO.Path.AltDirectorySeparatorChar";

    /// <summary>
    /// How each test framework whose data sources are read as it finds them finds the member one names (<see cref="CSharpDataRule"/>),
    /// by the documentation id of the attribute class a data attribute is built on - each read from the framework's own code
    /// of the releases <see cref="DataLines"/> names: xUnit v2's MemberData, xUnit v3's, MSTest's DynamicData of the line that
    /// has no AutoDetect kind. A rule is an attribute's only where the assembly the compilation binds that class to is one of
    /// those releases (<see cref="Reads"/>). A data attribute built on none of them, or on one of a release whose code was not
    /// read - NUnit's, whose assemblies were read of no version, among them - names a member of its name on the type it says,
    /// else the test's, and each type that one is built on.
    /// </summary>
    public static IReadOnlyDictionary<string, CSharpDataRule> DataSources { get; } = Table<string, CSharpDataRule>(
    [
        ("T:Xunit.MemberDataAttributeBase", CSharpDataRule.XunitTwo),
        ("T:Xunit.v3.MemberDataAttributeBase", CSharpDataRule.XunitThree),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DynamicDataAttribute", CSharpDataRule.MSTest),
    ]);

    /// <summary>The releases of xunit.v3.core whose code xUnit v3's rules were read from: its MemberData's and its SkipUnless's and SkipWhen's.</summary>
    private static readonly CSharpDataLine XunitThreeLine = new("xunit.v3.core", new Version(3, 2, 2, 0), new Version(4, 0, 4, 0), Versioned: true);

    /// <summary>
    /// The releases of each framework's assembly whose code each data rule was read from, by the rule (<see cref="CSharpDataLine"/>):
    /// xUnit v2's of xunit.core 2.9.2 and 2.9.3; xUnit v3's of xunit.v3.core 3.2.2 to 4.0.4; MSTest's of its test framework's
    /// assembly 3.1.1. What a framework of another release finds - a later one, an earlier one, a prerelease that says no
    /// release by a stamped assembly version - its code was not read for, so none of these rules is its. xUnit's packages stamp each assembly's version with its release, as well as its
    /// informational version; MSTest's keeps its test framework's assembly version 14.0.0.0 over every release, so only its
    /// informational version tells one.
    /// </summary>
    public static IReadOnlyDictionary<CSharpDataRule, CSharpDataLine> DataLines { get; } = Table<CSharpDataRule, CSharpDataLine>(
    [
        (CSharpDataRule.XunitTwo, new("xunit.core", new Version(2, 9, 2, 0), new Version(2, 9, 3, 0), Versioned: true)),
        (CSharpDataRule.XunitThree, XunitThreeLine),
        (CSharpDataRule.XunitSkip, XunitThreeLine),
        (CSharpDataRule.MSTest, new("Microsoft.VisualStudio.TestPlatform.TestFramework", new Version(3, 1, 1, 0), new Version(3, 1, 1, 0), Versioned: false)),
    ]);

    /// <summary>
    /// Whether <paramref name="rule"/> is how the framework whose class <paramref name="type"/> is - a framework's attribute class
    /// as the compilation binds it - finds a member: whether the assembly that declares it is one of the releases the rule was
    /// read of (<see cref="DataLines"/>).
    /// </summary>
    /// <param name="rule">A data rule.</param>
    /// <param name="type">The framework's class the rule is read by, as the compilation binds it; none where it binds none.</param>
    internal static bool Reads(CSharpDataRule rule, INamedTypeSymbol? type)
        => LineOf(rule, type) is ({ } line, { } assembly) && ReleaseOf(assembly, line.Versioned) is { } release && release >= line.Lowest && release <= line.Highest;

    /// <summary>
    /// Why <paramref name="rule"/> is not read where <paramref name="type"/>'s assembly is of the line it was read of by its name
    /// but tells no release it is of (<see cref="ReleaseOf"/>): a member is then found by its name as of a release no rule is
    /// read of, a doubt, said; null where it tells one, or is of another assembly.
    /// </summary>
    /// <param name="rule">A data rule.</param>
    /// <param name="type">The framework's class the rule is read by, as the compilation binds it; none where it binds none.</param>
    internal static string? Untold(CSharpDataRule rule, INamedTypeSymbol? type)
        => LineOf(rule, type) is ({ } line, { } assembly) && ReleaseOf(assembly, line.Versioned) is null
            ? $"'{assembly.Identity.Name}' tells no release it is of - no informational version that is a release's number - a prerelease's is none -, nor an assembly version its framework stamps with its release - so its framework's rule of a data source is not read, and the member is found by its name"
            : null;

    /// <summary>The line <paramref name="rule"/> was read of, and <paramref name="type"/>'s assembly where it is that line's by its name: the one match of a class's assembly to a line.</summary>
    private static (CSharpDataLine? Line, IAssemblySymbol? Assembly) LineOf(CSharpDataRule rule, INamedTypeSymbol? type)
        => DataLines.TryGetValue(rule, out var line) && type?.OriginalDefinition.ContainingAssembly is { } assembly
            && string.Equals(assembly.Identity.Name, line.Assembly, StringComparison.OrdinalIgnoreCase)
            ? (line, assembly)
            : (null, null);

    /// <summary>The attribute an assembly says the release it is of by, as a package's build stamps it.</summary>
    public const string InformationalVersionType = "T:System.Reflection.AssemblyInformationalVersionAttribute";

    /// <summary>
    /// The release <paramref name="assembly"/> says it is of, of four parts, a part it leaves out 0: its informational version -
    /// what a package's build stamps it with, the commit of its source after a '+' left out - where that is a release's
    /// number; else - where it bears none, one that says no version, or one that says a prerelease (a release's number, '-'
    /// and a label after it), which is no release's number - its assembly version, where its framework stamps that with its
    /// release (<paramref name="versioned"/>) and it is not 0.0.0.0 - of one that keeps it the same over many releases, as
    /// MSTest's does, it says none. None where neither tells one. Read of the attributes it bears, as many as its library
    /// gives it, whatever the repository holds.
    /// </summary>
    /// <param name="assembly">An assembly a compilation references.</param>
    /// <param name="versioned">Whether its framework stamps its assembly version with its release (<see cref="CSharpDataLine.Versioned"/>).</param>
    internal static Version? ReleaseOf(IAssemblySymbol assembly, bool versioned)
    {
        foreach (var data in Work.Each(assembly.GetAttributes()))
        {
            if (IdOf(data.AttributeClass) == InformationalVersionType && data.ConstructorArguments is [{ Value: string said }])
            {
                var stated = said.Split('+')[0];

                if (Version.TryParse(stated, out var version))
                {
                    return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
                }

                break;
            }
        }

        return versioned && assembly.Identity.Version is { } identity && identity != new Version(0, 0, 0, 0) ? identity : null;
    }

    /// <summary>
    /// The classes the frameworks' data attributes are built on that declare the properties those share - what each case is
    /// titled, whether it is skipped and the member that says so - by documentation id, as xunit.v3.core 3.2.2 to 4.0.4 and
    /// xunit.core 2.9.2 and 2.9.3 declare them.
    /// </summary>
    private static readonly IReadOnlySet<string> DataBases = Set<string>(["T:Xunit.v3.DataAttribute", "T:Xunit.Sdk.DataAttribute"]);

    /// <summary>
    /// Whether <paramref name="type"/> is one of the frameworks' test or data attribute classes (<see cref="TestAttributes"/>,
    /// <see cref="DataSources"/>, <see cref="DataBases"/>), whose properties of the names <see cref="CSharpMarks"/> knows say a
    /// text to a reader or name a member beside a test's cases; none of the repository's own is.
    /// </summary>
    /// <param name="type">The type that declares a property an attribute's named argument sets, as its compiler binds it.</param>
    internal static bool DeclaresTestProperties(INamedTypeSymbol? type)
        => IdOf(type?.OriginalDefinition) is { } id && (TestAttributes.ContainsKey(id) || DataSources.ContainsKey(id) || DataBases.Contains(id));

    /// <summary>The metadata name of the attribute class an xUnit collection's definition bears, or is built on.</summary>
    internal const string CollectionDefinition = "Xunit.CollectionDefinitionAttribute";

    /// <summary>
    /// The test frameworks' attributes - xUnit's, as xunit.core 2.9.3 and xunit.v3.core 3.2.2 to 4.0.4 declare them, NUnit's and
    /// MSTest's - and the runtime's that runs a method for its whole module, by the documentation id of each attribute class:
    /// what each says of what carries it and the framework whose it is. Of a file a compiler binds, an attribute is the one its
    /// class is or is built on, each class from its own up (<see cref="CSharpMarks"/>); of one none binds, by the name of one of
    /// them as it is written. A framework's id stands of every version that declares it; these are no library a build must
    /// reference, so none is in <see cref="All"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, CSharpTestAttribute> TestAttributes { get; } = Table<string, CSharpTestAttribute>(
    [
        ("T:Xunit.FactAttribute", new(CSharpTestRoles.Test, CodeTestFrameworks.XUnit)),
        ("T:Xunit.CulturedFactAttribute", new(CSharpTestRoles.Test, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TheoryAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.XUnit)),
        ("T:Xunit.CulturedTheoryAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.XUnit)),
        ("T:Xunit.InlineDataAttribute", new(CSharpTestRoles.Cases | CSharpTestRoles.Row, CodeTestFrameworks.XUnit)),
        ("T:Xunit.MemberDataAttribute", new(CSharpTestRoles.Cases | CSharpTestRoles.Source, CodeTestFrameworks.XUnit) { NamesItsMember = true }),
        ("T:Xunit.ClassDataAttribute", new(CSharpTestRoles.Cases | CSharpTestRoles.Source, CodeTestFrameworks.XUnit)),
        ("T:Xunit.ClassDataAttribute`1", new(CSharpTestRoles.Cases | CSharpTestRoles.Source, CodeTestFrameworks.XUnit)),
        ("T:Xunit.CollectionAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit) { Collection = true }),
        ("T:Xunit.CollectionAttribute`1", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit) { Collection = true }),
        ($"T:{CollectionDefinition}", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TraitAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestCaseOrdererAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestCaseOrdererAttribute`1", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestMethodOrdererAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestMethodOrdererAttribute`1", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestClassOrdererAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestClassOrdererAttribute`1", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestCollectionOrdererAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),
        ("T:Xunit.TestCollectionOrdererAttribute`1", new(CSharpTestRoles.None, CodeTestFrameworks.XUnit)),

        ("T:NUnit.Framework.TestAttribute", new(CSharpTestRoles.Test, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TheoryAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TestCaseAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases | CSharpTestRoles.Row, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TestCaseSourceAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases | CSharpTestRoles.Source, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.CombinatorialAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.PairwiseAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.SequentialAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.ValuesAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.ValueSourceAttribute", new(CSharpTestRoles.Source, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.RandomAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.DatapointAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.DatapointsAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.DatapointSourceAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TestFixtureAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit) { Fixture = true }),
        ("T:NUnit.Framework.TestFixtureSourceAttribute", new(CSharpTestRoles.Source, CodeTestFrameworks.NUnit) { Fixture = true }),
        ("T:NUnit.Framework.SetUpFixtureAttribute", new(CSharpTestRoles.Project, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.SetUpAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TearDownAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.OneTimeSetUpAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.OneTimeTearDownAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TestFixtureSetUpAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TestFixtureTearDownAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.ApartmentAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.CategoryAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.ExplicitAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.FixtureLifeCycleAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.IgnoreAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.NonParallelizableAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.ParallelizableAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.SingleThreadedAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),
        ("T:NUnit.Framework.TestOfAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.NUnit)),

        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute", new(CSharpTestRoles.Test, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethodAttribute", new(CSharpTestRoles.Test | CSharpTestRoles.Cases, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DataRowAttribute", new(CSharpTestRoles.Cases | CSharpTestRoles.Row, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DataSourceAttribute", new(CSharpTestRoles.Cases, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DynamicDataAttribute", new(CSharpTestRoles.Cases | CSharpTestRoles.Source, CodeTestFrameworks.MSTest) { NamesItsMember = true }),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.TestClassAttribute", new(CSharpTestRoles.Type, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.TestInitializeAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.TestCleanupAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.ClassInitializeAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.ClassCleanupAttribute", new(CSharpTestRoles.Around, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.AssemblyInitializeAttribute", new(CSharpTestRoles.Project, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.AssemblyCleanupAttribute", new(CSharpTestRoles.Project, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.GlobalTestInitializeAttribute", new(CSharpTestRoles.Project, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.GlobalTestCleanupAttribute", new(CSharpTestRoles.Project, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DeploymentItemAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.DoNotParallelizeAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.ExpectedExceptionAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.IgnoreAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.TestCategoryAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.MSTest)),
        ("T:Microsoft.VisualStudio.TestTools.UnitTesting.TestPropertyAttribute", new(CSharpTestRoles.None, CodeTestFrameworks.MSTest)),

        ("T:System.Runtime.CompilerServices.ModuleInitializerAttribute", new(CSharpTestRoles.Project, null)),
    ]);

    /// <summary>The ids of the frameworks' attributes (<see cref="TestAttributes"/>) whose facts <paramref name="says"/> holds of, a set-shaped model made as every one is (<see cref="Set{T}"/>).</summary>
    private static IReadOnlySet<string> Saying(Func<CSharpTestAttribute, bool> says)
        => Set<string>([.. TestAttributes.Where(attribute => says(attribute.Value)).Select(attribute => attribute.Key)]);

    /// <summary>
    /// The data attributes of the frameworks <see cref="DataSources"/> reads whose own constructors say what their member is,
    /// by documentation id (<see cref="CSharpTestAttribute.NamesItsMember"/>): xUnit's MemberData, the member's name and then
    /// the arguments it is given; MSTest's DynamicData, the name, the type it is of and the kind it is. One built on them by a
    /// constructor of its own gives a name by each argument that may be one (<see cref="CSharpDataSource.NamesOf"/>).
    /// </summary>
    public static IReadOnlySet<string> DataSourceAttributes { get; } = Saying(said => said.NamesItsMember);

    /// <summary>
    /// The attribute classes a test class says its xUnit collection by, by documentation id
    /// (<see cref="CSharpTestAttribute.Collection"/>) - by a name or a type, xUnit v2's and v3's alike, v3's type argument
    /// besides: what a class inherits of its bases as reflection gives the framework a class's attributes
    /// (<see cref="CSharpInheritedAttributes"/>), each as its own AttributeUsage says.
    /// </summary>
    public static IReadOnlySet<string> CollectionAttributes { get; } = Saying(said => said.Collection);

    /// <summary>
    /// The attribute classes NUnit makes a test class of, which may say the types it fills a generic one's type parameters
    /// with, by documentation id (<see cref="CSharpTestAttribute.Fixture"/>): what a class inherits of its bases as reflection
    /// gives NUnit a class's attributes (<see cref="CSharpInheritedAttributes"/>), each as its own AttributeUsage says.
    /// </summary>
    public static IReadOnlySet<string> FixtureAttributes { get; } = Saying(said => said.Fixture);

    /// <summary>
    /// The base library's attributes that only describe what carries them - to the compiler, the runtime's loading of it, a
    /// debugger, an analyzer or a reader - by the documentation id of each class, as the runtime's reference assemblies
    /// declare it public: no code finds a declaration by one to call it or make it, so one hands nothing on
    /// (<see cref="CSharpMarks"/>).
    /// </summary>
    public static IReadOnlySet<string> DescribingAttributes { get; } = Set<string>(
    [
        "T:System.AttributeUsageAttribute", "T:System.CLSCompliantAttribute", "T:System.ContextStaticAttribute", "T:System.FlagsAttribute",
        "T:System.LoaderOptimizationAttribute", "T:System.MTAThreadAttribute", "T:System.NonSerializedAttribute", "T:System.ObsoleteAttribute",
        "T:System.STAThreadAttribute", "T:System.ThreadStaticAttribute",

        "T:System.CodeDom.Compiler.GeneratedCodeAttribute", "T:System.Reflection.DefaultMemberAttribute", "T:System.Reflection.ObfuscationAttribute",
        "T:System.Text.RegularExpressions.GeneratedRegexAttribute",

        "T:System.ComponentModel.BrowsableAttribute", "T:System.ComponentModel.CategoryAttribute", "T:System.ComponentModel.DefaultValueAttribute",
        "T:System.ComponentModel.DescriptionAttribute", "T:System.ComponentModel.DesignerCategoryAttribute",
        "T:System.ComponentModel.DesignerSerializationVisibilityAttribute", "T:System.ComponentModel.DisplayNameAttribute",
        "T:System.ComponentModel.EditorBrowsableAttribute",

        "T:System.Diagnostics.ConditionalAttribute", "T:System.Diagnostics.DebuggerBrowsableAttribute",
        "T:System.Diagnostics.DebuggerDisableUserUnhandledExceptionsAttribute", "T:System.Diagnostics.DebuggerDisplayAttribute",
        "T:System.Diagnostics.DebuggerHiddenAttribute", "T:System.Diagnostics.DebuggerNonUserCodeAttribute", "T:System.Diagnostics.DebuggerStepThroughAttribute",
        "T:System.Diagnostics.DebuggerStepperBoundaryAttribute", "T:System.Diagnostics.DebuggerTypeProxyAttribute",
        "T:System.Diagnostics.DebuggerVisualizerAttribute", "T:System.Diagnostics.StackTraceHiddenAttribute",

        "T:System.Diagnostics.CodeAnalysis.AllowNullAttribute", "T:System.Diagnostics.CodeAnalysis.ConstantExpectedAttribute",
        "T:System.Diagnostics.CodeAnalysis.DisallowNullAttribute", "T:System.Diagnostics.CodeAnalysis.DoesNotReturnAttribute",
        "T:System.Diagnostics.CodeAnalysis.DoesNotReturnIfAttribute", "T:System.Diagnostics.CodeAnalysis.DynamicDependencyAttribute",
        "T:System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute", "T:System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute",
        "T:System.Diagnostics.CodeAnalysis.ExperimentalAttribute", "T:System.Diagnostics.CodeAnalysis.FeatureGuardAttribute",
        "T:System.Diagnostics.CodeAnalysis.FeatureSwitchDefinitionAttribute", "T:System.Diagnostics.CodeAnalysis.MaybeNullAttribute",
        "T:System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute", "T:System.Diagnostics.CodeAnalysis.MemberNotNullAttribute",
        "T:System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute", "T:System.Diagnostics.CodeAnalysis.NotNullAttribute",
        "T:System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute", "T:System.Diagnostics.CodeAnalysis.NotNullWhenAttribute",
        "T:System.Diagnostics.Contracts.PureAttribute", "T:System.Diagnostics.CodeAnalysis.RequiresAssemblyFilesAttribute",
        "T:System.Diagnostics.CodeAnalysis.RequiresDynamicCodeAttribute", "T:System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute",
        "T:System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute", "T:System.Diagnostics.CodeAnalysis.StringSyntaxAttribute",
        "T:System.Diagnostics.CodeAnalysis.SuppressMessageAttribute", "T:System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute",
        "T:System.Diagnostics.CodeAnalysis.UnscopedRefAttribute",

        "T:System.Runtime.CompilerServices.AsyncMethodBuilderAttribute", "T:System.Runtime.CompilerServices.CollectionBuilderAttribute",
        "T:System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute", "T:System.Runtime.CompilerServices.CompilerGeneratedAttribute",
        "T:System.Runtime.CompilerServices.EnumeratorCancellationAttribute", "T:System.Runtime.CompilerServices.ExtensionAttribute",
        "T:System.Runtime.CompilerServices.IndexerNameAttribute", "T:System.Runtime.CompilerServices.InlineArrayAttribute",
        "T:System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute", "T:System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute",
        "T:System.Runtime.CompilerServices.IsReadOnlyAttribute", "T:System.Runtime.CompilerServices.IsUnmanagedAttribute",
        "T:System.Runtime.CompilerServices.MethodImplAttribute", "T:System.Runtime.CompilerServices.NullableAttribute",
        "T:System.Runtime.CompilerServices.NullableContextAttribute", "T:System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute",
        "T:System.Runtime.CompilerServices.PreserveBaseOverridesAttribute", "T:System.Runtime.CompilerServices.RequiredMemberAttribute",
        "T:System.Runtime.CompilerServices.SkipLocalsInitAttribute", "T:System.Runtime.CompilerServices.SpecialNameAttribute",
        "T:System.Runtime.CompilerServices.TupleElementNamesAttribute", "T:System.Runtime.CompilerServices.TypeForwardedFromAttribute",
        "T:System.Runtime.CompilerServices.UnsafeAccessorAttribute", "T:System.Runtime.CompilerServices.UnsafeAccessorTypeAttribute",

        "T:System.Runtime.InteropServices.BestFitMappingAttribute", "T:System.Runtime.InteropServices.DefaultDllImportSearchPathsAttribute",
        "T:System.Runtime.InteropServices.DefaultParameterValueAttribute", "T:System.Runtime.InteropServices.DllImportAttribute",
        "T:System.Runtime.InteropServices.FieldOffsetAttribute", "T:System.Runtime.InteropServices.InAttribute",
        "T:System.Runtime.InteropServices.LibraryImportAttribute", "T:System.Runtime.InteropServices.MarshalAsAttribute",
        "T:System.Runtime.InteropServices.OptionalAttribute", "T:System.Runtime.InteropServices.OutAttribute",
        "T:System.Runtime.InteropServices.PreserveSigAttribute", "T:System.Runtime.InteropServices.StructLayoutAttribute",
        "T:System.Runtime.InteropServices.SuppressGCTransitionAttribute", "T:System.Runtime.InteropServices.UnmanagedCallConvAttribute",
        "T:System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute",

        "T:System.Runtime.Versioning.ComponentGuaranteesAttribute", "T:System.Runtime.Versioning.ObsoletedOSPlatformAttribute",
        "T:System.Runtime.Versioning.RequiresPreviewFeaturesAttribute", "T:System.Runtime.Versioning.ResourceConsumptionAttribute",
        "T:System.Runtime.Versioning.ResourceExposureAttribute", "T:System.Runtime.Versioning.SupportedOSPlatformAttribute",
        "T:System.Runtime.Versioning.SupportedOSPlatformGuardAttribute", "T:System.Runtime.Versioning.UnsupportedOSPlatformAttribute",
        "T:System.Runtime.Versioning.UnsupportedOSPlatformGuardAttribute",

        "T:System.Security.SecurityCriticalAttribute", "T:System.Security.SecuritySafeCriticalAttribute", "T:System.Security.SecurityTransparentAttribute",
        "T:System.Security.SuppressUnmanagedCodeSecurityAttribute",
    ]);

    /// <summary>The type of an assembly: a value of it given to code outside the repository is one that code may look through the types of.</summary>
    public const string AssemblyType = "T:System.Reflection.Assembly";

    /// <summary>The type of a module, whose types reflection lists as an assembly's.</summary>
    public const string ModuleType = "T:System.Reflection.Module";

    /// <summary>The type of a type's description, what reflection finds a type's members on.</summary>
    public const string TypeType = "T:System.Type";

    /// <summary>The type of a type's description reflection lists what a type declares on.</summary>
    public const string TypeInfoType = "T:System.Reflection.TypeInfo";

    /// <summary>
    /// The place, from 0, of the item of a tuple <paramref name="member"/> is, as the compiler binds it by its name or by its
    /// <c>Item</c> and a number; null where it is none.
    /// </summary>
    /// <param name="member">What a name binds to.</param>
    internal static int? TuplePlace(ISymbol? member)
    {
        if (member is not IFieldSymbol { ContainingType: { IsTupleType: true, TupleElements: var items } })
        {
            return null;
        }

        for (var place = 0; place < items.Length; place++)
        {
            if (items[place].Name == member.Name || $"Item{place + 1}" == member.Name)
            {
                return place;
            }
        }

        return null;
    }

    /// <summary>The interface of a sequence: the type of its items, its one type argument.</summary>
    public const string SequenceType = "T:System.Collections.Generic.IEnumerable`1";

    /// <summary>The interface of a sequence given asynchronously: the type of its items, its one type argument.</summary>
    public const string AsyncSequenceType = "T:System.Collections.Generic.IAsyncEnumerable`1";

    /// <summary>The attribute that says of an attribute class whether a class's bases' use of it is inherited, and whether it may stand more than once.</summary>
    public const string AttributeUsageType = "T:System.AttributeUsageAttribute";

    /// <summary>
    /// What reflection finds or makes, by the documentation id of the type that declares each member and the member's name, every
    /// overload of it alike (<see cref="CSharpFindings"/>): where the compiler binds a call or a read to one, the place is marked
    /// (<see cref="CSharpBinder"/>); a name it is given is the argument of a parameter <see cref="ReflectionNames"/> names.
    /// </summary>
    public static IReadOnlyList<CSharpFinding> Reflection { get; } =
    [
        new(AssemblyType, CSharpFindings.Types, ["GetTypes", "GetExportedTypes", "GetForwardedTypes", "DefinedTypes", "ExportedTypes", "GetType"]),
        new(AssemblyType, CSharpFindings.Makes, ["CreateInstance"]),
        new(ModuleType, CSharpFindings.Types, ["GetTypes", "GetType", "FindTypes"]),
        new(TypeType, CSharpFindings.Members, ["GetMethod", "GetMethods", "GetProperty", "GetProperties", "GetField", "GetFields", "GetMember", "GetMembers", "GetEvent", "GetEvents", "InvokeMember", "GetDefaultMembers", "FindMembers"]),
        new(TypeType, CSharpFindings.Nested, ["GetNestedType", "GetNestedTypes"]),
        new(TypeType, CSharpFindings.Interfaces, ["GetInterface", "GetInterfaces"]),
        new(TypeType, CSharpFindings.Constructors, ["GetConstructor", "GetConstructors"]),
        new(TypeInfoType, CSharpFindings.Members, ["GetDeclaredMethod", "GetDeclaredMethods", "GetDeclaredProperty", "GetDeclaredField", "GetDeclaredEvent", "DeclaredMembers", "DeclaredMethods", "DeclaredProperties", "DeclaredFields", "DeclaredEvents"]),
        new(TypeInfoType, CSharpFindings.Nested, ["GetDeclaredNestedType", "DeclaredNestedTypes"]),
        new(TypeInfoType, CSharpFindings.Interfaces, ["ImplementedInterfaces"]),
        new(TypeInfoType, CSharpFindings.Constructors, ["DeclaredConstructors"]),
        new("T:System.Reflection.RuntimeReflectionExtensions", CSharpFindings.Members, ["GetRuntimeMethod", "GetRuntimeMethods", "GetRuntimeProperty", "GetRuntimeProperties", "GetRuntimeField", "GetRuntimeFields", "GetRuntimeEvent", "GetRuntimeEvents"]),
        new("T:System.Reflection.TypeExtensions", CSharpFindings.Members, ["GetMethod", "GetMethods", "GetProperty", "GetProperties", "GetField", "GetFields", "GetMember", "GetMembers", "GetEvent", "GetEvents", "GetDefaultMembers"]),
        new("T:System.Reflection.TypeExtensions", CSharpFindings.Nested, ["GetNestedType", "GetNestedTypes"]),
        new("T:System.Reflection.TypeExtensions", CSharpFindings.Interfaces, ["GetInterfaces"]),
        new("T:System.Reflection.TypeExtensions", CSharpFindings.Constructors, ["GetConstructor", "GetConstructors"]),
        new("T:System.Reflection.AssemblyExtensions", CSharpFindings.Types, ["GetTypes", "GetExportedTypes"]),
        new("T:System.Activator", CSharpFindings.Makes, ["CreateInstance", "CreateInstanceFrom"]),
        new("T:System.AppDomain", CSharpFindings.Makes, ["CreateInstance", "CreateInstanceAndUnwrap", "CreateInstanceFrom", "CreateInstanceFromAndUnwrap"]),
        new("T:System.Runtime.CompilerServices.RuntimeHelpers", CSharpFindings.Makes, ["GetUninitializedObject"]),
        new("T:Microsoft.Extensions.DependencyInjection.ActivatorUtilities", CSharpFindings.Makes, ["CreateInstance", "GetServiceOrCreateInstance", "CreateFactory"]),
        new(TypeType, CSharpFindings.Named, ["GetType"]),
        new("T:System.Delegate", CSharpFindings.Delegates, ["CreateDelegate"]),
    ];

    /// <summary>The names of the parameters reflection's members are given the name of what they find by: a member's, a type's, a class's, a method's.</summary>
    public static IReadOnlyList<string> ReflectionNames { get; } = ["name", "typeName", "className", "method"];

    /// <summary>
    /// The libraries that scan assemblies for the types they register, each member by the documentation id of the type that
    /// declares it and its name, every overload of it alike (<see cref="CSharpScanner"/>): where the compiler binds a call to
    /// one, the place is marked. Each member is named where each version of its library declares it: MediatR's <c>AddMediatR</c> of its version 11 and before on its own <c>MediatR.ServiceCollectionExtensions</c>,
    /// given the assemblies or a type of each, and from version 12 its configuration's <c>RegisterServicesFrom</c> members in the
    /// dependency injection's namespace - its <c>AddMediatR</c> from then given only that configuration, which scans nothing it is
    /// given; Scrutor's <c>FromCallingAssembly</c> and <c>FromExecutingAssembly</c> of its version 4, which later ones dropped.
    /// </summary>
    public static IReadOnlyList<CSharpScanner> Scanners { get; } =
    [
        new("FluentValidation", "T:FluentValidation.ServiceCollectionExtensions", ["AddValidatorsFromAssemblyContaining", "AddValidatorsFromAssembly", "AddValidatorsFromAssemblies"]),
        new("MediatR", "T:Microsoft.Extensions.DependencyInjection.MediatRServiceConfiguration", ["RegisterServicesFromAssemblyContaining", "RegisterServicesFromAssembly", "RegisterServicesFromAssemblies"]),
        new("MediatR", "T:MediatR.ServiceCollectionExtensions", ["AddMediatR"]),
        new("AutoMapper", "T:Microsoft.Extensions.DependencyInjection.ServiceCollectionExtensions", ["AddAutoMapper"]),
        new("AutoMapper", "T:AutoMapper.IMapperConfigurationExpression", ["AddMaps"]),
        new(
            "Scrutor",
            "T:Scrutor.IAssemblySelector",
            ["FromAssemblyOf", "FromAssembliesOf", "FromAssemblies", "FromCallingAssembly", "FromExecutingAssembly", "FromEntryAssembly", "FromApplicationDependencies", "FromAssemblyDependencies", "FromDependencyContext"]),
    ];

    /// <summary>Each scanner (<see cref="Scanners"/>) by the type that declares each of its members and the member's name, each once (<see cref="Table{TKey, TValue}"/>).</summary>
    private static readonly IReadOnlyDictionary<(string Type, string Member), CSharpScanner> ScannersByMember = Table<(string Type, string Member), CSharpScanner>(
        [.. Scanners.SelectMany(scanner => scanner.Members.Select(member => ((scanner.Type, member), scanner)))]);

    /// <summary>
    /// The attributes, interfaces and classes of the libraries that make a value of each type they are given, by a type argument or
    /// a <c>typeof</c>, and whose declarations say nothing of it, by documentation id: the test frameworks' fixtures, data
    /// classes and parts - xUnit's as xunit.core 2.9.3 and xunit.v3.core 4.0.4 declare them, NUnit's as its documentation says -
    /// ASP.NET Core's filters and binders, Newtonsoft.Json's converters, and Moq's mock, which is built on the type. What a
    /// declaration does say is read off it (<see cref="CSharpMakers"/>), and named here by nothing.
    /// </summary>
    private static readonly IReadOnlySet<string> Making = Set<string>(
    [
        "T:Xunit.IClassFixture`1", "T:Xunit.ICollectionFixture`1", "T:Xunit.AssemblyFixtureAttribute", "T:Xunit.AssemblyFixtureAttribute`1",
        "T:Xunit.ClassDataAttribute", "T:Xunit.ClassDataAttribute`1", "T:Xunit.CollectionBehaviorAttribute", "T:Xunit.TestFrameworkAttribute",
        "T:Xunit.TestCaseOrdererAttribute", "T:Xunit.TestCaseOrdererAttribute`1", "T:Xunit.TestMethodOrdererAttribute", "T:Xunit.TestMethodOrdererAttribute`1",
        "T:Xunit.TestClassOrdererAttribute", "T:Xunit.TestClassOrdererAttribute`1", "T:Xunit.TestCollectionOrdererAttribute", "T:Xunit.TestCollectionOrdererAttribute`1",
        "T:Xunit.v3.TestPipelineStartupAttribute", "T:Xunit.v3.XunitTestCaseDiscovererAttribute",
        "T:NUnit.Framework.TestFixtureAttribute", "T:NUnit.Framework.TestFixtureSourceAttribute", "T:NUnit.Framework.TestCaseSourceAttribute", "T:NUnit.Framework.ValueSourceAttribute",
        "T:Microsoft.AspNetCore.Mvc.ServiceFilterAttribute", "T:Microsoft.AspNetCore.Mvc.ServiceFilterAttribute`1", "T:Microsoft.AspNetCore.Mvc.TypeFilterAttribute",
        "T:Microsoft.AspNetCore.Mvc.TypeFilterAttribute`1", "T:Microsoft.AspNetCore.Mvc.ModelBinderAttribute", "T:Microsoft.AspNetCore.Mvc.ModelBinderAttribute`1",
        "T:Microsoft.AspNetCore.Mvc.MiddlewareFilterAttribute", "T:Microsoft.AspNetCore.Mvc.MiddlewareFilterAttribute`1",
        "T:Newtonsoft.Json.JsonConverterAttribute", "T:Newtonsoft.Json.JsonPropertyAttribute", "T:Newtonsoft.Json.JsonContainerAttribute", "T:Moq.Mock`1",
    ]);

    /// <summary>The members that do so, of types whose others do not: ASP.NET Core's filters, by the type that makes each, and Moq's mocks, by the repository of them.</summary>
    private static readonly IReadOnlySet<(string Type, string Member)> MakingMembers = new HashSet<(string Type, string Member)>
    {
        ("T:Microsoft.AspNetCore.Mvc.Filters.FilterCollection", "Add"), ("T:Microsoft.AspNetCore.Mvc.Filters.FilterCollection", "AddService"), ("T:Moq.MockFactory", "Create"),
    };

    /// <summary>
    /// The types whose members' signatures give a value as one that makes it does, and that give one that stood before, or none:
    /// what an argument is matched by where a mock's call is set up, the arguments of a call made, a request's features, an
    /// endpoint's metadata, and a task given its failure. No signature tells these from a container's; by documentation id.
    /// </summary>
    private static readonly IReadOnlySet<string> Standing = Set<string>(
    [
        "T:Moq.It", "T:Moq.Match", "T:NSubstitute.Arg", "T:NSubstitute.Compatibility.CompatArg", "T:NSubstitute.Core.CallInfo",
        "T:Microsoft.AspNetCore.Http.Features.IFeatureCollection", "T:Microsoft.AspNetCore.Http.Features.FeatureCollection", "T:Microsoft.AspNetCore.Http.Features.FeatureCollectionExtensions",
        "T:Microsoft.AspNetCore.Http.EndpointMetadataCollection", "T:System.Threading.Tasks.Task", "T:System.Threading.Tasks.ValueTask",
    ]);

    /// <summary>Whether <paramref name="symbol"/>, a member the compiler bound, gives a value that stood before it, or none (<see cref="Standing"/>).</summary>
    /// <param name="symbol">A bound member.</param>
    internal static bool Stands(ISymbol? symbol) => MemberOf(symbol) is { } key && Standing.Contains(key.Type);

    /// <summary>The types whose members that map make a value, filled, of the one they are given as an object: AutoMapper's and Mapster's.</summary>
    private static readonly IReadOnlySet<string> Mappers = Set<string>(["T:AutoMapper.IMapperBase", "T:AutoMapper.IMapper", "T:AutoMapper.Mapper", "T:MapsterMapper.IMapper", "T:MapsterMapper.Mapper", "T:Mapster.TypeAdapter"]);

    /// <summary>Whether <paramref name="symbol"/>, a member the compiler bound, makes a value of another it is given (<see cref="Mappers"/>).</summary>
    /// <param name="symbol">A bound member.</param>
    internal static bool Maps(ISymbol? symbol) => MemberOf(symbol) is { Member: "Map" or "Adapt" } key && Mappers.Contains(key.Type);

    /// <summary>The types whose members that deserialize fill the type they are given, whatever their signature says of it: .NET's, Newtonsoft.Json's and YamlDotNet's.</summary>
    private static readonly IReadOnlySet<string> Deserializers = Set<string>(
    [
        "T:System.Text.Json.JsonSerializer", "T:Newtonsoft.Json.JsonConvert", "T:Newtonsoft.Json.JsonSerializer", "T:Newtonsoft.Json.Linq.JToken",
        "T:YamlDotNet.Serialization.IDeserializer", "T:YamlDotNet.Serialization.Deserializer",
    ]);

    /// <summary>Whether <paramref name="symbol"/>, a type the compiler bound, a constructor of one or another member, makes a value of each type it is given (<see cref="Making"/>, <see cref="MakingMembers"/>).</summary>
    /// <param name="symbol">A bound type or member.</param>
    internal static bool MakesGiven(ISymbol? symbol)
        => (symbol as INamedTypeSymbol ?? (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } made ? made.ContainingType : null)) is { } type
            ? IdOf(type.OriginalDefinition) is { } id && Making.Contains(id)
            : MemberOf(symbol) is { } key && MakingMembers.Contains(key);

    /// <summary>Whether <paramref name="symbol"/>, a member the compiler bound, gives a value of the type it is given, filled.</summary>
    /// <param name="symbol">A bound member.</param>
    internal static bool FillsGiven(ISymbol? symbol) => MemberOf(symbol) is { } key && Deserializers.Contains(key.Type) && (key.Member == "ToObject" || key.Member.StartsWith("Deserialize", StringComparison.Ordinal));

    /// <summary>
    /// The scanner <paramref name="symbol"/>, a member the compiler bound, is, as <see cref="Scanners"/> says it: by the
    /// documentation id of the type that declares it - an extension's static class - and its name; null where none is.
    /// </summary>
    /// <param name="symbol">A bound member.</param>
    internal static CSharpScanner? ScannerOf(ISymbol? symbol)
        => MemberOf(symbol) is { } key && ScannersByMember.TryGetValue(key, out var scanner) ? scanner : null;

    /// <summary>
    /// The key a model names <paramref name="symbol"/>, a member the compiler bound, by (<see cref="Reflection"/>,
    /// <see cref="Scanners"/>): the documentation id of the type that declares it and its name - of an extension's call, the
    /// static class that declares it, whether the compiler gives it reduced, as a call on its first argument, or as that class
    /// declares it, as the call's operation does: a reduced one's type is its definition's, and so is its name. Null where
    /// the source declares its type, or it is none.
    /// </summary>
    private static (string Type, string Member)? MemberOf(ISymbol? symbol)
        => symbol?.OriginalDefinition is { ContainingType: { } type } at && IdOf(type) is { } id ? (id, at.Name) : null;

    /// <summary>The scanners as the help says them: each library, and the members that scan (<see cref="ShortOf"/>).</summary>
    public static string ScannersSaid
        => string.Join("; ", Scanners.GroupBy(scanner => scanner.Library).Select(library =>
            $"{library.Key}'s {ReportText.Listed(library.SelectMany(scanner => scanner.Members.Select(member => $"{ShortOf(scanner.Type)}.{member}")).Distinct(StringComparer.Ordinal), "and")}"));

    /// <summary>What reflection does by each member of <see cref="Reflection"/>, by the type that declares it and its name, each once (<see cref="Table{TKey, TValue}"/>).</summary>
    private static readonly IReadOnlyDictionary<(string Type, string Member), string> Findings = Table<(string Type, string Member), string>(
        [.. Reflection.SelectMany(finding => finding.Members.Select(member => ((finding.Type, member), finding.Kind)))]);

    /// <summary>
    /// What reflection does by <paramref name="symbol"/>, a member the compiler bound, as <see cref="Reflection"/> says it (one of
    /// <see cref="CSharpFindings"/>): by the documentation id of the type that declares it - an extension's static class - and its
    /// name; null where it says nothing of it.
    /// </summary>
    /// <param name="symbol">A bound member.</param>
    internal static string? FindingOf(ISymbol? symbol)
        => MemberOf(symbol) is { } key && Findings.TryGetValue(key, out var kind) ? kind : null;

    /// <summary>Reflection's model as the help says it: what finds, by each member of it (<see cref="ShortOf"/>).</summary>
    public static string ReflectionSaid
        => $"an assembly's types by {SaidOf(CSharpFindings.Types)}; a type's members by {SaidOf(CSharpFindings.Members)}, a method made a delegate of by a name by {SaidOf(CSharpFindings.Delegates)}, "
            + $"its constructors by {SaidOf(CSharpFindings.Constructors)}, the types it declares by {SaidOf(CSharpFindings.Nested)} and those it implements by {SaidOf(CSharpFindings.Interfaces)}; "
            + ReportText.Clauses([$"a value made of a type by {SaidOf(CSharpFindings.Makes)}", $"a type of any assembly by a name by {SaidOf(CSharpFindings.Named)}"]);

    /// <summary>The members reflection's model says do what <paramref name="kind"/> names, each by its type's name and its own, each once, said as a list of which any does it.</summary>
    private static string SaidOf(string kind)
        => ReportText.Listed(Reflection.Where(finding => finding.Kind == kind).SelectMany(finding => finding.Members.Select(member => $"{ShortOf(finding.Type)}.{member}")).Distinct(StringComparer.Ordinal), "or");

    /// <summary>
    /// Every documentation id the models of reflection, sequences, paths, the attribute usage and an assembly's release name,
    /// each once: what a library must declare for its model to be read. The test frameworks' tables (<see cref="TestAttributes"/>,
    /// <see cref="DataSources"/>) and the scanners' (<see cref="Scanners"/>) are keyed by their own ids and are none of them.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = Once(
    [
        .. Reflection.Select(finding => finding.Type).Distinct(StringComparer.Ordinal),
        TopDirectoryOnly, DirectorySeparator, AltDirectorySeparator, SequenceType, AsyncSequenceType, AttributeUsageType, InformationalVersionType,
    ]);

    /// <summary>
    /// A dictionary-shaped model of <paramref name="rows"/>, in their order, each id counted (<see cref="Once{T}"/>): a row whose
    /// id an earlier row of the same model gave is refused, never written over. Every model keyed by an id is made by it.
    /// </summary>
    /// <typeparam name="TKey">What the model is keyed by: a documentation id, compared ordinally as a string's own equality does, or what holds one.</typeparam>
    /// <typeparam name="TValue">What the model says of each.</typeparam>
    /// <param name="rows">Each id and what the model says of it.</param>
    /// <exception cref="InvalidOperationException">An id stands twice.</exception>
    internal static IReadOnlyDictionary<TKey, TValue> Table<TKey, TValue>(IReadOnlyList<(TKey Id, TValue Value)> rows)
        where TKey : notnull
    {
        Once([.. rows.Select(row => row.Id)]);

        return rows.ToDictionary(row => row.Id, row => row.Value);
    }

    /// <summary>
    /// A set-shaped model of <paramref name="ids"/>, each counted (<see cref="Once{T}"/>): an id the same model names twice is
    /// refused, never dropped. Every model that is a set of ids is made by it.
    /// </summary>
    /// <typeparam name="T">What the model holds: a documentation id, compared ordinally as a string's own equality does, or what holds one.</typeparam>
    /// <param name="ids">The ids the model names.</param>
    /// <exception cref="InvalidOperationException">An id stands twice.</exception>
    internal static IReadOnlySet<T> Set<T>(IReadOnlyList<T> ids)
        where T : notnull
        => Once(ids).ToHashSet();

    /// <summary><paramref name="ids"/>, one model's, refused where one stands twice, by the equality of their type - ordinal for a string.</summary>
    /// <typeparam name="T">What the model names: a documentation id, or what holds one.</typeparam>
    /// <param name="ids">The ids one model names.</param>
    /// <exception cref="InvalidOperationException">An id stands twice.</exception>
    internal static IReadOnlyList<T> Once<T>(IReadOnlyList<T> ids)
        where T : notnull
        => ids.GroupBy(id => id).FirstOrDefault(group => group.Count() > 1) is { } twice
            ? throw new InvalidOperationException($"A library model names '{twice.Key}' {ReportText.Times(twice.Count())}; a model says each id once.")
            : ids;

    /// <summary>
    /// The qualified name of the member or the type the documentation id <paramref name="id"/> names, with no parameters and no generic arity, a
    /// constructor by its type's: one name for every overload.
    /// </summary>
    /// <param name="id">A documentation id.</param>
    public static string QualifiedOf(string id)
    {
        var places = PlacesOf(id);
        return string.Join('.', places[^1] is "#ctor" or "#cctor" ? places[..^1] : places);
    }

    /// <summary>
    /// The name code calls the method the documentation id <paramref name="id"/> names by where it extends the type of its first parameter: that type's,
    /// then the method's own - <c>Microsoft.Extensions.DependencyInjection.IServiceCollection.AddSingleton</c>; null of a constructor and of what takes
    /// none, or one of no named type. An id does not say whether a method extends that type, so it is a name to find the method by, never what it is.
    /// </summary>
    /// <param name="id">A documentation id.</param>
    public static string? OnItsFirst(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var open = id.IndexOf('(', StringComparison.Ordinal);

        if (open < 0 || !id.StartsWith("M:", StringComparison.Ordinal) || PlacesOf(id) is not [.., var name] || name.StartsWith('#'))
        {
            return null;
        }

        var ends = id.IndexOfAny([',', ')', '{', '[', '@', '*'], open + 1);
        var type = id[(open + 1)..(ends < 0 ? id.Length : ends)];
        return type.Length == 0 || type[0] == '`' ? null : $"{type}.{name}";
    }

    /// <summary>The places of the name the documentation id <paramref name="id"/> writes, with no parameters and no generic arity.</summary>
    private static string[] PlacesOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var name = id[(id.IndexOf(':', StringComparison.Ordinal) + 1)..];
        var open = name.IndexOf('(', StringComparison.Ordinal);
        name = open < 0 ? name : name[..open];
        return [.. name.Split('.').Select(part => part.IndexOf('`', StringComparison.Ordinal) is var tick and >= 0 ? part[..tick] : part)];
    }

    /// <summary>
    /// The member or the type the documentation id <paramref name="id"/> names as the help says it: its type's name and its own -
    /// <c>new</c> and the type of a constructor, the type's name alone of a type - with no parameters and no generic arity.
    /// </summary>
    /// <param name="id">A documentation id.</param>
    public static string ShortOf(string id)
    {
        var parts = PlacesOf(id);

        return id.StartsWith("T:", StringComparison.Ordinal) || parts.Length == 1 ? parts[^1]
            : parts[^1] == "#ctor" ? $"new {parts[^2]}"
            : $"{parts[^2]}.{parts[^1]}";
    }

    /// <summary>
    /// The documentation id of the declaration <paramref name="symbol"/> is, where code outside the source the compilation
    /// reads declares it (<see cref="Definition"/>): what each model is keyed by; null where the source declares it, or it is none.
    /// </summary>
    /// <param name="symbol">A bound symbol.</param>
    internal static string? IdOf(ISymbol? symbol)
        => Definition(symbol) is { } at && CSharpBinder.Outside(at) ? at.GetDocumentationCommentId() : null;

    /// <summary>
    /// The declaration a documentation id names <paramref name="symbol"/> by - its definition, whatever type a generic is built
    /// with; an extension's as its static class declares it -, wherever it is declared: the one reading of it, of code outside
    /// (<see cref="IdOf"/>) and of a declaration only generated code declares (<c>CSharpBinder.Binding.IdOf</c>).
    /// </summary>
    /// <param name="symbol">A bound symbol.</param>
    internal static ISymbol? Definition(ISymbol? symbol)
        => (symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol)?.OriginalDefinition;
}

/// <summary>
/// The releases of a framework's assembly whose code a data rule was read from (<see cref="CSharpLibraries.DataLines"/>): each
/// from the lowest to the highest, each of four parts.
/// </summary>
/// <param name="Assembly">The name of the framework's assembly that declares the classes the rule is read by.</param>
/// <param name="Lowest">The lowest release read.</param>
/// <param name="Highest">The highest release read.</param>
/// <param name="Versioned">
/// Whether the framework's packages stamp that assembly's version with its release, so it says the release of one that bears
/// no informational version (<see cref="CSharpLibraries.ReleaseOf"/>); not where it is kept the same over many releases.
/// </param>
public sealed record CSharpDataLine(string Assembly, Version Lowest, Version Highest, bool Versioned);

/// <summary>What a test framework's attribute says of what carries it (<see cref="CSharpLibraries.TestAttributes"/>).</summary>
[Flags]
public enum CSharpTestRoles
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

/// <summary>
/// A test framework's attribute, or the runtime's: what it says of what carries it, and whose it is
/// (<see cref="CSharpLibraries.TestAttributes"/>) - the one place each of the frameworks' attribute ids is spelt, the sets
/// of what some say besides read of it.
/// </summary>
/// <param name="Roles">What it says of what carries it.</param>
/// <param name="Framework">The framework whose it is (<see cref="CodeTestFrameworks"/>); null of the runtime's.</param>
public sealed record CSharpTestAttribute(CSharpTestRoles Roles, string? Framework)
{
    /// <summary>Whether a class says its xUnit collection by it (<see cref="CSharpLibraries.CollectionAttributes"/>).</summary>
    public bool Collection { get; init; }

    /// <summary>Whether NUnit makes a test class of what carries it (<see cref="CSharpLibraries.FixtureAttributes"/>).</summary>
    public bool Fixture { get; init; }

    /// <summary>Whether it is a data attribute whose own constructor says what its member is (<see cref="CSharpLibraries.DataSourceAttributes"/>).</summary>
    public bool NamesItsMember { get; init; }
}

/// <summary>What members of reflection do, as <see cref="CSharpLibraries.Reflection"/> says them.</summary>
public static class CSharpFindings
{
    /// <summary>Finds the types of the assembly or the module it is called on: every one it lists, or one by a name it is given.</summary>
    public const string Types = "types";

    /// <summary>Finds the members of the type it is called on, or given first: every one it lists, or one by a name it is given.</summary>
    public const string Members = "members";

    /// <summary>Finds the constructors of the type it is called on.</summary>
    public const string Constructors = "constructors";

    /// <summary>Makes a value of the type it is given, or of one by a name it is given: of the assembly it is called on, or of any.</summary>
    public const string Makes = "makes";

    /// <summary>Finds a type of any assembly by a name it is given.</summary>
    public const string Named = "named";

    /// <summary>
    /// Finds the types declared within the type it is called on, or given first: by a name it is given - a nested type's own, as
    /// reflection names one - or every one.
    /// </summary>
    public const string Nested = "nested";

    /// <summary>Finds the interfaces the type it is called on, or given first, implements: by a name it is given, or every one.</summary>
    public const string Interfaces = "interfaces";

    /// <summary>
    /// Makes a delegate of a method found by a name it is given (<see cref="CSharpLibraries.ReflectionNames"/>) on what it is
    /// given it of: a type's description, or a value, of its own type.
    /// </summary>
    public const string Delegates = "delegates";
}

/// <summary>
/// A library's members that scan assemblies for the types they register (<see cref="CSharpLibraries.Scanners"/>).
/// </summary>
/// <param name="Library">The library.</param>
/// <param name="Type">The documentation id of the type that declares them.</param>
/// <param name="Members">Their names, every overload alike.</param>
public sealed record CSharpScanner(string Library, string Type, IReadOnlyList<string> Members);

/// <summary>What the members of a type of reflection do (<see cref="CSharpFindings"/>), each by its name.</summary>
/// <param name="Type">The documentation id of the type that declares them.</param>
/// <param name="Kind">What they do: one of <see cref="CSharpFindings"/>.</param>
/// <param name="Members">Their names.</param>
public sealed record CSharpFinding(string Type, string Kind, IReadOnlyList<string> Members);
