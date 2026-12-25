namespace DssHarness.Core.Codebase;

/// <summary>A place of a file as a language's tool names one.</summary>
/// <param name="File">The file, by its absolute path as the tool writes it.</param>
/// <param name="At">Where in its text, from 0, in UTF-16 characters (<see cref="CodePositions"/>).</param>
public readonly record struct CodePlace(string File, int At);

/// <summary>
/// What the places a language's tool answers with are of the graph: the one way a resolver whose toolchain says "this name is
/// declared there" makes a reference's targets (<see cref="ExtractReference.Targets"/>). A place is a declaration's where its node
/// stands at that very place (<see cref="ExtractNode.At"/>, <see cref="ExtractSurface.Also"/>), and of nothing where none does - never
/// the nearest's, nor one of its name. Which file a path names is told by where the tree stands, and only a file the graph links
/// holds a node: whatever a tool answers, no path outside the tree is ever read as one of it. Each file's nodes are put by their
/// places once, the first time one of it is asked.
/// </summary>
/// <param name="root">Where the tree stands.</param>
/// <param name="linked">The files whose declarations the graph links, by path (<see cref="CodeGraphTree.Linked(IReadOnlyList{string})"/>).</param>
/// <param name="extractOf">The extract of a file as this bind reads it, by its path; null where there is none.</param>
public sealed class CodeGraphPlaces(CodeGraphTreeRoot root, IReadOnlySet<string> linked, Func<string, FileExtract?> extractOf)
{
    /// <summary>The nodes of each file asked, by the place each stands at.</summary>
    private readonly Dictionary<string, ILookup<int, ExtractNode>> _nodes = new(StringComparer.Ordinal);

    /// <summary>The path from the tree's root of <paramref name="file"/>, an absolute path, where the graph links that file; null where it does not - a file outside the tree, or one it keeps out.</summary>
    /// <param name="file">The file, as a tool names it.</param>
    public string? PathOf(string file) => root.PathOf(file) is { } path && linked.Contains(path) ? path : null;

    /// <summary>The nodes that stand at <paramref name="place"/>, in their extract's order; none where none does, or the graph links no such file.</summary>
    /// <param name="place">The place.</param>
    public IReadOnlyList<ExtractNode> NodesAt(CodePlace place)
    {
        if (PathOf(place.File) is not { } path)
        {
            return [];
        }

        if (!_nodes.TryGetValue(path, out var nodes))
        {
            _nodes[path] = nodes = Placed(extractOf(path));
        }

        return [.. nodes[place.At]];
    }

    /// <summary>
    /// <paramref name="reference"/> bound to what stands at <paramref name="places"/>, every place its tool answered of it, in
    /// whatever order: each node there once - several places may be of one, and one of several -, and each place of a file the
    /// graph links none of by what <paramref name="outside"/> names it.
    /// </summary>
    /// <param name="reference">The reference.</param>
    /// <param name="places">The places its tool says what it names is declared at; none where the tool binds it to nothing.</param>
    /// <param name="outside">The outside id (<see cref="CodeGraphOutside.Of"/>) of what is declared at a place of a file the graph links none of; null where it names nothing to count.</param>
    /// <returns>
    /// The reference bound, and each place of a linked file at which no node stands: a local's or a parameter's, which names
    /// nothing the graph holds, or a declaration its reader gave no node of, which its resolver marks
    /// (<see cref="CodeGraphResolverMarks.Unplaced"/>) - the tool's own words of what stands there say which.
    /// </returns>
    public (ExtractReference Reference, IReadOnlyList<CodePlace> Unheld) Bound(ExtractReference reference, IEnumerable<CodePlace> places, Func<CodePlace, string?> outside)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(outside);

        var targets = new SortedSet<string>(StringComparer.Ordinal);
        var unheld = new List<CodePlace>();

        foreach (var place in places)
        {
            Work.Step();

            if (PathOf(place.File) is null)
            {
                if (outside(place) is { } id)
                {
                    targets.Add(CodeGraphOutside.Is(id) ? id : throw new ArgumentException($"what stands outside the graph's files is named by an outside id, and '{id}' is none", nameof(outside)));
                }

                continue;
            }

            var nodes = NodesAt(place);
            targets.UnionWith(nodes.Select(node => node.Id.Whole()));

            if (nodes.Count == 0)
            {
                unheld.Add(place);
            }
        }

        return (reference with { Targets = [.. targets] }, unheld);
    }

    /// <summary>The nodes of <paramref name="extract"/> by each place it stands at: a step each.</summary>
    private static ILookup<int, ExtractNode> Placed(FileExtract? extract)
    {
        var nodes = extract?.Nodes ?? [];
        var also = (extract?.Surface?.Also ?? []).ToLookup(place => place.Id, place => place.At, StringComparer.Ordinal);

        return Work.Each(nodes)
            .SelectMany(node => (also.Count == 0 ? [] : also[node.Id.Whole()]).Concat(node.At is { } at ? [at] : []).Distinct().Select(at => (At: at, Node: node)))
            .ToLookup(placed => placed.At, placed => placed.Node);
    }
}

/// <summary>What a tool counts the characters of a line, and of a text, in (<see cref="CodePositions"/>).</summary>
public enum CodeUnits
{
    /// <summary>UTF-16 characters, as the graph does: the language server protocol, where nothing else is agreed on.</summary>
    Utf16,

    /// <summary>The bytes of the text in UTF-8, as clang does.</summary>
    Utf8,

    /// <summary>Whole characters of Unicode, however many UTF-16 characters each takes.</summary>
    CodePoints,
}

/// <summary>
/// The places of the files' texts as a tool that counts lines and characters says them, or characters alone, and as the graph
/// does, from a text's beginning (<see cref="CodePlace"/>), each read once: a step for each character of a text that holds one
/// the two count otherwise, and none a place. A place inside a character is none. A byte order mark is no character of a text.
/// </summary>
/// <param name="textOf">The text of a file as the tool read it, by its path; asked once a file, and kept by none.</param>
/// <param name="linesOf">Where the tool begins each line of a text; as the graph does - after a CR LF, a CR or an LF, as the language server protocol does - where null.</param>
/// <param name="units">What it counts characters in.</param>
public sealed class CodePositions(Func<string, CodeText> textOf, Func<CodeText, CodeLineIndex>? linesOf = null, CodeUnits units = CodeUnits.Utf16)
{
    private readonly Dictionary<string, Text> _files = new(StringComparer.Ordinal);

    /// <summary>
    /// Where the character <paramref name="character"/> of the line <paramref name="line"/> of <paramref name="file"/> stands in its text;
    /// null where its text holds no such place - the tool read another text than this one - or it is inside a character.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="line">The line, from 0.</param>
    /// <param name="character">The character of it, from 0, as the tool counts them.</param>
    public int? At(string file, int line, int character)
    {
        var text = Of(file);

        if (line < 0 || character < 0 || line >= text.Lines.Count)
        {
            // A text that ends with a line's end holds a last place after it, which no line of the graph's begins at.
            return line == text.Lines.Count && character == 0 && text.EndsLine ? text.Length : null;
        }

        var at = text.At(text.CountedTo((int)text.Lines.StartOf(line + 1)) + (long)character);
        return at <= (line + 1 < text.Lines.Count ? text.Lines.StartOf(line + 2) - 1 : text.Length) ? at : null;
    }

    /// <summary>Where the character <paramref name="offset"/> of the text of <paramref name="file"/>, as the tool counts them from its beginning, stands in it; null as <see cref="At(string, int, int)"/> answers null.</summary>
    /// <param name="file">The file.</param>
    /// <param name="offset">The character, from 0, as the tool counts them.</param>
    public int? At(string file, long offset) => Of(file).At(offset);

    /// <summary>The line and the character of it, each from 0, as the tool counts them, where <paramref name="at"/> stands in the text of <paramref name="file"/>.</summary>
    /// <param name="file">The file.</param>
    /// <param name="at">A place of its text, from 0, at a character's beginning.</param>
    public (int Line, int Character) LineOf(string file, int at)
    {
        var text = Of(file);
        var offset = text.CountedTo(at);
        var line = text.Lines.LineAt(at);
        return (line - 1, offset - text.CountedTo((int)text.Lines.StartOf(line)));
    }

    /// <summary>How many characters, as the tool counts them, stand before <paramref name="at"/> in the text of <paramref name="file"/>.</summary>
    /// <param name="file">The file.</param>
    /// <param name="at">A place of its text, from 0, at a character's beginning.</param>
    public int OffsetOf(string file, int at) => Of(file).CountedTo(at);

    private Text Of(string file)
    {
        if (!_files.TryGetValue(file, out var held))
        {
            var text = textOf(file);
            _files[file] = held = new Text(linesOf?.Invoke(text) ?? text.LineIndex, text, units);
        }

        return held;
    }

    /// <summary>What is kept of a file's text: where its lines begin, and how its characters are counted.</summary>
    private sealed class Text
    {
        /// <summary>What stands at a place inside a character.</summary>
        private const int Inside = -1;

        /// <summary>What may end a line, to a tool of any language.</summary>
        private const string LineEnds = "\n\r\v\f\u001c\u001d\u001e\u0085\u2028\u2029";

        /// <summary>How many of the tool's characters stand before each place, the text's end among them; null where they are the graph's own.</summary>
        private readonly int[]? _counted;

        /// <summary>The place each of the tool's characters stands at, the text's end among them; null where they are the graph's own.</summary>
        private readonly int[]? _places;

        public Text(CodeLineIndex lines, CodeText text, CodeUnits units)
        {
            Lines = lines;
            Length = checked((int)text.Length);
            EndsLine = Length > 0 && LineEnds.Contains(text[Length - 1], StringComparison.Ordinal);

            if (units != CodeUnits.Utf16)
            {
                (_counted, _places) = Counted(text, units);
            }
        }

        public CodeLineIndex Lines { get; }

        public int Length { get; }

        /// <summary>Whether its last character ends a line.</summary>
        public bool EndsLine { get; }

        public int CountedTo(int at)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(at);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(at, Length);

            return _counted is null ? at
                : _counted[at] is var counted and not Inside ? counted
                : throw new ArgumentException($"{at} is inside a character", nameof(at));
        }

        public int? At(long offset)
            => offset < 0 || offset > (_places is null ? Length : _places.Length - 1) ? null
                : _places is null ? (int)offset
                : _places[offset] is var at and not Inside ? at
                : null;

        private (int[]? Counted, int[]? Places) Counted(CodeText text, CodeUnits units)
        {
            var counted = new int[Length + 1];
            var total = 0;

            for (var at = 0; at < Length; at++)
            {
                Work.Step();
                counted[at] = total;
                var pair = char.IsHighSurrogate(text[at]) && at + 1 < Length && char.IsLowSurrogate(text[at + 1]);
                total = checked(total + (units == CodeUnits.CodePoints ? 1 : pair ? 4 : text[at] < 0x80 ? 1 : text[at] < 0x800 ? 2 : 3));

                if (pair)
                {
                    counted[++at] = Inside;
                }
            }

            counted[Length] = total;

            // Each character one of the graph's: as it counts them.
            if (total == Length && !counted.Contains(Inside))
            {
                return (null, null);
            }

            var places = new int[total + 1];
            Array.Fill(places, Inside);

            for (var at = 0; at <= Length; at++)
            {
                if (counted[at] != Inside)
                {
                    places[counted[at]] = at;
                }
            }

            return (counted, places);
        }
    }
}
