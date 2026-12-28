namespace DssHarness.Core.Codebase;

/// <summary>
/// The tests that run again for a change, which a mark it took off, or moved, had kept from running
/// (<see cref="ExtractNode.Only"/>): each of a changed file a mark of that file's silenced and none does now, and, where the
/// framework's mark reaches over the files run with it (<see cref="CodeTestFrameworks.ReachOfOnly"/>), each of those files'
/// where none of them holds a mark any more. A mark put on runs none anew: it silences.
/// </summary>
/// <remarks>
/// The files run with one are those that may be of its framework whose nearest project above them that names it is the same
/// one - all of them, where none names it. A test whose file does not say its framework, or says several, is of those the
/// nearest project that names any of them names; where that leaves several, the mark reaches as far as the one of them that
/// reaches furthest, for what it had silenced is not known to have run, and where no project names one, its own file. Each
/// run's files are gone through once, however many marks a change takes off among them, and nothing beyond the changed files
/// is read where none of them held a mark.
/// </remarks>
internal sealed class CodebaseAffectedSilenced
{
    private readonly CodebaseGraphQueries _before;
    private readonly CodebaseGraphQueries _after;

    /// <summary>What each project names a framework of, by its id, asked once (<see cref="NamedBy"/>).</summary>
    private readonly Dictionary<(string Project, string Reader), IReadOnlySet<string>> _named = [];

    /// <summary>The runs asked of, each by its project and the frameworks it may be of: whether a file of it holds a mark now (<see cref="Again"/>).</summary>
    private readonly Dictionary<(string? Root, string Frameworks), bool> _silent = [];

    /// <summary>Each file with tests of the view after, by the project its run is from, told once.</summary>
    private readonly Lazy<ILookup<string, (string Path, IReadOnlyList<string> Frameworks, bool Marked)>> _runs;

    /// <summary>The files that held a mark before the changes, each of which says itself what it silenced.</summary>
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);

    private CodebaseAffectedSilenced(CodebaseGraphQueries before, CodebaseGraphQueries after)
    {
        (_before, _after) = (before, after);
        _runs = new(() => Work.Each(_after.Files.Keys)
            .Where(_after.Affecting.HasTests)
            .Select(path => (Path: path, Extract: _after.ExtractOf(path)))
            .Where(file => file.Extract is not null)
            .Select(file => (file.Path, Reach: Reach(_after, file.Path, file.Extract!), Marked: Marked(file.Extract!).Count > 0))
            .Where(file => file.Reach.Reach == CodeOnlyReach.Run)
            .ToLookup(file => file.Reach.Root ?? string.Empty, file => (file.Path, file.Reach.Frameworks, file.Marked), StringComparer.Ordinal));
    }

    /// <summary>The tests that run again for <paramref name="changes"/>, by id, by the change of each file that held the mark: one of what it was taken off, where a change names that.</summary>
    /// <param name="before">The view before the changes.</param>
    /// <param name="after">The view after them.</param>
    /// <param name="changes">The changes.</param>
    public static IReadOnlyDictionary<GraphAffecting, IReadOnlyList<string>> Of(CodebaseGraphQueries before, CodebaseGraphQueries after, IReadOnlyList<GraphAffecting> changes)
    {
        var silenced = new CodebaseAffectedSilenced(before, after);
        var again = new Dictionary<GraphAffecting, IReadOnlyList<string>>();
        var told = new HashSet<string>(StringComparer.Ordinal);

        var held = new List<(IGrouping<string, GraphAffecting> Changes, FileExtract Then)>();

        foreach (var file in changes.Where(change => !change.Rebound).GroupBy(change => change.Path, StringComparer.Ordinal))
        {
            Work.Step();

            if (before.ExtractOf(file.Key) is { } then && Marked(then).Count > 0)
            {
                held.Add((file, then));
                silenced._held.Add(file.Key);
            }
        }

        foreach (var (file, then) in held)
        {
            Work.Step();
            var now = after.ExtractOf(file.Key);
            var off = Marked(then);
            off.ExceptWith(now is null ? [] : Marked(now));
            var tests = silenced.Again(file.Key, then, now).Where(told.Add).ToList();

            if (tests.Count > 0)
            {
                again[file.FirstOrDefault(change => change.Id is { } id && off.Contains(id)) ?? file.First()] = tests;
            }
        }

        return again;
    }

    /// <summary>The tests the marks of <paramref name="then"/>, the file at <paramref name="path"/> before, silenced and nothing does in the view after, where the file is <paramref name="now"/>.</summary>
    private IEnumerable<string> Again(string path, FileExtract then, FileExtract? now)
    {
        var (reach, frameworks, root) = Reach(_before, path, then);

        if (reach == CodeOnlyReach.None)
        {
            return [];
        }

        var ran = Running(then);
        var kept = now is null ? [] : Running(now).Where(id => _before.KindOfNode(id) is not null && !ran.Contains(id));

        if (reach == CodeOnlyReach.File || (now is not null && Marked(now).Count > 0))
        {
            return kept;
        }

        // Silent still, by a mark in another file of the run; else each of its files that held none ran nothing, and does now:
        // told for the first of the marks taken off among them, as every other tells the same.
        var run = (root, string.Join(' ', frameworks));

        if (_silent.TryGetValue(run, out var silent))
        {
            return silent ? [] : kept;
        }

        var files = _runs.Value[root ?? string.Empty].Where(file => file.Frameworks.Intersect(frameworks, StringComparer.Ordinal).Any()).ToList();

        return (_silent[run] = files.Any(file => file.Marked)) ? []
            : kept.Concat(Work.Each(files).Where(file => !_held.Contains(file.Path)).SelectMany(file => Running(_after.ExtractOf(file.Path)!)).Where(id => _before.KindOfNode(id) is not null));
    }

    /// <summary>
    /// How far a mark in <paramref name="extract"/>, the file at <paramref name="path"/> of <paramref name="view"/>, reaches;
    /// and, where that is a run, by which frameworks it may, in order, and from which project the run is, by id.
    /// </summary>
    private (CodeOnlyReach Reach, IReadOnlyList<string> Frameworks, string? Root) Reach(CodebaseGraphQueries view, string path, FileExtract extract)
    {
        IReadOnlyList<string> said = [.. Work.Each(extract.Nodes).SelectMany(node => node.Listed?.Frameworks ?? []).Distinct(StringComparer.Ordinal)];
        var (root, named) = view.Affecting.ProjectsAbove(path)
            .Select(project => (Id: project, Named: NamedBy(view, project, path).Where(framework => said.Count == 0 || said.Contains(framework, StringComparer.Ordinal) || said.Any(one => CodeTestFrameworks.RunsWith(one, framework))).ToList()))
            .FirstOrDefault(project => project.Named.Count > 0);
        var may = named ?? (said.Count == 1 ? said : null);

        // Of none that is told, it is held to its file: a mark there silences the rest of it, whichever it is of.
        if (may is null)
        {
            return (said.Count > 0 && said.All(framework => CodeTestFrameworks.ReachOfOnly(framework) == CodeOnlyReach.None) ? CodeOnlyReach.None : CodeOnlyReach.File, [], null);
        }

        IReadOnlyList<string> whole = [.. may.Where(framework => CodeTestFrameworks.ReachOfOnly(framework) == CodeOnlyReach.Run).Order(StringComparer.Ordinal)];

        return whole.Count > 0 ? (CodeOnlyReach.Run, whole, root)
            : (may.Max(CodeTestFrameworks.ReachOfOnly), [], null);
    }

    /// <summary>The frameworks <paramref name="project"/> names a package of, as what reads the file at <paramref name="path"/> tells one.</summary>
    private IReadOnlySet<string> NamedBy(CodebaseGraphQueries view, string project, string path)
    {
        var readers = view.Affecting.ReadersOf(path);
        var key = ($"{(ReferenceEquals(view, _before) ? "then" : "now")} {project}", string.Join(' ', readers.Select(reader => reader.Language)));

        return _named.TryGetValue(key, out var known) ? known : _named[key] = Work.Each(view.PartsOf(project))
            .SelectMany(part => view.ExtractOf(part.Path)?.References ?? [])
            .Where(reference => reference.Kind == CodeEdgeKinds.ProjectReference)
            .SelectMany(reference => readers.Select(reader => reader.FrameworkOf(reference.Name)))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>What <paramref name="extract"/> marks to run alone, by id.</summary>
    private static HashSet<string> Marked(FileExtract extract)
        => Work.Each(extract.Nodes).Where(node => node.Only).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The tests of <paramref name="extract"/> its own marks let run, by id: every one where it holds none; else each marked,
    /// and each in a marked group that holds no mark itself, for a mark further in silences the rest of its group - but where its
    /// framework has it silence none (<see cref="CodeTestFrameworks.NarrowsOnly"/>). What holds a node stands before it.
    /// </summary>
    private static HashSet<string> Running(FileExtract extract)
    {
        var nodes = Work.Each(extract.Nodes).Where(node => node.Test).DistinctBy(node => node.Id).ToList();
        var marked = Marked(extract);
        var holding = new HashSet<string>(StringComparer.Ordinal);
        var parents = nodes.Where(node => node.Parent is not null).ToDictionary(node => node.Id.Whole(), node => node.Parent!.Whole(), StringComparer.Ordinal);

        // Each group above a mark, gone up to from it once.
        foreach (var mark in marked)
        {
            for (var at = parents.GetValueOrDefault(mark); at is not null && holding.Add(at); at = parents.GetValueOrDefault(at))
            {
                Work.Step();
            }
        }

        // Of a file that says no framework none is told to silence no more within a marked group, so a mark further in is taken to.
        var frameworks = nodes.SelectMany(node => node.Listed?.Frameworks ?? []).ToHashSet(StringComparer.Ordinal);
        var narrows = frameworks.Count == 0 || frameworks.Any(CodeTestFrameworks.NarrowsOnly);
        var running = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var node in nodes)
        {
            var id = node.Id.Whole();
            running[id] = marked.Count == 0 || (!(narrows && holding.Contains(id)) && (node.Only || (node.Parent is { } parent && running.GetValueOrDefault(parent.Whole()))));
        }

        return nodes.Where(node => node.Listed is not null && running[node.Id.Whole()]).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
    }
}
