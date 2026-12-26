using System.Text.Json.Serialization;
using DssHarness.Core.Orchestration;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a bind keeps of a tree's Python: each project it bound, with what it read of each file, so the next one, in this process or another, reads what changed alone.
/// Kept as a record and a journal after it (<see cref="IJournaledRecord{TSelf, TLine}"/>): a bind writes what it left otherwise, not all it keeps.
/// </summary>
internal sealed record PythonBindRecord : ICodeGraphResolvedRecord, IJournaledRecord<PythonBindRecord, PythonBindChange>
{
    /// <summary>The name its journal's lines carry, made anew by each whole writing (<see cref="JournalLines.MadeName"/>); written first.</summary>
    [JsonPropertyOrder(-1)]
    public string? Journal { get; init; }

    /// <inheritdoc/>
    [JsonIgnore]
    public string Writing => Journal ?? string.Empty;

    /// <summary>Each project a checker answered of, by its folder from the tree's root.</summary>
    public IReadOnlyDictionary<string, PythonBoundProject> Projects { get; init; } = new Dictionary<string, PythonBoundProject>(StringComparer.Ordinal);

    /// <summary>Why what mypy kept of a project was taken out at this bind, by the project's folder: what the next one, which finds none, says.</summary>
    public IReadOnlyDictionary<string, string> Broken { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>How much it holds, which its journal holds no more of (<see cref="JournalLines.Takes"/>).</summary>
    [JsonIgnore]
    public int Size => Projects.Count + Broken.Count + Projects.Values.Sum(project => project.Size);

    /// <inheritdoc/>
    public string? Problem()
        => Projects is null || Broken is null || Projects.Any(project => project.Key is null || project.Value?.IsWhole != true) ? "a project it holds is not whole" : null;

    /// <summary>What this record, kept after <paramref name="before"/>, holds otherwise, as a line of the journal <paramref name="journal"/>. A look at each thing either holds.</summary>
    /// <param name="before">The record before it.</param>
    /// <param name="journal">The journal.</param>
    public PythonBindChange Since(PythonBindRecord before, string journal)
    {
        ArgumentNullException.ThrowIfNull(before);

        return new(
            journal,
            Projects.Select(project => (project.Key, Change: project.Value.Since(before.Projects.GetValueOrDefault(project.Key)))).Where(project => project.Change is not null).ToDictionary(project => project.Key, project => project.Change!, StringComparer.Ordinal),
            [.. before.Projects.Keys.Where(folder => !Projects.ContainsKey(folder))],
            Broken,
            JournalLines.MadeName());
    }

    /// <inheritdoc/>
    IJournalReplay<PythonBindRecord, PythonBindChange> IJournaledRecord<PythonBindRecord, PythonBindChange>.Replaying() => new Replay(this);

    /// <summary>A record as the lines of its journal are taken on after it, each project one is of held once, to be put in.</summary>
    /// <param name="record">The record the lines follow.</param>
    private sealed class Replay(PythonBindRecord record) : IJournalReplay<PythonBindRecord, PythonBindChange>
    {
        private readonly HashSet<string> _held = new(StringComparer.Ordinal);
        private Dictionary<string, PythonBoundProject>? _projects;
        private IReadOnlyDictionary<string, string> _broken = record.Broken;

        /// <inheritdoc/>
        public string? Take(PythonBindChange line)
        {
            var projects = _projects ??= new(record.Projects, StringComparer.Ordinal);

            if (line.Put.FirstOrDefault(put => put.Value.Gone is not null && !projects.ContainsKey(put.Key)) is { Value: not null } unknown)
            {
                return $"it says what is otherwise of the project at '{unknown.Key}', which is not there";
            }

            foreach (var folder in line.Removed)
            {
                projects.Remove(folder);
                _held.Remove(folder);
            }

            foreach (var (folder, change) in line.Put)
            {
                if (change.Gone is null)
                {
                    projects[folder] = change.Put;
                    _held.Remove(folder);
                }
                else
                {
                    projects[folder] = (_held.Add(folder) ? projects[folder].Held() : projects[folder]).Take(change.Put, change.Gone);
                }
            }

            _broken = line.Broken;
            return null;
        }

        /// <inheritdoc/>
        public PythonBindRecord Left(out string? problem)
        {
            problem = null;
            return _projects is { } projects ? record with { Projects = projects, Broken = _broken } : record;
        }
    }
}

/// <summary>A line of the journal of what a bind keeps of a tree's Python (<see cref="PythonBindRecord"/>): what one bind left otherwise.</summary>
/// <param name="Journal">The journal it is a line of.</param>
/// <param name="Put">Each project that is otherwise, by its folder.</param>
/// <param name="Removed">Each project that is there no more.</param>
/// <param name="Broken">As <see cref="PythonBindRecord.Broken"/> is after it.</param>
/// <param name="Mark">A name made anew for this line (<see cref="JournalLines.MadeName"/>), written last on it.</param>
internal sealed record PythonBindChange(
    string Journal,
    IReadOnlyDictionary<string, PythonProjectChange> Put,
    IReadOnlyList<string> Removed,
    IReadOnlyDictionary<string, string> Broken,
    [property: JsonPropertyOrder(1)] string Mark) : IJournalLine
{
    /// <summary>What it adds to its journal: itself and each thing it puts in or takes out.</summary>
    [JsonIgnore]
    public int Units => 1 + (Removed?.Count ?? 0) + (Broken?.Count ?? 0) + (Put?.Values.Sum(project => 1 + (project?.Put?.Size ?? 0) + (project?.Gone?.Values.Sum(gone => gone?.Count ?? 0) ?? 0)) ?? 0);

    /// <summary>What names the writing of the record after it: its journal, which a line leaves as it was.</summary>
    string IJournalLine.Writing => Journal;

    /// <inheritdoc/>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Journal) ? "it names no journal"
            : JournalLines.MarkProblem(Mark) is { } mark ? mark
            : Put is null || Removed is null || Broken is null || Put.Values.Any(project => project?.Put?.IsWhole != true || project.Gone?.Values.Any(gone => gone is null) == true) ? "it misses a list"
            : null;
}

/// <summary>What one bind left otherwise of a project.</summary>
/// <param name="Put">The project after it, of each of its lists by a name what is new or otherwise alone; all of them where <paramref name="Gone"/> is null.</param>
/// <param name="Gone">What is there no more, by the list; null where <paramref name="Put"/> is the project whole.</param>
internal sealed record PythonProjectChange(PythonBoundProject Put, IReadOnlyDictionary<string, IReadOnlyList<string>>? Gone);

/// <summary>What a bind keeps of a project.</summary>
internal sealed record PythonBoundProject
{
    /// <summary>What tells its checker from another (<see cref="MypyTool.Key"/>).</summary>
    public string Checker { get; init; } = string.Empty;

    /// <summary>What tells its pytest from another (<see cref="PytestTool.Key"/>); empty where it had none.</summary>
    public string Pytest { get; init; } = string.Empty;

    /// <summary>What the files that configure it held.</summary>
    public string Configuration { get; init; } = string.Empty;

    /// <summary>Why its pytest, or a run of it over some of its tests, did not answer; null where it did, or was not asked. What it left unbound is but for that as its checker had it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Untold { get; init; }

    /// <summary>Whether its pytest is there and did not answer: it is asked again at every sync until it does.</summary>
    [JsonIgnore]
    public bool PytestIsOwed => Untold is not null && Pytest.Length > 0;

    /// <summary>Whether what mypy kept as it answered this is in the place the record is in; not where the record alone was taken from another tree's, whose cache is copied when mypy is first asked here.</summary>
    public bool Cached { get; init; } = true;

    /// <summary>What each file of the project held, each of <see cref="Others"/> and each its pytest loaded, by its path from the root: the text its checker and pytest answered of, empty of one not there; and empty where a run that failed may have read another since.</summary>
    public IReadOnlyDictionary<string, string> Blobs { get; init; } = None<string>();

    /// <summary>What was read of each file the bind looked at, by its path from the root.</summary>
    public IReadOnlyDictionary<string, PythonFileFacts> Facts { get; init; } = None<PythonFileFacts>();

    /// <summary>Each file of the tree, of another project, its checker read, by its path from the root, with the module mypy knew it by; empty where pyright read it.</summary>
    public IReadOnlyDictionary<string, string> Others { get; init; } = None<string>();

    /// <summary>What pytest said of each file of tests.</summary>
    public IReadOnlyDictionary<string, PythonTestFile> Tests { get; init; } = None<PythonTestFile>();

    /// <summary>Of one pyright bound, each file with what it held and imported; null of one mypy bound, whose own records say it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, PythonReadFile>? Files { get; init; }

    /// <summary>Of one pyright bound, what each file's fixtures were; none of one mypy bound, whose files' tags hold it.</summary>
    public IReadOnlyDictionary<string, string> Given { get; init; } = None<string>();

    /// <summary>What mypy's records said of each file, by its path from the root; none of a project pyright bound.</summary>
    public IReadOnlyDictionary<string, PythonCheckedFile> Checked { get; init; } = None<PythonCheckedFile>();

    /// <summary>What mypy's own record said of each module that was asked of, by its run and its name (<see cref="ModuleOf"/>).</summary>
    public IReadOnlyDictionary<string, MypyCheckedModule> Modules { get; init; } = None<MypyCheckedModule>();

    /// <summary>Each file mypy could not parse, by its path from the root, with its words.</summary>
    public IReadOnlyDictionary<string, string> Unparsed { get; init; } = None<string>();

    /// <summary>Each file whose own comments have mypy say nothing of it, by its path from the root (<see cref="MypySettings.Without(ReadOnlySpan{byte})"/>): read without them.</summary>
    public IReadOnlyDictionary<string, bool> Silent { get; init; } = None<bool>();

    /// <summary>What <see cref="Modules"/> has the module <paramref name="module"/> of the run <paramref name="run"/> by.</summary>
    public static string ModuleOf(string run, string module) => $"{run} {module}";

    /// <summary>How much it holds.</summary>
    [JsonIgnore]
    public int Size => Lists.Sum(list => list.Count(this));

    /// <summary>Whether it holds all a project does.</summary>
    [JsonIgnore]
    public bool IsWhole
        => this is { Checker.Length: > 0, Pytest: not null, Configuration.Length: > 0 }
            && Holds(Blobs, _ => true) && Holds(Facts, facts => facts is { Of: not null, Imports: not null, Asks: not null } && facts.Classes?.All(type => type is { Id: not null, Bases: not null, Functions: not null }) != false) && Holds(Others, _ => true) && Holds(Given, _ => true) && Holds(Silent, _ => true) && Holds(Unparsed, _ => true)
            && Holds(Tests, file => file is { Key.Length: > 0, Uses: not null } && file.Through?.Any(string.IsNullOrEmpty) != true && file.Uses.All(use => use is { Test.Length: > 0, Fixtures: not null }))
            && (Files is null || Holds(Files, file => file is { Blob: not null, Imports: not null }))
            && Holds(Checked, file => file is { Key.Length: > 0, Said: not null })
            && Holds(Modules, module => module is { Path.Length: > 0, Stamp.Length: > 0, Imports: not null });

    /// <summary>What it, kept after <paramref name="before"/>, holds otherwise; null where nothing is.</summary>
    /// <param name="before">The project before it; null where there was none.</param>
    public PythonProjectChange? Since(PythonBoundProject? before)
    {
        if (ReferenceEquals(before, this))
        {
            return null;
        }

        if (before is null || (before.Files is null) != (Files is null))
        {
            return new(this, null);
        }

        var gone = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var put = Lists.Aggregate(this, (project, list) => list.Since(before, project, gone));

        return put.Size == 0 && gone.Count == 0 && Alone(put) == Alone(before) ? null : new(put, gone);

        // What of it is in no list.
        static (string, string, string, string?, bool) Alone(PythonBoundProject project) => (project.Checker, project.Pytest, project.Configuration, project.Untold, project.Cached);
    }

    /// <summary>It with lists of its own, which <see cref="Take"/> puts in. A step each thing it holds.</summary>
    public PythonBoundProject Held() => Lists.Aggregate(this, (project, list) => list.Held(project));

    /// <summary>It, held (<see cref="Held"/>), once <paramref name="put"/> is put in and <paramref name="gone"/> taken out. A step each thing they hold.</summary>
    public PythonBoundProject Take(PythonBoundProject put, IReadOnlyDictionary<string, IReadOnlyList<string>> gone)
        => Lists.Aggregate(put, (project, list) => list.Take(this, project, gone));

    private static Dictionary<string, T> None<T>() => new(StringComparer.Ordinal);

    private static bool Holds<T>(IReadOnlyDictionary<string, T>? list, Func<T, bool> whole) => list is not null && list.All(one => one.Key.Length > 0 && one.Value is not null && whole(one.Value));

    /// <summary>Each of its lists by a name, once: what counts, compares and puts together a project goes over these.</summary>
    private static readonly IReadOnlyList<IKeptList> Lists =
    [
        new KeptList<string>("blobs", project => project.Blobs, (project, held) => project with { Blobs = held }),
        new KeptList<PythonFileFacts>("facts", project => project.Facts, (project, held) => project with { Facts = held }),
        new KeptList<string>("others", project => project.Others, (project, held) => project with { Others = held }),
        new KeptList<PythonTestFile>("tests", project => project.Tests, (project, held) => project with { Tests = held }),
        new KeptList<PythonReadFile>("files", project => project.Files, (project, held) => project with { Files = held }),
        new KeptList<string>("given", project => project.Given, (project, held) => project with { Given = held }),
        new KeptList<PythonCheckedFile>("checked", project => project.Checked, (project, held) => project with { Checked = held }),
        new KeptList<MypyCheckedModule>("modules", project => project.Modules, (project, held) => project with { Modules = held }),
        new KeptList<string>("unparsed", project => project.Unparsed, (project, held) => project with { Unparsed = held }),
        new KeptList<bool>("silent", project => project.Silent, (project, held) => project with { Silent = held }),
    ];

    private interface IKeptList
    {
        /// <summary>How many it has.</summary>
        int Count(PythonBoundProject project);

        /// <summary><paramref name="now"/> with those alone that <paramref name="before"/> has not, or has otherwise; each it has no more is put in <paramref name="gone"/>.</summary>
        PythonBoundProject Since(PythonBoundProject before, PythonBoundProject now, Dictionary<string, IReadOnlyList<string>> gone);

        /// <summary>The project with a list of its own, to be put in.</summary>
        PythonBoundProject Held(PythonBoundProject project);

        /// <summary><paramref name="put"/> with the list of <paramref name="held"/>, once its own is put in and what is gone taken out.</summary>
        PythonBoundProject Take(PythonBoundProject held, PythonBoundProject put, IReadOnlyDictionary<string, IReadOnlyList<string>> gone);
    }

    private sealed class KeptList<T>(string name, Func<PythonBoundProject, IReadOnlyDictionary<string, T>?> of, Func<PythonBoundProject, IReadOnlyDictionary<string, T>, PythonBoundProject> with) : IKeptList
        where T : notnull
    {
        public int Count(PythonBoundProject project) => of(project)?.Count ?? 0;

        public PythonBoundProject Since(PythonBoundProject before, PythonBoundProject now, Dictionary<string, IReadOnlyList<string>> gone)
        {
            if (of(now) is not { } held || of(before) is not { } last)
            {
                return now;
            }

            if (Work.Each(last.Keys).Where(key => !held.ContainsKey(key)).ToList() is { Count: > 0 } none)
            {
                gone[name] = none;
            }

            // One kept from the last bind is the very one it read, or says the same.
            return with(now, Work.Each(held).Where(one => !(last.TryGetValue(one.Key, out var was) && was.Equals(one.Value))).ToDictionary(StringComparer.Ordinal));
        }

        public PythonBoundProject Held(PythonBoundProject project) => of(project) is { } held ? with(project, new Dictionary<string, T>(Work.Each(held), StringComparer.Ordinal)) : project;

        public PythonBoundProject Take(PythonBoundProject held, PythonBoundProject put, IReadOnlyDictionary<string, IReadOnlyList<string>> gone)
        {
            if (of(held) is not Dictionary<string, T> into)
            {
                return put;
            }

            foreach (var key in Work.Each(gone.GetValueOrDefault(name) ?? []))
            {
                into.Remove(key);
            }

            foreach (var (key, value) in Work.Each(of(put) ?? new Dictionary<string, T>(StringComparer.Ordinal)))
            {
                into[key] = value;
            }

            return with(put, into);
        }
    }
}

/// <summary>What a bind by pyright keeps of a file.</summary>
internal sealed record PythonReadFile
{
    /// <summary>What it held.</summary>
    public string Blob { get; init; } = string.Empty;

    /// <summary>The files of the tree its imports may name, by their paths from the root.</summary>
    public IReadOnlyList<string> Imports { get; init; } = [];
}

/// <summary>What mypy's records say of a file, told while they are as they were (<see cref="MypyAnswers.KeyOf"/>) with no name of them read.</summary>
internal sealed record PythonCheckedFile
{
    /// <summary>What tells its records from others.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Whether it asks which platform it runs on.</summary>
    public bool Platforms { get; init; }

    /// <summary>What tells what every run of mypy said of it from any other answer: what its tag is made of besides its fixtures; empty of one no run was asked of by its own name.</summary>
    public string Said { get; init; } = string.Empty;
}

/// <summary>What of a file's extract every bind goes over, whichever files changed: what it imports, what its code asks pytest for and, where pyright binds, its classes.</summary>
internal sealed record PythonFileFacts
{
    /// <summary>The name of the extract that holds it (<see cref="CodeGraphFileEntry.Extract"/>), which another text, reader or setting it is read with has otherwise.</summary>
    public string Of { get; init; } = string.Empty;

    /// <summary>What it imports.</summary>
    public IReadOnlyList<ExtractImport> Imports { get; init; } = [];

    /// <summary>Whether it holds a test, or what a type tells to be one.</summary>
    public bool Tests { get; init; }

    /// <summary>Of a file that holds a test, makes a fixture or asks for one, and of a package's own: each of those, each node that asks and each that holds another; none of any other.</summary>
    public IReadOnlyList<PythonAsker> Asks { get; init; } = [];

    /// <summary>Its classes as the extract is bound; null where no bind asked for them, as none by mypy does, whose own records say their orders.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PythonClass>? Classes { get; init; }

    /// <summary>What a bind goes over of <paramref name="extract"/>, whose name is <paramref name="of"/>. A step a node and a reference.</summary>
    /// <param name="extract">The file's extract, bound or not.</param>
    /// <param name="of">The extract's name.</param>
    /// <param name="package">Whether the file is a package's own, whose code holds what each file of the package's does.</param>
    public static PythonFileFacts Read(FileExtract extract, string of, bool package)
    {
        ArgumentNullException.ThrowIfNull(extract);

        var names = Work.Each(extract.References).Where(PythonFixtures.Asks).ToLookup(reference => reference.From.Whole(), reference => reference.Name, StringComparer.Ordinal);
        var holders = Work.Each(extract.Nodes).Select(node => node.Parent?.Whole()).ToHashSet(StringComparer.Ordinal);
        var tests = extract.Nodes.Any(IsTest);

        return new()
        {
            Of = of,
            Imports = extract.Imports,
            Tests = tests,
            Asks = !tests && !package && names.Count == 0 && !extract.Nodes.Any(IsFixture) ? []
                : [.. Work.Each(extract.Nodes).Select(node => (Node: node, Id: node.Id.Whole())).Where(one => IsTest(one.Node) || IsFixture(one.Node) || holders.Contains(one.Id) || names.Contains(one.Id))
                    .Select(one => new PythonAsker { Id = one.Id, Holder = one.Node.Parent?.Whole(), Fixture = IsFixture(one.Node), Names = [.. names[one.Id].Distinct(StringComparer.Ordinal)] })],
        };

        static bool IsTest(ExtractNode node) => node is { Kind: CodeNodeKinds.Member } && (node.Test || node.TestByType);

        static bool IsFixture(ExtractNode node) => node.SubKind == CodeSubKinds.Fixture;
    }
}

/// <summary>A class as its file's extract is bound: what the order of its members is told by (<see cref="PythonOrders"/>).</summary>
internal sealed record PythonClass
{
    /// <summary>Its node.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>The classes of the repository it is built on, in its order, each once.</summary>
    public IReadOnlyList<string> Bases { get; init; } = [];

    /// <summary>The node of each function it declares, by its name: the first of a name.</summary>
    public IReadOnlyDictionary<string, string> Functions { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Each class of <paramref name="extract"/>, bound, that is built on one or declares a function. A step a reference and a node.</summary>
    /// <param name="extract">The extract.</param>
    public static IReadOnlyList<PythonClass> Of(FileExtract extract)
    {
        ArgumentNullException.ThrowIfNull(extract);

        var bases = Work.Each(extract.References).Where(reference => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.MixesIn).ToLookup(reference => reference.From.Whole(), StringComparer.Ordinal);
        var functions = Work.Each(extract.Nodes).Where(node => node is { Kind: CodeNodeKinds.Member, SubKind: "method" or "constructor", Parent: not null }).ToLookup(node => node.Parent!.Whole(), StringComparer.Ordinal);

        return [.. bases.Select(based => based.Key).Union(functions.Select(held => held.Key), StringComparer.Ordinal).Select(id => new PythonClass
        {
            Id = id,
            Bases = [.. bases[id].SelectMany(reference => reference.Targets ?? []).Where(target => !CodeGraphOutside.Is(target)).Distinct(StringComparer.Ordinal)],
            Functions = functions[id].DistinctBy(node => node.Name).ToDictionary(node => node.Name, node => node.Id.Whole(), StringComparer.Ordinal),
        })];
    }
}

/// <summary>A node whose code may ask pytest for a fixture, or holds what may.</summary>
internal sealed record PythonAsker
{
    /// <summary>The node.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>What holds it; null where the file's top does.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Holder { get; init; }

    /// <summary>Whether it makes one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fixture { get; init; }

    /// <summary>Each name it asks for, once.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];
}
