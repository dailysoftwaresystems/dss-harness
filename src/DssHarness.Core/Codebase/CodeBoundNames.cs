using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What the names the declarations of files no compiler binds use are bound to by the imports of their files, whatever the file
/// calls each: what is outside the repository, by what the import names, which no link of the graph says; and what a file
/// of the repository holds, by the declarations it is. A name is followed through each file of the
/// repository that passes it on - one a module imports is a name of the module's too, and one a file exports from another,
/// its namespace among them, is that file's - to where it is declared, or to the imports that name what is outside. A name several
/// imports bind, as one tried and the one it falls back to, is each of theirs: a set, two of which are compared whole, though
/// the graph's one link of such a name is to candidates, or to the first that shows it. What an import that takes every name gives a file is told of no name it uses itself,
/// which may be the language's own; of one another file imports by name, it is.
/// </summary>
/// <remarks>
/// Each file's imports are read once, and each name of a file followed once however many names come to it, those that pass
/// one another on among them (<see cref="Components"/>): the work is linear in the imports and the references of the files asked of and of
/// those they come to.
/// </remarks>
/// <param name="view">The view that links the files.</param>
/// <param name="extractOf">The extract of a file as that view has it; null where it has none.</param>
/// <param name="nowOf">The id now of what has an id in that view, a file's among them: by what names of two views are told alike where code only moved.</param>
internal sealed class CodeBoundNames(CodebaseGraphQueries view, Func<string, FileExtract?> extractOf, Func<string, string> nowOf)
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    private readonly Dictionary<string, FileNames?> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<Place, IReadOnlySet<string>> _named = [];

    /// <summary>A name looked for in a file.</summary>
    /// <param name="Path">The file.</param>
    /// <param name="Name">The name as code writes it, what it reaches through it after it.</param>
    /// <param name="Own">Whether the file's own code writes it, which what it only exports is no name of; else another file takes it from this one.</param>
    private readonly record struct Place(string Path, string Name, bool Own);

    /// <summary>What one import binds a name to: what is outside the repository, or a file of it.</summary>
    /// <param name="Outside">What the import names, where it names no file of the repository.</param>
    /// <param name="Path">The file it names, where it names one.</param>
    /// <param name="Shown">The name of that file's it is; null where it is the file itself.</param>
    private sealed record Bound(string? Outside, string? Path, string? Shown)
    {
        /// <summary>Whether the import takes every name, so may give the file none of this one.</summary>
        public bool Star { get; init; }
    }

    /// <summary>What a file's imports bind.</summary>
    /// <param name="Own">What its own code reaches, by the name.</param>
    /// <param name="Passed">What the files that import it reach through it, by the name.</param>
    /// <param name="OwnStars">The imports that take every name, for its own code.</param>
    /// <param name="PassedStars">The same, for the files that import it.</param>
    /// <param name="Declared">The names it declares itself.</param>
    /// <param name="Tops">The ids of what it declares in no type and no member, by each name an import takes it by.</param>
    private sealed record FileNames(ILookup<string, Bound> Own, ILookup<string, Bound> Passed, IReadOnlyList<Bound> OwnStars, IReadOnlyList<Bound> PassedStars, IReadOnlySet<string> Declared, ILookup<string, string> Tops)
    {
        /// <summary>The files it passes on whole (<see cref="PassesWhole"/>).</summary>
        public IReadOnlySet<string> Whole { get; } = Work.Each(Passed.SelectMany(bound => bound).Where(bound => bound.Shown is null).Concat(PassedStars)).Select(bound => bound.Path).OfType<string>().ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>What the names each declaration of the file at <paramref name="path"/> uses are bound to by an import, each with the name, by the declaration's id; none where the view has no such file.</summary>
    /// <param name="path">A file's path.</param>
    public IReadOnlyDictionary<string, HashSet<(string Name, string To)>> Of(string path)
    {
        var used = new Dictionary<string, HashSet<(string Name, string To)>>(StringComparer.Ordinal);

        if (extractOf(path) is not { } extract)
        {
            return used;
        }

        var written = Work.Each(extract.References).Select(reference => (From: reference.From.Whole(), Name: Written(reference)))
            .Where(one => one.Name is not null)
            .Select(one => (one.From, At: new Place(path, one.Name!, Own: true)))
            .Distinct()
            .ToList();

        Follow(written.Select(one => one.At));

        foreach (var (from, at) in written)
        {
            if (_named[at] is { Count: > 0 } named)
            {
                (used.TryGetValue(from, out var its) ? its : used[from] = []).UnionWith(named.Select(to => (at.Name, to)));
            }
        }

        return used;
    }

    /// <summary>
    /// What the file at <paramref name="path"/> passes on of its imports to the files that import it, a text for each
    /// name and what it is, and for each import that takes every name.
    /// </summary>
    /// <param name="path">A file's path.</param>
    public IReadOnlySet<string> PassedBy(string path)
    {
        if (NamesOf(path) is not { } names)
        {
            return None;
        }

        var passed = names.Passed.Select(name => new Place(path, name.Key, Own: false)).ToList();
        Follow(passed);

        return passed.SelectMany(at => _named[at].Select(named => $"{at.Name}\0{named}"))
            .Concat(names.PassedStars.Select(star => $"\0{star.Outside ?? FileNow(star.Path!)}"))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether the file at <paramref name="path"/> passes the file at <paramref name="from"/> on whole - as a module it imports, or by
    /// an import that takes every name of it - so that what that one passes on is reached through it by names no import of it writes.
    /// </summary>
    /// <param name="path">A file's path.</param>
    /// <param name="from">A file it imports.</param>
    public bool PassesWhole(string path, string from) => NamesOf(path) is { } names && names.Whole.Contains(from);

    /// <summary>Tells what each of <paramref name="places"/> is, and each place it is followed through, once each.</summary>
    private void Follow(IEnumerable<Place> places)
    {
        foreach (var alike in Components.Of(places.Where(place => !_named.ContainsKey(place)), at => Bounds(at).Select(Next).OfType<Place>().Where(next => !_named.ContainsKey(next))).ToList())
        {
            var members = alike.ToHashSet();
            var named = Work.Each(alike.SelectMany(Declarations)).ToHashSet(StringComparer.Ordinal);

            foreach (var (bound, next) in alike.SelectMany(at => Bounds(at).Select(one => (one.Bound, Next(one)))))
            {
                Work.Step();

                if (bound.Outside is { } outside)
                {
                    named.Add(outside);
                }
                else if (next is not { } place)
                {
                    named.Add(FileNow(bound.Path!));
                }
                else if (!members.Contains(place))
                {
                    // A name the file it is taken from says nothing of is that file's still, but of an import that takes every name.
                    if (_named[place] is { Count: 0 } && !bound.Star)
                    {
                        named.Add($"{FileNow(place.Path)}\0{place.Name}");
                    }

                    named.UnionWith(_named[place]);
                }
            }

            foreach (var at in alike)
            {
                _named[at] = named;
            }
        }
    }

    /// <summary>What the name at <paramref name="at"/> is bound to, each with what is written after the bound name: by the longest of its names an import binds, else by the imports that take every name, where the file declares none so named.</summary>
    private IEnumerable<(Bound Bound, string After)> Bounds(Place at)
    {
        if (NamesOf(at.Path) is not { } names)
        {
            yield break;
        }

        var by = at.Own ? names.Own : names.Passed;

        for (var head = at.Name; head.Length > 0; head = head.LastIndexOf('.') is var dot and > 0 ? head[..dot] : string.Empty)
        {
            Work.Step();

            if (by.Contains(head))
            {
                foreach (var bound in by[head])
                {
                    yield return (bound, at.Name.Length > head.Length ? at.Name[(head.Length + 1)..] : string.Empty);
                }

                yield break;
            }
        }

        if (names.Declared.Contains(at.Name.IndexOf('.', StringComparison.Ordinal) is > 0 and var first ? at.Name[..first] : at.Name))
        {
            yield break;
        }

        foreach (var star in at.Own ? names.OwnStars : names.PassedStars)
        {
            yield return (star.Path is null ? star : star with { Shown = at.Name, Star = true }, string.Empty);
        }
    }

    /// <summary>
    /// What the name at <paramref name="at"/>, one another file takes, is declared as by the file it is looked for in: each declaration
    /// it begins with, by its id now, with what is reached through it; none where an import binds it there instead, and of a name a file's
    /// own code writes, whose links say what of the file it is.
    /// </summary>
    private IEnumerable<string> Declarations(Place at)
    {
        if (at.Own || NamesOf(at.Path) is not { } names || Bounds(at).Any())
        {
            return [];
        }

        var head = at.Name.IndexOf('.', StringComparison.Ordinal) is > 0 and var dot ? at.Name[..dot] : at.Name;
        return names.Tops[head].Select(id => nowOf(id) + at.Name[head.Length..]);
    }

    private string FileNow(string path) => nowOf(CodeGraphIds.FileId(path));

    /// <summary>The place a name bound so is looked for next; null where it is outside, or is the file itself.</summary>
    private static Place? Next((Bound Bound, string After) at)
    {
        var name = at.Bound.Shown is { } shown ? at.After.Length > 0 ? $"{shown}.{at.After}" : shown : at.After;
        return at.Bound.Path is { } path && name.Length > 0 ? new Place(path, name, Own: false) : null;
    }

    private FileNames? NamesOf(string path)
        => _files.TryGetValue(path, out var known) ? known : _files[path] = extractOf(path) is { } extract ? Read(extract, path) : null;

    private FileNames Read(FileExtract extract, string path)
    {
        var (own, passed) = (new List<(string Name, Bound Bound)>(), new List<(string Name, Bound Bound)>());
        var (ownStars, passedStars) = (new List<Bound>(), new List<Bound>());

        foreach (var (import, bounds) in new CodeImportedNames(extract, view, path).Bindings())
        {
            foreach (var (outside, to, shown) in Work.Each(bounds))
            {
                var bound = new Bound(outside, to, shown);
                var name = import.Prefix ?? shown;

                // One that takes every name says nothing of which: of what is outside, only a name another file asks this one for is it.
                if (name is null)
                {
                    if (import is { Published: true } or { Export: true, Show: null })
                    {
                        if (!import.Export && outside is null)
                        {
                            ownStars.Add(bound);
                        }

                        if (import.Export || import.Reexports)
                        {
                            passedStars.Add(bound);
                        }
                    }

                    continue;
                }

                if (!import.Export)
                {
                    own.Add((name, bound));
                }

                if (import.Export || import.Reexports)
                {
                    passed.Add((name, bound));
                }
            }
        }

        var holding = Work.Each(extract.Nodes).Where(node => node.Kind is CodeNodeKinds.Type or CodeNodeKinds.Member).Select(node => node.Id).ToHashSet();

        return new FileNames(
            own.Distinct().ToLookup(one => one.Name, one => one.Bound, StringComparer.Ordinal),
            passed.Distinct().ToLookup(one => one.Name, one => one.Bound, StringComparer.Ordinal),
            ownStars,
            passedStars,
            Work.Each(extract.Nodes).Select(node => node.Name).ToHashSet(StringComparer.Ordinal),
            Work.Each(extract.Nodes).Where(node => node.Parent is null || !holding.Contains(node.Parent))
                .SelectMany(node => Work.Each((node.Exports ?? []).Prepend(node.Name).Distinct(StringComparer.Ordinal)).Select(name => (Name: name, Id: node.Id.Whole())))
                .ToLookup(one => one.Name, one => one.Id, StringComparer.Ordinal));
    }

    /// <summary>The names <paramref name="reference"/> writes, its qualifier's and its own; null where what it is reached through has no name.</summary>
    private static string? Written(ExtractReference reference)
        => reference.Qualifier is not { } qualifier ? reference.Name
            : qualifier.Link is null && qualifier.Name?.Whole() is { Length: > 0 } names ? $"{names}.{reference.Name}"
            : null;
}
