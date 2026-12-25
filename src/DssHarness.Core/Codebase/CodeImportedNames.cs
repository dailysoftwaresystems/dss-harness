
namespace DssHarness.Core.Codebase;

/// <summary>
/// What the imports of a file no compiler binds bring it that the graph's links do not say: what each binds a name to, by which
/// what the names its code uses are bound to is told (<see cref="CodeBoundNames"/>), and the modules it imports to run them. An import is no
/// code of a declaration (<see cref="CodeTokens"/>), so a change of one is told by these (<see cref="CodebaseCodeChanges"/>).
/// The work is linear in the file's imports and references.
/// </summary>
/// <param name="extract">The file's extract.</param>
/// <param name="view">The view that links it.</param>
/// <param name="path">The file's path.</param>
internal sealed class CodeImportedNames(FileExtract extract, CodebaseGraphQueries view, string path)
{
    /// <summary>Each import the file makes, with those that stand in for it, in one: by its line, the name that reaches it and the names it shows.</summary>
    private readonly IReadOnlyList<IGrouping<(int Line, string? Prefix, string? Show), ExtractImport>> _imports =
        [.. Work.Each(extract.Imports).GroupBy(import => (import.Line, import.Prefix, Show: import.Binds || import.Show is null ? null : string.Join('\0', import.Show)))];

    /// <summary>Each file its own imports reach, by the line of each that does: what is run before its top by no line of it left out.</summary>
    private readonly ILookup<int, string> _reached = Reached(extract, view, path).SelectMany(step => Work.Each(step.Lines.Distinct()).Select(line => (Line: line, step.To))).ToLookup(one => one.Line, one => one.To);

    /// <summary>The files of <see cref="_reached"/>, by the line and each end of its path an import's may be looked up by (<see cref="Ends"/>), once one is asked for.</summary>
    private ILookup<(int Line, string End), string>? _ending;

    private static IEnumerable<GraphStep> Reached(FileExtract extract, CodebaseGraphQueries view, string path)
    {
        var before = extract.Imports.Where(import => import.Prefix == ExtractImport.BeforeTop).ToList();
        return Work.Each(view.ImportsOf(CodeGraphIds.FileId(path))).Where(step => !before.Any(import => Names(import, step.To)));
    }

    /// <summary>
    /// Each file <paramref name="import"/>, one of <see cref="_imports"/>, reaches by a name of its own, with the first of those that
    /// stand in for it that names it: looked up by the end of what each names, so a line of many imports is gone through once.
    /// </summary>
    private IEnumerable<(string To, ExtractImport By)> At(IGrouping<(int Line, string? Prefix, string? Show), ExtractImport> import)
    {
        _ending ??= _reached.SelectMany(line => line.SelectMany(to => Ends(CodeGraphIds.PathOf(to) ?? string.Empty).Select(end => (Key: (line.Key, end), To: to)))).ToLookup(one => one.Key, one => one.To);

        return import.SelectMany(one => Work.Each(_ending[(import.Key.Line, Ends(Named(one)).Last())]).Where(to => Names(one, to)).Select(to => (To: to, By: one))).DistinctBy(one => one.To, StringComparer.Ordinal);
    }

    /// <summary>The last name of <paramref name="path"/>, and the last two where it has them.</summary>
    private static IEnumerable<string> Ends(string path)
    {
        var last = path.LastIndexOf('/');
        yield return path[(last + 1)..];

        if (last > 0)
        {
            yield return path[(path.LastIndexOf('/', last - 1) + 1)..];
        }
    }

    /// <summary>The path <paramref name="import"/> names, less the steps up it begins with.</summary>
    private static string Named(ExtractImport import) => import.Target.TrimStart('.', '/');

    /// <summary>
    /// What each import of the file binds a name to, every one of them kept: an import, with a text of what it names where it
    /// names no file of the repository, else each file it names - and the one name it shows, where it shows one. Whether it
    /// names a file is told by the import itself: a line of two imports links to a file by one of them.
    /// </summary>
    public IEnumerable<(ExtractImport Import, IReadOnlyList<(string? Outside, string? Path, string? Shown)> Bounds)> Bindings()
    {
        foreach (var line in _imports.Where(import => import.Key.Prefix != ExtractImport.BeforeTop && import.First().Serves is null).GroupBy(import => import.Key.Line))
        {
            var found = line.Select(import => (Import: import, At: At(import).ToList())).ToList();
            var named = found.SelectMany(one => one.At.Select(at => at.To)).ToHashSet(StringComparer.Ordinal);

            // A file reached by a name another file maps is none its import writes: it is one of those of the line that name none.
            var mapped = Work.Each(_reached[line.Key]).Where(to => !named.Contains(to)).ToList();

            foreach (var (import, at) in found)
            {
                var first = import.First();
                var showing = import.FirstOrDefault(one => one.Show is { Count: > 0 }) ?? first;
                List<(string To, ExtractImport By)> files = at.Count > 0 ? at : [.. mapped.Select(to => (to, showing))];

                if (files.Count == 0)
                {
                    var from = $"{first.Form} {first.Target}";
                    yield return (first, first.Prefix is not null ? [($"{from} {string.Join(' ', first.Show ?? [])}", null, null)]
                        : first.Show is { } shows ? [.. shows.Select(show => ((string?)$"{from} {show}", (string?)null, (string?)show))]
                        : [($"{from} *", null, null)]);
                    continue;
                }

                yield return (first, [.. files.SelectMany(file => CodeGraphIds.PathOf(file.To) is not { } path ? []
                    : file.By.Show is { } shows ? shows.Select(show => ((string?)null, (string?)path, (string?)show))
                    : [((string?)null, (string?)path, (string?)null)])]);
            }
        }
    }

    /// <summary>
    /// The modules of the repository the file imports at its top whose names nothing of it uses, by their files' ids: what it
    /// imports to run them, as one that registers what it holds.
    /// </summary>
    public HashSet<string> Run()
    {
        var used = Work.Each(extract.References).SelectMany(Heads).ToHashSet(StringComparer.Ordinal);

        return _imports
            .Where(import => import.Key is { Prefix: { } prefix, Show: null } && prefix != ExtractImport.BeforeTop && !prefix.Contains(':', StringComparison.Ordinal) && !used.Contains(prefix))
            .SelectMany(At).Where(at => at.By.Show is null).Select(at => at.To).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The names <paramref name="reference"/> may be bound by an import through: its qualifier's, the longest first, or its own.</summary>
    private static IEnumerable<string> Heads(ExtractReference reference)
    {
        if (reference.Qualifier is { Link: not null })
        {
            yield break;
        }

        var name = reference.Qualifier?.Name?.Whole() ?? (reference.Qualifier is null ? reference.Name : null);

        for (; name is { Length: > 0 }; name = name.LastIndexOf('.') is var dot and > 0 ? name[..dot] : null)
        {
            Work.Step();
            yield return name;
        }
    }

    /// <summary>Whether <paramref name="import"/>, of a place in the tree, may name the file <paramref name="id"/> is of.</summary>
    private static bool Names(ExtractImport import, string id)
        => CodeGraphIds.PathOf(id) is { } file && Named(import) is var target
            && (file == target || (file.Length > target.Length && file[file.Length - target.Length - 1] == '/' && file.EndsWith(target, StringComparison.Ordinal)));
}
