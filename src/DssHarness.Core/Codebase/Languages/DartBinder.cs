using DssHarness.Core.FileSystem;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a file's reading and the analyzer's answer of it make together: each name the file writes that the analyzer binds linked to
/// what it is bound to and to nothing else, by the kind of what stands there; each it binds to nothing linked to nothing, and said
/// where Dart would look it up as it runs or where the file is in error. No name is looked for by its spelling.
/// </summary>
/// <param name="root">Where the tree stands.</param>
/// <param name="linked">The files the graph links.</param>
/// <param name="extractOf">The extract of a file of them, or of <paramref name="made"/>, as this bind reads it.</param>
/// <param name="made">The files the graph does not link that are bound too, whose declarations are named by ids of their own (<see cref="DartMade"/>).</param>
/// <param name="configOf">What the packages of a file of the tree were resolved to.</param>
/// <param name="isOwn">Whether a listed package is one of the tree's own (<see cref="DartPackages.IsOwn"/>).</param>
/// <param name="sdk">The folder of the SDK asked.</param>
/// <param name="fileSystem">Reads what stands outside the tree.</param>
/// <param name="paths">How paths compare where the tree stands.</param>
internal sealed class DartBinder(CodeGraphTreeRoot root, IReadOnlySet<string> linked, Func<string, FileExtract?> extractOf, DartMade made, Func<string, DartPackageConfig?> configOf, Func<DartListedPackage, bool> isOwn, string sdk, IFileSystem fileSystem, StringComparison paths)
{
    /// <summary>The analyzer's kinds of what a file's own code declares inside a body, or by an import, which the graph holds no node of.</summary>
    private static readonly HashSet<string> Within = new(StringComparer.Ordinal) { "LOCAL_VARIABLE", "PARAMETER", "TYPE_PARAMETER", "PREFIX", "LABEL", "LIBRARY", "COMPILATION_UNIT" };

    /// <summary>The packages whose <c>test</c>, <c>group</c> and the like declare a test that a runner lists.</summary>
    private static readonly HashSet<string> Frameworks = new(StringComparer.Ordinal) { "test", "test_api", "test_core", "flutter_test", "bloc_test", "golden_toolkit" };

    /// <summary>What code finds declarations by as it runs, by the outside id of each, with what it does.</summary>
    private static readonly Dictionary<string, string> Finders = new(StringComparer.Ordinal)
    {
        [CodeGraphOutside.Of("dart:mirrors", "currentMirrorSystem")] = "currentMirrorSystem of dart:mirrors, which looks into what is declared",
        [CodeGraphOutside.Of("dart:mirrors", "reflect")] = "reflect of dart:mirrors, which looks into what is declared",
        [CodeGraphOutside.Of("dart:mirrors", "reflectClass")] = "reflectClass of dart:mirrors, which looks into what is declared",
        [CodeGraphOutside.Of("dart:mirrors", "reflectType")] = "reflectType of dart:mirrors, which looks into what is declared",
        [CodeGraphOutside.Of("dart:isolate", "Isolate.spawnUri")] = "Isolate.spawnUri, which runs the program an address names",
    };

    /// <summary>Each call by a test framework's name that is bound to a function that is none of a framework's, of the files bound (<see cref="DartWrappers"/>).</summary>
    public List<DartWrapped> Wrapped { get; } = [];

    /// <summary>
    /// Each reference of the files bound that changes in place what its own type declares the writing half of alone, with that type and the reading half's
    /// name: which one it reads is told once every file's types are.
    /// </summary>
    public List<(string Path, ExtractReference Reference, string Type, string Member)> Halves { get; } = [];

    private readonly CodeGraphPlaces _places = new(root, made.Paths.Count == 0 ? linked : linked.Concat(made.Paths).ToHashSet(StringComparer.Ordinal), extractOf);

    /// <summary>Each file outside the graph that was asked, by its path: its declarations by where each stands, and what holds it.</summary>
    private readonly Dictionary<string, (string? Container, ILookup<int, ExtractNode> Nodes, IReadOnlyDictionary<QualifiedName, ExtractNode> ById)> _outside = new(StringComparer.Ordinal);

    /// <summary>A declaration a place names.</summary>
    /// <param name="Id">Its id, or its outside id.</param>
    /// <param name="Node">Its node, as its file was read.</param>
    /// <param name="Type">The id of the type it is declared in; null of one in none.</param>
    /// <param name="Holder">The node of that type.</param>
    private sealed record Declared(string Id, ExtractNode Node, string? Type, ExtractNode? Holder);

    /// <summary>
    /// Each place of <paramref name="read"/> that names something the analyzer bound to nothing and found no error at, of which its type
    /// tells whether Dart looks it up as it runs (<see cref="DartAnalyzer.DynamicAsync"/>): a member's name after a value, and an operator.
    /// </summary>
    /// <param name="read">The file as it was read.</param>
    /// <param name="answer">What the analyzer says of it.</param>
    public static IReadOnlyList<int> Loose(FileExtract read, DartAnswer answer)
    {
        var faults = answer.Faults.Select(fault => fault.At).ToHashSet();

        return [.. Work.Each(read.References)
            .Where(reference => reference is { At: not null, Kind: CodeEdgeKinds.Calls or CodeEdgeKinds.Uses } && !answer.Links.ContainsKey(reference.At.Value) && !faults.Contains(reference.At.Value)
                && (reference.Probe ? reference.Name.Length > 0 && reference.Name is not ("operator<" or "operator>" or "operator<<" or "operator>>" or "operator>=" or "operator<=") : reference.Qualifier?.Kind == CodeQualifierKinds.Value))
            .Select(reference => reference.At!.Value).Distinct()];
    }

    /// <summary><paramref name="read"/>, the file at <paramref name="path"/>, bound by <paramref name="answer"/>.</summary>
    /// <param name="path">The file, from the tree's root.</param>
    /// <param name="read">The file as it was read.</param>
    /// <param name="answer">What the analyzer says of it.</param>
    /// <param name="lines">How many lines it has; any number where the analyzer finds no error in it, which alone is said of a line.</param>
    /// <param name="loose">Each place of it that Dart looks up as it runs.</param>
    /// <param name="configuration">The function Flutter runs the file's tests through, by its id; null where the tree has none for it.</param>
    public FileExtract Bind(string path, FileExtract read, DartAnswer answer, int lines, IReadOnlySet<int> loose, string? configuration)
    {
        var nodes = read.Nodes.ToDictionary(node => node.Id);
        var changed = new Dictionary<QualifiedName, ExtractNode>();
        var references = new List<ExtractReference>();
        var edges = new List<ExtractEdge>();
        var marks = read.Dynamic.Where(mark => !CodeGraphResolverMarks.IsOne(mark.Kind)).ToList();
        var marked = new HashSet<(int, string, QualifiedName?)>();

        // Each constructor whose own code says which of its base's it runs.
        var chained = new HashSet<QualifiedName>();

        foreach (var reference in read.References)
        {
            Work.Step();

            if (reference.At is not { } at)
            {
                // What the reading itself says, and no name of the code does: a test and what declares it, a file and Flutter's configuration.
                var target = reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } own } ? own.Whole() : reference.Qualifier?.Kind == CodeQualifierKinds.Fixture ? configuration : null;

                if (target is not null)
                {
                    references.Add(reference with { Targets = [target], Qualifier = null, Probe = false });
                }

                continue;
            }

            if (!answer.Links.TryGetValue(at, out var targets))
            {
                if (loose.Contains(at))
                {
                    Mark(reference, reference.Probe ? $"{Shown(reference.Name)} on a value of the type dynamic, which Dart looks up as it runs" : $"{reference.Name} of a value of the type dynamic, which Dart looks up as it runs", DartReading.DynamicValue);
                }

                continue;
            }

            foreach (var target in targets)
            {
                One(reference, at, target);
            }
        }

        // A file that is not there is linked to where it would be: that a generator writes it is said all the same.
        foreach (var fault in answer.Faults.Where(fault => !answer.Links.ContainsKey(fault.At) || fault.Said.StartsWith(DartAnalyzer.NotGenerated, StringComparison.Ordinal)).OrderBy(fault => fault.At))
        {
            // One of what is missing at the end - a bracket that never closes - is said past the last line, which is where it is missing.
            Mark(null, fault.Said, CodeGraphResolverMarks.InError, FileExtract.LineWithin(fault.Line, lines));
        }

        foreach (var overriding in answer.Overrides)
        {
            Overriding(overriding);
        }

        Implied();
        Tests();

        return read with
        {
            Bound = true,
            Nodes = changed.Count == 0 ? read.Nodes : [.. read.Nodes.Select(node => changed.GetValueOrDefault(node.Id, node))],
            References = references,
            Edges = edges.Count == 0 ? null : [.. edges.Distinct()],
            Dynamic = marks,
        };

        void One(ExtractReference reference, int at, DartTarget target)
        {
            // What declares a thing is no reference to it.
            if (target.Place.At == at && _places.PathOf(target.Place.File) == path)
            {
                return;
            }

            if (Of(target) is not { } declared)
            {
                Unheld(reference, target);

                if (reference is { Kind: CodeEdgeKinds.Calls, Probe: false } && target.Kind is "LOCAL_VARIABLE" or "PARAMETER")
                {
                    Followed(reference);
                }

                return;
            }

            // Changed in place, it is read there too: by the getter, or the operator, its type declares beside the one the analyzer names.
            if (reference is { Probe: true, Kind: CodeEdgeKinds.Uses })
            {
                if (!declared.Node.Name.EndsWith('='))
                {
                    return;
                }

                if (Beside(target, declared) is { } getter)
                {
                    Add(reference, CodeEdgeKinds.Uses, getter.Id);
                }
                else if (declared.Type is { } type && !CodeGraphOutside.Is(type))
                {
                    Halves.Add((path, Stripped(reference), type, declared.Node.Name[..^1]));
                }
                else
                {
                    marks.Add(Unread(reference));
                }

                return;
            }

            if (reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements or CodeEdgeKinds.MixesIn)
            {
                Add(reference, reference.Kind, declared.Id);
                return;
            }

            var chains = reference.Qualifier?.Kind is CodeQualifierKinds.Base or CodeQualifierKinds.This;

            if (declared.Node.SubKind == CodeSubKinds.Constructor)
            {
                if (chains || reference.Name == DartReading.Unnamed)
                {
                    if (reference.Qualifier?.Kind == CodeQualifierKinds.Base)
                    {
                        chained.Add(reference.From);
                    }

                    Add(reference, CodeEdgeKinds.Calls, declared.Id, declared.Id);
                }
                else
                {
                    Add(reference, CodeEdgeKinds.Instantiates, declared.Type ?? declared.Id, declared.Id);

                    // A value of the type is made, and this constructor of it is what runs: a factory's is another type's.
                    if (declared.Type is not null && !CodeGraphOutside.Is(declared.Id))
                    {
                        Add(reference, CodeEdgeKinds.Calls, declared.Id, declared.Id);
                    }
                }

                return;
            }

            // The analyzer names the enum itself for its values, which no code writes.
            if (declared.Node.SubKind == "enum" && reference is { Name: DartReading.Listed, Kind: CodeEdgeKinds.Uses or CodeEdgeKinds.Calls } && !CodeGraphOutside.Is(declared.Id))
            {
                Add(reference, CodeEdgeKinds.Uses, $"{declared.Id}.{DartReading.Listed}");
                return;
            }

            if (declared.Node.Kind == CodeNodeKinds.Type)
            {
                // A value of an enumeration runs a constructor its type writes none of; super() the one its base writes none of.
                if (reference.Name == DartReading.Unnamed && reference.Qualifier is null && nodes[reference.From].At == at)
                {
                    return;
                }

                if (reference.Kind == CodeEdgeKinds.Calls && chains)
                {
                    chained.Add(reference.From);
                    Add(reference, CodeEdgeKinds.Calls, declared.Id, declared.Id);
                }
                else if ((reference.Kind == CodeEdgeKinds.Calls && declared.Node.SubKind is "class" or "mixin" or "enum") || reference.Name == DartReading.Unnamed)
                {
                    Add(reference, CodeEdgeKinds.Instantiates, declared.Id, declared.Id);
                }
                else
                {
                    references.Add(Stripped(reference) with { Kind = CodeEdgeKinds.References, Targets = [declared.Id], MakesNone = true, Arity = null });
                }

                return;
            }

            if (Finders.TryGetValue(declared.Id, out var finds))
            {
                Mark(reference, finds, DartReading.Reflection);
            }

            var runs = declared.Node.SubKind is "function" or "method" or "operator" or CodeSubKinds.Fixture;
            Add(reference, reference.Kind == CodeEdgeKinds.Calls && runs ? CodeEdgeKinds.Calls : CodeEdgeKinds.Uses, declared.Id);

            if (reference is { Kind: CodeEdgeKinds.Calls, Probe: false } && !runs)
            {
                Followed(reference);
            }
        }

        void Add(ExtractReference reference, string kind, string target, string? constructor = null)
            => references.Add(Stripped(reference) with { Kind = kind, Targets = [target], Constructor = constructor is null ? null : [constructor], Arity = kind == CodeEdgeKinds.Uses ? null : reference.Arity });

        static ExtractReference Stripped(ExtractReference reference) => reference with { Qualifier = null, Probe = false };

        // Where a function a value holds goes is not followed, and neither is the call method of a value called as one.
        void Followed(ExtractReference reference) => Mark(reference, $"a call through the value {reference.Name}: which function it holds, or the call its type declares, is not followed", DartReading.FunctionValue);

        void Unheld(ExtractReference reference, DartTarget target)
        {
            if (Within.Contains(target.Kind) || root.PathOf(target.Place.File) is not { } held)
            {
                return;
            }

            if (!linked.Contains(held) && !made.Paths.Contains(held))
            {
                if (Outside(target.Place.File).Container is not null)
                {
                    return;
                }

                Mark(reference, $"{reference.Name} names what '{held}' declares, which the graph does not link: a file a generator writes and git ignores, or one kept out", CodeGraphResolverMarks.Unplaced);
            }
            else if (extractOf(held) is not { } extract || !extract.Nodes.Any(node => node.Kind == CodeNodeKinds.Member && node.Start <= target.Line && target.Line <= node.End))
            {
                // One inside a member is a local function, whose code is that member's.
                Mark(reference, $"{reference.Name} names a declaration of '{held}' that its reading passed over, on line {target.Line}", CodeGraphResolverMarks.Unplaced);
            }
        }

        void Mark(ExtractReference? reference, string why, string kind, int? line = null)
        {
            var on = line ?? reference!.Line;

            if (marked.Add((on, why, reference?.From)))
            {
                marks.Add(new ExtractDynamic(on, why, kind) { Node = reference?.From });
            }
        }

        void Overriding(DartOverride overriding)
        {
            if (_places.NodesAt(new CodePlace(Path.Combine(root.Directory, path), overriding.At)).FirstOrDefault(node => node.Kind == CodeNodeKinds.Member && node.SubKind != CodeSubKinds.Constructor) is not { } member)
            {
                return;
            }

            var outside = false;

            if (overriding.Super is { } super && Of(super) is { } overridden)
            {
                outside |= CodeGraphOutside.Is(overridden.Id);

                if (CodeGraphGeneratedMember.Is(overridden.Id))
                {
                    edges.Add(DartMade.Answers(overridden.Id, made.IdOf(path, member), member.Start));
                }

                references.Add(new ExtractReference(member.Id, CodeEdgeKinds.Overrides, member.Name, member.Start) { At = overriding.At, Targets = [overridden.Id] });
            }

            foreach (var answered in overriding.Interfaces.Select(Of).OfType<Declared>())
            {
                if (CodeGraphOutside.Is(answered.Id))
                {
                    outside = true;
                    references.Add(new ExtractReference(member.Id, CodeEdgeKinds.Overrides, member.Name, member.Start) { At = overriding.At, Targets = [answered.Id] });
                }
                else
                {
                    edges.Add(DartMade.Answers(answered.Id, made.IdOf(path, member), member.Start));
                }
            }

            // Code outside the repository calls it on whatever value of its type it is given: a widget's build, a value's toString.
            if (outside && !member.WithHolder)
            {
                changed[member.Id] = changed.GetValueOrDefault(member.Id, member) with { WithHolder = true };
            }
        }

        // Dart runs the unnamed constructor of what a class extends where the class's own names none, and where it writes none.
        void Implied()
        {
            var bases = references.Where(reference => reference.Kind == CodeEdgeKinds.Inherits).ToLookup(reference => reference.From);
            var constructors = read.Nodes.Where(node => node is { SubKind: CodeSubKinds.Constructor, Parent: not null }).ToLookup(node => node.Parent!);

            foreach (var type in read.Nodes.Where(node => node is { Kind: CodeNodeKinds.Type, SubKind: "class" }))
            {
                Work.Step();

                if (bases[type.Id].SelectMany(reference => reference.Targets ?? []).FirstOrDefault() is not { } extended || CodeGraphOutside.Is(extended) || Unnamed(extended) is not { } run)
                {
                    continue;
                }

                var own = constructors[type.Id].ToList();

                foreach (var from in own.Count == 0 ? [type] : own.Where(constructor => !chained.Contains(constructor.Id) && !constructor.Modifiers.Any(modifier => modifier is "factory" or "redirecting")))
                {
                    references.Add(new ExtractReference(from.Id, CodeEdgeKinds.Calls, DartReading.Unnamed, from.Start) { Targets = [run], Constructor = [run], Implied = true });
                }
            }
        }

        string? Unnamed(string type)
            => answerOf.GetValueOrDefault(type) is { } file && extractOf(file)?.Nodes.FirstOrDefault(node => node.SubKind == CodeSubKinds.Constructor && node.Name == DartReading.Unnamed && node.Parent is { } holder && made.IdOf(file, holder) == type) is { } constructor ? made.IdOf(file, constructor) : null;

        // A call by a test framework's name that the analyzer binds to another's function declares what that function makes.
        void Tests()
        {
            foreach (var node in read.Nodes.Where(node => node is { Test: true, SubKind: "test" or "testGroup", At: not null }))
            {
                Work.Step();

                if (answer.Links.TryGetValue(node.At!.Value, out var targets) && !targets.Any(target => IsFrameworks(target.Place.File)))
                {
                    var own = targets.Select(target => (File: _places.PathOf(target.Place.File), Declared: Of(target))).FirstOrDefault(one => one is { File: { } file, Declared: not null } && linked.Contains(file));
                    Wrapped.Add(new DartWrapped(path, node.Id, node.SubKind!, own.File, own.Declared?.Id));
                }
            }
        }
    }

    /// <summary>What says of <paramref name="reference"/>, which changes a member in place, that what it reads there is not told.</summary>
    internal static ExtractDynamic Unread(ExtractReference reference)
        => new(reference.Line, $"{Shown(reference.Name)} is read there too, as it is changed in place, and what reads it is not told: its type declares the writing half alone", CodeGraphResolverMarks.Unplaced) { Node = reference.From };

    /// <summary>Whether <paramref name="file"/> is of a library of a test framework's package, wherever that stands: a repository may hold the framework itself.</summary>
    private bool IsFrameworks(string file) => PackageOf(file) is { } package && Frameworks.Contains(package.Name) && Below(file, package.Library) is not null;

    /// <summary>The file each type of the tree a place named is declared in, by the type's id.</summary>
    private readonly Dictionary<string, string> answerOf = new(StringComparer.Ordinal);

    /// <summary>The declaration at <paramref name="target"/>, of the graph or outside it; null where none the graph can name stands there.</summary>
    private Declared? Of(DartTarget target)
    {
        if (Within.Contains(target.Kind) && target.Kind != "PARAMETER")
        {
            return null;
        }

        if (_places.PathOf(target.Place.File) is { } path)
        {
            if (Chosen(_places.NodesAt(target.Place), target.Kind) is not { } node)
            {
                return null;
            }

            var id = made.IdOf(path, node);

            if (node.Kind == CodeNodeKinds.Type)
            {
                answerOf[id] = path;
            }

            return new(id, node, node.Parent is { } holder ? made.IdOf(path, holder) : null, null);
        }

        var (container, nodes, byId) = Outside(target.Place.File);

        // A file of the tree the graph does not link is not named by an outside id, but an SDK's or a cache's that stands in it.
        if (container is null)
        {
            return null;
        }

        return Chosen([.. nodes[target.Place.At]], target.Kind) is { } outside ? new(IdOf(outside), outside, outside.Parent is { } parent ? IdOf(byId[parent]) : null, outside.Parent is { } held ? byId[held] : null) : null;

        string IdOf(ExtractNode node)
        {
            var names = new Stack<string>([node.Name]);

            for (var parent = node.Parent; parent is not null; parent = byId[parent].Parent)
            {
                names.Push(byId[parent].Name);
            }

            return CodeGraphOutside.Of(container, string.Join('.', names));
        }
    }

    /// <summary>The one of <paramref name="nodes"/>, which stand at one place, the analyzer means by <paramref name="kind"/>: an extension type and its constructor share a name.</summary>
    private static ExtractNode? Chosen(IReadOnlyList<ExtractNode> nodes, string kind)
        => nodes.Count < 2 ? nodes.FirstOrDefault() : nodes.FirstOrDefault(node => node.SubKind == CodeSubKinds.Constructor == (kind == "CONSTRUCTOR")) ?? nodes[0];

    /// <summary>The getter, or the index's reading operator, declared beside <paramref name="written"/>, the setter or the writing one at <paramref name="target"/>; null where its type declares none.</summary>
    private Declared? Beside(DartTarget target, Declared written)
    {
        var name = written.Node.Name[..^1];

        if (_places.PathOf(target.Place.File) is { } path)
        {
            return extractOf(path)?.Nodes.FirstOrDefault(node => node.Name == name && Equals(node.Parent, written.Node.Parent)) is { } getter ? new(made.IdOf(path, getter), getter, written.Type, null) : null;
        }

        return Outside(target.Place.File).ById.Values.FirstOrDefault(node => node.Name == name && Equals(node.Parent, written.Node.Parent)) is { } outside ? written with { Id = written.Id[..^1], Node = outside } : null;
    }

    /// <summary>What the file <paramref name="file"/> outside the tree declares, read once a bind, and the library or package it is of; null of a file of the tree that is of neither.</summary>
    private (string? Container, ILookup<int, ExtractNode> Nodes, IReadOnlyDictionary<QualifiedName, ExtractNode> ById) Outside(string file)
    {
        if (_outside.TryGetValue(file, out var held))
        {
            return held;
        }

        IReadOnlyList<ExtractNode> nodes = [];
        var container = ContainerOf(file);

        if (container is null)
        {
            return _outside[file] = (null, nodes.ToLookup(node => 0), new Dictionary<QualifiedName, ExtractNode>());
        }

        try
        {
            using var reading = new StreamReader(fileSystem.OpenRead(file));
            nodes = new DartReading(DartExtractor.Name, "outside.dart", CodeText.Of(reading.ReadToEnd())).Read().Nodes;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // What the analyzer read and is gone now names nothing.
        }

        return _outside[file] = (container, nodes.Where(node => node.At is not null).ToLookup(node => node.At!.Value), nodes.ToDictionary(node => node.Id));
    }

    /// <summary>What declares what stands in <paramref name="file"/>, as Dart's own addresses name it: <c>dart:core</c>, <c>package:path</c>; null of a file of the tree that no such package holds.</summary>
    private string? ContainerOf(string file)
    {
        if (Below(file, Path.Combine(sdk, "lib")) is { } library)
        {
            return $"dart:{library.Split('/')[0]}";
        }

        var package = PackageOf(file);

        if (root.PathOf(file) is not null && (package is null || isOwn(package)))
        {
            return null;
        }

        return package is null ? $"file:{Path.GetFileName(file)}" : package.Name == "sky_engine" && Below(file, package.Library) is { } engine ? $"dart:{engine.Split('/')[0]}" : $"{DartPackageFile.Scheme}{package.Name}";
    }

    /// <summary>The package that holds <paramref name="file"/>, the nearest above it: those of any file asked would name it alike, so those of the first that lists it do. Each folder is asked once.</summary>
    private DartListedPackage? PackageOf(string file)
    {
        var asked = new List<string>();
        DartListedPackage? package = null;

        for (var folder = Path.GetDirectoryName(file); folder is not null && !_holding.TryGetValue(folder, out package); folder = Path.GetDirectoryName(folder))
        {
            Work.Step();
            asked.Add(folder);
        }

        foreach (var folder in asked)
        {
            _holding[folder] = package;
        }

        return package;
    }

    /// <summary>The path of <paramref name="of"/> below <paramref name="folder"/>, with forward separators; null where it is not below it.</summary>
    private string? Below(string of, string folder)
        => Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar is var under && of.StartsWith(under, paths) ? CodeGraphIds.Slashed(of[under.Length..]) : null;

    /// <summary>The package each folder is in, by the folder: at first its own of each package the packages of the files linked were resolved to, and of each folder asked since.</summary>
    private readonly Dictionary<string, DartListedPackage?> _holding = linked.Select(configOf).OfType<DartPackageConfig>().Distinct().SelectMany(config => config.Packages.Values)
        .DistinctBy(package => Path.TrimEndingDirectorySeparator(package.Folder), StringComparer.FromComparison(paths))
        .ToDictionary(package => Path.TrimEndingDirectorySeparator(package.Folder), DartListedPackage? (package) => package, StringComparer.FromComparison(paths));

    /// <summary>An operator as code writes it, of the name it is declared by.</summary>
    private static string Shown(string name) => name.StartsWith("operator", StringComparison.Ordinal) ? $"the operator {name["operator".Length..]}" : name;
}
