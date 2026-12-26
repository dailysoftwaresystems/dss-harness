using System.Collections.Concurrent;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a sync of the codebase graph starts, and loads, of a tree's own toolchain where that tree holds what agents wrote: a
/// project file, a package's folder or a tool's configuration there runs code as it is asked, so each child a resolver starts
/// (<see cref="ResolverChildren.RunAsync"/>, <see cref="ToolServers.ToolServer"/>) is held inside the operating system's isolation
/// a build of that work is, and none is started where the configuration requires one and there is none; and no assembly that
/// stands where agents write is loaded into this process, which no isolation holds. Held for the whole of a sync
/// (<see cref="Enter()"/>) and read where a child starts, so no resolver decides it. None is held for a person's own tree, whose
/// toolchain runs as their build of it does.
/// </summary>
/// <remarks>
/// What a child of it writes and the tool reads back is no word of the tool's: it writes the tree it is of, its own caches and
/// the folders below the resolver's place named for it (<see cref="ICodeGraphResolver.ChildrenWrite"/>) alone - never the
/// graph's records, which the tool alone writes - and every file the tool reads for the sync it reads as that child would, with
/// nothing in a place the isolation hides (<see cref="IsolatedFiles"/>). The tool itself writes, moves and removes in the folders
/// no child writes alone; in one a child writes it acts by <see cref="ToolFolder"/>, which follows no link.
/// </remarks>
public sealed class GraphToolchain
{
    private static readonly AsyncLocal<Decision?> Ambient = new();

    private readonly ProcessIsolation? _isolation;
    private readonly IWindowsPlaces _windows;
    private readonly IReadOnlyList<string> _agentsWrite;
    private readonly string _resolved;
    private readonly string? _outside;
    private readonly string? _dotnetHome;

    internal GraphToolchain(IWindowsPlaces windows, ProcessIsolation? isolation, string? refused, IReadOnlyList<string> agentsWrite, string resolved, string? outside, (string Isolated, string Own)? packages, string? dotnetHome)
    {
        (_windows, _isolation, Refused, _agentsWrite, _resolved, _outside, Packages, _dotnetHome) = (windows, isolation, refused, agentsWrite, resolved, outside, packages, dotnetHome);
    }

    /// <summary>What is held of the toolchain of the tree a sync under way in this flow is of; null where its tree is a person's own.</summary>
    public static GraphToolchain? Current => Ambient.Value?.Held;

    /// <summary>Whether what holds the toolchain of the tree this flow asks of is decided, be it nothing (<see cref="Enter(GraphToolchain?)"/>): a resolver is asked nothing before (<see cref="HeldResolver"/>).</summary>
    public static bool IsDecided => Ambient.Value is not null;

    /// <summary>Holds <paramref name="held"/> for everything this flow does until the answer is disposed: null of a person's own tree, whose toolchain is decided to run as it is.</summary>
    /// <param name="held">What <see cref="GraphToolchains.OfAsync"/> decided.</param>
    public static IDisposable Enter(GraphToolchain? held)
    {
        if (held is not null)
        {
            return held.Enter();
        }

        var before = Ambient.Value;
        Ambient.Value = new Decision(null);
        return new Left(before, null);
    }

    private sealed record Decision(GraphToolchain? Held);

    /// <summary>Why no child is started of the tree, as a sentence with no full stop; null where each is.</summary>
    public string? Refused { get; private set; }

    /// <summary>
    /// The folder NuGet keeps its packages in inside the isolation, and the user's own, which a restore reads its packages from in
    /// place and writes nothing of; null where nothing is isolated, or the user has none.
    /// </summary>
    public (string Isolated, string Own)? Packages { get; }

    /// <summary>Holds it, and the isolation it is of, for everything this flow does until the answer is disposed.</summary>
    /// <remarks>Where a place of the isolation's own is on a device this tool cannot tell, no work is held over it, so no child is started, saying so (<see cref="Refused"/>).</remarks>
    public IDisposable Enter()
    {
        var before = Ambient.Value;
        IDisposable? held = null;

        try
        {
            held = _isolation is null ? null : PhaseIsolation.Enter(_isolation, _windows);
        }
        catch (IsolationNotHeldException ex)
        {
            Refused = ex.Message.TrimEnd('.');
        }

        Ambient.Value = new Decision(this);

        return new Left(before, held);
    }

    /// <summary>
    /// <paramref name="request"/>, a child of a tree's toolchain, as it is started: inside the isolation held, reading the user's
    /// packages in place, and with a home of the harness's own where the user has no configuration of NuGet's, which it would make in theirs
    /// (<see cref="DotnetHome.StandIn"/>); as it is where none is held.
    /// </summary>
    /// <param name="request">The child.</param>
    /// <exception cref="CodeGraphLackingException">The isolation is required, and there is none: nothing is started.</exception>
    public static ProcessRequest Held(ProcessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Current is not { } held)
        {
            return request;
        }

        if (held.Refused is { } refused)
        {
            throw new CodeGraphLackingException(refused);
        }

        if (held._isolation is null)
        {
            return request;
        }

        var environment = new Dictionary<string, string?>(request.Environment);

        if (held.Packages is { } packages)
        {
            environment[PackagesReadInPlace] = packages.Own;
        }

        if (held._dotnetHome is { } home)
        {
            environment[DotnetHome.Variable] = home;
        }

        return request with { Isolation = request.Isolation ?? held._isolation, Environment = environment };
    }

    /// <summary>NuGet's name for the folders it takes a package from in place, never writing them.</summary>
    internal const string PackagesReadInPlace = "NUGET_FALLBACK_PACKAGES";

    /// <summary>
    /// Where a file this process writes for a child of a tree's toolchain to read is made: the machine's temporary directory, or, where a
    /// toolchain is held inside the isolation, a folder of the graph's its children read and never write.
    /// </summary>
    /// <param name="fileSystem">The file system.</param>
    public static string AskedIn(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return Current is { _isolation: not null } held ? Path.Combine(held._resolved, GraphToolchains.AskedFolder) : fileSystem.TemporaryDirectory;
    }

    /// <summary>
    /// Where a child of a tree's toolchain writes what this process is to read of it: the machine's temporary directory, or, where a
    /// toolchain is held inside the isolation, the one folder of the graph's beside the resolvers' own its children write.
    /// </summary>
    /// <param name="fileSystem">The file system.</param>
    public static ToolFolder WrittenIn(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return Current is { _isolation: not null } held
            ? new ToolFolder(fileSystem, held._resolved, Path.Combine(held._resolved, GraphToolchains.TemporaryFolder))
            : new ToolFolder(fileSystem, fileSystem.TemporaryDirectory, fileSystem.TemporaryDirectory);
    }

    /// <summary>
    /// Where this process copies a program for a child of a tree's toolchain to run with no folder of a repository's above it, whose packages it would
    /// load by standing there: the machine's temporary directory, or, where a toolchain is held inside the isolation, the directory of the isolation's own
    /// beside its caches, with no tree above it and written by no child (<see cref="IsolationCaches.OutsideDirectory"/>).
    /// </summary>
    /// <param name="fileSystem">The file system.</param>
    public static string OutsideTreesIn(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (Current is not { _isolation: not null, _outside: { } outside })
        {
            return fileSystem.TemporaryDirectory;
        }

        fileSystem.CreateDirectory(outside);
        return outside;
    }

    /// <summary>
    /// Why the file <paramref name="opened"/> is open on is not loaded into this process to bind the tree, which no isolation would hold: it
    /// stands where agents write - their trees, the main checkout, and every folder the isolation lets any work of theirs write, now or in a run
    /// before - or where it stands cannot be told. Null where it may be; and of a person's own tree, whose toolchain is theirs. The one owner of
    /// that question, whatever brought the path here: a global.json's <c>sdk.paths</c>, a build's own answer, a link.
    /// </summary>
    /// <remarks>
    /// Told by the open file itself, whose bytes are loaded: the name the system gives it (<see cref="IFileSystem.FinalPathOf"/>), and each
    /// folder of that name asked whether it is one agents write, by what tells a folder from every other on the machine - never by how a
    /// path is spelled, which one folder has many of.
    /// </remarks>
    /// <param name="fileSystem">Opened it.</param>
    /// <param name="opened">The file, opened by <paramref name="fileSystem"/>.</param>
    /// <param name="path">The path it was opened by, which the answer names.</param>
    /// <exception cref="UntoldPathException">A place on its way cannot be looked into: raised as it came, nothing of the file run.</exception>
    public static string? KeptOut(IFileSystem fileSystem, Stream opened, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (Current is not { } held)
        {
            return null;
        }

        try
        {
            var stands = fileSystem.FinalPathOf(opened);

            // A share's file is another machine's to change, this machine's own shares among them, and a volume with no letter is told by no folder above it.
            if (OperatingSystem.IsWindows() && stands is not [_, ':', '\\', ..])
            {
                return $"'{path}' opens '{stands}', which is on no drive of this machine, so whether agents write it cannot be told: {OneOfTheMachine}";
            }

            var written = new List<(string Place, byte[] Identity)>();

            foreach (var place in held._agentsWrite.Where(fileSystem.IsDirectoryOrUnlooked))
            {
                written.Add((place, IdentityOf(fileSystem, place)));
            }

            for (var above = Path.GetDirectoryName(stands); above is not null; above = Path.GetDirectoryName(above))
            {
                Work.Step();
                var identity = IdentityOf(fileSystem, above);

                if (written.FirstOrDefault(place => place.Identity.AsSpan().SequenceEqual(identity)).Place is { } within)
                {
                    return $"'{path}' stands in '{within}', where agents write, and what they write is not run inside this tool: {OneOfTheMachine}";
                }
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is NotSupportedException)
        {
            return $"where '{path}' stands cannot be told ({ex.Message.TrimEnd('.')}), so neither can whether agents write it: {OneOfTheMachine}";
        }
    }

    private const string OneOfTheMachine = "use one installed for the machine";

    /// <summary>What tells <paramref name="folder"/> from every other on this machine.</summary>
    /// <exception cref="IOException">It cannot be told, as on a file system that keeps nothing to tell a folder by.</exception>
    private static byte[] IdentityOf(IFileSystem fileSystem, string folder)
    {
        using var held = fileSystem.Hold(folder, folder, make: false);
        return held.Identity() ?? throw new IOException($"'{folder}' cannot be told from every other folder");
    }

    private sealed class Left(Decision? before, IDisposable? held) : IDisposable
    {
        public void Dispose()
        {
            Ambient.Value = before;
            held?.Dispose();
        }
    }
}

/// <summary>What a graph's request says of the agents' work its tree may hold (<see cref="CodebaseGraphSync.AgentsWork"/>).</summary>
/// <param name="Config">The repository's configuration, whose <c>agentPolicy.isolation</c> governs the toolchain started over it.</param>
/// <param name="Repository">The repository, whose main checkout and worktrees agents write.</param>
public sealed record GraphAgentsWork(HarnessConfig Config, HarnessLayout Repository)
{
    /// <summary>
    /// Whether the tree holds none until the run folded some into it: the main checkout, as a run starts from it - unless work of an agent before stands there
    /// uncommitted (<see cref="AgentsWork.StandsAsync"/>), which is agents' work until a person commits it.
    /// </summary>
    public bool OnceFolded { get; init; }

    /// <summary>What says so of a run's trees: an agent's always, and the main checkout once the run folded some work into it.</summary>
    /// <param name="context">The repository, as the run's engine reads it.</param>
    /// <param name="agent">The agent whose tree it is; null for the main checkout.</param>
    public static GraphAgentsWork OfTheRun(HarnessContext context, string? agent)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new GraphAgentsWork(context.Config, context.Layout) { OnceFolded = agent is null };
    }

    /// <summary>What says the checkout of <paramref name="context"/> may hold agents' work: one below the worktrees root, where their trees are, always, and the main one while a fold stands there uncommitted (<see cref="OnceFolded"/>); null of any other, a person's own.</summary>
    /// <param name="context">The checkout, with its configuration.</param>
    /// <param name="platform">How this machine compares paths.</param>
    public static GraphAgentsWork? OfCheckout(HarnessContext context, IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(platform);

        return context.Layout.IsWorktree(platform) && PathContainment.IsInsideOrSame(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), context.Layout.RepositoryRoot, platform.PathComparison)
            ? new GraphAgentsWork(context.Config, context.Layout)
            : context.Layout.IsWorktree(platform) ? null : new GraphAgentsWork(context.Config, context.Layout) { OnceFolded = true };
    }
}

/// <summary>
/// The isolation of each tree's toolchain a process's syncs start (<see cref="GraphToolchain"/>), decided once a tree and kept
/// while the process holds its graph: what it hides is told anew as each child starts, as a leg that runs for hours has it.
/// </summary>
/// <param name="isolation">Decides it.</param>
/// <param name="fileSystem">Makes the folders its children write.</param>
/// <param name="windows">What Windows says of where a place is.</param>
/// <param name="platform">This machine, whose user's home holds their packages.</param>
/// <param name="output">Says once a tree what runs with no isolation where the configuration lets it.</param>
/// <param name="work">Says whether agents left work in the main checkout that no commit took.</param>
public sealed class GraphToolchains(IAgentIsolation isolation, IFileSystem fileSystem, IWindowsPlaces windows, IHostPlatform platform, IHarnessOutput output, AgentsWork work) : IDisposable
{
    /// <summary>The folder below a view's resolved records its children write files for this process in (<see cref="GraphToolchain.WrittenIn"/>).</summary>
    public const string TemporaryFolder = "tool-files";

    /// <summary>The folder below a view's resolved records the files its children are given to read are made in (<see cref="GraphToolchain.AskedIn"/>), which none writes.</summary>
    public const string AskedFolder = "tool-asks";

    private readonly ConcurrentDictionary<string, ExecutionIsolation> _held = new(PathCase.Comparer);
    private readonly SemaphoreSlim _deciding = new(1, 1);

    /// <summary>Each tree whose notice was said (<see cref="ExecutionIsolation.Notice"/>), by its resolved records.</summary>
    private readonly ConcurrentDictionary<string, bool> _said = new(PathCase.Comparer);

    /// <summary>Each main checkout a fold was seen to stand in: agents' work for as long as this process goes on, so no sync of it binds inside the isolation and the next outside.</summary>
    private readonly ConcurrentDictionary<string, bool> _folded = new(PathCase.Comparer);

    /// <summary>What is started of the toolchain of <paramref name="tree"/>, and loaded, for a graph of it; null where the tree holds nothing of an agent's.</summary>
    /// <param name="agentsWork">What says the tree may hold agents' work; null of a person's own.</param>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="tree">The tree, absolute.</param>
    /// <param name="resolved">Where the resolvers keep what they ask of the view's projects.</param>
    /// <param name="writes">Each folder a resolver's children write below it.</param>
    /// <param name="cancellationToken">Stops the questions of the tree.</param>
    public async Task<GraphToolchain?> OfAsync(GraphAgentsWork? agentsWork, OrchestratorLayout run, string tree, string resolved, IReadOnlyList<string> writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolved);
        ArgumentNullException.ThrowIfNull(writes);

        if (agentsWork is not { } its || (its.OnceFolded && !await FoldedAsync(its.Repository, run, cancellationToken).ConfigureAwait(false)))
        {
            return null;
        }

        var temporary = Path.Combine(resolved, TemporaryFolder);
        IReadOnlyList<string> written = [.. writes.Append(temporary).Distinct(StringComparer.Ordinal)];

        // There as each child starts, as a place that is not there cannot be given it to write.
        foreach (var folder in written.Append(Path.Combine(resolved, AskedFolder)))
        {
            fileSystem.CreateDirectory(folder);
        }

        var main = its.Repository.MainCheckoutRoot;

        var everyScope = IsolationDirectory();
        var outside = everyScope is null ? null : Path.Combine(everyScope, IsolationCaches.OutsideDirectory);

        await _deciding.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (!_held.TryGetValue(resolved, out var decided))
            {
                decided = await isolation.ForExecutionAsync(its.Config, ExecutionGrounds.OfToolchain(its.Config, main, tree, written, outside is null ? [] : [outside]), main, cancellationToken).ConfigureAwait(false);

                // One with no mechanism holds nothing to keep, and what refused it may pass: it is asked again the next time.
                if (decided.Mechanism is not null)
                {
                    _held[resolved] = decided;
                }

                foreach (var said in decided.UnreadiedSdks)
                {
                    output.Info("graph", said);
                }

                if (decided.Notice is { } notice && _said.TryAdd(resolved, true))
                {
                    output.Info("graph", notice);
                }
            }

            // Every cache and temporary folder of every scope the isolation gives any work of theirs is below its own directory, whatever this tree's own profile writes.
            var agentsWrite = new List<string> { main, tree, its.Repository.WorktreesDirectoryUnder(its.Config.Worktrees?.Root ?? WorktreeSettings.DefaultRoot) };

            if (everyScope is not null)
            {
                agentsWrite.Add(everyScope);
            }

            if (UserState.AccountIsolationDirectory(platform) is { } account)
            {
                agentsWrite.Add(account);
            }

            var cache = decided.Profile?.Environment.FirstOrDefault(one => one.Key == NuGetPackages).Value;

            if (decided.Profile is { } profile)
            {
                agentsWrite.AddRange(profile.Writes.Where(write => write.Writable).Select(write => write.Path));
            }

            return new GraphToolchain(
                windows,
                decided.ForProcess,
                decided.Refusal("the codebase graph's binding of what the agents wrote"),
                [.. agentsWrite.Select(Path.GetFullPath).Distinct(PathCase.Comparer)],
                resolved,
                outside,
                cache is not null && OwnPackages() is { } own ? (cache, own) : null,
                decided.Mechanism is null || outside is null ? null : DotnetHome.StandIn(fileSystem, platform, isolation.GroundReader.Variables, outside, cancellationToken));
        }
        finally
        {
            _deciding.Release();
        }
    }

    /// <summary>Lets go of the isolation of the toolchain of the view whose resolved records are at <paramref name="resolved"/>: its tree is gone.</summary>
    /// <param name="resolved">Where they are.</param>
    public void Drop(string resolved)
    {
        _said.TryRemove(resolved, out _);

        if (_held.TryRemove(resolved, out var decided))
        {
            decided.Dispose();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var resolved in _held.Keys)
        {
            Drop(resolved);
        }

        _deciding.Dispose();
    }

    /// <summary>Whether the main checkout may hold agents' work: <paramref name="run"/> folded some into it, or an agent of another run or of a side-task left some there that no commit took.</summary>
    private async Task<bool> FoldedAsync(HarnessLayout repository, OrchestratorLayout run, CancellationToken cancellationToken)
    {
        var main = repository.MainCheckoutRoot;

        if (_folded.ContainsKey(main))
        {
            return true;
        }

        var folded = fileSystem.IsFileOrUnlooked(run.FoldsFile) || await work.StandsAsync(repository, cancellationToken).ConfigureAwait(false);

        if (folded)
        {
            _folded[main] = true;
        }

        return folded;
    }

    /// <summary>The directory the isolation keeps every scope's caches and temporary folders below; null where a variable names none for it, and so none was made by it.</summary>
    private string? IsolationDirectory()
    {
        try
        {
            return UserState.IsolationDirectory(platform.HomeDirectory, platform.Current, isolation.GroundReader.Variables);
        }
        catch (VariableNamesNoDirectoryException)
        {
            return null;
        }
    }

    private const string NuGetPackages = "NUGET_PACKAGES";

    /// <summary>The folder the user's own restores keep their packages in; null where there is none.</summary>
    private string? OwnPackages()
    {
        var folder = isolation.GroundReader.Variables(NuGetPackages) is { Length: > 0 } named && Path.IsPathFullyQualified(named) ? named : Path.Combine(platform.HomeDirectory, ".nuget", "packages");
        return fileSystem.IsDirectoryOrUnlooked(folder) ? folder : null;
    }
}
