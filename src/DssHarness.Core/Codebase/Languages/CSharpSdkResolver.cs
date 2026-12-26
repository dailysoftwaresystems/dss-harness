using System.Runtime.CompilerServices;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The front of C#'s binding, which the registration makes (<see cref="CSharpResolverRegistration.Make"/>): each tree is bound
/// by the resolver of the compiler of the SDK its build runs - judged from the tree's root at each judgement of it, as its
/// build is run, asked of <c>dotnet</c> once a run for each choice of an SDK (<see cref="CSharpCompilers.SdkAsync"/>), and
/// loaded once a run, and again as an assembly it reads moves (<see cref="CSharpCompilers.Of"/>), each load with a resolver of
/// its own (<see cref="ChosenAsync"/>) - never by the compiler the tool ships with
/// nor by a language version guessed. Every question of a tree goes to the resolver its last judgement chose, which holds
/// what it keeps of that tree until a judgement or a reading of the tree's root chooses another compiler, or none, and lets
/// it go; a tree no judgement of this run chose one for - asked first by a question that is not one, or let go so -
/// is asked of <c>dotnet</c> then. A tree whose SDK's compiler cannot be loaded, lacks what
/// the binding calls of it or reads a collection expression's <c>with</c> otherwise than the binding does, has one outcome:
/// its reading cannot be had (<see cref="CSharpResolver.ReadingAsync"/>), so every C# and Razor file of it - one bound
/// before, one bound to nothing and generated code kept out alike - is unreadable with why (<see cref="CodeGraphReadings"/>);
/// asked to bind one all the same, it fails by the one rule of a resolver that fails (<see cref="ICodeGraphResolver.JudgeAsync"/>),
/// never bound by another compiler. A project of a tree whose own build runs another SDK is compiled and bound by that SDK's
/// compiler, in a share of the tree's bind (<see cref="CSharpShare"/>). A tree whose root's build runs an SDK older than C# is bound with, or one that cannot be told, is read by the compiler the tool ships with, which binds none of it: each
/// project is refused, or bound, by its own SDK (<see cref="CSharpCompilers.TooOld"/>).
/// </summary>
/// <param name="runner">Starts the build tool, the restore and the compiler, and asks <c>dotnet</c> which SDK a build runs.</param>
/// <param name="fileSystem">Reads the trees' files and the build's.</param>
/// <param name="store">Reads and writes what each resolver keeps of a project.</param>
/// <param name="system">The system this machine is, which the build tool runs on, as the platform seam says it.</param>
/// <param name="resolverOf">
/// Makes the resolver of a compiler this run binds with, once a load of it; none for the one the compiler's load makes
/// (<see cref="CSharpCompiler.Make"/>): what a row hands it is told what a resolver is told of the places it holds.
/// </param>
internal sealed class CSharpSdkResolver(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system, Func<CSharpCompiler, ICodeGraphResolver>? resolverOf = null) : ICodeGraphResolver
{
    /// <summary>The compilers this run loaded.</summary>
    private readonly CSharpCompilers _compilers = new(runner, fileSystem, system);

    /// <summary>
    /// The resolver of each compiler this run binds with, by its folder, with the load it was made of: one a load, holding what
    /// it keeps of every tree it binds, and made again where the folder's compiler is loaded again (<see cref="ChosenAsync"/>).
    /// </summary>
    private readonly Dictionary<string, (CSharpCompiler Compiler, ICodeGraphResolver Resolver)> _resolvers = new(StringComparer.Ordinal);

    /// <summary>The holding of each place held now - by the resolver its last judgement chose -, and the root of the tree judged, by the place.</summary>
    private readonly Dictionary<string, (string Root, Holding By)> _places = new(StringComparer.Ordinal);

    /// <summary>
    /// The resolver last chosen for a tree at each root, by the root - what a project below it is prepared by -, and the
    /// places held now of that root, each held by that resolver: a root goes with the last of its places (<see cref="Dropped"/>),
    /// and a choice of another resolver for it lets go of each (<see cref="Rechosen"/>).
    /// </summary>
    private readonly Dictionary<string, (ICodeGraphResolver Resolver, HashSet<string> Places)> _roots = new(StringComparer.Ordinal);

    /// <summary>
    /// The holding of its place each telling of a tree's generators the front answered was made under, while the telling is
    /// kept: one made by another compiler's resolver may be of another load context's types, and one made under a holding let go
    /// follows what its resolver saw of the place, which it forgot then (<see cref="LetGo"/>).
    /// </summary>
    private readonly ConditionalWeakTable<CodeGraphGenerated, Holding> _tellers = new();

    /// <summary>
    /// Why every project of a tree is told where the telling a sync follows was made by the resolver of another load of a
    /// compiler (<see cref="CodeGraphGenerating.ToldWhole"/>): of another SDK's compiler, or of the same SDK's loaded again
    /// as an assembly it reads moved (<see cref="CSharpCompilers.Of"/>), whose types may be no earlier load's either.
    /// </summary>
    internal const string WholeToldByAnother = "its last telling of them was by another load of a compiler than the one the tree's build runs now: another SDK's, or its own SDK's loaded again as an assembly it reads moved";

    /// <summary>
    /// Why every project of a tree is told where the resolver that made the telling a sync follows let go of the tree's place
    /// since, another compiler or none chosen for it in between, and holds it anew (<see cref="CodeGraphGenerating.ToldWhole"/>).
    /// </summary>
    internal const string WholeToldBeforeLetGo = "its compiler let go of the tree since its last telling of them, so what moved meanwhile of what the projects' builds read outside the tree is not known";

    /// <summary>How many SDKs' compilers this run loaded (<see cref="CSharpCompilers.Loads"/>).</summary>
    internal int Loads => _compilers.Loads;

    /// <inheritdoc/>
    public string Language => CSharpExtractor.Name;

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => CSharpResolver.Bindings;

    /// <inheritdoc/>
    public IResolverPreparationEntry Preparation => new SdkPreparation(this);

    /// <inheritdoc/>
    public IReadOnlyList<string> Reads => CSharpResolver.Readings;

    /// <inheritdoc/>
    public IReadOnlyList<string> ChildrenWrite => CSharpResolver.Written;

    /// <inheritdoc/>
    /// <remarks>Asked of no compiler, as none can be chosen where the SDK is missing.</remarks>
    public Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
        => Task.FromResult(CSharpResolver.Lacking(runner, files));

    /// <inheritdoc/>
    /// <remarks>
    /// The reading of the resolver of the compiler of the SDK the tree's build runs, asked of <c>dotnet</c> from its root; a
    /// reading untold where that SDK's compiler binds nothing, so its C# and Razor files are read by
    /// nothing, with why, and its project files' <c>Using</c> names are not told - never read by the compiler the tool ships with.
    /// A reading of another compiler than the one the places of that root are held by, or of none, lets each of them go
    /// (<see cref="Rechosen"/>): the resolver that held them forgets them, so no question of the tree is answered by the
    /// compiler of an SDK its build no longer runs while its files are read by another's.
    /// </remarks>
    public async Task<CodeGraphReading?> ReadingAsync(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);

        ICodeGraphResolver resolver;

        try
        {
            resolver = await ChosenAsync(root, cancellationToken).ConfigureAwait(false);
        }
        catch (CSharpCompilerException ex)
        {
            Rechosen(root, null);
            return CodeGraphReading.UntoldFor(ex.Message, Language);
        }

        Rechosen(root, resolver);
        return await resolver.ReadingAsync(root, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A telling is handed on only to the resolver that made it, while the holding of the place it was made under lasts
    /// (<see cref="Holding"/>): where the tree's SDK changed since, or its compiler was loaded again as an assembly it reads
    /// moved, the resolver of the load its build runs now is handed none and tells every project, said why
    /// (<see cref="WholeToldByAnother"/>); where it changed and came back - the place let go in
    /// between, with what its resolver saw move of it - so does the one that made it (<see cref="WholeToldBeforeLetGo"/>). A
    /// comparison asks nothing of what moved (<see cref="CodeGraphGenerating.Comparing"/>), so it follows a telling of its
    /// resolver's whatever holding that was made under, and what it answers stands by that one.
    /// </remarks>
    public async Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var by = await HeldAsync(request.Tree, cancellationToken).ConfigureAwait(false);

        if (request.Told is { } told)
        {
            var teller = _tellers.TryGetValue(told, out var made) ? made : null;

            if (ReferenceEquals(teller?.Resolver, by.Resolver) && (request.Comparing || ReferenceEquals(teller, by)))
            {
                by = teller!;
            }
            else
            {
                request.ToldWhole(ReferenceEquals(teller?.Resolver, by.Resolver) ? WholeToldBeforeLetGo : WholeToldByAnother);
                request = request with { Told = null, Changed = [] };
            }
        }

        var answer = await by.Resolver.GeneratingAsync(request, cancellationToken).ConfigureAwait(false);
        _tellers.AddOrUpdate(answer, by);
        return answer;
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
    public string ProjectEnding => CSharpResolver.ProjectFileEnding;

    /// <inheritdoc/>
    /// <remarks>
    /// The SDK its build runs is judged from the tree's root first, each judgement: asked of <c>dotnet</c> where this run has
    /// not asked that choice (<see cref="CSharpCompilers.SdkAsync"/>). A judgement that finds none to choose lets go, before it
    /// raises, of each place of the tree's root, as a reading that finds none does (<see cref="Rechosen"/>), and of its own
    /// place where that is held at another root: the resolver an earlier judgement chose forgets each, so no compiler of an SDK
    /// the tree's build no longer runs answers another question of one. One stopped, or that met a place it could not see past,
    /// found nothing of the tree's SDK: what is held stays.
    /// </remarks>
    public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        ICodeGraphResolver resolver;

        try
        {
            resolver = await ChosenAsync(tree.Root, cancellationToken).ConfigureAwait(false);
        }
        catch (CSharpCompilerException)
        {
            Rechosen(tree.Root, null);
            Dropped(tree.Place);
            throw;
        }

        Choose(tree.Place, tree.Root, resolver);
        return await resolver.JudgeAsync(tree, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var by = await HeldAsync(request.Tree, cancellationToken).ConfigureAwait(false);
        return await by.Resolver.BindAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        var by = await HeldAsync(version.Tree, cancellationToken).ConfigureAwait(false);
        return await by.Resolver.BindVersionAsync(version, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        try
        {
            var by = await HeldAsync(tree, cancellationToken).ConfigureAwait(false);
            return await by.Resolver.UnitsOfAsync(tree, held, changed, cancellationToken).ConfigureAwait(false);
        }
        catch (CSharpCompilerException ex)
        {
            return _ => CodeGraphUnits.UntoldFor(ex.Message);
        }
    }

    /// <inheritdoc/>
    public void Dropped(string place)
    {
        ArgumentNullException.ThrowIfNull(place);

        lock (_places)
        {
            LetGo(place);
        }
    }

    /// <summary>
    /// Lets go of <paramref name="place"/>, where it is held: the resolver that held it forgets it
    /// (<see cref="ICodeGraphResolver.Dropped"/>), and its root goes with the last of its places. Called under the lock.
    /// </summary>
    private void LetGo(string place)
    {
        if (!_places.Remove(place, out var chosen))
        {
            return;
        }

        var (_, places) = _roots[chosen.Root];
        places.Remove(place);

        if (places.Count == 0)
        {
            _roots.Remove(chosen.Root);
        }

        chosen.By.Resolver.Dropped(place);
    }

    /// <summary>
    /// Lets go of each place of <paramref name="root"/> where <paramref name="resolver"/> is not the one they are held by -
    /// another compiler chosen for the tree at that root, or none to be had (null): each forgotten by the resolver that held
    /// it, and asked of the one chosen next. A step each place let go.
    /// </summary>
    private void Rechosen(string root, ICodeGraphResolver? resolver)
    {
        lock (_places)
        {
            if (_roots.TryGetValue(root, out var held) && !ReferenceEquals(held.Resolver, resolver))
            {
                foreach (var place in Work.Each(held.Places.Order(StringComparer.Ordinal).ToList()))
                {
                    LetGo(place);
                }
            }
        }
    }

    /// <summary>
    /// The holding of <paramref name="tree"/>'s place by the resolver its last judgement chose; where none of this run did, by
    /// the one of the SDK its build runs, asked of <c>dotnet</c> now.
    /// </summary>
    private async Task<Holding> HeldAsync(CodeGraphTree tree, CancellationToken cancellationToken)
    {
        lock (_places)
        {
            if (_places.TryGetValue(tree.Place, out var chosen))
            {
                return chosen.By;
            }
        }

        return Choose(tree.Place, tree.Root, await ChosenAsync(tree.Root, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Keeps <paramref name="resolver"/> as the one <paramref name="place"/> is bound by: each place of its root held by
    /// another is let go first (<see cref="Rechosen"/>), and the place itself where it was held at another root, so a tree
    /// whose SDK changed is held by one resolver alone, and every place of a root by the one last chosen for it. Its holding:
    /// the one it was held by where it is held by that resolver already, else one begun now.
    /// </summary>
    private Holding Choose(string place, string root, ICodeGraphResolver resolver)
    {
        lock (_places)
        {
            if (_places.TryGetValue(place, out var before) && before.Root != root)
            {
                LetGo(place);
            }

            Rechosen(root, resolver);

            if (!_roots.TryGetValue(root, out var held))
            {
                _roots[root] = held = (resolver, new HashSet<string>(StringComparer.Ordinal));
            }

            if (held.Places.Add(place))
            {
                _places[place] = (root, new Holding(resolver));
            }

            return _places[place].By;
        }
    }

    /// <summary>
    /// One holding of a place by <paramref name="resolver"/>, from the choice that began it (<see cref="Choose"/>) until the
    /// place is let go (<see cref="LetGo"/>): a place let go and chosen for the same resolver again is held by another, for
    /// what the resolver saw of it under the first is forgotten. Told apart by being the very one.
    /// </summary>
    /// <param name="resolver">The resolver that holds the place.</param>
    private sealed class Holding(ICodeGraphResolver resolver)
    {
        /// <summary>The resolver that holds the place.</summary>
        public ICodeGraphResolver Resolver { get; } = resolver;
    }

    /// <summary>
    /// The resolver of the compiler of the SDK a build run in <paramref name="folder"/> runs (<see cref="CSharpCompilers.OfAsync"/>),
    /// made once a load of it: where the compilers answer another load of that folder's compiler - an assembly it reads moved -
    /// a new one is made of it, so the tree is bound through the load each project's key sees, and each place the resolver of
    /// the load before held is let go as its root is chosen the new one (<see cref="Rechosen"/>). Refused with why where that
    /// SDK's compiler binds nothing.
    /// </summary>
    private async Task<ICodeGraphResolver> ChosenAsync(string folder, CancellationToken cancellationToken)
    {
        var compiler = await _compilers.OfAsync(folder, cancellationToken).ConfigureAwait(false);

        if (compiler is not { Make: { } make })
        {
            throw new CSharpCompilerException(compiler.Unbound!);
        }

        lock (_resolvers)
        {
            if (!_resolvers.TryGetValue(compiler.Folder, out var made) || !ReferenceEquals(made.Compiler, compiler))
            {
                _resolvers[compiler.Folder] = made = (compiler, resolverOf?.Invoke(compiler) ?? make(runner, fileSystem, store));
            }

            return made.Resolver;
        }
    }

    /// <summary>
    /// The resolver whose tree holds the project at <paramref name="project"/>: the one a judgement of this run chose for the
    /// nearest root above it, else the one of the SDK a build run in its folder runs.
    /// </summary>
    private async Task<ICodeGraphResolver> OfProjectAsync(string project, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(project) ?? project;

        lock (_places)
        {
            foreach (var at in UpwardLookups.FoldersFrom(folder))
            {
                if (_roots.TryGetValue(at, out var held))
                {
                    return held.Resolver;
                }
            }
        }

        return await ChosenAsync(folder, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The preparation of C#'s projects: each project prepared by the preparation of the resolver whose tree holds it
    /// (<see cref="OfProjectAsync"/>), whose asking of the build tool is that resolver's own.
    /// </summary>
    private sealed class SdkPreparation(CSharpSdkResolver front) : IResolverPreparationEntry
    {
        /// <inheritdoc/>
        public string Language => CSharpExtractor.Name;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> Environment => CSharpProjects.Settings;

        /// <inheritdoc/>
        public async Task<bool> IsReadyAsync(string project, CancellationToken cancellationToken = default)
            => await (await EntryAsync(project, cancellationToken).ConfigureAwait(false)).IsReadyAsync(project, cancellationToken).ConfigureAwait(false);

        /// <inheritdoc/>
        public async Task<string> StandingAsync(string project, CancellationToken cancellationToken = default)
            => await (await EntryAsync(project, cancellationToken).ConfigureAwait(false)).StandingAsync(project, cancellationToken).ConfigureAwait(false);

        /// <inheritdoc/>
        public async Task<ResolverCommand> PrepareAsync(string project, string root, CancellationToken cancellationToken = default)
            => await (await EntryAsync(project, cancellationToken).ConfigureAwait(false)).PrepareAsync(project, root, cancellationToken).ConfigureAwait(false);

        /// <inheritdoc/>
        public async Task<IReadOnlyList<IReadOnlyList<string>>> TogetherAsync(IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
        {
            var parts = new List<IReadOnlyList<string>>();

            foreach (var of in await HeldByAsync(projects, cancellationToken).ConfigureAwait(false))
            {
                parts.AddRange(await of.Key.Preparation!.TogetherAsync([.. of], root, cancellationToken).ConfigureAwait(false));
            }

            return parts;
        }

        /// <inheritdoc/>
        public async Task ReadyingAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken = default)
        {
            foreach (var of in await HeldByAsync(projects, cancellationToken).ConfigureAwait(false))
            {
                await of.Key.Preparation!.ReadyingAsync([.. of], cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>The projects by the resolver whose tree holds each.</summary>
        private async Task<IEnumerable<IGrouping<ICodeGraphResolver, string>>> HeldByAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken)
        {
            var held = new List<(ICodeGraphResolver Resolver, string Project)>();

            foreach (var project in projects)
            {
                Work.Step();
                held.Add((await front.OfProjectAsync(project, cancellationToken).ConfigureAwait(false), project));
            }

            return held.GroupBy(one => one.Resolver, one => one.Project);
        }

        /// <inheritdoc/>
        public async Task<ResolverTogether> PrepareAllAsync(IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
            => await (await EntryAsync(projects[0], cancellationToken).ConfigureAwait(false)).PrepareAllAsync(projects, root, cancellationToken).ConfigureAwait(false);

        /// <summary>The preparation of the resolver whose tree holds <paramref name="project"/>.</summary>
        private async Task<IResolverPreparationEntry> EntryAsync(string project, CancellationToken cancellationToken)
            => (await front.OfProjectAsync(project, cancellationToken).ConfigureAwait(false)).Preparation
                ?? throw new InvalidOperationException("a C# resolver always has a preparation");
    }
}

/// <summary>
/// Why a tree's C# is bound by no compiler: that of the SDK its build runs cannot be loaded, lacks
/// what the binding calls of it or reads a collection expression's <c>with</c> otherwise than the binding does
/// (<see cref="CSharpCompilers"/>). Such a tree's reading cannot be had, so each of its C# and Razor files is unreadable with
/// the same why before any is bound; raised by the front of C#'s binding where it is asked of such a tree all the same, so
/// a file it is asked of is bound to nothing with this why, by the one rule of a resolver that fails.
/// </summary>
/// <param name="message">Why.</param>
internal sealed class CSharpCompilerException(string message) : Exception(message);
