using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>What an answer of the graph is asked of, by which what may be missing from it is told (<see cref="CodebaseGraphNotBound.Of"/>).</summary>
/// <param name="Language">The language of the node asked of, by its implementation's name (<see cref="CodebaseGraphNotBound.LanguageOf"/>); null where code of any language may name it.</param>
internal sealed record GraphNotBoundAsk(string? Language)
{
    /// <summary>The names asked of, as code writes them: files not bound that write one are told. None where no name is asked, or where the answer searches those files by text.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>The name and the language of each node a walk went on from, beside those asked of: what names one adds to the answer alike.</summary>
    public IReadOnlyList<(string Name, string? Language)> Walked { get; init; } = [];

    /// <summary>The nodes what reaches them is asked of, by id: one a type met by its shape may stand for is told (<see cref="CodebaseAffectedIndex.ShapesOf"/>). None where the answer is of what a node names.</summary>
    public IReadOnlyList<string> Reached { get; init; } = [];

    /// <summary>Whether a file is one the answer may give a place of; every file where it is null.</summary>
    public Func<string, bool>? Holds { get; init; }

    /// <summary>Whether the asker's reads reach a file: one they do not is counted, and not named.</summary>
    public required Func<string, bool> MayRead { get; init; }

    /// <summary>Whether the answer gives declarations alone, which a file read and bound to nothing holds as any other does.</summary>
    public bool Declarations { get; init; }

    /// <summary>Whether the answer gives none: then files bound to nothing are told that write no name asked of, too.</summary>
    public bool IsNone { get; init; }
}

/// <summary>
/// What of a view may name a node and is not bound, or was not read, so that an answer that gives none, or some, says so and is never taken for the whole - and says it only where
/// it could change that answer. Told always, of the languages that may name the node and of the files the answer may give: what hides a use that no file writes the name of - each lack of a
/// language's resolver (<see cref="CodebaseAffectedIndex.Lacking"/>), and each reason files are bound in part (<see cref="CodeGraphResolverMarks.PartlyBound"/>), as a build without what its
/// generators write -; each file given to no implementation (<see cref="CodebaseGraphQueries.Untold"/>); and what writes the very name and is bound to nothing
/// (<see cref="CodeGraphResolverMarks.Unbound"/>) or in error there; and a member of a type a class meets by its shape, through which a node asked of may be reached. What an <c>#if</c> no build takes writes the name in is told too (<see cref="FileExtract.LeftOut"/>). A macro's name counts as that of what its text names. Files bound to nothing that write none are told where the answer is none, in one line. Each reason is said once,
/// with how many files and the first of them. The one owner of what every answer says of it. The files are read of the view once; an ask reads those not bound, and those that write its names.
/// </summary>
internal sealed class CodebaseGraphNotBound
{
    /// <summary>How many files a reason names, the first by path; the others are counted.</summary>
    private const int Named = 3;

    private readonly CodebaseGraphQueries _queries;
    private readonly Lazy<IReadOnlyList<Lacked>> _lacks;
    private readonly Lazy<IReadOnlyList<(string Path, string Why)>> _alone;
    private readonly Lazy<HashSet<string>> _alonePaths;
    private readonly Lazy<IReadOnlyList<(string Path, string Why)>> _partly;
    private readonly ConcurrentDictionary<string, IReadOnlySet<string>?> _families = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _hiding = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _hasAlone = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _written = new(StringComparer.Ordinal);

    /// <summary>A lack, with the languages of its files, the files an ask reaches it by, and whether it is of code no implementation reads.</summary>
    private sealed record Lacked(GraphLacking Lacking, IReadOnlySet<string> Languages, IReadOnlyList<string> Reached, bool IsUnread);

    /// <summary>Reads nothing until it is first asked.</summary>
    /// <param name="queries">The view.</param>
    public CodebaseGraphNotBound(CodebaseGraphQueries queries)
    {
        _queries = queries;
        _lacks = new(() => [.. queries.Affecting.Lacking.Select(lack =>
        {
            var unread = lack.Files.Where(file => queries.Affecting.UnreadLanguageOf(file) is not null).ToList();
            return new Lacked(lack, Work.Each(lack.Files).Select(file => queries.FileAt(file)?.Language).OfType<string>().ToHashSet(StringComparer.Ordinal), [.. lack.Files, .. unread.SelectMany(CodeOf)], unread.Count > 0);
        })]);
        _alone = new(() =>
        {
            var lacking = _lacks.Value.SelectMany(lack => lack.Lacking.Files).ToHashSet(StringComparer.Ordinal);
            return Marked(GraphFileAnswers.Unbound, CodeGraphResolverMarks.Unbound, path => !lacking.Contains(path));
        });
        _alonePaths = new(() => _alone.Value.Select(file => file.Path).ToHashSet(StringComparer.Ordinal));
        _macros = new(Macros);
        _partly = new(() => Marked(GraphFileAnswers.PartlyBound, CodeGraphResolverMarks.PartlyBound, _ => true));
    }

    /// <summary>The files, by path, that hold a mark of <paramref name="kind"/>, each once with each reason it gives.</summary>
    private List<(string Path, string Why)> Marked(GraphFileAnswers holding, string kind, Func<string, bool> taken)
        => [.. Work.Each(_queries.Answering(holding)).Where(taken)
            .SelectMany(path => _queries.MarksIn(path).Where(mark => mark.Kind == kind).Select(mark => (Path: path, mark.Why)).Distinct())
            .OrderBy(file => file.Path, StringComparer.Ordinal)];

    /// <summary>The files a project file whose code no implementation reads is built of by where they stand (<see cref="ICodeGraphExtractor.UnreadFilesOf"/>).</summary>
    private IEnumerable<string> CodeOf(string project)
    {
        var folder = CodeGraphIds.DirectoryOf(project);
        var endings = _queries.Affecting.ReadersOf(project).SelectMany(reader => reader.UnreadFilesOf(project)).ToList();
        return Work.Each(_queries.Files.Keys).Where(path => (folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.Ordinal)) && endings.Exists(ending => path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The language whose code, and that of those that share its names, may name a node: its own, a file's as the view holds it; null where code of any may - a project, a key.</summary>
    public string? LanguageOf(string id, string kind, string? subKind, string path)
        => kind == CodeNodeKinds.File ? _queries.FileAt(path)?.Language
            : kind == CodeNodeKinds.Project || subKind == CodeSubKinds.Key ? null
            : CodebaseAffectedIndex.LanguageOf(id);

    /// <summary>What is bound to nothing for a tool that lacked, each language, or its project, once: what a pack made of the whole view names, whose reader is told why by each answer.</summary>
    public IReadOnlyList<string> Lacks(Func<string, bool> mayRead)
        => [.. _lacks.Value.Where(lack => Reads(lack, mayRead)).Select(lack => ReportText.Printable(lack.Lacking.Lack.Of)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Whether a node no caller is known of may yet have one: something hides a use of its language without its name, or a file bound to nothing, or code no build compiles, writes it; or code may run it by no
    /// name (<see cref="IsRunUnnamed"/>) and a file is bound to nothing. No file is read for it but the node's own, for each card of a node with no caller asks it.
    /// </summary>
    public bool MayHide(string id, string kind, string? subKind, string path, string name)
    {
        var language = LanguageOf(id, kind, subKind, path);
        var hiding = _hiding.GetOrAdd(language ?? string.Empty, _ =>
        {
            var family = FamilyOf(language);
            return _lacks.Value.Any(lack => IsOf(family, lack)) || _partly.Value.Any(file => IsOf(family, file.Path)) || _queries.Untold.Any(file => IsOf(family, file));
        });

        return hiding || _queries.Affecting.ShapesOf(id) is not null || _queries.UntoldUses(id).Count > 0 || _written.GetOrAdd($"{language}\n{name}", _ =>
        {
            var family = FamilyOf(language);
            return (_alone.Value.Count > 0 && _queries.FilesNaming(name).Any(file => _alonePaths.Value.Contains(file) && IsOf(family, file))) || _queries.FilesLeavingOut(name).Any(file => IsOf(family, file));
        }) || (HasAlone(language) && IsRunUnnamed(id));
    }

    /// <summary>Whether a file whose code may name what one of <paramref name="language"/> declares is bound to nothing.</summary>
    private bool HasAlone(string? language)
        => _hasAlone.GetOrAdd(language ?? string.Empty, _ =>
        {
            var family = FamilyOf(language);
            return _alone.Value.Any(file => IsOf(family, file.Path));
        });

    /// <summary>What <paramref name="ask"/>'s answer may miss, a line each reason, with what to do about it; none where nothing could add to it.</summary>
    public IReadOnlyList<string> Of(GraphNotBoundAsk ask)
    {
        var family = FamilyOf(ask.Language);

        // What a walk reached of another language is named by that one's code too; a document or a project it reached says nothing of who may.
        if (family is not null)
        {
            family = ask.Walked.Select(one => one.Language).Distinct(StringComparer.Ordinal).Select(FamilyOf).OfType<IReadOnlySet<string>>().Prepend(family).SelectMany(languages => languages).ToHashSet(StringComparer.Ordinal);
        }

        bool Held(string path) => ask.Holds?.Invoke(path) != false;
        bool MayName(string path) => Held(path) && IsOf(family, path);

        var lacks = _lacks.Value.Where(lack => (!ask.Declarations || lack.IsUnread) && IsOf(family, lack) && lack.Reached.Any(Held)).ToList();
        var said = lacks.Where(lack => Reads(lack, ask.MayRead)).Select(lack => $"{lack.Lacking.Lack.Said} ({ReportText.Counted(lack.Lacking.Files.Count, "file")})").ToList();

        if (lacks.Count > said.Count)
        {
            said.Add($"{ReportText.Counted(lacks.Count - said.Count, "project")} your reads do not reach {(lacks.Count - said.Count == 1 ? "is" : "are")} bound to nothing");
        }

        if (!ask.Declarations)
        {
            said.AddRange(Grouped(_partly.Value.Where(file => MayName(file.Path)), CodeGraphResolverMarks.Said(CodeGraphResolverMarks.PartlyBound), ask.MayRead));
            said.AddRange(Writing(ask with { Names = [.. WithMacros(ask.Names.Concat(ask.Walked.Select(one => one.Name)))], IsNone = ask.IsNone || ask.Reached.Any(IsRunUnnamed) }, MayName));
            said.AddRange(ByShape(ask));
            said.AddRange(Untold(ask));
        }

        said.AddRange(Grouped(
            _queries.Untold.Where(MayName).Select(path => (path, Why: $"{_queries.FileAt(path)!.State}{(_queries.FileAt(path)!.Why is { } why ? $": {why}" : string.Empty)}")),
            "not read",
            ask.MayRead));
        return said;
    }

    /// <summary>The first macro asked of some use of which nothing tells (<see cref="CodebaseGraphQueries.UntoldUses"/>), with why and how many more there are; nothing where there is none.</summary>
    private IEnumerable<string> Untold(GraphNotBoundAsk ask)
    {
        var untold = Work.Each(ask.Reached).Distinct(StringComparer.Ordinal).Select(id => (Id: id, Uses: _queries.UntoldUses(id))).Where(node => node.Uses.Count > 0).ToList();

        if (untold.Count == 0)
        {
            yield break;
        }

        var (node, uses) = untold.Find(one => ask.MayRead(one.Uses[0].Path)) is { Id: not null } read ? read : untold[0];
        var more = untold.Count > 1 ? $" (and {ReportText.Counted(untold.Count - 1, "macro")} more)" : string.Empty;

        yield return ask.MayRead(uses[0].Path)
            ? $"'{ReportText.Printable(_queries.PartsOf(node)[0].Node.Name)}' of {ReportText.Printable(uses[0].Path)}{more}: {ReportText.Printable(uses[0].Mark.Why)}"
            : $"{ReportText.Counted(untold.Count, "macro")} your reads do not reach may be used where nothing says";
    }

    /// <summary>The first node asked of that a type met by its shape may stand for, with a member of that type and how many more nodes there are; nothing where there is none.</summary>
    private IEnumerable<string> ByShape(GraphNotBoundAsk ask)
    {
        var shaped = ask.Reached.Distinct(StringComparer.Ordinal).Select(id => (Id: id, Shapes: _queries.Affecting.ShapesOf(id))).Where(node => node.Shapes is not null).ToList();

        if (shaped.Count == 0)
        {
            yield break;
        }

        var (node, shapes) = shaped.Find(one => ask.MayRead(Declared(one.Shapes!.Value.First).Path)) is { Id: not null } read ? read : shaped[0];
        var (path, name) = Declared(shapes!.Value.First);

        yield return $"'{ReportText.Printable(Declared(node).Name)}'{(shaped.Count > 1 ? $", and {ReportText.Counted(shaped.Count - 1, "node")} more," : string.Empty)} may be reached through "
            + (ask.MayRead(path) ? $"{CodebaseAffectedIndex.ShapeSaid(name, shapes.Value.Count)} in {ReportText.Printable(path)}" : "a type your reads do not reach")
            + ": a class stands in for a type that has its members without naming it, and no compiler says which do";

        (string Path, string Name) Declared(string id) => _queries.PartsOf(id).Select(part => (part.Path, part.Node.Qualified.Whole())).First();
    }

    /// <summary>
    /// <paramref name="names"/>, and the name of each macro of what a file bound to nothing includes whose text writes one of them, or another such macro's: such a file may use the node and write no
    /// name of its. By the names alone, for no compiler says what a macro's text means but where it is used.
    /// </summary>
    private IEnumerable<string> WithMacros(IEnumerable<string> names) => Walk.Visit(names, name => name, name => _macros.Value[name], comparer: StringComparer.Ordinal);

    /// <summary>The macros, by each name their text writes, of the files bound to nothing whose includes are text and of each file those include, any number of them down: each file read once a view.</summary>
    private ILookup<string, string> Macros()
        => Walk.Visit(_alone.Value.Select(file => file.Path).Where(IncludesText), path => path,
                path => _queries.Steps(CodeGraphIds.FileId(path), [(GraphSide.Out, CodeEdgeKinds.Imports)]).Select(step => CodeGraphIds.PathOf(step.To)).OfType<string>().Where(IncludesText), comparer: StringComparer.Ordinal)
            .SelectMany(path =>
            {
                var extract = _queries.ExtractOf(path);
                var macros = Work.Each(extract?.Nodes ?? []).Where(node => node.Textual).DistinctBy(node => node.Id).ToDictionary(node => node.Id, node => node.Name);
                return macros.Count == 0 ? [] : Work.Each(extract!.References).Where(reference => macros.ContainsKey(reference.From)).Select(reference => (Written: reference.Name, Macro: macros[reference.From]));
            })
            .Distinct().ToLookup(macro => macro.Written, macro => macro.Macro, StringComparer.Ordinal);

    private bool IncludesText(string path) => _queries.FileAt(path)?.Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language)?.IncludesText == true;

    private readonly Lazy<ILookup<string, string>> _macros;

    /// <summary>Whether code that runs <paramref name="id"/> may write no name of it, as its language says (<see cref="ICodeGraphExtractor.RunsUnnamed"/>).</summary>
    private bool IsRunUnnamed(string id)
        => CodeGraphExtractors.OfThisBuild.Find(CodebaseAffectedIndex.LanguageOf(id)) is { } language && _queries.PartsOf(id).Any(part => language.RunsUnnamed(part.Node));

    /// <summary>What writes a name asked of and is bound to nothing, or in error there, each reason once; and, where the answer is none, how many files bound to nothing write none.</summary>
    private IEnumerable<string> Writing(GraphNotBoundAsk ask, Func<string, bool> mayName)
    {
        // Told by the files that write each name, none of them read but one that holds a place in error.
        var names = ask.Names.Concat(ask.Walked.Select(one => one.Name)).Distinct(StringComparer.Ordinal).ToList();
        var writing = names.SelectMany(name => _queries.FilesNaming(name).Where(mayName).Select(path => (Path: path, Name: name))).ToLookup(file => file.Path, file => file.Name, StringComparer.Ordinal);
        var alone = _alone.Value.Where(file => mayName(file.Path)).ToList();
        var name = names.Count > 1 ? "a name this answer reaches" : ReportText.Listed(names.Select(name => $"'{ReportText.Printable(name)}'"), "or");

        foreach (var line in Grouped(alone.Where(file => writing.Contains(file.Path)), $"{CodeGraphResolverMarks.Said(CodeGraphResolverMarks.Unbound)}, writing {name}", ask.MayRead))
        {
            yield return line;
        }

        var inError = writing.Where(file => !_alonePaths.Value.Contains(file.Key))
            .Select(file => (Path: file.Key, Names: file, Marks: _queries.MarksIn(file.Key).Where(mark => CodeGraphResolverMarks.IsOne(mark.Kind) && !CodeGraphResolverMarks.IsWholeFile(mark.Kind)).ToList()))
            .Where(file => file.Marks.Count > 0).OrderBy(file => file.Path, StringComparer.Ordinal).ToList();
        var asked = inError.SelectMany(file => file.Names).Distinct(StringComparer.Ordinal).ToList();
        var lines = asked.SelectMany(_queries.Writing).ToHashSet();
        var unbound = _queries.UnboundNaming(asked);
        var places = inError.Where(file => unbound.Contains(file.Path))
            .SelectMany(file => file.Marks.Where(mark => lines.Contains((file.Path, mark.Line))).Select(mark => (file.Path, mark.Line, mark.Kind, mark.Why)).Distinct()).ToList();

        foreach (var kind in places.GroupBy(place => place.Kind, StringComparer.Ordinal))
        {
            foreach (var line in Grouped(kind.Select(place => (place.Path, place.Why)), $"{CodeGraphResolverMarks.Said(kind.Key)} where {name} is written", ask.MayRead))
            {
                yield return line;
            }
        }

        // Never what a build runs, so no test of it is chosen; but it is there, and a change of the node breaks it for whoever builds it.
        foreach (var line in Grouped(names.SelectMany(_queries.FilesLeavingOut).Where(mayName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(path => (path, Why: "an #if leaves it out")), $"hold code no build compiles, writing {name}", ask.MayRead))
        {
            yield return line;
        }

        // One that writes no name may yet run the node in a way nothing here tells: said where the answer is none, or the node is one code runs with no name.
        if (ask.IsNone && alone.Where(file => !writing.Contains(file.Path)).Select(file => file.Path).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } others)
        {
            var first = others.FirstOrDefault(ask.MayRead);
            yield return $"{ReportText.Counted(others.Count, "file")} no build binds {(name.Length == 0 ? "may name it" : $"write no {(names.Count > 1 ? name[2..] : name)}")}{(first is null ? string.Empty : $" ({ReportText.Printable(first)}{(others.Count > 1 ? ", ..." : string.Empty)})")}";
        }
    }

    /// <summary>Each reason of <paramref name="files"/> once: how many files it is of, the first of those the reads reach, <paramref name="what"/> they are, and why.</summary>
    private static IEnumerable<string> Grouped(IEnumerable<(string Path, string Why)> files, string what, Func<string, bool> mayRead)
        => files.GroupBy(file => file.Why, file => file.Path, StringComparer.Ordinal).SelectMany(reason =>
        {
            var paths = reason.Distinct(StringComparer.Ordinal).ToList();
            var read = paths.Where(mayRead).ToList();
            var hidden = paths.Count - read.Count;
            var named = string.Join(", ", read.Take(Named).Select(ReportText.Printable)) + (read.Count > Named ? ", ..." : string.Empty);

            // A reason may name the file it is of: one the reads do not reach is counted alone.
            string[] said =
            [
                .. read.Count == 0 ? [] : (string[])[$"{ReportText.Counted(read.Count, "file")} {(what.StartsWith("is ", StringComparison.Ordinal) && read.Count > 1 ? $"are {what[3..]}" : what)}: {ReportText.Printable(reason.Key)} ({named})"],
                .. hidden == 0 ? [] : (string[])[$"{ReportText.Counted(hidden, "file")} your reads do not reach {(what.StartsWith("is ", StringComparison.Ordinal) && hidden > 1 ? $"are {what[3..]}" : what)}"],
            ];
            return said;
        });

    /// <summary>Whether the reads reach what a lack names: its project, and else a file of it.</summary>
    private static bool Reads(Lacked lack, Func<string, bool> mayRead) => lack.Lacking.Lack.Project is { } project ? mayRead(project) : lack.Lacking.Files.Any(mayRead);

    private static bool IsOf(IReadOnlySet<string>? family, Lacked lack) => family is null || lack.Languages.Overlaps(family);

    /// <summary>Whether the file at <paramref name="path"/> is of a language of <paramref name="family"/>, by its entry or, where none read it, by its name; one no language claims may be of any.</summary>
    private bool IsOf(IReadOnlySet<string>? family, string path)
        => family is null || (_queries.FileAt(path)?.Language is { } language ? family.Contains(language)
            : _queries.Affecting.ReadersOf(path) is not { Count: > 0 } readers || readers.Any(reader => family.Contains(reader.Language)));

    /// <summary>
    /// The languages whose code may name what one of <paramref name="language"/> declares: those that share its names (<see cref="CodeGraphExtractors.Naming"/>), and that of the project files that say
    /// what builds them (<see cref="ICodeGraphExtractor.BuiltBy"/>), which say what a whole project lacks. Null, every language, where no resolver binds it.
    /// </summary>
    private IReadOnlySet<string>? FamilyOf(string? language)
        => language is null || !CodeGraphResolvers.LanguagesOfThisBuild.Contains(language, StringComparer.Ordinal) ? null
            : _families.GetOrAdd(language, of =>
            {
                var naming = CodeGraphExtractors.OfThisBuild.Naming(of);
                return naming.Concat(naming.SelectMany(name => CodeGraphExtractors.OfThisBuild.Find(name)?.BuiltBy ?? [])).ToHashSet(StringComparer.Ordinal);
            });
}
