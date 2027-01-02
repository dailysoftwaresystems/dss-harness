using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The resolver of C# (<see cref="ICodeGraphResolver"/>): the C# files of a tree, bound by their compiler - each project of the tree asked of its build tool once what it reads moves
/// (<see cref="CSharpProjectRecord"/>), or again once its reading failed - prepared first by the graph's service where it is not
/// ready (<see cref="CSharpPreparation"/>, <see cref="JudgeAsync"/>) - what its
/// generators write made by its build's own compiler in a child where its build runs any, each deciding itself what it writes
/// by what the compiler binds, a project's after each project it references, given the metadata of the graph's own
/// compilation of each (<see cref="Generation"/>), each project compiled (<see cref="CSharpCompilations"/>) and the files of
/// each project whose key moved bound again (<see cref="CSharpBinder"/>). A project's key is what its files' binding is made of (<see cref="Keys"/>, which says each
/// part), so a file's bound extract is kept while none of those moves - never a build file of the tree its build's answer
/// does not move. A C# file no compilation binds is read unbound, with why (<see cref="CSharpBinder.UnboundOf"/>).
/// </summary>
/// <param name="runner">Starts the build tool, the restore and the compiler.</param>
/// <param name="fileSystem">Reads the tree's files and the build's, and writes what the generators make.</param>
/// <param name="store">Reads and writes each project's record.</param>
/// <param name="system">The system this machine is, which its build tool runs on, as the platform seam says it (<see cref="CSharpProjects"/>).</param>
/// <param name="own">The names of the tool's environment, which a child would otherwise inherit; the process's own where none are given.</param>
/// <param name="registry">What the registry holds of its views, its key and its value's name, which a project's evaluation may read; the machine's where none is given (<see cref="PlatformRegistry.Value"/>).</param>
/// <param name="binding">
/// The compiler it binds through (<see cref="CSharpBinding"/>): an SDK's, where the front of C#'s binding made it in that SDK's
/// load context (<see cref="Bound"/>), else the one the tool ships with (<see cref="CSharpBinding.Shipped"/>).
/// </param>
public sealed partial class CSharpResolver(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system, IEnumerable<string>? own = null, Func<string, string, string, RegistryRead>? registry = null, CSharpBinding? binding = null) : ICodeGraphResolver
{
    /// <summary>The compiler it binds through.</summary>
    private readonly CSharpBinding _binding = binding ?? CSharpBinding.Shipped;

    /// <summary>
    /// What loads the compiler a project's build runs where that is another than its own: such a project is compiled and bound
    /// by that compiler's share of the bind (<see cref="CSharpShares"/>); null where none is given, and such a project is bound
    /// to nothing, with why.
    /// </summary>
    internal ICompilerLoader? Compilers { get; init; }

    /// <summary>
    /// The compilations of a sync of <paramref name="tree"/>, whose file system compares paths by <paramref name="paths"/>, made with
    /// its compiler, and by each other a project's build runs - of <paramref name="version"/>, a version of some of the tree's
    /// sources, where one is given -, each reason a reference is left out with said from its root and its place
    /// (<see cref="CSharpCompilations.Said"/>).
    /// </summary>
    private CSharpCompilations Compilations(CodeGraphTree tree, StringComparer paths, CompilerVersion? version = null)
        => new(fileSystem, paths, tree.Root, tree.Place, _binding) { Others = Compilers is { } loader ? new CSharpShares(loader, fileSystem, paths) { Version = version } : null, Version = version };

    /// <summary>What it binds with (<see cref="CSharpCompilations.BoundWith"/>).</summary>
    private CSharpBoundWith _boundWith => _binding.BoundWith;

    /// <summary>What asks the build tool of a project: one for the resolver, so what its preparation evaluated of a project is not evaluated again as it is asked.</summary>
    internal readonly CSharpProjects Asker = new(runner, fileSystem, system, own, registry);

    /// <summary>What it holds of each place's tree as its last bind left it (<see cref="Held"/>), by the place: a sync by a change of one judges and binds what the change reaches alone.</summary>
    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);

    /// <summary>
    /// What the last bind of each place published of its index's projects (<see cref="CSharpIndex.Snapshot"/>) - a value no
    /// later sync moves - with how the tree's file system compares paths, by the place, under the lock of <see cref="_held"/>:
    /// what a file's units are read of (<see cref="UnitsOfAsync(CodeGraphTree, Func{string, FileExtract?}, IReadOnlySet{string}, CancellationToken)"/>),
    /// never the index a sync by a change holds and edits in place. Kept while a judgement takes the held state out, replaced
    /// by each bind's <see cref="Hold"/>, and dropped with its place (<see cref="Dropped"/>).
    /// </summary>
    private readonly Dictionary<string, (StringComparer Paths, IReadOnlyDictionary<string, CSharpIndexedProject> Projects, string? Tree)> _published = new(StringComparer.Ordinal);

    /// <summary>
    /// The records of each place's projects as this process saw them move (<see cref="Seen"/>), by the place: kept across its
    /// binds, so a telling of the generators finds what moved since it whatever bind came between - a place's until it is
    /// dropped (<see cref="Dropped"/>), with every telling made of it, and a project's until the tree lists it no more
    /// (<see cref="Seen.Keep"/>).
    /// </summary>
    private readonly Dictionary<string, Seen> _seen = new(StringComparer.Ordinal);

    /// <summary>The revision of how a project's record and key are made: one made by another is made again.</summary>
    public const int Revision = 23;

    /// <summary>What begins the settings a bound extract is named with (<see cref="CodeGraphIds.ExtractName"/>): its projects' key follows.</summary>
    public const string Tag = "bound:";

    /// <summary>
    /// The names of the analyzer configurations a build finds at the folder of each file it compiles and at each above it,
    /// each keyed by its blob among <see cref="FoundByName"/>. Kept beside the probe of the SDK's discovery of them, as read
    /// in the SDK's own targets: its <c>@(PotentialEditorConfigFiles-&gt;Exists())</c> and
    /// <c>@(GlobalAnalyzerConfigFiles-&gt;Exists())</c>, made of <c>@(Compile-&gt;GetPathsOfAllDirectoriesAbove())</c>, are
    /// probed (<see cref="CSharpItemTypes.Looked"/>), each path they ask watched by what is there - whether a file is - which
    /// tells one coming or going, above the tree's root too, but never an edit of one that stays. The compiler reads what one
    /// holds, and the generators it runs read its options (<see cref="Generation"/>): an edit of one moves the inputs of
    /// each project below it by its blob here, so it is asked again and bound again, where nothing else of it moved. Wider
    /// than the discovery - the folders of its additional files, a project that turns it off (<c>DiscoverEditorConfigFiles</c>,
    /// <c>DiscoverGlobalAnalyzerConfigFiles</c>) - it asks more, never less.
    /// </summary>
    private static readonly string[] AnalyzerConfigurations = [UpwardLookups.EditorConfig, ".globalconfig"];

    /// <summary>The folder under a build's place of the graph's the metadata of its compilation is kept in, which the generators of each project that references it are given.</summary>
    private const string MetadataFolder = "metadata";

    /// <summary>The file, under a build's place, of what its metadata holds of each source (<see cref="CSharpMetadataSources"/>).</summary>
    private const string MetadataSourcesFile = "metadata.json";

    /// <summary>
    /// The names of the build files a build finds by the folders of what it compiles, each keyed by its blob
    /// (<see cref="Listing.BuildFilesAbove"/>): its analyzer configurations and what it looks for there by its name
    /// (<see cref="MsbuildExtractor.Above"/>) but two, each keyed by its own owner. The build tool's response file, which no
    /// run of it the graph starts reads itself - its restore's among them (<c>-noAutoResponse</c>): what one gives them is
    /// what keys it (<see cref="Responded(Listing, string)"/>), so a change of one that gives none of them anything asks
    /// nothing again. And global.json: the one the host finds for a build and the one the build tool's SDK resolver does - the
    /// nearest each, looking up from its project's folder, the host from where that folder's links lead
    /// (<see cref="GlobalJsonsOf"/>) - key each of its listings (<see cref="SdkLine"/>), whose key
    /// the digest of what it read holds (<see cref="Inputs"/>), so an edit of one farther up, or of one above a folder of what
    /// it compiles that is not its project's, asks nothing again. A build with no listing needs no more: it says why it is not
    /// read, so its project is asked again at each sync whatever moved (<see cref="Stale"/>).
    /// </summary>
    private static readonly string[] FoundByName = [.. AnalyzerConfigurations, .. MsbuildExtractor.Above.Where(name => name is not (MsbuildExtractor.ResponseFile or UpwardLookups.GlobalJson))];

    /// <summary>The endings of the build files a project may import from anywhere in the tree, by their paths.</summary>
    private static readonly string[] ImportEndings = [".props", ".targets"];

    /// <inheritdoc/>
    public string Language => CSharpExtractor.Name;

    /// <summary>The languages C#'s reading reads (<see cref="ICodeGraphResolver.Reads"/>): C#, and the C# a Razor file holds, by the compiler that binds them.</summary>
    internal static readonly IReadOnlyList<string> Readings = [CSharpExtractor.Name, RazorExtractor.Name];

    /// <summary>The languages whose files it binds (<see cref="ICodeGraphResolver.Languages"/>): C#, and Razor, whose files a build compiles by the C# the SDK's Razor generator writes of each (<see cref="CSharpRazor"/>).</summary>
    internal static readonly IReadOnlyList<string> Bindings = [CSharpExtractor.Name, RazorExtractor.Name];

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => Bindings;

    /// <inheritdoc/>
    public IReadOnlyList<string> Reads => Readings;

    /// <inheritdoc/>
    /// <remarks>
    /// One made in the tool's own load context reads by the tool's own implementations (null), as it binds by the compiler the
    /// tool ships with; one of an SDK's compiler (<see cref="Bound"/>) by the C# and Razor implementations and the using
    /// directive's name reader of the part loaded beside that compiler, named by what it binds with - so a tree's syntax is
    /// read by the one compiler that binds it.
    /// </remarks>
    public Task<CodeGraphReading?> ReadingAsync(string root, CancellationToken cancellationToken = default)
        => Task.FromResult(_boundWith.Sdk is null
            ? null
            : CodeGraphReading.By($"C# by SDK '{_boundWith.Sdk}''s compiler {_boundWith.Compiler}", [new CSharpExtractor(), new RazorExtractor()], new CSharpUsingNames()));

    /// <summary>
    /// A resolver that binds through the compiler of SDK <paramref name="sdk"/> at <paramref name="compiler"/>: what the front of
    /// C#'s binding asks of this code once it is loaded in that SDK's load context (<see cref="CSharpCompilers"/>), so the
    /// compiler loaded beside it is that SDK's. Its arguments are the core's and plain text alone, which every load context
    /// shares.
    /// </summary>
    /// <param name="runner">Starts the build tool, the restore and the compiler.</param>
    /// <param name="fileSystem">Reads the tree's files and the build's, and writes what the generators make.</param>
    /// <param name="store">Reads and writes each project's record.</param>
    /// <param name="system">The system this machine is, which its build tool runs on, as the platform seam says it.</param>
    /// <param name="sdk">The SDK's version.</param>
    /// <param name="compiler">The folder of the SDK's compiler.</param>
    /// <param name="compilers">Loads the compiler of a project whose build runs another SDK's (<see cref="Compilers"/>).</param>
    internal static ICodeGraphResolver Bound(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system, string sdk, string compiler, ICompilerLoader compilers)
    {
        var resolver = new CSharpResolver(runner, fileSystem, store, system, binding: CSharpBinding.Of(sdk, compiler)) { Compilers = compilers };
        resolver.Asker.AskThrough(CSharpBuildTool.Program, compilers.SdkFolderAsync);
        return resolver;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Told per change (<see cref="CSharpGenerators.Of"/>) from the telling it follows: what a project's build reads outside the
    /// tree is held in its record's key (<see cref="Inputs"/>, <see cref="CSharpGenerators.Key"/>), so a project is told anew
    /// where its record moved since that telling - each record seen to move since its position, kept by a bind or read, whoever
    /// wrote it (<see cref="Seen"/>, <see cref="CSharpGeneratorsTold.MovedSince"/>) - a step each that moved, never a look at
    /// every project; where no file of the tree is one it binds - one of projects and no C# source it keeps in, so no judgement
    /// reads a record again, and none is seen to move - each project whose telling read outside the tree (<see cref="CSharpGeneratorsTold.Read"/>,
    /// <see cref="CSharpGeneratorsTold.Unkeyed"/>), every other by the change alone, so a tree no C# project's build reads
    /// outside of is told by its change; every project where no telling is handed. A comparison holds what the telling it
    /// follows read outside the tree (<see cref="CodeGraphGenerating.Comparing"/>).
    /// A project's restore's assets are those its build names, as its record under the tree's place holds them; looked for under
    /// the tree's root where it has none.
    /// </remarks>
    public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var place = request.Tree.Place;
        var seen = SeenOf(place);
        var position = seen.Position;
        var told = (CSharpGeneratorsTold?)request.Told;

        // A tree lent the main checkout's binding is told by that one's records, which are its own but for where they stand.
        var lender = new Lazy<string?>(() => LentIndex(request.Tree, PathCase.In(fileSystem, request.Tree.Root), out _) is not null ? request.Tree.MadeFrom!.Place : null);

        // Where no file of the tree is one it binds, no bind keeps a record current, so no move of one is seen: each project
        // whose telling read outside the tree is told again, as though its record moved, every other by the change alone - a
        // step each such project, never a walk of the tree.
        var unseen = request.Tree.Linked(Bindings).Count == 0;
        IReadOnlyCollection<string>? moved = request.Comparing ? []
            : told is null ? null
            : unseen ? told.MovedSince(told.Read.Keys, _ => null)
            : told.MovedSince(seen.Since(told.At), seen.RecordOf);
        return Task.FromResult<CodeGraphGenerated>(new CSharpGenerators(fileSystem).Of(
            request.Tree.Root,
            told,
            request.Files,
            request.Changed,
            moved,
            project => (Stored(place, project) ?? (lender.Value is { } theirs ? Stored(theirs, project) : null)) is { } record ? (true, record.Read.Assets, record.Inputs) : (false, null, null),
            position,
            request.Telling));
    }

    /// <inheritdoc/>
    public bool ReadsEach => true;

    /// <inheritdoc/>
    public bool IsProjectFile(CodeGraphFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return CSharpGenerators.IsProject(file);
    }

    /// <inheritdoc/>
    public bool TellsOfGenerators(CodeGraphFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return CSharpGenerators.Tells(file);
    }

    /// <inheritdoc/>
    public string ProjectEnding => ProjectFileEnding;

    /// <inheritdoc/>
    /// <remarks>The .NET SDK, where a project's file or a file-based app is among the files and no <c>dotnet</c> is on this machine's PATH.</remarks>
    public Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
        => LackingAsync(runner, fileSystem, root, files, cancellationToken);

    /// <summary>
    /// What binding the projects among <paramref name="files"/>, of the tree at <paramref name="root"/>, lacks here: the .NET SDK, where there is a project and <paramref name="runner"/> finds no <c>dotnet</c>. A file-based app is told by its
    /// text, so where no project file is among them each C# file is read by <paramref name="fileSystem"/> up to the first that is one, on a machine without the SDK alone.
    /// </summary>
    internal static async Task<IReadOnlyList<ExtractLack>> LackingAsync(IProcessRunner runner, IFileSystem fileSystem, string root, IReadOnlyList<string> files, CancellationToken cancellationToken)
        => runner.Locate(CSharpProjects.Dotnet).Found == Hosts.ProgramFound.Nowhere
            && (files.Any(file => file.EndsWith(ProjectFileEnding, StringComparison.OrdinalIgnoreCase)) || await CSharpApps.AnyAsync(fileSystem, files.Where(CSharpApps.Is).Select(file => Full(root, file)), cancellationToken).ConfigureAwait(false))
                ? [new ExtractLack(CSharpExtractor.Name, $"the .NET SDK, which binds it, is not installed here: install it from https://dotnet.microsoft.com/download, so that '{CSharpProjects.Dotnet}' is on PATH")]
                : [];

    /// <inheritdoc/>
    /// <remarks>What a design-time build makes on the way, and what a run of a project's generators writes, which the tool copies out of there (<see cref="CSharpProjects.GenerateAsync"/>).</remarks>
    public IReadOnlyList<string> ChildrenWrite => Written;

    /// <summary>The folders of its place what it starts writes (<see cref="ChildrenWrite"/>).</summary>
    internal static readonly IReadOnlyList<string> Written = ["intermediate", "generating"];

    /// <inheritdoc/>
    public IResolverPreparationEntry Preparation => new CSharpPreparation(fileSystem, Asker);

    /// <inheritdoc/>
    /// <remarks>
    /// The projects it reads again are each project of the tree with no record of this build's, or one whose record is not
    /// current (<see cref="Stale"/>): what the build tool read for it - its restore, its compiler, an assembly its builds are
    /// given that no project of the tree builds, by its id (<see cref="CSharpAssemblyIds"/>), what telling its generators reads
    /// beside its restore (<see cref="CSharpGenerators.Key"/>) - moved since its record was written, or its reading - of a framework of it among them -, its preparation or its generators failed, which is never
    /// kept as its answer: an assembly that cannot be read among them. What it read to judge so - the tree's listing, the
    /// records as they stand, which project's build writes which file, each command line its records hold parsed, and each
    /// project whose record is current - is kept in it for its bind. What the machine answers that a record's listing is
    /// keyed by is asked of the build tool first, once a toolset (<see cref="AnsweredAsync"/>).
    /// </remarks>
    public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        if (tree.Linked(Bindings).Count == 0)
        {
            Drop(tree.Place);
            return new CodeGraphJudgement([]);
        }

        // An agent's tree that is the main checkout's still holds what that one's bind gave its files: nothing of it is asked, or kept.
        var (lent, otherwise) = await LentWholeAsync(tree, cancellationToken).ConfigureAwait(false);

        if (lent)
        {
            return new CodeGraphJudgement([]) { LentWhole = true };
        }

        var judged = await JudgedAsync(tree, cancellationToken).ConfigureAwait(false);
        judged.NotLent = otherwise;
        return judged;
    }

    /// <summary>
    /// What it judges of <paramref name="tree"/>: told its change, by what the change reaches alone where it can be
    /// (<see cref="ByChangeAsync"/>); else each project's record kept under its place, as it stands, held to the tree and what
    /// its build read as they stand (<see cref="Stale"/>) - what the machine answers that their listings are keyed by asked
    /// first (<see cref="AnsweredAsync"/>) - each command line it holds parsed once (<see cref="CSharpCompilations.CommandLines"/>).
    /// The tree's index on disk is read once a judgement at most, as the first of them asks it, and handed to each: one that
    /// does not read is told once. What this process holds of the tree is taken by either only where the writing of the index
    /// its last bind left is still the last on disk (<see cref="StandingHeld"/>), asked once a judgement: the one rule by which
    /// a judgement by a change and a whole one take what is held, else the index on disk. What it went by of the index - the
    /// writing of the one it holds, else the one on disk as it read it - is read before any record and kept
    /// (<see cref="CSharpJudgement.Read"/>), with whether that index stood for no tree of this build's
    /// (<see cref="CSharpJudgement.ReadOfNoTree"/>): its bind asks it again once it holds the place (<see cref="BindAsync"/>),
    /// and judges the tree again under the hold where another process's bind came after the judgement, or where the index read
    /// stood for no tree of this build's - written by a bind under way or one that stopped, which may have written records
    /// after it without writing the index again, or of another revision - so what it read of the index and of the records, by a change or whole, is taken only where no other
    /// process's bind was under way when it read them or came since.
    /// </summary>
    private async Task<CSharpJudgement> JudgedAsync(CodeGraphTree tree, CancellationToken cancellationToken)
    {
        var paths = PathCase.In(fileSystem, tree.Root);
        var onDisk = OnDisk(tree.Place, paths);
        var standing = StandingHeld(tree.Place, paths);
        string? whole = null;

        if (tree.Changed is { } changed)
        {
            var (judged, why) = await ByChangeAsync(tree, changed, paths, standing, onDisk, cancellationToken).ConfigureAwait(false);

            if (judged is not null)
            {
                return judged;
            }

            whole = why;
        }

        // What it goes by of the index, read before any record is: another process's bind writes the index - standing for no
        // tree - before any record it writes, so one that began after the index was read moved it; one under way when it was
        // read wrote the index read, standing for no tree, and may write records after it without moving it again.
        var read = standing is { } held ? new OrchestrationStore.JournaledRead(held.Writing, null) : onDisk.Value.Read;
        var ofNoTree = standing is null && onDisk.Value.Read.Writing is not null && onDisk.Value.Index?.Tree is null;
        var keptOfAnother = KeptOfAnother(tree, standing, onDisk);
        var (root, place) = (tree.Root, tree.Place);
        var listing = new Listing(root, tree.Entries, paths) { Place = place, Main = tree.Main };
        var compilations = Compilations(tree, paths);
        SeenOf(place).Unread(store.GraphResolvedUnread(UnreadMarks(place)).Values);

        var stored = listing.Projects.ToDictionary(project => project, project => Stored(place, project), StringComparer.Ordinal);
        var writers = Writers(listing.Projects.Select(project => stored[project]), paths);
        await AnsweredAsync(listing, [.. listing.Projects.Where(project => stored[project] is not null).Select(project => (Full(root, project), stored[project]!.Read))], cancellationToken).ConfigureAwait(false);
        return new CSharpJudgement(paths, listing, compilations, project => stored[project], writers, StaleOf(listing, compilations, root, listing.Projects, project => stored[project], writers), tree)
        {
            Whole = whole,
            KeptOfAnother = keptOfAnother,
            Read = read,
            ReadOfNoTree = ofNoTree,
        };
    }

    /// <summary>
    /// Whether what it keeps of <paramref name="tree"/>'s place - the projects' records its whole judgement reads - was kept by a
    /// bind of another tree, or of none (<see cref="CodeGraphJudgement.KeptOfAnother"/>): the index the records on disk go
    /// with stands for no tree, or not for this one (<see cref="StandsFor"/>) - the index this process holds where the writing
    /// of it this process left is still the last on disk, as the judgement found it (<paramref name="standing"/>,
    /// <see cref="StandingHeld"/>), else the one on disk, which another process's bind wrote before any record it wrote, as the
    /// judgement read it (<paramref name="onDisk"/>). A tree none of whose files it binds kept nothing a link of it was made
    /// from: never.
    /// </summary>
    private bool KeptOfAnother(CodeGraphTree tree, Held? standing, Lazy<IndexOnDisk> onDisk)
    {
        if (tree.Linked(Bindings).Count == 0)
        {
            return false;
        }

        var of = standing is { } held ? held.Index.Tree : onDisk.Value.Index?.Tree;
        return !StandsFor(of, tree.DigestFor(Bindings));
    }

    /// <summary>
    /// What this process holds of the tree at <paramref name="place"/> (<see cref="HeldOf"/>), comparing paths as
    /// <paramref name="paths"/> does, where the writing of the tree's index its last bind left (<see cref="Held.Writing"/>) is
    /// still the last on disk (<see cref="OrchestrationStore.GraphResolvedStanding"/>); null otherwise. A bind writes the
    /// tree's index - standing for no tree - before any project's record it writes, and no two binds of one place overlap
    /// across the machine's processes (<see cref="OrchestrationStore.HoldGraphResolvedAsync"/>), so where this process's
    /// writing of the index is the last on disk, no other process wrote a record of the place since, and what it holds goes
    /// with the records on disk as they stand now: the one rule by which a judgement - by a change or whole - takes what it
    /// holds. Another's bind may still come between the judgement and its own bind, which asks again, once it holds the place,
    /// whether what the judgement went by is the last on disk (<see cref="Still"/>).
    /// </summary>
    private Held? StandingHeld(string place, StringComparer paths)
        => HeldOf(place) is { } held && ReferenceEquals(held.Paths, paths) && held.Writing is { } writing && Still(place, new(writing, null)) ? held : null;

    /// <summary>
    /// Whether the tree's index at <paramref name="place"/> is still as <paramref name="read"/> went by it - the writing this
    /// process left or read still the last on disk, or none come where none was read (<see cref="OrchestrationStore.GraphResolvedStill"/>):
    /// what a judgement's take of what this process holds (<see cref="StandingHeld"/>) and a bind's of its judgement
    /// (<see cref="BindAsync"/>) both ask. A head and a journal's end read.
    /// </summary>
    private bool Still(string place, OrchestrationStore.JournaledRead read)
        => store.GraphResolvedStill(IndexFile(place), IndexJournal(place), CSharpTreeIndex.What, read);

    /// <summary>Why a change is judged whole where the tree names no entries it is of (<see cref="CodeGraphTree.SinceDigest"/>, <see cref="CodeGraphTree.Since"/>).</summary>
    internal const string WholeNoSince = "the tree names no entries its change is of";

    /// <summary>
    /// Whether the file at <paramref name="path"/> is a C# project, by its name's ending in any case: the one rule of which
    /// path is a project - the listing's projects, what a change of every project's reads names, the projects a compare's
    /// units are told of and those whose generators are told (<see cref="CSharpGenerators.Of"/>) alike.
    /// </summary>
    internal static bool IsProject(string path) => path.EndsWith(ProjectFileEnding, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The folder whose C# files the project at <paramref name="project"/>, a path of a tree, may compile by their standing below it: its own; of a file-based app (<see cref="CSharpApps"/>), which
    /// compiles itself and what it names alone, its own file's path, below which none stands.
    /// </summary>
    internal static string HoldingOf(string project) => CSharpApps.Is(project) ? project : CodeGraphIds.DirectoryOf(project);

    /// <summary>How a C# project's file name ends (<see cref="IsProject"/>, <see cref="ICodeGraphResolver.ProjectEnding"/>).</summary>
    internal const string ProjectFileEnding = ".csproj";

    /// <summary>Why a change is judged whole where it touches what every project may read (<see cref="Listing.Take"/>).</summary>
    internal const string WholeEveryProject = "its change touches what every project may read - a build file, a project file, a C# file coming or going below no project's folder, or a file whose path is spelled otherwise than it was, by its case alone among them";

    /// <summary>Why a change is judged whole where no index of the tree this build reads is kept (<see cref="CSharpTreeIndex"/>).</summary>
    internal const string WholeNoIndex = "no index of the tree this build reads is kept";

    /// <summary>Why a change is judged whole where the tree's index stands for no tree - a bind stopped or failed after it wrote it - or another than the one the change is of (<see cref="CSharpTreeIndex.Tree"/>).</summary>
    internal const string WholeOtherTree = "the tree's index stands for no tree, or another than the one its change is of";

    /// <summary>Why a change is judged whole where the tree's projects are not those its index holds, or one it holds is not at the tree's root (<see cref="HeldFrom"/>).</summary>
    internal const string WholeOtherProjects = "the tree's projects are not those its index holds where the tree's root places them";

    /// <summary>Why a bind by a change binds every project where a project asked again came to write what another's build is given (<see cref="CSharpWriters"/>).</summary>
    internal const string WholeWriters = "a project asked again came to write what another project's build is given by its path";

    /// <summary>Why a bind by a change binds every project where a record it binds by does not read.</summary>
    internal const string WholeUnread = "the record of a project it binds by does not read";

    /// <summary>Why a bind by a change binds every project where a project asked again came to name its assembly otherwise (<see cref="CSharpAssemblies"/>).</summary>
    internal const string WholeRenamed = "a project asked again came to name its assembly otherwise";

    /// <summary>Why a bind by a change binds every project where a file it binds again is compiled by a project it did not plan.</summary>
    internal const string WholeUnplanned = "a file it binds again is compiled by a project the change does not reach";

    /// <summary>
    /// Why a bind by a change binds every project where a project planned with those it reaches, none of whose inputs moved,
    /// compiles no longer as the last bind left it, or does again: the compiler of the SDK its build runs came not to load, or
    /// to load, with nothing its key reads moved (<see cref="CSharpCompilers.At"/>).
    /// </summary>
    internal const string WholeCompiler = "the compiler of a project it binds by compiles it no longer as the last bind left it, or does again";

    /// <summary>
    /// What it judges of <paramref name="tree"/> by its change <paramref name="changed"/> alone, where what it judges by stands
    /// for the entries the change is of (<see cref="CodeGraphTree.SinceDigest"/>): what this process holds of the tree as the
    /// last bind of its place left it (<paramref name="held"/>) - a judgement's, only where the writing of the index that bind
    /// left is still the last on disk (<see cref="StandingHeld"/>), so what another process's bind of the place wrote before it
    /// is never judged by what this one holds, and one that came after it is found by the bind that follows
    /// (<see cref="BindAsync"/>) - its listing taken on by the change (<see cref="Listing.Take"/>) - or, where it holds
    /// none that stands for them, what the tree's index on disk holds (<see cref="CSharpTreeIndex"/>, <see cref="HeldFrom"/>),
    /// where it stands for them, with the listing of those entries (<see cref="CodeGraphTree.Since"/>) taken on by the change
    /// alike - each project's record read only where it is asked of; and each distinct input outside the tree a project reads
    /// stamped as it stands, once (<see cref="Stamp"/>); the projects the change reaches - each that looked at a path it names
    /// or listed a folder above one (<see cref="CSharpIndex.Reached"/>), each that reads an input whose stamp moved, and each
    /// whose record holds a failure, and each whose record a reader found not to read and marked (<see cref="UnreadMarks"/>) -
    /// judged alone (<see cref="Stale"/>), one whose record does not read asked again. The work, where this process holds the
    /// tree, is a step for each distinct input outside the tree - with what reading its stamp takes, the build tool's answer of
    /// a call of the machine, each look for a global.json from a folder, the host's and the build tool's SDK resolver's, a step for each folder it walks to the nearest
    /// one a look of the sync knew (<see cref="GlobalJsonOf"/>) - and what the change reaches, never in the projects; where it takes the tree on from the index
    /// on disk - a process begun again, or one whose held state a judgement took out - it is that once more, with the listing
    /// of the entries the change is of made and a step each thing the index holds (<see cref="HeldFrom"/>), each record read
    /// only where it is asked of. Null where it cannot be judged so: the tree tells
    /// no entries its change is of, neither what this process holds nor an index of this build's revision stands for them, the
    /// projects are not the index's, or the change touches what every project may read (<see cref="Listing.Take"/>) - the tree
    /// is judged whole, and why answered (<see cref="CodeGraphJudgement.Whole"/>). The index on disk is the judgement's reading of
    /// it (<paramref name="onDisk"/>), made where it is first asked.
    /// </summary>
    private async Task<(CSharpJudgement? Judged, string? Whole)> ByChangeAsync(CodeGraphTree tree, IReadOnlySet<string> changed, StringComparer paths, Held? held, Lazy<IndexOnDisk> onDisk, CancellationToken cancellationToken)
    {
        var (root, place) = (tree.Root, tree.Place);
        var compilations = Compilations(tree, paths);

        if (tree.SinceDigest is not { } since)
        {
            return (null, WholeNoSince);
        }

        if (held is not null && StandsFor(held.Index.Tree, since))
        {
            // What this process holds stands for the tree its index names alone: where the change moves its listing, it is
            // taken out of what the process holds as the change is taken on, and only a bind's Hold puts a state back - so a
            // judgement no bind follows (a sync stopped or failed before it bound, or before its manifest was written) leaves
            // nothing held that a later sync takes for the tree its index names, and that sync takes the tree on from the index
            // on disk. Where the change moves nothing of it - or is refused, taking nothing on - it stands for that tree still
            // and is kept.
            var taken = held.Listing.Take(changed, tree.Entries, out var shifted);

            if (shifted)
            {
                Drop(place);
            }

            if (!taken)
            {
                return (null, WholeEveryProject);
            }
        }
        else
        {
            // The listing of the entries the change is of, taken on by it as a held one is: a change of what every project
            // may read is judged whole here too.
            if (tree.Since is not { } entries)
            {
                return (null, WholeNoSince);
            }

            if (onDisk.Value.Index is not { } read)
            {
                return (null, WholeNoIndex);
            }

            if (!StandsFor(read.Tree, since))
            {
                return (null, WholeOtherTree);
            }

            var made = new Listing(root, entries, paths) { Place = place, Main = tree.Main };

            if (!made.Take(changed, tree.Entries, out _))
            {
                return (null, WholeEveryProject);
            }

            if (made.Projects.Count != read.Count || made.Projects.Any(project => !read.Holds(project)) || HeldFrom(tree, made, read) is not { } taken)
            {
                return (null, WholeOtherProjects);
            }

            taken.Writing = onDisk.Value.Read.Writing;
            held = taken;
        }

        var (listing, index, writers) = (held.Listing, held.Index, held.Writers);
        var stored = held.Records.Of;
        listing.Anew();

        // Each distinct input outside the tree gone through once, a step each: its stamp read as it stands - each call of the
        // machine a project reads kept aside as the pass meets it, asked of the build tool once a toolset from the folder it
        // was asked from, and its stamp read once answered.
        var moved = new List<string>();
        var calls = new List<(string Input, string Stamp, string Toolset, string Probed)>();

        foreach (var (input, stamp) in index.Stamps)
        {
            Work.Step();

            if (Halves(input) is (MachineInput, var call))
            {
                var (toolset, probed) = Halves(call);
                calls.Add((input, stamp, toolset, probed));
            }
            else if (Stamp(listing, input, FrozenSet<string>.Empty) != stamp)
            {
                moved.Add(input);
            }
        }

        await MachineAsync(listing, calls.Select(call => (call.Toolset, index.Toolsets.GetValueOrDefault(call.Toolset) ?? root, call.Probed)), cancellationToken).ConfigureAwait(false);
        moved.AddRange(calls.Where(call => Stamp(listing, call.Input, FrozenSet<string>.Empty) != call.Stamp).Select(call => call.Input));

        var reached = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var input in moved)
        {
            reached.UnionWith(Work.Each(index.Readers(input)));
        }

        foreach (var path in changed)
        {
            Work.Step();
            reached.UnionWith(index.Reached(path));
        }

        reached.UnionWith(Work.Each(index.Failing));

        // Each project whose record a reader found not to read and marked (Stored), asked again though the change reaches it
        // not, as a whole sync asks it - whatever record this process holds of it: a step each marked.
        var marked = store.GraphResolvedUnread(UnreadMarks(place)).Values.ToHashSet(StringComparer.Ordinal);
        SeenOf(place).Unread(marked);
        reached.UnionWith(Work.Each(marked).Where(index.Holds));

        return (new CSharpJudgement(paths, held, compilations, StaleOf(listing, compilations, root, reached, project => marked.Contains(project) ? null : stored(project), writers), tree)
        {
            Index = index,
            Reached = reached,
            MovedInputs = moved,
            Read = new(held.Writing, null),
        }, null);
    }

    /// <summary>Each of <paramref name="projects"/> whose record is not current (<see cref="Stale"/>), in their order.</summary>
    private List<string> StaleOf(Listing listing, CSharpCompilations compilations, string root, IEnumerable<string> projects, Func<string, CSharpProjectRecord?> stored, CSharpWriters writers)
        => [.. projects.Where(project => Stale(listing, compilations, root, project, stored(project), writers))];

    /// <summary>
    /// Asks the build tool what the machine answers of each call of it the listings of <paramref name="reads"/> are keyed by
    /// (<see cref="CSharpFunctions.Machine"/>) that <paramref name="listing"/> holds no answer of this sync - a listing never
    /// kept (<see cref="CSharpItemTypes.Unkept"/>, <see cref="CSharpItemTypes.Refused"/>) asks nothing: by their
    /// toolset - the build's compiler folder (<see cref="CSharpItemTypes.Toolset"/>) - one evaluation a toolset
    /// (<see cref="MachineAsync"/>), started from the folder of its first project in order, whose global.json chooses the
    /// build tool its projects are evaluated by. Linear in what the listings probed.
    /// </summary>
    /// <param name="listing">The tree's listing, which keeps each answer.</param>
    /// <param name="reads">What the build tool said of each project, by the project file's full path.</param>
    /// <param name="cancellationToken">Stops the build tool.</param>
    private Task AnsweredAsync(Listing listing, IReadOnlyList<(string Project, CSharpProjectRead Read)> reads, CancellationToken cancellationToken)
        => MachineAsync(
            listing,
            reads.OrderBy(each => each.Project, StringComparer.Ordinal)
                .SelectMany(each => each.Read.Builds.Select(build => build.ItemTypes).OfType<CSharpItemTypes>().Where(types => types is { Unkept: null, Refused: null })
                    .SelectMany(types => types.Probed.Select(probed => (types.Toolset ?? string.Empty, Path.GetDirectoryName(each.Project)!, probed)))),
            cancellationToken);

    /// <summary>
    /// Asks the build tool what the machine answers of each call of it of <paramref name="probes"/> (<see cref="CSharpFunctions.Machine"/>)
    /// that <paramref name="listing"/> holds no answer of this sync: one evaluation a toolset
    /// (<see cref="CSharpProjects.MachineAsync"/>), started from the folder the toolset's first call names, its plain project
    /// kept at one place of the toolset's under the resolver's place; each call's answer, or why the build tool gave none of
    /// that call - each call on its own -, kept on the listing for the sync, and the folder each toolset was asked from (<see cref="Listing.Toolsets"/>). Linear in the
    /// calls.
    /// </summary>
    private async Task MachineAsync(Listing listing, IEnumerable<(string Toolset, string Folder, string Probed)> probes, CancellationToken cancellationToken)
    {
        var asked = new SortedDictionary<string, (string Folder, List<string> Probed)>(StringComparer.Ordinal);

        foreach (var (toolset, folder, probed) in probes)
        {
            Work.Step();

            if (probed.StartsWith(CSharpFunctions.Machine, StringComparison.Ordinal) && listing.Machine.TryAdd((toolset, probed), (null, null)))
            {
                (asked.TryGetValue(toolset, out var of) ? of : asked[toolset] = (folder, [])).Probed.Add(probed);
            }
        }

        foreach (var (toolset, (folder, probed)) in asked)
        {
            cancellationToken.ThrowIfCancellationRequested();

            listing.Toolsets[toolset] = folder;

            // What stood as each was asked, told before it is: one that moves meanwhile is asked again the next time.
            var stands = new Dictionary<CSharpMovedBy, string?>();
            var left = new List<string>();

            foreach (var each in probed)
            {
                Work.Step();

                if (Moved(each) is { } moves && (stands.TryGetValue(moves, out var now) || Told(moves, now = await Asker.StandsOnAsync(folder, moves, cancellationToken).ConfigureAwait(false)))
                    && now is not null && _answered.TryGetValue((toolset, each), out var kept) && kept.Stands == now)
                {
                    listing.Machine[(toolset, each)] = (kept.State, null);
                    continue;
                }

                left.Add(each);
            }

            if (left.Count == 0)
            {
                continue;
            }

            var answers = await Asker.MachineAsync(folder, Path.Combine(listing.Place, "machine", FileContentHash.HalfOf(Digest(toolset)) + ".proj"), left, cancellationToken).ConfigureAwait(false);

            foreach (var each in left)
            {
                Work.Step();
                listing.Machine[(toolset, each)] = answers[each] is ({ } answer, _) ? ("machine\0" + answer, null) : (null, answers[each].Why);

                if (listing.Machine[(toolset, each)].State is { } state && !answers[each].Answer!.StartsWith(CSharpProjects.Throws, StringComparison.Ordinal) && Moved(each) is { } by && stands[by] is { } stood)
                {
                    _answered[(toolset, each)] = (stood, state);
                }
            }

            bool Told(CSharpMovedBy moves, string? now)
            {
                stands[moves] = now;
                return true;
            }
        }
    }

    /// <summary>What moves the answer of <paramref name="probed"/>, a probe of the machine (<see cref="CSharpFunctions.MovedBy"/>); null where it is asked each time.</summary>
    private static CSharpMovedBy? Moved(string probed) => CSharpFunctions.MovedBy(CSharpProbes.Parts(probed[CSharpFunctions.Machine.Length..])[0]);

    /// <summary>
    /// What the build tool answered of each call of the machine whose movers are known, by its toolset, with what it stood on
    /// (<see cref="CSharpProjects.StandsOnAsync"/>): taken again while that is unchanged, so a sync starts no build tool only to be told
    /// which system it runs on. Kept for the life of the process, whichever tree asks.
    /// </summary>
    private readonly ConcurrentDictionary<(string Toolset, string Probed), (string Stands, string State)> _answered = new();

    /// <summary>
    /// <paramref name="judged"/> judged again once the projects' preparation ran, or what it read of a project's restore moved
    /// since it was judged (<see cref="RestoreMoved"/>): what it may have written outside the tree -
    /// a restore's assets, the packages it laid out - read again (<see cref="Listing.Forget"/>) and each project's record held
    /// to it - judged by its change again where it was (<see cref="ByChangeAsync"/>), else whole, why told the bind's whole
    /// (<paramref name="whole"/>); the records, which project's build writes which file and each command line parsed, as they
    /// were read. Asked under the place's hold, of a judgement whose reading of the index its bind found still the last on disk,
    /// or made under it (<see cref="BindAsync"/>): what it holds is taken on again only so.
    /// </summary>
    private async Task<CSharpJudgement> AgainAsync(CSharpJudgement judged, string root, Action<string> whole, CancellationToken cancellationToken)
    {
        if (judged.Index is not null && judged.Tree.Changed is { } changed)
        {
            var (again, why) = await ByChangeAsync(judged.Tree, changed, judged.Paths, judged.Held, OnDisk(judged.Tree.Place, judged.Paths), cancellationToken).ConfigureAwait(false);

            if (again is not null)
            {
                return again;
            }

            whole(why!);
        }

        judged.Listing.Forget();
        judged.Listing.Reads.Clear();
        return new CSharpJudgement(judged.Paths, judged.Listing, judged.Compilations, judged.Stored, judged.Writers, StaleOf(judged.Listing, judged.Compilations, root, judged.Listing.Projects, judged.Stored, judged.Writers), judged.Tree) { Read = judged.Read };
    }

    /// <summary>
    /// What the C# resolver judged of a tree once a sync (<see cref="JudgeAsync"/>), which its bind takes: the projects it reads
    /// again, each one whose record is not current, in the listing's order - what it read moved where any is
    /// (<see cref="CodeGraphJudgement.Moved"/>).
    /// </summary>
    /// <param name="paths">How the tree's file system compares paths.</param>
    /// <param name="listing">The tree's listing, with the id of each file outside it the records read.</param>
    /// <param name="compilations">Each command line the records hold, parsed once.</param>
    /// <param name="stored">Each project's record as it stands, by the project; null where it has none.</param>
    /// <param name="writers">Which project's build writes each file, as the records stand.</param>
    /// <param name="stale">Each project whose record is not current, in order.</param>
    /// <param name="tree">The tree it judged.</param>
    private sealed class CSharpJudgement(StringComparer paths, Listing listing, CSharpCompilations compilations, Func<string, CSharpProjectRecord?> stored, CSharpWriters writers, IReadOnlyList<string> stale, CodeGraphTree tree)
        : CodeGraphJudgement(stale)
    {
        public StringComparer Paths { get; } = paths;

        public Listing Listing { get; } = listing;

        public CSharpCompilations Compilations { get; } = compilations;

        /// <summary>
        /// The record of each project as it judged by it: what this process held of the tree where it judged by a change over
        /// that (<see cref="Held"/>), else as the records on disk stood - the one reading of a project's record its bind goes by
        /// (<see cref="AssetsRead"/>, <see cref="BoundAsync"/>).
        /// </summary>
        public Func<string, CSharpProjectRecord?> Stored { get; } = stored;

        public CSharpWriters Writers { get; } = writers;

        /// <summary>The tree it judged.</summary>
        public CodeGraphTree Tree { get; } = tree;

        /// <summary>The tree's index it judged the change by; null where it judged the tree whole.</summary>
        public CSharpIndex? Index { get; init; }

        /// <summary>
        /// What this process held of the tree - or took on from the index on disk - which a bind by the change takes on; null
        /// where it judged the tree whole, whatever it held then (<see cref="Read"/>). Given, it is what <see cref="Stored"/>
        /// reads, its listing and writers the judgement's (<see cref="CSharpJudgement(StringComparer, Held, CSharpCompilations, IReadOnlyList{string}, CodeGraphTree)"/>).
        /// </summary>
        public Held? Held { get; private init; }

        /// <summary>A judgement by a change over <paramref name="held"/>: its records, listing and writers those held.</summary>
        /// <param name="paths">How the tree's paths compare.</param>
        /// <param name="held">What this process held of the tree, or took on from the index on disk.</param>
        /// <param name="compilations">The compilations it judged by.</param>
        /// <param name="stale">Each project it found not current.</param>
        /// <param name="tree">The tree it judged.</param>
        public CSharpJudgement(StringComparer paths, Held held, CSharpCompilations compilations, IReadOnlyList<string> stale, CodeGraphTree tree)
            : this(paths, held.Listing, compilations, held.Records.Of, held.Writers, stale, tree)
            => Held = held;

        /// <summary>Each project the change reached, judged alone; none where it judged the tree whole.</summary>
        public IReadOnlySet<string> Reached { get; init; } = new HashSet<string>();

        /// <summary>Each input outside the tree whose stamp moved.</summary>
        public IReadOnlyList<string> MovedInputs { get; init; } = [];

        /// <summary>
        /// What it went by of the tree's index, read before any record: the writing of the state this process holds, where the
        /// judgement took it (<see cref="StandingHeld"/>) - by a change or whole -; else the index on disk as it read it
        /// (<see cref="OrchestrationStore.JournaledRead"/>) - asked again by its bind once it holds the place (<see cref="BindAsync"/>).
        /// </summary>
        public required OrchestrationStore.JournaledRead Read { get; init; }

        /// <summary>
        /// Whether the index it went by (<see cref="Read"/>) stood for no tree of this build's where this process held none that
        /// stood - one a bind wrote before any record of it, under way as it was read or stopped since
        /// (<see cref="CSharpTreeIndex.Tree"/>), or one of another revision: the records read beside it are vouched for by no
        /// writing of the index, for a bind under way writes records after it without writing the index again, so its bind
        /// judges the tree again once it holds the place, whatever it finds of the index then (<see cref="BindAsync"/>).
        /// </summary>
        public bool ReadOfNoTree { get; init; }

        /// <summary>
        /// The assets of <paramref name="project"/>'s restore as the record it judged by names them (<see cref="Stored"/>): what
        /// it read of that restore, whose outputs the bind holds to disk under its hold (<see cref="RestoreMoved"/>); null where
        /// it holds no record of the project that reads, or one naming no assets.
        /// </summary>
        public string? AssetsRead(string project) => Stored(project)?.Read.Assets;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each C# file's bound extract is kept where its tag is the one it was bound with and the graph holds it bound - given
    /// back only where the change names it (<see cref="CodeGraphResolveRequest.Changed"/>), every other so kept left to the
    /// binding the graph holds; the projects' records and what their generators write are kept under the request's place,
    /// with the tree's index (<see cref="CSharpTreeIndex"/>). Judged by its change over what this process held of the tree,
    /// it binds by the change alone (<see cref="ChangedAsync"/>); else every project. The bind holds the place across the
    /// machine's processes while it writes there (<see cref="OrchestrationStore.HoldGraphResolvedAsync"/>): another process's
    /// bind of the place waits for it, so the binds of one place never overlap. Once it holds the place, it asks whether what
    /// its judgement went by of the tree's index is still the last on disk (<see cref="CSharpJudgement.Read"/>): where another
    /// process's bind came after the judgement, or the index its judgement went by stood for no tree of this build's - a bind's
    /// under way when it was read, one stopped, or another revision's (<see cref="CSharpJudgement.ReadOfNoTree"/>) - the tree
    /// is judged again under the hold - a judgement by
    /// a change whose tree that bind changed binds every project, why told (<see cref="CodeGraphResolveRequest.BoundWhole"/>);
    /// either way each project its judgement reads again is prepared under the hold as the service prepares a judgement's, once
    /// a sync, one another process prepared since asked again (<see cref="CodeGraphResolveRequest.JudgedAsync"/>), and what a
    /// project's preparation wrote outside the tree read again where one ran this sync, or where what the judgement read of a
    /// project's restore moved since, ready or not (<see cref="RestoreMoved"/>) - but what an earlier project of the bind read
    /// of it before its own ask, which is kept as that read for every later project and found moved by the next sync.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The files it is asked to bind, the ones the graph links (CodeGraphTree.Linked): generated code the graph keeps out is
        // compiled by its project and bound to nothing of its own, as no file of the repository's.
        var linked = request.Tree.Linked(Bindings);

        if (linked.Count == 0)
        {
            // No code of the repository's is left for a project's own code to reach: what a project's extract holds of it is let go.
            Drop(request.Place);
            return Work.Each(request.Entries).Where(entry => CodeGraphReadings.BuiltBy(entry.Value.Settings) is not null)
                .ToDictionary(entry => entry.Key, _ => new CodeGraphBoundFile(new FileExtract([]), string.Empty), StringComparer.Ordinal);
        }

        var judged = request.Judged as CSharpJudgement ?? throw new ArgumentException("the judgement it is handed is not the one the C# resolver made of the tree", nameof(request));

        // What it holds of the place is what its last bind left, or nothing: a bind that stops leaves none, and the next binds
        // every project - as a judgement whose change moved what it held left none (ByChangeAsync).
        Drop(request.Place);

        // No other process binds the place meanwhile: from its first writing of the tree's index to the one that holds what it
        // bound, what this bind writes of the place is never written between another's (OrchestrationStore.HoldGraphResolvedAsync).
        using var place = await store.HoldGraphResolvedAsync(request.Place, cancellationToken).ConfigureAwait(false);

        // What the judgement went by of the index was read before the place was held, the projects' preparation run between:
        // where another process's bind came after the judgement - or the index it read stood for no tree of this build's
        // (CSharpJudgement.ReadOfNoTree): a bind's under way as it read it or stopped, whose records written after it no
        // writing of the index tells, or another revision's - what it read of the index and the records is that
        // bind's or older, and the tree is judged again now that no other process writes the place - as a judgement no longer
        // kept is judged again (ResolverPreparation.TakeAsync) - a judgement by a change whose tree that bind changed judged
        // whole, why told; each project it reads again prepared, once a sync. One read of the index's head and journal's end a
        // bind.
        // Its projects prepared again under the hold as the service prepares them, either way: one another process prepared
        // since this sync did is asked again (CodeGraphResolveRequest.JudgedAsync). Where none ran, what the judgement read of
        // each one's restore is held to disk (RestoreMoved): another process's restore since the judgement - one that left the
        // project ready, so nothing ran here - moved it all the same.
        var again = judged.ReadOfNoTree || !Still(request.Place, judged.Read);
        var (now, prepared) = await request.JudgedAsync(again, cancellationToken).ConfigureAwait(false);
        var was = judged;
        judged = now as CSharpJudgement ?? throw new ArgumentException("the judgement made under the hold is not the one the C# resolver made of the tree", nameof(request));

        if (again && was.Index is not null && judged.Whole is { } why)
        {
            request.BoundWhole(why);
        }

        var moved = prepared.Count == 0 && RestoreMoved(judged, request.Root, judged.Projects);
        return await BoundAsync(request, judged, prepared, moved, linked, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether what <paramref name="judged"/> read of what a restore of any of <paramref name="projects"/> wrote moved since:
    /// each one's assets, as the record the judgement read names them, and what its restore writes beside them that its
    /// readiness weighs (<see cref="CSharpPreparation.Outputs"/>), each one the judgement's listing read held to the file as it
    /// stands (<see cref="Listing.Moved"/>): one read each, none of a file it never read, whatever this sync's preparation
    /// answered - the one rule by which a bind tells another process's restore since its judgement, its project left ready,
    /// from none. A project it holds no record of that reads - named, or one the bind comes to read that its judgement did not
    /// name (<see cref="CodeGraphResolveRequest.PrepareAsync"/>) - may still have had its restore's outputs read by the
    /// judgement, as a judgement by a change stamps every input its index holds: what its restore wrote is read again as it
    /// stands just before the bind asks it (<see cref="Listing.ReadAgain"/>, <see cref="Listing.Look"/>), so its key reads it
    /// so, another process's restore since the judgement and one this bind ran among it - but what an earlier project of the
    /// bind read of it before its own ask, which is kept as that read, the later project's own restore since among it, and
    /// found moved by the next sync, so no project asked earlier is keyed by a restore its evaluation never saw. No key of
    /// what a restore wrote is read after the evaluation it records - an evaluation's other imports outside the tree are known
    /// only after it, and read then: what a restore landing after that read wrote is found moved by the next sync.
    /// </summary>
    /// <param name="judged">The judgement the bind binds by.</param>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="projects">The projects, by their paths from the root.</param>
    private bool RestoreMoved(CSharpJudgement judged, string root, IEnumerable<string> projects)
    {
        var moved = false;

        foreach (var project in projects)
        {
            Work.Step();

            if (judged.AssetsRead(project) is { } assets)
            {
                moved |= judged.Listing.Moved(fileSystem, CSharpPreparation.Outputs(Full(root, project), assets));
            }
        }

        return moved;
    }

    /// <summary>
    /// What <see cref="BindAsync"/> binds of <paramref name="request"/> by <paramref name="judged"/>, each project <paramref name="prepared"/>
    /// named prepared before it - what a project's preparation wrote outside the tree read again where any ran, or where what
    /// the judgement read of a project's restore moved since (<paramref name="moved"/>, <see cref="RestoreMoved"/>).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BoundAsync(CodeGraphResolveRequest request, CSharpJudgement judged, IReadOnlyDictionary<string, ResolverPrepared> prepared, bool moved, IReadOnlySet<string> linked, CancellationToken cancellationToken)
    {
        var (root, place) = (request.Root, request.Place);

        // What it judged of the tree this sync (Judge) - how the tree's file system compares paths, asked of it once and never
        // of the system the tool runs on, by which every table of a project's files, outputs and analyzers keys; its listing;
        // each build's command line its records hold, parsed once (CSharpCompilations.CommandLines), whose one parse what it
        // watches, its generators, what they are made from, its plan and its compilation read; and each project whose record
        // is current - is what it binds by. Where the projects' preparation ran this sync, or what the judgement read of a
        // project's restore moved since (RestoreMoved) - another process's restore, which left it ready, among it - what that
        // wrote outside the tree - a restore's assets, the packages it laid out - is read again and each project judged again
        // by it (Again), the command lines still parsed once.
        if (prepared.Count > 0 || moved)
        {
            judged = await AgainAsync(judged, root, request.BoundWhole, cancellationToken).ConfigureAwait(false);
        }

        var (paths, listing, compilations) = (judged.Paths, judged.Listing, judged.Compilations);

        // Which project's build writes a file another's build is given by its path alone (CSharpWriters) is read off the
        // records as they stand, then - every project read - off them as this sync left them: where that moved, each project
        // whose inputs it moves is recorded again from what its build tool said, never asked again, which nothing of another
        // project's moves - but one never asked whose restore's outputs the bind read again and found moved, left for the next
        // sync to ask; an output read again as the judgement read it leaves no project unrecorded.
        var writers = judged.Writers;
        var answers = new Dictionary<string, CSharpProjectRead>(StringComparer.Ordinal);
        var asked = new Dictionary<string, CSharpProjectRecord>(StringComparer.Ordinal);

        // What a restore wrote that a project read before its ask, in either turn of the bind: the turn of the projects whose
        // record does not read never reads again what the named turn read (AskAsync). And what of it a project read again
        // before its ask and found moved, which no project the bind never asks is recorded again by (WholeAsync).
        var readBefore = new HashSet<string>(paths);
        var readAgain = new HashSet<string>(paths);
        await AskAsync(judged.Projects, named: true).ConfigureAwait(false);

        // Told its change over what this process held of the tree, or its index held, it binds what the change reaches alone -
        // unless a project asked again came to write what another reads, or to name its assembly otherwise, or a record it
        // binds by does not read, which binds every project again.
        if (judged.Held is { } held && request.Changed is { } changed)
        {
            if (!asked.All(each => WriterPart(held.WriterParts[each.Key], paths) == WriterPart(CSharpWriters.PartOf(each.Value.Read, each.Value.Writes, paths), paths)))
            {
                request.BoundWhole(WholeWriters);
            }
            else
            {
                foreach (var (project, record) in asked)
                {
                    held.Records[project] = record;
                    held.WriterParts[project] = CSharpWriters.PartOf(record.Read, record.Writes, paths);
                }

                if (await ChangedAsync(request, judged, held, asked, changed, linked, cancellationToken).ConfigureAwait(false) is { } bound)
                {
                    return bound;
                }
            }
        }

        // Every project is bound by its record as this sync left it: one whose record does not read - one a bind by the change
        // read none of - prepared and asked again, as a whole judgement asks it.
        var records = new Dictionary<string, CSharpProjectRecord>(StringComparer.Ordinal);
        var unread = new List<string>();

        foreach (var project in listing.Projects)
        {
            Work.Step();

            if ((asked.GetValueOrDefault(project) ?? judged.Stored(project)) is { } record)
            {
                records[project] = record;
            }
            else
            {
                unread.Add(project);
            }
        }

        await AskAsync(unread, named: false).ConfigureAwait(false);

        foreach (var project in unread)
        {
            records[project] = asked[project];
        }

        return await WholeAsync(request, judged, records, answers, readAgain, linked, cancellationToken).ConfigureAwait(false);

        // Each project of those asked of its build tool first - prepared before the bind where its judgement named it
        // (named), else prepared now - what the machine answers that their new listings are keyed by asked then, once a
        // toolset, of what was not asked (AnsweredAsync) - and each is keyed and recorded after. What a project's restore
        // wrote is read before the project is asked (Held), never after: a key read after the evaluation it records would
        // stand for a restore that evaluation never saw. What a restore wrote that a project asked before read before its ask
        // - in this turn or the bind's earlier one, of the projects whose record does not read - is not read again by a later
        // one (readBefore): projects whose restores write one folder share what they wrote, each is keyed only once its turn
        // is asked, and each project whose inputs the writers' move changes is recorded again (WholeAsync), so a read for a
        // later one would key an earlier one by what its evaluation never saw - and one the bind never asks is not recorded
        // again by what an asked one read again and found moved (readAgain).
        async Task AskAsync(IReadOnlyList<string> projects, bool named)
        {
            var preparedOf = new Dictionary<string, ResolverPrepared?>(StringComparer.Ordinal);
            var readied = named || projects.Count == 0 ? prepared : await request.PrepareAsync(projects, cancellationToken).ConfigureAwait(false);

            foreach (var project in projects)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var full = Full(root, project);
                var ready = preparedOf[project] = readied.GetValueOrDefault(project);
                var held = ReadBeforeAsked(project, full, Asker.AssetsOf(full) ?? judged.AssetsRead(project));
                answers[project] = await AskedAsync(project, full, ready).ConfigureAwait(false);

                // Its build named its assets elsewhere than what was read before it was asked: those it named read now, and
                // the project asked once more, so the answer kept comes after the read its key is made of; where that ask names
                // them elsewhere again, which no read before an ask can be held to, the project is not read, saying why.
                if (answers[project].Assets is { } first && !paths.Equals(first, held))
                {
                    ReadBeforeAsked(project, full, first);
                    answers[project] = await AskedAsync(project, full, ready).ConfigureAwait(false);

                    if (answers[project].Assets is { } second && !paths.Equals(second, first))
                    {
                        answers[project] = CSharpProjectRead.Unread(full, $"{AssetsElsewhere}: '{first}', then '{second}'");
                    }
                }
            }

            await AnsweredAsync(listing, [.. projects.Select(project => (Full(root, project), answers[project]))], cancellationToken).ConfigureAwait(false);

            foreach (var project in projects)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var read = answers[project] = Keyed(listing, answers[project]);

                // A project asked again keeps what its generators wrote and the metadata of its builds they were given, each
                // kept while what it was made from holds (Generation): a re-ask that moved nothing its generators read runs none.
                var before = judged.Stored(project);
                asked[project] = Recorded(listing, compilations, root, project, read, Watched(listing, project, read, compilations.CommandLines(read)), writers) with { Prepared = preparedOf[project], Generated = before?.Generated ?? [], Emitted = before?.Emitted ?? [] };
            }
        }

        // What the build tool answers of a project, prepared as ready says: its restore's failure said, else asked.
        async Task<CSharpProjectRead> AskedAsync(string project, string full, ResolverPrepared? ready)
            => ready?.Doubt is { } failed
                ? CSharpProjectRead.Unread(full, $"{CSharpProjects.NotRestored}: {failed}{CSharpPreparation.ToHaveIt(ready, project)}")
                : await Asker.AskAsync(full, IntermediatePlace(place, project), restoreRan: ready is not null, root, Kept(listing, judged.Stored(project)), listing.Holds, cancellationToken).ConfigureAwait(false);

        // What a restore of a project writes beside the assets its build names (CSharpPreparation.Outputs), read before it is
        // asked, one read each at most (Listing.Look): as it stands where the record the judgement read named other assets, or
        // none (Listing.ReadAgain) - the judgement may have read them all the same, as a judgement by a change stamps every
        // input, and a restore since, another process's or one this bind ran, moved them - else as the judgement read them,
        // held to disk (RestoreMoved), or read now where a preparation ran - none read again that a project asked before it in
        // the bind read (readBefore), which this adds to, and what it read again that it found moved kept (readAgain): one
        // read again as the judgement read it stands for no restore since, so no project is left unrecorded by it. The assets
        // it read by; none where none are known before it is asked.
        string? ReadBeforeAsked(string project, string full, string? assets)
        {
            if (assets is not null)
            {
                var outputs = CSharpPreparation.Outputs(full, assets);
                List<string> again = paths.Equals(assets, judged.AssetsRead(project)) ? [] : [.. outputs.Where(output => !readBefore.Contains(output))];

                listing.ReadAgain(again);
                listing.Look(fileSystem, outputs);
                readAgain.UnionWith(again.Where(listing.MovedSinceForgotten));
                readBefore.UnionWith(outputs);
            }

            return assets;
        }
    }

    /// <summary>
    /// The start of why a project whose build named its assets file elsewhere at each of two asks of one bind is not read: what
    /// its restore wrote is read before each ask, so its key never stands for a restore its answer never saw, and no read can be
    /// held to assets an ask names only after it.
    /// </summary>
    internal const string AssetsElsewhere = "its build names its assets file elsewhere at each evaluation";

    /// <summary>
    /// Binds every project of <paramref name="records"/>, each project's record as this sync left it: its key made, each file
    /// whose tag moved bound again, every record kept, and what it binds by held for the place's next bind and its index
    /// written (<see cref="Hold"/>): whole where it was made anew, else as a line of its journal where the judgement was by the
    /// change and the bind fell back to every project (<see cref="WriteIndex"/>). Where the writers moved, each project whose
    /// inputs that changes is recorded again - but one the bind never asked whose restore's outputs a project asked read again
    /// before its ask and found moved (<paramref name="readAgain"/>): that read stands for a restore since the judgement its
    /// evaluation never saw, so it is left as it was, and the index stamps each such output by the read its record was keyed
    /// by, the judgement's (<see cref="Listing.Kept"/>), never the read again - so the next sync finds it moved and asks it
    /// again.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> WholeAsync(CodeGraphResolveRequest request, CSharpJudgement judged, Dictionary<string, CSharpProjectRecord> records, Dictionary<string, CSharpProjectRead> answers, IReadOnlySet<string> readAgain, IReadOnlySet<string> linked, CancellationToken cancellationToken)
    {
        var (root, place, entries, held) = (request.Root, request.Place, request.Entries, request.Held);
        var (paths, listing, compilations, writers) = (judged.Paths, judged.Listing, judged.Compilations, judged.Writers);

        // The tree's index stands for no tree before a record or a generated file of this bind is written (WriteIndex).
        var index = judged.Index ?? new CSharpIndex(paths);
        WriteIndex(place, index, null, anew: judged.Index is null);

        var writing = listing.Projects.ToDictionary(project => project, project => CSharpWriters.PartOf(records[project].Read, records[project].Writes, paths), StringComparer.Ordinal);
        var written = CSharpWriters.FromParts(listing.Projects.Select(project => writing[project]), paths);

        // A project never asked whose restore's outputs another's ask read again and found moved is left as it was: recorded
        // again by them, it would be keyed by a restore its evaluation never saw, which no later sync would ask it again for -
        // so what of them it reads is stamped by the read its record was keyed by (Hold), whether the writers moved or not.
        var keptReads = new HashSet<string>(paths);
        var leftAsTheyWere = new HashSet<string>(StringComparer.Ordinal);

        foreach (var project in listing.Projects)
        {
            Work.Step();

            if (!answers.ContainsKey(project) && records[project].Read.Assets is { } assets
                && CSharpPreparation.Outputs(Full(root, project), assets).Where(readAgain.Contains).ToList() is { Count: > 0 } movedReads)
            {
                keptReads.UnionWith(movedReads);
                leftAsTheyWere.Add(project);
            }
        }

        if (written.Key != writers.Key)
        {
            foreach (var project in listing.Projects)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var record = records[project];

                if (leftAsTheyWere.Contains(project))
                {
                    continue;
                }

                var recorded = Recorded(listing, compilations, root, project, answers.GetValueOrDefault(project) ?? record.Read, record.Watched, written) with { Prepared = record.Prepared, Generated = record.Generated, Emitted = record.Emitted };

                if (recorded.Inputs != record.Inputs)
                {
                    records[project] = recorded;
                }
            }
        }

        // Each project's generators run after each project it references is planned (CSharpCompiling.Order), given the metadata
        // of the graph's own compilation of each, and each project is planned once they ran: what each compiles is said from
        // its command line alone, and its key made of that, so nothing of a project is compiled before its key says its files
        // are bound again or the generators of a project that references it are given its metadata - and it is compiled once
        // a bind, whichever asks first.
        compilations.Reads.ListedAs = source => listing.PathOf(source) is { } path && entries.TryGetValue(path, out var entry) ? entry.Blob : null;
        var compiling = compilations.Compiling([.. listing.Projects.Select(project => records[project].Read)], written);
        var generation = new Generation(this, fileSystem, store, place, listing, compilations, compiling, records, entries);
        await generation.RunAsync(cancellationToken).ConfigureAwait(false);
        SayLent(request, generation);
        var stands = await generation.HeldToAsync(request.Tree, cancellationToken).ConfigureAwait(false);

        foreach (var project in listing.Projects)
        {
            var record = generation.Kept(project);
            Keep(place, project, record);
            Sweep(place, project, record);
        }

        Forget(place, listing.Projects, listing.Projects.Select(project => records[project]));

        var planned = listing.Projects.SelectMany(project => generation.Plans[project]).ToList();
        var parts = listing.Projects.ToDictionary(project => project, project => CSharpAssemblies.PartsOf(generation.Plans[project], root, paths).SingleOrDefault(), StringComparer.Ordinal);
        var assemblies = CSharpAssemblies.FromParts(listing.Projects.Select(project => parts[project]).OfType<CSharpAssembliesPart>(), written);
        var builds = planned.GroupBy(build => build.Project, paths).ToDictionary(group => group.Key, group => group.ToList(), paths);
        var repository = new HashSet<string>(linked, paths);
        var edges = new Dictionary<string, SortedSet<string>>(paths);
        var state = new Held(paths, listing, new HeldRecords(records), written, assemblies, repository, index);
        var keys = Keys(records, builds, state, compilations, generation, root, null, edges);

        foreach (var project in listing.Projects)
        {
            Work.Step();

            var full = records[project].Read.Project;
            state.ProjectAt[full] = project;
            state.WriterParts[project] = writing[project];
            state.AssemblyParts[project] = parts[project];
            state.Key(full, keys[full], edges.GetValueOrDefault(full));
            state.Uncompile(project, UncompiledOf(records[project], builds));
            state.Ungenerate(project, UngeneratedOf(records[project], compilations.CommandLines(records[project].Read), listing, []));
            state.Compile(full, builds.GetValueOrDefault(full) ?? [], listing, entries);
        }

        var binding = Tagged(state, linked.Order(StringComparer.Ordinal), listing.Projects, request.Tree, held, root, compilations, builds, generation);
        TellMoved(binding, state, builds, request.Tree, linked, null, [.. linked], held, root);
        var bound = BoundAgain(state, binding, builds, request.Changed, root, compiling, _ => true, held, path => compilations.Reads.TextOf(Path.Combine(root, path)), cancellationToken, request.Take);

        if (!(await generation.HeldToAsync(request.Tree, cancellationToken).ConfigureAwait(false) && stands))
        {
            return ReadOtherwise(place, bound!, request.Tree, held);
        }

        Hold(request.Tree, bound!, state, compilations, listing.Projects, judged.MovedInputs, keptReads, listed: true, anew: judged.Index is null);
        return bound!;
    }

    /// <summary>
    /// Binds what <paramref name="changed"/> reaches alone over what this process held of the tree (<paramref name="state"/>):
    /// the projects the judgement reached, those asked again among them (<paramref name="asked"/>), and each that the change
    /// names or that compiles a file it names, keyed again - with each project whose key holds one of theirs, at any remove
    /// (<see cref="Held.KeyedBy"/>) - and each sharing a file with one of those planned with them, each project those reference
    /// planned with them (<see cref="CSharpCompilations.Reaching"/>); each file of the change and of those projects, before
    /// and after, tagged anew, and those whose tag moved bound again. The work is linear in what the change reaches, never in
    /// the projects - another compiler's share of it is handed its own projects alone, and reads the tree's tables where they
    /// stand (<see cref="CSharpShare"/>) -, each record read only where it is bound by. Null where it must bind every project: a project asked again
    /// came to name its assembly otherwise, a record it binds by does not read, the compiler of a project planned with them
    /// compiles it otherwise than the last bind left it, or a file bound again is compiled by a project not planned - why told the request (<see cref="CodeGraphResolveRequest.BoundWhole"/>).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>?> ChangedAsync(CodeGraphResolveRequest request, CSharpJudgement judged, Held state, Dictionary<string, CSharpProjectRecord> asked, IReadOnlySet<string> changed, IReadOnlySet<string> linked, CancellationToken cancellationToken)
    {
        var (root, place, entries, held) = (request.Root, request.Place, request.Entries, request.Held);
        var (paths, listing, compilations) = (judged.Paths, judged.Listing, judged.Compilations);
        var records = state.Records;

        // Each project asked again whose build tool gave each build the command line its record holds, told before that is kept anew.
        var alike = Work.Each(asked).Where(project => judged.Stored(project.Key) is { } before && SameBuilds(before.Read, project.Value.Read)).Select(project => project.Key).ToHashSet(StringComparer.Ordinal);

        // The tree's index stands for no tree before a record or a generated file of this bind is written (WriteIndex).
        WriteIndex(place, state.Index, null, anew: false);

        // The projects whose keys may move, by their full paths: each the judgement reached, each compiling a file the change
        // names, and each whose key holds one of theirs.
        var reached = new HashSet<string>(paths);

        foreach (var project in judged.Reached.Concat(asked.Keys))
        {
            Work.Step();
            reached.Add(state.WriterParts[project].Project);
        }

        // A project the change names itself, its text as it was, is one whose own code a failure let go (CodeGraphTree.Failing):
        // it may compile no file the graph links.
        foreach (var path in changed)
        {
            Work.Step();
            reached.UnionWith(state.ProjectsOf.GetValueOrDefault(path) ?? []);

            if (state.WriterParts.TryGetValue(path, out var part))
            {
                reached.Add(part.Project);
            }
        }

        var keyed = Closure(reached, full => state.KeyedBy.GetValueOrDefault(full) ?? []);

        // Each project sharing a file with one of them, bound again with it, planned with them, with each project they reference:
        // each read of its record - one of either that does not read binds every project, which asks it again.
        var bound = Closure(keyed, full => (state.FilesOf.GetValueOrDefault(full) ?? []).SelectMany(path => state.ProjectsOf.GetValueOrDefault(path) ?? []));
        var unread = false;
        var starts = bound.Order(StringComparer.Ordinal).Select(full => ReadOf(full)).ToList();
        var planned = compilations.Reaching([.. starts.OfType<CSharpProjectRead>()], full => state.ProjectAt.ContainsKey(full) ? ReadOf(full) : null, state.Writers);

        if (unread)
        {
            request.BoundWhole(WholeUnread);
            return null;
        }

        var those = planned.ToDictionary(read => state.ProjectAt[read.Project], read => records[state.ProjectAt[read.Project]], StringComparer.Ordinal);
        compilations.Reads.ListedAs = source => listing.PathOf(source) is { } path && entries.TryGetValue(path, out var entry) ? entry.Blob : null;
        var compiling = compilations.Compiling(planned, state.Writers);
        var generation = new Generation(this, fileSystem, store, place, listing, compilations, compiling, those, entries);
        await generation.RunAsync(cancellationToken).ConfigureAwait(false);
        SayLent(request, generation);
        var stands = await generation.HeldToAsync(request.Tree, cancellationToken).ConfigureAwait(false);

        foreach (var project in those.Keys)
        {
            Work.Step();

            // Held as it is kept: a bind of every project this one may fall back to begins from it.
            var record = generation.Kept(project);
            records[project] = record;
            Keep(place, project, record);

            if (generation.Wrote.Contains(project))
            {
                Sweep(place, project, record);
            }
        }

        foreach (var project in asked.Keys)
        {
            Work.Step();

            var part = CSharpAssemblies.PartsOf(generation.Plans[project], root, paths).SingleOrDefault();

            if (AssemblyPart(part) != AssemblyPart(state.AssemblyParts[project]))
            {
                request.BoundWhole(WholeRenamed);
                return null;
            }

            state.AssemblyParts[project] = part;
        }

        var builds = those.Keys.SelectMany(project => generation.Plans[project]).GroupBy(build => build.Project, paths).ToDictionary(group => group.Key, group => group.ToList(), paths);

        // A project planned with those, its key not made again, is taken on as the last bind left it - which of its files are
        // bound, and why one is not -, so only where its builds compile as that bind found them: the compiler another SDK holds
        // may load no longer, or again, with nothing a key reads moved.
        foreach (var project in those.Keys)
        {
            Work.Step();

            if (!keyed.Contains(state.WriterParts[project].Project) && UncompiledOf(records[project], builds) != state.UncompiledOf(project))
            {
                request.BoundWhole(WholeCompiler);
                return null;
            }
        }

        state.Link(changed, linked);

        var edges = new Dictionary<string, SortedSet<string>>(paths);
        var keys = Keys(keyed.ToDictionary(full => state.ProjectAt[full], full => records[state.ProjectAt[full]], StringComparer.Ordinal), builds, state, compilations, generation, root, state.Keys, edges);

        // Each file of the change, and each its keyed projects compiled before or compile now, tagged anew.
        var files = new SortedSet<string>(changed.Where(linked.Contains), StringComparer.Ordinal);

        // Those of them other builds may compile now: of a project whose record was made again, or builds of which compile now
        // or no more. Any other's builds compile what they did, and so do those of one asked again whose command lines and key
        // are what they were - a file of its folder edited that no build compiles -, of whose files no extract is read for it.
        var retaken = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var full in keyed)
        {
            Work.Step();

            var project = state.ProjectAt[full];
            var asItWas = alike.Contains(project) && state.Keys.GetValueOrDefault(full) == keys[full];
            state.Key(full, keys[full], edges.GetValueOrDefault(full));
            IReadOnlyList<string> compiles = [.. state.FilesOf.GetValueOrDefault(full) ?? [], .. state.Compile(full, builds.GetValueOrDefault(full) ?? [], listing, entries)];
            files.UnionWith(compiles);

            // What kept a run of its generators from writing a Razor file may be another now, and the file is compiled by none either way.
            var ungenerated = UngeneratedOf(records[project], compilations.CommandLines(records[project].Read), listing, []);
            state.Ungenerate(project, ungenerated);
            files.UnionWith(ungenerated.Files.Where(linked.Contains));

            if ((asked.ContainsKey(project) && !asItWas) || state.UncompiledOf(project) != UncompiledOf(records[project], builds))
            {
                retaken.UnionWith(compiles);
            }

            if (state.Uncompile(project, UncompiledOf(records[project], builds)))
            {
                // Its folder's why moved: each file below it no project compiles is told it.
                files.UnionWith(listing.Below(HoldingOf(project), contents: false, new HashSet<string>()).Append(project).Where(path => linked.Contains(path) && !state.ProjectsOf.ContainsKey(path)));
            }
        }

        var binding = Tagged(state, files.Where(linked.Contains), keyed.Select(full => state.ProjectAt[full]), request.Tree, held, root, compilations, builds, generation);
        TellMoved(binding, state, builds, request.Tree, linked, changed, retaken, held, root);

        if (BoundAgain(state, binding, builds, changed, root, compiling, full => those.ContainsKey(state.ProjectAt[full]), held, path => compilations.Reads.TextOf(Path.Combine(root, path)), cancellationToken) is not { } made)
        {
            request.BoundWhole(WholeUnplanned);
            return null;
        }

        if (!(await generation.HeldToAsync(request.Tree, cancellationToken).ConfigureAwait(false) && stands))
        {
            return ReadOtherwise(place, made, request.Tree, held);
        }

        Hold(request.Tree, made, state, compilations, those.Keys.Concat(judged.Reached), judged.MovedInputs, FrozenSet<string>.Empty, listed: false, anew: false);
        return made;

        // What the build tool said of the project at full, as its record holds it; none, told, where its record does not read.
        CSharpProjectRead? ReadOf(string full)
        {
            if (records.Of(state.ProjectAt[full]) is { } record)
            {
                return record.Read;
            }

            unread = true;
            return null;
        }
    }

    /// <summary>What one bind is to bind, and what it answers.</summary>
    /// <param name="paths">How the tree's file system compares paths.</param>
    private sealed class Binding(StringComparer paths)
    {
        /// <summary>The tag of each file and each project's own code, but the digest of what it is bound to (<see cref="TagOf"/>).</summary>
        public Dictionary<string, string> Tags { get; } = new(StringComparer.Ordinal);

        /// <summary>What the bind answers of each file and each project's own code it binds.</summary>
        public Dictionary<string, CodeGraphBoundFile> Answer { get; } = new(StringComparer.Ordinal);

        /// <summary>Each file and each project the graph holds as it is, with the tag its extract is held under: no extract of one is read for it.</summary>
        public Dictionary<string, string> Kept { get; } = new(StringComparer.Ordinal);

        /// <summary>The files bound.</summary>
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);

        /// <summary>The projects whose own code is bound, by their full paths.</summary>
        public HashSet<string> Projects { get; } = new(paths);

        /// <summary>
        /// The files that are not as they were when the graph was last bound - their text, or the builds that compile them -
        /// each with its extract then, null where it was in none, and whether what it was is not told.
        /// </summary>
        public List<(string Path, FileExtract? Was, bool Untold)> Moved { get; } = [];

        /// <summary>
        /// Whether the graph holds a file's extract bound, told with no extract read: by its tag, which this resolver gives a bound one alone
        /// (<see cref="Tag"/>). False where that does not tell, and the extract is asked.
        /// </summary>
        public Func<string, bool> Standing { get; init; } = _ => false;

        /// <summary>The files whose extract held says one of those keys (<see cref="CodeGraphVersion.Saying"/>); null where nothing tells but the extracts.</summary>
        public Func<IReadOnlyCollection<uint>, IReadOnlySet<string>?>? Saying { get; init; }

        /// <summary>
        /// Whether what the files that moved show now is told by their binding alone, a compiler that is another than this one's having read them: null where it is told
        /// before; false once that binding said it is not what it was, and every file that may see them is bound.
        /// </summary>
        public bool? ToldByBinding { get; set; }
    }

    /// <summary>
    /// Tags each of <paramref name="files"/> (<see cref="Tag"/>): a file no project compiles bound to nothing, with why; one
    /// whose binding the graph holds under the tag it would be given now, by the very extract it was bound to as the tree was
    /// last bound (<see cref="CodeGraphTree.Before"/>), kept as it is; each other to be bound. A tag is of what a file's projects
    /// are compiled with - their options, their references, what their generators wrote, their files the graph links not, which of their builds compile a file not all do - and
    /// never of another file's text: what that moves is told by what the file shows (<see cref="TellMoved"/>). Each of
    /// <paramref name="projects"/> is tagged by its own key alike, for what its own code reaches (<see cref="FileExtract.Built"/>),
    /// which its extract's settings hold beside what it was read with (<see cref="CodeGraphReadings.BuiltBy"/>).
    /// </summary>
    private Binding Tagged(Held state, IEnumerable<string> files, IEnumerable<string> projects, CodeGraphTree tree, Func<string, FileExtract?> held, string root, CSharpCompilations compilations, IReadOnlyDictionary<string, List<CSharpPlanned>> builds, Generation generation)
    {
        var (binding, entries, before) = (new Binding(state.Paths), tree.Entries, tree.Before);

        foreach (var path in files)
        {
            Work.Step();

            if (state.ProjectsOf.GetValueOrDefault(path) is not { Count: > 0 } compiling)
            {
                var why = UnboundWhy(path, state);
                var tag = UnboundTag(why.Why, why.Lack is not null);

                if (entries[path].Settings == tag && entries[path].Extract is not null)
                {
                    binding.Kept[path] = tag;
                }
                else
                {
                    binding.Answer[path] = new CodeGraphBoundFile(CSharpBinder.UnboundOf(new CodeFileInput(path, CodeText.Of(compilations.Reads.TextOf(Path.Combine(root, path)) ?? string.Empty)), why.Why, why.Lack), tag);
                }

                continue;
            }

            var made = binding.Tags[path] = Tag + Digest(string.Join('\n', compiling.Select(project => state.Keys[project]).Order(StringComparer.Ordinal).Concat(CSharpRazor.Is(path) ? WrittenOf(path, compiling) : [])
                .Concat(CSharpApps.Is(path) && state.LackOf(path) is { } lack ? ["lacking", lack.Why] : [])));

            // Where nothing says how the tree was last bound, nothing says what the others show as it was: each file is bound.
            if (IsTagged(entries[path].Settings, made) && before?.Entries.GetValueOrDefault(path) is { } was && (was.Blob, was.Extract) == (entries[path].Blob, entries[path].Extract) && entries[path].Extract is not null)
            {
                binding.Kept[path] = entries[path].Settings!;
            }
            else
            {
                binding.Files.Add(path);
            }
        }

        // A file-based app's file is one of its code, tagged above, and says what its own code reaches with it.
        foreach (var project in projects.Where(IsProject))
        {
            Work.Step();

            // A project whose file the graph holds no extract of holds nothing of its own code either: nothing is bound for it.
            if (held(project) is not { } own)
            {
                continue;
            }

            var full = Full(root, project);
            var made = binding.Tags[project] = Tag + Digest(state.LackOf(project) is { } lack ? $"{state.Keys[full]}\nlacking\n{lack.Why}" : state.Keys[full]);

            if (CodeGraphReadings.BuiltBy(entries.GetValueOrDefault(project)?.Settings) is { } by && IsTagged(by, made) && before is not null && own.Built is not null)
            {
                binding.Kept[project] = by;
            }
            else
            {
                binding.Projects.Add(full);
            }
        }

        return binding;

        // What the Razor generator of each build of those projects wrote of the file, by its content as every tree names the
        // paths it writes: what binds it, beside its projects' keys.
        IEnumerable<string> WrittenOf(string path, IReadOnlyList<string> projects)
            => projects.Order(StringComparer.Ordinal).SelectMany(project => builds.GetValueOrDefault(project) ?? []).Where(build => build.Compiles)
                .SelectMany(build => state.WrittenOf(build, root).GetValueOrDefault(path) ?? []).Select(file => $"{Path.GetFileName(file)}\0{generation.WrittenContent(file, state.Places)}");
    }

    /// <summary>
    /// <paramref name="tag"/> with the digest of what <paramref name="extract"/>, which is tagged by it, holds: so two trees that bind
    /// one text to other declarations never name them alike, and one bound again to what it was bound to keeps its name.
    /// </summary>
    private static string TagOf(string tag, FileExtract extract)
        => $"{tag}{Holding}{FileContentHash.Of(stream => JsonSerializer.Serialize(stream, extract, JsonStateFile.LineOptions))}";

    /// <summary>Whether <paramref name="settings"/>, an extract's, is of the tag <paramref name="tag"/>, whatever the extract holds (<see cref="TagOf"/>).</summary>
    private static bool IsTagged(string? settings, string tag)
        => settings is not null && settings.Length > tag.Length && settings[tag.Length] == Holding && settings.StartsWith(tag, StringComparison.Ordinal);

    /// <summary>What stands between a tag and the digest of what its extract holds: in no digest.</summary>
    private const char Holding = '.';

    /// <summary>
    /// Tells the files that are not as they were when the graph was last bound (<see cref="Binding.Moved"/>): each whose text
    /// is another, or come, or gone since - of those <paramref name="changed"/> names, or of every one where none are named, a
    /// change not known to be of that tree -, and each of <paramref name="files"/> other builds compile now. Where the tree does
    /// not say how it was (<see cref="CodeGraphTree.Before"/>), each file to be bound, untold. Nothing is read of a file whose text and binding are as they were.
    /// </summary>
    private static void TellMoved(Binding binding, Held state, IReadOnlyDictionary<string, List<CSharpPlanned>> builds, CodeGraphTree tree, IReadOnlySet<string> linked, IReadOnlySet<string>? changed, IReadOnlyCollection<string> files, Func<string, FileExtract?> held, string root)
    {
        if (tree.Before is not { } before)
        {
            binding.Moved.AddRange(binding.Files.Select(path => (path, (FileExtract?)null, true)));
            return;
        }

        var told = new HashSet<string>(StringComparer.Ordinal);
        IEnumerable<string> asked = changed
            ?? linked.Union(before.Entries.Where(entry => IsBound(entry.Value)).Select(entry => entry.Key), StringComparer.Ordinal);

        foreach (var path in asked)
        {
            Work.Step();
            var was = before.Entries.GetValueOrDefault(path) is { } entry && IsBound(entry) ? entry : null;
            var now = linked.Contains(path) ? tree.Entries[path] : null;

            if (was?.Blob == now?.Blob || !told.Add(path))
            {
                continue;
            }

            var extract = was is null ? null : before.Extract(path);
            binding.Moved.Add((path, extract, was is not null && (extract is null || IsUntold(extract))));
        }

        // What its build's generator writes of a Razor file moves with what the markup names, the file's own text as it was:
        // each bound again is held to what it showed.
        foreach (var path in Work.Each(binding.Files).Where(path => CSharpRazor.Is(path) && linked.Contains(path) && !told.Contains(path)).ToList())
        {
            told.Add(path);
            var extract = tree.IsLeft(path) ? null : held(path);
            binding.Moved.Add((path, extract, extract is null || IsUntold(extract)));
        }

        // The builds that compile a file whose text is as it was: a project file may have come to take it in, or let it go.
        foreach (var path in files)
        {
            Work.Step();

            // One whose binding is kept is compiled by the builds it was: its tag is of the projects that compile it and of which of their builds do (Keys).
            if (!linked.Contains(path) || told.Contains(path) || binding.Kept.ContainsKey(path))
            {
                continue;
            }

            // One read again though its text is as it was - by another version of its reader -, whose extract is left to the bind: what it showed is not told.
            if (tree.IsLeft(path))
            {
                if (BuildsOf(path, state, builds, root).Count > 0)
                {
                    binding.Moved.Add((path, null, true));
                }

                continue;
            }

            if (held(path) is { } extract
                && !BuildsOf(path, state, builds, root).SequenceEqual(extract.Surface?.Builds ?? [], StringComparer.Ordinal))
            {
                binding.Moved.Add((path, extract, IsUntold(extract)));
            }
        }
    }

    /// <summary>Whether the graph links <paramref name="entry"/>'s file as one of a language this binds (<see cref="Bindings"/>).</summary>
    private static bool IsBound(CodeGraphFileEntry entry) => CodeGraphTree.LinkedBy(entry) is { } language && Bindings.Contains(language, StringComparer.Ordinal);

    /// <summary>Whether the build tool said of a project as <paramref name="now"/> what it did as <paramref name="was"/> of what each of its builds compiles: the same frameworks in the same order, each with the same command line.</summary>
    private static bool SameBuilds(CSharpProjectRead was, CSharpProjectRead now)
        => was.Why is null && now.Why is null && was.Builds.Count == now.Builds.Count
            && was.Builds.Zip(now.Builds).All(pair => (pair.First.TargetFramework, pair.First.Why) == (pair.Second.TargetFramework, pair.Second.Why) && Work.Each(pair.First.Arguments).SequenceEqual(pair.Second.Arguments, StringComparer.Ordinal));

    /// <summary>Whether a file bound to <paramref name="now"/> shows what it did as <paramref name="was"/>, wherever in it, to the builds it did.</summary>
    private static bool ShowsAlike(FileExtract was, FileExtract? now)
        => was.Surface is { } before && now?.Surface is { } after && before.Builds.SequenceEqual(after.Builds, StringComparer.Ordinal)
            && before.Rows.Select(row => (row.Key, row.Digest)).SequenceEqual(after.Rows.Select(row => (row.Key, row.Digest)));

    /// <summary>Whether what a file showed as it was last bound is not told: its extract says nothing of it, though no mark says that no build bound it.</summary>
    private static bool IsUntold(FileExtract was) => was.Surface is null && !was.Dynamic.Any(mark => mark.Kind == CodeGraphResolverMarks.Unbound);

    /// <summary>The builds that compile the file at <paramref name="path"/>, as its surface names them (<see cref="ExtractSurface.Builds"/>).</summary>
    private static IReadOnlyList<string> BuildsOf(string path, Held state, IReadOnlyDictionary<string, List<CSharpPlanned>> builds, string root)
    {
        var those = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var project in state.ProjectsOf.GetValueOrDefault(path) ?? [])
        {
            foreach (var build in Work.Each(builds.GetValueOrDefault(project) ?? []).Where(build => build.Compiles && state.SourcesOf(build, root).Contains(path)))
            {
                those.Add(ExtractSurface.Build(state.ProjectAt[project], build.TargetFramework));
            }
        }

        return [.. those];
    }

    /// <summary>
    /// Adds to what <paramref name="binding"/> binds each file one that moved may bind otherwise (<see cref="CSharpReach"/>), of
    /// the projects that compile one and of each that references one of those, at any remove, with what the own code of each
    /// of them reaches: none where nothing a file that moved shows is another - a change inside a body -, so no project but its
    /// own is compiled. Where one that moved is compiled by another compiler than this, whose reading of it is not at hand, those that moved alone, until their binding says what they
    /// show (<see cref="Binding.ToldByBinding"/>): then every file of those projects where that is another, as where one shows what any code may bind by. False where a project of those is not
    /// <paramref name="planned"/>.
    /// </summary>
    private static bool Reach(Held state, Binding binding, IReadOnlyDictionary<string, List<CSharpPlanned>> builds, string root, CSharpCompiling compiling, Func<string, bool> planned, Func<string, FileExtract?> known, CancellationToken cancellationToken)
    {
        CSharpSourced? sourced = null;

        if (binding.Moved.Count == 0)
        {
            return true;
        }

        // The projects that compile a file that moved, now, and each that did.
        var owners = new HashSet<string>(state.Paths);
        var those = new HashSet<string>(state.Paths);

        foreach (var (path, was, _) in binding.Moved)
        {
            Work.Step();
            owners.UnionWith(state.ProjectsOf.GetValueOrDefault(path) ?? []);
            those.UnionWith((was?.Surface?.Builds ?? []).Select(build => Full(root, ExtractSurface.ProjectOf(build))).Where(state.ProjectAt.ContainsKey));
        }

        those.UnionWith(owners);
        var seeing = Closure(those, full => state.KeyedBy.GetValueOrDefault(full) ?? []);
        var files = seeing.SelectMany(full => state.FilesOf.GetValueOrDefault(full) ?? []).Where(state.Repository.Contains).ToHashSet(StringComparer.Ordinal);

        if (files.IsSubsetOf(binding.Files) && seeing.IsSubsetOf(binding.Projects))
        {
            return true;
        }

        if (!seeing.All(planned))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var elsewhere = compiling.Elsewhere(seeing).SelectMany(share => share.Projects).ToHashSet(state.Paths);
        var surfaces = new Dictionary<SyntaxTree, CSharpSurface>();
        HashSet<string>? asked = null;

        if (owners.Overlaps(elsewhere))
        {
            // Those files alone are bound first: what they show is theirs once their compiler read them.
            if (binding.ToldByBinding is null && binding.Moved.All(file => file is { Was: not null, Untold: false }))
            {
                binding.ToldByBinding = true;
                return true;
            }
        }
        else
        {
            var compiled = compiling.Compile(owners).Where(build => owners.Contains(build.Project)).ToList();
            sourced = new CSharpSourced(compiled, root, state.Repository, state.Paths);
            var shown = new Dictionary<string, List<CSharpSurface>>(StringComparer.Ordinal);
            var moved = binding.Moved.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
            var attributes = new CSharpAttributeClasses();

            // What a file that moved shows is read with what it means to the compiler, as its last bind read it: each other's names alone are asked for.
            foreach (var compilation in compiled.Select(build => build.Compilation).OfType<CSharpCompilation>())
            {
                foreach (var tree in compilation.SyntaxTrees)
                {
                    Work.Step();

                    if (PathOf(tree) is { } path && moved.Contains(path))
                    {
                        (shown.TryGetValue(path, out var held) ? held : shown[path] = []).Add(surfaces[tree] = new CSharpSurface(((CSharpSyntaxTree)tree).GetCompilationUnitRoot(cancellationToken), new CSharpMeaning(compilation.GetSemanticModel(tree), attributes), sourced.KeysOf(tree)));
                    }
                }
            }

            var reach = new CSharpReach(binding.Moved.Select(file => new CSharpReach.Moved(file.Path, file.Was, file.Untold, shown.GetValueOrDefault(file.Path) ?? [], BuildsOf(file.Path, state, builds, root))));

            if (reach.Alone(compiled, PathOf))
            {
                return true;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var every = compiling.Compile(seeing).Where(build => seeing.Contains(build.Project)).ToList();
            sourced = new CSharpSourced(every, root, state.Repository, state.Paths);
            List<SyntaxTree> trees = [.. every.SelectMany(build => build.Compilation?.SyntaxTrees ?? [])];

            // The choice asks each file every name it writes, so each is read whole here, side by side.
            foreach (var (tree, surface) in SideBySide.Each([.. Work.Each(trees.Distinct()).Where(tree => !surfaces.ContainsKey(tree))], tree => (tree, CSharpSurface.ReadWhole(((CSharpSyntaxTree)tree).GetCompilationUnitRoot(cancellationToken))), cancellationToken))
            {
                surfaces[tree] = surface;
            }

            var seen = trees.Select(tree => new CSharpReach.Seen(PathOf(tree), surfaces[tree])).ToList();

            // What the compiler of a build reads of the change: its own sources, and what is declared by each compilation it is given, never what one of those is given itself.
            var showing = every.Where(build => those.Contains(build.Project)).ToList();
            var shows = showing.Select(build => (Compilation?)build.Compilation).ToHashSet();
            var meeting = shows.Contains(null) ? files
                : every.Where(build => build.Compilation is { } one && (shows.Contains(one) || one.References.OfType<CompilationReference>().Any(given => shows.Contains(given.Compilation))))
                    .SelectMany(build => build.Compilation!.SyntaxTrees).Select(PathOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
            asked = reach.Files(every, seen, files, meeting, known, PathOf, cancellationToken, binding.Saying);
        }

        binding.Files.UnionWith(asked is null ? files : asked.Where(files.Contains));
        binding.Files.UnionWith(elsewhere.SelectMany(full => state.FilesOf.GetValueOrDefault(full) ?? []).Where(state.Repository.Contains));
        binding.Projects.UnionWith(seeing);
        return true;

        string? PathOf(SyntaxTree tree) => sourced!.PathOf(tree);
    }

    /// <summary>
    /// Binds each file of <paramref name="binding"/> and each what moved may bind otherwise (<see cref="Reach"/>), by every
    /// project that compiles it, with what the own code of each of those projects reaches by its project file
    /// (<see cref="FileExtract.Built"/>, read of each file it compiles that the graph keeps out); each other file they compile
    /// is known by the bound extract <paramref name="known"/> gives of it, and bound too where it gives none; what it gives back
    /// (<see cref="Given"/>). One bound to the very thing it was bound to keeps the extract the graph holds. A project none of
    /// whose builds was compiled - a source of it gone since it was planned - is read of no file, and each file bound that no
    /// build read is bound to nothing with why, its project's, its text as <paramref name="textOf"/> gives it, tagged by that
    /// why so it is bound again as its project compiles again. A project another compiler compiles is bound whole. Null where
    /// a project bound again is not <paramref name="planned"/>: every project is bound. Each file is given to <paramref name="take"/>
    /// as it is bound, where given, and none of its extract is held after (<see cref="CodeGraphResolveRequest.Take"/>) - but where what the
    /// bind shows of a file may have it begun again, and of a file another compiler's share compiles too, whose two readings are joined at its end.
    /// </summary>
    private static IReadOnlyDictionary<string, CodeGraphBoundFile>? BoundAgain(Held state, Binding binding, IReadOnlyDictionary<string, List<CSharpPlanned>> plans, IReadOnlySet<string>? changed, string root, CSharpCompiling compiling, Func<string, bool> planned, Func<string, FileExtract?> known, Func<string, string?> textOf, CancellationToken cancellationToken, Func<string, CodeGraphBoundFile, CodeGraphBoundFile>? take = null)
    {
        if (!Reach(state, binding, plans, root, compiling, planned, known, cancellationToken))
        {
            return null;
        }

        var (tags, answer, kept, files) = (binding.Tags, binding.Answer, binding.Kept, binding.Files);

        if (files.Count == 0 && binding.Projects.Count == 0)
        {
            return Given(answer, kept, changed, known);
        }

        // Each project that compiles a file bound is compiled, and each other file of it known, or bound with it: each file
        // and each project gone through once.
        var again = new HashSet<string>(state.Paths);
        var given = new HashSet<string>(StringComparer.Ordinal);
        var open = new Queue<string>(binding.Projects.Concat(files.SelectMany(path => state.ProjectsOf.GetValueOrDefault(path) ?? [])));

        while (open.TryDequeue(out var full))
        {
            Work.Step();

            if (!again.Add(full))
            {
                continue;
            }

            if (!planned(full))
            {
                return null;
            }

            var whole = compiling.Elsewhere(new HashSet<string>([full], state.Paths)).Count > 0;

            foreach (var path in Work.Each(state.FilesOf.GetValueOrDefault(full) ?? []).Where(path => state.Repository.Contains(path) && !files.Contains(path)))
            {
                if (!whole && (kept.ContainsKey(path) || binding.Standing(path) || known(path) is { Bound: true }))
                {
                    given.Add(path);
                    continue;
                }

                files.Add(path);
                given.Remove(path);

                foreach (var other in state.ProjectsOf[path])
                {
                    open.Enqueue(other);
                }
            }
        }

        // Only the projects bound again are compiled, with what they reference: no other project's sources are read, and a
        // project compiled for the metadata a project's generators were given is not compiled again. The declarations of each
        // file of a project compiled that is not bound again are found by the extract the graph holds of it.
        cancellationToken.ThrowIfCancellationRequested();
        var compiled = compiling.Compile(again);

        foreach (var project in compiled.Select(each => each.Project).Distinct(state.Paths).Where(project => !again.Contains(project)))
        {
            foreach (var path in state.FilesOf.GetValueOrDefault(project) ?? [])
            {
                Work.Step();

                if (!files.Contains(path))
                {
                    given.Add(path);
                }
            }
        }

        // Each build of each project bound again, by the project's full path, as the compiler that compiles it says it compiled
        // it - here, or another SDK's (CompilerBound.Builds).
        var taken = new ConcurrentDictionary<string, CodeGraphBoundFile?>(StringComparer.Ordinal);
        var shared = take is null || binding.ToldByBinding == true ? null
            : compiling.Elsewhere(again).SelectMany(share => share.Projects).SelectMany(full => state.FilesOf.GetValueOrDefault(full) ?? []).ToHashSet(StringComparer.Ordinal);
        var bound = BoundBy(compiling, compiled, root, state, again, files, new CompilerKnown(given, known), cancellationToken, shared is null ? null : Taken);
        var builds = bound.Builds;

        if (binding.ToldByBinding == true && !binding.Moved.All(file => ShowsAlike(file.Was!, bound.Files.GetValueOrDefault(file.Path))))
        {
            binding.ToldByBinding = false;
            return BoundAgain(state, binding, plans, changed, root, compiling, planned, known, textOf, cancellationToken, take);
        }

        foreach (var full in again)
        {
            Work.Step();

            // A file-based app's own code is said with its file, below.
            if (!CSharpApps.Is(full) && tags.TryGetValue(state.ProjectAt[full], out var tag))
            {
                Take(state.ProjectAt[full], new FileExtract([]) { Built = BuiltOf(full) }, tag);
            }
        }

        foreach (var (path, extract) in bound.Files)
        {
            Work.Step();

            if (tags.TryGetValue(path, out var tag))
            {
                Take(path, IsApp(path) && textOf(path) is { } text ? CSharpApps.Projected(extract, path, CodeText.Of(text)).WithDigests(CodeText.Of(text)) with { Built = BuiltOf(Full(root, path)) } : extract, tag);
            }
        }

        foreach (var (path, file) in taken)
        {
            Work.Step();

            if (file is not null)
            {
                answer[path] = file;
                kept.Remove(path);
            }
        }

        // Each file of the repository's to be bound that no build read - its project's builds none compiled - bound to nothing
        // with why, each once.
        foreach (var path in files)
        {
            Work.Step();

            if (state.Repository.Contains(path) && !bound.Files.ContainsKey(path) && !taken.ContainsKey(path) && UnreadWhy(path) is { } why)
            {
                answer[path] = new CodeGraphBoundFile(CSharpBinder.UnboundOf(new CodeFileInput(path, CodeText.Of(textOf(path) ?? string.Empty)), why), UnboundTag(why, lacking: false));
                kept.Remove(path);
            }
        }

        return Given(answer, kept, changed, known);

        // What the own code of the project at full, bound again, reaches, and which projects its builds reference.
        ExtractBuilt BuiltOf(string full)
        {
            // One none of whose builds compiled - a source gone since it was planned - is read of no file: each it keeps out
            // is in doubt by the names it says, and what the binder says of it is why.
            var read = builds.GetValueOrDefault(full)?.Any(build => build.Compiles) == true;
            var apart = Work.Each(read ? state.FilesOf.GetValueOrDefault(full) ?? [] : []).Where(path => !state.Repository.Contains(path));
            var project = state.ProjectAt[full];
            return (bound.Projects.GetValueOrDefault(full) is { } own ? own with { Files = ExtractBuilt.InOrder(apart) } : new ExtractBuilt(CSharpExtractor.Name, [], [])) with
            {
                References = ReferencesOf(state.Records[project].Read, state.ProjectAt),
                Elsewhere = ElsewhereOf(state.Records[project].Read, state.ProjectAt, one => CSharpBinder.PathOf(root, one, state.Paths)),
                Lack = state.LackOf(project),
            };
        }

        // What was bound at path, tagged by what it holds: what the graph holds of it where that is the same.
        void Take(string path, FileExtract extract, string tag)
        {
            if (Made(path, extract, tag) is { } file)
            {
                answer[path] = file;
                kept.Remove(path);
            }
        }

        // What was bound at path, tagged so; none where the graph holds that very thing of it.
        CodeGraphBoundFile? Made(string path, FileExtract extract, string tag)
        {
            var made = tag.Length == 0 ? tag : TagOf(tag, extract);
            return made.Length > 0 && kept.GetValueOrDefault(path) == made ? null : new CodeGraphBoundFile(extract, made);
        }

        // Whether the file at path is a file-based app, whose project is said with it once every build is read.
        bool IsApp(string path) => CSharpApps.Is(path) && state.ProjectAt.ContainsKey(Full(root, path));

        // Whether the file at path, bound while others are bound still, was taken: what is kept and what each is tagged with is read alone until the bind ends.
        bool Taken(string path, FileExtract extract)
        {
            if (shared!.Contains(path) || IsApp(path) || !tags.TryGetValue(path, out var tag))
            {
                return false;
            }

            taken[path] = Made(path, extract, tag) is { } file ? take!(path, file) : null;
            return true;
        }

        // Why the file at path no build read, of each project bound again that compiles it and says why it compiled it not; null
        // where none says.
        string? UnreadWhy(string path)
        {
            var whys = Work.Each(state.ProjectsOf.GetValueOrDefault(path) ?? [])
                .Where(again.Contains)
                .Select(full => builds.TryGetValue(full, out var its) ? UncompiledOf(state.ProjectAt[full], its) : null)
                .OfType<string>()
                .ToList();

            return whys.Count == 0 ? null : ReportText.Apart(whys);
        }
    }

    /// <summary>
    /// The bound extract of each of <paramref name="files"/> the projects <paramref name="again"/> compile, and what each one's own code reaches: bound by the tree's own compiler, and by
    /// each other compiler's share a project of them is compiled by (<see cref="CSharpShare"/>) - every share reads its files,
    /// and adds what they declare, before any binds a reference, so a reference across two compilers is to the node of what
    /// it names. A file projects of two compilers compile is the two readings joined (<see cref="FileExtract.Joined"/>); a
    /// project is compiled by one. A file <paramref name="taken"/> takes as the tree's own compiler bound it is not among them.
    /// </summary>
    private static CompilerBound BoundBy(CSharpCompiling compiling, IReadOnlyList<CSharpCompiled> compiled, string root, Held state, HashSet<string> again, IReadOnlySet<string> files, CompilerKnown given, CancellationToken cancellationToken, Func<string, FileExtract, bool>? taken)
    {
        var declared = new CompilerIds(CSharpIds.AssemblyOf);
        var shares = compiling.Elsewhere(again);
        var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);
        var built = new Dictionary<string, ExtractBuilt>(state.Paths);
        var builds = new Dictionary<string, IReadOnlyList<CompilerBuild>>(state.Paths);

        Take(CSharpBinder.Bind(compiled, root, state.Repository, state.Assemblies, compiling.Own(again), given, declared, () => Next(0), files, cancellationToken, taken: taken));
        return new CompilerBound(bound, built, builds);

        // The share at that place reads its files, then has the one after it read its own, before it binds.
        void Next(int at)
        {
            if (at < shares.Count)
            {
                var (folder, projects) = shares[at];
                Take(compiling.Share(folder).Bind(new CompilerBinding(root, state.Repository, state.Assemblies.Table, projects, declared, () => Next(at + 1)) { Stop = cancellationToken }));
            }
        }

        void Take(CompilerBound made)
        {
            foreach (var (path, extract) in made.Files)
            {
                Work.Step();
                bound[path] = bound.TryGetValue(path, out var other) ? other.Joined(extract, new int?[extract.References.Count]) : extract;
            }

            foreach (var (project, own) in made.Projects)
            {
                Work.Step();
                built[project] = own;
            }

            foreach (var (project, its) in made.Builds)
            {
                Work.Step();
                builds[project] = its;
            }
        }
    }

    /// <summary>
    /// What a bind gives back: <paramref name="answer"/>, what it bound, with each file and project <paramref name="kept"/> as the
    /// graph holds it that <paramref name="changed"/> names - every one where no change is told -, its extract as
    /// <paramref name="known"/> gives it. The extract of no other one kept is read.
    /// </summary>
    private static IReadOnlyDictionary<string, CodeGraphBoundFile> Given(Dictionary<string, CodeGraphBoundFile> answer, Dictionary<string, string> kept, IReadOnlySet<string>? changed, Func<string, FileExtract?> known)
    {
        foreach (var (path, tag) in kept)
        {
            Work.Step();

            if (changed?.Contains(path) != false && known(path) is { } extract)
            {
                answer[path] = new CodeGraphBoundFile(extract, tag);
            }
        }

        return answer;
    }

    /// <summary>Each of <paramref name="start"/> with each <paramref name="next"/> gives of one, at any remove, each once.</summary>
    private static HashSet<string> Closure(IReadOnlySet<string> start, Func<string, IEnumerable<string>> next)
    {
        var reached = new HashSet<string>(start, start is HashSet<string> set ? set.Comparer : StringComparer.Ordinal);
        var widening = new Queue<string>(start);

        while (widening.TryDequeue(out var at))
        {
            foreach (var other in next(at))
            {
                Work.Step();

                if (reached.Add(other))
                {
                    widening.Enqueue(other);
                }
            }
        }

        return reached;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// C# names a unit by the assembly a build compiles (<see cref="CSharpCompilations.AssemblyOf"/>) - and its project too where
    /// another project builds that name (<see cref="CSharpUnits"/>), told by every build of the records whose command line
    /// reads, as the bind tells them. A file the graph holds an extract of is told by the units its ids are named under
    /// (<see cref="CSharpIds.AssemblyOf(string)"/>) - read alone where what it declares is named under none - and, where it
    /// declares nothing an assembly owns, as a file the last bind never saw: by the builds of each project's record whose
    /// command line compiles it - the evaluation the record keeps - none where none of those compiles; else by each project
    /// whose folder holds it where its build's default globs take it, not below a folder its builds write to
    /// (<see cref="CSharpBuild.OutputFolders"/>) nor below one whose name begins with a dot: the units its record's builds that
    /// compile compile. A project of no record - one the change adds among them - leaves them untold, as no project does where
    /// the tree holds any; where it holds none, and the change adds none, no build compiles C# and every file is read alone.
    /// What each record says of them is read from the tree's index (<see cref="CSharpIndexedUnits"/>) - what the place's last
    /// bind in this process published of it (<see cref="CSharpIndex.Snapshot"/>), never the index a sync under way edits, else
    /// the one on disk, read once, as the first file asks - never a record read nor a command line parsed; a project the index does not hold is of no record. A file of known units sees each of them
    /// and each unit their builds that compile reference, as the records' command lines and what each build writes say
    /// (<see cref="CodeGraphUnits.Sees"/>) - untold where one is of no build that compiles, or references a project of no record.
    /// </remarks>
    public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(changed);

        var builds = new Lazy<BuildUnits>(() =>
        {
            var paths = PathCase.In(fileSystem, tree.Root);
            var of = tree.DigestFor(Bindings);

            var own = PublishedOf(tree.Place, paths, of) ?? (ReadIndex(tree.Place, paths, out _) is { } read && StandsFor(read.Tree, of) ? read.Snapshot : null);
            return own is null && LentIndex(tree, paths, out _) is { } lent && Lender(tree, lent) is { } lender
                ? BuildUnits.Of(paths, lent.Snapshot, lender, held, changed)
                : BuildUnits.Of(paths, own, tree, held, changed);
        });
        return Task.FromResult<Func<string, CodeGraphUnits>>(path => UnitsOf(held(path), path, builds, (project, path) => ClassAt(tree, project, path)));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each project that compiles a file of the version - by its command line, else each whose units the file is told
    /// (<see cref="BuildUnits.ProjectsOf"/>) - is compiled again, with what it references, as the records of the tree's last bind say it
    /// (<see cref="HeldFrom"/>) with the version's texts in place of the tree's (<see cref="CompilerVersion"/>). Each file of the version is bound, and each other
    /// that what one of them shows may bind otherwise than what the tree's file did (<see cref="CodeGraphVersion.Was"/>), in
    /// each project that sees one, as a bind by a change binds them (<see cref="BoundAgain"/>): the rest is bound as the tree
    /// binds it. A file of the version none compiles is read bound to nothing, with why, as a bind reads it. A project file the version holds
    /// otherwise is compiled as the tree's says, and what its generators wrote is what that bind left: neither the build
    /// tool nor a generator is run on a version no disk holds - but those of a project that compiles Razor files, whose
    /// components are what they write, run again over copies of the version's texts (<see cref="CSharpRazorVersion"/>). No record is written, and what this process holds of the tree stands.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var (tree, entries, root, place) = (version.Tree, version.Side.Entries, version.Tree.Root, version.Tree.Place);
        var paths = PathCase.In(fileSystem, root);
        var listing = new Listing(root, tree.Entries, paths) { Place = place, Main = tree.Main };

        if (ReadIndex(place, paths, out _) is not { } index)
        {
            throw Unheld("its index does not read");
        }

        if (!StandsFor(index.Tree, tree.DigestFor(Bindings)))
        {
            throw Unheld(index.Tree is null ? "its index stands for no tree, as that bind did not end" : "its index stands for another tree");
        }

        if (Work.Each(listing.Projects).FirstOrDefault(project => index.Entry(project) is null) is { } unindexed)
        {
            throw Unheld($"its index holds nothing of '{unindexed}'");
        }

        if (HeldFrom(tree, listing, index) is not { } state)
        {
            throw Unheld("its index is of projects that stood elsewhere");
        }

        // The projects a file of the version is compiled by, and what each compiles that no command line of it names.
        var units = BuildUnits.Of(paths, index.Snapshot, tree with { TakenOut = version.Texts.Keys.Where(path => !tree.Entries.ContainsKey(path)).ToHashSet(StringComparer.Ordinal) }, version.Was ?? version.Held, new HashSet<string>(StringComparer.Ordinal));
        var added = new Dictionary<string, List<string>>(paths);
        var views = new Dictionary<string, List<string>>(paths);
        var moved = new HashSet<string>(paths);
        var texts = version.Texts.ToDictionary(text => Full(root, text.Key), text => text.Value.Read, paths);

        foreach (var (path, text) in version.Texts)
        {
            Work.Step();

            var (projects, named) = units.ProjectsOf(path);

            foreach (var full in projects.Select(project => Full(root, project)))
            {
                Work.Step();
                moved.Add(full);

                if (!named && text.Read is not null && CSharpRazor.Is(path))
                {
                    (views.TryGetValue(full, out var its) ? its : views[full] = []).Add(Full(root, path));
                }
                else if (!named && text.Read is not null)
                {
                    (added.TryGetValue(full, out var its) ? its : added[full] = []).Add(Full(root, path));
                }
            }
        }

        var reached = Closure(moved, full => state.KeyedBy.GetValueOrDefault(full) ?? []);
        var sharing = Closure(reached, full => (state.FilesOf.GetValueOrDefault(full) ?? []).SelectMany(path => state.ProjectsOf.GetValueOrDefault(path) ?? []));
        var compilations = Compilations(tree, paths, new CompilerVersion(texts, added));
        string? unread = null;
        var starts = sharing.Order(StringComparer.Ordinal).Select(ReadOf).ToList();
        var planned = compilations.Reaching([.. starts.OfType<CSharpProjectRead>()], full => state.ProjectAt.ContainsKey(full) ? ReadOf(full) : null, state.Writers);

        if (unread is not null)
        {
            throw Unheld($"the record of '{unread}' does not read");
        }

        // The Razor files the version's generators write otherwise than the tree's.
        var rewritten = new HashSet<string>(paths);

        // The projects whose generators were run again for the version, by their full paths.
        var run = new HashSet<string>(paths);

        // What the generators of the projects that compile Razor files write of the version, kept while it is bound.
        var made = $"dssharness-version-{Guid.NewGuid():N}";
        var generating = Path.Combine(GraphToolchain.AskedIn(fileSystem), made);

        // Beside it, in the folder its children write, what each run of them writes until it is taken out of there.
        var running = GraphToolchain.WrittenIn(fileSystem).Below(made + "-runs");

        try
        {
            return await BoundOfAsync().ConfigureAwait(false);
        }
        finally
        {
            running.Remove();

            if (fileSystem.StandsAtNameOrUnlooked(generating))
            {
                fileSystem.DeleteDirectory(generating);
            }
        }

        async Task<IReadOnlyDictionary<string, FileExtract>> BoundOfAsync()
        {
            var (compiling, plans) = await PlannedAsync(compilations).ConfigureAwait(false);

            // The files the side's projects compile, among those the side holds.
            var (side, linked) = (new Listing(root, entries, paths) { Place = place, Main = tree.Main }, version.Side.Linked(Bindings));
            state.Link(version.Texts.Keys.ToHashSet(StringComparer.Ordinal), linked);

            foreach (var full in moved.Union(run, paths))
            {
                Work.Step();
                state.Uncompile(state.ProjectAt[full], UncompiledOf(state.Records[state.ProjectAt[full]], plans));
                state.Compile(full, plans[full], side, entries);
            }

            // The Razor files whose own text the version holds as the tree does, and the generator writes otherwise.
            var otherwise = Work.Each(rewritten).Select(full => CSharpBinder.PathOf(root, state.Repository, full, paths)).OfType<string>().Where(path => !version.Texts.ContainsKey(path)).ToList();

            var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

            foreach (var (path, text) in version.Texts.Select(text => (text.Key, text.Value.Read)).Concat(otherwise.Select(path => (path, Text(Path.Combine(root, path))))))
            {
                Work.Step();

                if (text is { } read && linked.Contains(path) && !state.ProjectsOf.ContainsKey(path))
                {
                    var why = UnboundWhy(path, state);
                    bound[path] = CSharpBinder.UnboundOf(new CodeFileInput(path, CodeText.Of(read)), why.Why, why.Lack);
                }
            }

            // Each file of the version is bound, and each that what one of them shows may bind otherwise: none is kept by a tag,
            // which a version no graph holds has none of.
            var binding = new Binding(paths)
            {
                Standing = path => !version.Texts.ContainsKey(path) && tree.Entries.GetValueOrDefault(path)?.Settings?.StartsWith(Tag, StringComparison.Ordinal) == true,
                Saying = version.Saying,
            };

            foreach (var full in sharing)
            {
                foreach (var path in (state.FilesOf.GetValueOrDefault(full) ?? []).Append(state.ProjectAt[full]))
                {
                    Work.Step();
                    binding.Tags[path] = string.Empty;
                }
            }

            // Each project that lacks another thing in the version than in the tree says so, though no file of it is bound.
            foreach (var full in sharing.Where(full => version.Held(state.ProjectAt[full]) is { } own && own.Built?.Lack != state.LackOf(state.ProjectAt[full])))
            {
                Work.Step();
                binding.Projects.Add(full);
            }

            foreach (var path in version.Texts.Keys)
            {
                Work.Step();
                var was = version.Was?.Invoke(path);
                binding.Moved.Add((path, was, version.Was is null || (was is not null && IsUntold(was))));

                if (state.ProjectsOf.ContainsKey(path))
                {
                    binding.Files.Add(path);
                }
            }

            foreach (var path in otherwise)
            {
                Work.Step();
                var was = version.Held(path);
                binding.Moved.Add((path, was, was is null || IsUntold(was)));

                if (state.ProjectsOf.ContainsKey(path))
                {
                    binding.Files.Add(path);
                }
            }

            var made = BoundAgain(state, binding, plans, null, root, compiling, plans.ContainsKey, version.Held, path => version.Texts.TryGetValue(path, out var text) ? text.Read : Text(Path.Combine(root, path)), cancellationToken)
                ?? throw Unheld("it planned no build of a project the version reaches");

            foreach (var (path, file) in made)
            {
                Work.Step();
                bound[path] = file.Extract;
            }

            return bound;
        }

        // The projects' builds as those compilations plan them, each project after those it references.
        async Task<(CSharpCompiling Compiling, Dictionary<string, List<CSharpPlanned>> Plans)> PlannedAsync(CSharpCompilations by)
        {
            var made = by.Compiling(planned, state.Writers);
            var each = new Dictionary<string, List<CSharpPlanned>>(paths);
            var wrote = new HashSet<string>(paths);
            var writing = new CSharpRazorVersion(Asker, fileSystem, paths, texts, generating, running, by.AsGiven, by.Root);

            foreach (var full in made.Order)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var record = await WrittenAsync(state.Records[state.ProjectAt[full]], full).ConfigureAwait(false);
                each[full] = [.. made.Take(new CSharpProjectSources(record.Read, record.Made()))];

                if (sharing.Contains(full))
                {
                    state.Ungenerate(record.Project, UngeneratedOf(record, by.CommandLines(record.Read), listing, views.GetValueOrDefault(full) ?? []));
                }
            }

            return (made, each);

            // The record of the project at full with what its generators write of the version, where a build of it compiles a
            // Razor file, there or in the version: run again where the version holds a file it compiles, or where what a
            // project it references shows of itself is another in the version; else as the tree's bind left them.
            async Task<CSharpProjectRecord> WrittenAsync(CSharpProjectRecord record, string full)
            {
                var those = views.GetValueOrDefault(full) ?? [];

                if (!reached.Contains(full) || (those.Count == 0 && record.Generated.All(run => run.Generated.Razor is null)))
                {
                    return record;
                }

                var lines = by.CommandLines(record.Read);
                var generated = record.Generated.ToList();

                for (var at = 0; at < generated.Count; at++)
                {
                    Work.Step();

                    if (generated[at].From.Length == 0 || (those.Count == 0 && generated[at].Generated.Razor is null))
                    {
                        continue;
                    }

                    var (build, line, given, again) = (record.Read.Builds[at], lines[at], new Dictionary<string, string?>(paths), moved.Contains(full));

                    foreach (var to in made.ReferencesOf(full, build, line))
                    {
                        Work.Step();

                        if (to.Build is { } other)
                        {
                            var place = each[other.Project].IndexOf(other);
                            var kept = state.Records[state.ProjectAt[other.Project]].Emitted.FirstOrDefault(emitted => emitted.Build == place);
                            given[to.Path] = kept?.File;

                            if (reached.Contains(other.Project))
                            {
                                var image = made.Metadata(other, cancellationToken);
                                var digest = image.Bytes is { } bytes ? FileContentHash.Of(bytes) : null;

                                if (digest != kept?.Metadata)
                                {
                                    again = true;
                                    given[to.Path] = digest is null ? null : Path.Combine(generating, "metadata", CSharpProjects.FolderOf(digest), $"{image.Name}.dll");

                                    if (given[to.Path] is { } file && wrote.Add(file))
                                    {
                                        fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
                                        fileSystem.WriteAtomic(file, stream => stream.Write(image.Bytes!), cancellationToken);
                                    }
                                }
                            }
                        }
                        else if (to.Unreferenced.Count > 0 || !fileSystem.IsFileOrUnlooked(to.Path))
                        {
                            given[to.Path] = null;
                        }
                    }

                    if (again)
                    {
                        var before = generated[at].Generated;
                        var now = await writing.OfAsync(record.Read, build, line, [.. those, .. added.GetValueOrDefault(full) ?? []], given, cancellationToken).ConfigureAwait(false);
                        generated[at] = generated[at] with { Generated = now with { Without = before.Without } };
                        rewritten.UnionWith(Differing(before.Razor, now.Razor));
                        run.Add(full);
                    }
                }

                return record with { Generated = generated };
            }

            // The Razor files the generator writes otherwise in one of two runs than in the other, their own text as it may be:
            // a using, a component or a parameter elsewhere moves what it writes of them.
            IEnumerable<string> Differing(IReadOnlyDictionary<string, string>? before, IReadOnlyDictionary<string, string>? now)
            {
                var (then, after) = (Said(before), Said(now));
                return then.Keys.Union(after.Keys, paths).Where(razor => !(then.GetValueOrDefault(razor) ?? []).Order(StringComparer.Ordinal).SequenceEqual((after.GetValueOrDefault(razor) ?? []).Order(StringComparer.Ordinal), StringComparer.Ordinal));
            }

            // What the files of one run say of each Razor file, by its full path.
            Dictionary<string, List<string>> Said(IReadOnlyDictionary<string, string>? run)
                => Work.Each(run ?? new Dictionary<string, string>()).GroupBy(made => made.Value, paths).ToDictionary(razor => razor.Key, razor => razor.Select(made => Text(made.Key) ?? string.Empty).ToList(), paths);
        }

        // What the build tool said of the project at full, as its record holds it; none, told, where its record does not read.
        CSharpProjectRead? ReadOf(string full)
        {
            if (state.Records.Of(state.ProjectAt[full]) is { } record)
            {
                return record.Read;
            }

            unread ??= state.ProjectAt[full];
            return null;
        }
    }

    /// <summary>The failure of a version's bind where what the tree's last bind kept does not hold it (<see cref="VersionUnheld"/>), for <paramref name="why"/>.</summary>
    private static InvalidOperationException Unheld(string why) => new($"{VersionUnheld}: {why}");

    /// <summary>Why a version of a tree's files is bound by nothing where what the tree's last bind kept does not stand for the tree it is a version of, or does not read.</summary>
    internal const string VersionUnheld = "what the last bind of its tree kept of the tree's projects does not read, so no version of its files is bound";

    /// <summary>The whole name of the class the first build of <paramref name="project"/> compiles the Razor file at <paramref name="path"/> into, both by their paths from the root, by its record alone (<see cref="CSharpRazorVersion.TypeOf"/>); null where it has none.</summary>
    private string? ClassAt(CodeGraphTree tree, string project, string path)
        => Stored(tree.Place, project)?.Read is { Builds: [var build, ..] } read
            ? CSharpRazorVersion.TypeOf(fileSystem, read.Project, CSharpCompilations.Parse(build.Arguments, Path.GetDirectoryName(read.Project)!), Full(tree.Root, path))
            : null;

    /// <summary>
    /// The units the file at <paramref name="path"/> is compiled into: those the ids of what <paramref name="held"/>, its
    /// extract in the graph, declares are named under; none where what it declares is named under none, or the bind marked it
    /// bound by no build; else as the records of the tree's last bind say them (<paramref name="builds"/>).
    /// </summary>
    private static CodeGraphUnits UnitsOf(FileExtract? held, string path, Lazy<BuildUnits> builds, Func<string, string, string?> classAt)
    {
        if (held is not null)
        {
            var named = new HashSet<string>(StringComparer.Ordinal);
            var order = new List<string>();

            foreach (var node in held.Nodes)
            {
                Work.Step();

                if (CSharpIds.AssemblyOf(node.Id.Whole()) is { } assembly && named.Add(assembly))
                {
                    order.Add(assembly);
                }
            }

            if (order.Count > 0)
            {
                return builds.Value.Told(order) with { Type = CSharpRazor.Is(path) ? RazorExtractor.ClassOf(held) : null };
            }

            if (held.Nodes.Any(node => node.Kind != CodeNodeKinds.Namespace) || held.Dynamic.Any(mark => mark.Kind == CodeGraphResolverMarks.Unbound))
            {
                return CodeGraphUnits.Alone;
            }
        }

        var units = builds.Value.Of(path);
        return units.Names.Count > 0 && CSharpRazor.Is(path) && builds.Value.ProjectsOf(path).Projects is [var project, ..] ? units with { Type = classAt(project, path) } : units;
    }

    /// <summary>
    /// What the records of a tree's last bind say of the units its files are compiled into (<see cref="UnitsOfAsync(CodeGraphTree, Func{string, FileExtract?}, IReadOnlySet{string}, CancellationToken)"/>):
    /// each file a build's command line compiles, with the unit of each such build that compiles; each project, by its
    /// folder, with the units its builds that compile compile, or that it has no record; each folder its builds write to,
    /// with the projects whose builds write there; and each unit a build that compiles compiles, with the units it sees
    /// (<see cref="Sees"/>). Each unit is named as the bind names it (<see cref="CSharpUnits"/>): its assembly's name, with
    /// its project where another project's build compiles that name too.
    /// </summary>
    private sealed class BuildUnits
    {
        private readonly string _root;
        private readonly Dictionary<string, (Named Units, Named Projects)> _listed;
        private readonly Dictionary<string, List<(string Project, Named Assemblies, bool Recorded)>> _projectsAt;
        private readonly Dictionary<string, List<string>> _writtenAt;
        private readonly Dictionary<string, HashSet<string>?> _sees;

        /// <summary>
        /// The sets of files the tree's projects say they take in, as their files, and those of the tree their evaluation read, say them, as what gives the projects that say they take a file in. None of what a value no text tells names. Told where a file that
        /// went is asked, once.
        /// </summary>
        private Lazy<Func<string, IEnumerable<(string Project, Named Assemblies, bool Recorded)>>> _taking = null!;

        /// <summary>The files the change takes out (<see cref="CodeGraphTree.TakenOut"/>).</summary>
        private IReadOnlySet<string> _takenOut = null!;

        private BuildUnits(string root, Dictionary<string, (Named Units, Named Projects)> listed, Dictionary<string, List<(string Project, Named Assemblies, bool Recorded)>> projectsAt, Dictionary<string, List<string>> writtenAt, Dictionary<string, HashSet<string>?> sees)
        {
            _root = root;
            _listed = listed;
            _projectsAt = projectsAt;
            _writtenAt = writtenAt;
            _sees = sees;
        }

        /// <summary>
        /// What the records kept of <paramref name="tree"/> say, as the tree's index holds its projects (<paramref name="index"/>,
        /// <see cref="CSharpIndexedUnits"/>): of each project of its listing and each <paramref name="changed"/> holds, what its
        /// record says, none where the index holds none - every unit told first, by each build that tells one, so a name two
        /// projects build is named with its project from the first file on.
        /// </summary>
        public static BuildUnits Of(StringComparer paths, IReadOnlyDictionary<string, CSharpIndexedProject>? index, CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed)
        {
            var units = new CSharpUnits(paths);
            var read = new List<(string Project, CSharpIndexedUnits? Row)>();

            // One the change took out compiles nothing of the tree: what was built on it said so by its path, which that changed too.
            foreach (var project in Work.Each(tree.Entries).Where(entry => entry.Value.App is not null || IsProject(entry.Key)).Select(entry => entry.Key)
                .Concat(changed.Where(path => !tree.TakenOut.Contains(path) && IsProject(path))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                Work.Step();

                var row = index?.GetValueOrDefault(project)?.Units;
                read.Add((project, row));

                if (row is null || CSharpBinder.PathOf(tree.Root, row.Full, paths) is not { } path)
                {
                    continue;
                }

                foreach (var build in row.Builds)
                {
                    Work.Step();

                    if (build.Assembly is { } assembly)
                    {
                        units.Add(row.Full, path, assembly);
                    }
                }
            }

            var listed = new Dictionary<string, (Named Units, Named Projects)>(paths);
            var projectsAt = new Dictionary<string, List<(string Project, Named Assemblies, bool Recorded)>>(StringComparer.Ordinal);
            var writtenAt = new Dictionary<string, List<string>>(paths);
            var kept = new List<CSharpIndexedUnits>();

            foreach (var (project, row) in read)
            {
                Work.Step();

                var folder = HoldingOf(project);
                var assemblies = new Named();

                if (row is { Reads: true })
                {
                    kept.Add(row);

                    foreach (var build in row.Builds)
                    {
                        var unit = build.Assembly is { } assembly ? units.Of(assembly, row.Full) : null;

                        if (unit is not null)
                        {
                            assemblies.Add(unit);
                        }

                        foreach (var source in build.Sources)
                        {
                            Work.Step();

                            var those = listed.TryGetValue(source, out var named) ? named : listed[source] = (new Named(), new Named());
                            those.Projects.Add(project);

                            if (unit is not null)
                            {
                                those.Units.Add(unit);
                            }
                        }
                    }
                }

                foreach (var apart in row?.Apart ?? [])
                {
                    Work.Step();
                    (writtenAt.TryGetValue(apart, out var writing) ? writing : writtenAt[apart] = []).Add(project);
                }

                (projectsAt.TryGetValue(folder, out var here) ? here : projectsAt[folder] = []).Add((project, assemblies, row is not null));
            }

            return new BuildUnits(tree.Root, listed, projectsAt, writtenAt, Sees(kept, units, paths))
            {
                _takenOut = tree.TakenOut,
                _taking = new(() => Taking(projectsAt, index, tree, held, paths)),
            };
        }

        /// <summary>
        /// The units each unit a build of <paramref name="kept"/> that compiles compiles sees, as its compiler binds a name: its
        /// own, and of each assembly a command line of it references that a build of a project of the records writes
        /// (<see cref="CSharpWriters.ReferencesOf"/>), the unit that build compiles - one of several projects' builds none, as
        /// its compilation takes it, and one of no project's code outside: what a name its file writes is met in only there is
        /// a doubt, never lost (<see cref="FileExtract.Sees"/>). Untold (null) where a reference is to a project of no record,
        /// whose assembly the records do not say, or to what a build that tells no unit writes (<see cref="CSharpUnits.AssemblyTold"/>:
        /// its command line does not read - its build tool gave why, or its compiler's parser found an error) - never the unit
        /// another project of the name it would give tells. Each unit is named by <paramref name="units"/>; each build's outputs
        /// and references are read once, as the bind that kept each record said them (<see cref="CSharpIndexedBuild"/>).
        /// </summary>
        private static Dictionary<string, HashSet<string>?> Sees(IReadOnlyList<CSharpIndexedUnits> kept, CSharpUnits units, StringComparer paths)
        {
            var recorded = new HashSet<string>(kept.Select(row => row.Full), paths);
            var written = new Dictionary<string, List<(string Project, string? Unit)>>(paths);

            foreach (var row in kept)
            {
                foreach (var build in row.Builds)
                {
                    var unit = build.Assembly is { } named ? units.Of(named, row.Full) : null;

                    foreach (var output in build.Writes)
                    {
                        Work.Step();
                        (written.TryGetValue(output, out var those) ? those : written[output] = []).Add((row.Full, unit));
                    }
                }
            }

            // The units each project's builds compile.
            var compiled = kept.SelectMany(row => row.Builds.Select(build => (Project: row.Full, Unit: build.Assembly is { } named ? units.Of(named, row.Full) : null))).Distinct().ToLookup(made => made.Project, paths);

            var sees = new Dictionary<string, HashSet<string>?>(StringComparer.Ordinal);
            var untold = new HashSet<string>(StringComparer.Ordinal);

            foreach (var row in kept)
            {
                foreach (var build in row.Builds)
                {
                    if (build.Assembly is not { } named)
                    {
                        continue;
                    }

                    var assembly = units.Of(named, row.Full);

                    if (!sees.TryGetValue(assembly, out var seen) || seen is null)
                    {
                        sees[assembly] = seen = new HashSet<string>(StringComparer.Ordinal) { assembly };
                    }

                    foreach (var (path, other) in build.References)
                    {
                        Work.Step();

                        if (!recorded.Contains(other))
                        {
                            untold.Add(assembly);
                            continue;
                        }

                        // One its project's own builds write nowhere there - a copy, or a file whose folder hangs on where a build begins - is of any of them.
                        var to = (written.GetValueOrDefault(path) ?? []).Where(made => paths.Equals(made.Project, other)).ToList();

                        foreach (var (project, of) in to.Count > 0 ? to : compiled[other])
                        {
                            if (of is null)
                            {
                                untold.Add(assembly);
                            }
                            else
                            {
                                seen.Add(of);
                            }
                        }
                    }
                }
            }

            foreach (var assembly in untold)
            {
                sees[assembly] = null;
            }

            return sees;
        }

        private static Func<string, IEnumerable<(string Project, Named Assemblies, bool Recorded)>> Taking(
            Dictionary<string, List<(string Project, Named Assemblies, bool Recorded)>> projectsAt, IReadOnlyDictionary<string, CSharpIndexedProject>? index, CodeGraphTree tree, Func<string, FileExtract?> held, StringComparer paths)
        {
            // The projects each file says what it takes in for: a project's own, and each the last bind saw it import.
            var holders = new List<(string File, (string Project, Named Assemblies, bool Recorded) Holder)>();
            var unread = new List<(string Project, Named Assemblies, bool Recorded)>();

            foreach (var (project, assemblies, recorded) in projectsAt.Values.SelectMany(at => at))
            {
                // One whose record tells no unit was never read, as where its build tool could not be asked: what it compiles is not known.
                var holder = (Project: project, Assemblies: assemblies, Recorded: recorded && assemblies.Names.Count > 0);

                if (!holder.Recorded)
                {
                    unread.Add(holder);
                }

                holders.AddRange((index?.GetValueOrDefault(holder.Project)?.Paths ?? []).Prepend(holder.Project).Distinct(StringComparer.Ordinal).Select(file => (file, holder)));
            }

            var of = holders.ToLookup(one => one.File, one => one.Holder, StringComparer.Ordinal);
            var takers = new CSharpTakers(Work.Each(tree.Entries).Where(entry => entry.Value.Language == MsbuildExtractor.Name || XmlExtractor.IsBuild(entry.Key)).Select(entry => entry.Key), tree.Entries.ContainsKey, held, paths);

            // What one never read imports is not known either: any such file of the tree may be.
            return path => takers.Saying(path).ToList() is var saying ? saying.SelectMany(file => of[file]).Concat(saying.Exists(XmlExtractor.IsBuild) ? unread : []) : [];
        }

        /// <summary>The units <paramref name="units"/> a file is compiled into, with the units it sees (<see cref="SeenBy"/>).</summary>
        public CodeGraphUnits Told(IReadOnlyList<string> units) => CodeGraphUnits.Told(units, SeenBy(units));

        /// <summary>
        /// The units a file compiled into <paramref name="units"/> sees (<see cref="CodeGraphUnits.Sees"/>): those each of them
        /// sees, each once, in order; untold (null) where the records say of one of them none - no build of theirs that
        /// compiles compiles it - or not all.
        /// </summary>
        private IReadOnlyList<string>? SeenBy(IReadOnlyList<string> units)
        {
            var seen = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var unit in units)
            {
                Work.Step();

                if (_sees.GetValueOrDefault(unit) is not { } sees)
                {
                    return null;
                }

                seen.UnionWith(sees);
            }

            return [.. seen];
        }

        /// <summary>
        /// The units the file at <paramref name="path"/> is compiled into: those of the builds whose command line compiles it
        /// that compile - none where none does - else those of each project whose folder holds it where its build's default
        /// globs take it; untold where such a project has no record, or none holds it. One the tree holds no more that no project
        /// holds, nor took in from beside it, is read alone: no build of the tree compiled it. Each folder above the file is looked at
        /// once, with the projects there and the builds that write there: the work is its depth and what those hold.
        /// </summary>
        public CodeGraphUnits Of(string path)
        {
            if (_listed.TryGetValue(Full(_root, path), out var listed))
            {
                return listed.Units.Names.Count == 0 ? CodeGraphUnits.Alone : Told(listed.Units.Names);
            }

            // Where the tree holds no project, and the change adds none, no build compiles C#: every file is read alone, as its
            // bind reads it.
            if (_projectsAt.Count == 0)
            {
                return CodeGraphUnits.Alone;
            }

            var named = new Named();
            var holders = Holders(path);

            foreach (var (project, assemblies, recorded) in holders)
            {
                Work.Step();

                if (!recorded)
                {
                    return CodeGraphUnits.UntoldFor(project == path ? "it is an app of its own, and there is no record of what its build compiles: no sync has read it"
                        : CodeGraphIds.DirectoryOf(project) is var folder && (folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.Ordinal))
                        ? $"the project '{project}' holds it in its folder, and has no record of what its build compiles: no sync has read it"
                        : $"the project '{project}' says it takes it in, and what its build compiles is not known: no sync could read it");
                }

                foreach (var assembly in assemblies.Names)
                {
                    Work.Step();
                    named.Add(assembly);
                }
            }

            return holders.Count == 0 && _takenOut.Contains(path) ? CodeGraphUnits.Alone
                : holders.Count == 0 ? CodeGraphUnits.UntoldFor("no build of a project's record compiles it, and no project holds it in its folder")
                : named.Names.Count == 0 ? CodeGraphUnits.Alone
                : Told(named.Names);
        }

        /// <summary>
        /// The projects that compile the file at <paramref name="path"/>, each by its path from the root, and whether a command line
        /// of theirs names it: those whose builds' command lines compile it, else those whose folder holds it
        /// (<see cref="Holders"/>) - the projects whose units it is told (<see cref="Of(string)"/>).
        /// </summary>
        public (IReadOnlyList<string> Projects, bool Named) ProjectsOf(string path)
            => _listed.TryGetValue(Full(_root, path), out var listed) ? (listed.Projects.Names, true) : ([.. Holders(path).Select(holder => holder.Project)], false);

        /// <summary>
        /// Each project whose folder holds the file at <paramref name="path"/> where its build's default globs take it, the nearest
        /// first - then, of a file taken out, each that says it takes it in from beside it -, with the units its builds compile and whether it has a record.
        /// </summary>
        private List<(string Project, Named Assemblies, bool Recorded)> Holders(string path)
        {
            var holders = new List<(string Project, Named Assemblies, bool Recorded)>();
            var hidden = false;
            var writing = new HashSet<string>(StringComparer.Ordinal);

            // From the file itself, which an app of its own holds (HoldingOf).
            for (var folder = path; ; folder = CodeGraphIds.DirectoryOf(folder))
            {
                Work.Step();

                // A folder a project's builds write to holds none of that project's sources: met below the project's own folder,
                // as each such folder of the tree is that holds what the project could take in (Apart).
                foreach (var project in _writtenAt.GetValueOrDefault(folder) ?? [])
                {
                    Work.Step();
                    writing.Add(project);
                }

                foreach (var holder in _projectsAt.GetValueOrDefault(folder) ?? [])
                {
                    Work.Step();

                    if (!hidden && !writing.Contains(holder.Project))
                    {
                        holders.Add(holder);
                    }
                }

                if (folder.Length == 0)
                {
                    break;
                }

                // A folder whose name begins with a dot is left out of what the default globs of each project above it take.
                hidden |= folder != path && folder[(folder.LastIndexOf('/') + 1)..].StartsWith('.');
            }

            // One taken out may have been taken in from beside a project too, whether or not another's folder held it: by what the projects'
            // files say they take in. One an item the change took out named went with that item, whose change runs its project's tests.
            if (_takenOut.Contains(path))
            {
                holders = [.. holders.Concat(_taking.Value(path).OrderBy(holder => holder.Project, StringComparer.Ordinal)).DistinctBy(holder => holder.Project, StringComparer.Ordinal)];
            }

            return holders;
        }

        /// <summary>Names in the order they were first given, each once: each added in a step.</summary>
        private sealed class Named
        {
            private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
            private readonly List<string> _names = [];

            /// <summary>The names, in order.</summary>
            public IReadOnlyList<string> Names => _names;

            /// <summary>Adds <paramref name="name"/> where it is not one of them yet.</summary>
            public void Add(string name)
            {
                if (_seen.Add(name))
                {
                    _names.Add(name);
                }
            }
        }
    }

    /// <summary>
    /// What <paramref name="record"/>, <paramref name="project"/>'s, says of the units its files are compiled into, kept in the
    /// tree's index for a compare's units (<see cref="CSharpIndexedUnits"/>): each build's assembly where it tells a unit
    /// (<see cref="CSharpUnits.AssemblyTold"/>), the files its command line compiles, what it writes and each assembly it
    /// references that one project's build writes, as <paramref name="writers"/> - the bind's - say; and each folder of the
    /// tree its builds write to (<see cref="Apart"/>). Each command line parsed once a sync (<paramref name="compilations"/>).
    /// </summary>
    private static CSharpIndexedUnits UnitsRowOf(string root, string project, CSharpProjectRecord record, CSharpCompilations compilations, CSharpWriters writers)
    {
        var read = record.Read;
        var builds = new List<CSharpIndexedBuild>();

        if (read.Why is null)
        {
            var lines = compilations.CommandLines(read);

            for (var at = 0; at < read.Builds.Count; at++)
            {
                Work.Step();

                var (build, line) = (read.Builds[at], lines[at]);
                builds.Add(new CSharpIndexedBuild(
                    CSharpUnits.AssemblyTold(compilations.Unread(read, at), line, read.Project),
                    [.. line.SourceFiles.Select(source => Path.GetFullPath(source.Path)), .. (record.Generated.ElementAtOrDefault(at)?.Generated.Razor?.Values ?? []).Distinct(writers.Paths)],
                    [.. CSharpWriters.Writes(build, line, writers.Paths)],
                    [.. writers.ReferencesOf(read.Project, build, line).Where(reference => reference.Projects.Count == 1).Select(reference => new CSharpIndexedReference(reference.Path, reference.Projects[0]))]));
            }
        }

        return new CSharpIndexedUnits(read.Project, read.Why is null, builds, [.. Apart(full => CSharpBinder.PathOf(root, full, writers.Paths), writers.Paths, CodeGraphIds.DirectoryOf(project), read).Order(StringComparer.Ordinal)]);
    }

    /// <summary>Whether it holds a state of the tree at <paramref name="place"/> as its last bind left it, for a sync by a change to take on (<see cref="HeldOf"/>).</summary>
    internal bool Holds(string place) => HeldOf(place) is not null;

    /// <summary>What it holds of the tree at <paramref name="place"/> as its last bind left it; null where it holds none.</summary>
    private Held? HeldOf(string place)
    {
        lock (_held)
        {
            return _held.GetValueOrDefault(place);
        }
    }

    /// <summary>Holds nothing of the tree at <paramref name="place"/>: its next bind binds every project.</summary>
    private void Drop(string place)
    {
        lock (_held)
        {
            _held.Remove(place);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// What its last bind left of the place (<see cref="Drop"/>) and published of it (<see cref="_published"/>), and what it
    /// saw of the place's records (<see cref="Seen"/>), all go.
    /// </remarks>
    public void Dropped(string place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        lock (_held)
        {
            _held.Remove(place);
            _published.Remove(place);
        }

        lock (_seen)
        {
            _seen.Remove(place);
        }
    }

    /// <summary>
    /// Each place it holds anything of in memory - a bind's state (<see cref="HeldOf"/>), what a bind published
    /// (<see cref="_published"/>), records seen (<see cref="Seen"/>) - with the projects it saw there, in ordinal order: what
    /// a row holds memory to.
    /// </summary>
    internal IReadOnlyList<(string Place, IReadOnlyList<string> Projects)> Places
    {
        get
        {
            List<string> places;

            lock (_held)
            {
                places = [.. _held.Keys.Union(_published.Keys, StringComparer.Ordinal)];
            }

            lock (_seen)
            {
                return [.. places.Union(_seen.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(place => (place, _seen.TryGetValue(place, out var seen) ? seen.Held : (IReadOnlyList<string>)[]))];
            }
        }
    }

    /// <summary>
    /// Holds <paramref name="state"/> for the next bind of <paramref name="tree"/>'s place, and writes its index
    /// (<see cref="CSharpTreeIndex"/>), standing for <paramref name="tree"/> as it is once it holds <paramref name="answer"/>, what the
    /// bind answers (<see cref="CodeGraphTree.DigestWith"/>): what each of
    /// <paramref name="projects"/> read this sync put in where its inputs were read (<see cref="Listing.Reads"/>), else whether
    /// its record holds a failure, and what the bind left of it (<see cref="CSharpIndexedBind"/>); each input no stamp is held
    /// of, and each that moved (<paramref name="moved"/>), stamped as it stands (<see cref="Stamp"/>) - looked up once a sync
    /// already - but each of <paramref name="keptReads"/> by the read the records left unrecorded were keyed by
    /// (<see cref="Listing.Kept"/>); and the folder each toolset's calls of the machine were asked from. Each project the tree
    /// no longer lists taken out where every project is passed (<paramref name="listed"/>). Written whole where the index was
    /// made anew (<paramref name="anew"/>), else as a line of its journal (<see cref="WriteIndex"/>).
    /// </summary>
    private void Hold(CodeGraphTree tree, IReadOnlyDictionary<string, CodeGraphBoundFile> answer, Held state, CSharpCompilations compilations, IEnumerable<string> projects, IReadOnlyList<string> moved, IReadOnlySet<string> keptReads, bool listed, bool anew)
    {
        var (root, place, index, listing) = (tree.Root, tree.Place, state.Index, state.Listing);

        if (listed)
        {
            var listedProjects = new HashSet<string>(listing.Projects, StringComparer.Ordinal);

            foreach (var project in Work.Each(index.Projects).Where(project => !listedProjects.Contains(project)).ToList())
            {
                index.Remove(project);
            }
        }

        foreach (var project in projects.Distinct(StringComparer.Ordinal))
        {
            Work.Step();

            var record = state.Records[project];
            var full = state.WriterParts[project].Project;
            var units = UnitsRowOf(root, project, record, compilations, state.Writers);
            var bind = new CSharpIndexedBind(state.Keys[full], [.. state.EdgesOf(full)], [.. state.FilesOf.GetValueOrDefault(full) ?? []], state.UncompiledOf(project), state.WriterParts[project], state.AssemblyParts.GetValueOrDefault(project));

            if (listing.Reads.TryGetValue(Full(root, project), out var reads))
            {
                index.Put(new CSharpIndexedProject(project, [.. reads.Paths], [.. reads.Folders], [.. reads.Outside], Failing(record)) { Units = units, Bind = bind });
            }
            else if (index.Entry(project) is { } entry)
            {
                index.Put(entry with { Failing = Failing(record), Units = units, Bind = bind });
            }
        }

        foreach (var input in index.Unstamped.ToList())
        {
            Work.Step();
            index.Stamp(input, Stamp(listing, input, keptReads));
        }

        foreach (var input in moved)
        {
            Work.Step();

            if (index.Readers(input).Count > 0)
            {
                index.Stamp(input, Stamp(listing, input, keptReads));
            }
        }

        foreach (var (toolset, folder) in listing.Toolsets)
        {
            Work.Step();
            index.Toolset(toolset, folder);
        }

        state.Writing = WriteIndex(place, index, tree.DigestWith(Bindings, answer), anew);

        lock (_held)
        {
            _held[place] = state;
            _published[place] = (state.Paths, index.Snapshot, index.Tree);
        }
    }

    /// <summary>
    /// What the last bind of <paramref name="place"/> published of its index's projects (<see cref="_published"/>), where it
    /// compares paths as <paramref name="paths"/> does and its index stands for <paramref name="tree"/> (<see cref="StandsFor"/>);
    /// null otherwise.
    /// </summary>
    private IReadOnlyDictionary<string, CSharpIndexedProject>? PublishedOf(string place, StringComparer paths, string tree)
    {
        lock (_held)
        {
            return _published.TryGetValue(place, out var published) && ReferenceEquals(published.Paths, paths) && StandsFor(published.Tree, tree) ? published.Projects : null;
        }
    }

    /// <summary>
    /// Whether an index of a tree's place - on disk, held or published - that names <paramref name="of"/> as the tree it stands
    /// for (<see cref="CSharpTreeIndex.Tree"/>) stands for <paramref name="tree"/>: the one rule by which what a bind left of
    /// a place is taken for a tree's, by a change, a whole judgement and the units a comparison tells alike. One that stands
    /// for no tree - a bind stopped or failed after it wrote it - stands for none; one another bind of another tree left -
    /// one that stopped before the graph's manifest named that tree, the change then put back - is that tree's, never this one's.
    /// </summary>
    private static bool StandsFor(string? of, string? tree) => of is not null && string.Equals(of, tree, StringComparison.Ordinal);

    /// <summary>
    /// Writes <paramref name="index"/>, the index of the tree at <paramref name="place"/>, standing for the tree whose digest is
    /// <paramref name="tree"/> (<see cref="CSharpTreeIndex.Tree"/>) - for none where it is null, as a bind writes it before it
    /// writes a project's record or what its generators wrote, so a bind that stops before it holds the tree leaves nothing a
    /// sync by a change takes on: whole where it was made anew (<paramref name="anew"/>), else as a line of its journal - an
    /// index taken on by a judgement whose reading of it its bind found still the last on disk under the place's hold
    /// (<see cref="BindAsync"/>), so the one this process left or read: a line asked over another's is a defect, refused with
    /// nothing written (<see cref="OrchestrationStore.WriteGraphResolvedJournaled{TRecord, TLine}"/>), never written whole in
    /// silence; and answers the writing it left.
    /// </summary>
    private OrchestrationStore.JournaledWriting WriteIndex(string place, CSharpIndex index, string? tree, bool anew)
    {
        index.Tree = tree;
        fileSystem.CreateDirectory(place);
        return store.WriteGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(IndexFile(place), IndexJournal(place), CSharpTreeIndex.What, index.Size, anew ? null : index.Line, journal => index.Record(journal) with { BoundWith = _boundWith });
    }

    /// <summary>
    /// What a bind of <paramref name="tree"/> by its change takes on of <paramref name="index"/>, the tree's index on disk that
    /// stands for the entries the change is of, as the process that bound the tree held it: <paramref name="listing"/>, the
    /// listing of those entries taken on by the change; the table of which project writes which file and the repository's
    /// assemblies made of what each project gave them (<see cref="CSharpIndexedBind"/>), digested for the keys a bind makes
    /// (<see cref="Held.AssembliesKey"/>); each project's key, the projects its
    /// key holds, the files it compiles and why a file below it no build compiles is not bound; and the files the graph links -
    /// a step each thing the index holds, and no record read: each is read as it is asked of (<see cref="HeldRecords"/>). Every
    /// table is made in the listing's order of the projects, as a whole bind makes it. Null where a project the index holds
    /// is not where the tree's root puts it (a tree moved since): the tree is judged whole.
    /// </summary>
    private Held? HeldFrom(CodeGraphTree tree, Listing listing, CSharpIndex index)
    {
        var paths = listing.Paths;
        var binds = Work.Each(listing.Projects).Select(project => (Project: project, index.Entry(project)!.Bind)).ToList();

        if (binds.Any(each => !paths.Equals(each.Bind.Writes.Project, Full(tree.Root, each.Project))))
        {
            return null;
        }

        var writers = CSharpWriters.FromParts(binds.Select(each => each.Bind.Writes), paths);
        var assemblies = CSharpAssemblies.FromParts(binds.Select(each => each.Bind.Assemblies).OfType<CSharpAssembliesPart>(), writers);
        var state = new Held(paths, listing, new HeldRecords(project => Stored(tree.Place, project)), writers, assemblies, new HashSet<string>(tree.Linked(Bindings), paths), index);

        foreach (var (project, bind) in binds)
        {
            Work.Step();

            var full = bind.Writes.Project;
            state.ProjectAt[full] = project;
            state.WriterParts[project] = bind.Writes;
            state.AssemblyParts[project] = bind.Assemblies;
            state.Key(full, bind.Key, new SortedSet<string>(bind.Edges, StringComparer.Ordinal));
            state.Uncompile(project, bind.Uncompiled);
            state.Files(full, bind.Files);
        }

        return state;
    }

    /// <summary>
    /// The tree's index kept under <paramref name="place"/> as one judgement reads it (<see cref="ReadIndex"/>): read where it is
    /// first asked, and only then - once a judgement, however many of its parts ask it, so one that does not read is told once -
    /// with what the read went by (<see cref="IndexOnDisk"/>).
    /// </summary>
    private Lazy<IndexOnDisk> OnDisk(string place, StringComparer paths) => new(() => new IndexOnDisk(ReadIndex(place, paths, out var read), read), LazyThreadSafetyMode.None);

    /// <summary>The tree's index on disk as one judgement read it, null where none of this build's revision reads; and what the read went by (<see cref="OrchestrationStore.JournaledRead"/>).</summary>
    /// <param name="Index">The index; null where none of this build's revision reads.</param>
    /// <param name="Read">What the read went by, whatever revision it read.</param>
    private sealed record IndexOnDisk(CSharpIndex? Index, OrchestrationStore.JournaledRead Read);

    /// <summary>
    /// The tree's index kept under <paramref name="place"/>, where one of this build's revision reads that was bound with what
    /// this resolver binds with (<see cref="CSharpTreeIndex.BoundWith"/>); null otherwise. What the read went by is answered
    /// (<paramref name="read"/>).
    /// </summary>
    private CSharpIndex? ReadIndex(string place, StringComparer paths, out OrchestrationStore.JournaledRead read)
        => store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(IndexFile(place), IndexJournal(place), CSharpTreeIndex.What, out read) is { Revision: Revision } index
            && Equals(index.BoundWith, _boundWith)
            ? CSharpIndex.Of(index, paths)
            : null;

    /// <summary>The tree's index under <paramref name="place"/>.</summary>
    internal static string IndexFile(string place) => Path.Combine(place, "index.json");

    /// <summary>The journal of the tree's index under <paramref name="place"/>.</summary>
    internal static string IndexJournal(string place) => Path.Combine(place, "index.journal.jsonl");

    /// <summary>The kind of an input outside the tree a project reads: an assembly, by its id (<see cref="Listing.IdOf"/>).</summary>
    private const string AssemblyInput = "assembly";

    /// <summary>The kind of an input outside the tree a project reads: a file, by its content's id (<see cref="Listing.IdOf"/>).</summary>
    private const string ContentInput = "content";

    /// <summary>The kind of an input outside the tree a project reads: what is at a path (<see cref="Listing.ProbeOf"/>).</summary>
    private const string ProbeInput = "probe";

    /// <summary>The kind of an input outside the tree a project reads: what the machine answers of a call, by the toolset (<see cref="Listing.MachineOf"/>).</summary>
    private const string MachineInput = "machine";

    /// <summary>The kind of an input outside the tree a project reads: a variable of the build tool's environment (<see cref="Listing.VariableOf"/>).</summary>
    private const string VariableInput = "variable";

    /// <summary>The kind of an input outside the tree a project reads: the looks for a global.json from a project's folder, the host's and the build tool's SDK resolver's (<see cref="GlobalJsonsOf"/>).</summary>
    private const string GlobalJsonInput = "global.json";

    /// <summary>The kind of an input outside the tree a project reads: what the SDK reads under a dotnet root and a global.json (<see cref="SdkOf"/>).</summary>
    private const string SdkInput = "sdk";

    /// <summary>The kind of an input outside the tree a project reads: what the build tool's response files give a project (<see cref="Responded(Listing, string)"/>).</summary>
    private const string RespondedInput = "response";

    /// <summary>The kind of an input outside the tree a project reads: a toolset's names kept by their id (<see cref="SharedOf"/>).</summary>
    private const string SharedInput = "toolset";

    /// <summary>The input outside the tree of <paramref name="kind"/> named by <paramref name="of"/>.</summary>
    private static string Input(string kind, string of) => $"{kind}\0{of}";

    /// <summary><paramref name="text"/> before its first nul and after it; all of it before, and nothing after, where it holds none.</summary>
    private static (string Before, string After) Halves(string text)
        => text.IndexOf('\0', StringComparison.Ordinal) is var at and >= 0 ? (text[..at], text[(at + 1)..]) : (text, string.Empty);

    /// <summary>
    /// The stamp of the input outside the tree <paramref name="input"/> as it stands (<see cref="CSharpTreeIndex"/>): what the
    /// owner of its read answers of it - each read once a sync through the listing, however many projects read it - so one
    /// whose stamp moved reaches each project that reads it, and one that did not reaches none. A file's content among
    /// <paramref name="keptReads"/> - a restore's output read again and found moved, which a record left unrecorded was keyed
    /// by as the judgement read it - is stamped by that read (<see cref="Listing.Kept"/>), so the next sync finds it moved:
    /// always that read, for what the bind found moved it read again, and one the bind never read again is a fault of its
    /// caller, refused rather than stamped by the read again, which would leave the record's move unfound.
    /// </summary>
    /// <param name="listing">What this sync read of the tree and outside it.</param>
    /// <param name="input">The input, by its kind and what it is of.</param>
    /// <param name="keptReads">The restore's outputs to stamp by the read kept of them; empty where none is.</param>
    /// <exception cref="InvalidOperationException">A file of <paramref name="keptReads"/> was never read again.</exception>
    private string Stamp(Listing listing, string input, IReadOnlySet<string> keptReads)
    {
        var (kind, of) = Halves(input);

        return kind switch
        {
            AssemblyInput => Said(listing.IdOf(fileSystem, of, assembly: true)),
            ContentInput => Said(keptReads.Contains(of)
                ? listing.Kept(of) ?? throw new InvalidOperationException($"'{of}' is to be stamped by the read it was kept with, but the bind never read it again")
                : listing.IdOf(fileSystem, of, assembly: false)),
            ProbeInput => Said(listing.ProbeOf(fileSystem, of, registry)),
            MachineInput => Halves(of) is var (toolset, probed) && listing.Machine.GetValueOrDefault((toolset, probed)) is var (state, why) ? $"{state}\0{why}" : string.Empty,
            VariableInput => CSharpFunctions.ValueOf(of, listing.Variables ??= Asker.Variables()),
            GlobalJsonInput => GlobalJsonsOf(listing, of) is var (found, line, unfound) ? $"{string.Join('\0', found)}\0{line}\0{unfound}" : string.Empty,
            SdkInput => Halves(of) is var (dotnet, global) && SdkOf(listing, dotnet, global.Length == 0 ? null : global) is var (sdk, untold) ? $"{sdk}\0{untold}" : string.Empty,
            RespondedInput => Responded(listing, of),
            SharedInput => SharedOf(listing, of) is { } names ? string.Join('\0', names) : "\0none",
            _ => $"\0{input}",
        };

        static string Said((string? Value, string? Unread) read) => $"{read.Value}\0{read.Unread}";
    }

    /// <summary>Whether <paramref name="record"/> holds a failure - its reading, a framework's of it, its preparation, a generator run, a listing never kept - so its project is asked again at each sync.</summary>
    private static bool Failing(CSharpProjectRecord record)
        => record.Read.Why is not null
            || record.Read.Builds.Any(build => build.Why is not null || build.ItemTypes is { Key: null })
            || record.Prepared?.Doubt is not null
            || record.Generated.Any(made => made.Generated.Why is not null);

    /// <summary>What a project's build writes or copies, of what it gives the one table of it (<paramref name="part"/>, <see cref="CSharpWriters.Key"/>): one that moves moves what other projects read.</summary>
    private static string WriterPart(CSharpWritersPart part, StringComparer paths)
        => CSharpWriters.FromParts([part], paths).Key;

    /// <summary>
    /// What a project's builds give the repository's assemblies (<paramref name="part"/>): the name of each it compiles, which its
    /// declarations are named under, with its project where another builds that name too. Told of the part itself: what the units of
    /// one project alone are made of (<see cref="CSharpUnits.Lines"/>) says no name, as none is another's.
    /// </summary>
    private static string AssemblyPart(CSharpAssembliesPart? part)
        => string.Join('\0', (part?.Units ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>
    /// Why the files below <paramref name="record"/>'s project that no build compiles are not bound (<see cref="UnboundWhy"/>):
    /// where none of its builds compiles, that it is not compiled, with what the first said; where another does, that none
    /// that compiles compiles the file and each that does not with why; null where each compiles. Every record is planned -
    /// its reading holds a build or says why it holds none (<see cref="CSharpProjectRecord.Problem"/>) - and a build that does
    /// not compile says why (<see cref="CSharpCompilations.Plan"/>); <paramref name="builds"/> are the planned builds by their
    /// project's full path.
    /// </summary>
    private static string? UncompiledOf(CSharpProjectRecord record, IReadOnlyDictionary<string, List<CSharpPlanned>> builds)
        => UncompiledOf(record.Project, [.. builds[record.Read.Project].Select(build => new CompilerBuild(build.TargetFramework, build.Why, build.Compiles))]);

    /// <summary>
    /// Why a file of <paramref name="project"/>, by its path from the root, that no build of it compiles is not bound, by
    /// <paramref name="its"/> builds - as planned, or as compiled: where none compiles, that it is not compiled, with what the
    /// first said; where another does, that none that compiles compiles the file and each that does not with why; null where
    /// each compiles. The one wording of it, for a build that did not plan and one whose compilation failed after it planned.
    /// </summary>
    private static string? UncompiledOf(string project, IReadOnlyList<CompilerBuild> its)
    {
        var failed = its.Where(build => !build.Compiles).ToList();

        return failed.Count == 0 ? null
            : failed.Count == its.Count ? $"{NotCompiled(project)}{failed.Select(build => build.Why).OfType<string>().First()}"
            : $"no build of its project '{project}' that compiles compiles it; {ReportText.Apart(failed.Select(build => $"its build for {build.TargetFramework} is not compiled: {build.Why}"))}";
    }

    /// <summary>The projects of the tree <paramref name="read"/>'s builds reference (<see cref="ExtractBuilt.References"/>); null where one of them was not read.</summary>
    /// <param name="read">What its build tool said.</param>
    /// <param name="projectAt">The tree's project at each full path.</param>
    private static IReadOnlyList<string>? ReferencesOf(CSharpProjectRead read, IReadOnlyDictionary<string, string> projectAt)
        => read.Why is not null || read.Builds.Any(build => build.Why is not null) ? null
            : ExtractBuilt.InOrder(read.Builds.SelectMany(build => build.References).Select(reference => reference.Project).OfType<string>().Select(full => projectAt.GetValueOrDefault(Path.GetFullPath(full))).OfType<string>());

    /// <summary>The projects below the tree's root <paramref name="read"/>'s builds reference that are none of its own (<see cref="ExtractBuilt.Elsewhere"/>); null where there is none.</summary>
    /// <param name="read">What its build tool said.</param>
    /// <param name="projectAt">The tree's project at each full path.</param>
    /// <param name="pathOf">The path from the root of a full one; null of one outside it.</param>
    private static IReadOnlyList<string>? ElsewhereOf(CSharpProjectRead read, IReadOnlyDictionary<string, string> projectAt, Func<string, string?> pathOf)
        => ExtractBuilt.InOrder(read.Builds.SelectMany(build => build.References).Select(reference => reference.Project).OfType<string>().Select(Path.GetFullPath).Where(full => !projectAt.ContainsKey(full)).Select(pathOf).OfType<string>()) is { Count: > 0 } elsewhere ? elsewhere : null;

    /// <summary>How the why of a file of <paramref name="project"/> begins where none of its builds compiles - its restore failed, its build tool gives no command line of it, or is not there: the project is bound to nothing whole (<see cref="ExtractLack"/>).</summary>
    private static string NotCompiled(string project) => $"its project '{project}' is not compiled: ";

    /// <summary>The tag of a file bound to nothing with <paramref name="why"/>, with its whole project where it is <paramref name="lacking"/>: moved as either does, never the tag of a key, so the file is bound again as soon as its project compiles it.</summary>
    private static string UnboundTag(string why, bool lacking) => Tag + Digest($"{(lacking ? "lacking" : "unbound")}\n{why}");

    /// <summary>What the inputs of a project read (<see cref="Inputs"/>): the files and folders of the tree, and the inputs outside it.</summary>
    private sealed class ListingReads
    {
        /// <summary>Each file of the tree it looked at, by its path from the root.</summary>
        public SortedSet<string> Paths { get; } = new(StringComparer.Ordinal);

        /// <summary>Each folder of the tree it listed, by its path from the root.</summary>
        public SortedSet<string> Folders { get; } = new(StringComparer.Ordinal);

        /// <summary>Each input outside the tree it read (<see cref="Input"/>).</summary>
        public SortedSet<string> Outside { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// What the resolver holds of a tree as its last bind left it - in the process that bound it, or as its index holds it
    /// (<see cref="HeldFrom"/>) - which a bind by a change takes on: the listing, each project's record, which project writes
    /// which file and what each project gives that table, the repository's assemblies, what a key holds of them and what each
    /// project's builds give them, the files the graph links, each project's key with the projects its key holds and those whose keys hold it, the
    /// files each project compiles and the projects compiling each, why the files below each folder no build compiles are not
    /// bound, and the tree's index (<see cref="CSharpIndex"/>).
    /// </summary>
    private sealed class Held(StringComparer paths, Listing listing, HeldRecords records, CSharpWriters writers, CSharpAssemblies assemblies, HashSet<string> repository, CSharpIndex index)
    {
        private readonly Dictionary<string, SortedSet<string>> _edges = new(paths);
        private readonly Dictionary<string, SortedDictionary<string, string>> _uncompiled = new(StringComparer.Ordinal);

        public StringComparer Paths { get; } = paths;

        /// <summary>The files of the repository's each planned build compiles (<see cref="SourcesOf"/>), let go with its plan.</summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CSharpPlanned, HashSet<string>> _sources = [];

        /// <summary>The files of the repository's <paramref name="build"/> compiles, by their paths from <paramref name="root"/>, told once a plan.</summary>
        public HashSet<string> SourcesOf(CSharpPlanned build, string root)
            => _sources.GetValue(build, plan => Work.Each(plan.Compiled).Select(source => CSharpBinder.PathOf(root, Repository, source, Paths)).OfType<string>().ToHashSet(StringComparer.Ordinal));

        /// <summary>What the Razor generator of each planned build wrote of each file of the repository's (<see cref="WrittenOf"/>), let go with its plan.</summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CSharpPlanned, Dictionary<string, List<string>>> _written = [];

        /// <summary>The files the Razor generator of <paramref name="build"/> wrote, by the path from <paramref name="root"/> of the repository's file each is of, told once a plan.</summary>
        public IReadOnlyDictionary<string, List<string>> WrittenOf(CSharpPlanned build, string root)
            => _written.GetValue(build, plan => Work.Each(plan.Generated).Where(made => plan.Razor?.ContainsKey(made) == true)
                .Select(made => (Made: made, Path: CSharpBinder.PathOf(root, Repository, plan.Razor![made], Paths))).Where(each => each.Path is not null)
                .GroupBy(each => each.Path!, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Select(each => each.Made).ToList(), StringComparer.Ordinal));

        public Listing Listing { get; } = listing;

        /// <summary>Each project's record, by its path from the root.</summary>
        public HeldRecords Records { get; } = records;

        public CSharpWriters Writers { get; } = writers;

        /// <summary>What each project gives the table of which project writes which file (<see cref="CSharpWriters.PartOf"/>), by its path from the root.</summary>
        public Dictionary<string, CSharpWritersPart> WriterParts { get; } = new(StringComparer.Ordinal);

        public CSharpAssemblies Assemblies { get; } = assemblies;

        /// <summary>How a key of the tree's projects names a path.</summary>
        public KeyPlaces Places => Listing.Places;

        /// <summary>
        /// What each project's key holds of the repository's assemblies: the digest of their units and of which
        /// project writes each file (<see cref="CSharpAssemblies.Key"/>), a line for each project at the least, each named and then put in order as a key
        /// names a path (<see cref="KeyPlaces.Lines"/>). Made once, as they come to be held, so a project's key never grows with
        /// the tree, and a bind by a change, which leaves them as they are, reads none of it
        /// again. A step each character digested.
        /// </summary>
        public string AssembliesKey { get; } = Digest(listing.Places.Lines(Work.Text(assemblies.Key)));

        /// <summary>The files the graph links, as the binder is given them (<see cref="CSharpBinder.PathOf(string, HashSet{string}, string, StringComparer)"/>).</summary>
        public HashSet<string> Repository { get; } = repository;

        public CSharpIndex Index { get; } = index;

        /// <summary>
        /// The writing of the tree's index this state goes with (<see cref="OrchestrationStore.JournaledWriting"/>): the one the
        /// bind that left it wrote, or the one read where it was taken on from the index on disk (<see cref="HeldFrom"/>) - what
        /// is held stands for the records on disk only where it is still the last on disk (<see cref="StandingHeld"/>,
        /// <see cref="CSharpJudgement.Read"/>).
        /// </summary>
        public OrchestrationStore.JournaledWriting? Writing { get; set; }

        /// <summary>Each project's path from the root, by its full path.</summary>
        public Dictionary<string, string> ProjectAt { get; } = new(paths);

        /// <summary>What each project's builds give the repository's assemblies (<see cref="CSharpAssemblies.PartsOf"/>), by its path from the root; null where they give none.</summary>
        public Dictionary<string, CSharpAssembliesPart?> AssemblyParts { get; } = new(StringComparer.Ordinal);

        /// <summary>Each project's key, by its full path.</summary>
        public Dictionary<string, string> Keys { get; } = new(paths);

        /// <summary>The projects whose keys hold each project's, by their full paths.</summary>
        public Dictionary<string, HashSet<string>> KeyedBy { get; } = new(paths);

        /// <summary>The projects compiling each file of the tree, by its path, each by its full path.</summary>
        public Dictionary<string, List<string>> ProjectsOf { get; } = new(StringComparer.Ordinal);

        /// <summary>The files of the tree each project compiles, by its full path.</summary>
        public Dictionary<string, List<string>> FilesOf { get; } = new(paths);

        /// <summary>Holds <paramref name="key"/> as <paramref name="full"/>'s, its key holding the keys of <paramref name="edges"/>.</summary>
        public void Key(string full, string key, SortedSet<string>? edges)
        {
            Keys[full] = key;

            foreach (var was in _edges.GetValueOrDefault(full) ?? [])
            {
                Work.Step();

                if (KeyedBy.TryGetValue(was, out var by) && by.Remove(full) && by.Count == 0)
                {
                    KeyedBy.Remove(was);
                }
            }

            _edges[full] = edges ?? new SortedSet<string>(StringComparer.Ordinal);

            foreach (var other in _edges[full])
            {
                Work.Step();
                (KeyedBy.TryGetValue(other, out var by) ? by : KeyedBy[other] = new HashSet<string>(Paths)).Add(full);
            }
        }

        /// <summary>The projects whose keys <paramref name="full"/>'s key holds, by their full paths, in order.</summary>
        public IReadOnlyCollection<string> EdgesOf(string full) => _edges.GetValueOrDefault(full) ?? [];

        /// <summary>
        /// Holds what <paramref name="full"/>'s builds that compile compile of the tree's files the graph holds, in place of what
        /// it held: each file it compiles now, in order, once.
        /// </summary>
        public IReadOnlyList<string> Compile(string full, IReadOnlyList<CSharpPlanned> builds, Listing listing, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        {
            foreach (var path in FilesOf.GetValueOrDefault(full) ?? [])
            {
                Work.Step();

                if (ProjectsOf.TryGetValue(path, out var projects) && projects.Remove(full) && projects.Count == 0)
                {
                    ProjectsOf.Remove(path);
                }
            }

            var files = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var build in builds.Where(build => build.Compiles))
            {
                foreach (var source in build.Compiled)
                {
                    Work.Step();

                    if (listing.PathOf(source) is { } path && entries.ContainsKey(path) && seen.Add(path))
                    {
                        files.Add(path);
                    }
                }
            }

            Files(full, files);
            return files;
        }

        /// <summary>
        /// Holds <paramref name="files"/> as what <paramref name="full"/>'s builds that compile compile of the tree's files, with
        /// it among the projects compiling each - none of what it held taken out: a project held of no file before.
        /// </summary>
        public void Files(string full, IReadOnlyList<string> files)
        {
            foreach (var path in files)
            {
                Work.Step();
                (ProjectsOf.TryGetValue(path, out var projects) ? projects : ProjectsOf[path] = []).Add(full);
            }

            if (files.Count > 0)
            {
                FilesOf[full] = [.. files];
            }
            else
            {
                FilesOf.Remove(full);
            }
        }

        /// <summary>Holds <paramref name="why"/> as why the files below <paramref name="project"/> no build compiles are not bound; whether what its folder answers moved.</summary>
        public bool Uncompile(string project, string? why)
        {
            var folder = HoldingOf(project);
            var before = UncompiledAt(folder);

            if (why is not null)
            {
                (_uncompiled.TryGetValue(folder, out var at) ? at : _uncompiled[folder] = new SortedDictionary<string, string>(StringComparer.Ordinal))[project] = why;
            }
            else if (_uncompiled.TryGetValue(folder, out var at) && at.Remove(project) && at.Count == 0)
            {
                _uncompiled.Remove(folder);
            }

            return before != UncompiledAt(folder);
        }

        /// <summary>Why the files below the folder <paramref name="folder"/> no build compiles are not bound: what the first of its projects in order said; null where none said any.</summary>
        public string? UncompiledAt(string folder) => UncompiledIn(folder)?.Why;

        /// <summary>The project <see cref="UncompiledAt"/> answers of, with its why; null where that is.</summary>
        public (string Project, string Why)? UncompiledIn(string folder) => _uncompiled.TryGetValue(folder, out var at) ? (at.First().Key, at.First().Value) : null;

        /// <summary>Each Razor file the generators of a project were given and no run of them wrote C# of, by its path, with each such project (<see cref="Ungenerate"/>).</summary>
        private readonly Dictionary<string, SortedSet<string>> _ungenerated = new(StringComparer.Ordinal);

        private readonly Dictionary<string, Ungenerated> _ungeneratedOf = new(StringComparer.Ordinal);

        /// <summary>Holds <paramref name="made"/> as what the generators of <paramref name="project"/> were given and did not write (<see cref="UngeneratedOf"/>), in place of what it held.</summary>
        public void Ungenerate(string project, Ungenerated made)
        {
            foreach (var path in _ungeneratedOf.GetValueOrDefault(project)?.Files ?? [])
            {
                Work.Step();
                _ungenerated[path].Remove(project);
            }

            _ungeneratedOf[project] = made;

            foreach (var path in made.Files)
            {
                Work.Step();
                (_ungenerated.TryGetValue(path, out var by) ? by : _ungenerated[path] = new SortedSet<string>(StringComparer.Ordinal)).Add(project);
            }
        }

        /// <summary>
        /// What the project <paramref name="project"/>, by its path from the root, lacks to be bound whole (<see cref="ExtractBuilt.Lack"/>), whichever of its files other projects compile:
        /// none of its builds compiles, though they name files of the tree; or a run of its generators failed, or stopped, and left a Razor file it was given
        /// unwritten, whatever another build's run wrote of it. Null where it lacks nothing.
        /// </summary>
        public ExtractLack? LackOf(string project)
        {
            var made = _ungeneratedOf.GetValueOrDefault(project);

            return made?.Names == true && UncompiledOf(project) is { } why && why.StartsWith(NotCompiled(project), StringComparison.Ordinal) ? new ExtractLack(CSharpExtractor.Name, why) { Project = project }
                : made?.Why is { } failed ? new ExtractLack(RazorExtractor.Name, $"{NoneWritten}: {failed}") { Project = project }
                : null;
        }

        /// <summary>What the first project lacks (<see cref="LackOf"/>) whose generators were given the Razor file at <paramref name="path"/>, which no build compiles, and that lacks something; null where none does.</summary>
        public ExtractLack? UngeneratedAt(string path) => (_ungenerated.GetValueOrDefault(path) ?? []).Select(LackOf).FirstOrDefault(lack => lack is not null);

        /// <summary>Why the files below <paramref name="project"/>'s folder no build of it compiles are not bound, as it said; null where it said none.</summary>
        public string? UncompiledOf(string project) => _uncompiled.GetValueOrDefault(HoldingOf(project))?.GetValueOrDefault(project);

        /// <summary>Takes the change <paramref name="changed"/> into the files the graph links: each it names, as <paramref name="linked"/> holds it.</summary>
        public void Link(IReadOnlySet<string> changed, IReadOnlySet<string> linked)
        {
            foreach (var path in changed)
            {
                Work.Step();
                Repository.Remove(path);

                if (linked.Contains(path))
                {
                    Repository.Add(path);
                }
            }
        }
    }

    /// <summary>
    /// Each project's record a bind by a change binds by (<see cref="Held.Records"/>), by the project's path from the root: every
    /// one as the bind that held the tree left it, or - taken on from the tree's index - each read as it is asked of, once,
    /// none read that is not.
    /// </summary>
    private sealed class HeldRecords
    {
        private readonly Dictionary<string, CSharpProjectRecord?> _records = new(StringComparer.Ordinal);
        private readonly Func<string, CSharpProjectRecord?>? _stored;

        /// <summary>Holds <paramref name="records"/>, every project's.</summary>
        public HeldRecords(IReadOnlyDictionary<string, CSharpProjectRecord> records)
        {
            foreach (var (project, record) in records)
            {
                Work.Step();
                _records[project] = record;
            }
        }

        /// <summary>Reads each record by <paramref name="stored"/> as it is asked of.</summary>
        public HeldRecords(Func<string, CSharpProjectRecord?> stored) => _stored = stored;

        /// <summary>The record of <paramref name="project"/>, which reads.</summary>
        public CSharpProjectRecord this[string project]
        {
            get => Of(project) ?? throw new InvalidOperationException($"the record of '{project}' is held only where it reads");
            set => _records[project] = value;
        }

        /// <summary>The record of <paramref name="project"/>, read where it was not; null where it has none, or one that does not read.</summary>
        public CSharpProjectRecord? Of(string project)
            => _records.TryGetValue(project, out var record) ? record : _records[project] = _stored?.Invoke(project);
    }

    /// <summary>
    /// Whether <paramref name="project"/> is read of its build tool again: it has no record of this build's, what its build tool
    /// read moved since - which file another's build writes as <paramref name="writers"/> say among it -, or what its record
    /// holds failed - its reading, a framework's of it, its preparation (one not run among them), a generator run, the build tool's answer of a call of
    /// the machine its listing is keyed by - or a listing of it never kept, for any reason (<see cref="CSharpItemTypes.Key"/>
    /// null) - so a failure whose cause is outside the tree, a toolchain since put right, and what no state the tool keeps
    /// tells, are asked again at the next sync, once a project.
    /// </summary>
    private bool Stale(Listing listing, CSharpCompilations compilations, string root, string project, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] CSharpProjectRecord? record, CSharpWriters writers)
        => record is null
            || Failing(record)
            || record.Inputs != Inputs(listing, Full(root, project), record.Watched, record.Read, compilations, writers).Digest;

    /// <summary>
    /// The record of <paramref name="project"/> from what its build tool said of it (<paramref name="read"/>) and the folders it
    /// is watched by: what that read as it stands (<see cref="Inputs"/>), a reference to a file a build of the tree writes as
    /// <paramref name="writers"/> say that project's, and the generators its analyzers declare - its reading said not
    /// compiled, naming why, where a file outside the tree its build reads cannot be read.
    /// </summary>
    private CSharpProjectRecord Recorded(Listing listing, CSharpCompilations compilations, string root, string project, CSharpProjectRead read, IReadOnlyList<string> watched, CSharpWriters writers)
    {
        var full = Full(root, project);
        var (inputs, outside, unread) = Inputs(listing, full, watched, read, compilations, writers);

        // A file outside the tree its build reads that cannot be read - its restore's assets, its compiler, an analyzer, an
        // assembly it is given - is no state its files can be bound against: the project is said not compiled, naming why,
        // and asked again at the next sync.
        return new CSharpProjectRecord(CSharpProjectRecord.CurrentSchema, project, inputs, outside, unread is null ? read : CSharpProjectRead.Unread(full, unread), watched)
        {
            Generators = unread is null ? GeneratorsOf(listing, compilations.CommandLines(read)) : [],
            Writes = CSharpWriters.Writes(read, compilations),
        };
    }

    /// <summary>
    /// Which project's build writes each file as <paramref name="records"/> say (<see cref="CSharpProjectRecord.Writes"/>): what
    /// the build tool said of each, one whose record says it is not compiled among them; none of a project with no record.
    /// </summary>
    private static CSharpWriters Writers(IEnumerable<CSharpProjectRecord?> records, StringComparer paths)
        => CSharpWriters.Of(records.OfType<CSharpProjectRecord>().Select(record => (record.Read, (IEnumerable<string>)record.Writes)), paths);

    /// <summary>
    /// Writes <paramref name="record"/>, <paramref name="project"/>'s, under <paramref name="place"/>, seen as it is written
    /// (<see cref="Seen"/>) - its mark taken out where one that did not read was marked (<see cref="Made"/>).
    /// </summary>
    private void Keep(string place, string project, CSharpProjectRecord record)
    {
        var file = RecordFile(place, project);
        fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
        store.WriteGraphResolved(file, CSharpProjectRecord.What, record);
        SeenOf(place).Saw(project, record.Inputs);
        Made(place, project);
    }

    /// <summary>
    /// Takes out the mark of <paramref name="project"/>'s record under <paramref name="place"/> where this process saw one
    /// (<see cref="Seen.Unread"/>): its record reads, made again.
    /// </summary>
    private void Made(string place, string project)
    {
        if (SeenOf(place).Made(project))
        {
            store.ClearGraphResolvedUnread(UnreadMarks(place), RecordName(project), RecordFile(place, project));
        }
    }

    /// <summary>
    /// Where the marks of the records of the projects of the tree at <paramref name="place"/> found not to read are kept
    /// (<see cref="OrchestrationStore.GraphResolvedUnread"/>): each named as its record is (<see cref="RecordName"/>), one file
    /// directly below, holding its project's path as the index names it - what the next sync asks again.
    /// </summary>
    internal static string UnreadMarks(string place) => Path.Combine(place, "projects-unread");

    /// <summary>
    /// What the record of <paramref name="project"/> - its path as the index names it, case included - and its mark are named
    /// by: one name of its path, short, of no folder, whatever the file system folds (<see cref="RecordFile"/>, <see cref="UnreadMarks"/>).
    /// </summary>
    internal static string RecordName(string project) => FileContentHash.HalfOf(Digest(project));

    /// <summary>The records of the projects of the tree at <paramref name="place"/> as this process saw them move (<see cref="Seen"/>).</summary>
    private Seen SeenOf(string place)
    {
        lock (_seen)
        {
            return _seen.TryGetValue(place, out var seen) ? seen : _seen[place] = new Seen();
        }
    }

    /// <summary>
    /// The record of each project of a place as this process last saw it - written by a bind, or read - by what it was made of
    /// (<see cref="CSharpProjectRecord.Inputs"/>), in the order each was last seen to move, a position each move: what a telling
    /// of the generators (<see cref="GeneratingAsync"/>) finds the projects whose record moved since it was made by
    /// (<see cref="CSharpGeneratorsTold.MovedSince"/>) - a step each that moved, never a look at every project - whether the
    /// telling that followed it was kept or not (a sync that failed after its bind), and whoever wrote the record (another
    /// process's sync, read by a judgement of this one).
    /// </summary>
    private sealed class Seen
    {
        private readonly LinkedList<string> _order = new();
        private readonly Dictionary<string, (LinkedListNode<string> Node, long At, string Record)> _projects = new(StringComparer.Ordinal);
        private readonly HashSet<string> _unread = new(StringComparer.Ordinal);
        private long _at;

        /// <summary>Sees the records of <paramref name="projects"/> found not to read and marked: the record that reads next takes its mark out (<see cref="Made"/>).</summary>
        public void Unread(IEnumerable<string> projects)
        {
            lock (_projects)
            {
                _unread.UnionWith(projects);
            }
        }

        /// <summary>
        /// Forgets each project <paramref name="projects"/> does not hold - its record, and its mark seen - a step each it
        /// held: what it keeps grows with the tree, never its history.
        /// </summary>
        public void Keep(IReadOnlyList<string> projects)
        {
            lock (_projects)
            {
                var listed = projects.ToHashSet(StringComparer.Ordinal);

                foreach (var project in Work.Each(_projects.Keys.Where(project => !listed.Contains(project)).ToList()))
                {
                    _order.Remove(_projects[project].Node);
                    _projects.Remove(project);
                }

                _unread.RemoveWhere(project => !listed.Contains(project));
            }
        }

        /// <summary>The projects it holds anything of - a record seen, or a mark seen - in ordinal order.</summary>
        public IReadOnlyList<string> Held
        {
            get
            {
                lock (_projects)
                {
                    return [.. _projects.Keys.Union(_unread, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
                }
            }
        }

        /// <summary>Whether <paramref name="project"/>'s record was seen marked, which it is no more: it reads, made again.</summary>
        public bool Made(string project)
        {
            lock (_projects)
            {
                return _unread.Remove(project);
            }
        }

        /// <summary>The position of the last record seen to move, 0 before any: what a telling made now is made at.</summary>
        public long Position
        {
            get
            {
                lock (_projects)
                {
                    return _at;
                }
            }
        }

        /// <summary>Sees <paramref name="project"/>'s record made of <paramref name="record"/>: a move, at a position of its own, where it was seen made of other or not at all.</summary>
        public void Saw(string project, string record)
        {
            lock (_projects)
            {
                if (_projects.TryGetValue(project, out var was))
                {
                    if (was.Record == record)
                    {
                        return;
                    }

                    _order.Remove(was.Node);
                }

                _projects[project] = (_order.AddLast(project), ++_at, record);
            }
        }

        /// <summary>Each project whose record was seen to move after the position <paramref name="at"/>, the latest first: a step each.</summary>
        public IReadOnlyList<string> Since(long at)
        {
            lock (_projects)
            {
                var since = new List<string>();

                for (var node = _order.Last; node is not null && _projects[node.Value].At > at; node = node.Previous)
                {
                    Work.Step();
                    since.Add(node.Value);
                }

                return since;
            }
        }

        /// <summary>What <paramref name="project"/>'s record was last seen made of; null where it was never seen.</summary>
        public string? RecordOf(string project)
        {
            lock (_projects)
            {
                return _projects.TryGetValue(project, out var was) ? was.Record : null;
            }
        }
    }

    /// <summary>The record of <paramref name="project"/> kept under <paramref name="place"/>.</summary>
    internal static string RecordFile(string place, string project) => Path.Combine(place, "projects", RecordName(project) + ".json");

    /// <summary>The folder what the generators of <paramref name="project"/>'s build at <paramref name="at"/> wrote is kept in.</summary>
    private static string GeneratedPlace(string place, string project, int at) => Path.Combine(place, "generated", RecordName(project), at.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The folder the design-time builds of <paramref name="project"/> write their intermediate files below, each framework's in a folder of its own (<see cref="CSharpProjects.IntermediateProperty"/>).</summary>
    private ToolFolder IntermediatePlace(string place, string project) => new ToolFolder(fileSystem, place, Path.Combine(place, "intermediate")).Below(RecordName(project));

    /// <summary>The folder a run of the generators of <paramref name="project"/>'s build at <paramref name="at"/> writes, made anew for it and gone once it ended.</summary>
    private ToolFolder GeneratingPlace(string place, string project, int at)
        => new ToolFolder(fileSystem, place, Path.Combine(place, "generating")).Below(RecordName(project)).Below(at.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The full path of <paramref name="path"/> in the tree at <paramref name="root"/>.</summary>
    private static string Full(string root, string path) => Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// The record of <paramref name="project"/> kept under <paramref name="place"/>, where it reads as one of this build's - seen
    /// as it is read (<see cref="Seen"/>), so one another process wrote since moves its project's telling, and its mark taken
    /// out where one was seen (<see cref="Made"/>) -; null otherwise, which is asked again - one there that does not read told
    /// by the store, never taken in silence for none, and marked for the graph's next sync to make again
    /// (<see cref="UnreadMarks"/>), whichever reader meets it: the next sync by paths asks every marked project
    /// (<see cref="ByChangeAsync"/>), as a whole sync does.
    /// </summary>
    private CSharpProjectRecord? Stored(string place, string project)
    {
        var record = store.ReadGraphResolved<CSharpProjectRecord>(RecordFile(place, project), CSharpProjectRecord.What, UnreadMarks(place), RecordName(project), project, out var unread);

        if (record is not null)
        {
            SeenOf(place).Saw(project, record.Inputs);
            Made(place, project);
        }
        else if (unread)
        {
            SeenOf(place).Unread([project]);
        }

        return record;
    }

    /// <summary>
    /// What a bind answers a source of which its compilers read otherwise than the tree lists it - written between the listing
    /// and the read (<see cref="SourceReads"/>): <paramref name="answer"/>, each file and project bound this time tagged as no
    /// binding of the listed tree is, so the next sync binds it again though the source is put back. Nothing is held of
    /// <paramref name="place"/>, whose index stands for no tree (<see cref="WriteIndex"/>), so that sync judges every project.
    /// </summary>
    private Dictionary<string, CodeGraphBoundFile> ReadOtherwise(string place, IReadOnlyDictionary<string, CodeGraphBoundFile> answer, CodeGraphTree tree, Func<string, FileExtract?> held)
    {
        Dropped(place);
        return Work.Each(answer).ToDictionary(
            file => file.Key,
            file => !tree.IsLeft(file.Key) && file.Value.Kept is null && ReferenceEquals(file.Value.Extract, held(file.Key)) ? file.Value : file.Value with { Tag = Tag + Digest($"read otherwise than listed\n{file.Value.Tag}") },
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Removes what is kept of each build of <paramref name="project"/> that its record, <paramref name="record"/>, does not name:
    /// what its generators wrote and its metadata as an earlier bind left them, or one that stopped before it kept its record,
    /// each in a folder named by what it holds (<see cref="CSharpProjects.FolderOf"/>), and the folder what a run of its generators
    /// wrote was being copied to as it was cut off (<see cref="CSharpProjects.TakingFolder"/>). After the record is kept, so what it
    /// names is there whenever a bind stops.
    /// </summary>
    private void Sweep(string place, string project, CSharpProjectRecord record)
    {
        for (var at = 0; at < record.Read.Builds.Count; at++)
        {
            var build = GeneratedPlace(place, project, at);
            var named = (at < record.Generated.Count ? record.Generated[at].Generated.Files : [])
                .Concat(record.Emitted.Where(emitted => emitted.Build == at).Select(emitted => emitted.File))
                .Select(file => Path.GetRelativePath(build, file).Split(Path.DirectorySeparatorChar))
                .Where(parts => parts.Length > 2)
                .Select(parts => Path.Combine(parts[0], parts[1]))
                .ToHashSet(StringComparer.Ordinal);

            if (Path.Combine(build, CSharpProjects.TakingFolder) is var taking && fileSystem.StandsAtNameOrUnlooked(taking))
            {
                fileSystem.DeleteDirectory(taking);
            }

            foreach (var kept in new[] { CSharpProjects.GeneratedFolder, MetadataFolder }.Select(kept => Path.Combine(build, kept)).Where(fileSystem.IsDirectoryOrUnlooked))
            {
                foreach (var folder in fileSystem.EnumerateDirectories(kept).Where(folder => !named.Contains(Path.GetRelativePath(build, folder))).ToList())
                {
                    fileSystem.DeleteDirectory(folder);
                }
            }
        }
    }

    /// <summary>
    /// Removes the record, its mark where one is there (<see cref="OrchestrationStore.ForgetGraphResolvedUnread"/>), what the
    /// generators wrote and what the design-time builds wrote of each project under <paramref name="place"/> the tree no longer
    /// lists, with what this process saw of it (<see cref="Seen.Keep"/>), and each toolset's names no record of
    /// <paramref name="recorded"/> keeps (<see cref="CSharpItemTypes.Shared"/>): what is kept of a place grows with its tree,
    /// never its history.
    /// </summary>
    private void Forget(string place, IReadOnlyList<string> projects, IEnumerable<CSharpProjectRecord> recorded)
    {
        var kept = projects.Select(RecordName).ToHashSet(StringComparer.Ordinal);
        var records = Path.Combine(place, "projects");
        var generated = Path.Combine(place, "generated");
        var toolsets = Path.Combine(place, "toolsets");
        var shared = recorded.SelectMany(record => record.Read.Builds).Select(build => build.ItemTypes?.Shared).OfType<string>().ToHashSet(StringComparer.Ordinal);

        if (fileSystem.IsDirectoryOrUnlooked(toolsets))
        {
            foreach (var file in fileSystem.EnumerateFiles(toolsets, recursive: false).Where(file => !shared.Contains(Path.GetFileNameWithoutExtension(file))).ToList())
            {
                fileSystem.DeleteFile(file);
            }
        }

        if (fileSystem.IsDirectoryOrUnlooked(records))
        {
            foreach (var file in fileSystem.EnumerateFiles(records, recursive: false).Where(file => !kept.Contains(Path.GetFileNameWithoutExtension(file))).ToList())
            {
                fileSystem.DeleteFile(file);
            }
        }

        store.ForgetGraphResolvedUnread(UnreadMarks(place), kept, name => Path.Combine(records, name + ".json"));
        SeenOf(place).Keep(projects);

        if (fileSystem.IsDirectoryOrUnlooked(generated))
        {
            foreach (var folder in fileSystem.EnumerateDirectories(generated).Where(folder => !kept.Contains(Path.GetFileName(folder))).ToList())
            {
                fileSystem.DeleteDirectory(folder);
            }
        }

        foreach (var written in Written)
        {
            new ToolFolder(fileSystem, place, Path.Combine(place, written)).Keep(kept);
        }
    }

    /// <summary>
    /// The digest of what the build tool read to say what <paramref name="project"/> is compiled from, as it stands now - asked
    /// again once it moves (<see cref="Stale"/>): of the tree, every build file its build may read, by its blob - each props and
    /// targets file, which any project may import by its path; what each build's evaluation read to decide what it imports -
    /// each import, of the tree or not, by its id, and each path it looked at by what is there (<see cref="ImportsKey"/>); each
    /// path a list's <c>Exists</c> asked of its items as its last answer gave them, by what is there (<see cref="CSharpItemTypes.Looked"/>);
    /// each other one its build finds by the folders of what it
    /// compiles (an analyzer configuration, a NuGet configuration: <see cref="FoundByName"/>) at a folder it is
    /// watched by or above it - the global.json the host finds and the build tool's SDK resolver does, the nearest each, by each build's listing key alone; what the
    /// build tool's response files give its evaluation and its restore, read as it reads
    /// them wherever they are (<see cref="CSharpProjects.Responded"/>); and the project file of each project its builds reference,
    /// whose evaluation gives what it is given of it - never an unrelated project's; each file below a folder it is watched by
    /// (<see cref="Watched"/>) by its path - and below its own, its own project file among them, each but a C# file by its
    /// blob too, which a step of its build may read to write a source of it - but each below a folder its builds write to
    /// (<see cref="CSharpBuild.OutputFolders"/>, <see cref="Apart"/>), what its build writes, never what it reads; each file an
    /// item of its builds names (<see cref="CSharpBuild.ItemFiles"/>, of every item type its project and its imports declare)
    /// that the tree lists outside its folder, by its blob (<see cref="ItemFile"/>); and each C# file below no project's folder
    /// by its path; and, apart, each file outside the tree its build reads by its id
    /// (<see cref="CSharpAssemblyIds"/>), or that it is not there - an item's that the tree does not list, where a file of the
    /// tree declares the item, and its restore's assets by their content - with what telling its generators reads outside the
    /// tree beside them, each folder of a targeting pack or a package by its listing and each package's analyzer by its id
    /// (<see cref="CSharpGenerators.Key"/>), in the digest; its compiler, with each assembly a load of it reads, there or not
    /// (<see cref="CSharpCompilers.AssembliesAt"/>), each analyzer its builds run, and each
    /// assembly they are given that no project of the tree builds (the framework's, a package's, one a path names) by its
    /// module version id, else its content, and the key file its builds are signed with by its content, with each path it is
    /// looked for at before (<see cref="CSharpCompilations.KeyFilesOf"/>): each such file looked up once a listing (<see cref="Listing.IdOf"/>) - which binds
    /// its code whatever its command line says, so its key holds those four alone (<c>Outside</c>, <see cref="Keys"/>): what
    /// its build tool alone reads to answer - its restore's assets, a file an item names - moves its key only through the
    /// answer it gives, never by itself, so a file it embeds rewritten asks it again and binds nothing again where the answer
    /// held. An assembly a project of the tree
    /// builds - the reference marked with the project, or one naming by its path alone a file a build of the tree writes as
    /// <paramref name="writers"/> say - is that project's key's. With the digests, why the project cannot be bound where such
    /// a file is there and cannot be read; null where each can.
    /// </summary>
    private (string Digest, string Outside, string? Unread) Inputs(Listing listing, string project, IReadOnlyList<string> watched, CSharpProjectRead read, CSharpCompilations compilations, CSharpWriters writers)
    {
        // What it reads is put in the tree's index as it is looked at (Listing.Recording), so a change reaches it by them.
        var reads = listing.Recording = new ListingReads();

        try
        {
            return InputsOf(listing, project, watched, read, compilations, writers);
        }
        finally
        {
            listing.Reads[project] = reads;
            listing.Recording = null;
        }
    }

    /// <summary>What <see cref="Inputs"/> answers, each read put among what the project reads as it is looked at.</summary>
    private (string Digest, string Outside, string? Unread) InputsOf(Listing listing, string project, IReadOnlyList<string> watched, CSharpProjectRead read, CSharpCompilations compilations, CSharpWriters writers)
    {
        var digest = new StringBuilder();
        digest.Append(Revision).Append('\n').Append(listing.Imports).Append('\n').Append(listing.Orphans).Append('\n');

        // Of a file-based app, what its file says of its build: its code its build compiles as it holds it.
        digest.Append("app\0").Append(listing.PathOf(project) is { } itself ? listing.AppAt(itself) : null).Append('\n');

        // The build files its build finds by the folders of what it compiles - an analyzer configuration, a NuGet
        // configuration - at each folder it is watched by or above it; the global.json the host and the SDK resolver find is its listings' key's
        // alone (ImportsKey, below).
        foreach (var file in listing.BuildFilesAbove(watched))
        {
            digest.Append("build\0").Append(file).Append('\n');
        }

        // What the build tool's response files give its evaluation and its restore (MSBuildResponseFiles.Evaluation), which
        // every run of it is given, reading none of them itself, or what of them it refuses: a switch of one that sets what
        // it evaluates or restores, or a variable or a file outside the tree that one reads, moved asks the project again, a
        // change that gives them nothing never; its listing, what they give its evaluation alone (ImportsKey).
        digest.Append(Responded(listing, project)).Append('\n');

        // What each build's evaluation read to decide what it imports, as it stands (ImportsKey): an import outside the tree
        // rewritten, or a file coming or going where it looked, asks the project again - one whose listing is never kept is
        // asked again at each sync whatever moved (Stale).
        foreach (var build in read.Builds)
        {
            if (build.ItemTypes is { } types)
            {
                digest.Append("imports\0").Append(build.TargetFramework).Append('\0').Append(ImportsKey(listing, read.Project, types).Key ?? "unkept").Append('\n');

                // Each path a list's Exists asked of its items (CSharpItemTypes.Looked) by what is there - an analyzer
                // configuration coming or going at a folder above a file it compiles - which its answer, not its listing, holds.
                foreach (var looked in types.Looked)
                {
                    Work.Step();
                    digest.Append("looked\0").Append(looked).Append('\0').Append(listing.ProbeOf(fileSystem, looked, registry).State ?? "unread").Append('\n');
                }
            }
        }

        var referenced = new HashSet<string>(listing.Paths);

        foreach (var reference in read.Builds.SelectMany(build => build.References))
        {
            Work.Step();

            if (reference.Project is { } of && referenced.Add(of) && listing.PathOf(of) is { } path && listing.Line(path) is { } line)
            {
                digest.Append("project\0").Append(line).Append('\n');
            }
        }

        // What its builds write is never what they read: no file below a folder they write to is digested, so a tree that
        // lists its builds' outputs - one that does not ignore bin and obj - asks nothing again as a build writes them.
        var apart = Apart(listing.PathOf, listing.Paths, watched[0], read);

        for (var at = 0; at < watched.Count; at++)
        {
            digest.Append("folder\0").Append(watched[at]).Append('\n');

            foreach (var file in listing.Below(watched[at], contents: at == 0, apart))
            {
                digest.Append(file).Append('\n');
            }
        }

        // Every input outside the tree, which asks the project again as it moves; and apart, those of them its compilation
        // reads - its compiler, its analyzers, the assemblies it is given, its key file - which bind its code whatever its command line says
        // and so its key holds (Keys): what its build tool alone reads to answer - its restore's assets, a file an item names,
        // embedded or read by a step - moves its key only through the answer it gives, never by itself.
        var outside = new StringBuilder();
        var binding = new StringBuilder();
        var reads = new List<string>();
        var commandLines = compilations.CommandLines(read);
        var compiled = CompilerReads(commandLines, listing.Paths);

        // Each source its compiler reads that the tree does not list - one its build writes, one outside the tree - which its
        // key reads by its content (Keys): an input of its own, so one rewritten reaches it. And of a file-based app, what each
        // it takes in from the tree says of a build: the SDK builds the app by the directives of every file it includes, at any remove.
        foreach (var source in commandLines.SelectMany(parsed => parsed.SourceFiles).Select(file => file.Path).Where(Path.IsPathFullyQualified))
        {
            Work.Step();

            if (!listing.Holds(source))
            {
                listing.IdOf(fileSystem, source, assembly: false);
            }
            else if (CSharpApps.Is(project) && listing.PathOf(source) is { } taken && listing.AppAt(taken) is { } said)
            {
                digest.Append("included\0").Append(taken).Append('\0').Append(said).Append('\n');
            }
        }

        // And what each app it refers to, and each file that one includes, says of a build: its project is made of those too.
        foreach (var taken in read.Referred.SelectMany(listing.AppsOf))
        {
            Work.Step();
            digest.Append("referred\0").Append(taken).Append('\0').Append(listing.AppAt(taken)).Append('\n');
        }

        // Each file an item of its builds names, of every item type its project and its imports declare, as the one rule
        // says it (ItemFile): one the tree lists by its blob (its own folder's are digested whole); a project of the tree's
        // file by its blob, as the project it is; one the tree does not list - outside it, or kept out of its listing - by
        // its content, apart.
        foreach (var file in ItemFiles(read))
        {
            Work.Step();

            var (watch, line) = ItemFile(listing, watched[0], apart, compiled, writers, file);

            if (watch is ItemWatch.Content)
            {
                reads.Add(file.Path);
            }
            else if (line is not null && (watch is ItemWatch.Blob || (watch is ItemWatch.Project && referenced.Add(file.Path))))
            {
                digest.Append(watch is ItemWatch.Project ? "project\0" : "read\0").Append(line).Append('\n');
            }
        }

        // What the build read outside the tree, each by its id (CSharpAssemblyIds), never by its size and write time: its
        // restore's assets - the file its build names (ProjectAssetsFile), wherever its build puts it - by their content; its
        // compiler and the analyzers it runs, whose generators write sources of the project, and each assembly it is given,
        // read as its id says when its project is compiled (CSharpCompilations), by their module version ids. One rewritten in
        // place, with no file of the tree moved, reads the project again; one that is there and cannot be read leaves it unbound.
        string? unread = null;

        if (read.Assets is { } assets)
        {
            Take("assets", "its restore's assets", assets, listing.IdOf(fileSystem, assets, assembly: false), binds: false);
        }

        // What telling its generators reads outside the tree beside those assets (CSharpGenerators.Key): the targeting packs of
        // each .NET its restore, or this process, runs on - every one where its restore is not found -, the targeting packs its
        // restore downloaded, and each package's analyzers - so a project whose generators' reads moved is read again, and told
        // again as its record moved (CSharpGeneratorsTold.MovedSince): the record the one owner of whether they moved.
        listing.Generators(fileSystem).Key(
            digest,
            read.Assets,
            read.Assets is { } named && listing.IdOf(fileSystem, named, assembly: false) is (var content, null) ? content : null,
            path => listing.ProbeOf(fileSystem, path, registry),
            path => listing.IdOf(fileSystem, path, assembly: true));

        foreach (var file in reads)
        {
            Take("read", "a file its build reads", file, listing.IdOf(fileSystem, file, assembly: false), binds: false);
        }

        if (read.Compiler is { } compiler)
        {
            Take("compiler", "its compiler", compiler, listing.IdOf(fileSystem, compiler, assembly: true), binds: true);

            // Each assembly a load of that compiler reads (CSharpCompilers.AssembliesAt), which decides whether it loads: one that
            // goes or comes back moves the key, so a project an SDK's compiler compiles no longer, or again, is bound again by
            // it as the judgement sees it move, never kept as the bind before left it.
            foreach (var assembly in CSharpCompilers.AssembliesAt(Path.GetDirectoryName(compiler)!))
            {
                Take("compiler", "its compiler", assembly, listing.IdOf(fileSystem, assembly, assembly: true), binds: true);
            }
        }

        var run = new HashSet<string>(listing.Paths);
        var given = new HashSet<string>(listing.Paths);

        var keys = new HashSet<string>(listing.Paths);

        for (var at = 0; at < read.Builds.Count; at++)
        {
            var build = read.Builds[at];

            // The key it is signed with, its assembly's identity: each path the compiler looks at for it, to the first there.
            foreach (var key in CSharpCompilations.KeyFilesOf(commandLines[at]))
            {
                Work.Step();
                var id = listing.IdOf(fileSystem, key, assembly: false);

                if (keys.Add(key))
                {
                    Take("key", "its key file", key, id, binds: true);
                }

                if (id is not { Id: null, Unread: null })
                {
                    break;
                }
            }

            foreach (var analyzer in Analyzers(commandLines[at]))
            {
                Work.Step();

                if (run.Add(analyzer))
                {
                    Take("analyzer", "its analyzer", analyzer, listing.IdOf(fileSystem, analyzer, assembly: true), binds: true);
                }
            }

            foreach (var reference in build.References)
            {
                Work.Step();

                if (!writers.ProjectsOf(reference).Any(listing.Builds) && given.Add(reference.Path))
                {
                    Take("assembly", "its reference", reference.Path, listing.IdOf(fileSystem, reference.Path, assembly: true), binds: true);
                }
            }
        }

        var held = Digest(outside.ToString());
        return (Digest(digest.Append("outside\0").Append(held).Append('\n').ToString()), Digest(binding.ToString()), unread);

        void Take(string kind, string what, string path, (string? Id, string? Unread) id, bool binds)
        {
            var line = $"{kind}\0{path}\0{(id.Unread is null ? id.Id ?? "absent" : "unread")}\n";
            outside.Append(line);

            // What binds its code is held by its key, which names each path as its own owner does (KeyPlaces).
            if (binds)
            {
                binding.Append($"{kind}\0{listing.Places.Of(path)}\0{(id.Unread is null ? id.Id ?? "absent" : "unread")}\n");
            }

            unread ??= id.Unread is { } said ? $"{what} '{path}' cannot be read: {said}" : null;
        }
    }

    /// <summary>
    /// The folders, from the tree's root, whose files' coming and going may change what <paramref name="project"/>'s builds of
    /// <paramref name="commandLines"/> compile: first its project's, whose files' content too - but its C# files' - may (its
    /// build's globs take items of it, and a step of its build may read one to write a source); then each outside it that a
    /// source or an additional file its command lines name stands in, or a file of the tree an item a file of the tree
    /// declares names (<see cref="CSharpBuild.ItemFiles"/>, but a project's file and the compiler's own: <see cref="ItemFile"/>),
    /// whose glob may take more - in order, none below another, none below a folder its builds write to
    /// (<see cref="Apart"/>): what a build writes there is no item of it; each folder's own above it looked up once, so the
    /// work is linear in what the command lines and the items name and the folders' depth.
    /// What its generators read - its sources, its additional files, its analyzer configurations - they are run again from as
    /// it moves, its build tool asked nothing (<see cref="Generation"/>); what it embeds binds nothing.
    /// </summary>
    private static IReadOnlyList<string> Watched(Listing listing, string project, CSharpProjectRead read, IReadOnlyList<CSharpCommandLineArguments> commandLines)
    {
        var own = CodeGraphIds.DirectoryOf(project);
        var named = new SortedSet<string>(listing.Paths);
        var apart = Apart(listing.PathOf, listing.Paths, own, read);
        var compiled = CompilerReads(commandLines, listing.Paths);

        // A glob of the tree's own: the folder of each file it takes, where a file of the tree declares its item.
        var globbed = ItemFiles(read)
            .Where(file => file.InTree(listing) && ItemFile(listing, own, apart, compiled, writers: null, file).Watch is ItemWatch.Blob or ItemWatch.Content)
            .Select(file => file.Path);

        foreach (var file in commandLines.SelectMany(parsed => parsed.SourceFiles.Concat(parsed.AdditionalFiles).Select(file => file.Path)).Concat(globbed))
        {
            Work.Step();

            if (listing.PathOf(file) is { } path && CodeGraphIds.DirectoryOf(path) is var folder && !Under(folder, own, listing.Paths) && ApartAbove(folder, apart) is null)
            {
                named.Add(folder);
            }
        }

        // A folder below another named is watched by that one: each folder's own above it, up to the root, is looked up in the
        // named set - the depth of the folder, once. The project's own is watched first whatever holds it, for what its files
        // hold.
        return [own, .. named.Where(folder => !BelowNamed(folder))];

        bool BelowNamed(string folder)
        {
            for (var above = folder; above.Length > 0;)
            {
                Work.Step();
                above = CodeGraphIds.DirectoryOf(above);

                if (named.Contains(above))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>How a file an item of a build names is watched (<see cref="ItemFile"/>).</summary>
    private enum ItemWatch
    {
        /// <summary>Not by this rule: one the tree lists below the project's folder, one below a folder its builds write to, the compiler's own, another build's output, or of the SDK's or a package's item outside the tree.</summary>
        None,

        /// <summary>By its blob, the tree listing it.</summary>
        Blob,

        /// <summary>By its blob, as the project of the tree it is.</summary>
        Project,

        /// <summary>By its content, apart: outside the tree, or kept out of its listing, and a file of the tree declares its item.</summary>
        Content,
    }

    /// <summary>
    /// Each file an item of the builds of <paramref name="read"/> names (<see cref="CSharpBuild.ItemFiles"/>) once, by its path
    /// as the tree's file system compares paths, with each file that declares an item naming it.
    /// </summary>
    private static IEnumerable<ItemFileOf> ItemFiles(CSharpProjectRead read)
        => read.Builds.SelectMany(build => build.ItemFiles)
            .GroupBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => new ItemFileOf(file.Key, [.. file.Select(one => one.DeclaredIn).OfType<string>().Distinct(StringComparer.Ordinal)]));

    /// <summary>A file items of a build name, with each file that declares one of them.</summary>
    /// <param name="Path">The file, by its full path.</param>
    /// <param name="DeclaredIn">Each file that declares an item naming it, by its full path.</param>
    private sealed record ItemFileOf(string Path, IReadOnlyList<string> DeclaredIn)
    {
        /// <summary>Whether a file the tree lists declares an item naming it: a glob or a path the repository wrote.</summary>
        public bool InTree(Listing listing) => DeclaredIn.Any(declarer => listing.PathOf(declarer) is { } path && listing.Line(path) is not null);
    }

    /// <summary>
    /// The one rule of how a file an item of a project's builds names is watched, with its path and blob where the tree lists
    /// it: never one the tree lists below the project's folder <paramref name="own"/> (watched whole) or one below a folder
    /// its builds write to (<paramref name="apart"/>), one the compiler reads itself (<paramref name="compiled"/>: a source, an
    /// additional file, an analyzer configuration, an analyzer, a reference - watched by what its command line names) nor one
    /// a build of the tree writes as <paramref name="writers"/> say, which is that project's; a project of the tree's file as
    /// the project it is (<see cref="ItemWatch.Project"/>), never its folder; one the tree lists by its blob, whatever
    /// declares its item; and one it does not list - outside it, or kept out of its listing, below the project's folder too -
    /// by its content, only where a file of the tree declares its item - an item of the SDK's or a package's naming a file
    /// outside the tree is of the compiler's and the restore's assets' ids.
    /// </summary>
    private static (ItemWatch Watch, string? Line) ItemFile(Listing listing, string own, IReadOnlySet<string> apart, IReadOnlySet<string> compiled, CSharpWriters? writers, ItemFileOf file)
    {
        var path = listing.PathOf(file.Path);

        if (compiled.Contains(file.Path) || (path is not null && ((Under(path, own, listing.Paths) && listing.Line(path) is not null) || ApartAbove(path, apart) is not null))
            || (writers is not null && writers.Writing(file.Path).Any(listing.Builds)))
        {
            return (ItemWatch.None, null);
        }

        if (path is not null && listing.Builds(file.Path))
        {
            return (ItemWatch.Project, listing.Line(path));
        }

        return path is not null && listing.Line(path) is { } line ? (ItemWatch.Blob, (string?)line)
            : file.InTree(listing) ? (ItemWatch.Content, null)
            : (ItemWatch.None, null);
    }

    /// <summary>
    /// Each file the compilers of <paramref name="commandLines"/> read themselves, by its full path - its sources, additional
    /// files, analyzer configurations, analyzers and references - read of the one parse of each (<see cref="CSharpCompilations.CommandLines"/>).
    /// </summary>
    private static HashSet<string> CompilerReads(IReadOnlyList<CSharpCommandLineArguments> commandLines, StringComparer paths)
    {
        var read = new HashSet<string>(paths);

        foreach (var parsed in commandLines)
        {
            foreach (var file in parsed.SourceFiles.Select(file => file.Path).Concat(parsed.AdditionalFiles.Select(file => file.Path)).Concat(parsed.AnalyzerConfigPaths)
                .Concat(parsed.AnalyzerReferences.Select(analyzer => analyzer.FilePath)).Concat(parsed.MetadataReferences.Select(reference => reference.Reference)))
            {
                Work.Step();

                if (Path.IsPathFullyQualified(file))
                {
                    read.Add(Path.GetFullPath(file));
                }
            }
        }

        return read;
    }

    /// <summary>
    /// The item types <paramref name="stored"/> listed of a framework, where they are kept: listed under the same build's
    /// compiler folder, and nothing they read moved since (<see cref="ImportsKey"/>); none where they are listed again.
    /// </summary>
    private Func<string, string?, CSharpItemTypes?> Kept(Listing listing, CSharpProjectRecord? stored)
        => (framework, toolset) => stored?.Read.Builds.FirstOrDefault(build => string.Equals(build.TargetFramework, framework, StringComparison.OrdinalIgnoreCase))?.ItemTypes is { Key: { } key } types
            && types.Toolset == toolset && ImportsKey(listing, stored.Read.Project, types).Key == key
                ? types
                : null;

    /// <summary>
    /// <paramref name="read"/> with each build's item types keyed by what they read as it stands now (<see cref="ImportsKey"/>),
    /// what the toolset's own files read kept once by its id (<see cref="Share"/>) - or never kept, saying why, where the
    /// build tool gave no answer of a call of the machine they are keyed by, which the same walk tells, keyed by nothing.
    /// </summary>
    private CSharpProjectRead Keyed(Listing listing, CSharpProjectRead read)
        => read with { Builds = [.. read.Builds.Select(build => build.ItemTypes is { } listed ? build with { ItemTypes = Keyed(listing, read.Project, listed) } : build)] };

    /// <summary>
    /// <paramref name="listed"/>, the item types of a build of <paramref name="project"/> listed afresh, keyed by what they read
    /// as it stands now (<see cref="ImportsKey"/>), what the toolset's own files read kept once by its id
    /// (<see cref="Share"/>); never kept where the build tool gave no answer of a call of the machine they are keyed by
    /// (<see cref="AnsweredAsync"/>), saying why, keyed by nothing - and nothing of the toolset's kept for it; and where no
    /// key is made of what it read as it stands, keyed by nothing, saying why (<see cref="CSharpItemTypes.Unkeyed"/>).
    /// </summary>
    private CSharpItemTypes Keyed(Listing listing, string project, CSharpItemTypes listed)
    {
        var (key, unanswered, unkeyed) = ImportsKey(listing, project, listed);

        return unanswered is not null
            ? listed with { Unkept = new(CSharpUnkeptKind.Run, unanswered), Unset = [], Sharing = null }
            : (listed.Sharing is { Count: > 0 } names ? listed with { Shared = Share(listing, names) } : listed) with { Sharing = null, Key = key, Unkeyed = unkeyed };
    }

    /// <summary>
    /// The id of <paramref name="names"/> - what the toolset's own files read where none of theirs settles it
    /// (<see cref="CSharpItemTypes.Shared"/>) - kept once under the listing's place for every project whose listing reads the
    /// same: written where none of that id stands.
    /// </summary>
    private string Share(Listing listing, IReadOnlyList<string> names)
    {
        var id = FileContentHash.HalfOf(Digest(string.Join('\n', names)));

        if (SharedOf(listing, id) is null)
        {
            var file = SharedFile(listing.Place, id);
            fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            store.WriteGraphResolved(file, CSharpToolsetNames.What, new CSharpToolsetNames(CSharpToolsetNames.CurrentSchema, names));
            listing.Shared[id] = names;
        }

        return id;
    }

    /// <summary>The toolset's names kept by <paramref name="id"/> under the listing's place, read once a bind; null where none that reads is there.</summary>
    private IReadOnlyList<string>? SharedOf(Listing listing, string id)
    {
        listing.Read(Input(SharedInput, id));

        if (!listing.Shared.TryGetValue(id, out var names))
        {
            listing.Shared[id] = names = store.ReadGraphResolved<CSharpToolsetNames>(SharedFile(listing.Place, id), CSharpToolsetNames.What)?.Names;
        }

        return names;
    }

    /// <summary>The file a toolset's names of <paramref name="id"/> are kept in under <paramref name="place"/>.</summary>
    private static string SharedFile(string place, string id) => Path.Combine(place, "toolsets", id + ".json");

    /// <summary>
    /// The key of <paramref name="types"/>, as what they read stands now: the compiler folder they were listed under; each
    /// file the preprocessed project named, and each its evaluation read the text of, by its id - one of the tree by its path
    /// and blob, any other by its content (<see cref="Listing.IdOf"/>); each path its evaluation looked at by what is there
    /// (<see cref="Listing.ProbeOf"/>); what the SDK reads beside its imports - the global.json the host finds and the one the
    /// build tool's SDK resolver does, past the tree's root as each looks, the SDKs it chooses among, the workloads it imports -
    /// as it stands, through the same two owners, told once a sync for each dotnet root and global.json (<see cref="SdkLine"/>):
    /// the nearest each finds alone, so an edit of one farther up that neither reads lists nothing again; each call of the machine by what the build tool answered of it this sync
    /// (<see cref="Listing.Machine"/>), so an SDK, a targeting pack or a workload installed since, or a culture changed, lists
    /// them again; each property what it looked at is made of that no file sets by what the build tool's
    /// environment gives it (<see cref="CSharpItemTypes.Unset"/>, <see cref="Listing.Variables"/>), so a change of an
    /// environment variable it reads lists them again; the paths of the tree's props and targets files (<see cref="Listing.ImportPaths"/>),
    /// so an import that comes where none was - by its path, or where its evaluation looked - lists them again, and an edit of
    /// one none imports does not; and what the
    /// build tool's response files give its evaluation, each switch carried (<see cref="CSharpProjects.Responded"/>), read as
    /// it reads them wherever they are, so one that sets what it evaluates moving lists them again, and one that sets nothing
    /// it evaluates - a comment, a logger, a target - does not. Null where one read is not there or cannot be read - a
    /// value of the registry its evaluation read among them, so it is listed again and said why (<see cref="CSharpListingProbes.Expand"/>),
    /// a call of the machine the build tool did not answer this sync (<see cref="AnsweredAsync"/>), and what the response
    /// files give where the build tool refuses it (<see cref="CSharpItemTypes.Refused"/>) - or they are never kept, for a path
    /// the tool cannot watch, a call no state tells or a run of the build tool that did not tell (<see cref="CSharpItemTypes.Unkept"/>). Beside it, why the build tool
    /// gave no answer of a call of the machine they are keyed by - it failed at no call's line; one that throws is answered
    /// so (<see cref="CSharpProjects.Throws"/>): the call, and what the build tool said - told by the same walk, whatever
    /// else leaves the key null; null where it answered each. Else, where it makes no key, why (<see cref="CSharpItemTypes.Unkeyed"/>):
    /// the first part of what they read not told as it stands.
    /// </summary>
    private (string? Key, string? Unanswered, string? Unkeyed) ImportsKey(Listing listing, string project, CSharpItemTypes types)
    {
        if (types is not { Unkept: null, Refused: null })
        {
            return (null, null, null);
        }

        // Once a part is not told, the key is null: the rest is walked only for a call of the machine left unanswered.
        var key = new StringBuilder().Append(types.Toolset).Append('\n').Append(listing.ImportPaths).Append('\n');
        string? unkeyed = null;

        foreach (var import in types.Imports)
        {
            Work.Step();

            if (listing.PathOf(import) is { } path && listing.Line(path) is { } line)
            {
                key.Append(line).Append('\n');
                continue;
            }

            var (id, unread) = listing.IdOf(fileSystem, import, assembly: false);

            // The project of a file-based app is no file: what it says is made of the directives the app is keyed by (InputsOf). One that comes to stand there moves the key.
            if ((id, unread) is (null, null) && CSharpApps.IsProjectOf(project, import))
            {
                key.Append(import).Append("\0unfiled\n");
                continue;
            }

            if (id is null || unread is not null)
            {
                unkeyed = unread is null
                    ? $"its evaluation imports '{import}', which is not there now"
                    : $"its evaluation imports '{import}', which cannot be read now: {unread}";
                break;
            }

            key.Append(import).Append('\0').Append(id).Append('\n');
        }

        foreach (var probed in types.Probed)
        {
            Work.Step();

            // A value of the registry that cannot be read now, or a call of the machine the build tool did not answer this sync
            // (AnsweredAsync), is no state a listing is kept by: it is listed again.
            if (probed.StartsWith(CSharpFunctions.Machine, StringComparison.Ordinal))
            {
                var (answer, why) = listing.MachineOf(types.Toolset ?? string.Empty, probed);

                if (answer is null && why is not null)
                {
                    return (null, $"its evaluation {CSharpProbes.Said(probed)}, which the build tool did not answer: {why}", null);
                }

                unkeyed ??= answer is null ? $"its evaluation {CSharpProbes.Said(probed)}, which no answer of the build tool this sync tells" : null;
                key.Append("probe\0").Append(probed).Append('\0').Append(answer).Append('\n');
            }
            else if (unkeyed is null)
            {
                // What is there is told of every path; none of a folder that cannot be listed or a value of the registry that
                // cannot be read now.
                var (state, unread) = listing.ProbeOf(fileSystem, probed, registry);
                unkeyed = state is null ? $"its evaluation {CSharpProbes.Said(probed)}, which cannot be read now: {unread}" : null;
                key.Append("probe\0").Append(probed).Append('\0').Append(state).Append('\n');
            }
        }

        // What the SDK reads beside the files the listing imports, as it stands, without a run of the build tool: the
        // global.json the host and the build tool's SDK resolver each find, the SDKs it chooses among, the workloads it imports (SdkLine).
        if (unkeyed is null)
        {
            if (types.DotnetRoot is not { } dotnet)
            {
                unkeyed = "its build tool tells no dotnet root (NetCoreRoot) of its SDK";
            }
            else
            {
                var (sdk, untold) = SdkLine(listing, project, dotnet);
                unkeyed = untold;
                key.Append("sdk\0").Append(sdk).Append('\n');
            }
        }

        if (unkeyed is null && types.Shared is { } kept && SharedOf(listing, kept) is null)
        {
            unkeyed = $"what the toolset's own files read is kept by the id '{kept}', which is not there now";
        }

        if (unkeyed is not null)
        {
            return (null, null, unkeyed);
        }

        // What the toolset's own files read: a fresh listing's, not kept yet (CSharpItemTypes.Sharing), or kept by its id.
        foreach (var name in (types.Sharing ?? (types.Shared is { } of ? SharedOf(listing, of)! : [])).Concat(types.Unset))
        {
            Work.Step();
            key.Append("unset\0").Append(name).Append('\0').Append(listing.VariableOf(name, Asker.Variables)).Append('\n');
        }

        var responded = listing.Responded(project, Asker.Responded);

        if (responded.Refused is { } refused)
        {
            return (null, null, refused);
        }

        foreach (var carried in responded.Carried)
        {
            Work.Step();
            key.Append("response\0").Append(carried).Append('\n');
        }

        return (Digest(key.ToString()), null, null);
    }

    /// <summary>
    /// The line of a listing's key that tells what the SDK reads beside the imports of the project at the full path
    /// <paramref name="project"/> under the dotnet root <paramref name="dotnet"/>, as it stands: each global.json found
    /// for it, the host's and the build tool's SDK resolver's (<see cref="GlobalJsonsOf"/>), and what the SDK reads under that root and each folder it names
    /// (<see cref="Searched"/>, <see cref="CSharpSdkReads.Key"/>) - each folder by its listing and each marker by what is
    /// there (<see cref="Listing.ProbeOf"/>), each other file by its id (<see cref="Listing.IdOf"/>). What the SDK reads is
    /// told once a sync for each dotnet root and global.json, however many projects it keys, until the listing forgets what
    /// it looked at (<see cref="Listing.Forget"/>); why where one read cannot be told.
    /// </summary>
    private (string? Line, string? Why) SdkLine(Listing listing, string project, string dotnet)
    {
        // Each read as an input of its own, what it is made of read alone: the looks for a global.json from the project's
        // folder, and what the SDK reads under the root and each global.json they found (Stamp).
        var folder = Path.GetDirectoryName(project)!;
        listing.Read(Input(GlobalJsonInput, folder));
        var (files, found, unfound) = listing.Unrecorded(() => GlobalJsonsOf(listing, folder));

        if (unfound is not null)
        {
            return (null, unfound);
        }

        var line = new StringBuilder(found);

        foreach (var file in files)
        {
            listing.Read(Input(SdkInput, $"{dotnet}\0{file}"));
            var (told, why) = listing.Unrecorded(() => SdkOf(listing, dotnet, file));

            if (why is not null)
            {
                return (null, why);
            }

            line.Append('\0').Append(told);
        }

        return (line.ToString(), null);
    }

    /// <summary>
    /// Each global.json found for a build of a project of <paramref name="folder"/>, none where a look finds none, by the one
    /// rule of where each looks from: the host's, which runs the SDK, from the folder a process started there finds itself in
    /// (<see cref="LinkPaths.StartedIn(IFileSystem, string)"/>) - where its links lead, but on Windows -, and the build tool's SDK resolver's,
    /// which resolves the SDK the project names, from the project's folder as its path spells it (dotnet/sdk main's
    /// <c>MSBuildSdkResolver.GetGlobalJsonStartDir</c>: the folder of the solution's or the project's path it is given) - one
    /// look where the two are one folder. With the line that keys the looks (<see cref="GlobalJsonOf"/>); or why one cannot
    /// be told.
    /// </summary>
    private (IReadOnlyList<string?> Files, string Line, string? Why) GlobalJsonsOf(Listing listing, string folder)
    {
        string started;

        try
        {
            started = LinkPaths.StartedIn(fileSystem, folder);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkCycleException)
        {
            return ([], string.Empty, $"the folder its build is started in, '{folder}', cannot be followed to where it leads: {ex.Message.TrimEnd('.')}");
        }

        var host = GlobalJsonOf(listing, started);

        if (host.Why is not null || started == folder)
        {
            return ([host.File], host.Line, host.Why);
        }

        var resolver = GlobalJsonOf(listing, folder);
        return (resolver.File == host.File ? [host.File] : [host.File, resolver.File], $"{host.Line}\0{resolver.Line}", resolver.Why);
    }

    /// <summary>
    /// What the SDK reads under the dotnet root <paramref name="dotnet"/> and each folder the global.json found
    /// (<paramref name="file"/>, none where none was) names (<see cref="Searched"/>, <see cref="CSharpSdkReads.Key"/>), as
    /// it stands: the digest of its reads, or why one cannot be told - told once a sync for each, until the listing forgets
    /// what it looked at.
    /// </summary>
    private (string? Line, string? Why) SdkOf(Listing listing, string dotnet, string? file)
    {
        if (!listing.Sdk.TryGetValue((dotnet, file), out var told))
        {
            var (searched, unsearched) = file is null ? ([], null) : Searched(file);
            var reads = new StringBuilder();
            var why = searched is null
                ? unsearched
                : CSharpSdkReads.Key(reads, dotnet, searched, listing.Variables ??= Asker.Variables(), path => listing.ProbeOf(fileSystem, path, registry), path => listing.IdOf(fileSystem, path, assembly: false));
            listing.Sdk[(dotnet, file)] = told = why is null ? (Digest(reads.ToString()), null) : (null, why);
        }

        return told;
    }

    /// <summary>
    /// The global.json found looking up from <paramref name="folder"/> - the nearest that is a file, up to the root of its
    /// file system, past the tree's root as the host and the SDK resolver look (<see cref="GlobalJsonsOf"/>, which says from
    /// where each does) - by its full path, none where none is; with the line that keys the look: each folder's
    /// global.json by what is there (<see cref="Listing.ProbeOf"/>) up to the one found, that one by its blob where the tree
    /// holds it and by its content's id where it does not (<see cref="Listing.IdOf"/>); or why one cannot be told - a path
    /// that cannot be looked at, a file that cannot be read. Each folder looked at once a sync, however many projects are
    /// below it (<see cref="Listing.GlobalJsons"/>), until the listing forgets what it looked at.
    /// </summary>
    private (string? File, string Line, string? Why) GlobalJsonOf(Listing listing, string folder)
    {
        // The folders looked at up to a known one, the one holding a file or the file system's root, each with its own line.
        var walked = new List<(string Folder, string Line)>();
        (string? File, string Line, string? Why) found = (null, string.Empty, null);

        foreach (var at in UpwardLookups.FoldersFrom(folder))
        {
            if (listing.GlobalJsons.TryGetValue(at, out var known))
            {
                found = known;
                break;
            }

            var file = Path.Combine(at, UpwardLookups.GlobalJson);

            if (listing.Holds(file))
            {
                found = listing.GlobalJsons[at] = (file, $"global.json\0{listing.Line(listing.PathOf(file)!)}", null);
                break;
            }

            var (state, unread) = listing.ProbeOf(fileSystem, file, registry);

            if (state is null)
            {
                found = listing.GlobalJsons[at] = (null, string.Empty, $"the global.json its build may find at '{file}' cannot be looked at now: {unread}");
                break;
            }

            if (state == CSharpProbes.FileState)
            {
                var (id, unreadable) = listing.IdOf(fileSystem, file, assembly: false);
                found = listing.GlobalJsons[at] = id is not null && unreadable is null
                    ? (file, $"global.json\0{file}\0{id}", null)
                    : (null, string.Empty, $"its global.json '{file}' cannot be read now: {unreadable ?? "it is not there"}");
                break;
            }

            walked.Add((at, $"global.json\0{file}\0{state}"));
        }

        // Each folder walked keys its own look and what was found above it, once.
        for (var at = walked.Count - 1; at >= 0; at--)
        {
            Work.Step();
            found = listing.GlobalJsons[walked[at].Folder] = found.Why is null ? (found.File, Digest(walked[at].Line + "\n" + found.Line), null) : found;
        }

        return found;
    }

    /// <summary>
    /// The folders the global.json at <paramref name="file"/> a look finds (<see cref="GlobalJsonOf"/>) names to look for an
    /// SDK in (<see cref="CSharpSdkReads.Searched"/>): its text read as it stands, keyed by the look that found it;
    /// <c>$host$</c> the dotnet root of the <c>dotnet</c> the build tool is run as, its links followed. Why where it cannot be
    /// read now.
    /// </summary>
    private (IReadOnlyList<string>? Folders, string? Why) Searched(string file)
    {
        try
        {
            using var reader = new StreamReader(fileSystem.OpenRead(file));
            return CSharpSdkReads.Searched(file, reader.ReadToEnd(), Host);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, $"its global.json '{file}' cannot be read now: {ex.Message.TrimEnd('.')}");
        }

        // The dotnet root of the dotnet the build tool is run as: the folder of the program the runner finds, its links followed.
        (string? Root, string? Why) Host()
        {
            try
            {
                return runner.Locate(CSharpProjects.Dotnet) switch
                {
                    { Present: true, Path: { } found } => (CSharpSdkReads.RootOf(fileSystem, found), null),
                    var located => (null, located.Unstarted($"no '{CSharpProjects.Dotnet}' is found to run")),
                };
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkCycleException)
            {
                return (null, ex.Message.TrimEnd('.'));
            }
        }
    }

    /// <summary>
    /// What the build tool's response files give an evaluation of <paramref name="project"/> as it stands and its restore, a
    /// line of a digest: each switch carried, in order, each its restore is given (<see cref="MSBuildResponseFiles.Evaluated.Restored"/>),
    /// and why that is not told where the build tool refuses what they give (<see cref="CSharpProjects.Responded"/>) - read
    /// once a sync (<see cref="Listing.Responded"/>).
    /// </summary>
    private string Responded(Listing listing, string project)
    {
        var responded = listing.Responded(project, Asker.Responded);

        return $"response\0{string.Join('\0', responded.Carried)}\0restore\0{string.Join('\0', responded.Restored)}\0{responded.Refused ?? "told"}";
    }

    /// <summary>
    /// The folders, from the tree's root, the builds of <paramref name="read"/> write to (<see cref="CSharpBuild.OutputFolders"/>)
    /// that hold no file it reads but what they write: each of the tree that is not its project's folder <paramref name="own"/>
    /// nor above it - one that holds its project file holds its sources too - as <paramref name="pathOf"/> names it from the
    /// root - the listing's spelling where a listing reads it (<see cref="Listing.PathOf"/>) - compared as the tree's file
    /// system compares paths (<paramref name="paths"/>).
    /// </summary>
    private static HashSet<string> Apart(Func<string, string?> pathOf, StringComparer paths, string own, CSharpProjectRead read)
    {
        var apart = new HashSet<string>(paths);

        foreach (var folder in read.Builds.SelectMany(build => build.OutputFolders))
        {
            Work.Step();

            if (pathOf(folder) is { } path && !Under(own, path, paths))
            {
                apart.Add(path);
            }
        }

        return apart;
    }

    /// <summary>
    /// The nearest folder of <paramref name="apart"/> that the file or folder at <paramref name="path"/>, from the tree's root,
    /// is or is below - none at or above <paramref name="stop"/>; null where none is: each folder above it looked up once, as
    /// <paramref name="apart"/> compares paths, so the work is its depth. The one walk of whether a path is below a folder a
    /// build writes to (<see cref="Apart"/>), of a record's inputs and of the listing's files alike (<see cref="Listing.Below"/>).
    /// </summary>
    private static string? ApartAbove(string path, IReadOnlySet<string> apart, string stop = "")
    {
        if (apart.Count == 0)
        {
            return null;
        }

        for (var at = path; at.Length > stop.Length; at = CodeGraphIds.DirectoryOf(at))
        {
            Work.Step();

            if (apart.Contains(at))
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="folder"/> is <paramref name="above"/> or below it, compared as the tree's file system compares
    /// paths (<paramref name="paths"/>); every folder is below the root's, the empty path.
    /// </summary>
    private static bool Under(string folder, string above, StringComparer paths)
        => above.Length == 0
            || (folder.Length >= above.Length && paths.Equals(folder[..above.Length], above) && (folder.Length == above.Length || folder[above.Length] == '/'));

    /// <summary>
    /// The full path of each analyzer the build whose command line is <paramref name="parsed"/> runs, one its command line names by a relative path from the folder its compiler runs in -
    /// read of the one parse of it (<see cref="CSharpCompilations.CommandLines"/>).
    /// </summary>
    private static IEnumerable<string> Analyzers(CSharpCommandLineArguments parsed) => parsed.AnalyzerReferences.Select(analyzer => Path.GetFullPath(analyzer.FilePath, parsed.BaseDirectory!));

    /// <summary>Says which generators of the repository's own <paramref name="generation"/> ran as the main checkout's build made them: by a bind that ran them alone.</summary>
    private static void SayLent(CodeGraphResolveRequest request, Generation generation)
    {
        if (generation.Lent.Count > 0)
        {
            request.MadeAnew($"{Output.Names.All([.. generation.Lent])} ran as the main checkout's build made {(generation.Lent.Count == 1 ? "it" : "them")}, of the same sources, as no build of this tree made {(generation.Lent.Count == 1 ? "it" : "them")} yet");
        }
    }

    /// <summary>
    /// For each build of <paramref name="commandLines"/>, every generator its analyzers declare, and each analyzer it runs that
    /// cannot be read, with why - named from the tree's root as <paramref name="listing"/> spells it where it is below it: read
    /// through the one reader of an analyzer (<see cref="CSharpGenerators.DeclaredAt"/>), each assembly once for each id it is told by.
    /// </summary>
    private IReadOnlyList<CSharpBuildGenerators> GeneratorsOf(Listing listing, IReadOnlyList<CSharpCommandLineArguments> commandLines)
    {
        var builds = new List<CSharpBuildGenerators>();
        var reader = listing.Generators(fileSystem);

        foreach (var parsed in commandLines)
        {
            var declared = new SortedSet<string>(StringComparer.Ordinal);
            var unread = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var analyzer in Analyzers(parsed))
            {
                Work.Step();

                var (stands, otherwise) = listing.StandingFor(fileSystem, analyzer);
                var (generators, why) = reader.DeclaredAt(stands ?? analyzer);

                if (generators is null)
                {
                    // One of the tree's own is what a build of the repository's writes, which no sync runs.
                    var own = listing.PathOf(analyzer);
                    unread.Add($"its analyzer '{own ?? analyzer}' {why}{(own is not null && why == CSharpGenerators.NoFile ? $", for no sync builds a generator of the repository's: a build of its project does, and {CSharpLeftOut.NextSync}{(otherwise is null ? string.Empty : $"; the main checkout's is not taken for it, as {otherwise}")}" : string.Empty)}");
                    continue;
                }

                declared.UnionWith(generators);
            }

            builds.Add(new CSharpBuildGenerators([.. declared], [.. unread]));
        }

        return builds;
    }

    /// <summary>
    /// What a bind's projects' generators write, run in the order the projects are compiled (<see cref="CSharpCompiling.Order"/>):
    /// a project's after each project of the tree it references is planned, each project planned once they ran
    /// (<see cref="Plans"/>). Where its build's analyzers declare any generator, every one of them is run on the build's
    /// compilation by its build's own compiler in a child, as its build runs them, each deciding itself what it writes by what
    /// the compiler binds - so no text of a source decides whether one runs - given, for each reference to a project of the
    /// tree, the metadata of the graph's own compilation of the build it is to (<see cref="MetadataOf"/>) in place of that
    /// build's output, which may not be built; and left out a reference that is to nothing - one to a project's output no
    /// compilation stands for, one to an assembly that is not there - as the graph's compilation leaves it out, so the run
    /// compiles what the graph does and its generators see what the code names of a project it references as it stands; each
    /// left out is what they ran without (<see cref="CSharpGenerated.Without"/>), so the build's files are in doubt naming it,
    /// met by a change of the project it is to. What they wrote is kept while what it was made from holds (<see cref="From"/>),
    /// a run that stopped before them at errors, or ran them and failed at the build's own errors after, among it
    /// (<see cref="CSharpProjects.GenerateAsync"/>) - never where a generator of it failed or the run failed otherwise; nothing
    /// is run where they declare none.
    /// </summary>
    /// <param name="resolver">The resolver, which asks the build tool and starts the compiler.</param>
    /// <param name="files">Reads the tree's files and what the generators wrote, and writes the metadata.</param>
    /// <param name="store">Keeps what a build's metadata holds of each of its sources.</param>
    /// <param name="place">The graph's place, under which each project's generated sources and metadata are kept.</param>
    /// <param name="listing">The tree's listing, with the id of each file outside it, looked up once.</param>
    /// <param name="compilations">Each command line parsed once, and the plans.</param>
    /// <param name="compiling">The bind's compiling: its order, its one rule of what a reference is to, its compilations.</param>
    /// <param name="records">Each project's record by its path from the root: each made again here with what its generators wrote, and with what of its metadata was emitted.</param>
    /// <param name="entries">The tree's files, by which a source's blob is read.</param>
    private sealed class Generation(CSharpResolver resolver, IFileSystem files, OrchestrationStore store, string place, Listing listing, CSharpCompilations compilations, CSharpCompiling compiling, Dictionary<string, CSharpProjectRecord> records, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
    {
        private readonly Dictionary<string, string> _byFull = records.Values.ToDictionary(record => record.Read.Project, record => record.Project, compilations.Paths);
        private readonly Dictionary<string, string?> _made = new(compilations.Paths);
        private readonly Dictionary<string, string?> _holds = new(compilations.Paths);
        private readonly Dictionary<CSharpPlanned, (string? Metadata, string? File, string? Why)> _metadata = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, string> _contents = new(compilations.Paths);

        /// <summary>Each analyzer of the tree's own that a run was given the main checkout's of (<see cref="Listing.StandingFor"/>), by its path from the root.</summary>
        public SortedSet<string> Lent { get; } = new(StringComparer.Ordinal);

        /// <summary>Each project's record before this bind made anything of it.</summary>
        private readonly Dictionary<string, CSharpProjectRecord> _before = new(records, StringComparer.Ordinal);

        /// <summary>What a build's metadata holds of each of its sources as this bind read them, by the file it is kept in: written once those are held to the listing.</summary>
        private readonly List<(string File, CSharpMetadataSources Sources)> _sources = [];

        /// <summary>Whether a source was read otherwise than the tree lists it (<see cref="HeldToAsync"/>).</summary>
        private bool _otherwise;

        private readonly Dictionary<string, string> _generated = new(compilations.Paths);
        private readonly Dictionary<string, string> _written = new(compilations.Paths);

        /// <summary>What each build of each project compiles (<see cref="CSharpCompilations.Plan"/>), by the project's path from the root, with what its generators wrote.</summary>
        public Dictionary<string, IReadOnlyList<CSharpPlanned>> Plans { get; } = new(StringComparer.Ordinal);

        /// <summary>Each project whose generators ran, or whose metadata was emitted, this bind: what an earlier one kept of it may be named no more.</summary>
        public HashSet<string> Wrote { get; } = new(StringComparer.Ordinal);

        /// <summary>Runs each project's generators where they write anew, then plans it, in the order the projects are compiled.</summary>
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            foreach (var full in compiling.Order)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var project = _byFull[full];
                var record = records[project] = await GeneratedAsync(project, cancellationToken).ConfigureAwait(false);
                Plans[project] = compiling.Take(new CSharpProjectSources(record.Read, record.Made()));
            }
        }

        /// <summary>
        /// Whether each source the bind's compilers read since this was last asked was read as <paramref name="tree"/> lists it
        /// (<see cref="SourceReads.StandAsync"/>): where each was, what a build's metadata holds of its sources is written.
        /// </summary>
        public async Task<bool> HeldToAsync(CodeGraphTree tree, CancellationToken cancellationToken)
        {
            _otherwise |= !await compilations.Reads.StandAsync(Content, tree.ListedStillAsync, cancellationToken).ConfigureAwait(false);

            foreach (var (file, sources) in _otherwise ? [] : _sources)
            {
                files.CreateDirectory(Path.GetDirectoryName(file)!);
                store.WriteGraphResolved(file, CSharpMetadataSources.What, sources);
            }

            _sources.Clear();
            return !_otherwise;
        }

        /// <summary>
        /// The record of <paramref name="project"/> to keep: what this bind made of it, or, where a source was read otherwise than
        /// listed, with the metadata and what the generators wrote as it held them before, whose files are there still - what was made
        /// of that source is named by none.
        /// </summary>
        public CSharpProjectRecord Kept(string project)
            => _otherwise ? records[project] with { Generated = _before[project].Generated, Emitted = _before[project].Emitted } : records[project];

        /// <summary>What a source stands for in a key (<see cref="CSharpResolver.Content"/>), looked up once a bind.</summary>
        public string Content(string source)
            => _contents.TryGetValue(source, out var known) ? known : _contents[source] = resolver.Content(listing, source, entries);

        /// <summary>What a file a generator wrote stands for in a key: its content's digest, read once a bind.</summary>
        public string MadeContent(string file)
            => _generated.TryGetValue(file, out var known) ? known : _generated[file] = Digest(resolver.Text(file) ?? string.Empty);

        /// <summary>What a file the Razor generator wrote of a file of the repository's stands for in that file's tag: its content's digest, each path it writes named as every tree names it, read once a bind.</summary>
        public string WrittenContent(string file, KeyPlaces places)
            => _written.TryGetValue(file, out var known) ? known : _written[file] = Digest(places.Of(resolver.Text(file) ?? string.Empty));

        /// <summary>
        /// The record of <paramref name="project"/> with what the generators of each of its builds wrote: kept where what they
        /// were made from holds (<see cref="From"/>) and the files they wrote are there, else written again by the build's own
        /// compiler in a child, given the metadata of what it references; nothing where its analyzers declare no generator.
        /// </summary>
        private async Task<CSharpProjectRecord> GeneratedAsync(string project, CancellationToken cancellationToken)
        {
            var record = records[project];
            var commandLines = compilations.CommandLines(record.Read);
            var generated = new List<CSharpGeneratedRecord>();

            for (var at = 0; at < record.Read.Builds.Count; at++)
            {
                var build = record.Read.Builds[at];

                if (at >= record.Generators.Count || record.Generators[at].Declared.Count == 0)
                {
                    generated.Add(new CSharpGeneratedRecord(string.Empty, new CSharpGenerated([], null)));
                    continue;
                }

                var given = new Dictionary<string, string?>(compilations.Paths);
                var without = new List<CSharpLeftOut>();
                var from = From(record, build, commandLines[at], given, without, cancellationToken);

                if (at < record.Generated.Count && record.Generated[at] is { Generated.Why: null } made && made.From == from && made.Generated.Files.All(files.FileExists))
                {
                    generated.Add(made);
                    continue;
                }

                Wrote.Add(project);
                Lent.UnionWith(Analyzers(commandLines[at]).Where(analyzer => listing.StandingFor(files, analyzer).File is not null).Select(analyzer => $"'{listing.PathOf(analyzer) ?? analyzer}'"));

                foreach (var input in InputsOf(commandLines[at]))
                {
                    compilations.Reads.Give(input);
                }

                var run = await resolver.Asker.GenerateAsync(record.Read, build, GeneratedPlace(place, project, at), resolver.GeneratingPlace(place, project, at), given, compilations.AsGiven, compilations.Root, cancellationToken).ConfigureAwait(false);
                generated.Add(new CSharpGeneratedRecord(from, run with { Why = run.Why is { } failed ? compilations.Said(failed) : null, Stopped = run.Stopped is { } stopped ? compilations.Said(stopped) : null, Without = without, Razor = CSharpRazor.SourcesOf(run.Files, resolver.Text) }));
            }

            return record with { Generated = generated };
        }

        /// <summary>Each file whose content a run of the generators of <paramref name="parsed"/>'s build reads: its sources, its additional files and its analyzer configurations.</summary>
        private static IEnumerable<string> InputsOf(CSharpCommandLineArguments parsed)
            => parsed.SourceFiles.Select(source => source.Path).Concat(parsed.AdditionalFiles.Select(file => file.Path)).Concat(parsed.AnalyzerConfigPaths);

        /// <summary>
        /// The digest of what the generators of <paramref name="build"/> write from, which a run of them is kept by: its command
        /// line; the content of each source, additional file and analyzer configuration it names; the id of its compiler and of
        /// each analyzer it runs (<see cref="CSharpAssemblyIds"/>) - whose generators are what runs, so one rewritten in place
        /// runs them again whatever moved besides; and what each reference it is given is to (<see cref="CSharpCompiling.ReferencesOf"/>):
        /// the digest of the metadata of the graph's compilation of a project's build (<see cref="MetadataOf"/>), why a reference is
        /// to nothing, and the id of an assembly outside - never its restore's assets, which its compiler does not read. Each
        /// reference the run is given otherwise than its command line says is put in <paramref name="given"/>: the file of a
        /// build's metadata, or null where it is left out - and each left out put in <paramref name="without"/>, with the
        /// project it is to and why, or that the assembly is not there: what its generators run without, said of each file of
        /// the build (<see cref="CSharpProjectRecord.Made"/>), which a run kept by this digest keeps, as it holds each.
        /// </summary>
        private string From(CSharpProjectRecord record, CSharpBuild build, CSharpCommandLineArguments parsed, Dictionary<string, string?> given, List<CSharpLeftOut> without, CancellationToken cancellationToken)
        {
            var from = new StringBuilder();
            from.Append(Revision).Append('\n').Append(string.Join('\n', build.Arguments)).Append('\n');

            foreach (var input in InputsOf(parsed))
            {
                Work.Step();
                from.Append("input\0").Append(input).Append('\0').Append(Content(input)).Append('\n');
            }

            if (record.Read.Compiler is { } compiler)
            {
                Id("compiler", compiler);
            }

            foreach (var analyzer in Analyzers(parsed))
            {
                Work.Step();
                Id("analyzer", analyzer);

                if (listing.StandingFor(files, analyzer).File is { } lent)
                {
                    given[analyzer] = lent;
                }
            }

            foreach (var to in compiling.ReferencesOf(record.Read.Project, build, parsed))
            {
                Work.Step();

                if (to.Build is { } other)
                {
                    var (metadata, file, why) = MetadataOf(other, cancellationToken);
                    from.Append("project\0").Append(to.Path).Append('\0').Append(metadata ?? $"none\0{why}").Append('\n');

                    if (why is null)
                    {
                        given[to.Path] = file;
                    }
                    else
                    {
                        LeftOut(to.Path, CSharpUnreferenced.Of(other.Project, why, compilations));
                    }
                }
                else if (to.Unreferenced.Count > 0)
                {
                    from.Append("none\0").Append(to.Path).Append('\0').Append(string.Join('\0', to.Unreferenced.Select(unreferenced => $"{unreferenced.Project}\0{unreferenced.Why}"))).Append('\n');

                    foreach (var unreferenced in to.Unreferenced)
                    {
                        LeftOut(to.Path, unreferenced);
                    }
                }
                else if (Id("assembly", to.Path) is { Id: null, Unread: null })
                {
                    LeftOut(to.Path, null);
                }
            }

            return Digest(from.ToString());

            // A reference left out of the run, to a project of the tree with why as every tree says it (CSharpUnreferenced.Of),
            // or to an assembly that is not there: the one place what the run is given of it and what they ran without are said -
            // its file by its path from the tree's root where it is in the tree.
            void LeftOut(string path, CSharpUnreferenced? unreferenced)
            {
                given[path] = null;
                without.Add(unreferenced is null ? CSharpLeftOut.NotThere(listing.PathOf(path) ?? path, SourceOf(path)) : CSharpLeftOut.To(listing.PathOf(path) ?? path, _byFull[unreferenced.Project], unreferenced));
            }

            // The project of the tree the build tool says writes the file of a reference.
            string? SourceOf(string path)
                => build.References.FirstOrDefault(reference => reference.Project is not null && listing.Paths.Equals(Path.GetFullPath(reference.Path, Path.GetDirectoryName(record.Read.Project)!), path)) is { Project: { } source } ? listing.PathOf(source) : null;

            (string? Id, string? Unread) Id(string kind, string path)
            {
                var id = listing.IdOf(files, path, assembly: true);
                from.Append(kind).Append('\0').Append(path).Append('\0').Append(id.Unread is null ? id.Id ?? "absent" : "unread").Append('\n');
                return id;
            }
        }

        /// <summary>
        /// The digest of the metadata of the graph's compilation of <paramref name="build"/> - a build of a project planned - and the
        /// file it is kept in, under the build's place of the graph's (<see cref="MetadataFolder"/>); or why there is none. Kept in
        /// its project's record (<see cref="CSharpProjectRecord.Emitted"/>) while what its compilation is made of holds
        /// (<see cref="MadeOf"/>) and the file is there, so a project nothing of which moved is not compiled for it; else
        /// while what of that the metadata holds is the same (<see cref="HoldsOf"/>) - a change inside a body leaves it so - and
        /// else emitted again (<see cref="CSharpCompiling.Metadata"/>), told once a bind however many projects reference it.
        /// </summary>
        private (string? Metadata, string? File, string? Why) MetadataOf(CSharpPlanned build, CancellationToken cancellationToken)
        {
            if (_metadata.TryGetValue(build, out var known))
            {
                return known;
            }

            var project = _byFull[build.Project];
            var plans = Plans[project];
            var at = 0;

            while (!ReferenceEquals(plans[at], build))
            {
                at++;
            }

            var made = MadeOf(build.Project);
            var record = records[project];
            var others = record.Emitted.Where(emitted => emitted.Build != at).ToList();

            if (record.Emitted.FirstOrDefault(emitted => emitted.Build == at) is { } kept && files.FileExists(kept.File))
            {
                if (kept.Made != made)
                {
                    if (kept.Holds is null || HoldsOf(build.Project) != kept.Holds)
                    {
                        return Emit();
                    }

                    Kept(kept with { Made = made });
                }

                return _metadata[build] = (kept.Metadata, kept.File, null);
            }

            return Emit();

            void Kept(CSharpEmitted emitted) => records[project] = record with { Emitted = [.. others.Append(emitted).OrderBy(each => each.Build)] };

            (string? Metadata, string? File, string? Why) Emit()
            {
                var image = compiling.Metadata(build, cancellationToken);

                if (image.Bytes is not { } bytes)
                {
                    records[project] = record with { Emitted = others };
                    return _metadata[build] = (null, null, image.Why);
                }

                // Beside the one its record names, never over it: a bind that stops before it keeps the record leaves that as it was.
                Wrote.Add(project);
                var digest = FileContentHash.Of(bytes);
                var folder = Path.Combine(GeneratedPlace(place, project, at), MetadataFolder, CSharpProjects.FolderOf(digest));
                files.CreateDirectory(folder);
                var file = Path.Combine(folder, $"{image.Name}.dll");
                files.WriteAtomic(file, stream => stream.Write(bytes), cancellationToken);
                Kept(new CSharpEmitted(at, made, digest, file) { Holds = HoldsOf(build.Project) });
                return _metadata[build] = (digest, file, null);
            }
        }

        /// <summary>
        /// The digest of what of all the compilation of each build of the project at <paramref name="full"/> is made of
        /// (<see cref="MadeOf"/>) the metadata of one holds: each source by what of it the metadata holds, read of the sources
        /// alone that are not what they were (<see cref="SourcesOf"/>). Null where that is not told. Told once a bind.
        /// </summary>
        private string? HoldsOf(string full) => Of(full, _holds, (project, at, plan) =>
        {
            if (plan.Elsewhere is not null)
            {
                return _ => null;
            }

            var sources = SourcesOf(project, at, plan);
            var nameOf = NameOf(project, at, plan);
            return source => sources?.GetValueOrDefault(nameOf(source))?.Metadata;
        });

        /// <summary>
        /// What the metadata of <paramref name="plan"/>'s build, at <paramref name="at"/> among those of the project at
        /// <paramref name="full"/>, holds of each of its sources and of each file its generators wrote: as the graph keeps it of one
        /// whose content is what it was, the build's command line being too; else read of it, and kept. Null where one says nothing.
        /// </summary>
        private Dictionary<string, CSharpMetadataSource>? SourcesOf(string full, int at, CSharpPlanned plan)
        {
            var file = Path.Combine(GeneratedPlace(place, _byFull[full], at), MetadataSourcesFile);
            var by = Digest(string.Join('\n', (plan.Build?.Arguments ?? []).Prepend(Revision.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            var kept = store.ReadGraphResolved<CSharpMetadataSources>(file, CSharpMetadataSources.What) is { } read && read.By == by ? read.Sources : [];
            var before = kept.ToDictionary(source => source.File, compilations.Paths);
            var (contentOf, nameOf) = (ContentOf(plan), NameOf(full, at, plan));
            var sources = new List<CSharpMetadataSource>();
            var written = plan.Generated.ToHashSet(compilations.Paths);
            IReadOnlyDictionary<string, SyntaxTree>? built = null;

            foreach (var source in plan.Sources.Concat(plan.Generated).Distinct(compilations.Paths))
            {
                Work.Step();
                var (content, name) = (contentOf(source), nameOf(source));

                if (before.GetValueOrDefault(name) is { } was && was.Content == content)
                {
                    sources.Add(was);
                    continue;
                }

                if (((built ??= compiling.Built(plan)).GetValueOrDefault(source) ?? compiling.TreeOf(plan, source, written.Contains(source))) is not { } tree || CSharpMetadataText.Of(tree) is not { } metadata)
                {
                    return null;
                }

                sources.Add(new CSharpMetadataSource(name, content, metadata));
            }

            if (!sources.SequenceEqual(kept))
            {
                _sources.Add((file, new CSharpMetadataSources(CSharpMetadataSources.CurrentSchema, by, sources)));
            }

            return sources.ToDictionary(source => source.File, compilations.Paths);
        }

        /// <summary>
        /// The digest of what the compilation of each build of the project at <paramref name="full"/> is made of, before any is
        /// made: the ids of the files outside the tree its compilation reads (<see cref="CSharpProjectRecord.Outside"/>), and of each
        /// build whether it compiles and why not, its command line, its sources' blobs, what its generators wrote, and what each
        /// reference is to - the same of the project a build of which it is to, else why it is to nothing. Told once a bind.
        /// </summary>
        private string MadeOf(string full) => Of(full, _made, (_, _, plan) => ContentOf(plan))!;

        /// <summary>What each source of <paramref name="plan"/>'s build, and each file its generators wrote, stands for in a key.</summary>
        private Func<string, string> ContentOf(CSharpPlanned plan)
        {
            var generated = plan.Generated.ToHashSet(compilations.Paths);
            return source => generated.Contains(source) ? MadeContent(source) : Content(source);
        }

        /// <summary>
        /// What names each source of <paramref name="plan"/>'s build, at <paramref name="at"/> among those of the project at
        /// <paramref name="full"/>, where what it holds is said beside: its path, and of a file its generators wrote its path in the
        /// folder of that run, whose own name says what every file of it holds.
        /// </summary>
        public Func<string, string> NameOf(string full, int at, CSharpPlanned plan)
        {
            var generated = plan.Generated.ToHashSet(compilations.Paths);
            var folder = Path.Combine(GeneratedPlace(place, _byFull[full], at), CSharpProjects.GeneratedFolder);
            return source => generated.Contains(source) && Path.GetRelativePath(folder, source) is var below && below.IndexOf(Path.DirectorySeparatorChar) is > 0 and var end ? below[(end + 1)..] : source;
        }

        /// <summary>
        /// The digest of what the compilation of each build of the project at <paramref name="full"/> is made of, each source and each
        /// file its generators wrote standing for what <paramref name="content"/> says of it, kept in <paramref name="told"/>; null
        /// where that says nothing of one.
        /// </summary>
        private string? Of(string full, Dictionary<string, string?> told, Func<string, int, CSharpPlanned, Func<string, string?>> content)
        {
            if (told.TryGetValue(full, out var known))
            {
                return known;
            }

            var project = _byFull[full];
            var made = new StringBuilder();
            made.Append(Revision).Append('\n').Append(records[project].Outside).Append('\n');

            foreach (var (at, plan) in Plans[project].Index())
            {
                var (holds, nameOf) = (content(full, at, plan), NameOf(full, at, plan));
                made.Append("build\0").Append(plan.TargetFramework).Append('\0').Append(plan.Compiles).Append('\0').Append(plan.Why).Append('\n');
                made.Append(string.Join('\n', plan.Build?.Arguments ?? [])).Append('\n');

                foreach (var source in plan.Sources.Concat(plan.Generated))
                {
                    Work.Step();

                    if (holds(source) is not { } held)
                    {
                        return told[full] = null;
                    }

                    made.Append(nameOf(source)).Append('\0').Append(held).Append('\n');
                }

                if (plan is not { Build: { } build, CommandLine: { } line })
                {
                    continue;
                }

                foreach (var to in compiling.ReferencesOf(full, build, line))
                {
                    Work.Step();

                    if (to.Build is not null && Of(to.Build.Project, told, content) is null)
                    {
                        return told[full] = null;
                    }

                    made.Append(to.Build is { } other ? $"project\0{to.Path}\0{told[other.Project]}" : $"none\0{to.Path}\0{string.Join('\0', to.Unreferenced.Select(unreferenced => $"{unreferenced.Project}\0{unreferenced.Why}"))}").Append('\n');
                }
            }

            return told[full] = Digest(made.ToString());
        }
    }

    /// <summary>
    /// The key of each project: its record's revision, the ids of the files outside the tree its compilation reads - its
    /// compiler, its analyzers, the assemblies it is given, its key file (<see cref="CSharpProjectRecord.Outside"/>), never what its build
    /// tool alone reads to answer, its restore's assets or a file an item names - never a build file of the tree, whose effect its build tool's answer
    /// says - each build's command line, each name of an item type it makes that its build tool does not tell
    /// (<see cref="CSharpBuild.Untold"/>), why what its evaluation looked at to decide what it imports cannot be watched
    /// (<see cref="CSharpItemTypes.Unkept"/>), what its build tool refuses in its response files (<see cref="CSharpItemTypes.Refused"/>),
    /// and why it does not compile, its sources by their blobs - or their
    /// content's digest where the tree lists them not - each with whether it is a file of the repository's (<see cref="Held.Repository"/>, <see cref="CSharpBinder.PathOf(string, HashSet{string}, string, StringComparer)"/>) -
    /// which names a reference to what it declares by its node, else binds it through what it declares, so a file the graph comes to keep
    /// out or links again, its text as it was, binds again each file that may name it - what its generators wrote by its
    /// content's digest, which is never the repository's (written under the resolver's place), and the keys of the
    /// projects it references and of each project of the tree whose output its builds run as an analyzer - a source generator
    /// of the repository's, which no reference names: the assembly a build of it writes (<see cref="CSharpBuild.Outputs"/>) -
    /// so a move of a generator binds again each project that runs it; and the digest of the repository's assemblies
    /// (<see cref="Held.AssembliesKey"/>), never their text, which grows with the tree; made from what each build compiles as its command line says it
    /// (<see cref="CSharpCompilations.Plan"/>), before anything is compiled, each command line read of its one parse
    /// (<paramref name="compilations"/>), each source and each file a generator wrote read once a bind, as what its generators
    /// write is made of them (<paramref name="generation"/>). A project a build references is the one its build marks the
    /// reference with, or each a build of which writes the file it names by its path alone or the file it copies, and the
    /// project whose output an analyzer is each a build of which writes it, as the writers held say
    /// (<see cref="CSharpWriters"/>) - which projects may write what no build is told to (<see cref="CSharpWriters.MayWrite"/>)
    /// that digest holds. <paramref name="builds"/> are the planned builds by their project's full path. Each path a key
    /// holds is named by where it stands in the tree, or in the place the resolver keeps, never by where those stand
    /// (<see cref="Held.Places"/>): a worktree's project whose build reads what the main checkout's reads has its key, so each
    /// file of it keeps the binding the base holds - the lines of which project writes each file put in order once named so
    /// (<see cref="KeyPlaces.Lines"/>), never by the paths they were, whose order is where the tree stands beside that place.
    /// What says why something of the project's own is not so is held as it is said, so one naming a path of its tree is bound by
    /// each tree for itself; why a project it is compiled without may write what it references is held with that digest, its
    /// paths named; and why a reference of its builds is left out - one its compilation or its generators' run is made without -
    /// is said as every tree says it where it is made (<see cref="CSharpCompilations.Said"/>), the one text its files' doubts say,
    /// and its key holds where its generators ran without the project (through the build's <see cref="CSharpPlanned.Why"/>) -
    /// else what that text is made of: the referenced project's key, the lines of which project writes each file -, so
    /// what the base holds is as true of each tree. A step each character of a key digested, so keying is linear in what the
    /// projects keyed compile.
    /// </summary>
    /// <param name="records">Each project's record, by the project.</param>
    /// <param name="builds">The planned builds, by their project's full path.</param>
    /// <param name="state">What is held of the tree: the repository's assemblies as a key holds them, which project's build writes each file, how a key names a path below the tree or below what the resolver keeps of it, and the files of the repository whose declarations the graph links, as the binder is given them.</param>
    /// <param name="compilations">Each command line the records hold, parsed once.</param>
    /// <param name="generation">What each source and each file a generator wrote holds.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="held">The key of each project <paramref name="records"/> do not hold, as the last bind made it, by its full path: one the change does not reach; none where every project is keyed.</param>
    /// <param name="edges">Each project's full path put in with the projects whose keys its key holds, by their full paths.</param>
    private static Dictionary<string, string> Keys(IReadOnlyDictionary<string, CSharpProjectRecord> records, IReadOnlyDictionary<string, List<CSharpPlanned>> builds, Held state, CSharpCompilations compilations, Generation generation, string root, IReadOnlyDictionary<string, string>? held, Dictionary<string, SortedSet<string>> edges)
    {
        var (writers, places, repository) = (state.Writers, state.Places, state.Repository);
        var paths = compilations.Paths;
        var byFull = records.Values.ToDictionary(record => record.Read.Project, record => record.Project, paths);
        var keys = new Dictionary<string, string>(paths);
        var making = new HashSet<string>(paths);

        foreach (var record in records.Values)
        {
            Of(record.Read.Project);
        }

        return records.Values.ToDictionary(record => record.Read.Project, record => keys[record.Read.Project], StringComparer.Ordinal);

        string Of(string full)
        {
            Work.Step();

            if (keys.TryGetValue(full, out var done))
            {
                return done;
            }

            // A project the change does not reach keeps the key the last bind made it (held). Keyed by its path alone where it
            // is reached: a project no record holds - one the listing did not read, which nothing compiles, so a reference to
            // it is to nothing, said with why (CSharpCompilations.Compile), whatever its files hold - and one reached again
            // while its key is made (a cycle), which what reaches it again is compiled without there.
            if (!byFull.TryGetValue(full, out var project))
            {
                return held?.GetValueOrDefault(full) ?? places.Of(full);
            }

            if (!making.Add(full))
            {
                return places.Of(full);
            }

            var key = new StringBuilder();
            var with = compilations.BoundWithOf(records[project].Read);
            key.Append(Revision).Append('\n').Append(project).Append('\n').Append(CSharpExtractor.Name).Append('\n').Append(with.Sdk).Append('\0').Append(with.Compiler).Append('\n')
                .Append(records[project].Outside).Append('\n').Append(state.AssembliesKey).Append('\n');

            var apart = Apart(builds.GetValueOrDefault(full) ?? []);

            foreach (var (at, build) in (builds.GetValueOrDefault(full) ?? []).Index())
            {
                key.Append("build\0").Append(build.TargetFramework).Append('\0').Append(build.Why).Append('\n');

                // Which of the repository's files this build compiles, where another of the project's does not: with the project, all that says which builds compile a file.
                foreach (var source in apart[at])
                {
                    key.Append("apart\0").Append(source).Append('\n');
                }

                foreach (var source in build.Sources)
                {
                    Work.Step();

                    if (Linked(source) is var how and not '1')
                    {
                        key.Append(places.Of(source)).Append('\0').Append(generation.Content(source)).Append('\0').Append(how).Append('\n');
                    }
                }

                // What its Razor generator wrote of a file of the repository's is that file's to say, as its text is (Tagged); and
                // each other is named in its run's folder, whose own name moves with every file the run wrote.
                var nameOf = generation.NameOf(full, at, build);

                foreach (var made in build.Generated.Where(made => build.Razor?.GetValueOrDefault(made) is not { } razor || Linked(razor) != '1'))
                {
                    key.Append(places.Of(nameOf(made))).Append('\0').Append(generation.MadeContent(made)).Append('\n');
                }
            }

            var read = records[project].Read;
            var commandLines = compilations.CommandLines(read);

            // The projects a build references, and those that make its generators, in the order of the names the key gives them:
            // in that of their full paths, one outside the tree stands before or after one in it by where the tree stands.
            for (var at = 0; at < read.Builds.Count; at++)
            {
                var build = read.Builds[at];
                key.Append(places.Of(string.Join('\n', Options(build, commandLines[at], Path.GetDirectoryName(full)!)))).Append('\n');

                if (build.Untold.Count > 0)
                {
                    key.Append("untold\0").Append(string.Join('\0', build.Untold)).Append('\n');
                }

                if (build.ItemTypes?.Unkept is { } unkept)
                {
                    key.Append("unkept\0").Append(unkept.Kind).Append('\0').Append(unkept.Why).Append('\n');
                }

                if (build.ItemTypes?.Refused is { } refused)
                {
                    key.Append("refused\0").Append(refused).Append('\n');
                }

                foreach (var reference in build.References.SelectMany(writers.ProjectsOf).Distinct(paths).OrderBy(places.Of, StringComparer.Ordinal))
                {
                    key.Append("project\0").Append(Of(reference)).Append('\n');
                    Edge(full, reference);
                }

                foreach (var generator in Analyzers(commandLines[at]).SelectMany(analyzer => writers.Writing(Path.GetFullPath(analyzer, Path.GetDirectoryName(full)!))).Distinct(paths).OrderBy(places.Of, StringComparer.Ordinal))
                {
                    key.Append("generator\0").Append(Of(generator)).Append('\n');
                    Edge(full, generator);
                }
            }

            return keys[full] = Digest(Work.Text(key.ToString()));
        }

        // The repository's files each of a project's builds that compiles does and not every other does, in order: of one build, none.
        List<IReadOnlyList<string>> Apart(IReadOnlyList<CSharpPlanned> its)
        {
            var compiled = its.Select(build => build.Compiles ? state.SourcesOf(build, root) : null).ToList();
            var by = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var source in compiled.Count(sources => sources is not null) > 1 ? compiled.SelectMany(sources => sources ?? []) : [])
            {
                Work.Step();
                by[source] = by.GetValueOrDefault(source) + 1;
            }

            var all = compiled.Count(sources => sources is not null);
            return [.. compiled.Select(sources => (IReadOnlyList<string>)[.. (sources ?? []).Where(source => by.GetValueOrDefault(source, all) < all).Order(StringComparer.Ordinal)])];
        }

        // Whether the binder takes a source a build compiles as the repository's, by the one owner of that; and of one it does
        // not, whether the tree lists it (Listing.Holds) - a file the graph keeps out, which what the project's own code reaches
        // is said of -, never whether it stands below the root: what a build writes there, in the place the resolver keeps of
        // the main checkout among it, is no file of the tree, and a worktree's key names it alike.
        char Linked(string file) => CSharpBinder.PathOf(root, repository, file, paths) is not null ? '1' : state.Listing.Holds(file) ? '2' : '0';

        // A build's command line but the files of the repository's it compiles: which those are, and what each holds, is each
        // file's own to say (Reach), never its whole project's. One written through a folder above is told by where it leads.
        IEnumerable<string> Options(CSharpBuild build, CSharpCommandLineArguments line, string directory)
        {
            var sources = line.SourceFiles.Select(source => source.Path).Where(source => Linked(source) == '1').Select(Path.GetFullPath).ToHashSet(paths);
            return build.Arguments.Where(argument => argument.Length == 0 || !sources.Contains(Path.GetFullPath(argument.Trim('"'), directory)));
        }

        // The project at full holds other's key in its own.
        void Edge(string full, string other) => (edges.TryGetValue(full, out var its) ? its : edges[full] = new SortedSet<string>(StringComparer.Ordinal)).Add(other);
    }

    /// <summary>
    /// How a project's key names a path: one below the tree's root, or below the place the resolver keeps what it made of the
    /// tree at, by where it stands there, so the key of a project is the same wherever its tree stands - an agent's worktree,
    /// the main checkout - and whichever view's place holds what was made of it; every other path as it is. The place is looked
    /// for first, for the main checkout's holds it.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="place">Where the resolver keeps what it made of the tree.</param>
    /// <param name="paths">How the tree's file system compares paths.</param>
    private sealed class KeyPlaces(string root, string place, StringComparer paths)
    {
        /// <summary>
        /// <paramref name="text"/> - a path, or text that writes paths, a command line among it - with each path below the place or
        /// the root named by where it stands there. A step each folder met.
        /// </summary>
        public string Of(string text) => PathsInText.Named(PathsInText.Named(text, place, paths, "\u0001kept"), root, paths, "\u0001tree");

        /// <summary>
        /// The lines of <paramref name="text"/>, which writes a set of them, each named as <see cref="Of(string)"/> names it
        /// and then put in order: ordered by the paths they were, those below the place stand before or after those below the
        /// root by where the two stand, and one project had another key in a worktree that stands the other way round to the
        /// place than the main checkout does.
        /// </summary>
        public string Lines(string text) => string.Join('\n', Of(text).Split('\n').Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Why no compilation binds <paramref name="path"/>: what was said of the project nearest above it a build of which does
    /// not compile - or of the file itself, where it is a file-based app - (<see cref="UncompiledOf(CSharpProjectRecord, IReadOnlyDictionary{string, List{CSharpPlanned}})"/>), as <paramref name="state"/> answers it of a folder (<see cref="Held.UncompiledIn"/>) - each folder from
    /// its own up looked at once - else that no project's build compiles it. Where none of that project's builds compiles, what
    /// it lacks to be bound at all (<see cref="ExtractLack"/>), for which every test of it runs where a change comes to it; and
    /// so of a Razor file whose project's generators failed or stopped before they wrote its C#,
    /// though the project's C# is compiled: nothing says what its Razor files name.
    /// </summary>
    private static (string Why, ExtractLack? Lack) UnboundWhy(string path, Held state)
    {
        var lacking = CSharpRazor.Is(path) ? state.UngeneratedAt(path) : null;

        // From the file itself, which an app of its own holds (HoldingOf).
        for (var folder = path; ; folder = CodeGraphIds.DirectoryOf(folder))
        {
            Work.Step();

            if (state.UncompiledIn(folder) is var (project, why))
            {
                return why.StartsWith(NotCompiled(project), StringComparison.Ordinal) ? (why, new ExtractLack(CSharpExtractor.Name, why) { Project = project })
                    : lacking is not null ? (lacking.Why, lacking) : (why, null);
            }

            if (folder.Length == 0)
            {
                return lacking is not null ? (lacking.Why, lacking)
                    : (!CSharpRazor.Is(path) ? "no project's build compiles it" : NoRazor, null);
            }
        }
    }

    /// <summary>
    /// The Razor files of the tree a build of <paramref name="record"/>'s project gives its generators and no run of them wrote
    /// C# of, with what kept the first run that failed, or stopped, from writing each it was given: a run is asked of its own build alone, for a
    /// file another build's run wrote is bound as that build compiles it, and what this one's names in it nothing says.
    /// </summary>
    /// <param name="record">The project's record, with what its generators wrote.</param>
    /// <param name="lines">Its builds' command lines (<see cref="CSharpCompilations.CommandLines"/>).</param>
    /// <param name="listing">The tree.</param>
    /// <param name="added">Each Razor file its builds are given beside those the command lines name, by its full path.</param>
    private static Ungenerated UngeneratedOf(CSharpProjectRecord record, IReadOnlyList<CSharpCommandLineArguments> lines, Listing listing, IReadOnlyList<string> added)
    {
        var made = record.Made();
        var written = made.SelectMany(run => run.Razor?.Values ?? []).ToHashSet(listing.Paths);
        var files = new SortedSet<string>(StringComparer.Ordinal);
        string? why = null;

        foreach (var (at, line) in lines.Index())
        {
            var run = made.ElementAtOrDefault(at);
            var its = why is null && run?.Why is not null ? (run.Razor?.Values ?? []).ToHashSet(listing.Paths) : null;

            foreach (var file in line.AdditionalFiles.Select(file => Path.GetFullPath(file.Path)).Concat(added).Where(CSharpRazor.Is))
            {
                Work.Step();

                if (listing.PathOf(file) is not { } path)
                {
                    continue;
                }

                if (!written.Contains(file))
                {
                    files.Add(path);
                }

                if (its?.Contains(file) == false)
                {
                    why ??= run!.Why;
                }
            }
        }

        // Read to the first that is one: whether its builds name a file of the tree at all.
        var names = lines.SelectMany(line => line.SourceFiles.Select(file => file.Path).Concat(line.AdditionalFiles.Select(file => file.Path))).Concat(added)
            .Any(file => listing.PathOf(Path.GetFullPath(file)) is not null);

        return new Ungenerated([.. files], why, names);
    }

    /// <summary>What a project's generators were given and did not write (<see cref="UngeneratedOf"/>).</summary>
    /// <param name="Files">Each Razor file of the tree its builds give them and no run wrote C# of, by its path from the root, in order.</param>
    /// <param name="Why">What kept the first run that failed, or stopped, from writing each Razor file it was given; null where each such run wrote every one.</param>
    /// <param name="Names">Whether its builds' command lines name a file of the tree.</param>
    private sealed record Ungenerated(IReadOnlyList<string> Files, string? Why, bool Names);

    /// <summary>Why a Razor file of a project that compiles is bound by nothing: what its build's Razor generator writes is what is compiled of it.</summary>
    internal const string NoRazor = "no project's build compiles it: the SDK's Razor generator wrote no C# of it";

    /// <summary>How the why of every Razor file of a project begins whose generators failed, or stopped, before the C# of each was written, whatever of it was: its Razor is bound to nothing whole (<see cref="ExtractLack"/>).</summary>
    internal const string NoneWritten = "the C# of each of the project's Razor files was not written";

    /// <summary>What a source stands for in a key: its blob where the tree lists it, else its content's digest, else that it is not there.</summary>
    private string Content(Listing listing, string source, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        => listing.PathOf(source) is { } path && entries.TryGetValue(path, out var entry) && entry.Blob is { } blob ? blob
            : Text(source) is { } text ? Digest(text)
            : SourceReads.Absent;

    /// <summary>The text of the file at <paramref name="path"/>, as the compiler is given it (<see cref="CSharpCompilations.TextOf"/>); null where it is not there.</summary>
    private string? Text(string path) => CSharpCompilations.TextOf(fileSystem, path);

    /// <summary>The SHA-256 of <paramref name="text"/>, in lowercase hexadecimal.</summary>
    private static string Digest(string text) => FileContentHash.OfText(text);

    /// <summary>
    /// What a tree's listing gives every project's record: its projects, the digest of its props and targets files, its other
    /// build files by their folders, its files in order with their blobs - and the id of each file outside it a record reads,
    /// looked up once.
    /// </summary>
    private sealed class Listing
    {
        private readonly string _root;
        private readonly SortedSet<string> _files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _blobs;

        /// <summary>The folder of each of the tree's projects, by its path from the root: a C# file below none is an orphan (<see cref="Orphans"/>).</summary>
        private readonly HashSet<string> _projectFolders;
        private readonly Dictionary<string, List<string>> _buildsAt = new(StringComparer.Ordinal);

        /// <summary>Each file and folder the tree lists, by its path from the root as the tree's file system compares paths, with the listing's own spelling of it.</summary>
        private readonly Dictionary<string, string> _spelled;
        private readonly HashSet<string> _builds;

        /// <summary>Each file-based app of the tree, by its path from the root, with the digest of what it says of its build (<see cref="CodeGraphFileEntry.App"/>).</summary>
        private readonly Dictionary<string, string> _apps = new(StringComparer.Ordinal);

        /// <summary>The same by each folder they lie below (<see cref="AppsBelow"/>); null until one is asked of.</summary>
        private Dictionary<string, List<string>>? _appsBelow;
        private readonly Dictionary<string, (string? Id, string? Unread)> _assemblies;
        private readonly Dictionary<string, (string? Id, string? Unread)> _contents;

        /// <summary>
        /// The id by its content each path read again held before it was forgotten (<see cref="ReadAgain"/>), the last time it
        /// was: a bind reads a path again once at most, so for what the bind read again it is the judgement's read. Only what
        /// the bind read again is asked of it (<see cref="Kept"/>, <see cref="MovedSinceForgotten"/>).
        /// </summary>
        private readonly Dictionary<string, (string? Id, string? Unread)> _forgotten;
        private readonly Dictionary<string, (string? State, string? Unread)> _probes;
        private readonly Dictionary<string, MSBuildResponseFiles.Evaluated> _responded = new(StringComparer.Ordinal);
        private CSharpGenerators? _generators;

        public Listing(string root, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, StringComparer paths)
        {
            Paths = paths;
            _assemblies = new(paths);
            _contents = new(paths);
            _forgotten = new(paths);
            _probes = new(paths);
            GlobalJsons = new(paths);
            _blobs = new(paths);
            _spelled = new(paths);

            var imports = new StringBuilder();
            var importPaths = new StringBuilder();
            var projects = new List<string>();
            var sources = new List<string>();

            foreach (var (path, entry) in entries.OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                Work.Step();

                var name = path[(path.LastIndexOf('/') + 1)..];
                _files.Add(path);
                _blobs[path] = entry.Blob ?? string.Empty;
                _spelled.TryAdd(path, path);

                // Each folder above it, up to the first already spelled: every folder once, however many files it holds.
                for (var folder = CodeGraphIds.DirectoryOf(path); folder.Length > 0 && _spelled.TryAdd(folder, folder); folder = CodeGraphIds.DirectoryOf(folder))
                {
                    Work.Step();
                }

                if (ImportEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)))
                {
                    imports.Append(path).Append('\0').Append(entry.Blob).Append('\n');
                    importPaths.Append(path).Append('\n');
                }
                else if (FoundAt(path) is { } folder)
                {
                    (_buildsAt.TryGetValue(folder, out var at) ? at : _buildsAt[folder] = []).Add($"{path}\0{entry.Blob}");
                }

                if (IsProject(name))
                {
                    projects.Add(path);
                }
                else if (IsSource(name))
                {
                    sources.Add(path);

                    if (entry.App is { } app)
                    {
                        projects.Add(path);
                        _apps[path] = app;
                    }
                }
            }

            _root = root;
            _builds = projects.Select(project => Full(root, project)).ToHashSet(paths);
            Projects = projects;
            Imports = Digest(imports.ToString());
            ImportPaths = Digest(importPaths.ToString());
            _projectFolders = projects.Where(IsProject).Select(CodeGraphIds.DirectoryOf).ToHashSet(StringComparer.Ordinal);

            var orphans = new StringBuilder();

            foreach (var source in sources)
            {
                if (!BelowAProject(source))
                {
                    orphans.Append(source).Append('\n');
                }
            }

            Orphans = Digest(orphans.ToString());
        }

        /// <summary>Whether a file of that name is one its project's build compiles by its text and its build tool never reads: a C# file, or a Razor one (<see cref="CSharpRazor.Is"/>).</summary>
        private static bool IsSource(string name) => name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || CSharpRazor.Is(name);

        /// <summary>Whether the file at <paramref name="path"/> is below a project's folder: each folder above it looked at once.</summary>
        private bool BelowAProject(string path)
        {
            for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
            {
                Work.Step();

                if (_projectFolders.Contains(folder))
                {
                    return true;
                }

                if (folder.Length == 0)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Takes <paramref name="changed"/>, the paths a change touched, as <paramref name="entries"/> now hold them, a step each
        /// - where none is what every project may read, but one the listing holds spelled as the change spells it - the path
        /// itself where the listing spells it, else its nearest folder the listing spells (<see cref="Respelled"/>) - with the
        /// very blob it was, which moves nothing of the listing, so the listing's digests and its
        /// projects stand (a project a failure let go, named by the change with nothing of it moved): a props or targets
        /// file (<see cref="Imports"/>), a build file found by its name (<see cref="FoundByName"/>), a project file, a
        /// global.json or a response file of the build tool's, a C# file coming or going below no project's folder
        /// (<see cref="Orphans"/>), or a file the entries hold that is spelled otherwise than the listing spells it or the
        /// nearest folder above it (<see cref="PathOf"/>), whose spelling a listing made whole could make another - one renamed
        /// by its case alone on a file system that finds a name in any case among them, which the listing holds as the very
        /// file the change names gone in its other spelling, whatever order the change names them in. False, nothing taken,
        /// where one is: the tree is listed whole again. Whether what it holds moved as it took the change on - a path coming
        /// or going, or held with another blob - is <paramref name="moved"/>: the one rule of what moves the listing.
        /// </summary>
        public bool Take(IReadOnlySet<string> changed, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, out bool moved)
        {
            moved = false;

            foreach (var path in changed)
            {
                Work.Step();

                if (entries.TryGetValue(path, out var same) && _blobs.TryGetValue(path, out var held) && string.Equals(held, same.Blob ?? string.Empty, StringComparison.Ordinal) && !Respelled(path))
                {
                    continue;
                }

                var name = path[(path.LastIndexOf('/') + 1)..];

                if (ImportEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                    || FoundAt(path) is not null
                    || IsProject(name)
                    || _apps.GetValueOrDefault(path) != entries.GetValueOrDefault(path)?.App
                    || string.Equals(name, UpwardLookups.GlobalJson, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, MsbuildExtractor.ResponseFile, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if ((entries.ContainsKey(path) != _blobs.ContainsKey(path) && IsSource(name) && !BelowAProject(path))
                    || (entries.ContainsKey(path) && Respelled(path)))
                {
                    return false;
                }
            }

            foreach (var path in changed)
            {
                Work.Step();

                if (entries.TryGetValue(path, out var entry))
                {
                    var blob = entry.Blob ?? string.Empty;
                    moved |= !_blobs.TryGetValue(path, out var was) || !string.Equals(was, blob, StringComparison.Ordinal);
                    _blobs[path] = blob;

                    if (_files.Add(path) && _spelled.TryAdd(path, path))
                    {
                        for (var folder = CodeGraphIds.DirectoryOf(path); folder.Length > 0 && _spelled.TryAdd(folder, folder); folder = CodeGraphIds.DirectoryOf(folder))
                        {
                            Work.Step();
                        }
                    }
                }
                else if (_blobs.Remove(path))
                {
                    moved = true;
                    _files.Remove(path);
                    _spelled.Remove(path);
                }
            }

            return true;
        }

        /// <summary>Whether the listing spells <paramref name="path"/>, or the nearest folder above it it spells, otherwise: each folder looked at once.</summary>
        private bool Respelled(string path)
        {
            for (var at = path; at.Length > 0; at = CodeGraphIds.DirectoryOf(at))
            {
                Work.Step();

                if (_spelled.TryGetValue(at, out var spelled))
                {
                    return !string.Equals(spelled, at, StringComparison.Ordinal);
                }
            }

            return false;
        }

        /// <summary>
        /// Forgets all it looked up outside the tree this sync - what <see cref="Forget"/> forgets, what the response files gave,
        /// what the machine answered, the environment, each toolset's names - and what each project's inputs read
        /// (<see cref="Reads"/>): a sync that takes the listing on from the last looks up each as it stands, once.
        /// </summary>
        public void Anew()
        {
            Forget();
            _responded.Clear();
            Machine.Clear();
            Shared.Clear();
            Variables = null;
            Toolsets.Clear();
            Reads.Clear();
            Recording = null;
        }

        /// <summary>The folder each toolset's calls of the machine were asked from this sync, by the toolset (<see cref="MachineAsync"/>).</summary>
        public Dictionary<string, string> Toolsets { get; } = new(StringComparer.Ordinal);

        /// <summary>What the inputs of the project being read read (<see cref="Inputs"/>), each as it is looked at; null where none is.</summary>
        public ListingReads? Recording { get; set; }

        /// <summary>What each project's inputs read this sync, by the project file's full path (<see cref="Inputs"/>).</summary>
        public Dictionary<string, ListingReads> Reads { get; } = new(StringComparer.Ordinal);

        /// <summary>Puts the input outside the tree <paramref name="input"/> among what the project being read reads (<see cref="Recording"/>).</summary>
        public void Read(string input) => Recording?.Outside.Add(input);

        /// <summary>
        /// What <paramref name="read"/> answers, read with nothing of it put among what the project being read reads: what an
        /// input outside the tree is made of, which that input alone stands for (<see cref="Read"/>).
        /// </summary>
        public T Unrecorded<T>(Func<T> read)
        {
            var recording = Recording;
            Recording = null;

            try
            {
                return read();
            }
            finally
            {
                Recording = recording;
            }
        }

        /// <summary>What the build tool answered this sync of the call of the machine <paramref name="probed"/> under <paramref name="toolset"/> (<see cref="Machine"/>), read as an input.</summary>
        public (string? State, string? Why) MachineOf(string toolset, string probed)
        {
            Read(Input(MachineInput, $"{toolset}\0{probed}"));
            return Machine.GetValueOrDefault((toolset, probed));
        }

        /// <summary>What the build tool's environment holds of the variable <paramref name="name"/> (<see cref="CSharpFunctions.ValueOf"/>), read as an input, the environment read by <paramref name="read"/> once.</summary>
        public string VariableOf(string name, Func<IReadOnlyDictionary<string, string>> read)
        {
            Read(Input(VariableInput, name));
            return CSharpFunctions.ValueOf(name, Variables ??= read());
        }

        /// <summary>The tree's C# projects, by their paths from its root, in order.</summary>
        public IReadOnlyList<string> Projects { get; }

        /// <summary>How the tree's file system compares paths, asked of it once a bind (<see cref="PathCase.In"/>).</summary>
        public StringComparer Paths { get; }

        /// <summary>The digest of every props and targets file of the tree, which a project may import by its path, by its path and blob.</summary>
        public string Imports { get; }

        /// <summary>The digest of every props and targets file of the tree by its path alone: which a project may import, there.</summary>
        public string ImportPaths { get; }

        /// <summary>The digest of the C# files below no project's folder, by their paths.</summary>
        public string Orphans { get; }

        /// <summary>
        /// The build tool's environment as it stood when a key first asked it this bind, by each name in any case
        /// (<see cref="CSharpProjects.Variables()"/>): what keys a listing by what no file sets.
        /// </summary>
        public IReadOnlyDictionary<string, string>? Variables { get; set; }

        /// <summary>The resolver's place, where what it keeps of the tree is.</summary>
        public string Place { get; init; } = string.Empty;

        /// <summary>How a key of the tree's projects names a path.</summary>
        public KeyPlaces Places => field ??= new KeyPlaces(_root, Place, Paths);

        /// <summary>Each toolset's names asked this bind, by its id (<see cref="CSharpItemTypes.Shared"/>); null where none that reads is kept.</summary>
        public Dictionary<string, IReadOnlyList<string>?> Shared { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// What the build tool answered this sync of each call of the machine a listing is keyed by, by the toolset it was asked
        /// under (<see cref="CSharpItemTypes.Toolset"/>, empty where none is named) and the probe (<see cref="CSharpFunctions.Machine"/>):
        /// the probe's state, or why it gave none (<see cref="AnsweredAsync"/>) - kept for the sync, a project's preparation
        /// changing nothing the machine answers (<see cref="Forget"/>).
        /// </summary>
        public Dictionary<(string Toolset, string Probed), (string? State, string? Why)> Machine { get; } = [];

        /// <summary>Whether the project file at the full path <paramref name="project"/> is one of the tree's.</summary>
        public bool Builds(string project) => _builds.Contains(Path.GetFullPath(project));

        /// <summary>
        /// What the build tool's response files give an evaluation of the project at the full path <paramref name="project"/>,
        /// as <paramref name="read"/> reads them (<see cref="CSharpProjects.Responded"/>): read once a sync however many keys
        /// ask it - a project's preparation writes none of them.
        /// </summary>
        public MSBuildResponseFiles.Evaluated Responded(string project, Func<string, MSBuildResponseFiles.Evaluated> read)
        {
            Read(Input(RespondedInput, project));
            return _responded.TryGetValue(project, out var known) ? known : _responded[project] = read(project);
        }

        /// <summary>
        /// The path from the tree's root of the file or folder at the full path <paramref name="full"/> - as the build tool names
        /// it, in any case the tree's file system finds it by - in the listing's own spelling: of the path itself where the tree
        /// lists it, else of the nearest folder above it the tree lists, the rest as named; null where it is not below the root.
        /// The one owner of how a path a build names is the listing's, so every table of the listing's paths keys it alike.
        /// </summary>
        public string? PathOf(string full)
        {
            if (CSharpBinder.PathOf(_root, full, Paths) is not { } path)
            {
                return null;
            }

            for (var at = path; at.Length > 0; at = CodeGraphIds.DirectoryOf(at))
            {
                Work.Step();

                if (_spelled.TryGetValue(at, out var spelled))
                {
                    return spelled + path[at.Length..];
                }
            }

            return path;
        }

        /// <summary>
        /// The folder from the tree's root a build finds the file at <paramref name="path"/> at, looking at the folders of what
        /// it compiles and at each above them, by its name there (<see cref="FoundByName"/>) - as the tree's file system finds a
        /// name (<see cref="Paths"/>): in any case where it finds one so, as the tools that look for it by its path find it
        /// there, else as each name is spelled; null where it is none.
        /// </summary>
        private string? FoundAt(string path)
        {
            var compared = PathCase.ComparisonOf(Paths);

            foreach (var name in FoundByName)
            {
                if (string.Equals(path, name, compared))
                {
                    return string.Empty;
                }

                if (path.Length > name.Length && path[^(name.Length + 1)] == '/' && path.EndsWith(name, compared))
                {
                    return path[..^(name.Length + 1)];
                }
            }

            return null;
        }

        /// <summary>The digest of what the file-based app at <paramref name="path"/> says of its build; null of any other file.</summary>
        public string? AppAt(string path)
        {
            Recording?.Paths.Add(path);
            return _apps.GetValueOrDefault(path);
        }

        /// <summary>
        /// Each file of the tree with directives of a file-based app that <paramref name="named"/>, a full path, names: itself, or, where it holds a wildcard, each below the folder that is written before the first one, in order - which of
        /// them it takes in is the SDK's to say, and one beside that moves asks once more than is needed, never once less.
        /// </summary>
        public IEnumerable<string> AppsOf(string named)
        {
            var wild = named.AsSpan().IndexOfAny('*', '?');

            if (wild < 0)
            {
                return PathOf(named) is { } path && _apps.ContainsKey(path) ? [path] : [];
            }

            // Asked of a name in that folder, which the root's own path is none of.
            return PathOf(Path.Combine(Path.GetDirectoryName(named[..wild] + "_")!, "_")) is { } within ? AppsBelow(CodeGraphIds.DirectoryOf(within)) : [];
        }

        /// <summary>Each file with such directives below <paramref name="folder"/>, in order; every folder's made at once, a step for each folder a file lies below.</summary>
        private IReadOnlyList<string> AppsBelow(string folder)
        {
            if (_appsBelow is null)
            {
                _appsBelow = new(_blobs.Comparer);

                foreach (var path in _apps.Keys.Order(StringComparer.Ordinal))
                {
                    for (var end = path.LastIndexOf('/'); ; end = path.LastIndexOf('/', end - 1))
                    {
                        Work.Step();
                        var above = end > 0 ? path[..end] : string.Empty;
                        (_appsBelow.TryGetValue(above, out var held) ? held : _appsBelow[above] = []).Add(path);

                        if (end <= 0)
                        {
                            break;
                        }
                    }
                }
            }

            return _appsBelow.TryGetValue(folder, out var below) ? below : [];
        }

        /// <summary>The path and blob of the file of the tree at <paramref name="path"/>; null where the tree lists none there.</summary>
        public string? Line(string path)
        {
            Recording?.Paths.Add(path);
            return _blobs.TryGetValue(path, out var blob) ? $"{path}\0{blob}" : null;
        }

        /// <summary>
        /// Whether the tree lists the file at the full path <paramref name="full"/> (<see cref="PathOf"/>): a file the repository
        /// can change - what a project's evaluation looks at written in one must be made a path the tool can watch
        /// (<see cref="CSharpListingProbes.Expand"/>) - where any other is the toolset's, a package's, or one a build writes.
        /// </summary>
        public bool Holds(string full)
        {
            if (PathOf(full) is not { } path)
            {
                return false;
            }

            Recording?.Paths.Add(path);
            return _blobs.ContainsKey(path);
        }

        /// <summary>
        /// Each build file of the tree a build finds by the folders of what it compiles (<see cref="FoundAt"/>) at one of
        /// <paramref name="folders"/> or above it, up to the root, by its path and blob, in order. Each folder above is looked
        /// up once however many of them it is above.
        /// </summary>
        public IEnumerable<string> BuildFilesAbove(IEnumerable<string> folders)
        {
            var seen = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var folder in folders)
            {
                for (var at = folder; seen.Add(at); at = CodeGraphIds.DirectoryOf(at))
                {
                    Work.Step();

                    if (at.Length == 0)
                    {
                        break;
                    }
                }
            }

            return seen.SelectMany(folder => _buildsAt.GetValueOrDefault(folder) ?? []);
        }

        /// <summary>
        /// What a look for a global.json from each folder up found, the host's or the build tool's SDK resolver's
        /// (<see cref="GlobalJsonsOf"/>, <see cref="GlobalJsonOf"/>), by the folder's full
        /// path: the file, the line that keys the look, or why it cannot be told - each folder looked at once, until forgotten
        /// (<see cref="Forget"/>).
        /// </summary>
        public Dictionary<string, (string? File, string Line, string? Why)> GlobalJsons { get; }

        /// <summary>
        /// What the SDK reads beside a listing's imports (<see cref="SdkLine"/>), by the dotnet root and the global.json the host
        /// or the build tool's SDK resolver found - none where a look found none: the digest of its reads, or why one cannot be told - told once, until forgotten
        /// (<see cref="Forget"/>).
        /// </summary>
        public Dictionary<(string Dotnet, string? GlobalJson), (string? Line, string? Why)> Sdk { get; } = [];

        /// <summary>
        /// Forgets the id of each file outside the tree it looked up (<see cref="IdOf"/>), what it found at each path a
        /// project's evaluation or the SDK looked at (<see cref="ProbeOf"/>), and what the looks for a global.json and the
        /// SDK's reads told of them (<see cref="GlobalJsons"/>, <see cref="Sdk"/>): each is looked up again, once, as it stands -
        /// what a project's preparation wrote there since among them.
        /// </summary>
        public void Forget()
        {
            _lent = null;
            _assemblies.Clear();
            _contents.Clear();
            _forgotten.Clear();
            _probes.Clear();
            GlobalJsons.Clear();
            Sdk.Clear();
        }

        /// <summary>
        /// What is at the path <paramref name="path"/> a project's evaluation or the SDK looked at (<see cref="CSharpSdkReads"/>),
        /// as it stands (<see cref="CSharpProbes.State"/>), the registry read by <paramref name="registry"/>; none where it cannot
        /// be told - a folder that cannot be listed, a value of the registry that cannot be read - and why: looked at once
        /// however many records read it, until it is forgotten (<see cref="Forget"/>).
        /// </summary>
        public (string? State, string? Unread) ProbeOf(IFileSystem fileSystem, string path, Func<string, string, string, RegistryRead>? registry)
        {
            Read(Input(ProbeInput, path));
            return _probes.TryGetValue(path, out var known) ? known : _probes[path] = CSharpProbes.State(fileSystem, path, registry);
        }

        /// <summary>
        /// What reads the generators assemblies declare, restores' assets and targeting packs for the records of this listing: each read once
        /// however many records ask, and gone with the listing - never held for another sync.
        /// </summary>
        public CSharpGenerators Generators(IFileSystem fileSystem) => _generators ??= new CSharpGenerators(fileSystem);

        /// <summary>
        /// The id of the file at <paramref name="path"/> (<see cref="CSharpAssemblyIds"/>) - an <paramref name="assembly"/>'s by
        /// its module version id, else its content's - null where it is not there; or, where it is there and cannot be read,
        /// why. Looked up once however many records read it, until it is forgotten (<see cref="Forget"/>).
        /// </summary>
        public (string? Id, string? Unread) IdOf(IFileSystem fileSystem, string path, bool assembly)
        {
            Read(Input(assembly ? AssemblyInput : ContentInput, path));
            var ids = assembly ? _assemblies : _contents;

            return ids.TryGetValue(path, out var known) ? known : ids[path] = Looked(fileSystem, assembly ? StandingFor(fileSystem, path).File ?? path : path, assembly);
        }

        /// <summary>The main checkout's root, where the tree is another worktree of it (<see cref="CodeGraphTree.Main"/>); null of its own.</summary>
        public string? Main { get; init; }

        private CSharpLent? _lent;

        /// <summary>
        /// What stands in for the assembly at <paramref name="path"/> of the tree's own that no build of the tree made yet: the main checkout's, or why that is not taken (<see cref="CSharpLent.Of"/>).
        /// Neither where the assembly is there, is none of the tree's, or the main checkout has none.
        /// </summary>
        public (string? File, string? Why) StandingFor(IFileSystem fileSystem, string path)
            => Main is { } main && !fileSystem.IsFileOrUnlooked(path) && CSharpBinder.PathOf(_root, path, Paths) is { } own
                ? (_lent ??= new(fileSystem, _root, main, _files, _projectFolders, Paths)).Of(own)
                : (null, null);

        /// <summary>
        /// Whether the id it looked up of any of <paramref name="paths"/> by its content (<see cref="IdOf"/>) is not the file's as
        /// it stands: each such path read once now, a step each path - one it never looked up not read, for nothing it read
        /// stands on it. It only answers: what it looked up stays as it was, for a bind told yes judges again, and reads anew
        /// what it judges by (<see cref="Forget"/>).
        /// </summary>
        public bool Moved(IFileSystem fileSystem, IEnumerable<string> paths)
        {
            var moved = false;

            foreach (var path in paths)
            {
                Work.Step();

                if (_contents.TryGetValue(path, out var was) && Looked(fileSystem, path, assembly: false) != was)
                {
                    moved = true;
                }
            }

            return moved;
        }

        /// <summary>
        /// Forgets the id it looked up of each of <paramref name="paths"/> by its content (<see cref="IdOf"/>), a step each: what
        /// reads one next reads it as it stands, once - what a restore since it was looked up wrote there among it. The id it
        /// forgets is kept (<see cref="Kept"/>): a bind reads a path again once at most, so it is the read the records of its
        /// judgement were keyed by.
        /// </summary>
        public void ReadAgain(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                Work.Step();

                if (_contents.Remove(path, out var was))
                {
                    _forgotten[path] = was;
                }
            }
        }

        /// <summary>
        /// The id by its content <paramref name="path"/> held before it was read again (<see cref="ReadAgain"/>): the read a
        /// record of the judgement was keyed by; null where it was never read again, or held none before.
        /// </summary>
        public (string? Id, string? Unread)? Kept(string path) => _forgotten.TryGetValue(path, out var was) ? was : null;

        /// <summary>
        /// Whether <paramref name="path"/>, read again (<see cref="ReadAgain"/>) and looked up since (<see cref="Look"/>), holds
        /// an id by its content other than the one it was forgotten with: a restore since the judgement moved it. One read
        /// again as it stood, or held by no read before, did not move.
        /// </summary>
        public bool MovedSinceForgotten(string path)
            => _forgotten.TryGetValue(path, out var was) && _contents.TryGetValue(path, out var now) && now != was;

        /// <summary>
        /// Looks up now the id by its content (<see cref="IdOf"/>) of each of <paramref name="paths"/> it holds none of, a step
        /// each: one read each at most, so what reads one next reads it as it stood then - before the evaluation a key made of it
        /// records, never after.
        /// </summary>
        public void Look(IFileSystem fileSystem, IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                Work.Step();

                if (!_contents.ContainsKey(path))
                {
                    _contents[path] = Looked(fileSystem, path, assembly: false);
                }
            }
        }

        /// <summary>The id of the file at <paramref name="path"/> as it stands, read now (<see cref="IdOf"/>, <see cref="CSharpAssemblyIds.Told"/>).</summary>
        private static (string? Id, string? Unread) Looked(IFileSystem fileSystem, string path, bool assembly) => CSharpAssemblyIds.Told(fileSystem, path, assembly);

        /// <summary>
        /// Each file of the tree at <paramref name="folder"/> or below it, in order, by its path - and, where
        /// <paramref name="contents"/>, by its blob too but a C# file, which its build compiles as it holds it: any other a
        /// step of the build may read to write a source - but those below a folder of <paramref name="apart"/> (one below
        /// <paramref name="folder"/>), what a build writes: each such folder's files passed over at once, never looked at.
        /// </summary>
        public IEnumerable<string> Below(string folder, bool contents, IReadOnlySet<string> apart)
        {
            Recording?.Folders.Add(folder);
            return Listed(folder, contents, apart);
        }

        /// <summary>The files <see cref="Below"/> answers, each a step.</summary>
        private IEnumerable<string> Listed(string folder, bool contents, IReadOnlySet<string> apart)
        {
            var prefix = folder.Length == 0 ? string.Empty : folder + "/";
            var start = prefix;

            while (_files.Max is { } last && StringComparer.Ordinal.Compare(start, last) <= 0)
            {
                string? passed = null;

                foreach (var file in _files.GetViewBetween(start, last))
                {
                    Work.Step();

                    if (!file.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        yield break;
                    }

                    if (ApartAbove(file, apart, stop: folder) is { } written)
                    {
                        // Every file below a folder stands together in the listing's order, before the first that sorts after
                        // the folder's name with its separator's next character.
                        passed = written + (char)('/' + 1);
                        break;
                    }

                    yield return !contents || IsSource(file) ? file : $"{file}\0{_blobs[file]}";
                }

                if (passed is null)
                {
                    yield break;
                }

                start = passed;
            }
        }
    }
}

/// <summary>
/// What the graph keeps of a C# project of a tree: what its build tool said it is compiled from, the digest of what that read
/// as it stood (<see cref="Inputs"/>) - asked again once it moves - and of what it read outside the tree apart
/// (<see cref="Outside"/>), what the resolver's preparation ran for it, the generators its analyzers declare and what they
/// wrote, and the metadata of its builds the generators of projects that reference it were given.
/// </summary>
/// <param name="Schema">The record's schema.</param>
/// <param name="Project">The project's path from the tree's root.</param>
/// <param name="Inputs">The digest of what its build tool read.</param>
/// <param name="Outside">The digest of the files outside the tree its compilation reads - its compiler, its analyzers, the assemblies it is given, the key file it is signed with - by their ids: what of the record its key holds; what its build tool alone reads outside the tree is held by <paramref name="Inputs"/> alone.</param>
/// <param name="Read">What its build tool said.</param>
/// <param name="Watched">The folders whose files' coming and going may change what it compiles, from the tree's root: its own first, whose files' content too - but its C# files' - may.</param>
public sealed record CSharpProjectRecord(int Schema, string Project, string Inputs, string Outside, CSharpProjectRead Read, IReadOnlyList<string> Watched) : ICodeGraphResolvedRecord
{
    /// <summary>The schema this build writes and reads: 4 since each build keeps, beside the item types it was asked, every file its items name, the item type names its build makes through a value of its own and those its build tool does not tell, what its evaluation looked at to decide what it imports, what that is made of that no file sets, and why that cannot be watched; 5 since a listing never kept is told by its key alone (<see cref="CSharpItemTypes.Key"/> null), no list of the calls its build tool did not answer kept, and each project keeps what its generators wrote and the metadata of its builds the generators of projects that reference it were given; 6 since what a listing's evaluation looked at is made of what each property it reads held where its property pass looked - never what the design-time build's targets left - and each path a Remove after a list's Exists names is kept made so (<see cref="CSharpItemTypes.Looks"/>).</summary>
    public const int CurrentSchema = 6;

    /// <summary>What the record is called where it does not read.</summary>
    public const string What = "a C# project's record of the run's codebase graph";

    /// <summary>What the resolver's preparation did for it - the command it ran, or the one it did not run and why (<see cref="ResolverPrepared.Unrun"/>) - where its entry prepares a project; none where it does not.</summary>
    public ResolverPrepared? Prepared { get; init; }

    /// <summary>For each of its builds, the generators its analyzers declare.</summary>
    public IReadOnlyList<CSharpBuildGenerators> Generators { get; init; } = [];

    /// <summary>For each of its builds, what its generators wrote and from what.</summary>
    public IReadOnlyList<CSharpGeneratedRecord> Generated { get; init; } = [];

    /// <summary>
    /// The metadata of each of its builds whose metadata was emitted for the generators of a project that references it, and
    /// what its compilation was made of: kept while that holds, so it is not compiled for them again.
    /// </summary>
    public IReadOnlyList<CSharpEmitted> Emitted { get; init; } = [];

    /// <summary>
    /// What the generators of each of its builds wrote, in the order of its builds, as its compilation takes it, saying why
    /// that may not be all they write as its build runs them (<see cref="CSharpGenerated.Why"/>), each file of the build marked
    /// so (<see cref="CodeGraphResolverMarks.PartlyBound"/>): an analyzer the build runs cannot be read
    /// (<see cref="CSharpBuildGenerators.Unread"/>), their run failed, it stopped before them (<see cref="CSharpGenerated.Stopped"/>),
    /// or it ran without a reference of the build's (<see cref="CSharpGenerated.Without"/>). An analyzer not read is never kept
    /// as what they wrote: the record's digest of what its compilation reads outside the tree holds each analyzer's id
    /// (<see cref="Outside"/>), so the project is read again as an analyzer that was not there comes, or moves.
    /// </summary>
    public IReadOnlyList<CSharpGenerated> Made()
        => [.. Generated.Select((made, at) => made.Generated with
        {
            Why = Said([.. (Generators.ElementAtOrDefault(at)?.Unread ?? []), made.Generated.Why, made.Generated.Stopped, .. made.Generated.Without.Select(left => $"they ran without {left.Said()}")]),
        })];

    /// <summary>What is said of <paramref name="said"/>, each that is said, in order; null where none is.</summary>
    private static string? Said(IReadOnlyList<string?> said) => said.OfType<string>().ToList() is [_, ..] each ? ReportText.Apart(each) : null;

    /// <summary>
    /// Each file its builds write as an assembly, by its full path, as its build tool said (<see cref="CSharpWriters.Writes(CSharpProjectRead, CSharpCompilations)"/>)
    /// - whether or not it can be compiled: which project a reference that names a file by its path alone is to.
    /// </summary>
    public IReadOnlyList<string> Writes { get; init; } = [];

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (string.IsNullOrWhiteSpace(Project) ? "it names no project"
            : string.IsNullOrWhiteSpace(Inputs) ? "it names no digest of what its build tool read"
            : string.IsNullOrWhiteSpace(Outside) ? "it names no digest of what its compilation reads outside the tree"
            : Read is null ? "it holds no reading of its build tool's"
            : Watched is null || Read.Referred is null || Read.Referred.Any(file => file is null) || Generators is null || Generated is null || Emitted is null || Writes is null || Read.Builds is null
                || Read.Builds.Any(build => build?.ItemFiles is null || build.Untold is null || build.Unmade is null || (build.ItemTypes is { } types && (types.Types is null || types.Imports is null || types.Computed is null || types.Unrun is null || types.Probed is null || types.Unset is null)))
                || Generators.Any(build => build?.Declared is null || build.Unread is null)
                || Generated.Any(made => made?.Generated?.Files is null || made.Generated.Without is null || made.Generated.Without.Any(left => left is null))
                || Emitted.Any(emitted => emitted?.Made is null || emitted.Metadata is null || emitted.File is null) ? "it misses a list"
            : Read.Builds.Count == 0 && Read.Why is null ? "its reading holds no build and says no why"
            : Read.Builds.Any(build => build.Why is null && build.ItemTypes is null) ? "a build of its reading lists no item types and says no why"
            : Read.Builds.Any(build => build.Why is not null && build.ItemTypes is not null) ? "a build of its reading says why it is not read and lists item types"
            : Read.Builds.Any(build => build.ItemTypes is { Key: null, Unkept: null, Refused: null, Unkeyed: null }) ? "a listing of its reading is neither keyed nor says why it is not kept"
            : Read.Builds.Any(build => build.ItemTypes?.Unkept is { } unkept && !JsonStateFile.Named(unkept.Kind)) ? "a listing of its reading is never kept of a kind no name gives"
            : Read.Builds.Any(build => build.ItemTypes?.Unkept is { } unkept && string.IsNullOrWhiteSpace(unkept.Why)) ? "a listing of its reading is never kept and says no why"
            : null);
}

/// <summary>
/// What the toolset's own files read where none of theirs settles it (<see cref="CSharpListingProbes.Unset"/>), kept once under the
/// resolver's place for every project whose listing reads the same, by its id (<see cref="CSharpItemTypes.Shared"/>).
/// </summary>
/// <param name="Schema">The record's schema.</param>
/// <param name="Names">Each property, once, in the order read.</param>
public sealed record CSharpToolsetNames(int Schema, IReadOnlyList<string> Names) : ICodeGraphResolvedRecord
{
    /// <summary>The schema this build writes and reads.</summary>
    public const int CurrentSchema = 1;

    /// <summary>What the record is called where it does not read.</summary>
    public const string What = "a C# toolset's names of the run's codebase graph";

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Names is null ? "it misses a list"
            : null);
}

/// <summary>The generators a build's analyzers declare, which its compiler runs, and each analyzer it runs that cannot be read.</summary>
/// <param name="Declared">Each generator its analyzers declare, by its full name: where any is, the build's compiler runs them all.</param>
/// <param name="Unread">Each analyzer the build runs that cannot be read, with why (<see cref="CSharpGenerators.DeclaredAt"/>): what it writes the build is compiled without.</param>
public sealed record CSharpBuildGenerators(IReadOnlyList<string> Declared, IReadOnlyList<string> Unread);

/// <summary>What a build's generators wrote, and the digest of what it was made from.</summary>
/// <param name="From">The digest of what its generators read - its command line, its inputs, its compiler, its analyzers and what each reference is to; empty where its analyzers declare no generator.</param>
/// <param name="Generated">What they wrote.</param>
public sealed record CSharpGeneratedRecord(string From, CSharpGenerated Generated);

/// <summary>
/// The metadata of a build of a project, emitted from the graph's own compilation of it for the generators of a project that
/// references it, and what that compilation was made of.
/// </summary>
/// <param name="Build">The build's place among its project's builds.</param>
/// <param name="Made">The digest of what the compilation of its project's builds was made of.</param>
/// <param name="Metadata">The digest of the metadata's bytes.</param>
/// <param name="File">The file it is kept in, by its full path.</param>
public sealed record CSharpEmitted(int Build, string Made, string Metadata, string File)
{
    /// <summary>
    /// The digest of what of all <see cref="Made"/> is of the metadata holds (<see cref="CSharpMetadataText"/>): while it is the
    /// same, so is the metadata. Null where that is not told: another compiler compiles it, or its parser found a source wrong.
    /// </summary>
    public string? Holds { get; init; }
}
