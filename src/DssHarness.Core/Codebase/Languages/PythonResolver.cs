using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Codebase.Pytest;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Python's resolver: each project's files bound by the type checker the project itself has, with its configuration
/// (<see cref="PythonCheckers"/>), never by a rule of the graph's own. mypy, a program that ends by itself, is asked for every file of
/// a project at once, over a cache of the graph's own in the resolver's place, so a run after a change checks what the change
/// reaches alone; its answers are read of each file whose own record moved (<see cref="MypyAnswers.KeyOf"/>), which that file's tag
/// names. pyright, whose server keeps nothing between runs, is asked of each file that changed and each that reaches one through what
/// it imports. mypy is the one where a project configures both, or neither and both are there, as it answers of a whole project in one
/// run. A project no checker is found for is bound to nothing, said with how to get one.
/// </summary>
/// <param name="runner">Starts the checker.</param>
/// <param name="fileSystem">Reads the trees' files and the checker's answers.</param>
/// <param name="store">Holds the place, and reads and writes what is kept of a tree.</param>
/// <param name="installs">Finds a project's checker.</param>
internal sealed class PythonResolver(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, Func<PythonInstalls> installs) : ICodeGraphResolver
{
    /// <summary>What begins the tag of a file it bound: the checker, and the form its answers are read in, moved where that is.</summary>
    internal const string Tag = "mypy:1:";

    /// <summary>What begins the tag of a file pyright bound, as <see cref="Tag"/> does one mypy did.</summary>
    internal const string PyrightTag = "pyright:1:";

    /// <summary>What the store says of the record a tree's bind keeps.</summary>
    internal const string What = "the record of the graph's bind of Python";

    /// <inheritdoc/>
    public string Language => "python";

    /// <inheritdoc/>
    public IResolverPreparationEntry? Preparation => null;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(files);

        var found = await installs().OverAsync(root, cancellationToken).ConfigureAwait(false);
        var projects = ProjectsOf(root, files, cancellationToken);
        var lacking = files.Where(IsPython).Select(file => PythonCheckers.ProjectOf(projects, file)).Distinct()
            .Select(project => CheckerOf(found, root, project) is null ? Lack(project) : null)
            .OfType<ExtractLack>()
            .OrderBy(lack => lack.Project, StringComparer.Ordinal);

        return [.. lacking];
    }

    /// <inheritdoc/>
    /// <remarks>A project is read again where its checker, or its pytest, is another than the one it was bound by, or the packages beside it are; and where its pytest, which is there, did not answer.</remarks>
    public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var record = Before(tree) ?? new();
        var projects = record.Projects.Count == 0 ? new Dictionary<string, PythonProject>(StringComparer.Ordinal) : ProjectsOf(tree.Root, tree.Entries.Keys, cancellationToken);
        var found = await installs().OverAsync(tree.Root, cancellationToken).ConfigureAwait(false);

        return new CodeGraphJudgement([.. record.Projects.Where(project => project.Value.PytestIsOwed || !projects.TryGetValue(project.Key, out var held) || CheckerOf(found, tree.Root, held)?.Key != project.Value.Checker || (found.PytestOf(tree.Root, project.Key)?.Key ?? string.Empty) != project.Value.Pytest).Select(project => project.Key.Length == 0 ? "." : project.Key).Order(StringComparer.Ordinal)]);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var hold = await store.HoldGraphResolvedAsync(request.Place, cancellationToken).ConfigureAwait(false);

        var environments = EnvironmentsOf(request.Entries.Keys);
        var files = OwnOf(request.Tree.Linked(Language), environments);
        var projects = ProjectsOf(request.Root, request.Entries.Keys, cancellationToken);
        var before = Before(request.Tree);
        var broken = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var anew = new List<(string Program, string Why, string Folder)>();
        var kept = new SortedDictionary<string, PythonBoundProject>(StringComparer.Ordinal);
        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);
        var found = await installs().OverAsync(request.Root, cancellationToken).ConfigureAwait(false);
        var seen = new List<(string Path, FileStanding? Seen)>();

        foreach (var held in files.GroupBy(file => PythonCheckers.ProjectOf(projects, file)).OrderBy(held => held.Key.Folder, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bind = new ProjectBind(this, request, held.Key, [.. held.Order(StringComparer.Ordinal)], files, projects, seen, found, found.PytestOf(request.Root, held.Key.Folder), new(request.Root, request.Place, MadeIn(request.Place)));

            var last = before?.Projects.GetValueOrDefault(held.Key.Folder);
            string? untaken = null;

            if (CheckerOf(found, request.Root, held.Key) is not { } tool)
            {
                bind.Lacking(Lack(held.Key), bound);
                Unread(null);
                continue;
            }

            // What will not stand later is taken now, whether it is needed yet or not.
            if (last is { Files: null, Cached: false } && request.Tree.MadeFrom is { Stays: false } going)
            {
                last = await TakeAsync(going, held.Key.Folder, MadeIn(request.Place).Below(NameOfPlace(held.Key.Folder)), why => untaken = why, cancellationToken).ConfigureAwait(false) ?? last;
            }

            if (last?.Checker == tool.Key && bind.Stands(last))
            {
                kept[held.Key.Folder] = last;
                continue;
            }

            if (tool.Mypy is not null && last is { Files: null, Cached: false } && request.Tree.MadeFrom is { } from)
            {
                last = await TakeAsync(from, held.Key.Folder, MadeIn(request.Place).Below(NameOfPlace(held.Key.Folder)), why => untaken = why, cancellationToken).ConfigureAwait(false) ?? last;
            }

            PythonBoundProject? made = null;

            try
            {
                made = await bind.BindAsync(tool, last, bound, cancellationToken).ConfigureAwait(false);
            }
            catch (CodeGraphLackingException ex)
            {
                bind.Lacking(ex.Message, bound);
                Unread(tool.Key);
            }
            catch (MypyAnswerException ex)
            {
                // What it keeps is not as it is known, so it is no answer for the next sync either: mypy makes it anew then.
                bind.Lacking(ex.Message, bound);
                broken[held.Key.Folder] = ex.Message;
                MadeIn(request.Place).Below(NameOfPlace(held.Key.Folder)).Remove();
            }

            if (made is not null)
            {
                kept[held.Key.Folder] = made;
            }

            if (bind.Unsaid is { } unsaid)
            {
                request.MadeAnew(unsaid);
            }

            if (bind.Anew is { } why)
            {
                anew.Add((tool.Mypy is null ? "pyright" : "mypy", last is null && before?.Broken.GetValueOrDefault(held.Key.Folder) is { } was ? $"what it kept was taken out, as {was}" : untaken ?? why, held.Key.Folder));
            }

            // What the project's last bind made is still what the checker's own records are of, but for each file that moved since, which it may have read.
            void Unread(string? asked)
            {
                if (last is not null)
                {
                    // Asked by a checker of other packages, it may have read those: what is kept is of neither's, and the next run takes both for moved.
                    kept[held.Key.Folder] = last with { Checker = asked is null || asked == last.Checker ? last.Checker : NoChecker, Blobs = Work.Each(last.Blobs).ToDictionary(file => file.Key, file => file.Value == BlobOf(request.Entries, file.Key) ? file.Value : string.Empty, StringComparer.Ordinal) };
                }
            }
        }

        foreach (var path in environments.Count == 0 ? [] : Work.Each(request.Tree.Linked(Language)).Where(path => !files.Contains(path)))
        {
            const string Installed = "it is of a Python environment the tree holds, what is installed there and none of the project's code; have git ignore the environment";
            var tag = Tag + FileContentHash.HalfOf(FileContentHash.OfText(Installed));

            if (CodeGraphReadings.BoundBy(request.Entries[path].Settings) != tag && request.Held(path) is { } extract)
            {
                bound[path] = new(extract.UnboundBy(Installed), tag);
            }
        }

        foreach (var why in anew.GroupBy(one => (one.Program, one.Why)))
        {
            request.MadeAnew($"{why.Key.Program} reads the Python of {string.Join(", ", why.Select(one => one.Folder.Length == 0 ? "the root" : $"'{one.Folder}'"))} from nothing: {why.Key.Why}");
        }

        // What was read is what the tree lists: a file written as the checker ran is bound at the next sync, with the others of this.
        if (request.Tree.ListedStillAsync is { } still && seen.Count > 0 && !await still(seen, cancellationToken).ConfigureAwait(false))
        {
            throw new IOException("a file of the tree changed while its type checker read it");
        }

        Forget(request.Place, files.Select(file => PythonCheckers.ProjectOf(projects, file).Folder));
        Keep(request.Place, new PythonBindRecord { Projects = kept, Broken = broken });
        return bound;
    }

    /// <summary>
    /// What the last bind of <paramref name="tree"/> kept; where none did, what the last of the tree it was made from did, none of whose caches is this one's yet
    /// (<see cref="PythonBoundProject.Cached"/>). Null where neither kept any.
    /// </summary>
    private PythonBindRecord? Before(CodeGraphTree tree)
        => KeptAt(tree.Place)
            ?? (tree.MadeFrom is { } from && KeptAt(from.Place) is { } theirs
                ? new() { Projects = theirs.Projects.ToDictionary(project => project.Key, project => project.Value with { Cached = false }, StringComparer.Ordinal) } : null);

    /// <summary>
    /// Copies the caches mypy keeps of the project at <paramref name="folder"/> in <paramref name="from"/> into <paramref name="into"/>, each record written when its own
    /// was, as mypy holds them to, and answers what was kept of the project with them; null, and nothing there, where none is or they could not be copied, which <paramref name="untaken"/> is told. Held as
    /// a bind of that place holds it, so both are of one.
    /// </summary>
    private async Task<PythonBoundProject?> TakeAsync(CodeGraphMadeFrom from, string folder, ToolFolder into, Action<string> untaken, CancellationToken cancellationToken)
    {
        using var hold = await store.HoldGraphResolvedAsync(from.Place, cancellationToken).ConfigureAwait(false);

        into.Remove();

        if (KeptAt(from.Place)?.Projects.GetValueOrDefault(folder) is not { Files: null, Cached: true } theirs)
        {
            return null;
        }

        string why;

        try
        {
            if (MadeIn(from.Place).Below(NameOfPlace(folder)).TakeInto(into, cancellationToken) is not { } odd)
            {
                return theirs;
            }

            why = $"it holds '{odd}', which is neither a folder nor an ordinary file";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            why = ex.Message.TrimEnd('.');
        }

        into.Remove();
        untaken($"what it kept for the tree this one's graph was made from could not be copied: {why}");
        return null;
    }

    /// <inheritdoc/>
    public void Dropped(string place) => _kept.TryRemove(place, out _);

    /// <summary>What was kept at each place, as this process wrote or read it last, with what tells whether that is still what is there.</summary>
    private readonly ConcurrentDictionary<string, (PythonBindRecord? Record, OrchestrationStore.JournaledRead Read)> _kept = new(StringComparer.Ordinal);

    /// <summary>What the last bind at <paramref name="place"/> kept, by whichever process: read where this one does not hold it. Null where none is there that reads.</summary>
    private PythonBindRecord? KeptAt(string place)
    {
        if (_kept.TryGetValue(place, out var held) && store.GraphResolvedStill(RecordOf(place), JournalOf(place), What, held.Read))
        {
            return held.Record;
        }

        var record = store.ReadGraphResolvedJournaled<PythonBindRecord, PythonBindChange>(RecordOf(place), JournalOf(place), What, out var read);
        _kept[place] = (record, read);
        return record;
    }

    /// <summary>Keeps <paramref name="record"/> at <paramref name="place"/>, whose hold the bind has: what of it is otherwise than what is there, or the whole of it where nothing is.</summary>
    private void Keep(string place, PythonBindRecord record)
    {
        var last = KeptAt(place);
        var (writing, why) = store.WriteGraphResolvedJournaledOrForget<PythonBindRecord, PythonBindChange>(RecordOf(place), JournalOf(place), What, record.Size, last is null ? null : journal => record.Since(last, journal), journal => record with { Journal = journal });

        if (writing is null)
        {
            _kept.TryRemove(place, out _);
            CodeGraphBind.Unkept("Python", why);
            return;
        }

        _kept[place] = (record, new(writing, null));
    }

    /// <summary>What the file at <paramref name="path"/> holds, by its blob; empty where there is none.</summary>
    private static string BlobOf(IReadOnlyDictionary<string, CodeGraphFileEntry> entries, string path) => entries.GetValueOrDefault(path)?.Blob ?? string.Empty;

    /// <inheritdoc/>
    /// <remarks>
    /// Python finds a module by the files that stand on its path, so a file the version holds none of is to be absent there, and one it
    /// alone holds to be there: the version's Python files are written, each as it holds it, below a folder of this process's own, with
    /// the files that configure them, and the projects one of them is of, or is read by, are bound there as a sync binds them - by the
    /// tree's own environment, over a copy of the cache the tree's last bind left, so what the version moves alone is checked. Nothing is
    /// written in the tree nor in what is kept of it. A step a file of the version.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var (root, place) = (version.Tree.Root, version.Tree.Place);
        var environments = EnvironmentsOf(version.Side.Entries.Keys);
        var linked = OwnOf(version.Side.Linked(Language), environments);
        var record = Before(version.Tree) ?? new();
        var projects = ProjectsOf(root, version.Side.Entries.Keys, cancellationToken);
        var touched = version.Texts.Keys.Where(IsPython).Select(path => PythonCheckers.ProjectOf(projects, path))
            .Concat(projects.Values.Where(project => record.Projects.GetValueOrDefault(project.Folder)?.Blobs.Keys.Any(version.Texts.ContainsKey) == true))
            .ToHashSet();
        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        if (touched.Count == 0)
        {
            return new Dictionary<string, FileExtract>(StringComparer.Ordinal);
        }

        var name = $"dssharness-python-{Guid.NewGuid():N}";
        var copy = Path.Combine(GraphToolchain.AskedIn(fileSystem), name);
        var making = GraphToolchain.WrittenIn(fileSystem).Below($"{name}-made");
        var asked = version.Side with { Root = Path.Combine(copy, "tree"), Changed = version.Texts.Keys.ToHashSet(StringComparer.Ordinal), ListedStillAsync = null };

        try
        {
            fileSystem.CreateDirectory(asked.Root);
            making.Fresh();

            var needed = Needed(record, projects, touched);
            var above = needed.SelectMany(project => PathPrefixes(project.Folder)).ToHashSet(StringComparer.Ordinal);

            // Without what is installed in an environment the tree holds: the tree's own is what they are bound by.
            var code = OwnOf(version.Side.Entries.Keys.ToHashSet(StringComparer.Ordinal), environments);

            foreach (var path in Work.Each(version.Side.Entries.Keys).Where(path => code.Contains(path) && (IsPython(path) || PythonCheckers.MayConfigure(path) || Configures.Contains(NameOf(path)) || NameOf(path) == "py.typed")
                && (needed.Contains(PythonCheckers.ProjectOf(projects, path)) || ((NameOf(path) == "conftest.py" || Configures.Contains(NameOf(path))) && above.Contains(FolderOf(path))))))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var into = FullPath(asked.Root, path);
                fileSystem.CreateDirectory(Path.GetDirectoryName(into)!);

                if (version.Texts.TryGetValue(path, out var text))
                {
                    await fileSystem.WriteAllBytesAtomicAsync(into, Encoded(path, text.Read ?? string.Empty), cancellationToken).ConfigureAwait(false);
                }
                else if (fileSystem.IsFileOrUnlooked(FullPath(root, path)))
                {
                    using var opened = fileSystem.OpenRead(FullPath(root, path));
                    fileSystem.CopyFile(opened, into);
                }
            }

            var lasts = new Dictionary<PythonProject, PythonBoundProject?>();

            foreach (var project in Work.Each(touched))
            {
                var into = making.Below(NameOfPlace(project.Folder));
                var last = record.Projects.GetValueOrDefault(project.Folder);
                lasts[project] = last is not { Files: null } ? last
                    : (last.Cached ? await TakeAsync(new(place, Stays: true), project.Folder, into, _ => { }, cancellationToken).ConfigureAwait(false)
                        : version.Tree.MadeFrom is { } from ? await TakeAsync(from, project.Folder, into, _ => { }, cancellationToken).ConfigureAwait(false) : null) ?? last;
            }

            var found = await installs().OverAsync(root, cancellationToken).ConfigureAwait(false);
            var request = new CodeGraphResolveRequest(asked, version.Held, new Dictionary<string, ResolverPrepared>(), new CodeGraphJudgement([])) { JudgedAsync = (_, _) => throw new System.Diagnostics.UnreachableException("a version is judged by no bind") };

            foreach (var held in linked.GroupBy(file => PythonCheckers.ProjectOf(projects, file)).Where(held => touched.Contains(held.Key)).OrderBy(held => held.Key.Folder, StringComparer.Ordinal))
            {
                var bind = new ProjectBind(this, request, held.Key, [.. held.Order(StringComparer.Ordinal)], linked, projects, [], found, found.PytestOf(root, held.Key.Folder), new(root, copy, making));

                try
                {
                    _ = await bind.BindAsync(CheckerOf(found, root, held.Key) ?? throw new CodeGraphLackingException(Lack(held.Key).Why), lasts[held.Key], bound, cancellationToken).ConfigureAwait(false);
                }
                catch (MypyAnswerException ex)
                {
                    throw new CodeGraphLackingException(ex.Message);
                }
            }
        }
        finally
        {
            making.Remove();

            if (fileSystem.StandsAtNameOrUnlooked(copy))
            {
                fileSystem.DeleteDirectory(copy);
            }
        }

        return bound.Values.Select(file => file.Extract.Lack).FirstOrDefault(lack => lack is not null) is { } lacked ? throw new CodeGraphLackingException(lacked.Why)
            : bound.ToDictionary(file => file.Key, file => file.Value.Extract, StringComparer.Ordinal);
    }

    /// <summary>The projects whose files the checkers of <paramref name="touched"/> read: each, and every one a file of which its last bind read, and those that one reads.</summary>
    private static HashSet<PythonProject> Needed(PythonBindRecord record, IReadOnlyDictionary<string, PythonProject> projects, IEnumerable<PythonProject> touched)
        => [.. Walks.Walk.Visit(touched, project => project, project => Work.Each(record.Projects.GetValueOrDefault(project.Folder)?.Blobs.Keys ?? []).Select(path => PythonCheckers.ProjectOf(projects, path)).Distinct())];

    /// <summary>The bytes of <paramref name="text"/> as Python reads them back: in UTF-8, or in Latin-1 where its first two lines say that.</summary>
    /// <exception cref="CodeGraphLackingException">They say another.</exception>
    private static byte[] Encoded(string path, string text)
        => text.Split('\n', 3).Take(2).Select(line => Coding.Value.Match(line)).FirstOrDefault(said => said.Success)?.Groups[1].Value.ToUpperInvariant().Replace('_', '-') switch
        {
            null or "UTF-8" or "UTF8" or "UTF-8-SIG" or "ASCII" or "US-ASCII" => System.Text.Encoding.UTF8.GetBytes(text),
            "LATIN-1" or "ISO-8859-1" or "ISO-LATIN-1" => System.Text.Encoding.Latin1.GetBytes(text),
            var other => throw new CodeGraphLackingException($"what '{path}' was before the change says it is written in {other}, which is not written again here to be bound"),
        };

    private static readonly Lazy<System.Text.RegularExpressions.Regex> Coding = new(() => Text.LinearRegex.Compile(@"^[ \t\f]*#.*?coding[:=][ \t]*([-\w.]+)"));

    /// <summary>Each file that configures anything of a project's checkers or its pytest, by its name.</summary>
    private static readonly IReadOnlyList<string> Configures = ["mypy.ini", ".mypy.ini", "pyproject.toml", "setup.cfg", "pyrightconfig.json", "pytest.ini", ".pytest.ini", "pytest.toml", ".pytest.toml", "tox.ini"];

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static string FolderOf(string path) => path.LastIndexOf('/') is var at and >= 0 ? path[..at] : string.Empty;

    /// <summary>The folder, and each above it to the root.</summary>
    private static IEnumerable<string> PathPrefixes(string folder)
    {
        for (; folder.Length > 0; folder = FolderOf(folder))
        {
            Work.Step();
            yield return folder;
        }

        yield return string.Empty;
    }

    /// <summary>Where a bind looks for what is installed, and where it keeps what it makes.</summary>
    /// <param name="Installed">The root of the tree whose environment it is bound by, full: another than the one it reads, of a version of it.</param>
    /// <param name="Handed">The folder what the tools are handed is kept below.</param>
    /// <param name="Made">The folder mypy's caches are kept in, which its children write.</param>
    private sealed record Kept(string Installed, string Handed, ToolFolder Made);

    private static bool IsPython(string path) => path.EndsWith(".py", StringComparison.Ordinal) || path.EndsWith(".pyi", StringComparison.Ordinal) || path.EndsWith(".pyw", StringComparison.Ordinal);

    private static string RecordOf(string place) => Path.Combine(place, "python.json");

    private static string JournalOf(string place) => Path.Combine(place, "python.journal.jsonl");

    /// <inheritdoc/>
    /// <remarks>mypy's caches: what a checker or pytest is handed is written by this tool alone, beside them.</remarks>
    public IReadOnlyList<string> ChildrenWrite => [Made];

    /// <summary>The checker of a project whose last run failed, by another than the one before it: the key of none (<see cref="MypyTool.Key"/>).</summary>
    private const string NoChecker = "none";

    private const string Handed = "handed";
    private const string Made = "mypy";

    /// <summary>The folder what a project's checkers are handed is kept in: this project's alone.</summary>
    private static string PlaceOf(string place, string folder) => Path.Combine(place, Handed, NameOfPlace(folder));

    /// <summary>The folder the projects' runs of mypy keep their caches in, one for each project below it (<see cref="NameOfPlace"/>): acted on by what follows no link a child left there.</summary>
    private ToolFolder MadeIn(string place) => new(fileSystem, place, Path.Combine(place, Made));

    private static string NameOfPlace(string text) => FileContentHash.HalfOf(FileContentHash.OfText(text));

    /// <summary>Takes out what is kept of each project but those at <paramref name="folders"/>, which the tree has: a project that could not be bound this once keeps its cache.</summary>
    private void Forget(string place, IEnumerable<string> folders)
    {
        var held = folders.Distinct(StringComparer.Ordinal).Select(NameOfPlace).ToHashSet(StringComparer.Ordinal);

        MadeIn(place).Keep(held);

        foreach (var handed in new[] { Path.Combine(place, Handed) }.Where(fileSystem.IsDirectoryOrUnlooked).SelectMany(fileSystem.EnumerateDirectories).Where(folder => !held.Contains(Path.GetFileName(folder))).ToList())
        {
            Work.Step();
            fileSystem.DeleteDirectory(handed);
        }
    }

    /// <summary>The folders of the tree that are Python environments, of whose files git lists any.</summary>
    private static HashSet<string> EnvironmentsOf(IEnumerable<string> paths) => Work.Each(paths).Where(path => NameOf(path) == PythonInstalls.Marker).Select(FolderOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>Those of <paramref name="files"/> that are in none of <paramref name="environments"/>. A step a file and a folder above it, each folder once.</summary>
    private static IReadOnlySet<string> OwnOf(IReadOnlySet<string> files, HashSet<string> environments)
    {
        if (environments.Count == 0)
        {
            return files;
        }

        var installed = new Dictionary<string, bool>(StringComparer.Ordinal) { [string.Empty] = environments.Contains(string.Empty) };
        return Work.Each(files).Where(file => !Installed(FolderOf(file))).ToHashSet(StringComparer.Ordinal);

        bool Installed(string folder)
        {
            var open = new Stack<string>();
            bool held;

            while (!installed.TryGetValue(folder, out held))
            {
                Work.Step();
                open.Push(folder);

                if (environments.Contains(folder))
                {
                    held = true;
                    break;
                }

                folder = FolderOf(folder);
            }

            while (open.TryPop(out var below))
            {
                installed[below] = held;
            }

            return held;
        }
    }

    /// <summary>The projects of the tree at <paramref name="root"/>, by their folders: a look at each path, and a read of each file that may configure a checker.</summary>
    private IReadOnlyDictionary<string, PythonProject> ProjectsOf(string root, IEnumerable<string> files, CancellationToken cancellationToken)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in Work.Each(files).Where(PythonCheckers.MayConfigure))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var full = FullPath(root, path);

            if (fileSystem.IsFileOrUnlooked(full))
            {
                texts[path] = fileSystem.ReadAllText(full);
            }
        }

        return PythonCheckers.Projects(texts).ToDictionary(project => project.Folder, StringComparer.Ordinal);
    }

    /// <summary>The checker of <paramref name="project"/>: the one it configures, mypy where it configures both or neither, and the other where that one is not there and it does not configure one alone; null where none is.</summary>
    private static (MypyTool? Mypy, PyrightTool? Pyright, string Key)? CheckerOf(PythonInstalls found, string root, PythonProject project)
        => (project.Mypy is not null || project.Pyright is null) && found.MypyOf(root, project.Folder) is { } mypy ? (mypy, null, mypy.Key)
            : (project.Pyright is not null || project.Mypy is null) && found.PyrightOf(root, project.Folder) is { } pyright ? (null, pyright, pyright.Key)
            : null;

    private static string FullPath(string root, string path) => Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));

    private const string GetMypy = "install mypy into the project's environment (python -m pip install mypy), a .venv or a venv in its folder or in one above it, or on the PATH";

    private const string GetPytest = "install pytest into the project's environment (python -m pip install pytest)";

    private const string GetPyright = "install pyright with npm (npm install pyright) in its folder or in one above it, or on the PATH, with Node.js";

    /// <summary>What a project with no checker lacks, with how it gets one.</summary>
    private static ExtractLack Lack(PythonProject project)
        => new("python", (project.Mypy, project.Pyright) switch
        {
            ({ } mypy, null) => $"'{mypy}' configures mypy, and none is installed for it; {GetMypy}",
            (null, { } pyright) => $"'{pyright}' configures pyright, and none is installed for it; {GetPyright}",
            ({ } mypy, { } pyright) => $"'{mypy}' configures mypy and '{pyright}' pyright, and neither is installed for it; {GetMypy}",
            _ => $"no type checker of Python is installed for it; {GetMypy}, or {GetPyright}",
        })
        {
            Project = project.Folder.Length == 0 ? null : project.Folder,
        };

    /// <summary>One project's bind of a sync.</summary>
    /// <param name="owner">The resolver.</param>
    /// <param name="request">What is asked.</param>
    /// <param name="project">The project.</param>
    /// <param name="files">Its files the graph links, by their paths from the tree's root, in order.</param>
    /// <param name="linked">Every Python file of the repository's code: what stands in an environment the tree holds is installed there, and named as what is outside the repository, whether or not git ignores it.</param>
    /// <param name="projects">The tree's projects.</param>
    /// <param name="seen">Each file read, as it stood before.</param>
    /// <param name="found">What is installed on the machine.</param>
    /// <param name="pytest">Its pytest; null where it has none.</param>
    /// <param name="keeps">Where what is installed is looked for, and what is made is kept.</param>
    private sealed class ProjectBind(PythonResolver owner, CodeGraphResolveRequest request, PythonProject project, IReadOnlyList<string> files, IReadOnlySet<string> linked, IReadOnlyDictionary<string, PythonProject> projects, List<(string Path, FileStanding? Seen)> seen, PythonInstalls found, PytestTool? pytest, Kept keeps)
    {
        private readonly HashSet<string> _files = files.ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// Whether what the last bind made of the project stands: no file of it, no file of another its checker read, and no
        /// configuration of it came, went or changed, and each file holds a binding of this resolver's. A step a file of it, one a file
        /// of another it read, and one for each path the change names.
        /// </summary>
        public bool Stands(PythonBoundProject last) => last.Pytest == (pytest?.Key ?? string.Empty) && !last.PytestIsOwed && Answered(last);

        /// <summary>
        /// Whether what its checker answered of the project stands, whatever its pytest did: a file pytest did not answer of is bound all the same, but for its fixtures.
        /// </summary>
        private bool Answered(PythonBoundProject last)
            => request.Changed is { } changed
                && last.Configuration == Configuration()
                && !Work.Each(changed).Any(path => _files.Contains(path) || last.Others.ContainsKey(path) || (IsPython(path) && PythonCheckers.ProjectOf(projects, path) == project))
                && !Work.Each(last.Blobs).Any(file => file.Value != Blob(file.Key))
                && !Work.Each(files).Any(path => !last.Blobs.ContainsKey(path) || !Bound(path));

        /// <summary>What the last bind read of each file, and what this one goes over of it: that, but of a file that changed, read anew.</summary>
        private IReadOnlyDictionary<string, PythonFileFacts> _last = new Dictionary<string, PythonFileFacts>(StringComparer.Ordinal);
        private readonly Dictionary<string, PythonFileFacts?> _facts = new(StringComparer.Ordinal);

        /// <summary>What a bind goes over of the file at <paramref name="path"/>, whose extract is read only where it is another than the one the last bind left; null of one the graph holds no extract of.</summary>
        private PythonFileFacts? FactsOf(string path)
        {
            if (!_facts.TryGetValue(path, out var facts))
            {
                var of = request.Entries.GetValueOrDefault(path)?.Extract;
                _facts[path] = facts = of is null ? null : _last.TryGetValue(path, out var known) && known.Of == of ? known
                    : request.Held(path) is { } extract ? PythonFileFacts.Read(extract, of, NameOf(path) is "__init__.py" or "__init__.pyi") : null;
            }

            return facts;
        }

        /// <summary>What this bind went over, to be kept: each as of the extract the file has once <paramref name="bound"/> is put in, which holds the same of it.</summary>
        private Dictionary<string, PythonFileFacts> Facts(Dictionary<string, CodeGraphBoundFile> bound)
        {
            return Work.Each(_facts).Where(file => file.Value is not null).ToDictionary(file => file.Key, file => Now(file.Key, file.Value!), StringComparer.Ordinal);

            PythonFileFacts Now(string path, PythonFileFacts facts)
            {
                if (bound.GetValueOrDefault(path) is not { } given)
                {
                    return facts;
                }

                var of = CodeGraphIds.ExtractName(Blob(path), path, "python", PythonExtractor.Reading, CodeGraphReadings.WithBound(request.Entries[path].Settings, given.Tag, takes: true));
                return of == facts.Of ? facts : facts with { Of = of, Classes = given.Tag.StartsWith(PyrightTag, StringComparison.Ordinal) ? PythonClass.Of(given.Extract) : null };
            }
        }

        /// <summary>Why the checker read the project from nothing; null where it went by what it kept, or was not asked.</summary>
        public string? Anew { get; private set; }

        /// <summary>What pytest, asked by this bind, says no fixtures of, as a person is told it; null where it says them of every file it was asked of.</summary>
        public string? Unsaid { get; private set; }

        /// <summary>Whether what is bound is the project as it was before a change, whose files are a copy.</summary>
        private bool Older => keeps.Installed != request.Root;

        private string Blob(string path) => BlobOf(request.Entries, path);

        /// <summary>The tag of the binding the file at <paramref name="path"/> holds; another text of one never bound.</summary>
        private string? TagAt(string path) => CodeGraphReadings.BoundBy(request.Entries[path].Settings);

        /// <summary>Whether the file at <paramref name="path"/> holds a binding of this resolver's.</summary>
        private bool Bound(string path) => TagAt(path) is { } tag && (tag.StartsWith(Tag, StringComparison.Ordinal) || tag.StartsWith(PyrightTag, StringComparison.Ordinal));

        /// <summary>Gives each file of the project bound to nothing for <paramref name="lack"/>, bound again at every sync until it is there.</summary>
        public void Lacking(ExtractLack lack, Dictionary<string, CodeGraphBoundFile> bound)
        {
            foreach (var path in files)
            {
                Work.Step();

                if (request.Held(path) is { } extract)
                {
                    bound[path] = CodeGraphResolvers.Lacking(extract, lack);
                }
            }
        }

        /// <summary>Gives each file of the project bound to nothing for <paramref name="why"/>, as <see cref="Lacking(ExtractLack, Dictionary{string, CodeGraphBoundFile})"/> does.</summary>
        public void Lacking(string why, Dictionary<string, CodeGraphBoundFile> bound) => Lacking(LackOf(why), bound);

        private ExtractLack LackOf(string why) => new("python", why) { Project = project.Folder.Length == 0 ? null : project.Folder };

        /// <summary>
        /// Holds the file <paramref name="full"/> a tool read, which is none of the tree, to be no code of a checkout the tree stands in: an
        /// environment made for that one gives the project's own code from there, where the tree's folders do not give it first.
        /// </summary>
        /// <exception cref="CodeGraphLackingException">It is: what the tool says is of other code than the tree holds.</exception>
        private void HoldTheTreesOwn(string full)
        {
            if (_outside.Add(full) && found.OfAnother(keeps.Installed, full, itself: Older) is { } other)
            {
                throw new CodeGraphLackingException($"its environment gives '{full}', code of the checkout at '{other}', where the tree's own is meant, as the project is installed there to be edited; give the tree an environment of its own, or name the folder the module is in where the project's configuration says what is on Python's path");
            }
        }

        private readonly HashSet<string> _outside = new(StringComparer.Ordinal);

        /// <summary>Asks the project's checker of its files, as the one below that is of it does.</summary>
        /// <param name="tool">The checker.</param>
        /// <param name="last">What the last bind kept of the project, by whichever checker; null where it kept nothing. What mypy kept is gone by though the packages beside it moved.</param>
        /// <param name="bound">Where each file bound is put.</param>
        /// <param name="cancellationToken">Stops it.</param>
        public Task<PythonBoundProject?> BindAsync((MypyTool? Mypy, PyrightTool? Pyright, string Key) tool, PythonBoundProject? last, Dictionary<string, CodeGraphBoundFile> bound, CancellationToken cancellationToken)
        {
            _last = last?.Facts ?? _last;
            return tool.Mypy is { } mypy ? BindAsync(mypy, last is { Files: null } ? last : null, bound, cancellationToken) : BindAsync(tool.Pyright!, last?.Checker == tool.Key ? last : null, bound, cancellationToken);
        }

        /// <summary>Asks <paramref name="tool"/> of the project's files, and puts in <paramref name="bound"/> each whose binding is another than the graph holds; what is kept of it, null where the checker answered of no file.</summary>
        public async Task<PythonBoundProject?> BindAsync(MypyTool tool, PythonBoundProject? last, Dictionary<string, CodeGraphBoundFile> bound, CancellationToken cancellationToken)
        {
            var folder = FullPath(request.Root, project.Folder);
            var configuration = project.Mypy is { } configured ? FullPath(request.Root, configured) : null;
            var place = PlaceOf(keeps.Handed, project.Folder);
            var packages = files.Where(file => NameOf(file) is "__init__.py" or "__init__.pyi").Select(FolderOf).ToHashSet(StringComparer.Ordinal);
            var runs = new PythonRuns([.. files.Select(file => new PythonRunFile(OfProject(file), ImportsOf(file, packages)))], Roots(configuration));
            var asked = new Queue<int>(Enumerable.Range(0, runs.Runs.Count));
            var answers = new Dictionary<int, IReadOnlyList<MypyRunAnswer>>();
            var others = new SortedDictionary<string, string>(StringComparer.Ordinal);

            // Its pytest alone is asked where mypy has answered of all there is.
            if (last?.Checker == tool.Key && Answered(last))
            {
                var given = await FixturesAsync(last, runs, place, cancellationToken).ConfigureAwait(false);

                foreach (var path in Work.Each(files))
                {
                    if (last.Checked.GetValueOrDefault(path) is { Said: { Length: > 0 } said } && TagOf(said, path, given) is var tag && TagAt(path) != tag && request.Held(path) is { Bound: true } extract)
                    {
                        bound[path] = new(given.Bind(path, Unfixtured(extract) with { Edges = extract.Edges?.Where(edge => edge.Kind != CodeEdgeKinds.Uses).ToList() is { Count: > 0 } edges ? edges : null }), tag);
                    }
                }

                return last with { Pytest = pytest?.Key ?? string.Empty, Facts = Facts(bound), Tests = given.Tests, Untold = given.Owed, Blobs = BlobsOf(last.Others.Keys) };
            }

            var read = new SortedDictionary<string, PythonCheckedFile>(StringComparer.Ordinal);
            var told = new Dictionary<string, MypyAnswers?>(StringComparer.Ordinal);
            var moved = last is null ? null : new MypyMoved(
                Work.Each(files).Where(file => last.Blobs.GetValueOrDefault(file) != Blob(file)).Select(OfProject).ToHashSet(StringComparer.Ordinal),
                [.. Work.Each(last.Others).Where(other => last.Blobs.GetValueOrDefault(other.Key) != Blob(other.Key)).Select(other => other.Value)],
                Packages: last.Checker != tool.Key)
            {
                Unparsed = last.Checker == tool.Key ? last.Unparsed.Where(file => last.Blobs.GetValueOrDefault(file.Key) == Blob(file.Key)).ToDictionary(file => OfProject(file.Key), file => file.Value, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal),
            };

            var silent = await SilentAsync().ConfigureAwait(false);
            var handed = await ConfigurationAsync().ConfigureAwait(false);

            // Each run once, and one once more where files of another were moved to it.
            while (asked.TryDequeue(out var at))
            {
                var run = runs.Runs[at];

                if (run.Files.Count == 0)
                {
                    answers.Remove(at);
                    continue;
                }

                var answer = await AskAsync(run, null).ConfigureAwait(false);
                var each = new List<MypyRunAnswer> { answer };

                // mypy looks at the code of one platform alone: a file that asks which it runs on is asked of for each other one too.
                if (Work.Each(answer.Modules).Where(module => !answer.Unparsed.ContainsKey(module.Path) && ReadOf(answer.Answers!, module).Platforms).Select(module => module.Path).ToList() is { Count: > 0 } asking)
                {
                    foreach (var platform in MypyProbe.Platforms.Where(platform => platform != answer.Platform))
                    {
                        each.Add(await AskAsync(run with { Files = asking }, platform).ConfigureAwait(false));
                    }
                }

                answers[at] = each;
                var named = each.Select(one => one.Modules.ToDictionary(module => module.Path, module => module.Module, StringComparer.Ordinal)).ToList();

                foreach (var again in runs.Move(at, file => each.Index().SelectMany(one => named[one.Index].TryGetValue(file, out var module)
                    ? one.Item.Answers!.ImportsOf(module).Select(one.Item.Answers.PathOf).OfType<string>().Select(one.Item.PathOf)
                    : [])))
                {
                    if (!asked.Contains(again))
                    {
                        asked.Enqueue(again);
                    }
                }
            }

            async Task<MypyRunAnswer> AskAsync(PythonRun run, string? platform)
            {
                var its = NameOfPlace($"{run.Beside}\n{platform}\n{string.Join('\n', run.Folders)}");
                var answer = await new MypyRunner(owner.Runner, owner.FileSystem, tool).AskAsync(folder, handed, Path.Combine(place, its), keeps.Made.Below(NameOfPlace(project.Folder)).Below(its), run with { Beyond = [.. Beyond.Select(from => FullPath(request.Root, from))] }, silent, platform, moved, module => last?.Modules.GetValueOrDefault(PythonBoundProject.ModuleOf(its, module)), cancellationToken).ConfigureAwait(false);
                told[its] = answer.Answers;
                Anew ??= answer.Anew is null || last is not null ? answer.Anew : "it kept nothing of it yet";

                return answer.Failed is null && answer.Answers is not null ? answer
                    : throw new CodeGraphLackingException((platform is null ? string.Empty : $"mypy was asked of the code of {platform}: ") + (answer.Failed ?? "mypy answered nothing"));
            }

            // Each file whose own comments have mypy say nothing of it, with the one read in its place: looked for in each that is otherwise than the last bind read it, or had one then.
            async Task<IReadOnlyDictionary<string, string>> SilentAsync()
            {
                var shadows = new Dictionary<string, string>(StringComparer.Ordinal);

                foreach (var path in Work.Each(files).Where(path => last is null || last.Blobs.GetValueOrDefault(path) != Blob(path) || last.Silent.ContainsKey(path)))
                {
                    if (MypySettings.Without(await owner.FileSystem.ReadAllBytesAsync(FullPath(request.Root, path), cancellationToken).ConfigureAwait(false)) is { } without)
                    {
                        var shadow = Path.Combine(place, "shadows", $"{NameOfPlace(path)}.py");
                        owner.FileSystem.CreateDirectory(Path.GetDirectoryName(shadow)!);
                        await owner.FileSystem.WriteAllBytesAtomicAsync(shadow, without, cancellationToken).ConfigureAwait(false);
                        shadows[OfProject(path)] = shadow;
                    }
                }

                return shadows;
            }

            // The project's configuration, or a copy of it without what keeps mypy from answering or has it write beside the code.
            async Task<string?> ConfigurationAsync()
            {
                if (configuration is null || MypySettings.Without(owner.FileSystem.ReadAllText(configuration), folder, owner.FileSystem.IsFileOrUnlooked) is not { } without)
                {
                    return configuration;
                }

                // mypy reads one by its name.
                var copy = Path.Combine(place, "configuration", Path.GetFileName(configuration));
                owner.FileSystem.CreateDirectory(Path.GetDirectoryName(copy)!);
                await owner.FileSystem.WriteAllBytesAtomicAsync(copy, System.Text.Encoding.UTF8.GetBytes(without), cancellationToken).ConfigureAwait(false);
                return copy;
            }

            // What the project's own platform's run says of a file, read again where its record moved.
            PythonCheckedFile ReadOf(MypyAnswers says, PythonRunModule module)
            {
                var path = OfTree(module.Path);
                var key = says.KeyOf(module.Module) ?? throw new MypyAnswerException(module.Module, "mypy checked no such module");

                return read[path] = read.GetValueOrDefault(path) is { } held && held.Key == key ? held
                    : last?.Checked.GetValueOrDefault(path) is { } before && before.Key == key && last.Blobs.GetValueOrDefault(path) == Blob(path) ? before
                    : new() { Key = key, Platforms = (says.ReferencesOf(module.Module) ?? []).Any(MypyBinder.AsksPlatform) };
            }

            var fixtures = await FixturesAsync(last, runs, place, cancellationToken).ConfigureAwait(false);

            foreach (var (at, answer) in answers.OrderBy(answer => answer.Key))
            {
                await AnswerAsync(runs, runs.Runs[at], answer, read, fixtures, others, bound, cancellationToken).ConfigureAwait(false);
            }

            foreach (var (file, why) in runs.Unplaced)
            {
                Unbound(OfTree(file), why, bound);
            }

            var modules = Work.Each(told).SelectMany(run => Work.Each(run.Value?.Modules ?? []).Select(module => KeyValuePair.Create(PythonBoundProject.ModuleOf(run.Key, module.Key), module.Value))).ToDictionary(StringComparer.Ordinal);
            return new() { Checker = tool.Key, Pytest = pytest?.Key ?? string.Empty, Configuration = Configuration(), Facts = Facts(bound), Others = others, Checked = read, Modules = modules, Tests = fixtures.Tests, Untold = fixtures.Owed, Silent = silent.Keys.ToDictionary(OfTree, _ => true, StringComparer.Ordinal), Unparsed = answers.Values.SelectMany(each => each[0].Unparsed).DistinctBy(file => file.Key).ToDictionary(file => OfTree(file.Key), file => file.Value, StringComparer.Ordinal), Blobs = BlobsOf(others.Keys) };
        }

        /// <summary>Each file pytest loads for the project's tests that is none of the project's, a <c>conftest.py</c> it would, were it there, among them.</summary>
        private IReadOnlyList<string> _loaded = [];

        /// <summary>What each file of the project holds, each of <paramref name="others"/>, and each pytest loads.</summary>
        private Dictionary<string, string> BlobsOf(IEnumerable<string> others) => Work.Each(files.Concat(others).Concat(_loaded)).Distinct(StringComparer.Ordinal).ToDictionary(path => path, Blob, StringComparer.Ordinal);

        /// <summary>
        /// Asks <paramref name="tool"/> of each file of the project that changed since <paramref name="last"/>, and each that reaches one
        /// through what it imports, then or now - every one where there is none -, and puts each in <paramref name="bound"/>; what is
        /// kept of the project, null where pyright could not be asked.
        /// </summary>
        public async Task<PythonBoundProject?> BindAsync(PyrightTool tool, PythonBoundProject? last, Dictionary<string, CodeGraphBoundFile> bound, CancellationToken cancellationToken)
        {
            var folder = FullPath(request.Root, project.Folder);
            var packages = files.Where(file => NameOf(file) is "__init__.py" or "__init__.pyi").Select(FolderOf).ToHashSet(StringComparer.Ordinal);
            var runs = new PythonRuns([.. files.Select(file => new PythonRunFile(OfProject(file), ImportsOf(file, packages)))], Roots(null));
            var kept = files.ToDictionary(file => file, file => new PythonReadFile { Blob = request.Entries[file].Blob ?? string.Empty, Imports = [.. Reached(file, runs, linked)] }, StringComparer.Ordinal);
            var configuration = Configuration();
            Anew = last is null ? "nothing is kept of what it said of them" : last.Configuration != configuration ? "what configures them is otherwise" : request.Changed is null ? "nothing says what changed since it was asked" : null;
            IReadOnlyList<string> asked = Anew is null && last is { Files: { } before } ? [.. Reaching(before, kept).Union(files.Where(file => !Bound(file)), StringComparer.Ordinal)] : [.. files];
            var root = CodeGraphTreeRoot.Of(owner.FileSystem, request.Root);
            var made = new Dictionary<string, FileExtract>(StringComparer.Ordinal);
            var binder = new PyrightBinder(root, linked, Held);
            PyrightTestCases? cases = null;
            var temporary = keeps.Made.Below(NameOfPlace(project.Folder)).Below("temporary");

            try
            {
                // The folder of all that is kept, which is there before a child is given one below it.
                owner.FileSystem.CreateDirectory(PlaceOf(keeps.Handed, project.Folder));
                temporary.Fresh();
                await using var server = asked.Count == 0 ? null : await PyrightServer.StartAsync(owner.Runner, tool, folder, [.. runs.OnEveryPath.Select(from => FullPath(folder, from)), .. Beyond.Select(from => FullPath(request.Root, from))], temporary.Path, cancellationToken).ConfigureAwait(false);

                foreach (var path in asked.Order(StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (request.Held(path) is not { } extract)
                    {
                        continue;
                    }

                    var full = FullPath(request.Root, path);
                    seen.Add((full, owner.FileSystem.StandingOf(full)));
                    var text = await CodeText.OpenAsync(() => owner.FileSystem.OpenRead(full), path, cancellationToken).ConfigureAwait(false);
                    var positions = new CodePositions(_ => text);
                    var places = PyrightBinder.Asked(extract);
                    var declared = await server!.DeclaredAsync(full, text.Slice(0, text.Length), [.. places.Select(at => positions.LineOf(path, at))], cancellationToken).ConfigureAwait(false);
                    var found = places.Zip(declared).ToDictionary(asking => asking.First, asking => asking.Second);
                    var one = binder.Bind(extract, found.ToDictionary(asking => asking.Key, asking => PlacesOf(asking.Value)));
                    made[path] = one with { Nodes = await TypedAsync(one, found, cases ??= new(server, owner.FileSystem)).ConfigureAwait(false) };
                }
            }
            catch (Exception ex) when (ex is not (CodeGraphLackingException or UntoldPathException) && ToolServer.FailsAlone(ex))
            {
                // It costs this project alone: another's answers, and mypy's, stand.
                var why = HarnessException.CauseOf(ex);
                CodeGraphBind.Current?.Say($"pyright failed as it was asked of {(project.Folder.Length == 0 ? "the root's project" : $"'{project.Folder}'")}, and each file of it is bound to nothing until the next sync asks again: {CodeGraphBind.OnOneLine(why)}");
                throw new CodeGraphLackingException($"pyright failed: {why}");
            }
            finally
            {
                temporary.Remove();
            }

            var orders = Orders(made);
            orders.Tell(made.Values.SelectMany(PyrightBinder.Members));
            var fixtures = await FixturesAsync(last, runs, PlaceOf(keeps.Handed, project.Folder), cancellationToken).ConfigureAwait(false);

            // A file whose fixtures alone are given otherwise is bound to them anew, the rest of it as it is.
            foreach (var path in files.Where(path => !made.ContainsKey(path) && last?.Given.GetValueOrDefault(path) != Given(path, fixtures)))
            {
                if (request.Held(path) is { Bound: true } extract)
                {
                    made[path] = Unfixtured(extract);
                }
            }

            foreach (var (path, extract) in made)
            {
                var ordered = fixtures.Bind(path, PyrightBinder.Ordered(extract, orders));
                var said = string.Join('\n', ordered.References.Select(reference => string.Join(' ', reference.Targets ?? [])).Concat((ordered.Edges ?? []).Select(edge => $"{edge.From} {edge.To} {edge.Line}")).Concat(ordered.Dynamic.Select(mark => $"{mark.Line} {mark.Why}")).Concat(ordered.Nodes.Where(node => node is { TestByType: true, TestBase: true }).Select(node => node.Id.Whole())));
                bound[path] = new(ordered, PyrightTag + FileContentHash.HalfOf(FileContentHash.OfText(said)));
            }

            var others = kept.Values.SelectMany(file => file.Imports).Where(path => !_files.Contains(path)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToDictionary(path => path, _ => string.Empty, StringComparer.Ordinal);
            return new() { Checker = tool.Key, Pytest = pytest?.Key ?? string.Empty, Configuration = configuration, Facts = Facts(bound), Others = others, Blobs = BlobsOf(others.Keys), Files = kept, Tests = fixtures.Tests, Untold = fixtures.Owed, Given = files.ToDictionary(file => file, file => Given(file, fixtures), StringComparer.Ordinal) };

            FileExtract? Held(string path) => made.GetValueOrDefault(path) ?? request.Held(path);

            // A class its bases may make a TestCase, as its reader says, is one where a base declared outside the repository is.
            async Task<IReadOnlyList<ExtractNode>> TypedAsync(FileExtract extract, Dictionary<int, IReadOnlyList<(string File, int Line, int Character)>> declared, PyrightTestCases cases)
            {
                var bases = extract.References.Where(PyrightBinder.IsBase).ToLookup(reference => reference.From);
                var nodes = new List<ExtractNode>(extract.Nodes.Count);

                foreach (var node in extract.Nodes)
                {
                    Work.Step();
                    var tested = false;

                    foreach (var place in node is { TestByType: true, Kind: CodeNodeKinds.Type } ? bases[node.Id].SelectMany(named => named.At is { } at && declared.TryGetValue(at, out var places) ? places : []) : [])
                    {
                        tested |= root.PathOf(place.File) is null && await cases.IsOneAsync(place, cancellationToken).ConfigureAwait(false);
                    }

                    nodes.Add(node.TestByType && node.TestBase != tested ? node with { TestBase = tested } : node);
                }

                return nodes;
            }

            // A place of a file the graph links, by its text; of any other its file alone says what it is of.
            IReadOnlyList<CodePlace> PlacesOf(IReadOnlyList<(string File, int Line, int Character)> places)
                => [.. places.Select(place => new CodePlace(place.File, InTree(place.File) is { } path && linked.Contains(path) ? PositionsOf(path).At(path, place.Line, place.Character) ?? -1 : 0))];

            string? InTree(string file)
            {
                if (root.PathOf(file) is { } path)
                {
                    return path;
                }

                HoldTheTreesOwn(file);
                return null;
            }
        }

        /// <summary>What pytest said of the project's tests, as its files are bound by it.</summary>
        /// <param name="Fixtures">What each name asked for is.</param>
        /// <param name="Tests">What is kept of it: each file it answered of - that it could not collect it is its answer too -, and none of one it did not, so that is asked of again.</param>
        /// <param name="Uncollected">Each file of tests it could not collect, by its path, with why, and what leads that file to every fixture it may be given.</param>
        /// <param name="Lack">What the project lacks to have its fixtures named; null where pytest answered.</param>
        /// <param name="Partly">Why a run of several did not answer, where another did; null where none did not.</param>
        private sealed record FixturesSaid(PythonFixtures Fixtures, IReadOnlyDictionary<string, PythonTestFile> Tests, IReadOnlyDictionary<string, (string Why, IReadOnlyList<ExtractEdge> Leads)> Uncollected, ExtractLack? Lack, string? Partly = null)
        {
            /// <summary>Why pytest is to be asked again though nothing changed; null where it answered of all it was asked.</summary>
            public string? Owed => Lack?.Why ?? Partly;

            /// <summary>
            /// The file at <paramref name="path"/>, bound but for its fixtures, bound to those too. One pytest cannot collect, of whose tests
            /// nothing says which they are given, leads as a whole to each it may be: all its tests run where one of those changes.
            /// </summary>
            public FileExtract Bind(string path, FileExtract extract)
                => !Uncollected.TryGetValue(path, out var untold) ? Fixtures.Bind(extract, PythonFixtures.NotNamed, Lack)
                    : Fixtures.Bind(extract, $"pytest does not say which the tests of the file are given, so all of them run where any they may be given changes: {untold.Why}", Lack) is var bound && untold.Leads.Count > 0
                        ? bound with { Edges = [.. bound.Edges ?? [], .. untold.Leads] }
                    : bound;
        }

        /// <summary>The file <paramref name="extract"/>, bound, without what its last fixtures left it marked with.</summary>
        private static FileExtract Unfixtured(FileExtract extract)
            => extract with { Dynamic = [.. extract.Dynamic.Where(mark => mark.Kind != PythonFixtures.Unbound && !(extract.Lack is { } lack && mark.Kind == CodeGraphResolverMarks.Unbound && mark.Why == lack.Why))], Lack = null };

        /// <summary>The tag of the file at <paramref name="path"/>, of which mypy says <paramref name="said"/> (<see cref="PythonCheckedFile.Said"/>).</summary>
        private string TagOf(string said, string path, FixturesSaid fixtures) => Tag + FileContentHash.HalfOf(FileContentHash.OfText($"{said}\n{Given(path, fixtures)}"));

        /// <summary>What the fixtures the file at <paramref name="path"/> asks for are, as one text: what its binding is made of besides its checker's answer.</summary>
        private string Given(string path, FixturesSaid fixtures)
            => FactsOf(path) is not { } facts ? string.Empty
                : string.Join('\n', Work.Each(facts.Asks).SelectMany(asker => asker.Names.Select(name => $"{asker.Id} {name} {string.Join(' ', fixtures.Fixtures.Of(asker.Id, name))}"))
                    .Concat(Work.Each(fixtures.Tests.GetValueOrDefault(path)?.Uses ?? []).SelectMany(use => fixtures.Fixtures.UsedFor(use.Test).Select(fixture => $"{use.Test} {fixture}")))
                    .Append(fixtures.Lack?.Why).Append(fixtures.Uncollected.TryGetValue(path, out var untold) ? $"{untold.Why} {string.Join(' ', untold.Leads.Select(edge => $"{edge.From} {edge.To}"))}" : null));

        /// <summary>
        /// Asks the project's pytest what it gives each test, of each file whose tests ask for a fixture and what its last answer was
        /// made of moved, and puts it with what it said of every other; nothing where the project has no pytest, or none of its tests
        /// asks. pytest loads the test files and the <c>conftest.py</c> above each to answer, and runs no test. An answer it did not give,
        /// of the project, is not kept; that it cannot collect a file is one of it. Of a project as it was before a change, whose copy may lack what a <c>conftest.py</c> reads
        /// as it is loaded, a pytest that did not answer leaves each file it was asked of led to every fixture it may be given, and the checker's
        /// links stand: what a file asked for there is not lost with it.
        /// </summary>
        private async Task<FixturesSaid> FixturesAsync(PythonBoundProject? last, PythonRuns runs, string place, CancellationToken cancellationToken)
        {
            var tests = new SortedDictionary<string, PythonTestFile>(StringComparer.Ordinal);

            var by = $"{pytest?.Key}\n{Configuration()}";
            var testing = Work.Each(files).Where(path => FactsOf(path)?.Tests == true).ToList();

            if (pytest is not { } installed)
            {
                var none = $"no pytest is installed for it, which says the fixture each of its tests is given; {GetPytest}";
                return new(PythonFixtures.None, tests, Older ? Untold(testing.ToDictionary(path => path, _ => none, StringComparer.Ordinal)) : AllCollected, Older ? null : LackOf(none));
            }

            // A file of no project, or of another's, that pytest loads for these: a change of one is a change of what the project was told.
            _loaded = [.. PythonFixtures.Loaded(testing, file => request.Entries.GetValueOrDefault(file)?.Blob, file => Reached(file, runs, linked)).Where(file => !_files.Contains(file))];
            var keys = PythonFixtures.KeysOf(testing, file => request.Entries.GetValueOrDefault(file)?.Blob, file => Reached(file, runs, linked), FactsOf, by);
            var asked = new List<string>();
            var imported = new Dictionary<(string File, bool Text), string>();

            foreach (var path in testing)
            {
                Work.Step();

                if (last?.Tests.GetValueOrDefault(path) is { } said && said.Key == KeyOf(path, said.Uncollected, said.Through))
                {
                    tests[path] = said;
                }
                else
                {
                    asked.Add(path);
                }
            }

            if (asked.Count == 0)
            {
                return new(Fixtures(), tests, Untold(Uncollected()), null);
            }

            var (uses, uncollected, failed, partly) = await UsesAsync(installed, runs.OnEveryPath, asked, tests.Count > 0, place, cancellationToken).ConfigureAwait(false);

            if (failed is null && uncollected.Count > 0)
            {
                // The reason of the most is said, the first by its text of as many: each file is marked with its own.
                var reasons = uncollected.Values.GroupBy(file => file.Why, StringComparer.Ordinal).OrderByDescending(reason => reason.Count()).ThenBy(reason => reason.Key, StringComparer.Ordinal).ToList();
                var others = uncollected.Count - reasons[0].Count();
                Unsaid = string.Create(CultureInfo.InvariantCulture, $"pytest does not say the fixtures of {uncollected.Count} of the {asked.Count} files of tests it was asked of in {(project.Folder.Length == 0 ? "the root" : $"'{project.Folder}'")}, ")
                    + $"so all the tests of such a file run where one it may be given changes: {reasons[0].Key}{(others == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $", and otherwise of {others} of them, each marked with why"))}";
            }

            if (failed is null)
            {
                var used = uses.ToLookup(use => use.File, use => use.Use, StringComparer.Ordinal);

                // One it could not collect it answered of; one whose words name no file its error came through may be mended by any, so nothing is kept of it.
                foreach (var path in asked)
                {
                    if (!uncollected.TryGetValue(path, out var error))
                    {
                        tests[path] = new() { Key = keys[path], Uses = [.. used[path]] };
                    }
                    else if (error.Through is null or { Count: > 0 })
                    {
                        tests[path] = new() { Key = KeyOf(path, error.Why, error.Through), Uncollected = error.Why, Through = error.Through };
                    }
                }
            }

            return failed is not null && Older
                ? new(Fixtures(), tests, Untold(asked.ToDictionary(path => path, _ => failed, StringComparer.Ordinal)), null)
                : new(Fixtures(), tests, Untold(Uncollected().Concat(uncollected.Where(file => !tests.ContainsKey(file.Key)).Select(file => KeyValuePair.Create(file.Key, file.Value.Why)))), failed is null ? null : LackOf(failed), partly);

            PythonFixtures Fixtures()
                => new(tests.Values.SelectMany(file => file.Uses), Asks, new PythonFixtureLevels(files, FactsOf, request.Entries.ContainsKey, file => Reached(file, runs, linked), tests.Values.SelectMany(file => file.Uses)).Before);

            // Each kept as one it could not collect, with why.
            IEnumerable<KeyValuePair<string, string>> Uncollected()
                => Work.Each(tests).Where(file => file.Value.Uncollected is not null).Select(file => KeyValuePair.Create(file.Key, file.Value.Uncollected!));

            // What the answer of a file was made of; of one it could not collect, what each file the error came through holds and finds by its imports too, with what those hold but where
            // a module is nowhere.
            string KeyOf(string path, string? why, IReadOnlyList<string>? through)
                => through is null ? keys[path] : FileContentHash.HalfOf(FileContentHash.OfText($"{keys[path]}\n{string.Join('\n', Work.Each(through).Select(file => ImportedBy(file, text: why is null || !PytestError.IsOfNoModule(why))))}"));

            string ImportedBy(string file, bool text)
                => imported.TryGetValue((file, text), out var held) ? held
                    : imported[(file, text)] = FileContentHash.HalfOf(FileContentHash.OfText(string.Join('\n', Reached(file, runs, linked).Prepend(file).Select(one => text || one == file ? $"{one} {request.Entries.GetValueOrDefault(one)?.Blob}" : one))));

            // Each file nothing says the fixtures of, with why, and every one it may be given.
            IReadOnlyDictionary<string, (string, IReadOnlyList<ExtractEdge>)> Untold(IEnumerable<KeyValuePair<string, string>> of)
                => of.ToList() is not { Count: > 0 } files ? AllCollected
                    : PythonFixtures.Reaching([.. files.Select(file => file.Key)], path => request.Entries.GetValueOrDefault(path)?.Blob, path => Reached(path, runs, linked), FactsOf) is var leads
                        ? files.ToDictionary(file => file.Key, file => (file.Value, leads[file.Key]), StringComparer.Ordinal) : AllCollected;

            // What a node asks for, and what holds it.
            (IReadOnlyList<string> Names, string? Holder)? Asks(string id)
                => Asking.TryGetValue(id, out var asker) ? (asker.Names, asker.Holder) : null;
        }

        /// <summary>Each node of the project that may ask pytest for a fixture, by its id (<see cref="PythonFileFacts.Asks"/>): once every file's facts are at hand.</summary>
        private Dictionary<string, PythonAsker>? _asking;

        private Dictionary<string, PythonAsker> Asking => _asking ??= Work.Each(files).SelectMany(file => FactsOf(file)?.Asks ?? []).DistinctBy(asker => asker.Id).ToDictionary(asker => asker.Id, StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<string, (string, IReadOnlyList<ExtractEdge>)> AllCollected = new Dictionary<string, (string, IReadOnlyList<ExtractEdge>)>(StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<string, (string Why, IReadOnlyList<string>? Through)> None = new Dictionary<string, (string, IReadOnlyList<string>?)>(StringComparer.Ordinal);

        /// <summary>
        /// What pytest gives each test of <paramref name="asked"/>, by the file and the node of the test, each of those files it could not
        /// collect, with why and the files of the tree its error came through - null of one it collected and left tests of out -, why it answered of none of the project, where it did not - <paramref name="answered"/> says whether it did before, of a file not asked of now -, and why a run of it did not where another did. The project's own folders are first on Python's path, before
        /// any its environment names.
        /// </summary>
        private async Task<(IReadOnlyList<(string File, PythonTestUse Use)> Uses, IReadOnlyDictionary<string, (string Why, IReadOnlyList<string>? Through)> Uncollected, string? Failed, string? Partly)> UsesAsync(PytestTool tool, IReadOnlyList<string> common, IReadOnlyList<string> asked, bool answered, string place, CancellationToken cancellationToken)
        {
            var uses = new List<(string, PythonTestUse)>();
            var uncollected = new Dictionary<string, (string Why, IReadOnlyList<string>? Through)>(StringComparer.Ordinal);
            var failed = new List<(string Why, IReadOnlyList<string> Of)>();

            foreach (var group in asked.GroupBy(path => ConfigurationOfPytest(FolderOf(path))).OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                // A run holds one module of a name, so there are as many as the most files of one, each file in one of them. What pytest says all the same is of one name goes in a run after, which collects one at least.
                var endings = new PytestEndings(folder => request.Entries.ContainsKey(folder.Length == 0 ? "conftest.py" : $"{folder}/conftest.py"));
                var home = group.Key is null ? project.Folder : FolderOf(group.Key);

                foreach (var startsIn in group.GroupBy(path => PytestFixtures.StartsIn(home, path), StringComparer.Ordinal).OrderBy(start => start.Key is not null).ThenBy(start => start.Key, StringComparer.Ordinal))
                {
                    if (startsIn.Key is not { } from)
                    {
                        foreach (var path in startsIn)
                        {
                            uncollected[path] = (PytestFixtures.Unasked, null);
                        }

                        continue;
                    }

                    foreach (var alone in ByModule([.. startsIn], OptionsOf(group.Key)))
                    {
                        // What ended others ends it too, with no start to learn it by.
                        if (endings.Of(alone) is { } known)
                        {
                            failed.Add((known, alone));
                            continue;
                        }

                        for (var left = alone; left.Count > 0;)
                        {
                            Work.Step();
                            var (said, not, why) = await UsesAsync(tool, common, group.Key, from, left, place, cancellationToken).ConfigureAwait(false);
                            var again = not.Where(file => file.Value.OneName).Select(file => file.Key).ToList();

                            if (why is var (reason, below, usage))
                            {
                                failed.Add((reason, left));
                                endings.Ended(left, reason, below, usage);
                            }
                            else
                            {
                                endings.Answered(left);
                            }

                            uses.AddRange(said);

                            foreach (var (path, (words, through, _)) in not.Where(file => !file.Value.OneName || again.Count == left.Count))
                            {
                                uncollected[path] = (words, through);
                            }

                            left = again.Count < left.Count ? again : [];
                        }
                    }
                }
            }

            // Where it answers of some, those of a run it did not end are files it did not collect, and nothing is kept of them: it is asked again. So too where it answered of others at a sync before, as a graph made whole would have it.
            if (!answered && failed.Sum(run => run.Of.Count) == asked.Count)
            {
                return ([], None, failed[0].Why, null);
            }

            foreach (var (why, of) in failed)
            {
                foreach (var path in of)
                {
                    uncollected[path] = (why, []);
                }
            }

            return ([.. uses.DistinctBy(use => (use.Item2.Test, string.Join(' ', use.Item2.Fixtures.Select(given => $"{given.Key}={given.Value}"))))], uncollected, null, failed.Count > 0 ? failed[0].Why : null);
        }

        /// <summary>
        /// <paramref name="asked"/> in as many parts as the most of them that are one module to pytest: by its name from the folder its outermost package stands in, but where the options <paramref name="options"/> have it tell each file by its
        /// path. A step a file and a folder it is a package of.
        /// </summary>
        private List<IReadOnlyList<string>> ByModule(IReadOnlyList<string> asked, List<string>? options)
        {
            if (options?.Index().Any(option => option.Item == "--import-mode=importlib" || (option.Item == "--import-mode" && option.Index + 1 < options.Count && options[option.Index + 1] == "importlib")) == true)
            {
                return [asked];
            }

            var parts = new List<IReadOnlyList<string>>();
            var of = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var path in asked)
            {
                Work.Step();
                var top = FolderOf(path);

                while (top.Length > 0 && request.Entries.ContainsKey($"{top}/__init__.py"))
                {
                    Work.Step();
                    top = FolderOf(top);
                }

                var part = of[top.Length == 0 ? path : path[(top.Length + 1)..]] = of.GetValueOrDefault(top.Length == 0 ? path : path[(top.Length + 1)..], -1) + 1;

                if (part == parts.Count)
                {
                    parts.Add(new List<string>());
                }

                ((List<string>)parts[part]).Add(path);
            }

            return parts;
        }

        /// <summary>One run of <paramref name="tool"/> over the files of tests <paramref name="asked"/>, configured by <paramref name="configuration"/>, the file it takes its own from, and started in the folder <paramref name="from"/> (<see cref="PytestFixtures.StartsIn"/>).</summary>
        private async Task<(IReadOnlyList<(string File, PythonTestUse Use)> Uses, IReadOnlyDictionary<string, (string Why, IReadOnlyList<string>? Through, bool OneName)> Uncollected, (string Why, string? Below, bool Usage)? Failed)> UsesAsync(PytestTool tool, IReadOnlyList<string> common, string? configuration, string from, IReadOnlyList<string> asked, string place, CancellationToken cancellationToken)
        {
            var none = new Dictionary<string, (string Why, IReadOnlyList<string>? Through, bool OneName)>(StringComparer.Ordinal);
            var own = FullPath(request.Root, project.Folder);
            var home = configuration is null ? own : FullPath(request.Root, FolderOf(configuration));
            var folder = FullPath(request.Root, from);
            var options = OptionsOf(configuration);
            var root = CodeGraphTreeRoot.Of(owner.FileSystem, request.Root);
            var standing = new Dictionary<string, ILookup<int, ExtractNode>>(StringComparer.Ordinal);
            var list = Path.Combine(place, "tests");
            owner.FileSystem.CreateDirectory(place);
            await owner.FileSystem.WriteAllBytesAtomicAsync(list, System.Text.Encoding.UTF8.GetBytes(string.Join('\n', asked.Where(path => !path.Any(char.IsControl)).Select(path => PathContainment.Forward(Path.GetRelativePath(folder, FullPath(request.Root, path))))) + "\n"), cancellationToken).ConfigureAwait(false);
            var listed = $"@{list}";
            var (result, failed) = await StartAsync(listed).ConfigureAwait(false);

            if (result is not null && PytestFixtures.ReadsNoArguments(result.ExitCode, result.StandardError, listed))
            {
                (result, failed) = await StartAsync(".").ConfigureAwait(false);
            }

            if (result is null)
            {
                return ([], none, (failed ?? "pytest did not end", failed is null ? null : string.Empty, false));
            }

            if (PytestFixtures.Failure(result.ExitCode, result.StandardOutput, result.StandardError) is { } ended)
            {
                return ([], none, (
                    ended,
                    PytestFixtures.EndedAt(result.ExitCode, result.StandardError) is { } conftest ? FolderOf(root.PathOf(Path.GetFullPath(conftest, folder)) ?? string.Empty)
                        : PytestFixtures.EndedAtAnOption(result.ExitCode, result.StandardError) ? string.Empty : null,
                    result.ExitCode == PytestFixtures.Usage));
            }

            if (PytestFixtures.Read(result.StandardOutput, out var unread) is not { } answer)
            {
                return ([], none, ($"pytest's answer is not written as this reader knows it: {unread}", null, false));
            }

            var uses = new List<(string, PythonTestUse)>();
            var asking = asked.ToHashSet(StringComparer.Ordinal);

            foreach (var use in answer.Uses)
            {
                Work.Step();

                if (FileOf(use.Test.Path) is { } file && NodeAt(file, use.Test.Line) is { } test && asking.Contains(file))
                {
                    var given = new SortedDictionary<string, string>(StringComparer.Ordinal);

                    foreach (var (name, at) in Work.Each(use.Fixtures))
                    {
                        if (root.PathOf(Path.GetFullPath(at.Path, folder)) is null)
                        {
                            HoldTheTreesOwn(Path.GetFullPath(at.Path, folder));
                        }

                        if ((FileOf(at.Path) is { } made ? NodeAt(made, at.Line)?.Id.Whole() : PyrightBinder.OutsideOf(Path.GetFullPath(at.Path, folder), name)) is { } id)
                        {
                            given[name] = id;
                        }
                    }

                    uses.Add((file, new() { Test = test.Id.Whole(), Holder = test.Parent?.Whole(), Fixtures = given }));
                }
            }

            // One it could not collect is a file, or a package, whose files it collected none of.
            var broken = new Dictionary<string, PytestError>(StringComparer.Ordinal);

            foreach (var (named, why) in answer.Uncollected)
            {
                if (root.PathOf(Path.GetFullPath(named, answer.Root ?? folder)) is { } path)
                {
                    broken[path.EndsWith("/__init__.py", StringComparison.Ordinal) ? FolderOf(path) : path] = why;
                }
            }

            var uncollected = new Dictionary<string, (string Why, IReadOnlyList<string>? Through, bool OneName)>(StringComparer.Ordinal);
            var came = new Dictionary<PytestError, IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);

            foreach (var file in broken.Count == 0 ? [] : asked)
            {
                for (var at = file; at.Length > 0; at = FolderOf(at))
                {
                    Work.Step();

                    if (broken.TryGetValue(at, out var why))
                    {
                        uncollected[file] = (why.Why, came.TryGetValue(why, out var held) ? held
                            : came[why] = [.. why.Through.Select(through => root.PathOf(Path.GetFullPath(through, folder))).OfType<string>().Where(linked.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], why.IsOfOneName);
                        break;
                    }
                }
            }

            // One that left tests out, which it does not name, says nothing of a file a test of which asks for a fixture and is not told of.
            if (answer.LeftOut > 0)
            {
                var told = uses.Select(use => use.Item2.Test).ToHashSet(StringComparer.Ordinal);

                foreach (var file in asked.Where(file => Work.Each(request.Held(file)?.Nodes ?? []).Any(node => node.Kind == CodeNodeKinds.Member && (node.Test || node.TestByType) && Asking.GetValueOrDefault(node.Id.Whole())?.Names.Count > 0 && !told.Contains(node.Id.Whole()))))
                {
                    uncollected.TryAdd(file, ($"it left {answer.LeftOut.ToString(CultureInfo.InvariantCulture)} tests out of what it was asked, as an option or the code of the project has it, and not which", null, false));
                }
            }

            return (uses, uncollected, null);

            async Task<(ProcessResult? Result, string? Failed)> StartAsync(string of)
            {
                // pytest writes there which files it could not collect, and an option of the project has the next run go by that.
                var cache = keeps.Made.Below(NameOfPlace(project.Folder)).Below("pytest");
                cache.Remove();

                return await PythonChildren.RunAsync(
                    owner.Runner,
                    tool.Program,
                    [
                        .. tool.Leading,
                        .. PytestFixtures.Arguments(cache.Path, options),

                        // With no configuration, pytest goes by where what it is given stands, and loads no conftest.py above that. From the folder it is started in, which a link may lead to.
                        .. configuration is null ? (string[])["--confcutdir", Path.GetRelativePath(folder, FullPath(request.Root, Topmost))] : [],
                        of,
                    ],
                    folder,
                    new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["PYTHONSAFEPATH"] = null,
                        ["PYTHONPATH"] = string.Join(Path.PathSeparator, common.Append(string.Empty).Select(one => FullPath(own, one)).Concat(Beyond.Select(one => FullPath(request.Root, one))).Concat(folder == home ? [] : [home]).Distinct(StringComparer.Ordinal).Where(from => !from.Contains(Path.PathSeparator, StringComparison.Ordinal))),
                    },
                    cancellationToken).ConfigureAwait(false);
            }

            string? FileOf(string named) => root.PathOf(Path.GetFullPath(named, folder)) is { } path && linked.Contains(path) ? path : null;

            // The function whose code begins on the line: at its first decorator, as its node does.
            ExtractNode? NodeAt(string file, int line)
            {
                if (!standing.TryGetValue(file, out var nodes))
                {
                    standing[file] = nodes = Work.Each(request.Held(file)?.Nodes ?? []).Where(node => node is { Kind: CodeNodeKinds.Member, SubKind: CodeSubKinds.Fixture or "function" or "method" }).ToLookup(node => node.Start);
                }

                return nodes[line].FirstOrDefault();
            }
        }

        /// <summary>Where the characters of each file pyright names stand, each read once.</summary>
        private readonly Dictionary<string, CodePositions> _positions = new(StringComparer.Ordinal);

        private CodePositions PositionsOf(string path)
        {
            if (!_positions.TryGetValue(path, out var positions))
            {
                var full = FullPath(request.Root, path);
                _positions[path] = positions = new CodePositions(_ => CodeText.Of(owner.FileSystem.ReadAllText(full)));
            }

            return positions;
        }

        /// <summary>
        /// The order of the classes of the tree's files as they are bound now, each file's put by its classes once, when one of it is asked: of a file in <paramref name="made"/>, bound anew,
        /// by that; of any other by what was kept of it, its extract read where nothing was.
        /// </summary>
        private PythonOrders Orders(IReadOnlyDictionary<string, FileExtract> made)
        {
            var classes = new Dictionary<string, PythonClass>(StringComparer.Ordinal);

            foreach (var type in Work.Each(linked).SelectMany(ClassesOf))
            {
                classes[type.Id] = type;
            }

            return new(type => classes.GetValueOrDefault(type)?.Bases ?? [], type => classes.GetValueOrDefault(type)?.Functions ?? NoFunctions);

            IReadOnlyList<PythonClass> ClassesOf(string path)
            {
                if (made.TryGetValue(path, out var bound))
                {
                    return PythonClass.Of(bound);
                }

                if (FactsOf(path) is not { } facts)
                {
                    return [];
                }

                if (facts.Classes is null)
                {
                    _facts[path] = facts = facts with { Classes = request.Held(path) is { } extract ? PythonClass.Of(extract) : [] };
                }

                return facts.Classes!;
            }
        }

        private static readonly IReadOnlyDictionary<string, string> NoFunctions = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>What was told of each file (<see cref="Reached"/>), once a bind.</summary>
        private readonly Dictionary<string, SortedSet<string>> _reached = new(StringComparer.Ordinal);

        /// <summary>The files of the tree the imports of <paramref name="file"/> may name: beside it and above it as it writes them, and as Python finds a module of the project.</summary>
        private SortedSet<string> Reached(string file, PythonRuns runs, IReadOnlySet<string> linked)
        {
            if (_reached.TryGetValue(file, out var told))
            {
                return told;
            }

            var reached = _reached[file] = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var import in Work.Each(FactsOf(file)?.Imports ?? []))
            {
                if (import.Form == CodeImportForms.Relative)
                {
                    Add(FolderOf(file), import.Target);
                }
                else if (import.Form == CodeImportForms.Rooted && !_files.Contains(file))
                {
                    // A file above the project, or beside it: pytest puts the first folder above it that is no package on the path, before the project's own.
                    var folder = FolderOf(file);

                    while (folder.Length > 0 && (linked.Contains($"{folder}/__init__.py") || linked.Contains($"{folder}/__init__.pyi")))
                    {
                        Work.Step();
                        folder = FolderOf(folder);
                    }

                    foreach (var from in runs.OnEveryPath.Select(own => OfTree(own).TrimEnd('/')).Prepend(folder))
                    {
                        Add(from, import.Target);
                    }
                }
                else if (import.Form == CodeImportForms.Rooted)
                {
                    // Where no folder of the project holds the name whole, another project of the tree may hold some of it, by where the environment has it installed.
                    var (folders, whole) = runs.TakenFromEach(OfProject(file), import.Target);

                    foreach (var from in folders.Select(from => OfTree(from).TrimEnd('/')).Concat(whole ? [] : Beyond))
                    {
                        Add(from, import.Target);
                    }
                }
            }

            reached.Remove(file);
            return reached;

            void Add(string folder, string target)
            {
                if (PythonRoots.Within(folder.Length == 0 ? target : $"{folder}/{target}") is { } path)
                {
                    reached.UnionWith(((string[])[path, $"{path}i"]).Where(linked.Contains));
                }
            }
        }

        /// <summary>Each file of <paramref name="now"/> that changed since <paramref name="before"/>, or reaches one that did or went, by the imports of either.</summary>
        private static IEnumerable<string> Reaching(IReadOnlyDictionary<string, PythonReadFile> before, IReadOnlyDictionary<string, PythonReadFile> now)
        {
            var importers = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            foreach (var (path, read) in before.Concat(now))
            {
                foreach (var import in Work.Each(read.Imports))
                {
                    (importers.TryGetValue(import, out var held) ? held : importers[import] = []).Add(path);
                }
            }

            var open = new Stack<string>(before.Keys.Concat(now.Keys).Distinct(StringComparer.Ordinal).Where(path => before.GetValueOrDefault(path)?.Blob != now.GetValueOrDefault(path)?.Blob));
            var reaching = new HashSet<string>(open, StringComparer.Ordinal);

            while (open.TryPop(out var path))
            {
                foreach (var importer in Work.Each(importers.GetValueOrDefault(path) ?? []).Where(reaching.Add))
                {
                    open.Push(importer);
                }
            }

            return [.. reaching.Where(now.ContainsKey)];
        }

        /// <summary>Reads what <paramref name="each"/> says of the files of <paramref name="run"/> whose record moved.</summary>
        /// <param name="runs">The project's runs.</param>
        /// <param name="run">The run.</param>
        /// <param name="each">Its answers: the whole run's first, then that of each other platform, of the files that ask which they run on.</param>
        /// <param name="read">What the first says of each file of the project, which is told here what all of them came to.</param>
        /// <param name="fixtures">What pytest said.</param>
        /// <param name="others">Each file of another project it read, with the module mypy knows it by.</param>
        /// <param name="bound">Where each file bound is put.</param>
        /// <param name="cancellationToken">Stops it.</param>
        private async Task AnswerAsync(PythonRuns runs, PythonRun run, IReadOnlyList<MypyRunAnswer> each, SortedDictionary<string, PythonCheckedFile> read, FixturesSaid fixtures, SortedDictionary<string, string> others, Dictionary<string, CodeGraphBoundFile> bound, CancellationToken cancellationToken)
        {
            var answer = each[0];
            var asked = run.Files.ToHashSet(StringComparer.Ordinal);
            var root = CodeGraphTreeRoot.Of(owner.FileSystem, request.Root);
            var platforms = each.Select(one => (
                Answer: one,
                Answers: one.Answers!,
                Modules: one.Modules.ToDictionary(module => module.Path, module => module.Module, StringComparer.Ordinal),
                Binder: new MypyBinder(one.Answers!, named => PathOf(one, named), request.Held, (file, name) => runs.TakenFrom(OfProject(file), name), one.Bytes),
                Lines: LinesOf(one))).ToList();

            foreach (var module in answer.Modules.Where(module => asked.Contains(module.Path)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Work.Step();
                var path = OfTree(module.Path);

                if (answer.Unparsed.TryGetValue(module.Path, out var broken))
                {
                    Unbound(path, $"mypy cannot parse it: {broken}", bound);
                    continue;
                }

                var looking = platforms.Where(one => one.Modules.ContainsKey(module.Path) && !one.Answer.Unparsed.ContainsKey(module.Path)).ToList();

                // Each file of another project it reads, and each that one does.
                foreach (var one in looking)
                {
                    var open = new Stack<string>([one.Modules[module.Path]]);

                    while (open.TryPop(out var importer))
                    {
                        foreach (var import in Work.Each(one.Answers.ImportsOf(importer)))
                        {
                            if (one.Answers.PathOf(import) is { } named && PathOf(one.Answer, named) is { } other && !_files.Contains(other) && others.TryAdd(other, import))
                            {
                                open.Push(import);
                            }
                        }
                    }
                }

                var said = FileContentHash.OfText($"{string.Join('\n', looking.Select(one => $"{one.Answers.KeyOf(one.Modules[module.Path])} {one.Lines[one.Modules[module.Path]]} {one.Answer.Bytes}"))}\n{string.Join('\n', run.Folders)}");
                read[path] = read[path].Said == said ? read[path] : read[path] with { Said = said };
                var tag = TagOf(said, path, fixtures);

                if (request.Changed?.Contains(path) == false && TagAt(path) == tag)
                {
                    continue;
                }

                if (request.Held(path) is not { } extract)
                {
                    continue;
                }

                var full = FullPath(request.Root, path);
                seen.Add((full, owner.FileSystem.StandingOf(full)));
                var text = await CodeText.OpenAsync(() => owner.FileSystem.OpenRead(full), path, cancellationToken).ConfigureAwait(false);
                bound[path] = new(fixtures.Bind(path, MypyBinder.Together([.. looking.Select(one => one.Binder.Bind(path, one.Modules[module.Path], extract, text.Slice(0, text.Length)))])), tag);
            }

            // A file mypy names, by its path from the tree's root, where the graph links it.
            string? PathOf(MypyRunAnswer one, string named)
            {
                if (one.PathOf(named) is var file && !Path.IsPathRooted(file))
                {
                    return linked.Contains(OfTree(file)) ? OfTree(file) : null;
                }

                if (root.PathOf(file) is { } path)
                {
                    return linked.Contains(path) ? path : null;
                }

                HoldTheTreesOwn(file);
                return null;
            }

            // What every class the classes of each module are built on, however far, is declared by, as the run says it.
            IReadOnlyDictionary<string, string> LinesOf(MypyRunAnswer one)
            {
                return ReachedDigests.Of(
                    one.Modules.Select(module => module.Module),
                    module => one.Answers!.PathOf(module) is { } named && PathOf(one, named) is not null ? one.Answers.BasedOn(module) : [],
                    one.Answers!.DeclaredBy);
            }
        }

        private void Unbound(string path, string why, Dictionary<string, CodeGraphBoundFile> bound)
        {
            var tag = Tag + FileContentHash.HalfOf(FileContentHash.OfText(why));

            if (request.Held(path) is { } extract && !(request.Changed?.Contains(path) == false && TagAt(path) == tag))
            {
                bound[path] = new(extract.UnboundBy(why), tag);
            }
        }

        /// <summary>What the project's files that configure anything of it hold, by their blobs.</summary>
        private string Configuration()
            => _configuration ??= string.Join('\n', Configures.Select(OfTree)
                .Concat(files.Select(FolderOf).Distinct(StringComparer.Ordinal).Select(ConfigurationOfPytest).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Where(path => FolderOf(path) != project.Folder))
                .Select(path => $"{path} {request.Entries.GetValueOrDefault(path)?.Blob}").Append($"topmost {Topmost}"));

        private string? _configuration;

        /// <summary>
        /// The folder no <c>conftest.py</c> above which is of a run of the project's tests that no file configures, as pytest started in the project's folder over all of it has it: the nearest at or above it with a <c>pyproject.toml</c>,
        /// else with a <c>setup.py</c>, else its own.
        /// </summary>
        private string Topmost => _topmost ??= AtOrAbove("pyproject.toml") ?? AtOrAbove("setup.py") ?? project.Folder;

        private string? _topmost;

        /// <summary>The nearest folder at or above the project's that holds a <paramref name="name"/>; null where none does.</summary>
        private string? AtOrAbove(string name)
        {
            for (var folder = project.Folder; ; folder = FolderOf(folder))
            {
                Work.Step();

                if (request.Entries.ContainsKey(folder.Length == 0 ? name : $"{folder}/{name}"))
                {
                    return folder;
                }

                if (folder.Length == 0)
                {
                    return null;
                }
            }
        }

        /// <summary>The file pytest takes its configuration from, of tests that stand in each folder asked for; null where none does.</summary>
        private readonly Dictionary<string, string?> _pytestBy = new(StringComparer.Ordinal);

        /// <summary>The options <paramref name="configuration"/>, a file pytest takes its own from, has every run take; null where there is none, or it sets none that can be read.</summary>
        private List<string>? OptionsOf(string? configuration)
            => configuration is null ? null : PytestConfiguration.PytestArgs(configuration, owner.FileSystem.ReadAllText(FullPath(request.Root, configuration)).ReplaceLineEndings("\n").Split('\n'), "addopts", out _);

        /// <summary>The file the tests in <paramref name="folder"/> are configured by, as pytest finds it: that of the nearest folder at or above theirs, in the tree, that holds one; null where none does. A step a folder, once.</summary>
        private string? ConfigurationOfPytest(string folder)
        {
            var open = new Stack<string>();
            string? found;

            while (!_pytestBy.TryGetValue(folder, out found))
            {
                Work.Step();
                open.Push(folder);
                found = Configures.Select(name => folder.Length == 0 ? name : $"{folder}/{name}").Where(request.Entries.ContainsKey)
                    .Select(path => (Path: path, request.Held(path)?.Gives)).Where(file => file.Gives?.Kind == PytestNaming.Kind).OrderBy(file => file.Gives!.Rank).Select(file => file.Path).FirstOrDefault();

                if (found is not null || folder.Length == 0)
                {
                    break;
                }

                folder = FolderOf(folder);
            }

            while (open.TryPop(out var below))
            {
                _pytestBy[below] = found;
            }

            return found;
        }

        private IReadOnlyList<string>? _sources;

        /// <summary>The folders of the tree the project's environment has on Python's path, where what is installed to be edited stands (<see cref="PythonInstalls.SourcesOf"/>).</summary>
        private IReadOnlyList<string> Sources => _sources ??= found.SourcesOf(keeps.Installed, project.Folder);

        /// <summary>Those of <see cref="Sources"/> that are outside the project's folder.</summary>
        private IEnumerable<string> Beyond => Sources.Where(folder => !IsOwn(folder));

        private bool IsOwn(string folder) => project.Folder.Length == 0 || folder == project.Folder || folder.StartsWith($"{project.Folder}/", StringComparison.Ordinal);

        /// <summary>The folders the project's configuration has modules looked for in - mypy's own path, and each its projects' and pytest's files name - and then those its environment does.</summary>
        private IReadOnlyList<string> Roots(string? configuration)
        {
            var roots = new List<string>();

            if (configuration is not null)
            {
                roots.AddRange(PythonRoots.OfMypy(Path.GetFileName(configuration), owner.FileSystem.ReadAllText(configuration)));
            }

            foreach (var file in new[] { "pyproject.toml", "setup.cfg", "pytest.ini", ".pytest.ini", "pytest.toml", ".pytest.toml", "tox.ini" })
            {
                roots.AddRange(request.Held(OfTree(file))?.LayoutRoots ?? []);
            }

            return [.. roots.Select(root => PythonRoots.Within(root)).OfType<string>().Concat(Sources.Where(IsOwn).Select(folder => folder == project.Folder ? string.Empty : OfProject(folder))).Distinct(StringComparer.Ordinal)];
        }

        /// <summary>The whole name of each module the file imports: a bare one's as it writes it, and its own outermost package's where it imports beside it.</summary>
        private IReadOnlyList<string> ImportsOf(string file, HashSet<string> packages)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            var beside = false;

            foreach (var import in Work.Each(FactsOf(file)?.Imports ?? []))
            {
                if (import.Form == CodeImportForms.Rooted && import.Target.EndsWith(".py", StringComparison.Ordinal))
                {
                    var module = import.Target.EndsWith("/__init__.py", StringComparison.Ordinal) ? import.Target[..^"/__init__.py".Length] : import.Target[..^".py".Length];
                    names.Add(module.Replace('/', '.'));
                }
                else
                {
                    beside |= import is { Form: CodeImportForms.Relative, Layout: false } && import.Prefix != ExtractImport.BeforeTop;
                }
            }

            if (beside && packages.Contains(FolderOf(file)))
            {
                var folder = FolderOf(file);

                while (packages.Contains(FolderOf(folder)) && folder.Length > project.Folder.Length)
                {
                    Work.Step();
                    folder = FolderOf(folder);
                }

                names.Add(NameOf(folder));
            }

            return [.. names];
        }

        /// <summary>A file's path from the project's folder, of its path from the tree's root.</summary>
        private string OfProject(string path) => project.Folder.Length == 0 ? path : path[(project.Folder.Length + 1)..];

        /// <summary>A file's path from the tree's root, of its path from the project's folder.</summary>
        private string OfTree(string own) => project.Folder.Length == 0 ? own : $"{project.Folder}/{own}";
    }

    private IProcessRunner Runner => runner;

    private IFileSystem FileSystem => fileSystem;
}
