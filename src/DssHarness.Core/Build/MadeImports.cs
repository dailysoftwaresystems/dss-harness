using System.Diagnostics.CodeAnalysis;

using DssHarness.Core.Codebase.MSBuild;

namespace DssHarness.Core.Build;

/// <summary>An import of a file, as one of the files read writes it.</summary>
/// <param name="path">The file that imports it, whole; none where its place is not told.</param>
/// <param name="names">What it names, as what that is made of; none where nothing tells that.</param>
/// <param name="said">How it is said.</param>
internal sealed class MadeImport(string? path, MadeText? names, Func<string> said)
{
    /// <summary>The file that imports it, whole; none where its place is not told.</summary>
    public string? Path { get; } = path;

    /// <summary>What it names, as what that is made of; none where nothing tells that.</summary>
    public MadeText? Names { get; } = names;

    /// <summary>How it is said.</summary>
    public Func<string> Said { get; } = said;

    /// <summary>Whether where each file it names is was told, and each that is there read, so that it is looked for by its name no more.</summary>
    public bool Placed { get; set; }
}

/// <summary>
/// The files of a tree its projects' files import by another kind of name than those read by themselves
/// (<see cref="IBuildAdapter.DefinitionKinds"/>): <c>&lt;Import Project="eng/common.tasks" /&gt;</c>. MSBuild loads such a file as
/// any other, so it names variables and gives properties values as one does, and is read once an import is found to name it
/// (<see cref="Take"/>). Which it names is told by what its name ends in: what the import writes past its last separator or
/// wildcard; where that is a property's, each value the tree's files write for it; and where it is the answer of a function
/// that answers a path, the argument that path ends in (<see cref="CSharpFunctions.StaticCall.Ends"/>) - so a file one can
/// name is read, though the folder the import looks in is another, which reads more than a build does and never less. One
/// nothing tells so, as any other function's answer, can be any file of the tree's; and one of a kind read by itself, that
/// none read is, is a file beyond the tree that was not found (<see cref="Untold"/>). The file a task says its code is in
/// (<c>&lt;Code Source="eng/Stamp.cs" /&gt;</c>) is told by its name the same way, among another such list: one that is none
/// of the tree's, or of a kind read as a project's file is, can hold anything.
/// </summary>
/// <param name="code">Whether they are the files tasks say their code is in, not those MSBuild loads as it evaluates a project.</param>
/// <remarks>
/// As MSBuild reads an import (dotnet/msbuild main's <c>Evaluator.ExpandAndLoadImportsFromUnescapedImportExpression</c>): each item of
/// its <c>Project</c> a path from its own file's folder, or several by a wildcard. One of an SDK (<c>Sdk</c>) is that SDK's.
/// And as its <c>RoslynCodeTaskFactory</c> reads a task's code: the text of the file <c>Source</c> names, in place of what the
/// <c>Code</c> element holds (its <c>TryLoadTaskBody</c>).
/// Each import, each value and each end is gone through once, as it is found, and each file once, where it is: work linear in
/// what the files write, the tree's files sorted once and only where an import is asked of them.
/// </remarks>
internal sealed class MadeImports(bool code = false)
{
    /// <summary>The name of what nothing tells: no file's text holds it.</summary>
    private const string Nothing = "\0";

    /// <summary>Each value a file writes for each property, as written, with that file, whole; none where its place is not told.</summary>
    private readonly Dictionary<string, List<(string Value, string? Path)>> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each property whose value can end an import's name, with the first import it can.</summary>
    private readonly Dictionary<string, MadeImport> _ending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Those properties, in the order they were found.</summary>
    private readonly List<string> _ended = [];

    /// <summary>How many of those had the values read before them gone through.</summary>
    private int _gone;

    /// <summary>Each end a name was asked of already, from its last character to its first.</summary>
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The files found, to be read, each with the import that names it.</summary>
    private readonly Queue<(string Path, MadeImport Import)> _found = new();

    /// <summary>Each import added, in order.</summary>
    private readonly List<MadeImport> _each = [];

    /// <summary>Each end of an import's name that is one of a kind read by itself, from its last character to its first, with that import.</summary>
    private readonly HashSet<(string Ends, MadeImport Import)> _elsewhere = [];

    /// <summary>The name of each file read beyond the tree (<see cref="Read"/>), from its last character to its first.</summary>
    private readonly SortedSet<string> _beyond = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tree's files, and whether one is of a kind read by itself.</summary>
    private (IEnumerable<string> Files, Func<string, bool> IsRead) _tree = ([], _ => false);

    /// <summary>Each file of the tree of no kind read by itself that none was found to import, by its path from its last character to its first; none before it is asked of.</summary>
    private SortedSet<(string Ends, string Path)>? _files;

    /// <summary>Each file of the tree found, as those are kept.</summary>
    private readonly SortedSet<(string Ends, string Path)> _taken = new(ByEnds);

    /// <summary>
    /// How the first import whose file nothing tells, whatever else gives a property a value, is said: one whose name ends in
    /// what a function no path is read of answers, in any file at all by a wildcard, or in a property a build gives a value
    /// itself (<see cref="MSBuildGlobals.Gives"/>); and, of a task's code, one that names no file of the tree it can be read
    /// in. None where there is none.
    /// </summary>
    public Func<string>? Every { get; private set; }

    /// <summary>Whether an import's name can end in a property's value, so that what gives a property one is asked.</summary>
    public bool Asks => _ended.Count > 0;

    /// <summary>Each import added, in order: those of the tree's files, and of each other file read whose imports are looked for (<see cref="MSBuildBeyond"/>).</summary>
    public IReadOnlyList<MadeImport> Each => _each;

    /// <summary>The files that can be imported.</summary>
    /// <param name="files">The tree's files, each from its root.</param>
    /// <param name="isRead">Whether a file of that name is of a kind read by itself.</param>
    public void Among(IEnumerable<string> files, Func<string, bool> isRead)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(isRead);
        _tree = (files, isRead);
    }

    /// <summary>Adds an import.</summary>
    /// <param name="project">What it names, as written.</param>
    /// <param name="path">The file that imports it, whole; none where its place is not told.</param>
    /// <param name="said">How it is said.</param>
    /// <param name="names">What it names, as what that is made of; none where nothing tells that.</param>
    public void Add(string project, string? path, Func<string> said, MadeText? names)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(said);

        var import = new MadeImport(path, names, said);

        _each.Add(import);
        End(Ending(project, path), import);
    }

    /// <summary>Has <paramref name="file"/>, one beyond the tree, be one that was read, which an import can name.</summary>
    /// <param name="file">The file.</param>
    public void Read(string file) => _beyond.Add(Turned("/" + Path.GetFileName(file)));

    /// <summary>Adds a value a file writes for a property.</summary>
    /// <param name="name">The property.</param>
    /// <param name="value">The value, as written; none where it is an element's, which names no file.</param>
    /// <param name="path">The file that writes it, whole; none where its place is not told.</param>
    public void Give(string name, string? value, string? path)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (value is null)
        {
            return;
        }

        if (!_values.TryGetValue(name, out var values))
        {
            _values[name] = values = [];
        }

        values.Add((value, path));

        if (_ending.TryGetValue(name, out var import))
        {
            End(Ending(value, path), import);
        }
    }

    /// <summary>Takes a file an import names that is of no kind read by itself, once each, as the files read so far tell them.</summary>
    /// <param name="path">The file, from the tree's root.</param>
    public bool Take([NotNullWhen(true)] out string? path)
    {
        path = _found.TryDequeue(out var found) ? found.Path : null;
        return path is not null;
    }

    /// <summary>
    /// How the first import whose file nothing tells is said, every file read: one that names one whatever is read
    /// (<see cref="Every"/>); one whose name ends in a property given a value otherwise; one that a value of the
    /// environment's, or of a file read beyond the tree, has name a file of the tree not read; and one whose name is that of
    /// none read, in the tree or beyond it, though it ends as those that are do, where it is not told where that file is
    /// (<see cref="MadeImport.Placed"/>). None where each is told: a property nothing gives a value has an import name none.
    /// </summary>
    /// <param name="environment">Each value the environment gives a property by its name.</param>
    /// <param name="otherwise">Whether what no file writes gives a property a value too.</param>
    public Func<string>? Untold(Func<string, IEnumerable<string>> environment, Func<string, bool> otherwise)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(otherwise);

        // A value of the environment's can end in nothing that tells, which is then the last of them.
        for (var at = 0; Every is null && at < _ended.Count; at++)
        {
            Work.Step();

            var name = _ended[at];

            if (otherwise(name))
            {
                return _ending[name].Said;
            }

            foreach (var value in environment(name))
            {
                End(MadeText.Writes(value), _ending[name]);
            }
        }

        return Every ?? (_found.TryPeek(out var late) ? late.Import.Said : Unfound()?.Said);
    }

    /// <summary>The first import whose name is that of no file read, and of which it is not told where the file it names is; none where there is none.</summary>
    private MadeImport? Unfound()
    {
        SortedSet<string>? read = null;

        foreach (var (ends, import) in Work.Each(_elsewhere.Where(end => !end.Import.Placed)))
        {
            read ??= new(_beyond.Concat(Work.Each(_tree.Files).Where(_tree.IsRead).Select(file => Turned("/" + Path.GetFileName(file)))), StringComparer.OrdinalIgnoreCase);

            if (read.GetViewBetween(ends, ends + char.MaxValue).Min is null)
            {
                return import;
            }
        }

        return null;
    }

    /// <summary>
    /// What a path written as <paramref name="text"/> ends in: what it is made of, a function that answers a path the argument
    /// that path ends in - the name the nearest file above is looked for by, the last of those joined - and any other what
    /// nothing tells. A step a character.
    /// </summary>
    private static MadeText Ending(string text, string? path)
    {
        var written = new MadeTextWriter();

        foreach (var (mark, part) in CSharpFunctions.ValueParts(text))
        {
            if (mark == '\0' && part is not null)
            {
                written.Write(MSBuildArguments.Unescaped(part));
            }
            else if (mark != '$' || part is null)
            {
                written.Write(MadeText.ValueOf(Nothing));
            }
            else if (CSharpFunctions.PropertyRead(part) is var read && read == CSharpPropertyRead.Value)
            {
                written.Write(Own(part, path));
            }
            else if (read != CSharpPropertyRead.Blank)
            {
                // A separator stands before a file's name that a function answers the path of.
                written.Write('/');

                foreach (var (literal, property) in Answer(part)?.Terms ?? MadeText.ValueOf(Nothing).Terms)
                {
                    written.Write(property is null ? MadeText.Writes(literal) : Own(property, path));
                }
            }
        }

        return written.Take()!;
    }

    /// <summary>The whole value of a property read in a file: that file's own place where it is one of those (<see cref="CSharpPropertyPass.FileOwn"/>).</summary>
    private static MadeText Own(string name, string? path)
        => path is not null && CSharpPropertyPass.OwnOf(name, path) is { } own ? MadeText.Writes(own) : MadeText.ValueOf(name);

    /// <summary>
    /// What the path that the call <paramref name="part"/>, what a <c>$(</c> holds, answers ends in: that argument
    /// (<see cref="CSharpFunctions.StaticCall.Ends"/>), or nothing of a folder; none where it answers none, and where that
    /// argument is made by another call.
    /// </summary>
    private static MadeText? Answer(string part)
    {
        var text = $"$({part})";

        // Past the call nothing but blanks stands, which the expander trims: a member of what it answers is another function.
        if (CSharpFunctions.PropertyCall(text, 0) is not { Open: >= 0, Ends: { } ends } call
            || MSBuildArguments.Each(text, call.Open + 1) is not { Arguments: { } arguments, End: var end }
            || !text.AsSpan(end, text.Length - 1 - end).IsWhiteSpace())
        {
            return null;
        }

        if (ends == CSharpPathEnd.Folder)
        {
            return MadeText.Empty;
        }

        return (ends == CSharpPathEnd.First ? arguments[0] : arguments[^1]) is { } argument ? MadeText.Of(argument, 0, argument.Length) : null;
    }

    /// <summary>
    /// Goes through what each item of a list of names ends in, and what each value of each property one can end in does, those
    /// read here and, as it is read (<see cref="Give"/>), each to come: one after another, however long a line of properties
    /// each made of the next.
    /// </summary>
    private void End(MadeText names, MadeImport import)
    {
        EndEach(names, import);

        while (_gone < _ended.Count)
        {
            var property = _ended[_gone++];

            foreach (var (value, path) in Work.Each(_values.GetValueOrDefault(property) ?? []))
            {
                EndEach(Ending(value, path), _ending[property]);
            }
        }
    }

    /// <summary>Goes through what each item of a list of names ends in: the last of what it is made of, and, as a property can be none, what stands before it.</summary>
    private void EndEach(MadeText names, MadeImport import)
    {
        foreach (var name in names.Items())
        {
            for (var at = name.Terms.Count - 1; at >= 0; at--)
            {
                Work.Step();

                if (name.Terms[at] is { Property: { } property })
                {
                    Follow(property, import);
                    continue;
                }

                EndIn(name.Terms[at].Literal, import);
                break;
            }
        }
    }

    /// <summary>Has each value of <paramref name="property"/> end a name, once; one nothing tells is of any file at once (<see cref="Every"/>).</summary>
    private void Follow(string property, MadeImport import)
    {
        if (property == Nothing || MSBuildGlobals.Gives(property))
        {
            Every ??= import.Said;
            return;
        }

        if (_ending.TryAdd(property, import))
        {
            _ended.Add(property);
        }
    }

    /// <summary>
    /// Finds each file of the tree whose name ends as <paramref name="written"/> does, past its last separator - the whole name
    /// where one stands before it - and past its last wildcard; one that ends in a separator names a folder, and none. One of
    /// a kind read by itself is kept, to be found among all that is read (<see cref="Unfound"/>); of a task's code, it is one
    /// nothing tells, as one that no file of the tree is.
    /// </summary>
    private void EndIn(string written, MadeImport import)
    {
        var from = written.LastIndexOfAny(['/', '\\']) + 1;
        var whole = from > 0;

        if (written.LastIndexOfAny(['*', '?']) is var wild && wild >= from)
        {
            (from, whole) = (wild + 1, false);

            if (from == written.Length)
            {
                Follow(Nothing, import);
                return;
            }
        }

        var name = written[from..].Trim();

        if (name.Length == 0)
        {
            return;
        }

        var ends = Turned(whole ? "/" + name : name);

        if (_tree.IsRead(whole ? name : "_" + name))
        {
            if (code)
            {
                Follow(Nothing, import);
            }
            else
            {
                _elsewhere.Add((ends, import));
            }

            return;
        }

        if (!_asked.Add(ends))
        {
            return;
        }

        _files ??= new(Work.Each(_tree.Files).Where(file => !_tree.IsRead(file)).Select(file => (Turned("/" + file), file)), ByEnds);

        foreach (var file in Work.Each(EndingSo(_files).ToList()))
        {
            _files.Remove(file);
            _taken.Add(file);
            _found.Enqueue((file.Path, import));
        }

        if (code && EndingSo(_taken).Min.Path is null)
        {
            Follow(Nothing, import);
        }

        SortedSet<(string Ends, string Path)> EndingSo(SortedSet<(string Ends, string Path)> files) => files.GetViewBetween((ends, string.Empty), (ends + char.MaxValue, string.Empty));
    }

    /// <summary>The order of files by what their paths end in, in any letter case, then by those paths.</summary>
    private static Comparer<(string Ends, string Path)> ByEnds { get; } = Comparer<(string Ends, string Path)>.Create(
        (one, other) => string.Compare(one.Ends, other.Ends, StringComparison.OrdinalIgnoreCase) is var by && by != 0 ? by : string.CompareOrdinal(one.Path, other.Path));

    /// <summary>A text from its last character to its first.</summary>
    private static string Turned(string text) => string.Create(text.Length, text, (turned, from) =>
    {
        from.CopyTo(turned);
        turned.Reverse();
    });
}
