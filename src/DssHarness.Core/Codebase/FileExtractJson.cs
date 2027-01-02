using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Codebase;

/// <summary>
/// Reads and writes an extract as its records keep it - a stored extract, and the contract kit's - so no record grows
/// with the square of how deep a file nests: each node by its place, and each name of a node - its id, its qualified name,
/// its signature, its scope and the scope it is seen in - written against its parent's names (<see cref="StoredName"/>), the
/// node it is declared inside by that node's place; each node a reference is made from, a literal is held by, a node of its
/// own file names (<see cref="CodeQualifierKinds.Own"/>), a path its code makes is made by, a node's names are written
/// onto and whose code binds a value's members as C# does (<see cref="FileExtract.NodesByValue"/>), by its place; each
/// group a test is in, and each tag one carries, once, by its own name and the place of the one before it; and each
/// scope's parent by its place where the extract declares it, its name written against that one's. Each
/// text and each list of texts is written once, a text or a list met again as its place (<see cref="StoredTexts"/>), so no record
/// grows with what it repeats either.
/// Read back, every field that names a node is that node's own id, and a scope that is its parent's qualified name is
/// that very name, so the extract held is the one written and holds each name once.
/// </summary>
internal sealed class FileExtractJson : JsonConverter<FileExtract>
{
    /// <summary>The names of a node, each a field another may be written against, in the order they are tried.</summary>
    private static readonly string[] Names = ["id", "qualified", "signature", "scope"];

    /// <inheritdoc/>
    public override FileExtract Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // One table per record, open for the record's reading: each text and each list of texts of it is read through it.
        using var table = StoredTexts.Open(options);

        return (JsonSerializer.Deserialize<StoredExtract>(ref reader, table.Options) ?? throw new JsonException("an extract is null")).Extract();
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, FileExtract value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);

        // One table per record, open for the record's writing: each text and each list of texts of it is written through it.
        using var table = StoredTexts.Open(options);
        JsonSerializer.Serialize(writer, StoredExtract.Of(value), table.Options);
    }

    /// <summary>The name of <paramref name="node"/> the field <paramref name="field"/> holds.</summary>
    private static string? NameOf(ExtractNode node, string field) => field switch
    {
        "id" => node.Id.Whole(),
        "qualified" => node.Qualified.Whole(),
        "signature" => node.Signature,
        "scope" => node.Scope?.Whole(),
        _ => throw new JsonException($"a name is written against the field '{field}', which is none of {string.Join(", ", Names)}"),
    };

    /// <summary>
    /// The name of <paramref name="node"/> the field <paramref name="field"/> holds, as a name (<see cref="QualifiedName"/>)
    /// where the field holds one and as its whole text where it holds text: what a name read back is made against.
    /// </summary>
    private static QualifiedName Base(ExtractNode node, string field) => field switch
    {
        "id" => node.Id,
        "qualified" => node.Qualified,
        "signature" => QualifiedName.Of(node.Signature),
        "scope" => node.Scope ?? throw new JsonException($"a name is written against the field '{field}', which the node it is written against holds none of"),
        _ => throw new JsonException($"a name is written against the field '{field}', which is none of {string.Join(", ", Names)}"),
    };

    /// <summary>The names of <paramref name="parent"/> a name of <paramref name="field"/> is tried against: that field's first.</summary>
    private static (string Field, string? Name)[] BasesOf(ExtractNode parent, string field)
    {
        var bases = new (string Field, string? Name)[Names.Length];
        bases[0] = (field, NameOf(parent, field));

        for (int at = 0, next = 1; at < Names.Length; at++)
        {
            if (Names[at] != field)
            {
                bases[next++] = (Names[at], NameOf(parent, Names[at]));
            }
        }

        return bases;
    }

    /// <summary>An extract as its record holds it.</summary>
    /// <param name="Nodes">Its nodes, each by its place.</param>
    private sealed record StoredExtract(IReadOnlyList<StoredNode> Nodes)
    {
        public IReadOnlyList<StoredScope> Scopes { get; init; } = [];

        public IReadOnlyList<ExtractImport> Imports { get; init; } = [];

        public IReadOnlyList<ExtractAddressRoot> AddressRoots { get; init; } = [];

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtractPathMappings? PathMappings { get; init; }

        public IReadOnlyList<StoredReference> References { get; init; } = [];

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<StoredWay>? Ways { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Bound { get; init; }

        public IReadOnlyList<ExtractEdge>? Edges { get; init; }

        public ExtractPrograms? Programs { get; init; }

        public string? Generated { get; init; }

        public IReadOnlyList<StoredDynamic> Dynamic { get; init; } = [];

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public StoredBuilt? Built { get; init; }

        public IReadOnlyList<StoredLiteral>? Literals { get; init; }

        public IReadOnlyList<StoredPath>? Paths { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<StoredBuiltInCall>? BuiltInCalls { get; init; }

        public IReadOnlyList<ExtractItem>? Items { get; init; }

        public ExtractCode? Code { get; init; }

        public IReadOnlyList<string>? Generates { get; init; }

        public IReadOnlyList<ExtractAnalyzer>? Analyzers { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool SaysOfCode { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool TakesUnseenCode { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ProjectsUnseen { get; init; }

        public string? Unread { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtractLack? Lack { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtractShape? Shape { get; init; }

        public IReadOnlyList<StoredListed>? Groups { get; init; }

        public IReadOnlyList<StoredListed>? Tags { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<string>? Published { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool BoundWithin { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool KindsApart { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool WrittenWhole { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ByDeclaration { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<ExtractChange>? Changes { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<ExtractUnless>? Unless { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<string>? Globals { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<string>? LeftOut { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool InstancesByValue { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<int>? NodesByValue { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool FolderUnit { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool TestsBelow { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtractSettings? Gives { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool PublishesTaken { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<string>? LayoutRoots { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<string>? ProjectsAt { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<string>? Sees { get; init; }

        public IReadOnlyList<ExtractBuild>? Builds { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtractSurface? Surface { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<ExtractRoot>? LoadRoots { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<ExtractDirectoryFiles>? DirectoryFiles { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<ExtractExport>? OwnNames { get; init; }

        /// <summary><paramref name="extract"/> as its record holds it.</summary>
        /// <exception cref="JsonException">A field names a node, or a scope, the extract holds none of: no sound extract does, and none is kept otherwise.</exception>
        public static StoredExtract Of(FileExtract extract)
        {
            var nodes = extract.Nodes ?? [];
            var places = new Dictionary<QualifiedName, int>();

            for (var at = 0; at < nodes.Count; at++)
            {
                places.TryAdd((nodes[at] ?? throw new JsonException("an extract holds a node that is null")).Id, at);
            }

            int Place(QualifiedName id, string why) => places.TryGetValue(id, out var at) ? at : throw new JsonException($"{why} '{id.Whole()}', which the extract holds no node of");

            var (groups, groupPlaces) = Placed(extract.GroupsOfTests());
            var (tags, tagPlaces) = Placed(extract.TagsOfTests());
            var stored = new StoredNode[nodes.Count];

            // What a name of each field of a node declared inside each is tried against, made once however many are: each is a text of the whole name.
            var bases = new (string Field, string? Name)[nodes.Count * Names.Length][];
            (string Field, string? Name)[] Bases(int under, string field) => bases[(under * Names.Length) + Array.IndexOf(Names, field)] ??= BasesOf(nodes[under], field);

            for (var at = 0; at < nodes.Count; at++)
            {
                var node = nodes[at];
                var parent = node.Parent is { } held ? Place(held, $"its node '{node.Id}' is declared inside") : (int?)null;

                // The whole name's text is made here, against the bases, and never kept by the extract that holds the
                // name: what the record writes is the part the name adds to a base it begins with.
                StoredName Name(string field, QualifiedName name) => parent is { } under ? StoredName.Against(name.Whole(), Bases(under, field)) : new StoredName(name.Whole());
                StoredName Text(string field, string name) => parent is { } under ? StoredName.Against(name, Bases(under, field)) : new StoredName(name);

                // A header held as a type and an own part is written so: the type once in the record's table (<see cref="StoredTexts"/>), the part the declarator's own.
                var shared = node.Signed is { Head: { } head } ? head : null;

                stored[at] = new StoredNode(Name("id", node.Id), node.Kind, node.Name, Name("qualified", node.Qualified), node.Start, node.End, Text("signature", shared is null ? node.Signature : node.Signed!.Own))
                {
                    SignatureHead = shared,
                    SubKind = node.SubKind,
                    Scope = node.Scope is { } scope ? Name("scope", scope) : null,
                    Parent = parent,
                    BodyStart = node.BodyStart,
                    Summary = node.Summary,
                    Modifiers = node.Modifiers,
                    MinArity = node.MinArity,
                    MaxArity = node.MaxArity,
                    At = node.At,
                    Prototype = node.Prototype,
                    Test = node.Test,
                    TestByType = node.TestByType,
                    TestByMacro = node.TestByMacro,
                    Only = node.Only,
                    Skips = node.Skips,
                    AtLoad = node.AtLoad,
                    OnWay = node.OnWay,
                    TestBase = node.TestBase,
                    Listed = node.Listed is { } listed
                        ? new StoredTest(listed.Frameworks)
                        {
                            Group = listed.Groups is CodeTestNames<string?> group ? groupPlaces[group] : null,
                            Name = listed.Name,
                            Title = listed.Title,
                            Cases = listed.Cases,
                            ByType = listed.ByType,
                            BuiltOn = listed.BuiltOn,
                            Tag = listed.Tags is CodeTestNames<string> tag ? tagPlaces[tag] : null,
                        }
                        : null,
                    RunsNone = node.RunsNone,
                    WithHolder = node.WithHolder,
                    Unwritten = node.Unwritten,
                    CountsOn = node.CountsOn,
                    TitledByCaller = node.TitledByCaller,
                    MadeBy = node.MadeBy,
                    Initialized = node.Initialized,
                    InitializedBy = node.InitializedBy,
                    WithProject = node.WithProject,
                    Anonymous = node.Anonymous,
                    Top = node.Top,
                    Textual = node.Textual,
                    Entry = node.Entry,
                    Part = node.Part,
                    MembersByReceiver = node.MembersByReceiver,
                    ValueType = node.ValueType,
                    Returns = node.Returns,
                    ByReference = node.ByReference,
                    ByReferenceFrom = node.ByReferenceFrom,
                    Rebinds = node.Rebinds,
                    Extends = node.Extends,
                    Joined = node.Joined,
                    SeenIn = node.SeenIn is { } seenIn ? Name("scope", seenIn) : null,
                    Exports = node.Exports,
                    SuffixOf = node.SuffixOf is { } onto ? [.. onto.Select(id => Place(id, $"its node '{node.Id}' stands for names written onto"))] : null,
                    Selectors = node.Selectors,
                    Templates = node.Templates,
                    Digest = node.Digest,
                };
            }

            var scopes = extract.Scopes ?? [];
            var scopePlaces = new Dictionary<QualifiedName, int>();

            for (var at = 0; at < scopes.Count; at++)
            {
                scopePlaces.TryAdd((scopes[at] ?? throw new JsonException("an extract holds a scope that is null")).Name, at);
            }

            return new StoredExtract(stored)
            {
                // A scope's parent may be a scope of its own in turn - a Dart library and its part's - so one is written
                // against its parent's place only where the two can never be written against each other.
                Scopes = [.. scopes.Select((scope, at) => scope.Parent is { } parent && scopePlaces.TryGetValue(parent, out var under) && StoredName.Precedes(scopes[under].Name.Whole(), under, scope.Name.Whole(), at)
                    ? new StoredScope(StoredName.Against(scope.Name.Whole(), [("name", scopes[under].Name.Whole())]), scope.Open) { ParentAt = under }
                    : new StoredScope(new StoredName(scope.Name.Whole()), scope.Open) { Parent = scope.Parent?.Whole() })],
                Imports = extract.Imports,
                AddressRoots = extract.AddressRoots,
                PathMappings = extract.PathMappings,
                References = [.. (extract.References ?? []).Select(reference => new StoredReference(Place(reference.From, $"a reference to '{reference.Name}' is made from"), reference.Kind, reference.Name, reference.Line)
                {
                    Arity = reference.Arity,
                    At = reference.At,
                    Probe = reference.Probe,
                    Around = reference.Around,
                    Gives = reference.Gives,
                    Way = reference.Way,
                    Generator = reference.Generator,
                    Qualifier = reference.Qualifier is not { } qualifier ? null
                        : qualifier is { Kind: CodeQualifierKinds.Own, Name: { } own } ? new StoredQualifier(qualifier.Kind) { Node = Place(own, $"a reference to '{reference.Name}' names the node") }
                        : StoredQualifier.Of(qualifier),
                    Targets = reference.Targets,
                    Perhaps = reference.Perhaps,
                    Constructor = reference.Constructor,
                    MakesNone = reference.MakesNone,
                    Implied = reference.Implied,
                })],
                Ways = extract.Ways is { } ways ? [.. ways.Select(way => new StoredWay { To = way.To, Variables = way.Variables is { } variables ? [.. variables.Select(variable => Place(variable, "a way comes to"))] : null })] : null,
                Bound = extract.Bound,
                Edges = extract.Edges,
                Programs = extract.Programs,
                Generated = extract.Generated,
                Dynamic = [.. extract.Dynamic.Select(mark => StoredDynamic.Of(mark, mark.Node is { } node ? Place(node, string.Create(CultureInfo.InvariantCulture, $"its mark at line {mark.Line} stands in")) : null))],
                Built = extract.Built is { } built ? new StoredBuilt(built.Language, built.Reaches, built.Files) { Lack = built.Lack, Dynamic = built.Dynamic is { } marks ? [.. marks.Select(mark => StoredDynamic.Of(mark, null) with { Generated = mark.Node?.Whole() })] : null, Edges = built.Edges, Types = built.Types, References = built.References, Elsewhere = built.Elsewhere } : null,
                Literals = extract.Literals is { } literals
                    ? [.. literals.Select(literal => new StoredLiteral(literal.Value, [.. literal.Places.Select(place => new StoredPlace(place.Line) { Joined = place.Joined, Node = place.Node is { } node ? Place(node, $"its literal '{literal.Value}' is held by") : null, Binds = place.Binds })]))]
                    : null,
                BuiltInCalls = extract.BuiltInCalls is { } calls ? [.. calls.Select(call => new StoredBuiltInCall(call.Name, call.Line) { Node = call.Node is { } node ? Place(node, $"a call of '{call.Name}' is made by") : null })] : null,
                Paths = extract.Paths is { } paths
                    ? [.. paths.Select(path => new StoredPath(path.Names, path.Line)
                    {
                        Node = path.Node is { } node ? Place(node, $"the path '{path.Names}' its code makes is made by") : null,
                        Beside = path.Beside,
                        Open = path.Open,
                        Within = path.Within,
                        Binds = path.Binds,
                    })]
                    : null,
                Items = extract.Items,
                Code = extract.Code,
                Generates = extract.Generates,
                Analyzers = extract.Analyzers,
                SaysOfCode = extract.SaysOfCode,
                TakesUnseenCode = extract.TakesUnseenCode,
                ProjectsUnseen = extract.ProjectsUnseen,
                Unread = extract.Unread,
                Lack = extract.Lack,
                Shape = extract.Shape,
                Groups = groups.Count > 0 ? groups : null,
                Tags = tags.Count > 0 ? tags : null,
                Published = extract.Published,
                BoundWithin = extract.BoundWithin,
                KindsApart = extract.KindsApart,
                WrittenWhole = extract.WrittenWhole,
                ByDeclaration = extract.ByDeclaration,
                Changes = extract.Changes,
                Unless = extract.Unless,
                Globals = extract.Globals,
                LeftOut = extract.LeftOut,
                InstancesByValue = extract.InstancesByValue,
                NodesByValue = extract.NodesByValue is { } byValue ? [.. byValue.Select(id => Place(id, "it says the code binds a value's members as C# does of")).Order()] : null,
                FolderUnit = extract.FolderUnit,
                TestsBelow = extract.TestsBelow,
                Gives = extract.Gives,
                PublishesTaken = extract.PublishesTaken,
                LayoutRoots = extract.LayoutRoots,
                ProjectsAt = extract.ProjectsAt,
                Sees = extract.Sees,
                Builds = extract.Builds,
                Surface = extract.Surface,
                LoadRoots = extract.LoadRoots,
                DirectoryFiles = extract.DirectoryFiles,
                OwnNames = extract.OwnNames,
            };

            // Each of the names a test is listed by as the record holds it, and its place there, which is after what is before it.
            static (List<StoredListed> Stored, Dictionary<CodeTestNames<T>, int> Places) Placed<T>(IEnumerable<CodeTestNames<T>> names)
                where T : class?
            {
                var stored = new List<StoredListed>();
                var places = new Dictionary<CodeTestNames<T>, int>(ReferenceEqualityComparer.Instance);

                foreach (var one in names)
                {
                    places[one] = stored.Count;
                    stored.Add(new StoredListed { Name = one.Name as string, After = one.Before is { } before ? places[before] : null });
                }

                return (stored, places);
            }
        }

        /// <summary>The extract this record holds: each name made again from the ones it is written against, each node a field names by its place that node's own id.</summary>
        /// <exception cref="JsonException">A place is no node's, no scope's, no group's or no tag's of the extract, a node or a scope is written against one written against it in turn, or a name keeps what its base does not hold.</exception>
        public FileExtract Extract()
        {
            var groups = Named<string?>("group", Groups, name => name);
            var tags = Named("tag", Tags, name => name ?? throw new JsonException("a tag has no name"));

            var nodes = new ExtractNode[Nodes.Count];

            StoredName.InBaseOrder(
                Nodes.Count,
                at => Nodes[at].Parent,
                at =>
                {
                    var stored = Nodes[at];
                    var parent = stored.Parent is { } under ? nodes[under] : null;

                    // A name read back is held as the base it is written against and the part it adds to it, where it is
                    // written against all of that base - so what the record kept in bytes is what the extract holds.
                    QualifiedName Name(StoredName name, string field)
                    {
                        if (name.At is not null)
                        {
                            throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"node {at}'s {field} is written against a line, and a node's names are written against its parent's"));
                        }

                        if (name.Kept == 0)
                        {
                            return QualifiedName.Of(name.Rest);
                        }

                        if (parent is null)
                        {
                            throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"node {at}'s {field} keeps characters of a parent it has none of"));
                        }

                        var @base = Base(parent, name.Field ?? field);

                        if (name.Kept > @base.Length)
                        {
                            throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"a name keeps {name.Kept} characters of a name of {@base.Length}"));
                        }

                        return name.Kept == @base.Length
                            ? name.Rest.StartsWith(".", StringComparison.Ordinal) ? @base.Under(name.Rest[1..]) : @base.Under(name.Rest, "")
                            : QualifiedName.Of(@base.Whole()[..name.Kept] + name.Rest);
                    }

                    var scope = stored.Scope is { } scoped ? Name(scoped, "scope") : null;

                    // The signature is text, not a name: read back against the parent's name it was written against. A type
                    // the record names beside it is the one every later declarator of its declaration shares (<see cref="HeaderText"/>).
                    string Signature(StoredName text) => text.Text(parent is null ? null : NameOf(parent, text.Field ?? "signature"));

                    nodes[at] = new ExtractNode(Name(stored.Id, "id"), stored.Kind, stored.Name, Name(stored.Qualified, "qualified"), stored.Start, stored.End, string.Empty)
                    {
                        Signed = stored.SignatureHead is { } shared ? HeaderText.After(shared, Signature(stored.Signature)) : HeaderText.Whole(Signature(stored.Signature)),
                        SubKind = stored.SubKind,

                        // A scope that is its parent's qualified name is that very name: held once.
                        Scope = scope is not null && parent is not null && scope == parent.Qualified ? parent.Qualified : scope,
                        Parent = parent?.Id,
                        BodyStart = stored.BodyStart,
                        Summary = stored.Summary,
                        Modifiers = stored.Modifiers,
                        MinArity = stored.MinArity,
                        MaxArity = stored.MaxArity,
                        At = stored.At,
                        Prototype = stored.Prototype,
                        Test = stored.Test,
                        TestByType = stored.TestByType,
                        TestByMacro = stored.TestByMacro,
                        Only = stored.Only,
                        Skips = stored.Skips,
                        AtLoad = stored.AtLoad,
                        OnWay = stored.OnWay,
                        TestBase = stored.TestBase,
                        Listed = stored.Listed is { } listed
                            ? new ExtractTest(listed.Frameworks)
                            {
                                Groups = listed.Group is { } group ? At("group", groups, group) : null,
                                Name = listed.Name,
                                Title = listed.Title,
                                Cases = listed.Cases,
                                ByType = listed.ByType,
                                BuiltOn = listed.BuiltOn,
                                Tags = listed.Tag is { } tag ? At("tag", tags, tag) : null,
                            }
                            : null,
                        RunsNone = stored.RunsNone,
                        WithHolder = stored.WithHolder,
                        Unwritten = stored.Unwritten,
                        CountsOn = stored.CountsOn,
                        TitledByCaller = stored.TitledByCaller,
                        MadeBy = stored.MadeBy,
                        Initialized = stored.Initialized,
                        InitializedBy = stored.InitializedBy,
                        WithProject = stored.WithProject,
                        Anonymous = stored.Anonymous,
                        Top = stored.Top,
                        Textual = stored.Textual,
                        Entry = stored.Entry,
                        Part = stored.Part,
                        MembersByReceiver = stored.MembersByReceiver,
                        ValueType = stored.ValueType,
                        Returns = stored.Returns,
                        ByReference = stored.ByReference,
                        ByReferenceFrom = stored.ByReferenceFrom,
                        Rebinds = stored.Rebinds,
                        Extends = stored.Extends,
                        Joined = stored.Joined,
                        SeenIn = stored.SeenIn is { } seenIn ? Name(seenIn, "scope") : null,
                        Exports = stored.Exports,
                        Selectors = stored.Selectors,
                        Templates = stored.Templates,
                        Digest = stored.Digest,
                    };
                },
                "node");

            QualifiedName IdAt(int at, string what)
                => at >= 0 && at < nodes.Length ? nodes[at].Id : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"{what} node {at}, and the extract holds {nodes.Length}"));

            for (var at = 0; at < nodes.Length; at++)
            {
                if (Nodes[at].SuffixOf is { } onto)
                {
                    nodes[at] = nodes[at] with { SuffixOf = [.. onto.Select(place => IdAt(place, $"node {at.ToString(CultureInfo.InvariantCulture)} stands for names written onto"))] };
                }
            }

            var scopes = new ExtractScope[Scopes.Count];

            StoredName.InBaseOrder(
                Scopes.Count,
                at => Scopes[at].ParentAt,
                at =>
                {
                    var stored = Scopes[at];

                    if (stored.ParentAt is not null && stored.Parent is not null)
                    {
                        throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"scope {at} names its parent by its place and by its name at once"));
                    }

                    var parent = stored.ParentAt is { } under ? scopes[under] : null;

                    if (stored.Name.At is not null || stored.Name.Field is not null || (stored.Name.Kept > 0 && parent is null))
                    {
                        throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"scope {at}'s name keeps characters of what is not its parent's name"));
                    }

                    if (stored.Name.Kept > 0 && parent is not null && stored.Name.Kept > parent.Name.Length)
                    {
                        throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"a name keeps {stored.Name.Kept} characters of a name of {parent.Name.Length}"));
                    }

                    // A scope's name, too, is held as the one it is written against and the part it adds to it.
                    var name = stored.Name.Kept == 0 ? QualifiedName.Of(stored.Name.Rest)
                        : stored.Name.Rest.StartsWith(".", StringComparison.Ordinal) && stored.Name.Kept == parent!.Name.Length ? parent.Name.Under(stored.Name.Rest[1..])
                        : stored.Name.Kept == parent!.Name.Length ? parent.Name.Under(stored.Name.Rest, "")
                        : QualifiedName.Of(parent.Name.Whole()[..stored.Name.Kept] + stored.Name.Rest);

                    scopes[at] = new ExtractScope(name, stored.Open) { Parent = parent?.Name ?? (stored.Parent is { } held ? QualifiedName.Of(held) : null) };
                },
                "scope");

            return new FileExtract(nodes)
            {
                Scopes = scopes,
                Imports = Imports,
                AddressRoots = AddressRoots,
                PathMappings = PathMappings,
                References = [.. References.Select((reference, at) => new ExtractReference(IdAt(reference.From, $"reference {at.ToString(CultureInfo.InvariantCulture)} is made from"), reference.Kind, reference.Name, reference.Line)
                {
                    Arity = reference.Arity,
                    At = reference.At,
                    Probe = reference.Probe,
                    Around = reference.Around,
                    Gives = reference.Gives,
                    Way = reference.Way,
                    Generator = reference.Generator,
                    Targets = reference.Targets,
                    Perhaps = reference.Perhaps,
                    Constructor = reference.Constructor,
                    MakesNone = reference.MakesNone,
                    Implied = reference.Implied,
                    Qualifier = reference.Qualifier is not { } qualifier ? null
                        : qualifier.Node is { } own
                            ? qualifier.Kind == CodeQualifierKinds.Own && qualifier.Name is null && qualifier.Link is null
                                ? new ExtractQualifier(qualifier.Kind, IdAt(own, $"reference {at.ToString(CultureInfo.InvariantCulture)} names"))
                                : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"reference {at}'s qualifier names a node by its place, and only one of its own file does, alone"))
                            : qualifier.Read(),
                })],
                Ways = Ways is null ? null : [.. Ways.Select((way, at) => new ExtractWay { To = way.To, Variables = way.Variables is { } variables ? [.. variables.Select(variable => IdAt(variable, $"way {at.ToString(CultureInfo.InvariantCulture)} comes to"))] : null })],
                Bound = Bound,
                Edges = Edges,
                Programs = Programs,
                Generated = Generated,
                Dynamic = [.. Dynamic.Select((mark, at) => mark.Mark(mark.Node is { } node ? IdAt(node, $"mark {at.ToString(CultureInfo.InvariantCulture)} stands in") : null))],
                Built = Built is { } built ? new ExtractBuilt(built.Language, built.Reaches, built.Files) { Lack = built.Lack, Dynamic = built.Dynamic is { } marks ? [.. marks.Select(mark => mark.Mark(mark.Generated is { } generated ? QualifiedName.Of(generated) : null))] : null, Edges = built.Edges, Types = built.Types, References = built.References, Elsewhere = built.Elsewhere } : null,
                Literals = Literals is null ? null : [.. Literals.Select(literal => new ExtractLiteral(literal.Value, [.. literal.Places.Select(place => new ExtractLiteralPlace(place.Line) { Joined = place.Joined, Node = place.Node is { } node ? IdAt(node, $"a place of the literal '{literal.Value}' is held by") : null, Binds = place.Binds })]))],
                Paths = Paths is null ? null : [.. Paths.Select((path, at) => new ExtractPath(path.Names, path.Line)
                {
                    Node = path.Node is { } node ? IdAt(node, $"path {at.ToString(CultureInfo.InvariantCulture)} is made by") : null,
                    Beside = path.Beside,
                    Open = path.Open,
                    Within = path.Within,
                    Binds = path.Binds,
                })],
                BuiltInCalls = BuiltInCalls is null ? null : [.. BuiltInCalls.Select(call => new ExtractBuiltInCall(call.Name, call.Line) { Node = call.Node is { } node ? IdAt(node, $"a call of '{call.Name}' is made by") : null })],
                Items = Items,
                Code = Code,
                Generates = Generates,
                Analyzers = Analyzers,
                SaysOfCode = SaysOfCode,
                TakesUnseenCode = TakesUnseenCode,
                ProjectsUnseen = ProjectsUnseen,
                Unread = Unread,
                Lack = Lack,
                Shape = Shape,
                Published = Published,
                BoundWithin = BoundWithin,
                KindsApart = KindsApart,
                WrittenWhole = WrittenWhole,
                ByDeclaration = ByDeclaration,
                Changes = Changes,
                Unless = Unless,
                Globals = Globals,
                LeftOut = LeftOut,
                InstancesByValue = InstancesByValue,
                NodesByValue = NodesByValue?.Select(at => IdAt(at, "it says the code binds a value's members as C# does of")).ToHashSet(),
                FolderUnit = FolderUnit,
                TestsBelow = TestsBelow,
                Gives = Gives,
                PublishesTaken = PublishesTaken,
                LayoutRoots = LayoutRoots,
                ProjectsAt = ProjectsAt,
                Sees = Sees,
                Builds = Builds,
                Surface = Surface,
                LoadRoots = LoadRoots,
                DirectoryFiles = DirectoryFiles,
                OwnNames = OwnNames,
            };

            static List<CodeTestNames<T>> Named<T>(string what, IReadOnlyList<StoredListed>? stored, Func<string?, T> name)
                where T : class?
            {
                var named = new List<CodeTestNames<T>>();

                foreach (var one in stored ?? [])
                {
                    named.Add(CodeTestNames<T>.After(one.After is { } before ? At(what, named, before) : null, name(one.Name)));
                }

                return named;
            }

            static CodeTestNames<T> At<T>(string what, List<CodeTestNames<T>> named, int at)
                where T : class?
                => at >= 0 && at < named.Count ? named[at] : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"a {what} is named by its place, {at}, and is none of the {named.Count} before it"));
        }
    }

    /// <summary>One of the names a test is listed by, as its record holds it: the name - none, of a group, where code makes it - and the one before it by its place, before its own.</summary>
    private sealed record StoredListed
    {
        public string? Name { get; init; }

        public int? After { get; init; }
    }

    /// <summary>What a runner lists a test by, as its record holds it: the innermost group it is in, and the last tag it carries, by their places.</summary>
    private sealed record StoredTest(IReadOnlyList<string> Frameworks)
    {
        public int? Group { get; init; }

        public string? Name { get; init; }

        public string? Title { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Cases { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ByType { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool BuiltOn { get; init; }

        public int? Tag { get; init; }
    }

    /// <summary>One node as its record holds it: its names written against its parent's, its parent by its place.</summary>
    private sealed record StoredNode(StoredName Id, string Kind, string Name, StoredName Qualified, int Start, int End, StoredName Signature)
    {
        /// <summary>
        /// The type every later declarator of a declaration shares, where the node's signature (<see cref="Signature"/>) is the
        /// declarator's own part after it (<see cref="ExtractNode.Signed"/>); <see langword="null"/> where the signature is the whole header.
        /// Written once in the record however many declarators hold it (<see cref="StoredTexts"/>).
        /// </summary>
        public string? SignatureHead { get; init; }

        public string? SubKind { get; init; }

        public StoredName? Scope { get; init; }

        public int? Parent { get; init; }

        public int? BodyStart { get; init; }

        public string? Summary { get; init; }

        public IReadOnlyList<string> Modifiers { get; init; } = [];

        public int? MinArity { get; init; }

        public int? MaxArity { get; init; }

        public int? At { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Prototype { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Test { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool TestByType { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool TestByMacro { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Only { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Skips { get; init; }

        public IReadOnlyList<ExtractLoaded>? AtLoad { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool OnWay { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool TestBase { get; init; }

        public StoredTest? Listed { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool RunsNone { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool WithHolder { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Unwritten { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool CountsOn { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool TitledByCaller { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? MadeBy { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Initialized { get; init; }

        public IReadOnlyList<string>? InitializedBy { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool WithProject { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Anonymous { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Top { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Textual { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Entry { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Part { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool MembersByReceiver { get; init; }

        public string? ValueType { get; init; }

        public string? Returns { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<int>? ByReference { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int? ByReferenceFrom { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public IReadOnlyList<int>? Rebinds { get; init; }

        public string? Extends { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Joined { get; init; }

        public StoredName? SeenIn { get; init; }

        public IReadOnlyList<string>? Exports { get; init; }

        public IReadOnlyList<int>? SuffixOf { get; init; }

        public IReadOnlyList<string>? Selectors { get; init; }

        public IReadOnlyList<string>? Templates { get; init; }

        public string? Digest { get; init; }
    }

    /// <summary>One scope as its record holds it: its parent by its place where the extract declares it, its name written against that one's.</summary>
    private sealed record StoredScope(StoredName Name, bool Open)
    {
        public int? ParentAt { get; init; }

        public string? Parent { get; init; }
    }

    /// <summary>One way as its record holds it: the variables it comes to by their places.</summary>
    private sealed record StoredWay
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<int>? To { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<int>? Variables { get; init; }
    }

    private sealed record StoredReference(int From, string Kind, string Name, int Line)
    {
        public int? Arity { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? At { get; init; }

        public StoredQualifier? Qualifier { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Probe { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Around { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Gives { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Way { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Generator { get; init; }

        public IReadOnlyList<string>? Targets { get; init; }

        public IReadOnlyList<string>? Perhaps { get; init; }

        public IReadOnlyList<string>? Constructor { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool MakesNone { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Implied { get; init; }
    }

    /// <summary>A reference's qualifier as its record holds it: a node of its own file by its place.</summary>
    private sealed record StoredQualifier(string Kind)
    {
        public string? Name { get; init; }

        public int? Link { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool OfValue { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool OfThis { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public StoredQualifier? Or { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int? Unless { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int? Proven { get; init; }

        public int? Node { get; init; }

        /// <summary><paramref name="qualifier"/>, which names no node of its file, as the record holds it.</summary>
        public static StoredQualifier Of(ExtractQualifier qualifier)
            => One(qualifier) with { Or = qualifier.Or is { } or ? One(or) : null };

        /// <summary>The qualifier it holds.</summary>
        public ExtractQualifier Read() => Alone() with { Or = Or?.Alone() };

        private static StoredQualifier One(ExtractQualifier qualifier)
            => new(qualifier.Kind) { Name = qualifier.Name?.Whole(), Link = qualifier.Link, OfValue = qualifier.OfValue, OfThis = qualifier.OfThis, Unless = qualifier.Unless, Proven = qualifier.Proven };

        private ExtractQualifier Alone() => new(Kind, Name is { } named ? QualifiedName.Of(named) : null) { Link = Link, OfValue = OfValue, OfThis = OfThis, Unless = Unless, Proven = Proven };
    }

    /// <summary>One literal as its record holds it.</summary>
    private sealed record StoredLiteral(string Value, IReadOnlyList<StoredPlace> Places);

    /// <summary>
    /// One dynamic mark as its record holds it (<see cref="ExtractDynamic"/>): every member of the mark, the node it stands in
    /// by its place, and each reach it may find with what it is asked on carried whatever it is - none, for a reach of any.
    /// </summary>
    private sealed record StoredDynamic(int Line, string Why, string Kind)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Unread { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ToolFailed { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Unbound { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Node { get; init; }

        /// <summary>Of a mark of a project's own code, the id of the declaration only generated code declares it stands in; null of any other.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Generated { get; init; }

        /// <summary><paramref name="mark"/> as its record holds it, the node it stands in at <paramref name="node"/>.</summary>
        public static StoredDynamic Of(ExtractDynamic mark, int? node) => new(mark.Line, mark.Why, mark.Kind)
        {
            Unread = mark.Unread,
            ToolFailed = mark.ToolFailed,
            Unbound = mark.Unbound,
            Node = node,
        };

        /// <summary>The mark it holds, which stands in <paramref name="node"/>.</summary>
        public ExtractDynamic Mark(QualifiedName? node) => new(Line, Why, Kind)
        {
            ToolFailed = ToolFailed,
            Unbound = Unbound,
            Unread = Unread,
            Node = node,
        };
    }

    /// <summary>What a project's own code reaches as its record holds it (<see cref="ExtractBuilt"/>): its marks stand in no node of the file's (<see cref="StoredDynamic.Generated"/>).</summary>
    private sealed record StoredBuilt(string Language, IReadOnlyList<string> Reaches, IReadOnlyList<string> Files)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<StoredDynamic>? Dynamic { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<ExtractEdge>? Edges { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<ExtractBuiltType>? Types { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<string>? References { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<string>? Elsewhere { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ExtractLack? Lack { get; init; }
    }

    /// <summary>One place of a literal as its record holds it: the node that holds it by its place.</summary>
    private sealed record StoredPlace(int Line)
    {
        public int? Node { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Joined { get; init; }

        public ExtractBinding? Binds { get; init; }
    }

    /// <summary>One call of a function the language gives as its record holds it: the node that makes it by its place.</summary>
    private sealed record StoredBuiltInCall(string Name, int Line)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Node { get; init; }
    }

    /// <summary>One path the code makes as its record holds it: the node that makes it by its place.</summary>
    private sealed record StoredPath(string Names, int Line)
    {
        public int? Node { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Beside { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Open { get; init; }

        public string? Within { get; init; }

        public ExtractBinding? Binds { get; init; }
    }
}
