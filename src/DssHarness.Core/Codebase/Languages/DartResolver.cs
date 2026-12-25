using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>What the Dart resolver judged of a tree: the packages its files are of, as they stand now, which its bind of the same sync takes.</summary>
/// <param name="projects">The packages it binds again, by their files.</param>
/// <param name="packages">The packages.</param>
/// <param name="index">What was kept of the tree's files.</param>
internal sealed class DartJudgement(IReadOnlyList<string> projects, DartPackages packages, DartTreeIndex index) : CodeGraphJudgement(projects)
{
    /// <summary>The packages.</summary>
    public DartPackages Packages { get; } = packages;

    /// <summary>What was kept of the tree's files.</summary>
    public DartTreeIndex Index { get; } = index;
}

/// <summary>
/// Binds a tree's Dart files by the analyzer of the Dart SDK each package pins (<see cref="DartSdks"/>), over the packages pub resolved
/// for it (<see cref="DartPackages"/>): every name a file writes is linked to the declaration the analyzer binds it to
/// (<see cref="DartBinder"/>), and to none where it binds it to none. A package with no SDK here, or whose packages were not resolved,
/// binds to nothing with why and how it is prepared; nothing is fetched, and no program is started but the analyzer. Each file's
/// tag holds the key of all its binding reads - its content, what the files it imports show at any remove, the SDK and the resolved
/// packages - so a change binds again the file it is of, and those that import it where it changed what they see.
/// </summary>
internal sealed class DartResolver(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) : ICodeGraphResolver
{
    /// <summary>The version of what a binding makes of the analyzer's answer: another binds every file again.</summary>
    internal const int Version = 1;

    /// <summary>What begins the tag of a file bound.</summary>
    internal const string BoundTag = "bound:dart:";

    /// <summary>What begins the tag of a file bound to nothing, as its package is not prepared.</summary>
    internal const string UnboundTag = "unbound:dart:";

    /// <summary>What begins the tag of a file that changed as it was bound, which the next sync binds again.</summary>
    internal const string MovedTag = "moved:dart:";

    /// <inheritdoc/>
    public string Language => DartExtractor.Name;

    /// <inheritdoc/>
    /// <remarks>None: what prepares a package fetches from pub, which no graph does.</remarks>
    public IResolverPreparationEntry? Preparation => null;

    /// <inheritdoc/>
    /// <remarks>What the analyzer caches and its settings; never the index of its files, which the tool alone writes.</remarks>
    public IReadOnlyList<string> ChildrenWrite => Written;

    /// <summary>The folders of its place the analyzer writes (<see cref="ChildrenWrite"/>).</summary>
    internal static readonly IReadOnlyList<string> Written = [DartAnalyzer.CacheFolder, DartAnalyzer.HomeFolder];

    /// <inheritdoc/>
    public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return await JudgedAsync(tree, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>For each package that holds Dart code: the SDK it pins, or its packages where pub never resolved them here.</remarks>
    public async Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        var tree = new CodeGraphTree(root, root, Work.Each(files).ToDictionary(file => file, file => new CodeGraphFileEntry(string.Empty, CodeFileStates.Listed, 0), StringComparer.Ordinal));
        var packages = await PackagesOfAsync(tree, cancellationToken).ConfigureAwait(false);

        return [.. files.Where(file => file.EndsWith(DartFile, StringComparison.Ordinal)).Select(file => packages.Of(file).Lack).OfType<ExtractLack>().Distinct().OrderBy(lack => lack.Project, StringComparer.Ordinal)];
    }

    private async Task<DartPackages> PackagesOfAsync(CodeGraphTree tree, CancellationToken cancellationToken)
        => new(tree, runner, fileSystem, system, await CodeGraphCheckouts.OfAsync(fileSystem, tree.Root, cancellationToken).ConfigureAwait(false));

    private async Task<DartJudgement> JudgedAsync(CodeGraphTree tree, CancellationToken cancellationToken)
    {
        var packages = await PackagesOfAsync(tree, cancellationToken).ConfigureAwait(false);
        var index = store.ReadGraphResolved<DartTreeIndex>(IndexFile(tree.Place), DartTreeIndex.What) ?? DartTreeIndex.None;
        var again = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var path in Work.Each(tree.Linked(Language)))
        {
            var package = packages.Of(path);

            if (tree.Entries[path].Settings is { } tag && !tag.StartsWith(package.Tag, StringComparison.Ordinal))
            {
                again.Add(package.Project);
            }
        }

        // A file a generator wrote again, which no listing of the tree shows.
        foreach (var (path, stood) in index.Unlisted)
        {
            Work.Step();

            if (fileSystem.StandingOf(Whole(tree.Root, path)) != stood.Standing)
            {
                again.Add(packages.Of(path).Project);
            }
        }

        return new DartJudgement([.. again], packages, index);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tree = request.Tree;
        var judged = request.Judged as DartJudgement ?? await JudgedAsync(tree, cancellationToken).ConfigureAwait(false);
        var binding = new Binding(this, tree, request.Held, judged.Packages, judged.Index, new Dictionary<string, string?>(StringComparer.Ordinal));
        var linked = tree.Linked(Language);
        var asked = Work.Each(linked).Where(path => request.Changed is null || request.Changed.Contains(path) || tree.Entries[path].Settings != binding.TagOf(path)).Order(StringComparer.Ordinal).ToList();

        // One whose binding would be the one the graph holds is handed back as it is, where every file is asked for.
        var standing = asked.Where(path => tree.Entries[path].Settings == binding.TagOf(path) && request.Held(path) is { Bound: true }).ToHashSet(StringComparer.Ordinal);
        var stood = asked.Where(path => !standing.Contains(path)).Select(path => (Path: Whole(tree.Root, path), Seen: fileSystem.StandingOf(Whole(tree.Root, path)))).ToList();
        var bound = await binding.BindAsync([.. asked.Where(path => !standing.Contains(path))], cancellationToken).ConfigureAwait(false);
        var still = stood.Count == 0 || tree.ListedStillAsync is not { } listedStill || await listedStill(stood, cancellationToken).ConfigureAwait(false);

        binding.Keep();

        return asked
            .Select(path => (path, File: standing.Contains(path) ? new CodeGraphBoundFile(request.Held(path)!, binding.TagOf(path))
                : binding.Failed.TryGetValue(path, out var lack) ? CodeGraphResolvers.Lacking(bound[path], lack)
                : new CodeGraphBoundFile(bound[path], still ? binding.TagOf(path) : MovedTag + binding.TagOf(path))))
            .ToDictionary(file => file.path, file => file.File, StringComparer.Ordinal);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A version's <c>pubspec.yaml</c> and <c>analysis_options.yaml</c> are the tree's as it stands: its packages as they are resolved now, for what an older one
    /// would have resolved is nowhere. Nothing is lost by it: a change of the first asks for every test of its package, and the second runs none.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var texts = Work.Each(version.Texts).Where(text => text.Key.EndsWith(DartFile, StringComparison.Ordinal)).ToDictionary(text => text.Key, text => text.Value.Read, StringComparer.Ordinal);

        if (texts.Count == 0)
        {
            return new Dictionary<string, FileExtract>(StringComparer.Ordinal);
        }

        var judged = await JudgedAsync(version.Tree, cancellationToken).ConfigureAwait(false);
        var side = version.Side with { Place = version.Tree.Place };
        var was = new Binding(this, version.Tree, path => version.Was?.Invoke(path), judged.Packages, judged.Index, new Dictionary<string, string?>(StringComparer.Ordinal));
        var binding = new Binding(this, side, version.Held, await PackagesOfAsync(side, cancellationToken).ConfigureAwait(false), judged.Index, texts);
        var trees = version.Tree.Linked(Language);

        // The files of the version, and each other one that sees another tree by them.
        var asked = Work.Each(side.Linked(Language)).Where(path => texts.ContainsKey(path) || !trees.Contains(path) || binding.TagOf(path) != was.TagOf(path)).Order(StringComparer.Ordinal).ToList();
        var bound = await binding.BindAsync(asked, cancellationToken).ConfigureAwait(false);

        // What its analyzer did not tell is not known: a file left out, or bound to nothing, would read as one that named nothing.
        // A file its analyzer fails on alone as the tree holds it too is told by that side: what imports it runs whole.
        var why = binding.Failed.Select(file => (file.Key, file.Value.Why))
            .Concat(bound.Select(file => (file.Key, Why: Failure(file.Value))).Where(file => file.Why is not null && Failure(version.Was?.Invoke(file.Key)) is null).Select(file => (file.Key, Why: $"'{file.Key}': {file.Why}")))
            .OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => file.Why).FirstOrDefault();
        return why is null ? bound : throw new CodeGraphLackingException(why);

        static string? Failure(FileExtract? extract) => extract?.Dynamic.FirstOrDefault(mark => mark.ToolFailed)?.Why;
    }

    /// <summary>How a Dart file's name ends.</summary>
    private const string DartFile = ".dart";

    private static string IndexFile(string place) => Path.Combine(place, "files.json");

    private static string Whole(string root, string path) => Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>One bind of some files of a tree, or of a version of it.</summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="heldOf">The extract the graph holds of a file, by its path.</param>
    /// <param name="packages">Its packages.</param>
    /// <param name="index">What was kept of its files.</param>
    /// <param name="texts">Each file read otherwise than it stands, by its path, with its text; null of one that is not there.</param>
    private sealed class Binding(DartResolver resolver, CodeGraphTree tree, Func<string, FileExtract?> heldOf, DartPackages packages, DartTreeIndex index, IReadOnlyDictionary<string, string?> texts)
    {
        private readonly IFileSystem _fileSystem = resolver.FileSystem;
        private readonly IReadOnlySet<string> _linked = tree.Linked(DartExtractor.Name);
        private readonly CodeGraphTreeRoot _root = new(tree.Root, () => PathCase.Nearest(resolver.FileSystem, tree.Root));
        private readonly Dictionary<string, FileExtract?> _extracts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DartFileFacts> _facts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DartUnlistedFile> _unlisted = new(StringComparer.Ordinal);

        /// <summary>What was lacking for each file whose analyzer failed as it ran, by its path.</summary>
        public Dictionary<string, ExtractLack> Failed { get; } = new(StringComparer.Ordinal);

        private readonly Dictionary<string, string> _tags = new(StringComparer.Ordinal);
        private DartKeys? _keys;

        /// <summary>Each analyzer's binder of this bind, which tells what is settled once every file is bound.</summary>
        private readonly List<DartBinder> _binders = [];

        /// <summary>The tag of the binding the file at <paramref name="path"/> would be given now.</summary>
        public string TagOf(string path)
        {
            if (_tags.TryGetValue(path, out var held))
            {
                return held;
            }

            var package = packages.Of(path);
            _keys ??= new DartKeys(ShownBy);
            var configuration = DartReading.IsSuite(path) ? ConfigurationOf(path) : null;

            // One bound to nothing is bound of why alone.
            return _tags[path] = package.Lack is not null ? package.Tag + FactsOf(path)!.Blob : package.Tag + _keys.Of(path, $"{FactsOf(path)!.Blob}\n{configuration}");
        }

        /// <summary>The bound extract of each of <paramref name="asked"/>.</summary>
        public async Task<IReadOnlyDictionary<string, FileExtract>> BindAsync(IReadOnlyList<string> asked, CancellationToken cancellationToken)
        {
            var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

            // One the graph holds bound holds what it was bound to alone, and no name that was bound to nothing: it is read again.
            foreach (var path in asked.Where(path => ExtractOf(path)?.Bound != false))
            {
                Work.Step();
                _extracts[path] = ReadAgain(path);
            }

            foreach (var path in asked.Where(path => packages.Of(path).Lack is not null))
            {
                bound[path] = ExtractOf(path)!.UnboundBy(packages.Of(path).Lack!);
            }

            foreach (var of in asked.Where(path => packages.Of(path).Lack is null).GroupBy(path => packages.Of(path).Sdk!))
            {
                try
                {
                    await BindAsync(of.Key, [.. of], bound, cancellationToken).ConfigureAwait(false);
                }
                catch (ToolServerException ex)
                {
                    // One SDK's analyzer that fails leaves another's packages bound: asked again at the next sync.
                    var lack = new ExtractLack(DartExtractor.Name, $"the analyzer of the Dart {of.Key.Version} in '{of.Key.Folder}' failed: {ex.Message.TrimEnd('.')}");

                    foreach (var path in of)
                    {
                        // Each package's own to lack, so that what is built on another SDK's is told apart.
                        Failed[path] = packages.Of(path) is { Named: true } package ? lack with { Project = package.Project } : lack;
                        bound[path] = ExtractOf(path)!.UnboundBy(Failed[path]);
                    }
                }
            }

            foreach (var path in asked)
            {
                _extracts[path] = bound[path];
                _facts[path] = Read(path, FactsOf(path)!.Blob, bound[path]) with { Tag = TagOf(path) };
            }

            Answered(asked, bound);
            return bound;
        }

        /// <summary>Keeps what was read of the tree's files, for the next bind; of a file bound to nothing, or gone, nothing.</summary>
        public void Keep()
        {
            var files = Work.Each(_linked).ToDictionary(path => path, path => FactsOf(path)!, StringComparer.Ordinal);

            if (files.Count != index.Files.Count || !files.All(file => index.Files.TryGetValue(file.Key, out var was) && ReferenceEquals(was, file.Value)) || !_unlisted.OrderBy(each => each.Key, StringComparer.Ordinal).SequenceEqual(index.Unlisted.OrderBy(each => each.Key, StringComparer.Ordinal)))
            {
                resolver.Store.WriteGraphResolved(IndexFile(tree.Place), DartTreeIndex.What, new DartTreeIndex(DartTreeIndex.CurrentSchema, files, _unlisted));
            }
        }

        private async Task BindAsync(DartSdk sdk, IReadOnlyList<string> asked, Dictionary<string, FileExtract> bound, CancellationToken cancellationToken)
        {
            _binders.Add(new DartBinder(_root, _linked, ExtractOf, path => packages.Of(path).Config, packages.IsOwn, sdk.Folder, _fileSystem, PathCase.ComparisonOf(PathCase.Nearest(_fileSystem, tree.Root))));
            var binder = _binders[^1];

            // How far into each file its last name stands: one that writes none asks nothing.
            var lengths = asked.ToDictionary(path => path, path => ExtractOf(path)!.References.Max(reference => reference.At) + 1 ?? 0, StringComparer.Ordinal);
            var given = new Dictionary<string, string>(StringComparer.Ordinal);

            // Each package's configuration as far as it changes what a name is bound to: without its lints, its exclusions and its plugins.
            foreach (var (path, experiments) in asked.Select(packages.Of).Distinct().SelectMany(package => package.Experiments))
            {
                given[Whole(path)] = experiments.Count == 0 ? string.Empty : $"analyzer:\n  enable-experiment:\n{string.Concat(experiments.Select(experiment => $"    - {experiment}\n"))}";
            }

            // What names a package of the tree by another checkout's copy, naming the tree's own.
            foreach (var config in asked.Select(path => packages.Of(path).Config).OfType<DartPackageConfig>().Where(config => config.Given is not null).Distinct())
            {
                given[config.File] = config.Given!;
            }

            foreach (var (path, text) in texts)
            {
                given[Whole(path)] = text ?? string.Empty;
            }

            var renamed = Absent(given);

            // Its folder is the tree's own, gone with it: what an SDK caches there is by what it read.
            foreach (var folder in Written)
            {
                _fileSystem.CreateDirectory(Path.Combine(tree.Place, folder));
            }

            var analyzer = await DartAnalyzer.StartAsync(resolver.Runner, packages.ProgramOf(sdk), tree.Place, [.. asked.Concat(LibrariesOf(asked)).Distinct(StringComparer.Ordinal).Select(Whole)], given, cancellationToken).ConfigureAwait(false);

            await using (analyzer.ConfigureAwait(false))
            {
                foreach (var together in asked.Chunk(DartAnalyzer.Together))
                {
                    var answers = await analyzer.AskAsync([.. together.Select(path => (Whole(path), lengths[path]))], cancellationToken).ConfigureAwait(false);

                    foreach (var path in together)
                    {
                        Work.Step();
                        var read = ExtractOf(path)!;
                        var answer = answers[Whole(path)];

                        if (renamed.TryGetValue(path, out var names))
                        {
                            answer = answer with { Faults = [.. answer.Faults.Select(fault => fault with { Said = names.Aggregate(fault.Said, (said, name) => said.Replace(name.Given, name.Address, StringComparison.Ordinal)) })] };
                        }

                        if (answer.Refused is { } refused)
                        {
                            bound[path] = read.UnboundBy($"the analyzer of Dart {sdk.Version} failed on it: {refused}", toolFailed: true);
                            continue;
                        }

                        var loose = DartBinder.Loose(read, answer) is { Count: > 0 } places ? await analyzer.DynamicAsync(Whole(path), places, cancellationToken).ConfigureAwait(false) : new HashSet<int>();
                        bound[path] = binder.Bind(path, read, answer, loose, DartReading.IsSuite(path) ? ConfigurationOf(path) : null);
                    }
                }
            }
        }

        /// <summary>
        /// Gives <paramref name="given"/> each file that names one a version does not hold as text that names, in its place, one that is nowhere: the analyzer reads what
        /// stands on the disk but where it is given a text, and is told of no file that is gone, while an empty one is found, and hides that it is. The name is as long, so
        /// each place of the text stands. Answers what each file's names were changed to, by its path, for what the analyzer says of them to be said as they are written.
        /// </summary>
        private Dictionary<string, IReadOnlyList<(string Address, string Given)>> Absent(Dictionary<string, string> given)
        {
            var renamed = new Dictionary<string, IReadOnlyList<(string Address, string Given)>>(StringComparer.Ordinal);

            if (texts.Values.All(text => text is not null))
            {
                return renamed;
            }

            foreach (var path in Work.Each(_linked))
            {
                var names = FactsOf(path)!.Imports.Distinct(StringComparer.Ordinal).Where(address => PathOf(path, address) is { } named && texts.TryGetValue(named, out var text) && text is null)
                    .Select(address => (Address: address, Given: Nowhere(path, address))).ToList();

                if (names.Count > 0)
                {
                    given[Whole(path)] = names.Aggregate(texts.GetValueOrDefault(path) ?? ReadWhole(path), (text, name) => text.Replace($"'{name.Address}'", $"'{name.Given}'", StringComparison.Ordinal).Replace($"\"{name.Address}\"", $"\"{name.Given}\"", StringComparison.Ordinal));
                    renamed[path] = names;
                }
            }

            return renamed;

            // Its last letter another, whichever names no file that is there.
            string Nowhere(string path, string address)
                => Enumerable.Range('0', 10).Concat(Enumerable.Range('a', 26)).Select(letter => address[..^1] + (char)letter)
                    .First(name => PathOf(path, name) is not { } named || (!_linked.Contains(named) && !texts.ContainsKey(named) && !_fileSystem.IsFileOrUnlooked(Whole(named))));
        }

        /// <summary>The text of the file at <paramref name="path"/> as it stands.</summary>
        private string ReadWhole(string path)
        {
            using var reading = new StreamReader(_fileSystem.OpenRead(Whole(path)));
            return reading.ReadToEnd();
        }

        /// <summary>
        /// Each file that takes one of <paramref name="asked"/> as its part where that names its library by the library's name alone
        /// (<c>part of shop.cart;</c>): what says no file, so the analyzer knows the library only where it is given it. A look at
        /// every file's imports, where one is asked.
        /// </summary>
        private IEnumerable<string> LibrariesOf(IReadOnlyList<string> asked)
        {
            var parts = Work.Each(asked).Where(path => ExtractOf(path)!.Nodes.FirstOrDefault()?.Scope is { } scope && scope != path && !ExtractOf(path)!.Imports.Any(import => import.Shares)).ToHashSet(StringComparer.Ordinal);
            return parts.Count == 0 ? [] : Work.Each(_linked).Where(path => FactsOf(path)!.Imports.Any(address => PathOf(path, address) is { } named && parts.Contains(named)));
        }

        /// <summary>
        /// Gives each file asked what is told once every file is bound: what a call of a function of the project's by a test framework's name declares
        /// (<see cref="DartWrappers"/>), what reads a member changed in place whose type declares the writing half alone, and what its types answer by members
        /// they take from others (<see cref="DartAnswers"/>).
        /// </summary>
        private void Answered(IReadOnlyList<string> asked, Dictionary<string, FileExtract> bound)
        {
            var types = new Lazy<Dictionary<string, DartTypeFacts>>(() => Work.Each(_linked).SelectMany(path => FactsOf(path)!.Types).GroupBy(type => type.Id, StringComparer.Ordinal).ToDictionary(type => type.Key, type => type.First(), StringComparer.Ordinal));
            var answers = new DartAnswers(id => types.Value.GetValueOrDefault(id));

            foreach (var (path, settled) in DartWrappers.Settled([.. _binders.SelectMany(binder => binder.Wrapped)], ExtractOf))
            {
                bound[path] = _extracts[path] = settled;
            }

            foreach (var file in _binders.SelectMany(binder => binder.Halves).GroupBy(half => half.Path, StringComparer.Ordinal))
            {
                var read = file.Select(half => (half.Reference, Member: answers.Named(half.Type, half.Member))).ToList();
                bound[file.Key] = _extracts[file.Key] = bound[file.Key] with
                {
                    References = [.. bound[file.Key].References, .. read.Where(half => half.Member is not null).Select(half => half.Reference with { Targets = [half.Member!], Arity = null })],
                    Dynamic = [.. bound[file.Key].Dynamic, .. read.Where(half => half.Member is null).Select(half => DartBinder.Unread(half.Reference)).Distinct()],
                };
            }

            foreach (var path in asked)
            {
                var edges = _facts[path].Types.SelectMany(type => answers.Of(type).Select(pair => new ExtractEdge(pair.Called, pair.Runs, CodeEdgeKinds.Dispatches, type.Line))).ToList();

                if (edges.Count > 0)
                {
                    bound[path] = _extracts[path] = bound[path] with { Edges = [.. (bound[path].Edges ?? []).Concat(edges).Distinct()] };
                }
            }
        }

        /// <summary>The extract of the file at <paramref name="path"/>: of one bound now, as it is bound; else as the graph holds it.</summary>
        private FileExtract? ExtractOf(string path) => _extracts.TryGetValue(path, out var held) ? held : _extracts[path] = heldOf(path);

        /// <summary>The file at <paramref name="path"/> read as it stands, or as the version bound has it.</summary>
        private FileExtract ReadAgain(string path)
        {
            if (texts.TryGetValue(path, out var given))
            {
                return given is null ? FileExtract.Empty : Read(given);
            }

            return Read(ReadWhole(path));

            // With what the core gives an extract a reader answers, for this one goes to the graph's records as that does.
            FileExtract Read(string whole)
            {
                var text = CodeText.Of(whole);
                return new DartReading(DartExtractor.Name, path, text).Read().WithDigests(text);
            }
        }

        /// <summary>What a file shows and what it imports, by paths of the tree: a linked one's as it is kept, another's read where it stands.</summary>
        private (string Shows, IReadOnlyList<string> Imports)? ShownBy(string path)
            => FactsOf(path) is { } facts ? (facts.Shows, [.. facts.Imports.Select(address => PathOf(path, address)).OfType<string>().Distinct(StringComparer.Ordinal)]) : null;

        private DartFileFacts? FactsOf(string path)
        {
            if (_facts.TryGetValue(path, out var held))
            {
                return held;
            }

            if (_linked.Contains(path))
            {
                var entry = tree.Entries[path];
                var blob = entry.Blob ?? string.Empty;

                // What is kept of the types is true of the binding it was read of alone.
                return _facts[path] = !texts.ContainsKey(path) && index.Files.TryGetValue(path, out var kept) && kept.Blob == blob && kept.Tag is not null && kept.Tag == entry.Settings ? kept : Read(path, blob, ExtractOf(path) ?? FileExtract.Empty);
            }

            return Unlisted(path) is { } unlisted ? _facts[path] = unlisted : null;
        }

        /// <summary>What a file of the tree the graph does not link shows; null where none is there.</summary>
        private DartFileFacts? Unlisted(string path)
        {
            if (texts.TryGetValue(path, out var given))
            {
                return given is null ? null : Told(given);
            }

            // Told as it stands though it does not, so one that comes is seen. One that stands as it did shows what it did.
            var standing = _fileSystem.StandingOf(Whole(path));
            var file = standing is not null && index.Unlisted.TryGetValue(path, out var kept) && kept.Standing == standing ? kept
                : new DartUnlistedFile(standing, _fileSystem.IsFileOrUnlooked(Whole(path)) ? Told(ReadWhole(path)) : null);

            _unlisted[path] = file;
            return file.Facts;

            DartFileFacts Told(string text) => Read(path, FileContentHash.HalfOf(FileContentHash.OfText(text)), new DartReading(DartExtractor.Name, path, CodeText.Of(text)).Read());
        }

        private static DartFileFacts Read(string path, string blob, FileExtract extract)
        {
            var bases = extract.References.Where(reference => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements or CodeEdgeKinds.MixesIn && reference.Targets is { Count: > 0 }).ToLookup(reference => reference.From);
            var members = extract.Nodes.Where(node => node is { Kind: CodeNodeKinds.Member, Parent: not null } && node.SubKind is "method" or "getter" or "setter" or "operator" or "field").ToLookup(node => node.Parent!);

            return new DartFileFacts(
                blob,
                extract.Surface?.Rows.FirstOrDefault()?.Digest ?? blob,
                [.. extract.Imports.Where(import => import.Form is CodeImportForms.Relative or CodeImportForms.Address).Select(import => import.Target)],
                [.. extract.Nodes.Where(node => node is { Kind: CodeNodeKinds.Type, SubKind: "class" or "mixin" or "enum" }).Select(type => new DartTypeFacts(
                    type.Id.Whole(),
                    type.SubKind!,
                    type.Start,
                    [.. bases[type.Id].SelectMany(reference => reference.Targets!.Select(target => new DartSuper(reference.Kind, target)))],
                    [.. members[type.Id].Where(member => !member.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal)).SelectMany(MembersOf)]))],
                null);

            // A field answers a getter of its name, and a setter where it may be written.
            static IEnumerable<DartMemberFacts> MembersOf(ExtractNode member)
            {
                var runs = !member.Prototype && !member.Modifiers.Contains("abstract", StringComparer.Ordinal);
                yield return new DartMemberFacts(member.Name, member.Id.Whole(), runs, member.SeenIn?.Whole());

                if (member.SubKind == "field" && !member.Modifiers.Contains("final", StringComparer.Ordinal))
                {
                    yield return new DartMemberFacts(member.Name + "=", member.Id.Whole(), runs, member.SeenIn?.Whole());
                }
            }
        }

        /// <summary>The path from the tree's root of the file <paramref name="address"/> names in the file at <paramref name="path"/>; null of one outside the tree.</summary>
        private string? PathOf(string path, string address)
            => address.StartsWith(DartPackageFile.Scheme, StringComparison.Ordinal) ? packages.Of(path).Config?.FileOf(address, packages.IsOwn) is { } file ? _root.PathOf(file) : null
                : address.Contains(':', StringComparison.Ordinal) ? null
                : CodeGraphIds.Beside(path, Uri.UnescapeDataString(address));

        /// <summary>
        /// The function Flutter runs the tests of the file at <paramref name="path"/> through, by its id, by Flutter's own rule: that of the
        /// <c>flutter_test_config.dart</c> in its folder, else in the nearest above it up to its package's; null where there is none.
        /// </summary>
        private string? ConfigurationOf(string path)
        {
            var package = packages.Of(path).Folder;

            for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
            {
                Work.Step();
                var beside = CodeGraphIds.In(folder, DartReading.Configuration);

                if (_linked.Contains(beside))
                {
                    return ExtractOf(beside)?.Nodes.FirstOrDefault(node => node.SubKind == CodeSubKinds.Fixture)?.Id.Whole();
                }

                if (folder.Length == 0 || folder == package)
                {
                    return null;
                }
            }
        }

        private string Whole(string path) => DartResolver.Whole(tree.Root, path);
    }

    private IProcessRunner Runner => runner;

    private IFileSystem FileSystem => fileSystem;

    private OrchestrationStore Store => store;
}
