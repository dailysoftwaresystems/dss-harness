using System.Text;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Makes what a file shows others (<see cref="ExtractShape"/>) of the declarations the compiler writes of it, and of the file itself: a link into it stands by the node a declaration is, which the
/// declarations do not say - <c>{ total }</c> made <c>{ total: sum }</c> reads the same there, and is another's -, so where and by what each name they hold may be declared here is of its digest too.
/// </summary>
internal static class TypeScriptShapes
{
    /// <summary>What stands before a name a type's or a literal's member may be declared by.</summary>
    private static readonly HashSet<string> Before = new(StringComparer.Ordinal)
    {
        "{", ",", ";", "}", "*", "get", "set", "async", "static", "readonly", "public", "private", "protected", "override", "abstract", "accessor", "declare",
    };

    /// <summary>What stands after one.</summary>
    private static readonly HashSet<string> After = new(StringComparer.Ordinal) { ":", ",", "}", "(", "?", "!", "=", ";", "<" };

    /// <summary>The shape of <paramref name="file"/>. A step each name of it and of its declarations.</summary>
    /// <param name="file">The file, read.</param>
    /// <param name="markup">Whether it may hold markup.</param>
    /// <param name="declarations">The declarations the compiler writes of it; null where it writes none, or says one cannot be written: what the file shows is then not told.</param>
    /// <param name="seen">What its code takes with no import to say so, by <see cref="ExtractShapeRow.Of"/>'s form.</param>
    /// <param name="everywhere">The files that declare a name to every file, whole, by <see cref="ExtractShapeRow.Of"/>'s form.</param>
    /// <param name="module">The file of the tree a module is, as <paramref name="file"/> or its declarations name it; empty where it is none of the tree's, null where that is not told.</param>
    public static ExtractShape Of(TypeScriptFile file, bool markup, string? declarations, IReadOnlyCollection<string> seen, Func<string, IEnumerable<string>> everywhere, Func<string, string?> module)
    {
        var text = ScanOf(file, markup);
        var clauses = TypeScriptDeclarations.ClausesOf(text);
        var told = clauses.Select(clause => clause.At).ToHashSet();
        var named = clauses.Select(clause => clause.Module).ToHashSet(StringComparer.Ordinal);
        var takes = new SortedSet<string>(StringComparer.Ordinal);
        var always = new List<string>();

        foreach (var clause in clauses)
        {
            Take(clause.Module, clause.Name);
        }

        // One named by no clause - required, imported by a call, or in a comment - is taken whole.
        foreach (var (site, _) in file.Asked.Sites.Where(site => site.Site.Role == JsSiteRole.Module && !(file.Made is null ? told.Contains(site.Site.At - 1) : named.Contains(site.Site.Name))))
        {
            Take(site.Name, string.Empty);

            if (Named(module, site.Name, string.Empty) is { } whole)
            {
                always.Add(whole);
            }
        }

        takes.UnionWith(seen);
        always.AddRange(seen);

        var read = declarations is null ? null : TypeScriptDeclarations.Of(declarations);
        var modules = file.Asked.Sites.Where(site => site.Site.Role == JsSiteRole.Module).Select(site => site.Site.Name).Distinct(StringComparer.Ordinal)
            .Select(name => (Name: name, Path: module(name))).Where(one => !string.IsNullOrEmpty(one.Path)).ToDictionary(one => one.Name, one => one.Path!, StringComparer.Ordinal);

        // What one that is no module declares every file sees, by no name it exports: it moves whole.
        return new ExtractShape(read is null || !TypeScriptImports.IsModule(file.Path, file.Asked.Extract) ? null : RowsOf(file, text, read, clauses, always, everywhere, module), [.. takes])
        {
            Stars = read is { Stars.Count: > 0 } ? [.. read.Stars.Select(module).OfType<string>().Where(path => path.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] : null,
            Modules = modules.Count > 0 ? modules : null,
        };

        void Take(string name, string of)
        {
            if (Named(module, name, of) is { } taken)
            {
                takes.Add(taken);
            }
        }
    }

    /// <summary>The modules the clauses of <paramref name="file"/> name.</summary>
    /// <param name="file">The file, read.</param>
    /// <param name="markup">Whether it may hold markup.</param>
    public static IEnumerable<string> ModulesOf(TypeScriptFile file, bool markup) => TypeScriptDeclarations.ClausesOf(ScanOf(file, markup)).Select(clause => clause.Module);

    /// <summary>The code of <paramref name="file"/>: a component's is what its tools make of it, where each of its names is one of code.</summary>
    private static InterpolatedText ScanOf(TypeScriptFile file, bool markup) => JsLexer.Scan(file.Made is { } made ? CodeText.Of(made.Text) : file.Text, markup);

    /// <summary>What a row holds of <paramref name="name"/> of <paramref name="module"/>; null where it is none of the tree's.</summary>
    private static string? Named(Func<string, string?> module, string of, string name)
        => module(of) switch { null => ExtractShape.Untold, "" => null, { } path => ExtractShape.At(path, name) };

    private static List<ExtractShapeRow> RowsOf(TypeScriptFile file, InterpolatedText text, TypeScriptDeclarations read, IReadOnlyList<(string? As, string Module, long At, string Name)> clauses, IReadOnlyList<string> always, Func<string, IEnumerable<string>> everywhere, Func<string, string?> module)
    {
        var literals = LiteralsIn(text.Scan);
        var declared = read.Rows.Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        var stands = StandingIn(file, text, read.Rows.SelectMany(row => row.Words).ToHashSet(StringComparer.Ordinal));
        var own = clauses.Where(clause => clause.As is not null).DistinctBy(clause => clause.As, StringComparer.Ordinal).ToDictionary(clause => clause.As!, StringComparer.Ordinal);
        var rows = new List<ExtractShapeRow>();
        var code = new TypeScriptCode(text.Scan, Path.GetExtension(file.Path) is ".ts" or ".tsx" or ".mts" or ".cts", name => own.TryGetValue(name, out var clause) ? Named(module, clause.Module, clause.Name) ?? string.Empty : null, declared.Contains, always);

        foreach (var parts in read.Rows.GroupBy(row => row.Name, StringComparer.Ordinal))
        {
            var said = new StringBuilder();
            var of = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var part in parts)
            {
                said.Append(part.Text).Append('\n');

                // The members of a type with no name are from wherever the code that made it has them, which the text does not say.
                if (part.Unnamed == TypeScriptUnnamed.Any || (part.Unnamed == TypeScriptUnnamed.Value && !literals.Contains(part.Name)))
                {
                    of.Add(code.Of(part.Name));
                }

                foreach (var (from, name) in part.Modules)
                {
                    Add(of, Named(module, from, name));
                }

                foreach (var word in part.Words.Order(StringComparer.Ordinal))
                {
                    Work.Step();

                    // A name nothing here declares or takes may be one declared to every file, which the file's own code need not name: the type of what it calls.
                    if (word != parts.Key && !read.Taken.ContainsKey(word) && !declared.Contains(word))
                    {
                        of.UnionWith(everywhere(word));
                    }

                    if (word != parts.Key)
                    {
                        Add(of, read.Taken.TryGetValue(word, out var taken) ? Named(module, taken.Module, taken.Name) : declared.Contains(word) ? word : null);
                    }

                    foreach (var (stand, given) in stands.GetValueOrDefault(word) ?? [])
                    {
                        said.Append(stand).Append('\n');

                        // A member given the value of another name is what that name is.
                        if (given is not null)
                        {
                            Add(of, own.TryGetValue(given, out var clause) ? Named(module, clause.Module, clause.Name) : declared.Contains(given) && given != parts.Key ? given : null);
                        }
                    }
                }
            }

            rows.Add(new ExtractShapeRow(parts.Key, FileContentHash.HalfOf(FileContentHash.OfText(said.ToString())), [.. of]));
        }

        foreach (var (name, (from, given)) in read.Exports)
        {
            var of = from is not null ? Named(module, from, given) : read.Taken.TryGetValue(given, out var taken) ? Named(module, taken.Module, taken.Name) : given;
            rows.Add(new ExtractShapeRow(ExtractShape.Exported(name), FileContentHash.HalfOf(FileContentHash.OfText($"{from}\0{given}")), of is null ? [] : [of]));
        }

        rows.AddRange(code.Rows());
        return rows;

        static void Add(SortedSet<string> to, string? one)
        {
            if (one is not null)
            {
                to.Add(one);
            }
        }
    }

    /// <summary>
    /// The names at the file's top whose value is a literal written there, or whose type is: each member of theirs stands in it - but one a spread takes from another, which is then not told.
    /// </summary>
    private static HashSet<string> LiteralsIn(ScannedText scan)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        for (var at = 0; at < scan.Count; at = scan.Opens(at) ? scan.Past(at) : at + 1)
        {
            Work.Step();

            if (!scan.IsName(at) || !(scan.Is(at - 1, "const") || scan.Is(at - 1, "let") || scan.Is(at - 1, "var")))
            {
                continue;
            }

            if (scan.Is(at + 1, ":"))
            {
                names.Add(scan.Text(at));
            }
            else if (scan.Is(at + 1, "=") && scan.Is(at + 2, "{") && scan.CloseOf(at + 2) is var close
                && (close + 1 >= scan.Count || scan.EndsStatement(close + 1) || (scan.Is(close + 1, "as") && scan.Is(close + 2, "const")) || (scan[close + 1].Kind == ScanTokenKind.Name && scan[close + 1].Line > scan[close].EndLine))
                && !Enumerable.Range(at + 2, close - at - 2).Any(one => scan.Is(one, "...")))
            {
                names.Add(scan.Text(at));
            }
        }

        return names;
    }

    /// <summary>
    /// For each of <paramref name="words"/>, each way the file may declare it: by which node, or in which, a literal's and a type's member among them; with the name whose value it is given. A name read
    /// where one may be declared is taken for one, by which a file may be asked for nothing, and none is missed.
    /// </summary>
    private static Dictionary<string, SortedSet<(string Stand, string? Given)>> StandingIn(TypeScriptFile file, InterpolatedText text, HashSet<string> words)
    {
        var scan = text.Scan;
        var stands = new Dictionary<string, SortedSet<(string, string?)>>(StringComparer.Ordinal);
        var nodes = file.Asked.Places.ToLookup(place => place.At, place => place.Node);
        var givens = file.Asked.Shapes.Given.Values.ToHashSet();
        var tokens = Enumerable.Range(0, scan.Count).Where(at => givens.Contains(scan[at].Start)).ToDictionary(at => scan[at].Start);

        for (var at = 0; at < scan.Count; at++)
        {
            Work.Step();
            var token = scan[at];
            var written = token.Kind == ScanTokenKind.Name ? scan.Text(at) : scan.IsString(token) ? scan.Value(at) : null;

            if (written is null || !words.Contains(written))
            {
                continue;
            }

            var (previous, next) = (at == 0 ? null : scan.Text(at - 1), at + 1 >= scan.Count ? null : scan.Text(at + 1));

            if (!nodes.Contains(token.Start)
                && !(previous == "." && next == "=")
                && !((previous is null || Before.Contains(previous) || scan[at - 1].EndLine != token.Line) && (next is null || After.Contains(next) || scan[at + 1].Line != token.EndLine)))
            {
                continue;
            }

            var said = string.Join('\u0001', nodes[token.Start].Select(node => $"{node}\u0002{file.Nodes[node].Kind}\u0002{file.Nodes[node].SubKind}"));
            var start = token.Kind == ScanTokenKind.Name ? token.Start : token.Start + 1;
            var (given, whole) = file.Asked.Shapes.Given.TryGetValue(start, out var value) && tokens.TryGetValue(value, out var last) ? Chain(last) : (null, null);
            (stands.TryGetValue(written, out var held) ? held : stands[written] = []).Add(($"{written}\0{said}\0{file.Around(token.Start)?.Id}\0{whole}", given));
        }

        return stands;

        // The first name of what ends at a token, by which it is found, and all of it: ns.helper.
        (string Head, string Whole) Chain(int last)
        {
            var first = last;

            while (first >= 2 && scan.Is(first - 1, ".") && scan.IsName(first - 2))
            {
                Work.Step();
                first -= 2;
            }

            return (scan.Text(first), scan.Text(first, last + 1));
        }
    }
}
