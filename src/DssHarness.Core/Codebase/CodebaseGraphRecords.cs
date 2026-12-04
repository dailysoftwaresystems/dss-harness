using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The base's manifest, <c>graph.json</c>: what the graph was made from - the tree, its HEAD and whether it was dirty,
/// each implementation's version - and every file it keeps, each with its blob, the implementation that read it, its state
/// and the name of its extract. Written after the extracts it names; the last whole one is what a crash leaves.
/// </summary>
/// <param name="Schema">The shape of the graph's records and of the neutral extract; a graph of another is built again whole, never read.</param>
/// <param name="Tool">The version of the tool that wrote it.</param>
/// <param name="Extractors">Each implementation of the registry, with its version, by name.</param>
/// <param name="Tree">The tree it lists, absolute.</param>
/// <param name="Head">
/// The commit the tree's HEAD named at its last sync - a sync by paths takes every path changed between the one before and
/// it - which a check does not ask; <see langword="null"/> where it named none yet.
/// </param>
/// <param name="Dirty">
/// Whether the tree held anything its HEAD does not: as git listed it at its last whole sync, and set by any later sync by
/// paths that changed a file, committed since or not, or check that did, which cannot tell the two apart - so set, it stays
/// until the next whole sync.
/// </param>
/// <param name="SyncedAt">When it was synced.</param>
/// <param name="Files">Every file it keeps, by its path relative to the tree with forward separators, in ordinal order.</param>
/// <param name="Digest">The SHA-256 of what it says of its implementations and its files (<see cref="DigestOf"/>), which its link result names.</param>
public sealed record CodeGraphManifest(
    int Schema,
    string Tool,
    IReadOnlyList<CodeGraphExtractorVersion> Extractors,
    string Tree,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    bool Dirty,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset SyncedAt,
    IReadOnlyDictionary<string, CodeGraphFileEntry> Files,
    string Digest)
{
    /// <summary>
    /// The schema this build reads and writes. Schema 3 writes a reference read from a file's own address as written
    /// (<see cref="CodeImportForms.RelativeAddress"/>) and a Compose service's Dockerfile under its context by the context's
    /// names (<see cref="ExtractImport.Under"/>) - schema 2 wrote the one resolved against the address and the other as one
    /// path; schema 2 also writes each text and each list of texts of an extract's record once, a text or a list met again as
    /// its place (<see cref="StoredTexts"/>); schema 1 wrote every text whole. A build that reads an older schema refuses a
    /// record of a newer one by this before any record of it is opened, and builds the graph again - for a form it does not
    /// know would be refused import by import, and a field it does not know skipped, read as an import beside the file.
    /// </summary>
    public const int CurrentSchema = 3;

    /// <summary>
    /// The implementations the workflow's <c>codebaseGraph.languages</c> named when it was synced; <see langword="null"/>
    /// where it named none, and every one was used. A file whose claimant is left out is read by the fallback, so a
    /// change of them reads such files again.
    /// </summary>
    public IReadOnlyList<string>? Languages { get; init; }

    /// <summary>
    /// The naming policies the workflow's <c>codebaseGraph.keyNaming</c> declared when it was synced, which the keys'
    /// join is made by; <see langword="null"/> where it declared none, and the default holds. The join is derived whole
    /// at every link, so a change of them links again and reads no file again.
    /// </summary>
    public IReadOnlyList<string>? KeyNaming { get; init; }

    /// <summary>
    /// The file name endings the workflow's <c>codebaseGraph.claims</c> mapped to implementations when it was synced;
    /// <see langword="null"/> where it mapped none. An ending's claimant reads the file, so a change of them reads such
    /// files again.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Claims { get; init; }

    /// <summary>
    /// The digest of a manifest of <paramref name="extractors"/> and <paramref name="files"/>: each implementation and every
    /// file's whole entry - its time, its size and its why among it, so a file that was only looked at again moves it too -
    /// and nothing else: not when it was synced, not the tool that synced it. The linker that links them is the link
    /// result's to name (<see cref="CodeGraphSymbolsFile.Linker"/>), so a raised one links the graph again and reads no file
    /// again.
    /// </summary>
    /// <param name="extractors">Each implementation and its version.</param>
    /// <param name="files">Every file kept.</param>
    public static string DigestOf(IReadOnlyList<CodeGraphExtractorVersion> extractors, IReadOnlyDictionary<string, CodeGraphFileEntry> files)
    {
        ArgumentNullException.ThrowIfNull(extractors);
        ArgumentNullException.ThrowIfNull(files);

        // Hashed as it is serialized: the list of every file grows with the repository.
        return FileContentHash.Of(stream => JsonSerializer.Serialize(stream, new { extractors, files = files.OrderBy(file => file.Key, StringComparer.Ordinal) }, JsonStateFile.LineOptions));
    }

    /// <summary>What is wrong with this manifest; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Schema != CurrentSchema ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : string.IsNullOrWhiteSpace(Tool) ? "it names no tool"
            : string.IsNullOrWhiteSpace(Tree) ? "it names no tree"
            : Extractors.FirstOrDefault(extractor => extractor is null || string.IsNullOrWhiteSpace(extractor.Language) || extractor.Version < 1) is { } wrong ? $"it names an implementation as '{wrong?.Language}' at version {wrong?.Version.ToString(CultureInfo.InvariantCulture)}"
            : Extractors.GroupBy(extractor => extractor.Language, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"it names the implementation '{twice.Key}' twice"
            : KeyNaming is { } naming && CodebaseGraphShape.NamingProblem(naming) is { } policies ? $"its keyNaming {policies}"
            : Files.FirstOrDefault(file => OrchestrationRules.RelativePathProblem(file.Key, "a file's path") is not null || file.Value?.Problem() is not null) is { Key: not null } bad ? OrchestrationRules.RelativePathProblem(bad.Key, "a file's path") ?? $"its file '{bad.Key}': {bad.Value?.Problem() ?? "it is null"}"
            : Files.Select(file => ReadBy(file.Key, file.Value)).FirstOrDefault(found => found is not null) is { } unread ? unread
            : Digest != DigestOf(Extractors, Files) ? "its digest is not the digest of what it says"
            : null;

    /// <summary>
    /// What is wrong with what <paramref name="entry"/> says read the file at <paramref name="path"/>: an implementation this
    /// manifest names no version of, or an extract other than the one that implementation's version makes of its blob.
    /// </summary>
    private string? ReadBy(string path, CodeGraphFileEntry entry)
    {
        if (entry.Language is not { } language)
        {
            return null;
        }

        if (Extractors.FirstOrDefault(extractor => extractor.Language == language) is not { } version)
        {
            return $"its file '{path}' was read by '{language}', which it names no version of";
        }

        // An earlier build's name of the same extract still reads: the next sync reads its file again, under the name made now.
        return entry.Extract is { } name
            && name != CodeGraphIds.ExtractName(entry.Blob!, path, language, version.Version, entry.Settings)
            && (entry.Settings is not null || name != CodeGraphIds.EarlierExtractName(entry.Blob!, path, language, version.Version))
            ? $"its file '{path}' names the extract '{name}', which is not the one '{language}' at version {version.Version.ToString(CultureInfo.InvariantCulture)} makes of its blob"
            : null;
    }
}

/// <summary>One implementation and the version of it a manifest's extracts were made by.</summary>
/// <param name="Language">Its name.</param>
/// <param name="Version">Its version.</param>
public sealed record CodeGraphExtractorVersion(string Language, int Version);

/// <summary>One file a manifest keeps.</summary>
/// <param name="Blob">The id git gives its content, as it would store it; <see langword="null"/> for a link it does not hold.</param>
/// <param name="State">What became of it: one of <see cref="CodeFileStates.All"/>.</param>
/// <param name="Bytes">Its size.</param>
public sealed record CodeGraphFileEntry([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Blob, string State, long Bytes)
{
    /// <summary>The implementation that read it; <see langword="null"/> where none did.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// Why it is in its state, where it was not read: the content tests that disagreed, the encoding that was not read. For a
    /// file read, why it is generated code, where its implementation said so - the mark a later sync keeps it generated by,
    /// unread; <see langword="null"/> for a file read that is not.
    /// </summary>
    public string? Why { get; init; }

    /// <summary>How many lines it has, where it was read.</summary>
    public int? Lines { get; init; }

    /// <summary>When it was last written, as the sync saw it, where it was looked at.</summary>
    public DateTime? Mtime { get; init; }

    /// <summary>Its extract's name under the graph's <c>extracts</c> directory (<see cref="CodeGraphIds.ExtractName"/>), where it was read.</summary>
    public string? Extract { get; init; }

    /// <summary>
    /// The digest of the settings it was read with, which its extract's name holds (<see cref="GivenSettings.Digest"/>); null
    /// where it was read with none.
    /// </summary>
    public string? Settings { get; init; }

    /// <summary>What is wrong with this entry; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => !CodeFileStates.All.Contains(State, StringComparer.Ordinal) ? $"its state is '{State}', which is none of {string.Join(", ", CodeFileStates.All)}"
            : Blob is null && State != CodeFileStates.Link ? "it names no blob"
            : Blob is { } blob && !OrchestrationRules.IsObjectId(blob) ? $"its blob '{blob}' is no object id"
            : Bytes < 0 ? "its size is below zero"
            : CodeFileStates.Extracted.Contains(State, StringComparer.Ordinal) != (Extract is not null) ? $"it is {State} and {(Extract is null ? "names no extract" : "names an extract")}"
            : CodeFileStates.Extracted.Contains(State, StringComparer.Ordinal) && Language is null ? $"it is {State} and names no implementation"
            : Extract is { } name && OrchestrationRules.RelativePathProblem(name, "its extract's name") is { } path ? path
            : Settings is not null && Extract is null ? "it names the settings it was read with and no extract"
            : null;
}

/// <summary>
/// One file's extract as it is kept, once, under <c>extracts/</c>: the implementation and version that made it, and the
/// blob and the path it was made for, and the settings it was read with, which are its name.
/// </summary>
/// <param name="Schema">The graph's schema it was written under.</param>
/// <param name="Language">The implementation that made it.</param>
/// <param name="Version">Its version.</param>
/// <param name="Blob">The blob of the file it was made from.</param>
/// <param name="Path">The path it was made for: an implementation's answer may read it.</param>
/// <param name="Lines">How many lines the file has.</param>
/// <param name="Extract">The extract, every node's digest set.</param>
public sealed record CodeGraphStoredExtract(int Schema, string Language, int Version, string Blob, string Path, int Lines, FileExtract Extract)
{
    /// <summary>The digest of the settings it was read with (<see cref="GivenSettings.Digest"/>); null where it was read with none.</summary>
    public string? Settings { get; init; }

    /// <summary>What is wrong with this extract; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Schema != CodeGraphManifest.CurrentSchema ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CodeGraphManifest.CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : string.IsNullOrWhiteSpace(Language) || Version < 1 ? "it names no implementation"
            : !OrchestrationRules.IsObjectId(Blob) ? "it names no blob"
            : OrchestrationRules.RelativePathProblem(Path, "its path") is { } path ? path
            : Lines < 1 ? "its file has no line"
            : Extract is null ? "it holds no extract"

            // A node whose lines are not the file's is given no digest: what is wrong with it is said before what follows from it.
            : Extract.Problem(Language, Lines) is { } wrong ? wrong
            : Extract.Nodes.FirstOrDefault(node => node?.Digest is null) is { } undigested ? $"its node '{undigested?.Id}' has no digest"
            : null;
}

/// <summary>
/// The base's link result, <c>symbols.jsonl</c>: every node with its handle and the files that declare it, every edge,
/// what each node's references named that the graph does not hold and the signs they gave of what it does not see - with
/// the digest of the manifest it was made
/// from and the revision of the linker that made it, so one that does not match either is made again and never read.
/// Kept as lines (<see cref="Write"/>): it grows with the repository, to tens of megabytes, and a list read or written
/// whole is held whole while it is.
/// </summary>
/// <param name="Schema">The graph's schema.</param>
/// <param name="Graph">The digest of the manifest it was linked from.</param>
/// <param name="Linker">The revision of the linker that made it (<see cref="CodeGraphLinker.Revision"/>).</param>
/// <param name="Nodes">Every node.</param>
/// <param name="Edges">Every edge.</param>
/// <param name="External">For each node, how many of its references named nothing the repository declares.</param>
public sealed record CodeGraphSymbolsFile(
    int Schema,
    string Graph,
    int Linker,
    IReadOnlyList<CodeGraphSymbolEntry> Nodes,
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyDictionary<string, int> External)
{
    /// <summary>
    /// For each node, the signs its references - a file's node's, its imports - gave of what the graph does not see
    /// (<see cref="CodeGraphLinked.Signs"/>); a node that gave none is not here.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Signs { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>What is wrong with this link result; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
    {
        if (Schema != CodeGraphManifest.CurrentSchema)
        {
            return $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CodeGraphManifest.CurrentSchema.ToString(CultureInfo.InvariantCulture)}";
        }

        if (string.IsNullOrWhiteSpace(Graph))
        {
            return "it names no manifest";
        }

        if (Linker < 1)
        {
            return "it names no linker's revision";
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var handles = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in Nodes)
        {
            // A set of files names none of them: each is asked of it; and a set of candidates is in no file.
            if (node is null || string.IsNullOrWhiteSpace(node.Id) || string.IsNullOrWhiteSpace(node.Handle) || node.Paths is null || (node.Paths.Count == 0) != (node.Kind is CodeNodeKinds.Files or CodeNodeKinds.Candidates))
            {
                return "it holds a node with no id, handle or file, or a set of files or of candidates that names one";
            }

            if ((node.Set is null) == (node.Kind == CodeNodeKinds.Files) || (node.Names is not null && node.Kind != CodeNodeKinds.File))
            {
                return $"its node '{node.Id}' is a set of files and says none, or says the files of a set or the names of a file and is neither";
            }

            if ((node.Set?.Problem() ?? node.Names?.Problem()) is { } wrongly)
            {
                return $"its node '{node.Id}': {wrongly}";
            }

            if (node.Set is { } set && set.Id != node.Id)
            {
                return $"its node '{node.Id}' is the set of files '{set.Id}', and a set's node is named by the set";
            }

            if (!ids.Add(node.Id))
            {
                return $"it holds the node '{node.Id}' twice";
            }

            if (!handles.Add(node.Handle))
            {
                return $"its node '{node.Id}' has the handle '{node.Handle}', which another node has: a handle names one node of its view";
            }

            if (node.Kind is not (CodeNodeKinds.File or CodeNodeKinds.Files or CodeNodeKinds.Candidates) && !CodeNodeKinds.Extracted.Contains(node.Kind, StringComparer.Ordinal))
            {
                return $"its node '{node.Id}' is of the kind '{node.Kind}', which no node of a graph is";
            }
        }

        if (Edges.FirstOrDefault(edge => edge is null || !ids.Contains(edge.From) || !ids.Contains(edge.To)
                || !CodeEdgeKinds.All.Contains(edge.Kind, StringComparer.Ordinal) || !CodeConfidences.All.Contains(edge.Confidence, StringComparer.Ordinal)) is { } wrong)
        {
            return $"its edge '{wrong?.From}' -> '{wrong?.To}' ({wrong?.Kind}, {wrong?.Confidence}) is not one between its nodes of a kind and a confidence an edge has";
        }

        // A set of candidates is named by its kind and its members, two or more, each its edge of that kind (CodeCandidateSet).
        var sets = Nodes.Where(node => node.Kind == CodeNodeKinds.Candidates).Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        var members = Edges.Where(edge => sets.Contains(edge.From)).GroupBy(edge => edge.From, StringComparer.Ordinal).ToDictionary(set => set.Key, set => set.ToList(), StringComparer.Ordinal);

        foreach (var set in sets)
        {
            var named = members.GetValueOrDefault(set) ?? [];
            List<string> held = [.. named.Select(edge => edge.To).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

            if (held.Count < 2 || held.Count != named.Count || named.Any(edge => edge.Kind != named[0].Kind) || CodeCandidateSet.IdOf(named[0].Kind, held) != set)
            {
                return $"its node '{set}' is a set of candidates its edges do not name: a set's node is named by its kind and its members, two or more, each one edge of that kind";
            }
        }

        if (External.FirstOrDefault(count => !ids.Contains(count.Key) || count.Value < 0) is { Key: not null } bad)
        {
            return $"it counts {bad.Value.ToString(CultureInfo.InvariantCulture)} of what the references of '{bad.Key}' named outside the repository, and that is no count of one of its nodes";
        }

        if ((Signs ?? new Dictionary<string, IReadOnlyList<string>>()).FirstOrDefault(signs => !ids.Contains(signs.Key) || signs.Value is not { Count: > 0 } || signs.Value.Any(string.IsNullOrWhiteSpace)) is { Key: not null } unsigned)
        {
            return $"it says signs of what the graph does not see of '{unsigned.Key}', and that is no node of it or no sign of one";
        }

        return null;
    }

    /// <summary>
    /// Writes it as lines: its head, which counts what follows, then each node, each edge, each node's count of what its
    /// references named outside the repository and each node's signs of what the graph does not see, in that order. A node's id is written against the id of the node that
    /// contains it, where that one is shorter (<see cref="StoredName"/>), and an edge and a count name each node by its place
    /// among the nodes - so the file grows with the graph, never with the square of how deep a file nests its declarations.
    /// </summary>
    /// <param name="lines">The file's lines.</param>
    /// <exception cref="InvalidOperationException">An edge or a count names a node it holds none of, which <see cref="Problem"/> refuses first.</exception>
    public void Write(JsonLineWriter lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        lines.Write(new CodeGraphSymbolsHead(Schema, Graph, Linker, Nodes.Count, Edges.Count, External.Count) { Signs = Signs.Count });

        var places = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var at = 0; at < Nodes.Count; at++)
        {
            places.TryAdd(Nodes[at].Id, at);
        }

        var holders = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var edge in Edges.Where(edge => edge.Kind == CodeEdgeKinds.Contains))
        {
            holders.TryAdd(edge.To, edge.From);
        }

        int Place(string id) => places.TryGetValue(id, out var at) ? at : throw new InvalidOperationException($"the link result names the node '{id}', which it holds none of");

        for (var at = 0; at < Nodes.Count; at++)
        {
            var node = Nodes[at];

            var id = holders.TryGetValue(node.Id, out var holder) && places.TryGetValue(holder, out var under) && StoredName.Precedes(Nodes[under].Id, under, node.Id, at)
                ? StoredName.Against(node.Id, under, Nodes[under].Id)
                : new StoredName(node.Id);

            lines.Write(new CodeGraphSymbolLine(id, node.Handle, node.Kind, node.Paths) { Names = node.Names, Set = node.Set });
        }

        foreach (var edge in Edges)
        {
            lines.Write(new CodeGraphEdgeLine(Place(edge.From), Place(edge.To), edge.Kind, edge.Line, edge.Confidence));
        }

        foreach (var (node, count) in External)
        {
            lines.Write(new CodeGraphCountLine(Place(node), count));
        }

        foreach (var (node, signs) in Signs)
        {
            lines.Write(new CodeGraphSignLine(Place(node), signs));
        }
    }

    /// <summary>
    /// Reads it from the lines <see cref="Write"/> wrote, refusing a file of fewer or more lines than its head counts: each
    /// node's id made again from the one it is written against, and each edge and count given the very id of the node it
    /// names by its place.
    /// </summary>
    /// <param name="lines">The file's lines.</param>
    /// <exception cref="JsonException">A line does not read as what it is, names a node by no place of one, or the file holds another number of lines.</exception>
    public static CodeGraphSymbolsFile Read(JsonLineReader lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var head = lines.Next<CodeGraphSymbolsHead>("its head");

        if (head is { Nodes: < 0 } or { Edges: < 0 } or { External: < 0 } or { Signs: < 0 })
        {
            throw new JsonException("its head counts fewer than no lines of a kind");
        }

        var written = new List<CodeGraphSymbolLine>();

        for (var at = 0; at < head.Nodes; at++)
        {
            written.Add(lines.Next<CodeGraphSymbolLine>("a node"));
        }

        var ids = new string[written.Count];

        StoredName.InBaseOrder(
            written.Count,
            at => written[at].Id.At,
            at => ids[at] = written[at].Id.Field is null
                ? written[at].Id.Text(written[at].Id.At is { } under ? ids[under] : null)
                : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"node {at}'s id is written against a field, and a node's id is written against another node's")),
            "node");

        string IdAt(int place, string what)
            => place >= 0 && place < ids.Length ? ids[place] : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"{what} names node {place}, and it holds {ids.Length}"));

        var nodes = written.Select((line, at) => new CodeGraphSymbolEntry(ids[at], line.Handle, line.Kind, line.Paths) { Names = line.Names, Set = line.Set }).ToList();
        var edges = new List<CodeEdge>();

        for (var at = 0; at < head.Edges; at++)
        {
            var edge = lines.Next<CodeGraphEdgeLine>("an edge");
            edges.Add(new CodeEdge(IdAt(edge.From, "an edge"), IdAt(edge.To, "an edge"), edge.Kind, edge.Line, edge.Confidence));
        }

        var external = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var at = 0; at < head.External; at++)
        {
            var line = lines.Next<CodeGraphCountLine>("a count of what a node's references named outside the repository");
            var node = IdAt(line.Node, "a count of what a node's references named outside the repository");

            if (!external.TryAdd(node, line.Count))
            {
                throw new JsonException($"it counts the node '{node}' twice");
            }
        }

        var signs = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        for (var at = 0; at < head.Signs; at++)
        {
            var line = lines.Next<CodeGraphSignLine>("the signs a node gave of what the graph does not see");
            var node = IdAt(line.Node, "the signs a node gave of what the graph does not see");

            if (!signs.TryAdd(node, line.Signs ?? []))
            {
                throw new JsonException($"it says the signs of the node '{node}' twice");
            }
        }

        lines.End();

        return new CodeGraphSymbolsFile(head.Schema, head.Graph, head.Linker, nodes, edges, external) { Signs = signs };
    }
}

/// <summary>The first line of a link result's file: what it was made from, and how many lines of each kind follow.</summary>
/// <param name="Schema">The graph's schema.</param>
/// <param name="Graph">The digest of the manifest it was linked from.</param>
/// <param name="Linker">The revision of the linker that made it.</param>
/// <param name="Nodes">How many nodes follow.</param>
/// <param name="Edges">How many edges follow them.</param>
/// <param name="External">How many counts of what references named outside the repository follow them.</param>
public sealed record CodeGraphSymbolsHead(int Schema, string Graph, int Linker, int Nodes, int Edges, int External)
{
    /// <summary>How many nodes' signs of what the graph does not see follow the counts.</summary>
    public int Signs { get; init; }
}

/// <summary>One node of a link result, on a line of its file: its id, whole or written against the id of the node that contains it.</summary>
/// <param name="Id">Its id, as <see cref="CodeGraphSymbolsFile.Write"/> writes it.</param>
/// <param name="Handle">Its handle.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Paths">The files that declare it.</param>
internal sealed record CodeGraphSymbolLine(StoredName Id, string Handle, string Kind, IReadOnlyList<string> Paths)
{
    /// <summary>The names a file is known by besides its path; <see langword="null"/> where it has none.</summary>
    public CodeFileNames? Names { get; init; }

    /// <summary>What a set of files holds; <see langword="null"/> for every other node.</summary>
    public CodeFileSet? Set { get; init; }
}

/// <summary>One edge of a link result, on a line of its file: each node it joins by its place among the file's nodes.</summary>
/// <param name="From">The place of the node it leaves.</param>
/// <param name="To">The place of the node it reaches.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Line">The line of the source file it was seen at.</param>
/// <param name="Confidence">How sure it is.</param>
internal sealed record CodeGraphEdgeLine(int From, int To, string Kind, int Line, string Confidence);

/// <summary>One node's count, on a line of a link result's file: the node by its place among the file's nodes.</summary>
/// <param name="Node">The node's place.</param>
/// <param name="Count">The count.</param>
internal sealed record CodeGraphCountLine(int Node, int Count);

/// <summary>One node's signs of what the graph does not see, on a line of a link result's file: the node by its place among the file's nodes.</summary>
/// <param name="Node">The node's place.</param>
/// <param name="Signs">Its signs, each once, in order (<see cref="CodeGraphLinked.Signs"/>).</param>
internal sealed record CodeGraphSignLine(int Node, IReadOnlyList<string> Signs);

/// <summary>One node of a link result.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Handle">Its handle in the base (<see cref="CodeGraphIds.Handles"/>).</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Paths">The files that declare it; none of a set of files, which are asked of it.</param>
public sealed record CodeGraphSymbolEntry(string Id, string Handle, string Kind, IReadOnlyList<string> Paths)
{
    /// <summary>The names a file is known by besides its path, where a project gives it some; <see langword="null"/> for every other node.</summary>
    public CodeFileNames? Names { get; init; }

    /// <summary>What a set of files holds (<see cref="CodeNodeKinds.Files"/>); <see langword="null"/> for every other node.</summary>
    public CodeFileSet? Set { get; init; }
}

/// <summary>
/// One agent's view, <c>views/&lt;agent&gt;.json</c>: what its worktree holds that the base does not - each path whose blob
/// there is not the base's, with its entry, and each of the base's paths the worktree does not hold - against the base
/// whose manifest's digest it names. Written after the extracts it names; held against a base that moved without a file
/// being read again.
/// </summary>
/// <param name="Schema">The graph's schema.</param>
/// <param name="Agent">The agent whose worktree it is.</param>
/// <param name="Tree">The worktree it lists, absolute.</param>
/// <param name="Base">The digest of the base's manifest it holds its overlay against.</param>
/// <param name="Head">
/// The commit the worktree's HEAD named at its last sync - a sync by paths takes every path changed between the one before
/// and it - which a check does not ask; <see langword="null"/> where it named none yet.
/// </param>
/// <param name="Dirty">
/// Whether the worktree held anything its HEAD does not: as git listed it at its last whole sync, and set by any later sync
/// by paths that changed a file, committed since or not, or check that did, which cannot tell the two apart - so set, it
/// stays until the next whole sync.
/// </param>
/// <param name="SyncedAt">When it was synced.</param>
/// <param name="Files">Each path the worktree holds otherwise than the base, with its entry, in ordinal order.</param>
/// <param name="Deleted">Each of the base's paths the worktree does not hold, in ordinal order.</param>
public sealed record CodeGraphView(
    int Schema,
    string Agent,
    string Tree,
    string Base,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    bool Dirty,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset SyncedAt,
    IReadOnlyDictionary<string, CodeGraphFileEntry> Files,
    IReadOnlyList<string> Deleted)
{
    /// <summary>What is wrong with this view; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => Schema != CodeGraphManifest.CurrentSchema ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {CodeGraphManifest.CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : OrchestrationRules.NameProblem(Agent) is { } name ? $"its agent's name: {name}"
            : string.IsNullOrWhiteSpace(Tree) ? "it names no tree"
            : string.IsNullOrWhiteSpace(Base) ? "it names no base"
            : Files.FirstOrDefault(file => OrchestrationRules.RelativePathProblem(file.Key, "a file's path") is not null || file.Value?.Problem() is not null) is { Key: not null } bad
                ? OrchestrationRules.RelativePathProblem(bad.Key, "a file's path") ?? $"its file '{bad.Key}': {bad.Value?.Problem() ?? "it is null"}"
            : Deleted.FirstOrDefault(path => OrchestrationRules.RelativePathProblem(path, "a deleted path") is not null) is { } wrong ? OrchestrationRules.RelativePathProblem(wrong, "a deleted path")
            : Deleted.Distinct(StringComparer.Ordinal).Count() != Deleted.Count ? "it names a deleted path twice"
            : Deleted.FirstOrDefault(Files.ContainsKey) is { } both ? $"it holds '{both}' and says it is deleted"
            : null;
}

/// <summary>One line of <c>sync.jsonl</c>: one sync of one view.</summary>
/// <param name="At">When it ended.</param>
/// <param name="View">Which view: <c>base</c>, or an agent's name.</param>
/// <param name="Why">Why it synced: the step that asked, by its instance.</param>
/// <param name="Listed">How many files the tree listed that the graph keeps.</param>
/// <param name="Hashed">How many files git was asked the blob of to know what changed.</param>
/// <param name="Extracted">How many files an implementation read.</param>
/// <param name="Reused">How many files kept an extract already made.</param>
/// <param name="Removed">How many paths left the graph.</param>
/// <param name="Seconds">How long it took.</param>
public sealed record CodeGraphSyncLine(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string View,
    string Why,
    int Listed,
    int Hashed,
    int Extracted,
    int Reused,
    int Removed,
    double Seconds)
{
    /// <summary>Why the graph was built again whole, where it was: no graph read, another schema, <c>rebuild</c>.</summary>
    public string? Rebuilt { get; init; }

    /// <summary>The run whose graph it was seeded from, where it was.</summary>
    public string? SeededFrom { get; init; }

    /// <summary>How many references linking found, where it linked: every one where it linked whole, those a change could have changed otherwise.</summary>
    public int? Resolved { get; init; }

    /// <summary>
    /// Why a sync the engine made of its own - after a fold, at a step's start - failed, or why a view was not held against
    /// the base a sync moved, where either was: the graph is a map, and the step goes on.
    /// </summary>
    public string? Failed { get; init; }

    /// <summary>
    /// How many files the view the sync left could not read, each listed unreadable with why: what makes it incomplete, said
    /// for every sync - the engine's own, which no step answers for, among them.
    /// </summary>
    public int Unreadable { get; init; }

    /// <summary>What is wrong with this line; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(View) ? "it names no view"
            : string.IsNullOrWhiteSpace(Why) ? "it says nothing of why it synced"
            : Listed < 0 || Hashed < 0 || Extracted < 0 || Reused < 0 || Removed < 0 || Resolved < 0 || Unreadable < 0 ? "it counts files below zero"
            : Failed is { } failed && string.IsNullOrWhiteSpace(failed) ? "it says it failed and not why"
            : !double.IsFinite(Seconds) || Seconds < 0 ? "its time is no time a clock gives"
            : Rebuilt is { } rebuilt && string.IsNullOrWhiteSpace(rebuilt) ? "it says the graph was built again and not why"
            : SeededFrom is { } seeded && string.IsNullOrWhiteSpace(seeded) ? "it says it was seeded and not from which run"
            : null;
}
