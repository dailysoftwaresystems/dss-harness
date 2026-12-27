namespace DssHarness.Core.Codebase.Languages;

/// <summary>A Python file as the runs of a checker are planned by.</summary>
/// <param name="Path">Its path from the project's folder, with forward separators.</param>
/// <param name="Imports">The whole name of each module it imports, a dot between its parts - <c>shop.cart</c> - each once; its own package's, where it imports beside it.</param>
internal sealed record PythonRunFile(string Path, IReadOnlyList<string> Imports);

/// <summary>One run of a checker.</summary>
/// <param name="Folders">The folders a module is looked for in, in their order, before the project's own.</param>
/// <param name="Files">The files whose answers are taken of it.</param>
/// <param name="Beside">Whether its files are the modules that have a stub beside them, which a run holds in their stubs' place.</param>
internal sealed record PythonRun(IReadOnlyList<string> Folders, IReadOnlyList<string> Files, bool Beside = false)
{
    /// <summary>The folders outside the project a module is looked for in after those, full: where the other projects of the tree the project's environment has installed stand.</summary>
    public IReadOnlyList<string> Beyond { get; init; } = [];
}

/// <summary>
/// Which folders the modules of a project are looked for in, and so in how many runs a checker reads it. Python finds a module by
/// its first name in the first folder of its path that holds one, and a process holds one module of a name: so does a checker's
/// run. The path is the one Python has where a file's process starts, whichever file of the process imports: first the file's
/// folder - its own, where it is in no package, else the one its outermost package stands in - then each above it that holds a
/// <c>conftest.py</c>, which pytest puts on the path, then those the project's configuration names, then the project's own; and a
/// name none of these hold is looked for in the one folder of the project that holds a package of it, where one alone does, else in
/// each that holds a folder of it that is no package, as those of one name are one to Python, with a module a file imports there. Where
/// files take one name from different folders - two folders of tests each with a <c>helpers.py</c> - no run can answer for both,
/// for the run of one gives the other the wrong module and says nothing: so there are as many runs as that takes, at the fewest as
/// many as the folders one name is taken from, and one for a project where no name is. So too for a module with a stub beside it,
/// which are two files of one module: the stub is what a checker gives whoever imports the module, and the module itself, whose own
/// code its stub says nothing of, is read in a run of such modules alone, by its own name, so what it imports beside it is found. A name held in several folders that no file
/// imports takes no run of its own.
/// </summary>
/// <remarks>
/// A file is placed by what it imports itself. What it reaches through others may import a name its own path gives another module
/// than its run does, which the run's records tell once it ended (<see cref="Move"/>): the file is then placed in a run whose path
/// gives every name as its own does, so it is asked of twice at most and nothing of it is left to be held to the rule again.
/// </remarks>
internal sealed class PythonRuns
{
    private const string Conftest = "conftest.py";

    /// <summary>The project's own folder, which is on the path of every run, after every other.</summary>
    private const string Own = "";

    /// <summary>What a run gives of a name no folder before those every process has gives it: whatever those do.</summary>
    private const string Common = "/";

    /// <summary>What a folder on the path gives of itself taken as a package of the project's own folder (<see cref="Entry"/>): that no file of the run may take it so, for the files in it would have two names.</summary>
    private const string Below = "//";

    private readonly Dictionary<string, PythonRunFile> _files;

    /// <summary>The modules that have a stub beside them.</summary>
    private readonly HashSet<string> _beside;
    private readonly Layout _layout;

    /// <summary>The imported names a file's own folder, or one of a <c>conftest.py</c> above it, may give another module than another file's does.</summary>
    private readonly HashSet<string> _varying = new(StringComparer.Ordinal);

    /// <summary>Those of <see cref="_varying"/> each folder holds.</summary>
    private readonly Dictionary<string, List<string>> _gives = new(StringComparer.Ordinal);

    /// <summary>The folders every process has, in the order of its path, but the project's own.</summary>
    private readonly List<string> _common;

    /// <summary>The folders a file takes a module from by their path from the project's own - <c>src</c>, of <c>src.shop</c> - which a run whose path holds one cannot answer for.</summary>
    private readonly HashSet<string> _entered = new(StringComparer.Ordinal);

    private readonly List<Held> _runs = [];
    private readonly Dictionary<string, int> _alike = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> _unplaced = new(StringComparer.Ordinal);

    /// <summary>
    /// Plans the runs over <paramref name="files"/>. A step a file, a folder above it and an import; and a step a run for each
    /// different need of a name, which the runs themselves are the answer to.
    /// </summary>
    /// <param name="files">Every Python file of the project.</param>
    /// <param name="configured">The folders the project's configuration has modules looked for in, from the project's folder, in its order.</param>
    public PythonRuns(IReadOnlyList<PythonRunFile> files, IReadOnlyList<string> configured)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(configured);

        _files = files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        _beside = files.Select(file => file.Path).Where(path => _files.ContainsKey($"{path}i")).ToHashSet(StringComparer.Ordinal);
        _layout = new Layout(files, configured, _files.ContainsKey);

        var asked = files.SelectMany(file => Work.Each(file.Imports)).Select(FirstOf).ToHashSet(StringComparer.Ordinal);
        _common = [.. configured.Concat(asked.SelectMany(_layout.CommonsOf).Order(StringComparer.Ordinal)).Where(folder => folder != Own).Distinct(StringComparer.Ordinal)];
        var common = _common.ToHashSet(StringComparer.Ordinal);

        foreach (var name in asked)
        {
            foreach (var folder in Work.Each(_layout.HoldersOf(name)).Where(folder => folder != Own && !common.Contains(folder) && _layout.Starts(folder)))
            {
                _varying.Add(name);
                (_gives.TryGetValue(folder, out var names) ? names : _gives[folder] = []).Add(name);
            }
        }

        foreach (var file in files)
        {
            foreach (var import in file.Imports.Where(import => TakenFrom(file.Path, FirstOf(import)) == Own))
            {
                _entered.UnionWith(EnteredBy(import));
            }
        }

        foreach (var file in files)
        {
            Place(file.Path, whole: false);
        }
    }

    /// <summary>The runs, each file in one; none where the project has no file.</summary>
    public IReadOnlyList<PythonRun> Runs => [.. _runs.Select(RunOf)];

    /// <summary>The folders every process has on its path, whichever file it starts at, in their order, but the project's own.</summary>
    public IReadOnlyList<string> OnEveryPath => _common;

    /// <summary>Each file no run can hold, with why.</summary>
    public IReadOnlyDictionary<string, string> Unplaced => _unplaced;

    /// <summary>The folder the process that starts at the file <paramref name="path"/> takes the module <paramref name="name"/> from, from the project's; null where none of the project gives it.</summary>
    /// <param name="path">The file's path.</param>
    /// <param name="name">The module's first name.</param>
    public string? TakenFrom(string path, string name) => _layout.TakenFrom(path, name);

    /// <summary>
    /// The folders the file <paramref name="target"/> of a module is looked for in, imported by the file <paramref name="path"/>, from the project's; and whether they are all: the one that holds a module or a package of its first
    /// name, the first on the path of the process that starts there, takes the name whole; where none does, the name is a namespace of every folder on the path that holds it, and may be of one outside the project too: those of the file's own path that hold the target, and of those every process has the first that does.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="target">The module's file, from the folder it stands in: <c>shop/cart.py</c>.</param>
    public (IReadOnlyList<string> Folders, bool Whole) TakenFromEach(string path, string target) => _layout.FoldersOf(path, target);

    /// <summary>
    /// Holds each file of the run at <paramref name="run"/>, once it ended, to what its own path gives: one that reaches, through
    /// the files it imports, a file that imports a name the run gave another module than the file's own path does is taken out and
    /// placed in a run whose path is its own for every name. Answers the runs that got a file, to be made - again, where they were
    /// made. A step a file the run read and an import of it, and one for each name that varies a file reaches.
    /// </summary>
    /// <param name="run">The run's place among <see cref="Runs"/>.</param>
    /// <param name="imported">The project's files a file of the run's imports, as the checker's records say them.</param>
    public IReadOnlyCollection<int> Move(int run, Func<string, IEnumerable<string>> imported)
    {
        ArgumentNullException.ThrowIfNull(imported);

        var held = _runs[run];

        if (_varying.Count == 0 || held.Whole)
        {
            return [];
        }

        // Each file read by the run, by what imports it; and the files that import each name that varies.
        var importers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var asking = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var open = new Stack<string>(held.Files);
        var read = new HashSet<string>(held.Files, StringComparer.Ordinal);

        while (open.TryPop(out var file))
        {
            foreach (var name in Work.Each(_files[file].Imports).Select(FirstOf).Where(_varying.Contains).Distinct(StringComparer.Ordinal))
            {
                (asking.TryGetValue(name, out var files) ? files : asking[name] = []).Add(file);
            }

            foreach (var other in Work.Each(imported(file)).Where(_files.ContainsKey))
            {
                (importers.TryGetValue(other, out var files) ? files : importers[other] = []).Add(file);

                if (read.Add(other))
                {
                    open.Push(other);
                }
            }
        }

        var moved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (name, files) in asking)
        {
            var given = Given(held, name);
            var reaching = new HashSet<string>(files, StringComparer.Ordinal);
            var next = new Stack<string>(files);

            while (next.TryPop(out var file))
            {
                if (ValueOf(file, name) != given)
                {
                    moved.Add(file);
                }

                foreach (var importer in Work.Each(importers.GetValueOrDefault(file) ?? []).Where(reaching.Add))
                {
                    next.Push(importer);
                }
            }
        }

        moved.IntersectWith(held.Files);
        held.Files.RemoveAll(moved.Contains);
        return [.. moved.Order(StringComparer.Ordinal).Select(file => Place(file, whole: true)).OfType<int>().ToHashSet()];
    }

    /// <summary>What the run gives of a name that varies: the folder that holds it before those every process has, else what those give.</summary>
    private static string Given(Held run, string name) => run.Taken.GetValueOrDefault(name, Common);

    /// <summary>What the path of the process that starts at <paramref name="path"/> gives of a name that varies, as <see cref="Given"/> says a run's.</summary>
    private string ValueOf(string path, string name) => _layout.LocalOf(path, name) is { } folder && _gives.ContainsKey(folder) ? folder : Common;

    /// <summary>
    /// Places the file <paramref name="path"/> in the first run whose path gives what it needs, else in one of its own: each name
    /// that varies it imports from where its own path takes it - <paramref name="whole"/>, in the run whose path is its own, so
    /// whatever it reaches finds what its own path gives. The run's place; null where no run can hold it.
    /// </summary>
    private int? Place(string path, bool whole)
    {
        // The names a run must give, by what; and the folders on its path for it.
        var need = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var folders = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var import in Work.Each(_files[path].Imports))
        {
            var name = FirstOf(import);
            var from = TakenFrom(path, name);

            if (_varying.Contains(name) && ValueOf(path, name) == Common && !Needs(name, Common))
            {
                return Clash(name);
            }

            if (from == Own)
            {
                foreach (var folder in EnteredBy(import))
                {
                    Work.Step();

                    if (!Needs(Entry(folder), Common))
                    {
                        return Clash(folder);
                    }
                }
            }
            else if (from is not null)
            {
                folders.Add(from);
            }
        }

        foreach (var folder in whole ? folders.Union(_layout.LocalsOf(path).Where(_gives.ContainsKey), StringComparer.Ordinal).ToList() : [.. folders])
        {
            folders.Add(folder);

            foreach (var name in Work.Each(_gives.GetValueOrDefault(folder) ?? []))
            {
                // A folder before it on the file's own path gives the name first.
                if (ValueOf(path, name) is var given && !Needs(name, given))
                {
                    return Clash(name);
                }
            }

            if (_entered.Contains(folder) && !Needs(Entry(folder), Below))
            {
                return Clash(folder);
            }
        }

        // Files of one need are in one run, found by it at once; a run whose path is its files' own holds those of that path alone.
        var beside = _beside.Contains(path);
        var key = $"{whole}{beside}\n{string.Join('\n', need.Select(name => $"{name.Key}\0{name.Value}"))}";

        if (!_alike.TryGetValue(key, out var run))
        {
            run = whole ? -1 : _runs.FindIndex(held => !held.Whole && held.Beside == beside && need.All(name =>
            {
                Work.Step();
                return !held.Taken.TryGetValue(name.Key, out var taken) || taken == name.Value;
            }));

            if (run < 0)
            {
                run = _runs.Count;
                _runs.Add(new Held(whole, beside));
            }

            foreach (var (name, from) in need)
            {
                _runs[run].Taken[name] = from;
            }

            _alike[key] = run;
        }

        _runs[run].Folders.UnionWith(folders);
        _runs[run].Files.Add(path);
        return run;

        bool Needs(string name, string from) => need.TryAdd(name, from) || need[name] == from;

        int? Clash(string name)
        {
            _unplaced[path] = $"it takes its modules from folders that give the name '{name}' to two, and one process holds one module of a name";
            return null;
        }
    }

    /// <summary>The run <paramref name="held"/>: the folders its files' own paths begin with, then those every process has.</summary>
    private PythonRun RunOf(Held held)
        => new([.. held.Folders.Where(_gives.ContainsKey), .. _common.Where(folder => !_entered.Contains(folder) || held.Folders.Contains(folder))], [.. held.Files], held.Beside);

    /// <summary>The first part of a module's whole name.</summary>
    private static string FirstOf(string module) => module.IndexOf('.', StringComparison.Ordinal) is var at and >= 0 ? module[..at] : module;

    /// <summary>The folders the module <paramref name="module"/> is in by its name, taken from the project's own folder: <c>src</c> and <c>src/shop</c>, of <c>src.shop.cart</c>.</summary>
    private static IEnumerable<string> EnteredBy(string module)
    {
        for (var at = module.IndexOf('.', StringComparison.Ordinal); at >= 0; at = module.IndexOf('.', at + 1))
        {
            yield return module[..at].Replace('.', '/');
        }
    }

    /// <summary>What a run says of whether <paramref name="folder"/> is on its path or is taken as a package: no module's name.</summary>
    private static string Entry(string folder) => $"/{folder}";

    /// <summary>The folder of <paramref name="path"/>; empty for a path at the project's own.</summary>
    private static string FolderOf(string path) => path.LastIndexOf('/') is var at and >= 0 ? path[..at] : Own;

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>A run as it is filled: what it gives of each name that a file of it needs told, the folders put on its path for them, and its files.</summary>
    /// <param name="whole">Whether every name that varies is told, for files whose imports' imports need it.</param>
    /// <param name="beside">Whether its files have a stub beside them.</param>
    private sealed class Held(bool whole, bool beside)
    {
        public bool Beside { get; } = beside;

        public bool Whole { get; } = whole;

        public Dictionary<string, string> Taken { get; } = new(StringComparer.Ordinal);

        public SortedSet<string> Folders { get; } = new(StringComparer.Ordinal);

        public List<string> Files { get; } = [];
    }

    /// <summary>Which folders of a project hold a module or a package of a name, which are packages, and what the path of a process that starts in each is.</summary>
    private sealed class Layout
    {
        private readonly HashSet<string> _packages;
        private readonly HashSet<string> _conftests;
        private readonly IReadOnlyList<string> _configured;

        /// <summary>The folders that hold a module, a package or a folder of Python files of each name, in ordinal order.</summary>
        private readonly Dictionary<string, SortedSet<string>> _holders = new(StringComparer.Ordinal);

        /// <summary>What <see cref="CommonsOf"/> answered of each name.</summary>
        private readonly Dictionary<string, IReadOnlyList<string>> _commons = new(StringComparer.Ordinal);

        private readonly Func<string, bool> _isFile;

        /// <summary>Every module a file imports, by its first name.</summary>
        private readonly ILookup<string, string> _imported;

        /// <summary>The folder a process that starts at a file of each folder begins its path with.</summary>
        private readonly Dictionary<string, string> _starts = new(StringComparer.Ordinal);

        /// <summary>The nearest folder at or above each that holds a <c>conftest.py</c> and is no package; null where none does.</summary>
        private readonly Dictionary<string, string?> _above = new(StringComparer.Ordinal);

        public Layout(IReadOnlyList<PythonRunFile> files, IReadOnlyList<string> configured, Func<string, bool> isFile)
        {
            _configured = configured;
            _isFile = isFile;
            _standing = new(() => Standing(files).ToLookup(file => file.Below, file => file.Folder, StringComparer.Ordinal));
            _packages = files.Where(file => NameOf(file.Path) is "__init__.py" or "__init__.pyi").Select(file => FolderOf(file.Path)).ToHashSet(StringComparer.Ordinal);
            _conftests = files.Where(file => NameOf(file.Path) == Conftest).Select(file => FolderOf(file.Path)).ToHashSet(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var file in files)
            {
                Work.Step();
                var name = NameOf(file.Path);
                Holds(FolderOf(file.Path), name[..name.LastIndexOf('.')]);
                _ = StartOf(FolderOf(file.Path));

                // Each folder above it, once, holds the one below it.
                for (var folder = FolderOf(file.Path); folder.Length > 0 && seen.Add(folder); folder = FolderOf(folder))
                {
                    Work.Step();
                    Holds(FolderOf(folder), NameOf(folder));
                }
            }

            _begun = [.. _starts.Values];
            _imported = files.SelectMany(file => Work.Each(file.Imports)).Distinct(StringComparer.Ordinal).ToLookup(FirstOf, StringComparer.Ordinal);

            void Holds(string folder, string name) => (_holders.TryGetValue(name, out var folders) ? folders : _holders[name] = new(StringComparer.Ordinal)).Add(folder);
        }

        /// <summary>The folders a path of some file of the project begins with.</summary>
        private readonly HashSet<string> _begun;

        /// <summary>Whether <paramref name="folder"/> is on the path of some process before the folders every process has.</summary>
        public bool Starts(string folder) => _begun.Contains(folder) || (_conftests.Contains(folder) && !_packages.Contains(folder));

        /// <summary>The folders that hold a module or a package named <paramref name="name"/>.</summary>
        public IReadOnlyCollection<string> HoldersOf(string name) => _holders.TryGetValue(name, out var folders) ? folders : [];

        /// <summary>The folder the process that starts at the file <paramref name="path"/> takes the module <paramref name="name"/> from; null where none of the project holds it, or several do and nothing says which.</summary>
        public string? TakenFrom(string path, string name) => LocalOf(path, name) ?? CommonOf(name);

        /// <summary>The first folder of that process's path that holds <paramref name="name"/> before those every process has; null where none does.</summary>
        public string? LocalOf(string path, string name)
        {
            if (!_holders.TryGetValue(name, out var holders))
            {
                return null;
            }

            return LocalsOf(path).FirstOrDefault(holders.Contains);
        }

        /// <summary>The folders the path of the process that starts at the file <paramref name="path"/> begins with, in its order.</summary>
        public IEnumerable<string> LocalsOf(string path)
        {
            var start = StartOf(FolderOf(path));
            yield return start;

            for (var above = AboveOf(start); above is not null; above = above.Length == 0 ? null : AboveOf(FolderOf(above)))
            {
                Work.Step();

                if (above != start)
                {
                    yield return above;
                }
            }
        }

        /// <summary>
        /// The folder every process takes the module <paramref name="name"/> from where no folder of its own holds it: the first the
        /// configuration names, the project's own, else the one that holds an outermost package of it; null where none does, or
        /// several do. Looked for once a name.
        /// </summary>
        public string? CommonOf(string name) => CommonsOf(name).FirstOrDefault();

        /// <summary>
        /// The folders every process takes the module <paramref name="name"/> from: the first on its path - those the configuration names, the project's own - that holds a module or a package of it, else each there that holds a
        /// folder of it that is no package, as those of one name are one to Python. Where none there holds it, the one that holds an outermost package of it, else each that holds a folder of it with a module a file imports. A step
        /// a holder of the name and a module imported by it, once a name.
        /// </summary>
        public IReadOnlyList<string> CommonsOf(string name)
        {
            if (!_commons.TryGetValue(name, out var common))
            {
                var holders = _holders.GetValueOrDefault(name) ?? [];
                var onPath = _configured.Append(Own).Where(holders.Contains).Distinct(StringComparer.Ordinal).ToList();

                _commons[name] = common = onPath.Find(folder => IsWhole(folder, name)) is { } first ? [first]
                    : onPath.Count > 0 ? onPath
                    : Work.Each(holders).Where(holder => _packages.Contains($"{holder}/{name}") && !_packages.Contains(holder)).Take(2).ToList() is { Count: > 0 } packages ? (packages is [var one] ? [one] : [])
                    : [.. Work.Each(_imported[name]).Where(module => module.Contains('.', StringComparison.Ordinal)).Select(module => module.Replace('.', '/'))
                        .SelectMany(module => ((string[])[$"{module}.py", $"{module}.pyi", $"{module}/__init__.py", $"{module}/__init__.pyi"]).SelectMany(file => Work.Each(_standing.Value[file])))
                        .Where(holder => !_packages.Contains(holder)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            }

            return common;
        }

        /// <summary>As <see cref="PythonRuns.TakenFromEach"/> says. A step a folder the file's own path begins with; and once for a target, one for each folder that holds it.</summary>
        public (IReadOnlyList<string> Folders, bool Whole) FoldersOf(string path, string target)
        {
            var name = target.IndexOf('/', StringComparison.Ordinal) is var at and >= 0 ? target[..at] : target[..target.LastIndexOf('.')];

            if (!_holders.TryGetValue(name, out var holders))
            {
                return ([], false);
            }

            var commons = CommonsOf(name);
            var folders = LocalsOf(path).Where(holders.Contains).ToList();

            // Of those every process has, one that takes the name whole is the only one.
            if (folders.Concat(commons.Take(1)).FirstOrDefault(folder => IsWhole(folder, name)) is { } first)
            {
                return ([first], true);
            }

            return ([.. Work.Each(folders).Where(folder => Holds(folder, target)).Union(CommonOf(name, commons, target), StringComparer.Ordinal)], false);
        }

        /// <summary>
        /// Of <paramref name="commons"/>, the folders every process has the namespace <paramref name="name"/> from, the one a process takes the file <paramref name="target"/> from: the first that holds it, and the project's own
        /// where that does too, which pyright looks in before any other. Told once a target.
        /// </summary>
        private IReadOnlyList<string> CommonOf(string name, IReadOnlyList<string> commons, string target)
        {
            if (!_taken.TryGetValue(target, out var taken))
            {
                var order = _order.TryGetValue(name, out var held) ? held : _order[name] = Work.Each(commons).Index().ToDictionary(folder => folder.Item, folder => folder.Index, StringComparer.Ordinal);
                var holding = Work.Each(_standing.Value[target]).Concat(Work.Each(_standing.Value[$"{target}i"])).Where(order.ContainsKey).ToList();
                _taken[target] = taken = holding.Count == 0 ? [] : [.. ((string[])[holding.MinBy(folder => order[folder])!, .. holding.Where(folder => folder == Own)]).Distinct(StringComparer.Ordinal)];
            }

            return taken;
        }

        private readonly Dictionary<string, IReadOnlyList<string>> _taken = new(StringComparer.Ordinal);

        /// <summary>The place of each folder <see cref="CommonsOf"/> answered of a name, by the name.</summary>
        private readonly Dictionary<string, Dictionary<string, int>> _order = new(StringComparer.Ordinal);

        private bool Holds(string folder, string target)
        {
            var path = folder.Length == 0 ? target : $"{folder}/{target}";
            return _isFile(path) || _isFile($"{path}i");
        }

        /// <summary>Whether <paramref name="folder"/> holds a module or a package named <paramref name="name"/>, and no mere folder of it.</summary>
        private bool IsWhole(string folder, string name)
        {
            var path = folder.Length == 0 ? name : $"{folder}/{name}";
            return _packages.Contains(path) || _isFile($"{path}.py") || _isFile($"{path}.pyi");
        }

        /// <summary>The folders each file of a name that is a mere folder somewhere stands below, by its path from there: a step a file and a folder above it.</summary>
        private readonly Lazy<ILookup<string, string>> _standing;

        private IEnumerable<(string Below, string Folder)> Standing(IReadOnlyList<PythonRunFile> files)
        {
            foreach (var file in files)
            {
                for (var folder = FolderOf(file.Path); folder.Length > 0;)
                {
                    Work.Step();
                    var above = FolderOf(folder);

                    if (!_packages.Contains(folder))
                    {
                        yield return (above.Length == 0 ? file.Path : file.Path[(above.Length + 1)..], above);
                    }

                    folder = above;
                }
            }
        }

        /// <summary>The folder a process that starts at a file of <paramref name="folder"/> begins its path with: itself where it is no package, else the one its outermost package stands in.</summary>
        private string StartOf(string folder)
        {
            var open = new Stack<string>();

            while (!_starts.ContainsKey(folder) && _packages.Contains(folder) && folder.Length > 0)
            {
                Work.Step();
                open.Push(folder);
                folder = FolderOf(folder);
            }

            if (!_starts.TryGetValue(folder, out var start))
            {
                _starts[folder] = start = folder;
            }

            while (open.TryPop(out var below))
            {
                _starts[below] = start;
            }

            return start;
        }

        private string? AboveOf(string folder)
        {
            var open = new Stack<string>();
            string? above;

            while (!_above.TryGetValue(folder, out above))
            {
                Work.Step();
                open.Push(folder);

                if (_conftests.Contains(folder) && !_packages.Contains(folder))
                {
                    above = folder;
                    break;
                }

                if (folder.Length == 0)
                {
                    break;
                }

                folder = FolderOf(folder);
            }

            while (open.TryPop(out var below))
            {
                _above[below] = above;
            }

            return above;
        }
    }
}
