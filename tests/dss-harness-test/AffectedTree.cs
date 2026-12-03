using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A tree of files held in memory as a sync would hold it, over this build's implementations: each file read by the one
/// that claims it and linked by the one linker. A change of it is linked again from what it was linked as before, as a
/// sync links it, so what a change reaches is asked of a graph kept up with the tree.
/// </summary>
internal sealed class AffectedTree
{
    private static readonly string Blob = new('0', 40);

    private readonly IReadOnlyDictionary<string, File> _files;
    private readonly CodeGraphLinked _linked;

    private AffectedTree(IReadOnlyDictionary<string, File> files, CodeGraphLinked? previous)
    {
        _files = files;

        var linking = files.Values.Select(file => file.Linked).ToList();
        _linked = previous is null ? CodeGraphLinker.Link(linking) : CodeGraphLinker.Relink(previous, linking);
        Queries = new CodebaseGraphQueries(Read());
    }

    /// <summary>The questions the tree answers.</summary>
    public CodebaseGraphQueries Queries { get; }

    /// <summary>The tree of <paramref name="files"/>.</summary>
    public static AffectedTree Of(params (string Path, string Text)[] files) => new(Settled(files.ToDictionary(file => file.Path, file => Made(file.Path, file.Text), StringComparer.Ordinal)), previous: null);

    /// <summary>The tree with each of <paramref name="files"/> added, or its text changed.</summary>
    public AffectedTree With(params (string Path, string Text)[] files)
        => new(
            Settled(_files.Where(file => !files.Any(other => other.Path == file.Key)).Select(file => (file.Key, file.Value)).Concat(files.Select(file => (Key: file.Path, Value: Made(file.Path, file.Text))))
                .ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal)),
            _linked);

    /// <summary>The tree with each of <paramref name="files"/> added, as its extract says it is, in no language's words: what the core reads of one, whatever makes it.</summary>
    public AffectedTree With(params (string Path, FileExtract Extract)[] files)
        => new(_files.Concat(files.Select(file => KeyValuePair.Create(file.Path, Made(file.Path, file.Extract)))).ToDictionary(StringComparer.Ordinal), _linked);

    /// <summary>The tree with each of <paramref name="paths"/> taken out.</summary>
    public AffectedTree Without(params string[] paths) => new(Settled(_files.Where(file => !paths.Contains(file.Key)).ToDictionary(StringComparer.Ordinal)), _linked);

    /// <summary>The tree with the file at <paramref name="path"/> held in <paramref name="state"/>, as a sync holds one it does not read, with <paramref name="why"/>.</summary>
    public AffectedTree Held(string path, string state, string? why = null)
        => new(
            _files.Where(file => file.Key != path).Append(new(path, new File(new CodeGraphFileEntry(Blob, state, 1) { Why = why }, new CodeGraphFile(path, null, null), null)))
                .ToDictionary(StringComparer.Ordinal),
            _linked);

    /// <summary>The tree with the file at <paramref name="path"/> read by the fallback, as where <c>codebaseGraph.languages</c> leaves out what claims it.</summary>
    public AffectedTree LeftOut(string path)
        => new(
            _files.Where(file => file.Key != path).Append(new(path, Made(path, string.Empty, CodeGraphExtractors.OfThisBuild.Fallback)))
                .ToDictionary(StringComparer.Ordinal),
            _linked);

    /// <summary>The text of the file at <paramref name="path"/>.</summary>
    public string TextOf(string path) => _files[path].Text!;

    /// <summary>What <paramref name="changes"/> affect, where none changed what leads to or from what it names: the tree was as it is.</summary>
    public CodebaseAffected Affected(params GraphAffecting[] changes) => AffectedSince(this, changes);

    /// <summary>What <paramref name="changes"/> affect, made together of <paramref name="before"/>, the tree without them.</summary>
    public CodebaseAffected AffectedSince(AffectedTree before, params GraphAffecting[] changes) => CodebaseAffected.Of(Queries, changes, [before.Before(this, changes)]);

    /// <summary>What <paramref name="changes"/> changed was in this tree, as far as it is so no more in <paramref name="after"/>, the tree with them.</summary>
    public GraphBefore Before(AffectedTree after, params GraphAffecting[] changes) => CodebaseAffected.Before(Queries, after.Queries, changes);

    /// <summary>What a change of the declaration <paramref name="id"/> affects, or, where it names none, of the file at <paramref name="path"/>.</summary>
    public CodebaseAffected Affected(string path, string? id = null) => Affected(new GraphAffecting(path) { Id = id });

    /// <summary>
    /// What taking out the declaration <paramref name="id"/>, or the file at <paramref name="path"/> where it names none,
    /// affects: <paramref name="after"/> is the tree without it.
    /// </summary>
    public CodebaseAffected AffectedWithout(AffectedTree after, string path, string? id = null) => after.AffectedSince(this, new GraphAffecting(path) { Id = id });

    /// <summary>Each of <paramref name="tests"/> by its id, after the type that runs it where that is not the one that declares it, in order.</summary>
    public static IReadOnlyList<string> Named(IEnumerable<GraphAffectedTest> tests)
        => [.. tests.Select(test => test.RunBy is { } type && !test.Id.StartsWith($"{type}.", StringComparison.Ordinal) ? $"{type} runs {test.Id}" : test.Id).Order(StringComparer.Ordinal)];

    /// <summary>The steps of a path, a line each: the first node's name and what became of it, then each step's name and how it stands to the one before.</summary>
    public static IReadOnlyList<string> Said(IEnumerable<GraphAffectedStep> path) => [.. path.Select(step => $"{step.Name} {step.Said}")];

    private static File Made(string path, FileExtract extract)
    {
        const string Toy = "toy";
        var lines = extract.Nodes.Select(node => node.End).DefaultIfEmpty(1).Max();

        Assert.Null(extract.Problem(Toy, lines));

        return new File(
            new CodeGraphFileEntry(Blob, CodeFileStates.Parsed, 1) { Language = Toy, Lines = lines, Extract = CodeGraphIds.ExtractName(Blob, path, Toy, 1) },
            new CodeGraphFile(path, Toy, extract),
            extract);
    }

    /// <summary>
    /// <paramref name="files"/>, each read with the settings the configurations among them give it, as a sync links a tree
    /// (<see cref="CodeGraphSettings"/>): each read with others read again with these.
    /// </summary>
    private static Dictionary<string, File> Settled(Dictionary<string, File> files)
    {
        var settings = CodeGraphSettings.Of(files.Select(file => (file.Key, file.Value.Extract)));

        return files.ToDictionary(
            file => file.Key,
            file => file.Value.Text is { } text && file.Value.Entry.Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language) is { } reader
                && settings.For(file.Key, reader.Takes) is var given && CodeGraphSettings.Digest(given) != file.Value.Entry.Settings
                    ? Made(file.Key, text, reader, given)
                    : file.Value,
            StringComparer.Ordinal);
    }

    private static File Made(string path, string text, ICodeGraphExtractor? reader = null, IReadOnlyList<ExtractSettings>? settings = null)
    {
        CodeText held = text;
        var extractor = reader ?? CodeGraphExtractors.OfThisBuild.Route(path, held).Extractor ?? throw new InvalidOperationException($"Nothing reads {path}.");
        var input = new CodeFileInput(path, held) { Settings = settings ?? [] };
        var digest = CodeGraphSettings.Digest(input.Settings);
        var extract = extractor.Extract(input).WithDigests(held);

        Assert.Null(extract.Problem(extractor.Language, input.Lines.Count));

        var state = extract.Generated is not null ? CodeFileStates.Generated
            : extractor.Claims.Fallback ? CodeFileStates.Listed
            : extractor.Outlines ? CodeFileStates.Outlined
            : CodeFileStates.Parsed;

        return new File(
            new CodeGraphFileEntry(Blob, state, text.Length) { Language = extractor.Language, Lines = input.Lines.Count, Extract = CodeGraphIds.ExtractName(Blob, path, extractor.Language, extractor.Version, digest), Settings = digest },
            new CodeGraphFile(path, extractor.Language, state == CodeFileStates.Generated ? null : extract),
            extract)
        {
            Text = text,
        };
    }

    private CodebaseGraphRead Read()
    {
        var handles = CodeGraphIds.Handles(_linked.Symbols.Select(symbol => symbol.Id));

        var symbols = new CodeGraphSymbolsFile(
            CodeGraphManifest.CurrentSchema,
            Blob,
            CodeGraphLinker.Revision,
            [.. _linked.Symbols.Select(symbol => new CodeGraphSymbolEntry(symbol.Id, handles[symbol.Id], symbol.Kind, symbol.Paths) { Names = symbol.Names, Set = symbol.Set })],
            _linked.Edges,
            _linked.External)
        {
            Signs = _linked.Signs,
        };

        return new CodebaseGraphRead(
            "base",
            "tree",
            head: null,
            _files.ToDictionary(file => file.Key, file => file.Value.Entry, StringComparer.Ordinal),
            linked: null,
            _files.Where(file => file.Value.Extract is not null).ToDictionary(file => file.Key, file => file.Value.Extract!, StringComparer.Ordinal),
            () => symbols,
            (_, _) => null);
    }

    /// <summary>One file: its entry, what the linker is given of it, and its extract, which a file left out of the link has too.</summary>
    private sealed record File(CodeGraphFileEntry Entry, CodeGraphFile Linked, FileExtract? Extract)
    {
        /// <summary>Its text, where it was read.</summary>
        public string? Text { get; init; }
    }
}
