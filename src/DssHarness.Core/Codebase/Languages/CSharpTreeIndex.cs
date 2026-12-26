using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the C# resolver keeps of a tree beside its projects' records (<see cref="CSharpResolver"/>), so a sync judges and binds
/// what its change reaches alone - in the process that bound the tree, and in one begun again, which binds by it with no
/// record read but those the change reaches: what each project's key reads (<see cref="CSharpIndexedProject"/>) - the files
/// and folders of the tree, and the inputs outside it -, what its bind left of it (<see cref="CSharpIndexedBind"/>), and the
/// stamp of each distinct input outside the tree any of them reads, deduplicated across the projects: each read once a sync
/// however many projects read it, and each project reached through one that moved judged and keyed again. It names the tree
/// it stands for (<see cref="Tree"/>), and is used by a change only where that is the tree the change is of. Kept as a record
/// and a journal after it (<see cref="IJournaledRecord{TSelf, TLine}"/>): written whole where it was made anew, and wherever
/// the one on disk is not the one this process left or read; else a line (<see cref="CSharpTreeIndexChange"/>) as each bind
/// begins to write its projects' records, standing for no tree, and one after it.
/// </summary>
/// <param name="Schema">The index's schema.</param>
/// <param name="Revision">The resolver's revision it was made by (<see cref="CSharpResolver.Revision"/>): one made by another is made again.</param>
/// <param name="Projects">What each project's key reads, in the order of their paths.</param>
/// <param name="Stamps">Each distinct input outside the tree a project reads (<see cref="CSharpIndexedProject.Outside"/>), with its stamp as it was read.</param>
/// <param name="Toolsets">The folder each toolset's calls of the machine are asked from (<see cref="CSharpResolver"/>), by the toolset.</param>
public sealed record CSharpTreeIndex(int Schema, int Revision, IReadOnlyList<CSharpIndexedProject> Projects, IReadOnlyDictionary<string, string> Stamps, IReadOnlyDictionary<string, string> Toolsets)
    : ICodeGraphResolvedRecord, IJournaledRecord<CSharpTreeIndex, CSharpTreeIndexChange>
{
    /// <summary>The schema this build writes and reads.</summary>
    public const int CurrentSchema = 3;

    /// <summary>What the index is called where it is told.</summary>
    public const string What = "the C# resolver's index of the run's codebase graph";

    /// <summary>The name its journal's lines carry, made anew by each whole writing (<see cref="JournalLines.MadeName"/>); written first.</summary>
    [JsonPropertyOrder(-1)]
    public string? Journal { get; init; }

    /// <inheritdoc/>
    [JsonIgnore]
    public string Writing => Journal ?? string.Empty;

    /// <summary>
    /// The digest of the tree it stands for, as a resolver reads it (<see cref="CodeGraphTree.DigestFor"/>): of the tree the bind
    /// that held it bound, holding what that bind answered (<see cref="CodeGraphTree.DigestWith"/>). Null where it stands for none: a bind of the tree began to write its projects' records and did not
    /// hold it, or the tree told none - so no change is judged by it.
    /// </summary>
    public string? Tree { get; init; }

    /// <summary>
    /// What its bind bound the tree with: the SDK whose compiler it ran through and that compiler's own version
    /// (<see cref="CSharpCompilations.BoundWith"/>). A resolver takes on only an index bound with what it binds with; null in one
    /// no bind named it in.
    /// </summary>
    public CSharpBoundWith? BoundWith { get; init; }

    /// <summary>How much the index holds, which its journal holds no more of (<see cref="JournalLines.Takes"/>).</summary>
    [JsonIgnore]
    public int Size => Projects.Count + Stamps.Count;

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Projects is null || Stamps is null || Toolsets is null || Projects.Any(project => project?.Problem() is not null) ? "it misses a list"
            : Projects.Select(project => project.Project).Distinct(StringComparer.Ordinal).Count() != Projects.Count ? "it names a project twice"
            : null);

    /// <summary>
    /// This index as the lines of its own journal are taken on after it (<see cref="JournalLines.Replayed"/>): its projects,
    /// stamps and toolsets held once the first is, then what each line puts in, takes out and stamps anew, a step each, and
    /// the tree it stands for after it. This index itself where no line is taken on.
    /// </summary>
    IJournalReplay<CSharpTreeIndex, CSharpTreeIndexChange> IJournaledRecord<CSharpTreeIndex, CSharpTreeIndexChange>.Replaying() => new Replay(this);

    /// <summary>An index as the lines of its journal are taken on after it, its projects, stamps and toolsets held once the first is.</summary>
    /// <param name="index">The index the lines follow.</param>
    private sealed class Replay(CSharpTreeIndex index) : IJournalReplay<CSharpTreeIndex, CSharpTreeIndexChange>
    {
        private (Dictionary<string, CSharpIndexedProject> Projects, Dictionary<string, string> Stamps, Dictionary<string, string> Toolsets)? _held;
        private string? _tree = index.Tree;

        /// <inheritdoc/>
        public string? Take(CSharpTreeIndexChange line)
        {
            var held = _held ??= (
                Work.Each(index.Projects).ToDictionary(project => project.Project, StringComparer.Ordinal),
                new Dictionary<string, string>(Work.Each(index.Stamps), StringComparer.Ordinal),
                new Dictionary<string, string>(Work.Each(index.Toolsets), StringComparer.Ordinal));
            line.ApplyTo(held.Projects, held.Stamps, held.Toolsets);
            _tree = line.Tree;
            return null;
        }

        /// <inheritdoc/>
        public CSharpTreeIndex Left(out string? problem)
        {
            problem = null;
            return _held is not { } held ? index
                : index with { Projects = [.. Work.Each(held.Projects.Values).OrderBy(project => project.Project, StringComparer.Ordinal)], Stamps = held.Stamps, Toolsets = held.Toolsets, Tree = _tree };
        }
    }
}

/// <summary>
/// What a project's key reads, as the C# resolver read it (<see cref="CSharpTreeIndex"/>): each file of the tree it looked at by
/// its path, each folder of the tree it listed, and each input outside the tree it read - by its kind and what names it -, and
/// whether its record holds a failure, which asks it again at each sync whatever moved; and what the bind left of it and what
/// its record says of its units, which every bind writes of each project it puts in - so an index on disk a project of which
/// misses either does not read (a read refuses a required member left out), is told and taken as none, and the next sync binds
/// the tree whole, saying why (<see cref="CSharpResolver.WholeNoIndex"/>).
/// </summary>
/// <param name="Project">The project's path from the tree's root.</param>
/// <param name="Paths">Each file of the tree it looked at, by its path from the root, in order: one that comes, goes or changes reaches it.</param>
/// <param name="Folders">Each folder of the tree it listed, by its path from the root, in order: a file below one that comes, goes or changes reaches it.</param>
/// <param name="Outside">Each input outside the tree its key reads, in order: one whose stamp moved reaches it.</param>
/// <param name="Failing">Whether its record holds a failure, so it is asked again at each sync.</param>
public sealed record CSharpIndexedProject(string Project, IReadOnlyList<string> Paths, IReadOnlyList<string> Folders, IReadOnlyList<string> Outside, bool Failing)
{
    /// <summary>What its record says of the units its files are compiled into, as the bind left it (<see cref="CSharpIndexedUnits"/>).</summary>
    public required CSharpIndexedUnits Units { get; init; }

    /// <summary>What the bind left of it, which a bind by a change takes on with no record read (<see cref="CSharpIndexedBind"/>).</summary>
    public required CSharpIndexedBind Bind { get; init; }

    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Project) ? "it names no project"
            : Paths is null || Folders is null || Outside is null || Units is null || Bind is null || Units.Problem() is not null || Bind.Problem() is not null ? "it misses a list"
            : null;
}

/// <summary>
/// What the C# resolver's bind left of a project (<see cref="CSharpIndexedProject.Bind"/>), which a bind by a change in a process
/// begun again takes on as the process that bound the tree holds it, its record read only where the change reaches it: its
/// key, the projects whose keys its key holds, the files of the tree its builds that compile compile, why a file below its
/// folder no build compiles is not bound, and what it gives the table of which project writes each file and the repository's
/// assemblies.
/// </summary>
/// <param name="Key">Its key (<see cref="CSharpResolver"/>), which each file it compiles is tagged by.</param>
/// <param name="Edges">Each project whose key its key holds, by its file's full path, in order.</param>
/// <param name="Files">Each file of the tree its builds that compile compile, by its path from the root, in order, once.</param>
/// <param name="Uncompiled">Why a file below its folder that no build compiles is not bound, as its builds say; null where each compiles.</param>
/// <param name="Writes">What it gives the table of which project writes or copies each file (<see cref="CSharpWriters.PartOf"/>).</param>
/// <param name="Assemblies">What its builds give the repository's assemblies (<see cref="CSharpAssemblies.PartsOf"/>); null where it gives none.</param>
public sealed record CSharpIndexedBind(string Key, IReadOnlyList<string> Edges, IReadOnlyList<string> Files, string? Uncompiled, CSharpWritersPart Writes, CSharpAssembliesPart? Assemblies)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Key) || Edges is null || Files is null || Writes is null || Writes.Problem() is not null || Assemblies?.Problem() is not null ? "it misses a list"
            : null;
}

/// <summary>
/// What a project's record says of the units its files are compiled into, as the bind that kept it left it
/// (<see cref="CSharpIndexedProject.Units"/>): what a compare's units read in place of the record and its command lines
/// (<see cref="ICodeGraphResolver.UnitsOfAsync"/>), so they are told by the index alone.
/// </summary>
/// <param name="Full">The project's file, by its full path.</param>
/// <param name="Reads">Whether its reading holds no why, so its builds are told.</param>
/// <param name="Builds">Each build of its record, in order; none where its reading holds a why.</param>
/// <param name="Apart">Each folder of the tree its builds write to, which holds none of its sources, by its path from the root, in order.</param>
public sealed record CSharpIndexedUnits(string Full, bool Reads, IReadOnlyList<CSharpIndexedBuild> Builds, IReadOnlyList<string> Apart)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Full) ? "it names no project"
            : Builds is null || Apart is null || Builds.Any(build => build?.Problem() is not null) ? "it misses a list"
            : null;
}

/// <summary>A build of a project's record as its units are told (<see cref="CSharpIndexedUnits"/>).</summary>
/// <param name="Assembly">The assembly it compiles where it tells a unit (<see cref="CSharpUnits.AssemblyTold"/>); null where it tells none.</param>
/// <param name="Sources">Each file its command line compiles, by its full path, in order, then each Razor file it compiles by what its generator wrote of it.</param>
/// <param name="Writes">Each file it writes, by its full path (as <see cref="CSharpWriters"/> says it).</param>
/// <param name="References">Each assembly its command line references that one project's build writes (<see cref="CSharpWriters.ReferencesOf"/>), with that project.</param>
public sealed record CSharpIndexedBuild(string? Assembly, IReadOnlyList<string> Sources, IReadOnlyList<string> Writes, IReadOnlyList<CSharpIndexedReference> References)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => Sources is null || Writes is null || References is null || References.Any(reference => reference is null || string.IsNullOrWhiteSpace(reference.Path) || string.IsNullOrWhiteSpace(reference.Project)) ? "it misses a list"
            : null;
}

/// <summary>An assembly a build references that one project's build writes (<see cref="CSharpIndexedBuild.References"/>).</summary>
/// <param name="Path">The assembly's file, by its full path.</param>
/// <param name="Project">The project whose build writes it, by its file's full path.</param>
public sealed record CSharpIndexedReference(string Path, string Project);

/// <summary>
/// A line of the C# resolver's index's journal (<see cref="CSharpTreeIndex"/>): what a bind put in, took out and stamped anew of
/// it, and the tree it stands for after it - none, of the line a bind writes as it begins to write its records.
/// </summary>
/// <param name="Journal">The journal it is a line of: the index's, as its whole writing named it.</param>
/// <param name="Put">Each project's reads put in or replaced, in the order of their paths.</param>
/// <param name="Removed">Each project taken out, in order.</param>
/// <param name="Stamps">Each input outside the tree stamped anew, with its stamp; null where no project reads it any longer.</param>
/// <param name="Toolsets">The folder each toolset's calls of the machine are asked from, put in or replaced.</param>
/// <param name="Mark">A name made anew for this line (<see cref="JournalLines.MadeName"/>), written last on it.</param>
public sealed record CSharpTreeIndexChange(
    string Journal,
    IReadOnlyList<CSharpIndexedProject> Put,
    IReadOnlyList<string> Removed,
    IReadOnlyDictionary<string, string?> Stamps,
    IReadOnlyDictionary<string, string> Toolsets,
    [property: JsonPropertyOrder(1)] string Mark) : IJournalLine
{
    /// <summary>The tree the index stands for after it (<see cref="CSharpTreeIndex.Tree"/>); null where it stands for none.</summary>
    public string? Tree { get; init; }

    /// <summary>What it adds to its journal: itself and each project and stamp it holds.</summary>
    [JsonIgnore]
    public int Units => 1 + (Put?.Count ?? 0) + (Removed?.Count ?? 0) + (Stamps?.Count ?? 0);

    /// <summary>What names the writing of the index after it: its journal, which a line leaves as it was (<see cref="CSharpTreeIndex.Writing"/>).</summary>
    string IJournalLine.Writing => Journal;

    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Journal) ? "it names no journal"
            : JournalLines.MarkProblem(Mark) is { } mark ? mark
            : Put is null || Removed is null || Stamps is null || Toolsets is null || Put.Any(project => project?.Problem() is not null) ? "it misses a list"
            : null;

    /// <summary>Applies it to the index's projects, stamps and toolsets, a step each thing it holds.</summary>
    internal void ApplyTo(Dictionary<string, CSharpIndexedProject> projects, Dictionary<string, string> stamps, Dictionary<string, string> toolsets)
    {
        foreach (var removed in Removed)
        {
            Work.Step();
            projects.Remove(removed);
        }

        foreach (var put in Put)
        {
            Work.Step();
            projects[put.Project] = put;
        }

        foreach (var (input, stamp) in Stamps)
        {
            Work.Step();

            if (stamp is null)
            {
                stamps.Remove(input);
            }
            else
            {
                stamps[input] = stamp;
            }
        }

        foreach (var (toolset, folder) in Toolsets)
        {
            Work.Step();
            toolsets[toolset] = folder;
        }
    }
}

/// <summary>
/// The C# resolver's index of a tree as it holds it (<see cref="CSharpTreeIndex"/>), with what reaches each project looked up
/// at once: the projects that read each input outside the tree, each file of it and each folder of it, and those whose records
/// hold a failure - kept right as each project's reads are put in, and what moved since it was last written kept for its next
/// line. What it holds of each project is a value no later change moves (<see cref="Snapshot"/>), so what it held at a
/// moment is handed out whole while a sync edits it in place.
/// </summary>
internal sealed class CSharpIndex
{
    private ImmutableDictionary<string, CSharpIndexedProject> _projects = ImmutableDictionary.Create<string, CSharpIndexedProject>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _stamps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _readers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _paths;
    private readonly Dictionary<string, HashSet<string>> _folders;
    private readonly HashSet<string> _failing = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unstamped = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _put = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _removed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _stamped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _toolsets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _toolsetsPut = new(StringComparer.Ordinal);

    /// <param name="paths">How the tree's file system compares paths, by which a file or folder of the tree reaches a project.</param>
    public CSharpIndex(StringComparer paths)
    {
        _paths = new(paths);
        _folders = new(paths);
    }

    /// <summary>The index <paramref name="record"/> holds, as held: nothing moved since it was written.</summary>
    public static CSharpIndex Of(CSharpTreeIndex record, StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(record);

        var index = new CSharpIndex(paths);

        foreach (var project in record.Projects)
        {
            index.Put(project);
        }

        foreach (var (input, stamp) in record.Stamps)
        {
            Work.Step();
            index._stamps[input] = stamp;
            index._unstamped.Remove(input);
        }

        foreach (var (toolset, folder) in record.Toolsets)
        {
            Work.Step();
            index._toolsets[toolset] = folder;
        }

        index.Tree = record.Tree;
        index.Written();
        return index;
    }

    /// <summary>Each project it holds, by its path from the root.</summary>
    public IEnumerable<string> Projects => _projects.Keys;

    /// <summary>How many projects it holds.</summary>
    public int Count => _projects.Count;

    /// <summary>
    /// What it holds of each project as it stands now, by its path from the root: a value no later change of it moves, taken
    /// in one step whatever it holds - what is published of a bind for readers outside the sync that edits it.
    /// </summary>
    public IReadOnlyDictionary<string, CSharpIndexedProject> Snapshot => _projects;

    /// <summary>The digest of the tree it stands for (<see cref="CSharpTreeIndex.Tree"/>); null where it stands for none.</summary>
    public string? Tree { get; set; }

    /// <summary>Each distinct input outside the tree a project reads, with its stamp as it was last read.</summary>
    public IReadOnlyDictionary<string, string> Stamps => _stamps;

    /// <summary>The folder each toolset's calls of the machine are asked from, by the toolset.</summary>
    public IReadOnlyDictionary<string, string> Toolsets => _toolsets;

    /// <summary>Each project whose record holds a failure, asked again at each sync.</summary>
    public IReadOnlyCollection<string> Failing => _failing;

    /// <summary>Whether it holds <paramref name="project"/>.</summary>
    public bool Holds(string project) => _projects.ContainsKey(project);

    /// <summary>What it holds of <paramref name="project"/>'s reads; null where it holds none.</summary>
    public CSharpIndexedProject? Entry(string project) => _projects.GetValueOrDefault(project);

    /// <summary>The projects that read the input outside the tree <paramref name="input"/>.</summary>
    public IReadOnlyCollection<string> Readers(string input) => _readers.GetValueOrDefault(input) ?? [];

    /// <summary>
    /// The projects the file or folder of the tree at <paramref name="path"/> reaches as it comes, goes or changes: each that
    /// looked at it, and each that listed a folder it is below - each folder above it looked up once.
    /// </summary>
    public IEnumerable<string> Reached(string path)
    {
        var reached = new List<string>(_paths.GetValueOrDefault(path) ?? []);

        for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
        {
            Work.Step();
            reached.AddRange(_folders.GetValueOrDefault(folder) ?? []);

            if (folder.Length == 0)
            {
                return reached;
            }
        }
    }

    /// <summary>
    /// Puts in <paramref name="project"/>'s reads, in place of what it held of it: each input it reads that no other project
    /// read left to be stamped (<see cref="Unstamped"/>), each no project reads any longer taken out with its stamp.
    /// </summary>
    public void Put(CSharpIndexedProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        Take(project.Project);
        _projects = _projects.SetItem(project.Project, project);
        _put.Add(project.Project);
        _removed.Remove(project.Project);

        foreach (var path in project.Paths)
        {
            Work.Step();
            Add(_paths, path, project.Project);
        }

        foreach (var folder in project.Folders)
        {
            Work.Step();
            Add(_folders, folder, project.Project);
        }

        foreach (var input in project.Outside)
        {
            Work.Step();
            Add(_readers, input, project.Project);

            if (!_stamps.ContainsKey(input))
            {
                _unstamped.Add(input);
            }
        }

        if (project.Failing)
        {
            _failing.Add(project.Project);
        }
    }

    /// <summary>Takes <paramref name="project"/> out, with each stamp no project reads any longer.</summary>
    public void Remove(string project)
    {
        if (Take(project))
        {
            _put.Remove(project);
            _removed.Add(project);
        }
    }

    /// <summary>Each input a project reads that holds no stamp yet.</summary>
    public IReadOnlyCollection<string> Unstamped => _unstamped;

    /// <summary>Stamps <paramref name="input"/> as <paramref name="stamp"/>, kept for the next line where it moved.</summary>
    public void Stamp(string input, string stamp)
    {
        if (_stamps.TryGetValue(input, out var was) && was == stamp)
        {
            return;
        }

        _stamps[input] = stamp;
        _stamped[input] = stamp;
        _unstamped.Remove(input);
    }

    /// <summary>Holds <paramref name="folder"/> as the folder <paramref name="toolset"/>'s calls of the machine are asked from.</summary>
    public void Toolset(string toolset, string folder)
    {
        if (!_toolsets.TryGetValue(toolset, out var was) || was != folder)
        {
            _toolsets[toolset] = folder;
            _toolsetsPut[toolset] = folder;
        }
    }

    /// <summary>The index whole, under the journal <paramref name="journal"/>; what moved since forgotten.</summary>
    public CSharpTreeIndex Record(string journal)
    {
        Written();
        return new CSharpTreeIndex(
            CSharpTreeIndex.CurrentSchema,
            CSharpResolver.Revision,
            [.. _projects.Values.OrderBy(project => project.Project, StringComparer.Ordinal)],
            new SortedDictionary<string, string>(_stamps, StringComparer.Ordinal),
            new SortedDictionary<string, string>(_toolsets, StringComparer.Ordinal))
        {
            Journal = journal,
            Tree = Tree,
        };
    }

    /// <summary>What moved since it was last written, as a line of the journal <paramref name="journal"/>; what moved forgotten.</summary>
    public CSharpTreeIndexChange Line(string journal)
    {
        var line = new CSharpTreeIndexChange(
            journal,
            [.. _put.Select(project => _projects[project])],
            [.. _removed],
            new SortedDictionary<string, string?>(_stamped, StringComparer.Ordinal),
            new SortedDictionary<string, string>(_toolsetsPut, StringComparer.Ordinal),
            JournalLines.MadeName())
        {
            Tree = Tree,
        };
        Written();
        return line;
    }

    /// <summary>How much it holds, which its journal holds no more of.</summary>
    public int Size => _projects.Count + _stamps.Count;

    private void Written()
    {
        _put.Clear();
        _removed.Clear();
        _stamped.Clear();
        _toolsetsPut.Clear();
    }

    /// <summary>Takes out what it held of <paramref name="project"/>; whether it held any.</summary>
    private bool Take(string project)
    {
        if (!_projects.TryGetValue(project, out var was))
        {
            return false;
        }

        _projects = _projects.Remove(project);

        foreach (var path in was.Paths)
        {
            Work.Step();
            Drop(_paths, path, project);
        }

        foreach (var folder in was.Folders)
        {
            Work.Step();
            Drop(_folders, folder, project);
        }

        foreach (var input in was.Outside)
        {
            Work.Step();

            if (Drop(_readers, input, project))
            {
                _unstamped.Remove(input);

                if (_stamps.Remove(input))
                {
                    _stamped[input] = null;
                }
            }
        }

        _failing.Remove(project);
        return true;
    }

    private static void Add(Dictionary<string, HashSet<string>> by, string key, string project)
        => (by.TryGetValue(key, out var projects) ? projects : by[key] = new HashSet<string>(StringComparer.Ordinal)).Add(project);

    /// <summary>Drops <paramref name="project"/> from <paramref name="key"/>'s; whether none is left there.</summary>
    private static bool Drop(Dictionary<string, HashSet<string>> by, string key, string project)
    {
        if (!by.TryGetValue(key, out var projects))
        {
            return false;
        }

        projects.Remove(project);

        if (projects.Count > 0)
        {
            return false;
        }

        by.Remove(key);
        return true;
    }
}
