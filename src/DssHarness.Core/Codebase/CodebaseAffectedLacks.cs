using DssHarness.Core.Output;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What languages' resolvers lacked to say what the changes of one ask reach, by the projects it left so: a tree's own lacks, each project bound to
/// nothing (<see cref="CodebaseAffectedIndex.Lacking"/>), of changes compared by a side none bound, the projects of the files compared
/// (<see cref="GraphBefore.Lacking"/>), and those of each changed file that could not be read (<see cref="Unread"/>). Every test of such a project, and of each built on it, is taken where a change comes to it.
/// </summary>
public sealed class CodebaseAffectedLacks
{
    private readonly CodebaseGraphQueries _queries;
    private readonly CodebaseAffectedIndex _index;
    private readonly HashSet<string> _projects;
    private readonly HashSet<string> _alone;

    /// <summary>Tells the projects of <paramref name="lacking"/>.</summary>
    /// <param name="queries">The view.</param>
    /// <param name="index">Its index.</param>
    /// <param name="lacking">Each lack, once, in order.</param>
    internal CodebaseAffectedLacks(CodebaseGraphQueries queries, CodebaseAffectedIndex index, IReadOnlyList<GraphLacking> lacking)
    {
        _queries = queries;
        _index = index;
        Lacking = lacking;
        _alone = lacking.Where(lack => lack.FilesAlone).SelectMany(lack => lack.Files).ToHashSet(StringComparer.Ordinal);
        Projects = [.. lacking.Select(lack => Left(queries, index, lack))];
        _projects = Projects.SelectMany(lack => lack.Projects).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The changed files of code that were not read, whatever stopped it - a program that holds one, a reader or a compiler that failed -, by the graph (<see cref="CodebaseAffectedIndex.IsUnread"/>), as each path that leads to a changed file by a link is
    /// (<paramref name="led"/>), or as what changed of them was told (<paramref name="untold"/>), as one lack for the languages each may be code of: what such a file declares, or declared, is not known, nor what comes to it, so any test that may be built on it may be one
    /// it changed. None of a file of no code, whose changes come to what reads it alone, nor of a path a link leads by that no project builds nor, by its language's implementation, may (<see cref="ICodeGraphExtractor.MayTakeIn"/>).
    /// </summary>
    /// <param name="queries">The view.</param>
    /// <param name="index">The view's index.</param>
    /// <param name="changes">What changed.</param>
    /// <param name="led">Each other path that leads to a file of them.</param>
    /// <param name="untold">What of them could not be told.</param>
    internal static IReadOnlyList<GraphLacking> Unread(CodebaseGraphQueries queries, CodebaseAffectedIndex index, IReadOnlyList<GraphAffecting> changes, IReadOnlyList<string> led, IReadOnlyList<GraphAffectedDoubt> untold)
    {
        // Of what is untold a link or a submodule the change moved or took away is taken for what is below it: a repository of its own that git does not track is no code of a project here.
        var below = untold.Where(doubt => doubt.Below).Select(doubt => doubt.Path).ToHashSet(StringComparer.Ordinal);
        var through = led.ToHashSet(StringComparer.Ordinal);
        var takes = new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal);

        return [.. Work.Each(changes).Where(change => !change.Rebound).Select(change => change.Path).Where(index.IsUnread).Concat(untold.Select(doubt => doubt.Path).Where(path => path.Length > 0)).Concat(led).Distinct(StringComparer.Ordinal)
            .Select(path => (Path: path, Languages: Built(path, index.LanguagesOf(path, below.Contains(path))))).Where(file => file.Languages.Count > 0)
            .GroupBy(file => ReportText.Listed(file.Languages, "or"), file => file.Path, StringComparer.Ordinal).OrderBy(of => of.Key, StringComparer.Ordinal)
            .Select(of => new GraphLacking(new ExtractLack($"changed {of.Key} that could not be read", "what stopped it is said of each file"), [.. of.Order(StringComparer.Ordinal)]) { FilesAlone = true })];

        IReadOnlyList<string> Built(string path, IReadOnlyList<string> languages)
            => languages.Count == 0 || !through.Contains(path) || index.BuildersOf(path).Count > 0 ? languages : [.. languages.Where(language => Takes(language)(path))];

        Func<string, bool> Takes(string language)
            => takes.TryGetValue(language, out var known) ? known : takes[language] = CodeGraphExtractors.OfThisBuild.All.First(of => of.Language == language).MayTakeIn(Standing(queries));
    }

    /// <summary>The files <paramref name="queries"/>' view holds, for what an implementation is asked of their project files.</summary>
    internal static CodeFilesStanding Standing(CodebaseGraphQueries queries) => new([.. queries.Files.Where(file => file.Value.State != CodeFileStates.Link).Select(file => file.Key)], queries.ExtractOf, queries.Root.LinkOf, queries.Root.Paths, FilesOfProjects(queries));

    /// <summary>Each file that declares a project <paramref name="queries"/>' view holds, once, as it is asked for.</summary>
    internal static IEnumerable<string> FilesOfProjects(CodebaseGraphQueries queries) => queries.NodesOf(CodeNodeKinds.Project).SelectMany(queries.PartsOf).Select(part => part.Path).Distinct(StringComparer.Ordinal);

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

    /// <summary>
    /// Each lack as a line says it, by its order: what is bound to nothing and why (<see cref="ExtractLack.Said"/>), and what a change runs for it, as it left projects so, files no project builds, or both
    /// (<see cref="Projects"/>) - nothing of that where it runs none, as for a language no project builds.
    /// </summary>
    public IReadOnlyList<string> Said => [.. Lacking.Zip(Projects, (lack, left) => string.Join("; ", ((string[])[lack.Lack.Said, string.Join(", and ", ((string[])[left.Projects.Count > 0 ? OfProjects : string.Empty, left.Unstated.Count > 0 ? OfNoProject : string.Empty]).Where(said => said.Length > 0))]).Where(said => said.Length > 0)))];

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
            return [.. Work.Each(files).Where(file => (LeftBy(_queries, _index, file) is { Count: > 0 } its ? its : _index.LanguagesOf(file)).Count(told.Add) > 0)];
        }
    }

    /// <summary>
    /// The first lack of the language of the file at <paramref name="path"/>, by its order, where no project the graph reads builds
    /// the file: nothing says what is built on it, nor what a change of the file reaches through it. Null for any other file, and of one of another file alone (<see cref="GraphLacking.FilesAlone"/>).
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators, whether or not the view holds it.</param>
    public int? UnstatedOf(string path)
        => Projects.Index().Where(lack => lack.Item.Unstated.Count > 0 && (!Lacking[lack.Index].FilesAlone || _alone.Contains(path)) && _index.LanguagesOf(path).Any(lack.Item.Unstated.Contains)).Select(lack => (int?)lack.Index).FirstOrDefault() is { } found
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
                var languages = index.LanguagesOf(file);
                unstated.UnionWith(languages);

                // A program is linked of C and of C++ alike, so what a file of the one left so calls may be the other's. One that only changed unread counts for itself alone.
                unstated.UnionWith(lack.FilesAlone ? [] : CodeGraphExtractors.OfThisBuild.All.Where(of => of.DefinesByProgram && languages.Contains(of.Language, StringComparer.Ordinal)).SelectMany(of => of.SharesNamesWith));
            }
        }

        return ([.. projects.Order(StringComparer.Ordinal)], unstated);
    }

    /// <summary>The projects a lack of <paramref name="file"/> leaves bound to nothing: those that build it, or, of a project file whose code no implementation reads, those it declares - none beside it.</summary>
    private static IReadOnlyList<string> LeftBy(CodebaseGraphQueries queries, CodebaseAffectedIndex index, string file)
        => index.UnreadLanguageOf(file) is null ? index.BuildersOf(file) : [.. queries.InFile(file).Where(id => queries.KindOfNode(id) == CodeNodeKinds.Project)];
}
