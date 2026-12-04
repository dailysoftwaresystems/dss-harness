using System.Text.RegularExpressions;
using DssHarness.Core.Text;
using System.Xml;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// MSBuild's projects and solutions: a <c>.csproj</c> or <c>.slnx</c> is one <c>project</c> node over the whole file,
/// named by its file name, its header its root element's line and a project's summary the first sentence of its
/// <c>&lt;Description&gt;</c>, with a <c>projectReference</c> to each project it names - a project's
/// <c>&lt;ProjectReference Include&gt;</c>, a solution's <c>&lt;Project Path&gt;</c> - by that project's file name. Each
/// property a project's own <c>PropertyGroup</c> declares is a key of the project's alone, its value as its summary, in a
/// closed scope no other file sees. Each <c>$(Name)</c> an attribute's value or an element's text writes is a <c>uses</c>
/// of the property it reads (<see cref="CodeQualifierKinds.Key"/>): the project's own of that name - where it is read as
/// the properties are, in a <c>PropertyGroup</c> or an <c>Import</c>, the last declared before it under no condition,
/// which replaces those before, and each after that one, and every one elsewhere, read once all are - else the key of
/// that name an XML file declares, an imported <c>.props</c> or <c>.targets</c>
/// file's <c>PropertyGroup</c> property among them, which the xml extractor reads. What a project is built and tested
/// with are its imports (<see cref="ProjectFiles"/>): the file each <c>&lt;Import Project&gt;</c> names, the files its
/// items and properties do, and what MSBuild, NuGet and the test runners look for by names of their own. What its items
/// embed, copy, pack and take from elsewhere is what it takes in (<see cref="MsbuildItems"/>). A solution is marked as
/// one (<see cref="CodeSubKinds.Solution"/>). The file is read as XML as far as it parses, a comment never, the line it
/// stops at marked dynamic with the reader's reason.
/// </summary>
public sealed class MsbuildExtractor : ICodeGraphExtractor
{
    /// <summary>The language whose keys a <c>$(Name)</c> names where the project declares no property of the name it reads: the xml extractor's, which reads a <c>.props</c>'s properties.</summary>
    private const string XmlKeys = "xml";

    /// <summary>The closed scope a project's own properties are declared in: the project's alone.</summary>
    private const string OwnProperties = "PropertyGroup";

    /// <summary>
    /// What a build looks for in the directory of a project or a solution and in each above it: MSBuild's response file,
    /// the SDK's version, NuGet's sources - in each spelling it reads where case tells names apart - the tools the
    /// repository installs, and the settings a test run takes by itself.
    /// </summary>
    private static readonly string[] Above =
    [
        "Directory.Build.rsp", "global.json", "nuget.config", "NuGet.config", "NuGet.Config", ".config/dotnet-tools.json", ".runsettings",
    ];

    /// <summary>What it looks for there of a project besides.</summary>
    private static readonly string[] AboveProject = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", .. Above];

    /// <summary>What it looks for there of a solution besides.</summary>
    private static readonly string[] AboveSolution = ["Directory.Solution.props", "Directory.Solution.targets", .. Above];

    /// <summary>The configuration a project's program reads, in both spellings the SDK takes.</summary>
    private static readonly string[] ProgramConfiguration = ["app.config", "App.config"];

    /// <summary>The configuration xUnit reads beside the assembly by its own name, as by the assembly's.</summary>
    private const string XunitConfiguration = "xunit.runner.json";

    /// <summary>
    /// The configuration of xUnit and of the testing platform, which each looks for named after the assembly too: xUnit
    /// beside the assembly by either name, and the testing platform there by the assembly's alone, which its build copies
    /// the project's own to.
    /// </summary>
    private static readonly string[] RunnerConfiguration = [XunitConfiguration, "testconfig.json"];

    /// <summary>
    /// What is looked for in a project's own directory, whatever the project is called: the configuration its program
    /// reads, and what its runtime's is made of; NuGet's packages, and what they are locked to; and the configuration of
    /// xUnit and of the testing platform.
    /// </summary>
    private static readonly string[] Beside =
    [
        .. ProgramConfiguration, "runtimeconfig.template.json", "packages.config", "packages.lock.json", .. RunnerConfiguration,
    ];

    /// <inheritdoc/>
    public string Language => "msbuild";

    /// <inheritdoc/>
    public int Version => 8;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".csproj", ".slnx");

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "MSBuild projects (.csproj) and solutions (.slnx): a project node for each, named by its file name, a project's summary from its Description, a projectReference to each project it names that the repository holds, each property its own PropertyGroup declares a key of the project's alone with its value as its summary, each $(Name) an attribute or an element's text writes a uses of the property it reads - the project's own of that name, the last declared before it under no condition and each after that one where it is read as properties are (in a PropertyGroup or an Import), every one elsewhere, else the key of that name an XML file declares, a .props or .targets PropertyGroup's property. What a project is built and tested with it imports: the file each Import Project names, the nearest above that GetPathOfFileAbove asks for among them; what AppConfig, NuGetLockFilePath, RestoreConfigFile and RunSettingsFilePath name; an assembly a Reference takes by its path; each file an item names, by its path or a wildcard, that the build makes something of (a Protobuf, an AdditionalFiles, an OpenApiReference: any type but code, views, Content, None, and those whose name ends with Resource, Asset, Image, Font, Icon or SplashScreen); and what the tools look for by names of their own - in its directory and each above it Directory.Build.props, .targets and .rsp, Directory.Packages.props, global.json, nuget.config, .config/dotnet-tools.json and .runsettings, in its own app.config, runtimeconfig.template.json, packages.config, packages.lock.json, xunit.runner.json, testconfig.json, those NuGet and xUnit name after the project or its assembly, and its .user file; and what an item brings where the program or a test runner reads it - a file copied beside the assembly as xUnit's configuration by its own name, or as xUnit's or the testing platform's by the assembly's, and a None or a Content whose file is named app.config, whatever its case and wherever it stands, which the build takes for the program's. A solution imports those above it alike, Directory.Solution.props and .targets in the place of a project's, and the targets named before and after it. What a project takes in is what its items say once Include, Exclude, Update and Remove are worked out in their order: what it embeds, under its LogicalName or the default name its RootNamespace and its place make - a .resx, those the SDK embeds by itself among them, under the name a ResourceManager is given; what it copies beside what it builds, at its TargetPath, its Link or below its LinkBase - one from outside it that nothing places by its name alone, but, in a project that takes in an SDK, one of the types it links (Compile, AdditionalFiles, None, Content, EmbeddedResource, Page and Resource) below its LinkBase, in its RecursiveDir; what it packs or carries along; and code from outside its directory. Each key its assembly's metadata gives by a name it writes - an AssemblyMetadata item's, an AssemblyAttribute of AssemblyMetadataAttribute's _Parameter1 - is a key of the project's that code reads by that name, which the keys' join links to the strings that name it. What it builds to run, rather than to call its code, is each project a ProjectReference takes no assembly of (ReferenceOutputAssembly false), and each an MSBuild task builds for the path of what it builds (its GetTargetPath or Build target, or - where it names no target - what that project builds by default: its own DefaultTargets, an SDK's, which build, or its first target where it imports nothing), with the key of its metadata whose value names the item or the property that task's output is put in: what reaches where such a program begins reaches what reads that key, and where no key gives its path, where a key it gives is named by no code, or where what the program's project builds by default cannot be told to build it, every test of the project that runs it is in doubt",
        [
            ("evaluation", "what MSBuild evaluates beyond the project's own words: a reference, an import and an item under a condition are taken whatever the condition, a Remove under one is not, and a property declared under several conditions is an edge of candidates to each declaration a use may read. An import's and an item's paths and names are worked out from the project's own properties and from MSBuild's of where it stands and what it is called, and one that needs anything else names nothing: a property of another file or the SDK's, $(SolutionDir) among them, one whose declarations under conditions differ, a property function, an item list (@(Name)), an item's metadata in a path or a wildcard written by its code (%2A, %3F); nor does one longer than any path, of 32,767 characters"),
            ("imported-items", "what a .props or .targets file says of a project's items and properties: its own are read as though no other file said more, so a RootNamespace set for a whole tree is not in the names resources are embedded by"),
            ("wildcard-imports", "a file an Import names by a wildcard: no import"),
            ("resource-names", "the name a resource is embedded by where another file decides it: a class of another name than its file's that a DependentUpon names or a form's .resx stands beside, and the culture in a file's name (Strings.fr.resx), which puts it in an assembly of its own. Nor is the .resources that the name of a compiled table ends with, which a ResourceManager is not given"),
            ("target-tasks", "what a target's tasks and a package's targets read, write and copy; the items a target holds are read as any other's, whether it runs or not"),
            ("code-style", "an .editorconfig, a .globalconfig, a rule set and a spelling dictionary as part of how a project is built, though a build can fail on one: they only say how code is written and checked"),
            ("foreign-properties", "a project's own property from any other file - another project, a C# literal of its name: it is the project's alone, and the keys' join never reaches it"),
            ("unkeyed-names", "a $(Name) a comment writes, and a name neither the project nor an XML file declares as a key - a property of the SDK's, one only a C# member or a JSON key is named by: no use"),
            ("wildcard-projects", "a project named by a wildcard, and two projects of one file name, which a reference names both of"),
            ("letter-case", "a path or a name written in other letter cases than the file's own, which a build finds only where the file system tells no case apart"),
            ("sln-files", "a solution in the older .sln form"),
            ("program-paths", "a program a project finds by a path its code makes, an environment variable or its own assembly's place, rather than by a key of its metadata the path is given under; and a project, a key or a value written through a property, an item list or an item's metadata, which runs nothing and gives no key"),
            new CodeGraphLimit("broken-xml", "what follows the point a file stops reading as XML, a line its extract marks dynamic with the reader's reason") { Signs = [DataNodes.Stop] },
        ]);

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var text = input.Text;
        var index = text.LineIndex;
        var name = CodeGraphIds.FileName(input.Path);
        var solution = name.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);
        var id = $"{Language}:{input.Path}";
        var references = new List<ExtractReference>();
        var files = new ProjectFiles(input.Path, lines.Count);
        var items = solution ? null : new MsbuildItems(input.Path, project: true, files);
        var runs = new MsbuildRuns();
        var dynamic = new List<ExtractDynamic>();
        string? signature = null;
        string? summary = null;

        // The project's own properties, each as its key; those of each name that its value may be so far - the last
        // declared under no condition and each after it, the declaration closed; and each reference in the order written,
        // a use of a property with the declarations it reads where it reads those - every one of its name otherwise, told
        // once the whole file is read.
        var ids = new ExtractIds();
        var properties = new List<ExtractNode>();
        var declared = new Dictionary<string, List<QualifiedName>>(StringComparer.Ordinal);
        var written = new List<(ExtractReference Reference, IReadOnlyList<QualifiedName>? Reads)>();
        var open = new List<string>();
        (QualifiedName Id, string Name, int At, bool Conditional)? property = null;

        // Whether the root's child that is open is under a condition.
        var grouped = false;

        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, IgnoreProcessingInstructions = true };

        // Each $(Name) of the text between start and end as the file writes it - an entity left as written, so a match is
        // told by the line it stands on - a use of the property of that name it reads: in a PropertyGroup or an Import,
        // read as properties are, of those its value may be then; anywhere else, read once every property is, of any.
        // The root's child it is written in, or on, says which.
        void Uses(long start, long end, string? part)
        {
            var inOrder = part is "PropertyGroup" or "Import" or "ImportGroup";
            var between = text.Slice(start, end);

            foreach (var match in Used.EnumerateMatches(between))
            {
                // The match is $( the name ), its name what its brackets hold.
                var name = between.Substring(match.Index + 2, match.Length - 3);
                written.Add((new ExtractReference(id, CodeEdgeKinds.Uses, name, index.LineAt(start + match.Index)), inOrder ? [.. declared.GetValueOrDefault(name) ?? []] : null));
            }
        }

        // The property open, declared once it closes: a use inside it reads the value before it.
        void Declared()
        {
            if (property is { } closing && open.Count == closing.At)
            {
                // One under no condition replaces those before it, which nothing after it reads.
                if (!closing.Conditional || !declared.TryGetValue(closing.Name, out var held))
                {
                    declared[closing.Name] = held = [];
                }

                held.Add(closing.Id);
                property = null;
            }
        }

        try
        {
            using var reader = XmlReader.Create(text.Reader(), settings);
            var at = (IXmlLineInfo)reader;
            var describing = false;

            while (reader.Read())
            {
                // An element's text and a CDATA section, each read where the file writes it: a comment, which the reader
                // passes over, is never among them.
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && Offset(index, text, at) is { } offset)
                {
                    Uses(offset, Until(text, offset, reader.NodeType == XmlNodeType.CDATA ? "]]>" : "<"), open.Count > 1 ? open[1] : null);
                }

                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                {
                    items?.Add(reader.Value);
                    runs.Add(reader.Value);
                }

                if (reader.NodeType == XmlNodeType.Text && describing)
                {
                    summary ??= ExtractText.Flat(reader.Value) is { Length: > 0 } described ? ExtractText.Summary(described) : null;
                }

                // A property's value is its key's summary: its text on one line, whole.
                if (reader.NodeType == XmlNodeType.Text && property is not null && properties[^1].Summary is null && ExtractText.Value(reader.Value) is { } value)
                {
                    properties[^1] = properties[^1] with { Summary = value };
                }

                describing = false;

                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    open.RemoveAt(open.Count - 1);
                    Declared();
                    items?.Close();
                    runs.Close(open.Count);
                }

                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                var line = FileExtract.LineWithin(at.LineNumber, lines.Count);
                var element = reader.LocalName;
                var empty = reader.IsEmptyElement;
                items?.Open(reader, line);
                runs.Open(reader, element, open.Count, line);

                var conditional = !string.IsNullOrWhiteSpace(reader.GetAttribute("Condition"));

                if (open.Count == 1)
                {
                    grouped = conditional;
                }

                // A property a project's own PropertyGroup declares - one of the root Project's - is a key of the project's alone.
                if (!solution && open is ["Project", "PropertyGroup"])
                {
                    var place = DataPlace.Named(element);
                    var path = ExtractText.Whole(place.Written);
                    var key = new ExtractNode(ids.Next($"{id}#{path}"), CodeNodeKinds.Member, place.NodeName, path, line, line, ExtractText.Signature(path))
                    {
                        SubKind = CodeSubKinds.Key,
                        Scope = OwnProperties,
                        Parent = id,
                    };
                    properties.Add(key);
                    property = (key.Id, element, open.Count, grouped || conditional);
                }

                // The root element's line, as the project's header.
                signature ??= ExtractText.Signature(ExtractText.Flat(lines[line - 1]));
                describing = !solution && reader.LocalName == "Description" && !reader.IsEmptyElement;

                var named = (solution, element) switch
                {
                    (false, "ProjectReference") => reader.GetAttribute("Include"),
                    (true, "Project") => reader.GetAttribute("Path"),
                    _ => null,
                };

                foreach (var project in (named ?? string.Empty).Split(';').Select(ProjectName).OfType<string>())
                {
                    written.Add((new ExtractReference(id, CodeEdgeKinds.ProjectReference, project, line), null));
                }

                // Each attribute's value, read where the file writes it: MSBuild writes a property into an attribute as
                // often as into an element's text - read as the element it is written on is.
                var part = open.Count switch { 0 => null, 1 => element, _ => open[1] };

                for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
                {
                    if (Offset(index, text, at) is { } attribute && Value(text, attribute) is { } attributeValue)
                    {
                        Uses(attributeValue.Start, attributeValue.End, part);
                    }
                }

                reader.MoveToElement();

                if (!empty)
                {
                    open.Add(element);
                }
                else
                {
                    Declared();
                    items?.Close();
                    runs.Close(open.Count);
                }
            }
        }
        catch (XmlException ex)
        {
            // What follows the first fault is not read: the file is graphed as far as it parses, and its extract says where
            // it stopped, so a reference missing after it is never taken for one the project does not make.
            var stopped = XmlExtractor.Stopped(ex, lines, refusesDtd: false);
            dynamic.Add(new ExtractDynamic(FileExtract.LineWithin(ex.LineNumber, lines.Count), stopped.Why, stopped.Kind) { Unread = true });
        }

        // Each key the assembly's metadata gives by a name the file writes, in no scope: code reads it by its name.
        var metadata = new List<ExtractNode>();
        IReadOnlyList<ExtractRun>? programs = null;
        IReadOnlyList<string>? defaults = null;

        if (items is null)
        {
            files.Find([$"before.{name}.targets", $"after.{name}.targets"], AboveSolution);
        }
        else
        {
            items.End();
            files.Find([.. Beside, .. Named(name, items.Value("AssemblyName"))], AboveProject);

            var (keys, ran) = runs.End();

            foreach (var (key, line) in keys)
            {
                metadata.Add(new ExtractNode(ids.Next($"{id}#{key}"), CodeNodeKinds.Member, key, key, line, line, ExtractText.Signature(key))
                {
                    SubKind = CodeSubKinds.Key,
                    Parent = id,
                });
            }

            programs = ran.Count > 0 ? ran : null;
            defaults = runs.DefaultTargets();
        }

        var node = new ExtractNode(id, CodeNodeKinds.Project, name, input.Path, 1, Math.Max(lines.Count, 1), signature ?? name)
        {
            SubKind = solution ? CodeSubKinds.Solution : null,
            Summary = summary,
        };

        // Each use, in the order written: of the project's own property where it reads one - every declaration of the name
        // by its name in the project's scope, those before it alone by each - else of the key an XML file declares.
        var own = properties.GroupBy(key => key.Name, StringComparer.Ordinal).ToDictionary(named => named.Key, named => named.Count(), StringComparer.Ordinal);

        foreach (var (reference, reads) in written)
        {
            if (reference.Kind != CodeEdgeKinds.Uses)
            {
                references.Add(reference);
            }
            else if (!own.TryGetValue(reference.Name, out var count) || reads is { Count: 0 })
            {
                references.Add(reference with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Key, XmlKeys) });
            }
            else if (reads is null || reads.Count == count)
            {
                references.Add(reference with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Key, Language) });
            }
            else
            {
                references.AddRange(reads.Select(read => reference with { Qualifier = new ExtractQualifier(CodeQualifierKinds.Own, read) }));
            }
        }

        return new FileExtract([node, .. properties, .. metadata])
        {
            Scopes = properties.Count > 0 ? [new ExtractScope(OwnProperties, Open: false)] : [],
            References = references,
            Imports = files.Imports,
            Dynamic = dynamic,
            Items = files.Items,
            Runs = programs,
            DefaultTargets = defaults,
        };
    }

    /// <summary>
    /// What is looked for beside the project file <paramref name="name"/> by a name made of its own - its user's
    /// properties, and NuGet's files where one directory holds several projects, a space in their names an underscore -
    /// or of its assembly's, where that is told: the configuration of xUnit and of the testing platform.
    /// </summary>
    private static IEnumerable<string> Named(string name, string? assembly)
    {
        var project = name[..name.LastIndexOf('.')].Replace(' ', '_');

        yield return $"{name}.user";
        yield return $"packages.{project}.config";
        yield return $"packages.{project}.lock.json";

        foreach (var runner in assembly is null ? [] : RunnerConfiguration)
        {
            yield return $"{assembly}.{runner}";
        }
    }

    /// <summary>
    /// Whether the build takes a <c>None</c> or a <c>Content</c> item whose file is named <paramref name="name"/> for the
    /// configuration of the program, wherever it stands, as MSBuild's <c>FindAppConfigFile</c> does where no
    /// <c>AppConfig</c> is said: the name whatever its case, and never an item's <c>Link</c>.
    /// </summary>
    /// <param name="name">A file's name.</param>
    internal static bool IsProgramConfiguration(string name) => string.Equals(name, ProgramConfiguration[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether xUnit or the testing platform reads the file copied to <paramref name="place"/> beside the assembly: xUnit's
    /// configuration by its own name, or either's by the assembly's - <paramref name="assembly"/>, or any where that is not
    /// told (<see langword="null"/>), as in a file that projects import.
    /// </summary>
    /// <param name="place">Where the file is copied, from where the assembly is put.</param>
    /// <param name="assembly">The assembly's name; <see langword="null"/> where it is not told.</param>
    internal static bool IsRunnerConfiguration(string place, string? assembly)
        => place == XunitConfiguration
            || RunnerConfiguration.Any(runner => assembly is null
                ? place.Length > runner.Length + 1 && place.EndsWith($".{runner}", StringComparison.Ordinal) && !place.Contains('/', StringComparison.Ordinal)
                : place == $"{assembly}.{runner}");

    /// <summary>
    /// Where in <paramref name="text"/> the node the reader stands on is written - an attribute's name, a text's first
    /// character, a CDATA section's first after its opening - from the line and column the reader says, which count lines
    /// as the core does (<see cref="CodeFileText.Lines"/>); <see langword="null"/> where the reader says none.
    /// </summary>
    private static long? Offset(CodeLineIndex index, CodeText text, IXmlLineInfo at)
    {
        if (!at.HasLineInfo() || at.LineNumber < 1 || at.LineNumber > index.Count || at.LinePosition < 1)
        {
            return null;
        }

        var offset = index.StartOf(at.LineNumber) + at.LinePosition - 1;
        return offset <= text.Length ? offset : null;
    }

    /// <summary>Where <paramref name="ending"/> first stands in <paramref name="text"/> from <paramref name="start"/> on, or the text's end.</summary>
    private static long Until(CodeText text, long start, string ending)
        => text.IndexOf(ending, start) is var end and >= 0 ? end : text.Length;

    /// <summary>
    /// The written value of the attribute whose name begins at <paramref name="name"/>: what its quotes hold, past its
    /// <c>=</c>; <see langword="null"/> where the text there is no attribute so written.
    /// </summary>
    private static (long Start, long End)? Value(CodeText text, long name)
    {
        var equals = text.IndexOf('=', name);

        if (equals < 0)
        {
            return null;
        }

        var quote = equals + 1;

        while (quote < text.Length && char.IsWhiteSpace(text[quote]))
        {
            quote++;
        }

        if (quote >= text.Length || text[quote] is not ('"' or '\''))
        {
            return null;
        }

        var close = text.IndexOf(text[quote], quote + 1);
        return close < 0 ? null : (quote + 1, close);
    }

    /// <summary>A <c>$(Name)</c> as MSBuild writes it: a property's name, never a property expression's opening bracket.</summary>
    private static readonly Regex Used = LinearRegex.Compile(@"\$\([A-Za-z_][A-Za-z0-9_.\-]*\)");

    /// <summary>The file name of the project <paramref name="path"/> names, as its node is named; <see langword="null"/> where it names none, or names it by a wildcard.</summary>
    private static string? ProjectName(string path)
    {
        var name = CodeGraphIds.FileName(path.Trim().Replace('\\', '/'));

        return name.Length == 0 || name.Contains('*', StringComparison.Ordinal) || name.Contains('?', StringComparison.Ordinal) ? null : name;
    }
}
