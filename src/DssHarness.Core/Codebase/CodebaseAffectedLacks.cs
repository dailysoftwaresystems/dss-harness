namespace DssHarness.Core.Codebase;

/// <summary>
/// What languages' resolvers lacked to say what the changes of one ask reach, by the projects it left so: a tree's own lacks, each project bound to
/// nothing (<see cref="CodebaseAffectedIndex.Lacking"/>), and, of changes compared by a side none bound, the projects of the files compared
/// (<see cref="GraphBefore.Lacking"/>). Every test of such a project, and of each built on it, is taken where a change comes to it.
/// </summary>
public sealed class CodebaseAffectedLacks
{
    private readonly CodebaseGraphQueries _queries;
    private readonly CodebaseAffectedIndex _index;
    private readonly HashSet<string> _projects;

    /// <summary>Tells the projects of <paramref name="lacking"/>.</summary>
    /// <param name="queries">The view.</param>
    /// <param name="index">Its index.</param>
    /// <param name="lacking">Each lack, once, in order.</param>
    internal CodebaseAffectedLacks(CodebaseGraphQueries queries, CodebaseAffectedIndex index, IReadOnlyList<GraphLacking> lacking)
    {
        _queries = queries;
        _index = index;
        Lacking = lacking;
        Projects = [.. lacking.Select(lack => Left(queries, index, lack))];
        _projects = Projects.SelectMany(lack => lack.Projects).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each lack, in order.</summary>
    public IReadOnlyList<GraphLacking> Lacking { get; }

    /// <summary>
    /// Of each lack (<see cref="Lacking"/>), by its order, the projects it left so, by id: those the file it names
    /// declares, or, where it names none the graph reads, those that build its files (<see cref="CodebaseAffectedIndex.BuildersOf"/>) - never one of another
    /// language that takes such a file in as data, whose own changes come to nothing through it; and the languages of those of its files no project the graph reads builds, so nothing says what is built on them.
    /// </summary>
    public IReadOnlyList<(IReadOnlyList<string> Projects, IReadOnlySet<string> Unstated)> Projects { get; }

    /// <summary>Whether a lack left the project <paramref name="id"/> so (<see cref="Projects"/>).</summary>
    /// <param name="id">A project's id, the view's.</param>
    public bool IsLacked(string id) => _projects.Contains(id);

    /// <summary>What a change that comes to a project a lack left so runs.</summary>
    internal const string OfProjects = "a change that comes to a project of it runs every test of that project, and of each built on it";

    /// <summary>What a change of a file runs that is of a language a lack is of, and that no project builds.</summary>
    internal const string OfNoProject = "a change of a file of it that no project builds runs whole each leg whose project builds the language, or, where the project's type names none, whose project's folder holds the file";

    /// <summary>What a change runs for each lack, by its order, as it left projects so, files no project builds, or both (<see cref="Projects"/>).</summary>
    public IReadOnlyList<string> Runs => [.. Projects.Select(lack => string.Join(", and ", ((string[])[lack.Projects.Count > 0 ? OfProjects : string.Empty, lack.Unstated.Count > 0 ? OfNoProject : string.Empty]).Where(said => said.Length > 0)))];

    /// <summary>
    /// Each lack as one of a side of the changes a view with them is compared by (<see cref="ExtractLack.OfASide"/>), with the first of its files in each project it left so, and in
    /// none by each language: what tells those projects and those languages of a later view (<see cref="Projects"/>), however many files each holds.
    /// </summary>
    internal IReadOnlyList<GraphLacking> OfASide()
    {
        return GraphLacking.Together(Lacking.Select(lack => new GraphLacking(lack.Lack with { OfASide = true }, Telling(lack.Files))));

        IReadOnlyList<string> Telling(IReadOnlyList<string> files)
        {
            var told = new HashSet<string>(StringComparer.Ordinal);

            // Every language of a file in no project, and every project, named apart: an id holds a colon, no language does.
            return [.. Work.Each(files).Where(file => (LeftBy(_queries, _index, file) is { Count: > 0 } its ? its : LanguagesOf(_queries, _index, file)).Count(told.Add) > 0)];
        }
    }

    /// <summary>
    /// The first lack of the language of the file at <paramref name="path"/>, by its order, where no project the graph reads builds
    /// the file: nothing says what is built on it, nor what a change of the file reaches through it. Null for any other file.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public int? UnstatedOf(string path)
        => Projects.Index().Where(lack => lack.Item.Unstated.Count > 0 && _index.ReadersOf(path).Any(reader => lack.Item.Unstated.Contains(reader.Language))).Select(lack => (int?)lack.Index).FirstOrDefault() is { } found
            && _index.BuildersOf(path).Count == 0 ? found : null;

    private static (IReadOnlyList<string>, IReadOnlySet<string>) Left(CodebaseGraphQueries queries, CodebaseAffectedIndex index, GraphLacking lack)
    {
        var unstated = new HashSet<string>(StringComparer.Ordinal);
        var projects = (lack.Lack.Project is { } said ? queries.InFile(said) : []).Where(id => queries.KindOfNode(id) == CodeNodeKinds.Project && !index.IsSolution(id)).ToHashSet(StringComparer.Ordinal);
        var named = projects.Count > 0;

        foreach (var file in Work.Each(lack.Files))
        {
            var its = LeftBy(queries, index, file);

            if (!named)
            {
                projects.UnionWith(its);
            }

            if (its.Count == 0 && index.UnreadLanguageOf(file) is null)
            {
                unstated.UnionWith(LanguagesOf(queries, index, file));
            }
        }

        return ([.. projects.Order(StringComparer.Ordinal)], unstated);
    }

    /// <summary>The projects a lack of <paramref name="file"/> leaves bound to nothing: those that build it, or, of a project file whose code no implementation reads, those it declares - none beside it.</summary>
    private static IReadOnlyList<string> LeftBy(CodebaseGraphQueries queries, CodebaseAffectedIndex index, string file)
        => index.UnreadLanguageOf(file) is null ? index.BuildersOf(file) : [.. queries.InFile(file).Where(id => queries.KindOfNode(id) == CodeNodeKinds.Project)];

    /// <summary>The language of <paramref name="file"/>, a file's path: one the view holds no more, as a change took it away, is of those its name says.</summary>
    private static IReadOnlyList<string> LanguagesOf(CodebaseGraphQueries queries, CodebaseAffectedIndex index, string file)
        => queries.Files.TryGetValue(file, out var entry) ? entry.Language is { } language ? [language] : [] : [.. index.ReadersOf(file).Select(reader => reader.Language)];
}
