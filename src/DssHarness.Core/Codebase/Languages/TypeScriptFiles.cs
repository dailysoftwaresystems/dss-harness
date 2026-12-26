using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What of the tree a bind of TypeScript and JavaScript reads itself: each file's text once, as it stands, with every name to
/// ask (<see cref="JsReading.ReadAsked"/>), and what a place the compiler answers is of it.
/// </summary>
/// <param name="fileSystem">Opens the files.</param>
/// <param name="tree">The tree.</param>
/// <param name="linked">The files the graph links of the languages bound.</param>
/// <param name="checkouts">The checkouts of the repository, whose files are the tree's own at their paths.</param>
/// <param name="texts">What a version of the tree holds of its files, by their paths, null of one it holds none of; null where the tree is bound as it stands.</param>
internal sealed class TypeScriptFiles(IFileSystem fileSystem, CodeGraphTree tree, IReadOnlySet<string> linked, CodeGraphCheckouts checkouts, IReadOnlyDictionary<string, string?>? texts = null) : IDisposable
{
    private readonly CodeGraphTreeRoot _root = CodeGraphTreeRoot.Of(fileSystem, tree.Root);

    private readonly Dictionary<string, TypeScriptFile?> _read = new(StringComparer.Ordinal);

    private readonly Dictionary<string, CodeGraphStand?> _paths = new(StringComparer.Ordinal);

    /// <summary>
    /// The path from the root of <paramref name="file"/>, a full path; null where it is none of the repository's: it stands outside, or in a
    /// <c>node_modules</c>. A file of a checkout the tree stands in is the tree's own at that path: a package manager links a workspace's
    /// packages where it installed them, so a worktree with no <c>node_modules</c> of its own is led to the main checkout's sources. One a
    /// link of a <c>node_modules</c> leads to is that one, by whichever path the compiler writes it.
    /// </summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    public string? PathOf(string file) => Placed(file)?.Path;

    /// <summary>Whether <paramref name="file"/> stands in the tree itself, not in a checkout around it.</summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    public bool IsHere(string file) => Placed(file) is { Here: true };

    /// <summary>Whether the graph links the file at <paramref name="path"/> as one of the languages bound.</summary>
    /// <param name="path">A path from the root.</param>
    public bool IsLinked(string path) => linked.Contains(path);

    /// <summary>The component each is that was made, by its path from the root (<see cref="VueComponents"/>).</summary>
    private readonly Dictionary<string, VueComponent> _components = new(StringComparer.Ordinal);

    /// <summary>Holds <paramref name="made"/> as what the compiler is shown of the component at <paramref name="path"/>; before any place of it is asked for.</summary>
    /// <param name="path">The component's path from the root.</param>
    /// <param name="made">It, as its project's Vue tools make it.</param>
    public void Hold(string path, VueComponent made)
    {
        _components[path] = made;
        _read[path] = _read[path]!.As(made.Made);

        if (made.Made.Types is { } types)
        {
            _types.TryAdd(types.Path, types.Text);
        }
    }

    /// <summary>Each file of types Vue's tools declare to every file that they wrote into what they made (<see cref="VueMade.Types"/>), by its path from the root, where none stands.</summary>
    public IReadOnlyDictionary<string, string> ToolsTypes => _types;

    private readonly SortedDictionary<string, string> _types = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="file"/>, as the compiler writes it, is one of those: what it declares is no one's of the project.</summary>
    /// <param name="file">A file it names.</param>
    public bool IsToolsOwn(string file) => _types.Count > 0 && PathOf(file) is { } path && _types.ContainsKey(path);

    /// <summary>Each component made, by its path from the root, in ordinal order.</summary>
    public IEnumerable<string> Components => _components.Keys.Order(StringComparer.Ordinal);

    /// <summary>What the component at <paramref name="path"/> is made; null of one that was not, and of any other file.</summary>
    /// <param name="path">A path from the root.</param>
    public VueComponent? ComponentAt(string path) => _components.GetValueOrDefault(path);

    /// <summary>The full path the compiler is shown the file at <paramref name="path"/> at: its own; a component's with the ending of what is made of it, by which a module's name finds it, where no file stands.</summary>
    /// <param name="path">The file's path from the root.</param>
    public string ShownOf(string path) => FullOf(path) + ComponentAt(path)?.Ending;

    /// <summary>The component's file <paramref name="file"/> is shown for, as the compiler writes that; itself, of any other: a file of that name the tree holds itself is one, and its component is made nothing of.</summary>
    private string WrittenFor(string file)
        => Path.GetExtension(file) is { Length: > 0 } ending && VueExtractor.IsComponent(Path.GetFileNameWithoutExtension(file)) && file[..^ending.Length] is var component
            && checkouts.Of(component) is { } stand && _components.GetValueOrDefault(stand.Path)?.Ending == ending ? component : file;

    /// <summary>Whether a file stands at <paramref name="path"/> of the tree, whichever the graph holds.</summary>
    /// <param name="path">A path from the root.</param>
    public bool IsThere(string path) => texts?.TryGetValue(path, out var held) == true ? held is not null : fileSystem.IsFileOrRaise(FullOf(path));

    /// <summary>Whether <paramref name="file"/>, as the compiler writes it, is what it is shown of a component made.</summary>
    /// <param name="file">A file it names.</param>
    public bool IsShownComponent(string file) => WrittenFor(file) != file && IsComponentItself(WrittenFor(file));

    /// <summary>Whether <paramref name="file"/> is a made component's own, which the compiler is never shown.</summary>
    /// <param name="file">A file it names.</param>
    public bool IsComponentItself(string file) => VueExtractor.IsComponent(file) && PathOf(file) is { } path && _components.ContainsKey(path);

    private CodeGraphStand? Placed(string file)
    {
        if (_paths.TryGetValue(file, out var held))
        {
            return held;
        }

        var stand = Own(checkouts.Of(WrittenFor(file)));

        // Told to keep links as they are written, the compiler answers a workspace's package where the link to it stands, whose text is no file's of the tree's there.
        if (stand is null && PathContainment.Forward(file).Contains("/node_modules/", StringComparison.Ordinal) && fileSystem.IsFileOrRaise(file) && Own(checkouts.Linked(file)) is { } linkedTo)
        {
            stand = linkedTo with { Here = false };
        }

        return _paths[file] = stand;

        CodeGraphStand? Own(CodeGraphStand? at) => at is { } one && (linked.Contains(one.Path) || !one.Path.Split('/').Contains("node_modules")) ? one : null;
    }

    /// <summary>What the file at <paramref name="path"/> from the root of <paramref name="file"/>'s checkout holds, the tree's own where it stands in the tree; null where there is none.</summary>
    /// <param name="file">A file of the repository's, as the compiler writes it.</param>
    /// <param name="path">The path of another file of it.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public async Task<string?> BesideAsync(string file, string path, CancellationToken cancellationToken)
        => Placed(file) is { Here: false } held
            ? await TextOfAsync(Path.Combine(held.Checkout, path.Replace('/', Path.DirectorySeparatorChar)), cancellationToken).ConfigureAwait(false)
            : await HeldAsync(path, cancellationToken).ConfigureAwait(false);

    /// <summary>What the file at <paramref name="path"/> holds, whichever the graph links; null where there is none.</summary>
    /// <param name="path">A path from the root.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public Task<string?> HeldAsync(string path, CancellationToken cancellationToken)
        => texts?.TryGetValue(path, out var held) == true ? Task.FromResult(held) : TextOfAsync(FullOf(path), cancellationToken);

    /// <summary>The line <paramref name="line"/>, from 0, of <paramref name="file"/>, one outside the tree; null where it holds none.</summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    /// <param name="line">The line.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public async Task<string?> LineAsync(string file, int line, CancellationToken cancellationToken)
    {
        if (!_outside.TryGetValue(file, out var lines))
        {
            _outside[file] = lines = (await TextOfAsync(file, cancellationToken).ConfigureAwait(false) ?? string.Empty).Split('\n');
        }

        return line >= 0 && line < lines.Length ? lines[line] : null;
    }

    /// <summary>The lines of each file outside the tree one was asked of: a framework's declarations.</summary>
    private readonly Dictionary<string, string[]> _outside = new(StringComparer.Ordinal);

    /// <summary>Reads the file at <paramref name="path"/>, one read, again as one whose calls at <paramref name="making"/> make tests; before any place of it is asked for.</summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="making">What each makes, by where the name it calls stands.</param>
    public void ReadAs(string path, IReadOnlyDictionary<long, JsMade> making)
    {
        var file = _read[path]!;
        var again = Read(path, file.Whole, making);
        _read[path] = file.Made is { } made ? again.As(made) : again;
    }

    private TypeScriptFile Read(string path, CodeText text, IReadOnlyDictionary<long, JsMade>? making)
    {
        if (tree.Entries[path].Language == VueExtractor.Name)
        {
            // Its markup is read with its line endings each one line feed, as its places are then counted; its digests are of its text as it stands.
            var fed = text.LineFed();
            return new TypeScriptFile(path, fed, VueExtractor.Read(path, fed)) { Whole = text };
        }

        var reading = new JsReading(tree.Entries[path].Language!, path, text, tree.Entries[path].Language == TypeScriptExtractor.Name) { Making = making ?? new Dictionary<long, JsMade>() };
        return new TypeScriptFile(path, text, reading.ReadAsked());
    }

    /// <summary>What <paramref name="file"/>, one of the repository's the graph does not link, holds, for the modules it names; null where it is no code, or not there.</summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public async Task<TypeScriptFile?> OutsideAsync(string file, CancellationToken cancellationToken)
    {
        if (!TypeScriptProjects.IsScript(file) || await TextOfAsync(file, cancellationToken).ConfigureAwait(false) is not { } held)
        {
            return null;
        }

        var (text, typescript) = (CodeText.Of(held), Path.GetExtension(file) is ".ts" or ".tsx" or ".mts" or ".cts");
        return new TypeScriptFile(file, text, new JsReading(typescript ? TypeScriptExtractor.Name : JavaScriptExtractor.Name, file, text, typescript).ReadAsked());
    }

    private async Task<string?> TextOfAsync(string file, CancellationToken cancellationToken)
    {
        if (!fileSystem.IsFileOrRaise(file))
        {
            return null;
        }

        using var reader = new StreamReader(fileSystem.OpenRead(file));
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lets go of every text read: one of many blocks is read from its file, which stays open while it is held.</summary>
    public void Dispose()
    {
        foreach (var file in _read.Values)
        {
            file?.Text.Dispose();
            file?.Whole.Dispose();
        }
    }

    /// <summary>What stands at a place of the files read, by the one rule of it.</summary>
    public CodeGraphPlaces Places => _places ??= new CodeGraphPlaces(_root, linked, path => _read.GetValueOrDefault(path)?.Placed);

    private CodeGraphPlaces? _places;

    /// <summary>The files a version of the tree holds in place of the tree's own, by their paths: what the compiler is shown before it is asked.</summary>
    public IEnumerable<string> Shown => (texts ?? new Dictionary<string, string?>()).Where(file => file.Value is not null).Select(file => file.Key);

    /// <summary>
    /// Whether a file stands at <paramref name="file"/>, as the tree or the version of it holds it: the compiler names one it looked for
    /// and did not find as it names one it did.
    /// </summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    public bool Stands(string file)
    {
        if (_stands.TryGetValue(file, out var held))
        {
            return held;
        }

        if (WrittenFor(file) != file)
        {
            return _stands[file] = PathOf(file) is { } component && _components.ContainsKey(component);
        }

        return _stands[file] = PathOf(file) is { } path && texts is not null && texts.TryGetValue(path, out var text) ? text is not null
            : fileSystem.IsFileOrRaise(Path.GetFullPath(file)) || !Path.IsPathFullyQualified(file);
    }

    private readonly Dictionary<string, bool> _stands = new(StringComparer.Ordinal);

    /// <summary>
    /// The full path of the file at <paramref name="path"/> for a program that runs held (<see cref="GraphToolchain.Held"/>): where the tree itself stands, for a link to it, which the tree may be
    /// given by, is nothing such a program is shown.
    /// </summary>
    /// <param name="path">The file's path from the root; empty for the root.</param>
    public string StandingOf(string path) => Path.GetFullPath(Path.Combine(_standing ??= fileSystem.ResolveLinks(tree.Root), path.Replace('/', Path.DirectorySeparatorChar)));

    private string? _standing;

    /// <summary>The full path of the file at <paramref name="path"/>.</summary>
    /// <param name="path">The file's path from the root.</param>
    public string FullOf(string path) => Path.GetFullPath(Path.Combine(tree.Root, path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>The file at <paramref name="path"/>, where it was read; null where it was not.</summary>
    /// <param name="path">The file's path from the root.</param>
    public TypeScriptFile? Held(string path) => _read.GetValueOrDefault(path);

    /// <summary>The file at <paramref name="path"/>, read once; null where the graph links none there, or it is there no more.</summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public async Task<TypeScriptFile?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (_read.TryGetValue(path, out var file))
        {
            return file;
        }

        Work.Step();
        var full = FullOf(path);

        var held = (string?)null;

        if (!linked.Contains(path) || !(texts?.TryGetValue(path, out held) ?? false ? held is not null : fileSystem.IsFileOrRaise(full)))
        {
            return _read[path] = null;
        }

        var text = held is not null ? CodeText.Of(held) : await CodeText.OpenAsync(() => fileSystem.OpenRead(full), path, cancellationToken).ConfigureAwait(false);
        return _read[path] = Read(path, text, null);
    }
}

/// <summary>One file a bind reads.</summary>
internal sealed class TypeScriptFile
{
    private readonly List<ScanPlace> _spans;

    /// <summary>Holds the file at <paramref name="path"/>, whose text is <paramref name="text"/>, read as <paramref name="asked"/>.</summary>
    public TypeScriptFile(string path, CodeText text, JsAsked asked)
    {
        (Path, Text, Asked) = (path, text, asked);
        Nodes = asked.Extract.Nodes.ToDictionary(node => node.Id);
        var at = asked.Places.ToLookup(place => place.Node, place => (int)place.At);
        Placed = asked.Extract with
        {
            Nodes = [.. asked.Extract.Nodes.Select(node => at[node.Id].ToList() is [var first, ..] ? node with { At = first } : node)],
            Surface = new ExtractSurface([], []) { Also = [.. asked.Places.Where(place => at[place.Node].First() != place.At).Select(place => new ExtractPlace(place.Node.Whole(), (int)place.At))] },
        };
        _spans = [.. asked.Places.Where(place => place.End > place.Start).OrderBy(place => place.Start).ThenByDescending(place => place.End)];
    }

    /// <summary>Its path from the root.</summary>
    public string Path { get; }

    /// <summary>Its text, which its places are counted in.</summary>
    public CodeText Text { get; }

    /// <summary>Its text as it stands, which its digests are of.</summary>
    public CodeText Whole { get => field ?? Text; init; }

    /// <summary>What the compiler is shown in its place, made of a component; null of any other file, which it is shown itself.</summary>
    public VueMade? Made { get; private init; }

    /// <summary>It, a component, as the compiler is shown <paramref name="made"/> in its place.</summary>
    /// <param name="made">What Vue's tools make of it.</param>
    public TypeScriptFile As(VueMade made) => new(Path, Text, Asked) { Whole = Whole, Made = made };

    /// <summary>What the compiler is shown it holds.</summary>
    public string Showing => Made?.Text ?? Text.Slice(0, Text.Length);

    /// <summary>Each line and character, from 0, the compiler is asked of for what stands at <paramref name="at"/>: the one of a file it is shown itself; of a component, those Vue's tools write it at.</summary>
    /// <param name="at">A place of the file.</param>
    public IEnumerable<(int Line, int Character)> AskedAt(long at)
        => Made is null ? [LineOf(at)] : Made.MadeOf(at).Select(made => LineOf(Made.Lines, made));

    /// <summary>What it holds, and what of it a compiler is asked.</summary>
    public JsAsked Asked { get; }

    /// <summary>Its extract with where each node stands, a node of several parts at each.</summary>
    public FileExtract Placed { get; }

    /// <summary>Its nodes, by their ids.</summary>
    public IReadOnlyDictionary<QualifiedName, ExtractNode> Nodes { get; }

    /// <summary>The nodes declared in the node of <paramref name="id"/>, in the order the file declares them.</summary>
    /// <param name="id">A node's id.</param>
    public IEnumerable<ExtractNode> MembersOf(QualifiedName id) => (_members ??= Asked.Extract.Nodes.Where(node => node.Parent is not null).ToLookup(node => node.Parent!))[id];

    private ILookup<QualifiedName, ExtractNode>? _members;

    /// <summary>What each class or interface of the file says it is built on, by its node; an interface's of several parts each.</summary>
    public ILookup<QualifiedName, JsBuilt> Built => _built ??= Asked.Shapes.Built.Select(built => (Built: built, Node: Around(built.Close))).Where(one => one.Node is { Kind: CodeNodeKinds.Type }).ToLookup(one => one.Node!.Id, one => one.Built);

    private ILookup<QualifiedName, JsBuilt>? _built;

    /// <summary>Where each name stands that code from <paramref name="start"/> to <paramref name="end"/> calls, or gives on where it makes tests: a step each name there, by halves to the first.</summary>
    /// <param name="start">Where the code begins.</param>
    /// <param name="end">Where it ends.</param>
    public IEnumerable<long> CalledIn(long start, long end)
    {
        _called ??= [.. Asked.Sites.Where(site => site.Site.Role is JsSiteRole.Call or JsSiteRole.MemberCall).Select(site => site.Site.At).Concat(Asked.Words.Keys).Distinct().Order()];
        var from = Array.BinarySearch(_called, start);

        for (var at = from < 0 ? ~from : from; at < _called.Length && _called[at] < end; at++)
        {
            Work.Step();
            yield return _called[at];
        }
    }

    private long[]? _called;

    /// <summary>
    /// Whether it holds a character TypeScript ends a line at and the graph does not (U+2028, U+2029), by which its places and
    /// the graph's would be of two texts.
    /// </summary>
    public bool EndsLinesApart => _apart ??= Text.FindAny(['\u2028', '\u2029'], 0, Text.Length) >= 0;

    private bool? _apart;

    /// <summary>
    /// Where the character <paramref name="character"/> of the line <paramref name="line"/>, each from 0, of what the compiler is shown stands in the file; null where the text holds none
    /// there, and of what Vue's tools write of a component that no place of its file says. The prop of a component's model with no name of its own, which they write of themselves, stands where the
    /// model is declared.
    /// </summary>
    public long? At(int line, int character)
        => Made is not null ? (line >= 0 && line < Made.Lines.Count && character >= 0 && Made.Lines.StartOf(line + 1) + character is var made && made <= Made.Text.Length ? (long?)Made.WrittenOf((int)made) ?? (Asked.Shapes.Model is { } model && Made.Text.AsSpan((int)made).StartsWith("modelValue", StringComparison.Ordinal) ? model : (long?)null) : null)
            : line >= 0 && line < Text.LineIndex.Count && character >= 0 && Text.LineIndex.StartOf(line + 1) + character is var at && at <= Text.Length ? at : null;

    /// <summary>The line and the character, each from 0, of the name that says what the component is (<see cref="VueMade.GivesOn"/>); null of one whose own script says it, and of any other file.</summary>
    public (int Line, int Character)? GivesOn => Made?.GivesOn is { } at ? LineOf(Made.Lines, at) : null;

    /// <summary>The line and the character of what the compiler is shown where the name stands that the member there is the value of (<see cref="VueMade.ValueOf"/>); null of any other place.</summary>
    public (int Line, int Character)? ValueAt(int line, int character)
        => Made is not null && line >= 0 && line < Made.Lines.Count && character >= 0 && Made.Lines.StartOf(line + 1) + character is var at && at < Made.Text.Length && Made.ValueOf((int)at) is { } value ? LineOf(Made.Lines, value) : null;

    /// <summary>The line and the character of it, each from 0, where <paramref name="at"/> stands.</summary>
    public (int Line, int Character) LineOf(long at)
    {
        return LineOf(Text.LineIndex, at);
    }

    private static (int Line, int Character) LineOf(CodeLineIndex lines, long at)
    {
        var line = lines.LineAt(at);
        return (line - 1, (int)(at - lines.StartOf(line)));
    }

    /// <summary>
    /// The innermost node whose code holds <paramref name="at"/>: what a declaration the graph gives no node of its own is part of -
    /// a member of a type written in place, a local. Null at the file's top. A step each that begins before it, by halves to it, then up.
    /// </summary>
    public ExtractNode? Around(long at)
    {
        _holders ??= Holders();
        var (low, high) = (0, _spans.Count);

        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _spans[middle].Start <= at ? (middle + 1, high) : (low, middle);
        }

        for (var held = low - 1; held >= 0; held = _holders[held])
        {
            Work.Step();

            if (_spans[held].End > at)
            {
                return Nodes[_spans[held].Node];
            }
        }

        return null;
    }

    private int[]? _holders;

    /// <summary>The place of the span that holds each, among them; -1 of one none holds.</summary>
    private int[] Holders()
    {
        var holders = new int[_spans.Count];
        var open = new Stack<int>();

        for (var at = 0; at < _spans.Count; at++)
        {
            while (open.TryPeek(out var top) && _spans[top].End <= _spans[at].Start)
            {
                open.Pop();
            }

            holders[at] = open.TryPeek(out var held) ? held : -1;
            open.Push(at);
        }

        return holders;
    }
}
