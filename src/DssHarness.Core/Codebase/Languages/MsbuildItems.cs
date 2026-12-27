using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Repository;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What an MSBuild file says of other files, told as its reader goes through it - each element it opens
/// (<see cref="Open"/>), the text it holds (<see cref="Add"/>), its end (<see cref="Close"/>) - and, what its items are,
/// once the whole of it is read (<see cref="End"/>), as MSBuild reads items once every property is read: the files it
/// imports and the settings name, and what its items take in, worked out as they stand at its end.
/// </summary>
/// <remarks>
/// <para>
/// A property is a value where the file says it: one of MSBuild's own that says where the file stands or what the
/// project is called, and one the file declares, read in its order. A declaration under no condition replaces what was
/// declared before it; one under a condition - its own, its group's, a <c>When</c>'s or an <c>Otherwise</c>'s, or a
/// target's, which runs later - is taken where it is the only one, and where it is not made of the same as the one
/// before it neither is told apart, so the value is not seen. Every other property, one another file declares or the
/// SDK, and a property function is not seen. A path that holds a value not seen, an item list (<c>@(Name)</c>), an
/// item's metadata or a wildcard written by its code names nothing: what it would take in is not taken in, and what it
/// would leave out is kept.
/// </para>
/// <para>
/// A value is kept as what it is made of - the text the file writes, and the value of each property it names, as that
/// was then, which every value that names it shares (<see cref="Expression"/>) - and is put together only where
/// something reads it: a path or a name whole, and a list an entry at a time, each entry once, however often properties
/// name each other. What is longer than any path (<see cref="ProjectFiles.LongestPath"/>) is told by its length and
/// never put together: it is not seen.
/// </para>
/// <para>
/// Items are read as MSBuild evaluates them, in order, every branch of a condition taken: an <c>Include</c> less its
/// <c>Exclude</c>; an <c>Update</c>, which says more of the files it names - of those an item already names, and else of
/// the ones the SDK includes by itself - and of those that are some of a wider item's makes an item of their own, after
/// every one before it; and a <c>Remove</c>, but for one under a condition, whose files may still be there. What an item
/// definition says holds for every item of its type that does not say otherwise. The <c>RecursiveDir</c> of a file is
/// from where the list that included it begins, whatever says more of it.
/// </para>
/// <para>
/// Each item, exclusion and removal is found by where it begins (<see cref="Placed{T}"/>) - a file by its path, a glob
/// by the directory its wildcards begin in - so only what may name a file another does is held against it; and of the
/// globs that begin in one place, only those whose text before their first wildcard a path goes on with are matched
/// against it (<see cref="Placed{T}.Last"/>), the last of them first, none before the one that holds it: an inclusion,
/// an update or a removal of a file is asked of the globs that hold it once, however many of one element there are, and
/// of those that leave it out or take it out only while each begins as the file does. What the items of one element
/// leave out is kept once, for all of them (<see cref="Origin"/>), and those of its items that give their files alike
/// are one, with their templates and what is left out of them said once. What still grows with two things the file
/// writes is what it says of each of one for each of the other: a glob's update or removal, said of every item that
/// begins below its directory, each asked once, since each is said of; each element with every exclusion and removal
/// that begins where its items do or below, since each element's items say what is left out of them; and each element
/// that names one list with that list's entries.
/// </para>
/// <para>
/// Whether a type's items are files is told by what their element says of them - a place or a name - and else by the
/// type: every one names files but a reference's, a package's and the SDK's own that name something else
/// (<see cref="Names"/>). What the project's code finds by a name is taken in under it: a <c>LogicalName</c>, whatever
/// the type, and the default name of an <c>EmbeddedResource</c>. An item the build only carries along
/// (<see cref="IsCarried"/>) is that and no more. Any other is what the build makes something of - a <c>.proto</c>, an
/// OpenAPI description, an analyzer's or a generator's additional file - so the project is built with each it names by
/// its path, as with an assembly a <c>Reference</c> takes by its path. Of <c>Compile</c>, what stands below the project
/// is found where it stands, and only what it takes from outside is taken in.
/// </para>
/// <para>
/// Which of the C# below a project is its code (<see cref="Code"/>) is what its <c>Compile</c> items make of it, in their
/// order: every file, as an SDK includes them by itself - unless <c>EnableDefaultItems</c> or
/// <c>EnableDefaultCompileItems</c> is false whatever the condition - less what the project leaves out of what it includes
/// so (<c>DefaultItemExcludes</c>); then each <c>Include</c> takes what it names in, less its <c>Exclude</c>, and each
/// <c>Remove</c> takes what it names out, but for one under a condition, or by what is said of the files. Every file below
/// a project is its code where the reader cannot tell which are: a project that takes in no SDK, whose code is what the
/// files it imports include, and an <c>Include</c> of its code that names what is not seen.
/// </para>
/// <para>
/// Of what an SDK includes by itself, only <c>.resx</c> files are an item, for the name each is embedded by. Nothing
/// else it includes is copied beside what is built or found by another name than where it stands - code, a web
/// project's content and Razor's files among it - so an item would say nothing the file's place does not.
/// </para>
/// </remarks>
internal sealed class MsbuildItems
{
    /// <summary>The part of a template that is the <c>RecursiveDir</c> of each file a glob names.</summary>
    private const string Directories = "{dir}";

    /// <summary>The parts of a template that are each file's own name.</summary>
    private const string OwnName = "{name}{ext}";

    /// <summary>The type of the items embedded in what is built, each by a name of its own.</summary>
    private const string EmbeddedResource = "EmbeddedResource";

    /// <summary>
    /// How MSBuild compares the names a project declares - a property's, an item type's, its metadata's: without regard to
    /// case. The one rule the reading compares them by - every table of names it keeps (<see cref="NameComparer"/>) and every
    /// name it asks of another, whole or by its start or end - and what the graph's names of a project are compared by
    /// (<see cref="NameCase"/>).
    /// </summary>
    internal const StringComparison NameComparison = StringComparison.OrdinalIgnoreCase;

    /// <summary>The one rule MSBuild compares names by (<see cref="NameComparison"/>), as a table of names keeps them.</summary>
    internal static StringComparer NameComparer { get; } = StringComparer.FromComparison(NameComparison);

    /// <summary>The scope a property is declared in, MSBuild's: a key of it is a property, which MSBuild reads by its name in any case.</summary>
    internal const string PropertyScope = "PropertyGroup";

    /// <summary>
    /// How a written name is compared with a key a project declares, read from the rule the reading compares names by
    /// (<see cref="NameComparer"/>): a property - a key of the scope a <c>PropertyGroup</c> is (<see cref="PropertyScope"/>) -
    /// without regard to case where it ignores case; a key of the assembly's metadata, in no scope, as it is written, for code
    /// reads it by its name as it is written.
    /// </summary>
    internal static NameCase NameCase { get; } = NameComparer.Equals("Name", "NAME")
        ? NameCase.Of(static (kind, subKind, scope) => kind == CodeNodeKinds.Member && subKind == CodeSubKinds.Key && scope == PropertyScope)
        : NameCase.Exact;

    /// <summary>
    /// How a written name is compared with a key the XML reading makes of a <c>.props</c> or a <c>.targets</c>: each a child of a
    /// <c>PropertyGroup</c>, so a property, read in that scope by the one rule (<see cref="NameCase"/>, <see cref="NameCase.Within"/>).
    /// </summary>
    internal static NameCase OfBuildFile { get; } = NameCase.Within(PropertyScope);

    /// <summary>The item types, besides a package's, whose items MSBuild and its SDKs document as names of something else than files.</summary>
    private static readonly HashSet<string> Names = new(NameComparer)
    {
        "AssemblyAttribute", "AssemblyMetadata", "AvailableItemName", "BootstrapperPackage", "COMReference", "CompilerVisibleItemMetadata", "CompilerVisibleProperty",
        "DotNetCliToolReference", "Folder", "FrameworkReference", "GlobalPackageReference", "InternalsVisibleTo", "ProjectCapability", "ProjectReference", Assembly,
        "RuntimeHostConfigurationOption", "SDKReference", "Service", "SourceRoot", "SupportedPlatform", "TrimmerRootAssembly", "Using", "Watch",
    };

    /// <summary>The type of a reference to an assembly, by its name or by its path.</summary>
    private const string Assembly = "Reference";

    /// <summary>The type of the items each of which every C# file of the project imports (<see cref="Usings"/>).</summary>
    private const string Using = "Using";

    /// <summary>
    /// The sign of the limit a <c>Using</c> item that names what is not seen shows (<see cref="CodeGraphLimit.Signs"/>): what every
    /// C# file of its project imports is not told, a doubt of every change below it.
    /// </summary>
    internal const string UnseenUsing = "unseen-using";

    /// <summary>The property that has the SDK import namespaces for every C# file of the project (<see cref="ImplicitNamespaces"/>).</summary>
    private const string ImplicitUsings = "ImplicitUsings";

    /// <summary>
    /// The namespaces the SDKs import for every C# file of a project where <c>ImplicitUsings</c> is on - the plain SDK's, the web's,
    /// the worker's, Blazor WebAssembly's and the Windows desktop's together, since which SDK a project takes in another file may
    /// say: one the repository declares into is reached so.
    /// </summary>
    private static readonly string[] ImplicitNamespaces =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Net.Http.Json", "System.Threading", "System.Threading.Tasks",
        "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Routing", "Microsoft.AspNetCore.Components.WebAssembly.Hosting",
        "Microsoft.Extensions.Configuration", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting", "Microsoft.Extensions.Logging",
        "System.Drawing", "System.Windows.Forms",
    ];

    /// <summary>The item types of a package the build takes in, whose own build files and analyzers - generators among them - run in it.</summary>
    private static readonly HashSet<string> Packages = new(NameComparer) { "PackageReference", "GlobalPackageReference" };

    /// <summary>What of a package is MSBuild files the build imports, unseen, which may say anything of the project's items: its own build files.</summary>
    private static readonly string[] FileAssets = ["build", "buildMultitargeting", "buildTransitive"];

    /// <summary>What of a package runs in the build where it is left in: its analyzers - generators among them - and its own build files (<see cref="FileAssets"/>).</summary>
    private static readonly string[] RunAssets = ["analyzers", .. FileAssets];

    /// <summary>The beginnings of the names of the SDKs Microsoft ships with .NET and MSBuild, which take in no package of their own.</summary>
    private static readonly string[] OwnSdks = ["Microsoft.NET.Sdk", "Microsoft.Build."];

    /// <summary>
    /// The item types the build only carries along, besides those <see cref="CarriedEndings"/> end: code and views, which
    /// the graph reads, content, and - as of every project file (<see cref="ProjectFiles"/>) - what only says how code is
    /// written and checked.
    /// </summary>
    private static readonly HashSet<string> Carried = new(NameComparer)
    {
        "ApplicationDefinition", "CodeAnalysisDictionary", Compile, "Content", "EditorConfigFiles", "GlobalAnalyzerConfigFiles", "None", "Page",
    };

    /// <summary>The type of the items that are the project's code.</summary>
    private const string Compile = "Compile";

    /// <summary>What the name of every other type ends with whose items the build only carries along: the resources, assets, images, fonts, icons and splash screens of each platform.</summary>
    private static readonly string[] CarriedEndings = ["Resource", "Asset", "Image", "Font", "Icon", "SplashScreen"];

    /// <summary>The item types whose items from outside the project an SDK links by itself, below their <c>LinkBase</c> and in their <c>RecursiveDir</c>.</summary>
    private static readonly HashSet<string> SdkLinked = new(NameComparer)
    {
        Compile, "AdditionalFiles", "None", "Content", EmbeddedResource, "Page", "Resource",
    };

    /// <summary>The properties that name a file the tests or the restore are run with.</summary>
    private static readonly HashSet<string> Settings = new(NameComparer) { "AppConfig", "NuGetLockFilePath", "RestoreConfigFile", "RunSettingsFilePath" };

    /// <summary>The property that, where it is false, keeps the SDK from including any file below a project by itself.</summary>
    private const string DefaultItems = "EnableDefaultItems";

    /// <summary>The property that, where it is false, keeps the SDK from including the code below a project by itself.</summary>
    private const string DefaultCompileItems = "EnableDefaultCompileItems";

    /// <summary>The property that, where it is false, keeps the SDK from embedding the <c>.resx</c> files below a project by itself.</summary>
    private const string DefaultResourceItems = "EnableDefaultEmbeddedResourceItems";

    /// <summary>The properties that, each where it is false whatever the condition, keep the SDK from including files below a project by itself (<see cref="IsOn"/>).</summary>
    private static readonly HashSet<string> Switches = new(NameComparer) { DefaultItems, DefaultCompileItems, DefaultResourceItems };

    /// <summary>What the project leaves out of every file the SDK includes below it by itself, as it says it.</summary>
    private const string DefaultExcludes = "$(DefaultItemExcludes)";

    /// <summary>
    /// What an item's element says that is read: its lists, what it says of their files, a <c>Using</c>'s alias, and what of a
    /// package or a project runs in the build (<see cref="Generates"/>).
    /// </summary>
    private static readonly HashSet<string> Read = new(NameComparer)
    {
        "Include", "Exclude", "Update", "Remove", "MatchOnMetadata", "Link", "LinkBase", "TargetPath", "LogicalName", "ManifestResourceName", "HintPath",
        "Alias", "ExcludeAssets", "IncludeAssets", "OutputItemType",
    };

    /// <summary>An item's metadata, as an item says of its place and its name, its type before it or not.</summary>
    private static readonly Regex ItemMetadata = LinearRegex.Compile(@"%\((?:[A-Za-z_][A-Za-z0-9_\-]*\.)?(?<name>[A-Za-z_][A-Za-z0-9_\-]*)\)");

    /// <summary>
    /// A character MSBuild writes by its code, so that it parts no list, begins no property, list of items or metadata
    /// and is no wildcard. What opens the file is given the character itself, so a separator written so parts names.
    /// </summary>
    private static readonly Regex Escaped = LinearRegex.Compile("%[0-9A-Fa-f]{2}");

    /// <summary>A wildcard by its code: a character of a name, which a file could have on a system that allows it, and no pattern can say.</summary>
    private static readonly Regex EscapedWildcard = LinearRegex.Compile("%(?:2[Aa]|3[Ff])");

    private readonly bool _project;
    private readonly ProjectFiles _files;

    /// <summary>The reader a <c>Using</c> item's names are read with: the reading of the file's tree, else the one the tool holds.</summary>
    private readonly IUsingNameReader _names;

    /// <summary>How many directories deep the file stands, where the files the SDK includes are included from.</summary>
    private readonly int _depth;

    /// <summary>Each property whose value the file says, so far.</summary>
    private readonly Dictionary<string, Expression> _values;

    /// <summary>What each of <see cref="Settings"/> may be, so far, each with the line it is declared on.</summary>
    private readonly Dictionary<string, List<(Expression Value, int Line)>> _settings = new(NameComparer);

    /// <summary>Each property the file declares, so far.</summary>
    private readonly HashSet<string> _declared = new(NameComparer);

    /// <summary>Each of <see cref="Switches"/> that is off, so far.</summary>
    private readonly HashSet<string> _off = new(NameComparer);

    private readonly Stack<Frame> _open = new();
    private readonly List<Element> _elements = [];
    private readonly Dictionary<string, OfType> _types = new(NameComparer);

    /// <summary>Every item of every type, in the order each was made.</summary>
    private readonly List<Item> _items = [];

    /// <summary>Where the project sees a file from outside it where nothing says: below itself, in its <c>RecursiveDir</c>, as an SDK links it.</summary>
    private readonly Template _outside = new(Directories + OwnName);

    /// <summary>Where a project that takes in no SDK sees a file from outside it where nothing says: by its name alone, beside itself, as MSBuild's own targets place it.</summary>
    private readonly Template _named = new(OwnName);

    /// <summary>What the project's items take in and out of its code below it, so far, in their order (<see cref="Code"/>).</summary>
    private readonly List<ExtractCodeStep> _code = [];

    /// <summary>
    /// Whether an item of the project's code, or an import - a package's own build files and an SDK of no one's but Microsoft's
    /// among them - names what is not seen, so which of the code below it is its own is not told.
    /// </summary>
    private bool _codeUntold;

    /// <summary>What every C# file of the project imports by what the file says, so far (<see cref="Usings"/>).</summary>
    private readonly List<ExtractImport> _usings = [];

    /// <summary>The line the file first declares <c>ImplicitUsings</c> on; <see langword="null"/> where it does not.</summary>
    private int? _implicitUsings;

    /// <summary>Whether what the file says the build takes in may write C# no file of the tree holds, so far (<see cref="Generates"/>).</summary>
    private bool _generates;

    /// <summary>Of a file projects import, whether it says which of the files below them are their code, so far (<see cref="SaysOfCode"/>).</summary>
    private bool _saysOfCode;

    /// <summary>Whether what the file says may give a project code to compile against that the projects its own references name do not tell, so far (<see cref="ProjectsUnseen"/>).</summary>
    private bool _projectsUnseen;

    /// <summary>What the file says the build takes in that may run a source generator, so far, each once, in order (<see cref="Analyzers"/>).</summary>
    private readonly SortedSet<ExtractAnalyzer> _analyzers = new(ExtractAnalyzer.InOrder);

    /// <summary>The line of the file's root element.</summary>
    private int _line = 1;

    /// <summary>Whether the file takes in an SDK, which includes files by itself.</summary>
    private bool _sdk;

    /// <summary>The name a resource is embedded by where nothing says one, without its extension; <see langword="null"/> where the root namespace it begins with is not told.</summary>
    private string? _resource;

    /// <summary>Reads what the file at <paramref name="path"/> says into <paramref name="files"/>.</summary>
    /// <param name="path">Its path, relative to the tree's root with forward separators.</param>
    /// <param name="project">
    /// Whether it is a project; where not, projects import it, and what it says from the project that does - its
    /// directory, its name, each item's path from there - is another for each: only what it names from its own directory
    /// is told, and what it names from the project's stands below that project already.
    /// </param>
    /// <param name="files">Where what it says is gathered.</param>
    /// <param name="names">
    /// The reader a <c>Using</c> item's names are read with (<see cref="CodeFileInput.Names"/>): the reading of the file's tree,
    /// else the one the tool holds.
    /// </param>
    public MsbuildItems(string path, bool project, ProjectFiles files, IUsingNameReader? names = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(files);

        _project = project;
        _files = files;
        _names = names ?? UsingNames.CSharp;
        _depth = Parts(CodeGraphIds.DirectoryOf(path)).Length;

        var file = CodeGraphIds.FileName(path);
        var dot = file.LastIndexOf('.');
        var (name, extension) = dot > 0 ? (file[..dot], file[dot..]) : (file, string.Empty);

        (string Property, string Value)[] ofFile =
        [
            ("MSBuildThisFile", file), ("MSBuildThisFileDirectory", $"{PathText.Here}/"), ("MSBuildThisFileExtension", extension),
            ("MSBuildThisFileFullPath", $"{PathText.Here}/{file}"), ("MSBuildThisFileName", name),
        ];

        (string Property, string Value)[] ofProject =
        [
            ("MSBuildProjectDirectory", PathText.Here), ("MSBuildProjectExtension", extension), ("MSBuildProjectFile", file), ("MSBuildProjectFullPath", $"{PathText.Here}/{file}"),
            ("MSBuildProjectName", name), ("ProjectDir", $"{PathText.Here}/"), ("ProjectExt", extension), ("ProjectFileName", file), ("ProjectName", name), ("ProjectPath", $"{PathText.Here}/{file}"),

            // What each is unless the project, or a file it imports, says otherwise.
            ("AssemblyName", name), ("RootNamespace", name.Replace(' ', '_')),
        ];

        (string Property, string Value)[] known = project ? [.. ofFile, .. ofProject] : ofFile;

        _values = known.ToDictionary(one => one.Property, one => Expression.Of([new Term(one.Value)]), NameComparer);
    }

    /// <summary>What an element is, told by the one that holds it.</summary>
    private enum Part
    {
        /// <summary>One that is none of the others.</summary>
        Other,

        /// <summary>A <c>PropertyGroup</c>.</summary>
        Properties,

        /// <summary>A property.</summary>
        Property,

        /// <summary>An <c>ItemGroup</c>.</summary>
        Items,

        /// <summary>An <c>ItemDefinitionGroup</c>.</summary>
        Definitions,

        /// <summary>An item, or what is said of every item of a type.</summary>
        Item,

        /// <summary>One thing an item says of its files.</summary>
        Metadata,

        /// <summary>One inside a property or an item's metadata, whose value is then no text.</summary>
        Inner,
    }

    /// <summary>The value of the property <paramref name="name"/> at the file's end, where the file says it; <see langword="null"/> where it is empty or not seen.</summary>
    /// <param name="name">A property's name.</param>
    public string? Value(string name) => _values.GetValueOrDefault(name)?.Whole is { Length: > 0 } value && IsTold(value) ? value : null;

    /// <summary>
    /// What of the C# below the project is its code (<see cref="FileExtract.Code"/>), once the whole of the file is read
    /// (<see cref="End"/>); <see langword="null"/> where every file of it is, where the reader cannot tell which are - an import
    /// of what is not seen, a package's own build files and an SDK of no one's but Microsoft's among them - and of a file that
    /// is no project.
    /// </summary>
    public ExtractCode? Code { get; private set; }

    /// <summary>
    /// What every C# file of the project imports by what the file says (<see cref="ExtractImport.Of"/>), once the whole of it is
    /// read (<see cref="End"/>): each <c>Using</c> item's namespace, the type a static one names - imported as a using directive
    /// of the type is - or what its <c>Alias</c> stands for, whatever the condition; and, where <c>ImplicitUsings</c> may be on,
    /// the namespaces an SDK imports so (<see cref="ImplicitNamespaces"/>). One that names what is not seen is a doubt of every
    /// change below the project instead (<see cref="UnseenUsing"/>).
    /// </summary>
    public IReadOnlyList<ExtractImport> Usings => _usings;

    /// <summary>
    /// The languages the build of the project may write code in that no file of the tree holds (<see cref="FileExtract.Generates"/>),
    /// once the whole of the file is read: C#, where it takes in a package whose analyzers or build files run - a
    /// <c>PackageReference</c> or a <c>GlobalPackageReference</c> that leaves neither out - an <c>Analyzer</c>, a project built as
    /// one (a <c>ProjectReference</c> whose <c>OutputItemType</c> says so), or an SDK of no one's but Microsoft's .NET and MSBuild;
    /// <see langword="null"/> where it takes in none.
    /// </summary>
    public IReadOnlyList<string>? Generates => _generates ? [_names.Language] : null;

    /// <summary>
    /// What the build takes in that may run a source generator (<see cref="FileExtract.Analyzers"/>), once the whole of the file
    /// is read: each SDK it names, by its name without its version; each package a <c>PackageReference</c> or a
    /// <c>GlobalPackageReference</c> takes in that leaves its analyzers in; each <c>Analyzer</c>; each project a
    /// <c>ProjectReference</c> builds as one - each entry of an <c>Include</c> as written. <see langword="null"/> where it takes in none.
    /// </summary>
    public IReadOnlyList<ExtractAnalyzer>? Analyzers => _analyzers.Count > 0 ? [.. _analyzers] : null;

    /// <summary>
    /// Of a file projects import (a <c>.props</c>, a <c>.targets</c>), whether it says which of the files below a project that
    /// imports it are that project's code, which the project's own <see cref="Code"/> does not read, once the whole of it is read:
    /// a <c>Compile</c> item that includes files, <c>EnableDefaultItems</c> or <c>EnableDefaultCompileItems</c> that may be on, or
    /// an import of what is not seen - a package's own build files and an SDK of no one's but Microsoft's among them. What only
    /// takes code out - a <c>Remove</c>, a switch that is off - leaves the project more of its code than it builds, and says
    /// nothing so.
    /// </summary>
    public bool SaysOfCode { get; private set; }

    /// <summary>Whether the file takes in code no reading of it names (<see cref="FileExtract.TakesUnseenCode"/>).</summary>
    public bool TakesUnseenCode { get; private set; }

    /// <summary>
    /// Whether what the file says may give the projects it is of - itself, a project, or those that import it - code to compile
    /// against that the projects a project's own <c>ProjectReference</c>s name, by their file names, do not tell
    /// (<see cref="FileExtract.ProjectsUnseen"/>), once the whole of it is read: a <c>ProjectReference</c> a file projects import
    /// holds, or one whose project is named by a wildcard; a <c>Reference</c> that takes an assembly by its path, which may be
    /// one the repository's code builds; and an SDK of no one's but Microsoft's .NET and MSBuild, whose own files are not seen.
    /// A package's own build files are taken to add no project to compile against.
    /// </summary>
    public bool ProjectsUnseen { get; private set; }

    /// <summary>Opens the element <paramref name="reader"/> stands on, and leaves it there.</summary>
    /// <param name="reader">The file's reader.</param>
    /// <param name="line">The line the element is written on.</param>
    public void Open(XmlReader reader, int line)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var name = reader.LocalName;
        var attributes = new Dictionary<string, string>(NameComparer);

        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            attributes[reader.LocalName] = reader.Value;
        }

        reader.MoveToElement();

        _open.TryPeek(out var holder);

        var part = holder?.Part switch
        {
            Part.Properties => Part.Property,
            Part.Items or Part.Definitions => Part.Item,
            Part.Item => Part.Metadata,
            Part.Property or Part.Metadata or Part.Inner => Part.Inner,
            _ => name switch
            {
                "PropertyGroup" => Part.Properties,
                "ItemGroup" => Part.Items,
                "ItemDefinitionGroup" => Part.Definitions,
                _ => Part.Other,
            },
        };

        // What a target holds is evaluated when it runs, if it does; an Otherwise is under its choice's conditions.
        var conditional = holder is { Conditional: true }
            || (part == Part.Other && name is "Target" or "Otherwise")
            || !string.IsNullOrWhiteSpace(attributes.GetValueOrDefault("Condition"));

        var item = part == Part.Item ? new Element(name, holder!.Part == Part.Definitions, conditional, line) : part == Part.Metadata ? holder!.Item : null;

        if (part == Part.Item)
        {
            foreach (var (said, value) in attributes)
            {
                item!.Say(said, value);
            }

            _elements.Add(item!);
        }
        else if (part == Part.Inner)
        {
            holder!.Text = null;
        }
        else if (holder is null)
        {
            _line = line;
            _sdk = attributes.ContainsKey("Sdk");
            TakesSdks(attributes.GetValueOrDefault("Sdk"));
        }
        else if (part == Part.Other && name == "Sdk" && _open.Count == 1)
        {
            _sdk = true;
            TakesSdks(attributes.GetValueOrDefault("Name"));
        }
        else if (part == Part.Other && name == "Import")
        {
            // A file of an SDK's is none of the tree's.
            if (attributes.ContainsKey("Sdk"))
            {
                _sdk = true;
                TakesSdks(attributes.GetValueOrDefault("Sdk"));
            }
            else
            {
                Imported(attributes.GetValueOrDefault("Project") ?? string.Empty, line);
            }
        }

        _open.Push(new Frame(part, name, conditional, line) { Item = item, Text = part is Part.Property or Part.Metadata ? new StringBuilder() : null });
    }

    /// <summary>Adds <paramref name="text"/> to what the innermost open element holds.</summary>
    /// <param name="text">Text the file writes there, a comment none of it.</param>
    public void Add(string text)
    {
        if (_open.TryPeek(out var holder))
        {
            holder.Text?.Append(text);
        }
    }

    /// <summary>Closes the innermost open element: a property is declared, or a thing said of an item, once it ends.</summary>
    public void Close()
    {
        if (!_open.TryPop(out var closed))
        {
            return;
        }

        if (closed.Part == Part.Property)
        {
            Declare(closed);
        }
        else if (closed.Part == Part.Metadata)
        {
            closed.Item!.Say(closed.Name, closed.Text?.ToString() ?? PathText.Unseen);
        }
    }

    /// <summary>Imports what the settings name and works out what the items take in, the whole of the file read.</summary>
    public void End()
    {
        foreach (var (value, line) in _settings.Values.SelectMany(values => values).OrderBy(setting => setting.Line))
        {
            Import(Paths(One(value), _project), line);
        }

        // A brace of its own would be read as the beginning of a part to fill.
        _resource = _values.GetValueOrDefault("RootNamespace")?.Whole is not { } root || !IsTold(root) || root.Contains('{', StringComparison.Ordinal) ? null
            : root.Length == 0 ? "{dotted}{name}"
            : $"{root}.{{dotted}}{{name}}";

        var definitions = new Dictionary<string, Said>(NameComparer);

        foreach (var element in _elements.Where(element => element.Defines))
        {
            definitions[element.Type] = (definitions.GetValueOrDefault(element.Type) ?? Said.Nothing).Then(SaidBy(element), element.Conditional);
        }

        OfType Of(string type) => _types.TryGetValue(type, out var of) ? of : _types[type] = new OfType(type, definitions.GetValueOrDefault(type) ?? Said.Nothing);

        if (_project && IsOn(DefaultResourceItems))
        {
            var resources = Of(EmbeddedResource);
            Include(resources, "**/*.resx", $"bin/**;obj/**;{DefaultExcludes}", resources.Definition, _line);
        }

        // The code the SDK includes by itself is every file below the project, less what the project leaves out of what it
        // includes so: the first step its code takes, before every item's.
        var byPlace = IsOn(DefaultCompileItems);

        if (_project && byPlace)
        {
            Step(DefaultExcludes, excluded: null, @out: true);
        }

        if (_implicitUsings is { } implicitLine && !IsOff(_values.GetValueOrDefault(ImplicitUsings)))
        {
            _usings.AddRange(ImplicitNamespaces.Select(name => new ExtractImport(CodeImportForms.Scope, name, implicitLine) { Global = true, Of = _names.Language }));
        }

        foreach (var element in _elements.Where(element => !element.Defines))
        {
            Says(element);

            var said = SaidBy(element);

            if (!said.Any && !NamesFiles(element.Type))
            {
                if (string.Equals(element.Type, Assembly, NameComparison))
                {
                    Assemblies(element);
                }

                continue;
            }

            var of = Of(element.Type);

            if (element["Include"] is { } included)
            {
                Include(of, included, element["Exclude"], of.Definition.Then(said, conditional: false), element.Line);
            }

            foreach (var files in said.Any ? Listed(element["Update"]) : [])
            {
                Update(of, files, said, element);
            }

            foreach (var files in Listed(Removes(element)))
            {
                Remove(of, files);
            }

            if (_project && of.Compiles)
            {
                TakeCode(element);
            }
        }

        // Where the project takes in no SDK, its code is what the files it imports include, which this does not read: what its
        // own items say is kept, and that it is not all.
        Code = !_project || (byPlace && !_code.Exists(step => step.Out)) ? null
            : new ExtractCode([_names.Language], [.. _code]) { ByPlace = byPlace, Untold = !_sdk || _codeUntold };
        SaysOfCode = !_project && _saysOfCode;
        ProjectsUnseen = _projectsUnseen;

        // The items of one element that give their files alike, one after another, are one.
        var alike = new List<Item>();
        Given? given = null;

        foreach (var item in _items.Where(item => !item.Gone))
        {
            var gives = GivenBy(item);

            // What the build makes something of is part of how the project is built: one file an import, those of a
            // wildcard an item that says so. So is one file a program or a test runner reads where the build puts it.
            if (item.Files.Glob is null && (item.Of.Builds || IsReadWhereBuilt(item, gives)))
            {
                _files.Import([item.Files.Written], item.Line);
            }

            // A project's code below it is there already, wherever the project shows it.
            if (item.Of.Compiles && !IsOutside(item) && !gives.Copies && gives.Name is null)
            {
                continue;
            }

            if (given is not null && (given != gives || !item.IsOneWith(alike[^1])))
            {
                Take(alike, given);
                alike.Clear();
            }

            alike.Add(item);
            given = gives;
        }

        if (given is not null)
        {
            Take(alike, given);
        }
    }

    /// <summary>Whether the SDK includes the files the property <paramref name="switched"/> is of below the project by itself: the project takes in one, and neither that property nor <see cref="DefaultItems"/> is false whatever the condition.</summary>
    private bool IsOn(string switched) => _sdk && !_off.Contains(DefaultItems) && !_off.Contains(switched);

    /// <summary>Whether <paramref name="value"/>, a switch's, is off: told whole as <c>false</c> or <c>disable</c> - one not seen may be on.</summary>
    private static bool IsOff(Expression? value)
        => value?.Whole is { } whole && (string.Equals(whole.Trim(), "false", StringComparison.OrdinalIgnoreCase) || string.Equals(whole.Trim(), "disable", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reads what <paramref name="element"/> says of the C# the build makes beyond the files its items name: what a <c>Using</c>
    /// imports (<see cref="Usings"/>), whether what it takes in may write code unseen (<see cref="Generates"/>), and - of a file
    /// projects import - whether it includes code (<see cref="SaysOfCode"/>).
    /// </summary>
    private void Says(Element element)
    {
        if (string.Equals(element.Type, Using, NameComparison))
        {
            Imports(element);
        }

        var package = Packages.Contains(element.Type) && element["Include"] is not null;

        var analyzer = string.Equals(element.Type, "Analyzer", NameComparison) && element["Include"] is not null;
        var analyzerProject = string.Equals(element.Type, "ProjectReference", NameComparison) && element["OutputItemType"] is { } output && output.Contains("Analyzer", NameComparison);

        _generates |= package && LeftIn(element, RunAssets) || analyzer || analyzerProject;

        // What may run a generator, by what its assemblies declare: a package's analyzers, an analyzer, a project built as one.
        var kind = package && LeftIn(element, ["analyzers"]) ? CodeAnalyzerKinds.Package : analyzer ? CodeAnalyzerKinds.Analyzer : analyzerProject ? CodeAnalyzerKinds.Project : null;

        if (kind is not null && element["Include"] is { } included)
        {
            foreach (var name in included.Split(';').Select(entry => entry.Trim()).Where(entry => entry.Length > 0))
            {
                _analyzers.Add(new ExtractAnalyzer(kind, name));
            }
        }

        // A package's own build files are imports of what is not seen, which may say anything of the code.
        if (package && LeftIn(element, FileAssets))
        {
            ImportsUnseen();
        }

        if (string.Equals(element.Type, Compile, NameComparison) && element["Include"] is { } code)
        {
            _saysOfCode = true;
            TakesUnseenCode |= Untold(code);
        }

        // What a project compiles against beyond the projects its own references name: a reference an imported file holds,
        // which is no project's own here; one by a wildcard; an assembly by its path, which the repository's code may build.
        _projectsUnseen |= string.Equals(element.Type, "ProjectReference", NameComparison) && element["Include"] is { } referenced
                && (!_project || referenced.IndexOfAny(['*', '?']) >= 0)
            || string.Equals(element.Type, Assembly, NameComparison)
                && (element["HintPath"] is not null || (element["Include"] is { } assembly && assembly.IndexOfAny(['/', '\\']) >= 0));
    }

    /// <summary>
    /// Whether any of <paramref name="assets"/> of the package <paramref name="element"/> takes in is left in the build: unless
    /// its <c>ExcludeAssets</c> leaves out all, or each of them, or its <c>IncludeAssets</c> keeps none of them - each as
    /// written, one not seen keeping them.
    /// </summary>
    private static bool LeftIn(Element element, string[] assets)
    {
        static HashSet<string>? Told(string? written)
            => written is null || written.Contains("$(", StringComparison.Ordinal) ? null
                : new(written.Split(';').Select(asset => asset.Trim()).Where(asset => asset.Length > 0), StringComparer.OrdinalIgnoreCase);

        return !(Told(element["ExcludeAssets"]) is { } excluded && (excluded.Contains("all") || assets.All(excluded.Contains)))
            && !(Told(element["IncludeAssets"]) is { } included && !included.Contains("all") && !assets.Any(included.Contains));
    }

    /// <summary>
    /// Notes the SDKs <paramref name="written"/> names, each as <c>Name</c> or <c>Name/Version</c>, by its name
    /// (<see cref="Analyzers"/>): one of no one's but Microsoft's .NET and MSBuild is a package whose analyzers run and whose own
    /// build files the build imports, unseen.
    /// </summary>
    private void TakesSdks(string? written)
    {
        var sdks = (written ?? string.Empty).Split(';').Select(sdk => sdk.Split('/')[0].Trim()).Where(sdk => sdk.Length > 0).ToList();

        foreach (var sdk in sdks)
        {
            _analyzers.Add(new ExtractAnalyzer(CodeAnalyzerKinds.Sdk, sdk));
        }

        if (sdks.Any(sdk => !OwnSdks.Any(own => sdk.StartsWith(own, StringComparison.OrdinalIgnoreCase))))
        {
            _generates = true;
            _projectsUnseen = true;
            ImportsUnseen();
        }
    }

    /// <summary>
    /// Keeps what a <c>Using</c> <paramref name="element"/> has every C# file of the project import (<see cref="Usings"/>): each
    /// entry of its <c>Include</c>, read as a using directive's name is, through its <c>Alias</c> where it says one; a static one
    /// as a using directive of its type is. Where an entry or the alias names what is not seen, or what is no name, what is
    /// imported is not told: a doubt of every change below the project.
    /// </summary>
    private void Imports(Element element)
    {
        if (element["Include"] is not { } included)
        {
            return;
        }

        var value = Valued(included);
        var alias = element["Alias"] is { } aliased ? Valued(aliased).Whole?.Trim() : null;
        var told = !value.Untold && (element["Alias"] is null || (alias is { Length: > 0 } && _names.NameOf(alias) is { } one && !one.Contains('.', StringComparison.Ordinal)));

        foreach (var entry in value.Entries())
        {
            if (_names.NameOf(entry) is { } target)
            {
                _usings.Add(new ExtractImport(CodeImportForms.Scope, target, element.Line) { Global = true, Prefix = told ? alias : null, Of = _names.Language });
            }
            else
            {
                told = false;
            }
        }

        if (!told)
        {
            _files.Wide(
                element.Line,
                _names.Untold is { } why
                    ? $"a Using item whose names the tree's {_names.Language} reading reads, which cannot be had: {why} - a namespace, a type or an alias every C# file of its project imports, not told"
                    : "a Using item that names what the reader does not see - a namespace, a type or an alias every C# file of its project imports",
                UnseenUsing);
        }
    }

    /// <summary>What <paramref name="element"/> removes: its <c>Remove</c>, but for one under a condition, whose files may still be there, and one by what is said of the files.</summary>
    private static string? Removes(Element element) => element.Conditional || element["MatchOnMetadata"] is not null ? null : element["Remove"];

    /// <summary>
    /// Says what <paramref name="element"/>, an item of the project's code, makes of its code below it (<see cref="Code"/>):
    /// one that includes files takes those it names in, less those it leaves out, and one that removes them
    /// (<see cref="Removes"/>) takes them out. One that includes what is not seen leaves which are its code untold.
    /// </summary>
    private void TakeCode(Element element)
    {
        if (element["Include"] is { } included)
        {
            _codeUntold |= Untold(included);
            Step(included, element["Exclude"], @out: false);
        }

        if (Removes(element) is { } removed)
        {
            Step(removed, excluded: null, @out: true);
        }
    }

    /// <summary>
    /// Adds the step of the project's code that takes the files <paramref name="written"/> names below the project in - less
    /// those <paramref name="excluded"/> names - or, where <paramref name="out"/>, out; none where it names none there.
    /// </summary>
    private void Step(string written, string? excluded, bool @out)
    {
        if (Inside(written) is { Count: > 0 } files)
        {
            _code.Add(new ExtractCodeStep(files) { Out = @out, Except = Inside(excluded) is { Count: > 0 } except ? except : null });
        }
    }

    /// <summary>The files each entry of <paramref name="written"/>, an item's list, names below the project, each once, as written from its folder.</summary>
    private List<string> Inside(string? written)
        => [.. Listed(written).Where(files => !files.Climbs).Select(files => files.Written).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Whether an entry of <paramref name="written"/>, an item's list, names what is not told (<see cref="Path(string, bool)"/>,
    /// <see cref="ProjectFiles.Place"/>): it holds a value not seen, an item list, an item's metadata or a wildcard written
    /// by its code, or begins at a directory that is none of the tree's - a path of the machine among them, which the extract
    /// cannot tell is the tree's, for one extract serves every tree that holds the same text.
    /// </summary>
    private bool Untold(string written) => Untold(written, _project, wildcards: false);

    /// <summary>
    /// Whether an entry of <paramref name="written"/> names what is not told, as <see cref="Untold(string)"/> says, each read from the
    /// file's own directory where <paramref name="fromHere"/>; and, where <paramref name="wildcards"/>, one a wildcard writes,
    /// which an import takes none of.
    /// </summary>
    private bool Untold(string written, bool fromHere, bool wildcards)
        => Valued(written) is var value && (value.Untold || value.Entries().Any(entry => Path(entry, fromHere) is not { } path || (wildcards && GlobPattern.IsPattern(path)) || (!path.EndsWith('/') && _files.Place(path) is null)));

    /// <summary>Whether the items of <paramref name="type"/> are files where nothing is said of them.</summary>
    private static bool NamesFiles(string type) => !type.StartsWith("Package", NameComparison) && !Names.Contains(type);

    /// <summary>Whether the build only carries the items of <paramref name="type"/> along - code and views, which the graph reads, and what the program's own code finds and reads - and makes nothing of them itself.</summary>
    private static bool IsCarried(string type) => Carried.Contains(type) || CarriedEndings.Any(ending => type.EndsWith(ending, NameComparison));

    /// <summary>Whether <paramref name="text"/> is seen whole: it holds no mark of <see cref="PathText"/>'s, nor any other character no name does.</summary>
    private static bool IsTold(string text) => !text.AsSpan().ContainsAnyInRange('\0', '\u001f');

    /// <summary>The names <paramref name="path"/> is made of.</summary>
    private static string[] Parts(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Declares the property <paramref name="closed"/> is, with the value its text makes of those declared before it.</summary>
    private void Declare(Frame closed)
    {
        var value = closed.Text is { } text ? Valued(text.ToString().Trim()) : Expression.Unseen;

        if (string.Equals(closed.Name, ImplicitUsings, NameComparison))
        {
            _implicitUsings ??= closed.Line;
        }

        if (Switches.Contains(closed.Name))
        {
            // A file projects import that may turn the SDK's own code items on says of their code.
            _saysOfCode |= !string.Equals(closed.Name, DefaultResourceItems, NameComparison) && !IsOff(value);

            // Off only where it is so whatever the condition.
            if (!string.Equals(value.Whole, "false", StringComparison.OrdinalIgnoreCase))
            {
                _off.Remove(closed.Name);
            }
            else if (!closed.Conditional)
            {
                _off.Add(closed.Name);
            }
        }

        if (Settings.Contains(closed.Name))
        {
            var said = _settings.TryGetValue(closed.Name, out var before) ? before : _settings[closed.Name] = [];

            if (!closed.Conditional)
            {
                said.Clear();
            }

            said.Add((value, closed.Line));
        }

        _values[closed.Name] = !_declared.Add(closed.Name) && closed.Conditional && !value.IsMadeAs(_values[closed.Name]) ? Expression.Unseen : value;
    }

    /// <summary>Imports each of <paramref name="files"/>, named on <paramref name="line"/>; none by a wildcard.</summary>
    private void Import(IEnumerable<string> files, int line)
    {
        foreach (var file in files.Where(file => !GlobPattern.IsPattern(file)))
        {
            _files.Import([file], line);
        }
    }

    /// <summary>
    /// Imports what an <c>Import</c> names by <paramref name="written"/>, on <paramref name="line"/>: each path from its own file's
    /// directory, one of the machine as it stands (<see cref="ProjectFiles.Import"/>), or the nearest file above one it asks
    /// for; none by a wildcard. One of the machine, which the extract cannot tell is the tree's, is not seen all the same.
    /// </summary>
    private void Imported(string written, int line)
    {
        // A search for the nearest file of a name above a directory, the whole of what it names - as a nested
        // Directory.Build.props imports the next: the static call as the one reader of one reads it (its type in any case,
        // its member past blanks), its arguments as MSBuild reads them.
        var whole = written.Trim();

        if (whole.StartsWith("$(", StringComparison.Ordinal)
            && CSharpFunctions.PropertyCall(whole, 0) is { Open: >= 0, IsFileAbove: true } call
            && MSBuildArguments.Each(whole, call.Open + 1) is { Arguments: { Count: <= 2 } arguments } called
            && whole[called.End..].Trim() is ")")
        {
            // Where the search starts is the argument the one reading of an Above function's start names
            // (CSharpProbes.StartOf), the file's name the other. MSBuild gives a call of one argument the directory of the
            // file that asks by the member's name in one case alone (StaticCall.GivenItsFilesFolder), and one that begins at
            // no directory is from its project's; it takes a file's name alone, and a path is an error.
            var starts = CSharpProbes.StartOf(CSharpFunctions.FileAbove, CSharpProbeKind.Above);
            var name = arguments[1 - starts] is { } file && (arguments.Count == 2 || call.GivenItsFilesFolder) ? Valued(file).Whole?.Trim() : null;
            var from = arguments.Count <= starts || arguments[starts] is { Length: 0 } ? "." : arguments[starts] is { } given && Valued(given).Whole is { } told ? Path(told.Trim(), _project) : null;

            // A search from a directory of the machine's (CodeGraphTreeRoot.IsAbsolute) begins where no extract can tell.
            if (name is { Length: > 0 } && from is not null && !CodeGraphTreeRoot.IsAbsolute(from) && name.IndexOfAny(['/', '\\']) < 0)
            {
                _files.ImportNearest(from, name, line);
                TakesUnseenCode |= !XmlExtractor.IsBuild(name);
            }
            else
            {
                ImportsUnseen();
                TakesUnseenCode = true;
            }

            return;
        }

        if (Untold(written, fromHere: true, wildcards: true))
        {
            ImportsUnseen();
            TakesUnseenCode = true;
        }

        List<string> files = [.. Paths(Valued(written).Entries(), fromHere: true)];
        TakesUnseenCode |= files.Exists(file => !XmlExtractor.IsBuild(file));
        Import(files, line);
    }

    /// <summary>
    /// Notes an import of what is not seen - a file, a package's own build files, an SDK's - which may say anything of the code
    /// below a project: its own is not told, and a file projects import says of theirs.
    /// </summary>
    private void ImportsUnseen()
    {
        _codeUntold = true;
        _saysOfCode = true;
    }

    /// <summary>Imports each assembly a <c>Reference</c> takes by its path: where its <c>HintPath</c> says, or its own list where an entry is a path and no assembly's name.</summary>
    private void Assemblies(Element element)
    {
        Import(Paths(One(Valued(element["HintPath"] ?? string.Empty)), _project), element.Line);
        Import(Paths(Valued(element["Include"] ?? string.Empty).Entries(), _project).Where(file => file.Contains('/', StringComparison.Ordinal)), element.Line);
    }

    /// <summary>Includes what each entry of <paramref name="included"/> names as an item, less what those of <paramref name="excluded"/> do, which is kept once for all of them.</summary>
    private void Include(OfType of, string included, string? excluded, Said said, int line)
    {
        var origin = new Origin(new Left(), of.Removed.Count);

        foreach (var files in Listed(excluded))
        {
            origin.Excluded.Add(files);
        }

        foreach (var files in Listed(included))
        {
            if (files.Glob is not null || !origin.Excluded.Holds(files))
            {
                Keep(new Item(of, files, said, line, _items.Count, origin));
            }
        }
    }

    /// <summary>Keeps <paramref name="item"/>, after every other.</summary>
    private void Keep(Item item)
    {
        _items.Add(item);
        item.Of.Items.Add(item);
    }

    /// <summary>
    /// Says <paramref name="said"/> of the files <paramref name="files"/> names: of each item all of whose files it
    /// names, and of those it names among a wider item's - or among those the SDK includes by itself - as an item of
    /// their own, which comes after every one before it and leaves out what that one's element does. Of what was removed
    /// it says nothing.
    /// </summary>
    private void Update(OfType of, Files files, Said said, Element element)
    {
        var same = false;

        bool Say(Item item)
        {
            if (files.Covers(item.Files))
            {
                item.Said = item.Said.Then(said, element.Conditional);
                same |= item.Files.Whole == files.Whole;
            }

            return true;
        }

        if (files.Glob is not null)
        {
            of.Items.Below(files.Directory, Say);
        }
        else
        {
            foreach (var item in of.Items.At(files.Whole) ?? [])
            {
                Say(item);
            }
        }

        if (same)
        {
            return;
        }

        // The items of one element share what it leaves out, which is held against the files once.
        var excluded = new Dictionary<Origin, bool>();
        bool Excludes(Origin origin) => excluded.TryGetValue(origin, out var held) ? held : excluded[origin] = origin.Excluded.Holds(files);

        var removed = of.Removed.Last(files);

        // The last of those that hold it, asked of the globs that may name it from the last of each head, none before the one
        // that holds (<see cref="Placed{T}.Last"/>).
        var from = of.Items.Last(files, item => item.Holds(files, removed, Excludes));

        if (from is null && removed >= 0)
        {
            return;
        }

        var was = from?.Said ?? of.Definition;
        var now = was.Then(said, element.Conditional);

        // The item it is said after says where each file is, but not that one is copied no more.
        if (was.Copies == true && now.Copies != true)
        {
            from?.Leave(files);
        }

        // The SDK includes what is below the project, from its directory; what it does not, only the update names.
        int? includedFrom = from is not null ? from.Depth
            : files.Climbs ? (int?)null
            : _depth;

        Keep(new Item(of, files, now, element.Line, _items.Count, from?.Origin ?? of.Origin, includedFrom));
    }

    /// <summary>
    /// The <c>RecursiveDir</c> of each file <paramref name="files"/> names of those a list that begins
    /// <paramref name="depth"/> directories deep included, as a template's part: every directory below that one - those
    /// <paramref name="files"/> begins with, and then, where it is a glob, <see cref="Directories"/>, those between the
    /// one it begins in and each file. Not seen where a name of them holds a brace, which a template would fill.
    /// </summary>
    private static string Recursive(Files files, int depth)
    {
        var told = string.Concat(Parts(files.Directory).Skip(depth).Select(name => $"{name}/"));

        return told.Contains('{', StringComparison.Ordinal) ? PathText.Unseen
            : files.Glob is null ? told
            : told + Directories;
    }

    /// <summary>Takes the files <paramref name="files"/> names out of every item before: the whole of one where it names all of its files, and else what every one before leaves out.</summary>
    private static void Remove(OfType of, Files files)
    {
        bool Stays(Item item)
        {
            item.Gone = item.Files.Glob is null ? files.Covers(item.Files) : files.IsAll || item.Files.Whole == files.Whole;
            return !item.Gone;
        }

        if (files.Glob is not null)
        {
            of.Items.Below(files.Directory, Stays);
        }
        else
        {
            of.Items.At(files.Whole)?.RemoveAll(item => !Stays(item));
        }

        of.Removed.Add(files);
    }

    /// <summary>
    /// Whether the program or a test runner reads the one file of <paramref name="item"/>, which it is
    /// <paramref name="given"/>, where the build puts what it builds: copied beside the assembly - at its <c>TargetPath</c>,
    /// else its <c>Link</c>, else where it stands - as the configuration of xUnit or of the testing platform, of the
    /// project's assembly, or of any in a file projects import (<see cref="MsbuildExtractor.IsRunnerConfiguration"/>); or a
    /// <c>None</c> or a <c>Content</c> the build takes for the program's configuration by its own name, wherever it stands
    /// (<see cref="MsbuildExtractor.IsProgramConfiguration"/>). A project's own file beside it, by the name it is read by,
    /// is looked for there already.
    /// </summary>
    private bool IsReadWhereBuilt(Item item, Given given)
    {
        var file = item.Files.Written;

        bool Elsewhere(string place) => !_project || place != file;

        return (given.Copies && CodeFileJoin.Filled(given.Target ?? file, file, string.Empty, seen: null) is var copied && Elsewhere(copied)
                && MsbuildExtractor.IsRunnerConfiguration(copied, _project ? Value("AssemblyName") : null))
            || (item.Of.Configures && CodeGraphIds.FileName(file) is var name && Elsewhere(name) && MsbuildExtractor.IsProgramConfiguration(name));
    }

    /// <summary>
    /// Whether the build sees <paramref name="item"/>, from outside its project, where an SDK links it by itself - below its
    /// <c>LinkBase</c>, in its <c>RecursiveDir</c>: of a project that takes in an SDK, which has not been told not to, an
    /// item of one of the types the SDK links (<see cref="OfType.LinkedBySdk"/>). Any other is seen, and copied, by its
    /// name alone, as MSBuild's <c>AssignTargetPath</c> places one from outside.
    /// </summary>
    private bool LinkedBySdk(Item item)
        => _sdk && item.Of.LinkedBySdk && !string.Equals(Value("SetLinkMetadataAutomatically"), "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="item"/> is outside the project: what another file names from its own directory is outside the project that imports it, as far as it says.</summary>
    private bool IsOutside(Item item) => !_project || item.Files.Climbs;

    /// <summary>What <paramref name="item"/> gives each of its files, as the file leaves it.</summary>
    private Given GivenBy(Item item)
    {
        var (said, between) = (item.Said, item.Between);

        // Where the project sees it, where it says so: one from outside under its LinkBase, where there is one, with its
        // RecursiveDir, which an extract need not say of one that a list of the project's own includes - where an SDK
        // links it (LinkedBySdk), whose they are; else by its name alone, which an extract need not say of one file a list
        // of the project's own names. Of a file projects import, whose importer is not known, as an SDK links it.
        var link = said.Link?.Filled(between)
            ?? (!IsOutside(item) ? null
                : _project && !LinkedBySdk(item) ? (item.Files.Glob is null && between == Directories ? null : _named.Filled(between))
                : said.LinkBase?.Filled(between) ?? (_project && between == Directories ? null : _outside.Filled(between)));
        var target = said.TargetPath?.Filled(between) ?? link;
        var name = said.Name?.Filled(between);
        var linked = link != PathText.Unseen;
        var copies = said.Copies == true && target != PathText.Unseen;

        return new Given(
            linked ? link : null,
            copies ? target : null,
            copies,
            name != PathText.Unseen ? name : null,
            name is null && linked && item.Of.Embeds ? _resource : null);
    }

    /// <summary>
    /// Takes in the files <paramref name="alike"/> name, the items of one element that give each of theirs
    /// <paramref name="given"/>, as one, less what they leave out: only a glob's, since a file that is left out is no item.
    /// </summary>
    private void Take(List<Item> alike, Given given)
    {
        var (of, line) = (alike[0].Of, alike[0].Line);
        List<string> directories = [.. alike.Where(item => item.Files.Glob is not null).Select(item => item.Files.Directory).Distinct(StringComparer.Ordinal)];
        List<string> except = [.. alike[0].Except(directories)];

        List<string> Written(Func<Files, bool> which) => [.. alike.Select(item => item.Files).Where(which).Select(files => files.Written)];

        void Give(List<string> files, string? name, bool builds = false)
        {
            // Where a file is copied to is no part of the name it is embedded by.
            var apart = given.Copies && name is not null && given.Target != given.Link;
            var left = files.Exists(GlobPattern.IsPattern) ? except : null;

            if (apart)
            {
                _files.Take(files, line, left, given.Target, copies: true);
            }

            _files.Take(files, line, left, given.Copies && !apart ? given.Target : given.Link, given.Copies && !apart, name, builds);
        }

        if (given.Resource is { } resource)
        {
            var (others, tables) = Resources(Written(_ => true));

            Give(others, resource + "{ext}");
            Give(tables, resource);
        }
        else if (of.Builds)
        {
            Give(Written(files => files.Glob is null), given.Name);
            Give(Written(files => files.Glob is not null), given.Name, builds: true);
        }
        else
        {
            Give(Written(_ => true), given.Name);
        }
    }

    /// <summary>
    /// <paramref name="files"/>, which are embedded by no name their item says, as those whose name ends with their
    /// extension, and the tables of resources among them, whose does not (<see cref="Resource"/>): the <c>.resx</c>
    /// files, and those a glob of any file may name.
    /// </summary>
    private static (List<string> Others, List<string> Tables) Resources(List<string> files)
    {
        const string Table = ".resx";

        var (others, tables) = (new List<string>(), new List<string>());

        foreach (var file in files)
        {
            if (file.EndsWith(Table, StringComparison.OrdinalIgnoreCase))
            {
                tables.Add(file);
                continue;
            }

            others.Add(file);

            if (file.EndsWith('*'))
            {
                tables.Add($"{file}{(CodeGraphIds.FileName(file) == "**" ? "/*" : string.Empty)}{Table}");
            }
        }

        return (others, tables);
    }

    /// <summary>
    /// <paramref name="name"/> as code gives it: a table of resources is embedded by a name that ends with
    /// <c>.resources</c>, and a <c>ResourceManager</c>, which nearly all code reads one by, is given it without that.
    /// </summary>
    private static string Resource(string name)
        => name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase) && name.Length > ".resources".Length ? name[..^".resources".Length] : name;

    /// <summary>What <paramref name="element"/> says of its files.</summary>
    private Said SaidBy(Element element)
    {
        // One that is not seen may copy them.
        bool Copies(string written) => Valued(written).Whole?.Trim() is not { } copying
            || string.Equals(copying, "Always", StringComparison.OrdinalIgnoreCase)
            || string.Equals(copying, "PreserveNewest", StringComparison.OrdinalIgnoreCase)
            || string.Equals(copying, "IfDifferent", StringComparison.OrdinalIgnoreCase);

        Template? Place(string said, bool directory = false) => TemplateOf(element[said]) is { } place ? new Template(MSBuildPaths.Forward(place), directory) : null;

        return new Said(
            Place("Link"),
            Place("LinkBase", directory: true),
            Place("TargetPath"),
            TemplateOf(element["LogicalName"] ?? element["ManifestResourceName"]) is { } name ? new Template(Resource(name)) : null,
            element.Copying.Count == 0 ? null : element.Copying.Exists(Copies));
    }

    /// <summary>
    /// <paramref name="written"/>, a place or a name an item gives its files, as the text of a <see cref="Template"/>,
    /// each of their metadata that a template has a part for as that part; <see cref="PathText.Unseen"/> where not all of
    /// it is seen; <see langword="null"/> where the item gives none.
    /// </summary>
    private string? TemplateOf(string? written)
    {
        if (written is null)
        {
            return null;
        }

        // A brace of its own would be read as the beginning of a part to fill.
        if (Valued(written).Whole?.Trim() is not { } value || value.Contains("@(", StringComparison.Ordinal) || Unescaped(value).Contains('{', StringComparison.Ordinal))
        {
            return PathText.Unseen;
        }

        // Metadata is read before the characters written by their codes, which begin none.
        var given = Unescaped(ItemMetadata.Replace(value, metadata => metadata.Groups["name"].Value.ToUpperInvariant() switch
        {
            "RECURSIVEDIR" => Directories,
            "FILENAME" => "{name}",
            "EXTENSION" => "{ext}",
            _ => PathText.Unseen,
        }));

        return IsTold(given) ? given : PathText.Unseen;
    }

    /// <summary>The files each entry of <paramref name="written"/>, an item's list, names from its project's directory; none where the element has no such list.</summary>
    private IEnumerable<Files> Listed(string? written)
    {
        foreach (var path in Paths(Valued(written ?? string.Empty).Entries(), _project))
        {
            // To MSBuild *.* is every file, one with no extension among them.
            var file = path is "*.*" || path.EndsWith("/*.*", StringComparison.Ordinal) ? path[..^2] : path;

            if (_files.Place(file) is { } place && place.Written.Split('/')[^1] is not ("." or "..") && GlobPattern.ProblemOfFiles(place.Whole) is null)
            {
                yield return new Files(place.Written, place.Whole);
            }
        }
    }

    /// <summary>The one entry <paramref name="value"/>, which is no list, is; none where it is not seen whole.</summary>
    private static string[] One(Expression value) => value.Whole is { } whole ? [whole.Trim()] : [];

    /// <summary>The paths <paramref name="entries"/> name: each that is told, and is no directory by the separator it ends with.</summary>
    /// <param name="entries">The entries, each seen whole.</param>
    /// <param name="fromHere">Whether a path that begins at no directory its entry names begins at this file's own, as a project's items do and every file's imports.</param>
    private static IEnumerable<string> Paths(IEnumerable<string> entries, bool fromHere)
        => entries.Select(entry => Path(entry, fromHere)).OfType<string>().Where(path => !path.EndsWith('/'));

    /// <summary>
    /// Whether <paramref name="text"/> is made of an item list (<c>@(</c>) or an item's metadata (<c>%(</c>), which MSBuild
    /// fills as it runs, item by item, so no value of a property's tells it: the one rule of it, by which an item's path, a
    /// call of the machine (<see cref="CSharpProbes"/>) and a name made through a value of the build's
    /// (the C# resolver's <c>CSharpItemNames.Computed</c>) are each read.
    /// </summary>
    /// <param name="text">A text as its project writes it, its properties read or not.</param>
    internal static bool ItemMade(string text) => text.Contains("@(", StringComparison.Ordinal) || text.Contains("%(", StringComparison.Ordinal);

    /// <summary>
    /// The path <paramref name="entry"/> is from this file's own directory, with forward separators - one of the machine
    /// (<see cref="CodeGraphTreeRoot.IsAbsolute"/>) as it stands, the same from any directory, as MSBuild joins a path to its
    /// directory; <see langword="null"/> where it is not told: it holds an item list, an item's metadata or a wildcard written
    /// by its code, which is a name's own character, or begins at a disk alone (<see cref="CodeGraphTreeRoot.IsRooted"/>) - or,
    /// but where <paramref name="fromHere"/>, at another file's directory.
    /// </summary>
    private static string? Path(string entry, bool fromHere)
    {
        if (ItemMade(entry) || EscapedWildcard.IsMatch(entry))
        {
            return null;
        }

        var here = entry.StartsWith(PathText.Here, StringComparison.Ordinal);
        var path = MSBuildPaths.Forward(Unescaped(here ? entry[PathText.Here.Length..] : entry));

        return here ? path.Length == 0 || path[0] == '/' ? $".{path}" : null
            : CodeGraphTreeRoot.IsAbsolute(path) ? path
            : fromHere && path.Length > 0 && !CodeGraphTreeRoot.IsRooted(path) ? path
            : null;
    }

    /// <summary><paramref name="text"/> with each character it writes by its code as that character.</summary>
    private static string Unescaped(string text)
        => Escaped.Replace(text, code => ((char)int.Parse(code.ValueSpan[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)).ToString());

    /// <summary>
    /// <paramref name="written"/> as what it is made of: its text, and the value so far of each property it names - each
    /// <c>$(</c> the expander reads as a property (<see cref="MSBuildArguments.Properties"/>: to where its walk closes, none
    /// after one never closed, the rest text) read whole as the expander reads it (<see cref="CSharpFunctions.PropertyRead"/>):
    /// a name alone its value, one the file does not say not seen; a property function's and the registry's not seen; and
    /// one that is no property - a name blanks stand around, or with what is no name after it (<c>$(Foo:Bar)</c>) - blank.
    /// </summary>
    private Expression Valued(string written)
    {
        var terms = new List<Term>();
        var past = 0;
        var properties = new MSBuildArguments.Properties(written, toTheEnd: false);

        while (written.IndexOf("$(", past, StringComparison.Ordinal) is var at and >= 0)
        {
            properties.To(at + 2);

            if (properties.Top != at + 2)
            {
                break;
            }

            var end = properties.Close(at + 2);

            if (at > past)
            {
                terms.Add(new Term(written[past..at]));
            }

            var inner = written[(at + 2)..end];

            switch (CSharpFunctions.PropertyRead(inner))
            {
                case CSharpPropertyRead.Value:
                    terms.Add(new Term(string.Empty, _values.GetValueOrDefault(inner) ?? Expression.Unseen));
                    break;

                case CSharpPropertyRead.Registry or CSharpPropertyRead.Function:
                    terms.Add(new Term(string.Empty, Expression.Unseen));
                    break;
            }

            past = end + 1;
        }

        if (past < written.Length)
        {
            terms.Add(new Term(written[past..]));
        }

        return Expression.Of(terms);
    }

    /// <summary>One open element: what it is, its name, whether it or one that holds it is under a condition, and its line.</summary>
    private sealed class Frame(Part part, string name, bool conditional, int line)
    {
        public Part Part => part;

        public string Name => name;

        public bool Conditional => conditional;

        public int Line => line;

        /// <summary>The item it is, or says something of.</summary>
        public Element? Item { get; init; }

        /// <summary>The text of a property or of what is said of an item, so far; <see langword="null"/> where it holds an element, and of every other.</summary>
        public StringBuilder? Text { get; set; }
    }

    /// <summary>One item's element as the file writes it, or what it says of every item of its type.</summary>
    private sealed class Element(string type, bool defines, bool conditional, int line)
    {
        private readonly Dictionary<string, string> _says = new(NameComparer);

        public string Type => type;

        /// <summary>Whether it is of an item definition: what it says is said of every item of its type.</summary>
        public bool Defines => defines;

        public bool Conditional => conditional;

        public int Line => line;

        /// <summary>When its files are copied, each time it says so: each may be under a condition of its own.</summary>
        public List<string> Copying { get; } = [];

        /// <summary>What it says as <paramref name="name"/>, its last where it says it more than once; <see langword="null"/> where it does not.</summary>
        public string? this[string name] => _says.GetValueOrDefault(name);

        /// <summary>Keeps <paramref name="value"/> as what it says as <paramref name="name"/>, where that is read.</summary>
        public void Say(string name, string value)
        {
            if (string.Equals(name, "CopyToOutputDirectory", NameComparison))
            {
                Copying.Add(value);
            }
            else if (Read.Contains(name))
            {
                _says[name] = value;
            }
        }
    }

    /// <summary>
    /// Text as it is put together of other text, which it shares: seen whole, and no longer than any path
    /// (<see cref="ProjectFiles.LongestPath"/>), which its parts' lengths say before any of it is put together.
    /// </summary>
    private sealed class Piece
    {
        private readonly string? _written;
        private readonly IReadOnlyList<Piece> _parts = [];

        private Piece(string written)
        {
            _written = written;
            Length = written.Length;
        }

        /// <summary>The text <paramref name="parts"/> make, each of which holds some, <paramref name="length"/> long.</summary>
        private Piece(IReadOnlyList<Piece> parts, int length)
        {
            _parts = parts;
            Length = length;
        }

        public int Length { get; }

        /// <summary><paramref name="written"/>; <see langword="null"/> where it is not seen whole, or is longer than any path.</summary>
        public static Piece? Of(string written)
            => written.Length > ProjectFiles.LongestPath || written.Contains(PathText.Unseen, StringComparison.Ordinal) ? null : new Piece(written);

        /// <summary>What <paramref name="parts"/> are, end to end; <see langword="null"/> where one of them is, or they are longer than any path.</summary>
        public static Piece? Of(IEnumerable<Piece?> parts)
        {
            var held = new List<Piece>();
            var length = 0;

            foreach (var part in parts)
            {
                if (part is null || part.Length > ProjectFiles.LongestPath - length)
                {
                    return null;
                }

                if (part.Length > 0)
                {
                    held.Add(part);
                    length += part.Length;
                }
            }

            return held switch
            {
                [] => new Piece(string.Empty),
                [var one] => one,
                _ => new Piece(held, length),
            };
        }

        /// <summary>Puts it together, its parts and theirs held on a stack: no part is empty, so it costs no more than its length.</summary>
        public override string ToString()
        {
            if (_written is not null)
            {
                return _written;
            }

            var made = new StringBuilder(Length);
            var open = new Stack<Piece>();
            open.Push(this);

            while (open.TryPop(out var next))
            {
                made.Append(next._written);

                for (var at = next._parts.Count - 1; at >= 0; at--)
                {
                    open.Push(next._parts[at]);
                }
            }

            return made.ToString();
        }
    }

    /// <summary>One part of what a value is made of: text the file writes, or the value of a property it names.</summary>
    /// <param name="Written">The text; empty where it is a property's value.</param>
    /// <param name="Named">The property's value, as it was where it was named; <see langword="null"/> where it is text.</param>
    private readonly record struct Term(string Written, Expression? Named = null);

    /// <summary>
    /// What an attribute, an element or a property holds, as what it is made of - which it shares with every other that
    /// names the same properties - both whole and as a list: what its first separator ends, what its last begins, and
    /// between them each entry it writes and each list it names. Making one costs its terms, whatever they stand for.
    /// </summary>
    private sealed class Expression
    {
        private readonly IReadOnlyList<Term> _terms;

        /// <summary>The whole of it as one text.</summary>
        private readonly Piece? _whole;

        /// <summary>Whether it is a list of more than one entry.</summary>
        private readonly bool _parted;

        /// <summary>Its first entry, which what stands before its name joins; all of it, where it is one.</summary>
        private readonly Piece? _first;

        /// <summary>Its last entry, which what stands after its name joins, where it has more than one.</summary>
        private readonly Piece? _last;

        /// <summary>What is between its first entry and its last, in order: an entry, or every entry between a list's own.</summary>
        private readonly List<(Piece? Entry, Expression? List)> _between = [];

        private Expression(IReadOnlyList<Term> terms)
        {
            _terms = terms;
            _whole = Piece.Of(terms.Select(term => term.Named is { } named ? named._whole : Piece.Of(term.Written)));

            // The entry being read, the first where none is before it, and whether one is.
            var entry = new List<Piece?>();
            Piece? first = null;
            var parted = false;
            var untold = false;

            void Ends()
            {
                var ended = Piece.Of(entry);
                entry.Clear();
                untold |= ended is null;

                if (!parted)
                {
                    first = ended;
                    parted = true;
                }
                else if (ended is { Length: > 0 })
                {
                    _between.Add((ended, null));
                }
            }

            foreach (var term in terms)
            {
                if (term.Named is { } named)
                {
                    untold |= named.Untold;
                    entry.Add(named._first);

                    if (named._parted)
                    {
                        Ends();
                        _between.Add((null, named));
                        entry.Add(named._last);
                    }

                    continue;
                }

                var entries = term.Written.Split(';');
                entry.Add(Piece.Of(entries[0]));

                foreach (var next in entries.Skip(1))
                {
                    Ends();
                    entry.Add(Piece.Of(next));
                }
            }

            var rest = Piece.Of(entry);

            Untold = untold || rest is null;
            _parted = parted;
            _first = parted ? first : rest;
            _last = parted ? rest : null;
        }

        /// <summary>The value of a property that is not seen.</summary>
        public static Expression Unseen { get; } = new([new Term(PathText.Unseen)]);

        /// <summary>The whole of it as one text; <see langword="null"/> where not all of it is seen, or it is longer than any path.</summary>
        public string? Whole => _whole?.ToString();

        /// <summary>
        /// Whether an entry of the list it is - one a list it names holds among them - is not seen whole, or is longer than any
        /// path: one <see cref="Entries"/> passes over.
        /// </summary>
        public bool Untold { get; }

        /// <summary>What <paramref name="terms"/> are, one after another: a property's value itself, where it is that alone.</summary>
        public static Expression Of(IReadOnlyList<Term> terms) => terms is [{ Named: { } named }] ? named : new Expression(terms);

        /// <summary>Whether it is made of just what <paramref name="other"/> is: the same text, and the very same properties' values.</summary>
        public bool IsMadeAs(Expression other) => this == other || _terms.SequenceEqual(other._terms);

        /// <summary>Each entry of the list it is, once, in order: one that is seen whole, that is no longer than any path and that is not blank.</summary>
        public IEnumerable<string> Entries()
            => Pieces().OfType<Piece>().Distinct()
                .Select(entry => entry.ToString().Trim())
                .Where(entry => entry.Length > 0)
                .Distinct(StringComparer.Ordinal);

        /// <summary>Its entries in order, what is between the first and the last of each list it is made of read once, however often that is named: the lists being read are held on a stack.</summary>
        private IEnumerable<Piece?> Pieces()
        {
            yield return _first;

            var read = new HashSet<Expression> { this };
            var open = new Stack<(Expression List, int At)>();
            open.Push((this, 0));

            while (open.TryPop(out var next))
            {
                if (next.At == next.List._between.Count)
                {
                    continue;
                }

                open.Push((next.List, next.At + 1));

                if (next.List._between[next.At] is (_, { } list))
                {
                    if (read.Add(list))
                    {
                        open.Push((list, 0));
                    }
                }
                else
                {
                    yield return next.List._between[next.At].Entry;
                }
            }

            if (_parted)
            {
                yield return _last;
            }
        }
    }

    /// <summary>A place or a name an item gives its files, as the template of each one's (<see cref="ExtractItem"/>), filled once for each <c>RecursiveDir</c>, which every item that gives it shares.</summary>
    private sealed class Template
    {
        private readonly string _text;
        private readonly bool _directory;

        /// <summary>How many times it holds <see cref="Directories"/>.</summary>
        private readonly int _open;

        private readonly Dictionary<string, string?> _filled = new(StringComparer.Ordinal);

        /// <param name="text">It, or <see cref="PathText.Unseen"/> where it is not seen whole.</param>
        /// <param name="directory">Whether it is the directory of each file's place, which its <c>RecursiveDir</c> and its name are in.</param>
        public Template(string text, bool directory = false)
        {
            _text = text;
            _directory = directory;
            _open = text.Split(Directories).Length - 1;
        }

        /// <summary>
        /// It for the files whose <c>RecursiveDir</c> is <paramref name="between"/>; <see langword="null"/> where nothing
        /// is left of it, so it gives them none; <see cref="PathText.Unseen"/> where it is not told, or is longer than
        /// any path, which its length says before it is filled.
        /// </summary>
        /// <param name="between">A template's part, or <see cref="PathText.Unseen"/>.</param>
        public string? Filled(string between)
        {
            if (!_filled.TryGetValue(between, out var filled))
            {
                _filled[between] = filled = Fill(between);
            }

            return filled;
        }

        private string? Fill(string between)
        {
            if (_text == PathText.Unseen
                || (between == PathText.Unseen && (_directory || _open > 0))
                || _text.Length + ((long)_open * (between.Length - Directories.Length)) > ProjectFiles.LongestPath)
            {
                return PathText.Unseen;
            }

            var filled = _text.Replace(Directories, between, StringComparison.Ordinal);

            return string.IsNullOrWhiteSpace(filled) ? null
                : _directory ? ProjectFiles.Join(filled.TrimEnd('/'), between + OwnName) ?? PathText.Unseen
                : filled;
        }
    }

    /// <summary>What is said of an item's files: <see langword="null"/> where nothing says it, and a template of no text where it is said to be nothing.</summary>
    /// <param name="Link">Where the project sees each.</param>
    /// <param name="LinkBase">The directory it sees each under, with the directories between, where nothing says where it sees it and it stands outside the project.</param>
    /// <param name="TargetPath">Where it copies each, where that is not where it sees it.</param>
    /// <param name="Name">The name each is found by.</param>
    /// <param name="Copies">Whether it copies each beside what it builds.</param>
    private sealed record Said(Template? Link, Template? LinkBase, Template? TargetPath, Template? Name, bool? Copies)
    {
        public static Said Nothing { get; } = new(null, null, null, null, null);

        /// <summary>Whether it says anything.</summary>
        public bool Any => this != Nothing;

        /// <summary>What this and then <paramref name="said"/> say: the latter where it says something, but that files are copied no more where it is <paramref name="conditional"/>.</summary>
        public Said Then(Said said, bool conditional) => new(
            said.Link ?? Link,
            said.LinkBase ?? LinkBase,
            said.TargetPath ?? TargetPath,
            said.Name ?? Name,
            conditional && Copies == true ? true : said.Copies ?? Copies);
    }

    /// <summary>What an item gives each of its files, each as a template.</summary>
    /// <param name="Link">Where the project sees it; <see langword="null"/> where that is where it stands, or is not told.</param>
    /// <param name="Target">Where it is copied, where it is; <see langword="null"/> where that is where it stands.</param>
    /// <param name="Copies">Whether it is copied.</param>
    /// <param name="Name">The name the item says it is found by, where that is told.</param>
    /// <param name="Resource">The name it is embedded by where the item says none, without its extension (<see cref="Resources"/>); <see langword="null"/> where it is embedded by none, or one that is not told.</param>
    private sealed record Given(string? Link, string? Target, bool Copies, string? Name, string? Resource);

    /// <summary>What one entry of an item's list names: a file, or the files of a glob.</summary>
    /// <param name="written">It, from the file's own directory.</param>
    /// <param name="whole">It, from the tree's root.</param>
    private sealed class Files(string written, string whole)
    {
        public string Written { get; } = written;

        /// <summary>Whether it names what is outside the directory it is written from.</summary>
        public bool Climbs => Written.StartsWith("../", StringComparison.Ordinal);

        public string Whole { get; } = whole;

        /// <summary>It as a glob; <see langword="null"/> where it is a file.</summary>
        public GlobPattern? Glob { get; } = GlobPattern.IsPattern(whole) ? GlobPattern.OfFiles(whole) : null;

        /// <summary>The directory it begins with: its names before the first that holds a wildcard, or before its last.</summary>
        public string Directory { get; } = CodeFileSet.Begins(whole);

        /// <summary>
        /// The text it goes on with from <see cref="Directory"/>, up to its first wildcard: a path it names goes on with it
        /// too, so of the globs that begin in one directory a path is matched only against those whose head it goes on with
        /// (<see cref="Placed{T}.Last"/>).
        /// </summary>
        public string Head { get; } = HeadOf(whole);

        private static string HeadOf(string path)
        {
            var directory = CodeFileSet.Begins(path).Length;
            var text = path.AsSpan(directory == 0 ? 0 : directory + 1);
            var end = text.IndexOfAny('*', '?');

            return (end < 0 ? text : text[..end]).ToString();
        }

        /// <summary>How many directories deep that is.</summary>
        public int Depth => Parts(Directory).Length;

        /// <summary>Whether it is everything below the directory it begins with.</summary>
        public bool IsAll => Glob is not null && Whole == CodeGraphIds.In(Directory, "**");

        /// <summary>
        /// Whether what <paramref name="other"/> names is what this names, or some of it: this glob matches its text, in
        /// which a wildcard is a character like any other - but a <c>**</c>, any number of names, which only a glob with
        /// one stands for.
        /// </summary>
        public bool Covers(Files other)
            => Whole == other.Whole
                || (Glob is not null && (Whole.Contains("**", StringComparison.Ordinal) || !other.Whole.Contains("**", StringComparison.Ordinal)) && CodeFileSets.Matches(Glob, other.Whole));
    }

    /// <summary>What names files, and its place among the others like it.</summary>
    /// <param name="files">What it names.</param>
    /// <param name="order">How many were made before it.</param>
    private class Named(Files files, int order)
    {
        public Files Files => files;

        public int Order => order;
    }

    /// <summary>
    /// What names files, found by where it begins - a file by its path, a glob by the directory it begins with - in a
    /// tree of the names of those paths, so what may name a file another does is reached by that one's own names, and
    /// nothing else is looked at; and, of the globs that begin at one place, by the text each goes on with before its
    /// first wildcard (<see cref="Heads"/>, <see cref="Files.Head"/>), so of those a path is read along once and only
    /// the ones that go on as it does are matched whole (<see cref="Last"/>).
    /// </summary>
    private sealed class Placed<T>
        where T : Named
    {
        private readonly Place _root = new();

        /// <summary>Those <see cref="Below"/> took out of the places' globs, which the heads they were put in still hold.</summary>
        private readonly HashSet<T> _left = [];

        /// <summary>Adds <paramref name="one"/>, which is made after every one added before it.</summary>
        public void Add(T one)
        {
            var at = _root;
            at.Last = one.Order;

            foreach (var name in Parts(one.Files.Glob is null ? one.Files.Whole : one.Files.Directory))
            {
                at = at.Below.TryGetValue(name, out var below) ? below : at.Below[name] = new Place();
                at.Last = one.Order;
            }

            if (one.Files.Glob is null)
            {
                at.Files.Add(one);
                return;
            }

            at.Globs.Add(one);

            var heads = at.Heads ??= new();

            foreach (var character in one.Files.Head)
            {
                heads = heads.Of(character);
            }

            heads.Holds(one);
        }

        /// <summary>Those of the file at <paramref name="path"/>; <see langword="null"/> where nothing begins there or below it.</summary>
        public List<T>? At(string path) => Find(path)?.Files;

        /// <summary>
        /// The last by order of those that may name all <paramref name="files"/> names and of which <paramref name="holds"/>
        /// says so; <see langword="null"/> where none does. They are the globs that begin at its directory or at one above
        /// it, which alone may name what stands there; the path is read once along the heads of each of those places from
        /// where that directory ends, and only the globs whose head it has read may name it, matched whole from the last of
        /// a head. Once one holds, none before it is asked - nor, anywhere else, one whose order is below the one that
        /// holds - for the last is what is asked for, so a file that many globs of one element hold is asked of the last
        /// that does alone, and of those that leave it out only while each begins as the file does.
        /// </summary>
        /// <param name="files">What is named: a file, or the files of a glob, whose wildcards are read as characters.</param>
        /// <param name="holds">Whether one that may name it does, all of it.</param>
        public T? Last(Files files, Func<T, bool> holds)
        {
            T? last = null;
            var order = -1;
            var whole = files.Whole;
            var names = Parts(files.Directory);
            var at = _root;
            var from = 0;

            for (var next = 0; ; next++)
            {
                if (at.Heads is { } heads)
                {
                    Asked(heads, from);
                }

                if (next == names.Length || !at.Below.TryGetValue(names[next], out var below))
                {
                    return last;
                }

                at = below;
                from += names[next].Length + 1;
            }

            void Asked(Heads node, int start)
            {
                for (var read = start; ; read++)
                {
                    Work.Step();

                    if (node.Ends is { } ends)
                    {
                        // From the last: the one that holds ends it, and none below the one found elsewhere is asked at all.
                        for (var one = ends.Count - 1; one >= 0 && ends[one].Order > order; one--)
                        {
                            Work.Step();

                            if (!_left.Contains(ends[one]) && holds(ends[one]))
                            {
                                (last, order) = (ends[one], ends[one].Order);
                                break;
                            }
                        }
                    }

                    if (read == whole.Length || node.Next(whole[read]) is not { } on)
                    {
                        return;
                    }

                    node = on;
                }
            }
        }

        /// <summary>
        /// The globs that begin at one place by the text each goes on with before its first wildcard (<see cref="Files.Head"/>),
        /// as a tree of its characters: a path is read along it once from where that directory ends, and at each character
        /// read the globs whose head is what it read may name it. No other can, for a glob's head is its text as written,
        /// matched character for character, so those that begin otherwise are never asked.
        /// </summary>
        private sealed class Heads
        {
            private Dictionary<char, Heads>? _next;

            /// <summary>Those whose head is the text read to here, in order.</summary>
            public List<T>? Ends { get; private set; }

            /// <summary>Holds <paramref name="one"/>, whose head is the text read to here, after every one held before it.</summary>
            /// <param name="one">The glob.</param>
            public void Holds(T one) => (Ends ??= []).Add(one);

            /// <summary>The place <paramref name="character"/> after this goes to, made where it is not yet.</summary>
            public Heads Of(char character)
            {
                _next ??= [];

                return _next.TryGetValue(character, out var on) ? on : _next[character] = new();
            }

            /// <summary>The place <paramref name="character"/> after this goes to, where it has one.</summary>
            public Heads? Next(char character) => _next?.GetValueOrDefault(character);
        }

        /// <summary>Keeps, of those that begin at <paramref name="directory"/> or below it, the ones <paramref name="keeps"/> says to, each asked of once; a place where nothing is left is looked at no more.</summary>
        public void Below(string directory, Predicate<T> keeps)
        {
            if (Find(directory) is not { } first)
            {
                return;
            }

            // Each place with the one that holds it and its name there, seen again once all below it has been.
            var open = new Stack<(Place At, Place? Holder, string Name, bool Seen)>();
            open.Push((first, null, string.Empty, false));

            // A glob taken out of its place's list stays in the heads it was put in, where it is passed over (<see cref="Last"/>).
            bool Out(T one)
            {
                if (keeps(one))
                {
                    return false;
                }

                _left.Add(one);
                return true;
            }

            while (open.TryPop(out var next))
            {
                var (at, holder, name, seen) = next;

                if (!seen)
                {
                    at.Files.RemoveAll(one => !keeps(one));
                    at.Globs.RemoveAll(Out);
                    open.Push((at, holder, name, true));

                    foreach (var (below, place) in at.Below)
                    {
                        open.Push((place, at, below, false));
                    }
                }
                else if (at is { Files.Count: 0, Globs.Count: 0, Below.Count: 0 })
                {
                    holder?.Below.Remove(name);
                }
            }
        }

        /// <summary>
        /// Each whose order is <paramref name="first"/> or later that may name a file that a glob that begins at one of
        /// <paramref name="directories"/> does, once: each that begins there or below, and the globs that begin above.
        /// </summary>
        public IEnumerable<T> Meeting(IReadOnlyList<string> directories, int first)
        {
            // The places whose globs are given, and those of which, with every place below, all is.
            var given = new HashSet<Place>();
            var whole = new HashSet<Place>();

            foreach (var directory in directories)
            {
                Place? at = _root;

                foreach (var name in Parts(directory))
                {
                    if (at is null || whole.Contains(at))
                    {
                        at = null;
                        break;
                    }

                    if (given.Add(at))
                    {
                        foreach (var glob in Since(at.Globs, first))
                        {
                            yield return glob;
                        }
                    }

                    at = at.Below.GetValueOrDefault(name);
                }

                var open = new Stack<Place>();

                if (at is not null)
                {
                    open.Push(at);
                }

                while (open.TryPop(out var next))
                {
                    if (next.Last < first || !whole.Add(next))
                    {
                        continue;
                    }

                    foreach (var file in Since(next.Files, first))
                    {
                        yield return file;
                    }

                    if (given.Add(next))
                    {
                        foreach (var glob in Since(next.Globs, first))
                        {
                            yield return glob;
                        }
                    }

                    foreach (var below in next.Below.Values)
                    {
                        open.Push(below);
                    }
                }
            }
        }

        /// <summary>Those of <paramref name="all"/>, which are in order, whose order is <paramref name="first"/> or later, the last first.</summary>
        private static IEnumerable<T> Since(List<T> all, int first)
        {
            for (var at = all.Count - 1; at >= 0 && all[at].Order >= first; at--)
            {
                yield return all[at];
            }
        }

        private Place? Find(string path)
        {
            var at = _root;

            foreach (var name in Parts(path))
            {
                if (!at.Below.TryGetValue(name, out var below))
                {
                    return null;
                }

                at = below;
            }

            return at;
        }

        /// <summary>One path: what begins there, and the paths below it, by their next name.</summary>
        private sealed class Place
        {
            public List<T> Files { get; } = [];

            public List<T> Globs { get; } = [];

            /// <summary>The globs that begin there by their heads (<see cref="Heads"/>), made with the first of them.</summary>
            public Heads? Heads { get; set; }

            public Dictionary<string, Place> Below { get; } = new(StringComparer.Ordinal);

            /// <summary>The order of the last that was added there or below.</summary>
            public int Last { get; set; }
        }
    }

    /// <summary>What is left out of items, in the order it was said.</summary>
    private sealed class Left
    {
        private readonly Placed<Named> _placed = new();

        /// <summary>How many there are.</summary>
        public int Count { get; private set; }

        public void Add(Files files) => _placed.Add(new Named(files, Count++));

        /// <summary>
        /// The order of the last that names all <paramref name="files"/> does; below zero where none does. Of the globs that may,
        /// the last that does is found alone (<see cref="Placed{Named}.Last"/>), none before it asked.
        /// </summary>
        public int Last(Files files)
        {
            var same = _placed.At(files.Whole) is [.., var last] ? last.Order : -1;
            var glob = _placed.Last(files, one => one.Files.Covers(files));

            return glob is null ? same : Math.Max(same, glob.Order);
        }

        /// <summary>Whether all <paramref name="files"/> names is left out.</summary>
        public bool Holds(Files files) => Last(files) >= 0;

        /// <summary>Each, from the file's own directory, whose order is <paramref name="first"/> or later that may name a file of a glob that begins at one of <paramref name="directories"/>, in order.</summary>
        public IEnumerable<string> Meeting(IReadOnlyList<string> directories, int first)
            => _placed.Meeting(directories, first).OrderBy(left => left.Order).Select(left => left.Files.Written);
    }

    /// <summary>Where items come from, which tells what each of them leaves out: one element that includes them, or the SDK. One an update makes of some of their files comes from there too.</summary>
    /// <param name="excluded">What it excludes.</param>
    /// <param name="removed">How many of its type's removals are before it, which take nothing out of its items.</param>
    private sealed class Origin(Left excluded, int removed)
    {
        public Left Excluded => excluded;

        public int Removed => removed;
    }

    /// <summary>An item as it stands: what one entry of a list names, where it comes from, and what is said of it.</summary>
    /// <param name="of">Its type's items.</param>
    /// <param name="files">What it names.</param>
    /// <param name="said">What is said of it.</param>
    /// <param name="line">The line it is said on.</param>
    /// <param name="order">How many items of any type were made before it.</param>
    /// <param name="origin">Where it comes from.</param>
    /// <param name="includedFrom">How many directories deep the list begins that its files were included by, where an update made it of some of them; <see langword="null"/> where that is its own.</param>
    private sealed class Item(OfType of, Files files, Said said, int line, int order, Origin origin, int? includedFrom = null)
        : Named(files, order)
    {
        /// <summary>What is left out of it alone, since an update says otherwise of it.</summary>
        private Left? _apart;

        public OfType Of => of;

        public Said Said { get; set; } = said;

        public int Line => line;

        public Origin Origin => origin;

        /// <summary>Whether it was removed, all of it.</summary>
        public bool Gone { get; set; }

        /// <summary>How many directories deep the list begins that its files were included by.</summary>
        public int Depth => includedFrom ?? Files.Depth;

        /// <summary>The <c>RecursiveDir</c> of each of its files, as a template's part.</summary>
        public string Between => includedFrom is { } depth ? Recursive(Files, depth) : Directories;

        /// <summary>Whether it and <paramref name="other"/> are said on one line and leave out the same.</summary>
        public bool IsOneWith(Item other) => line == other.Line && origin == other.Origin && _apart is null && other._apart is null;

        /// <summary>What is left out of it that may name a file of a glob that begins at one of <paramref name="directories"/>: what its element excludes, what was removed after it, and what is left out of it alone.</summary>
        public IEnumerable<string> Except(IReadOnlyList<string> directories)
            => origin.Excluded.Meeting(directories, 0).Concat(of.Removed.Meeting(directories, origin.Removed)).Concat(_apart?.Meeting(directories, 0) ?? []);

        /// <summary>Leaves <paramref name="left"/> out of it alone.</summary>
        public void Leave(Files left) => (_apart ??= new Left()).Add(left);

        /// <summary>
        /// Whether it holds all <paramref name="named"/> names, the last removal of all of which is the one of the order
        /// <paramref name="removed"/>, below zero where none is - <paramref name="excludes"/> telling whether what an
        /// element leaves out holds them, asked once of each element however many of its items there are.
        /// </summary>
        public bool Holds(Files named, int removed, Func<Origin, bool> excludes)
            => removed < origin.Removed && Files.Covers(named) && !excludes(origin) && _apart?.Holds(named) != true;
    }

    /// <summary>The items of one type.</summary>
    /// <param name="type">The type.</param>
    /// <param name="definition">What its item definition says of each.</param>
    private sealed class OfType(string type, Said definition)
    {
        public Said Definition => definition;

        /// <summary>Whether the build makes something of them.</summary>
        public bool Builds { get; } = !IsCarried(type);

        /// <summary>Whether they are the project's code.</summary>
        public bool Compiles { get; } = string.Equals(type, Compile, NameComparison);

        /// <summary>Whether each is embedded, by a name of its own where none is said.</summary>
        public bool Embeds { get; } = string.Equals(type, EmbeddedResource, NameComparison);

        /// <summary>Whether the build looks among them for the program's configuration: the <c>None</c> and the <c>Content</c> items.</summary>
        public bool Configures { get; } = string.Equals(type, "None", NameComparison) || string.Equals(type, "Content", NameComparison);

        /// <summary>Whether an SDK links each from outside the project by itself, as it does those of <see cref="SdkLinked"/>.</summary>
        public bool LinkedBySdk { get; } = SdkLinked.Contains(type);

        /// <summary>Every one that is not gone.</summary>
        public Placed<Item> Items { get; } = new();

        /// <summary>What is removed from those before it, in order.</summary>
        public Left Removed { get; } = new();

        /// <summary>Where the ones the SDK includes by itself come from, before every other.</summary>
        public Origin Origin { get; } = new(new Left(), 0);
    }
}
