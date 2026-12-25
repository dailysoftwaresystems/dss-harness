namespace DssHarness.Core.Codebase;

/// <summary>
/// What languages' resolvers lacked to say what the changes of one ask reach, by the projects it left so: a tree's own lacks, each project bound to
/// nothing (<see cref="CodebaseAffectedIndex.Lacking"/>), and, of changes compared by a side none bound, the projects of the files compared
/// (<see cref="GraphBefore.Lacking"/>). Every test of such a project, and of each built on it, is taken where a change comes to it.
/// </summary>
public sealed class CodebaseAffectedLacks
{
    private readonly CodebaseAffectedIndex _index;
    private readonly HashSet<string> _projects;

    /// <summary>Tells the projects of <paramref name="lacking"/>.</summary>
    /// <param name="queries">The view.</param>
    /// <param name="index">Its index.</param>
    /// <param name="lacking">Each lack, once, in order.</param>
    internal CodebaseAffectedLacks(CodebaseGraphQueries queries, CodebaseAffectedIndex index, IReadOnlyList<GraphLacking> lacking)
    {
        _index = index;
        Lacking = lacking;
        Projects = [.. lacking.Select(lack => Left(queries, index, lack))];
        _projects = Projects.SelectMany(lack => lack.Projects).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each lack, in order.</summary>
    public IReadOnlyList<GraphLacking> Lacking { get; }

    /// <summary>
    /// Of each lack (<see cref="Lacking"/>), by its order, the projects it left so, by id: those the file it names
    /// declares, or, where it names none the graph reads, those its files are built with (<see cref="CodebaseAffectedIndex.ProjectsOf(string)"/>); and the
    /// languages of those of its files that are in no project the graph reads, so nothing says what is built on them.
    /// </summary>
    public IReadOnlyList<(IReadOnlyList<string> Projects, IReadOnlySet<string> Unstated)> Projects { get; }

    /// <summary>Whether a lack left the project <paramref name="id"/> so (<see cref="Projects"/>).</summary>
    /// <param name="id">A project's id, the view's.</param>
    public bool IsLacked(string id) => _projects.Contains(id);

    /// <summary>
    /// The first lack of the language of the file at <paramref name="path"/>, by its order, where no project the graph reads holds
    /// the file: nothing says what is built on it, nor what a change of the file reaches through it. Null for any other file.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public int? UnstatedOf(string path)
        => Projects.Index().Where(lack => lack.Item.Unstated.Count > 0 && _index.ReadersOf(path).Any(reader => lack.Item.Unstated.Contains(reader.Language))).Select(lack => (int?)lack.Index).FirstOrDefault() is { } found
            && _index.ProjectsOf(path).Count == 0 ? found : null;

    private static (IReadOnlyList<string>, IReadOnlySet<string>) Left(CodebaseGraphQueries queries, CodebaseAffectedIndex index, GraphLacking lack)
    {
        var unstated = new HashSet<string>(StringComparer.Ordinal);
        var projects = (lack.Lack.Project is { } said ? queries.InFile(said) : []).Where(id => queries.KindOfNode(id) == CodeNodeKinds.Project && !index.IsSolution(id)).ToHashSet(StringComparer.Ordinal);
        var named = projects.Count > 0;

        foreach (var file in Work.Each(lack.Files))
        {
            var its = index.ProjectsOf(file);

            if (!named)
            {
                projects.UnionWith(its);
            }

            // One the view holds no more, as a change took it away, is of the languages its name says.
            if (its.Count == 0)
            {
                unstated.UnionWith(queries.Files.TryGetValue(file, out var entry) ? entry.Language is { } language ? [language] : [] : index.ReadersOf(file).Select(reader => reader.Language));
            }
        }

        return ([.. projects.Order(StringComparer.Ordinal)], unstated);
    }
}
