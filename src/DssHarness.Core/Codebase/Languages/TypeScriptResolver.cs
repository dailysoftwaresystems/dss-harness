using System.Runtime.InteropServices;
using System.Text.Json;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The resolver of TypeScript and JavaScript, a Vue component's among them, which the project's own Vue tools make TypeScript of
/// (<see cref="VueComponents"/>): every name of a file's code bound to what the project's own TypeScript, with the
/// configuration its own rules give the file, says it is declared as (<see cref="TypeScriptServer"/>) - and nothing by its
/// spelling. What the compiler answers nothing of is said and linked to nothing; a project that has no TypeScript, or whose
/// one cannot be asked, is lacking whole (<see cref="ExtractLack"/>).
/// </summary>
/// <param name="runner">Starts the compilers.</param>
/// <param name="fileSystem">Reads the tree and the packages.</param>
/// <param name="store">Keeps what each place was last bound from.</param>
/// <param name="system">The system the compilers run on.</param>
internal sealed class TypeScriptResolver(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) : ICodeGraphResolver
{
    /// <summary>The languages it binds, its own first.</summary>
    internal static readonly IReadOnlyList<string> Bound = [TypeScriptExtractor.Name, JavaScriptExtractor.Name, VueExtractor.Name];

    /// <summary>What begins the tag of every file it binds, a digest of what each name of it was bound to after it.</summary>
    internal const string Tag = "typescript:";

    /// <summary>What a package manager writes in a <c>node_modules</c> as it lays packages out: what tells that the declarations bound against moved.</summary>
    private static readonly string[] Installed = [".package-lock.json", Pnpms, ".pnpm/lock.yaml", ".yarn-state.yml", ".yarn-integrity"];

    /// <summary>pnpm's own record of how it laid the packages out, the lines of which that say where its store stands and when it was last swept (<see cref="Placed"/>) differ of two installs alike.</summary>
    private const string Pnpms = ".modules.yaml";

    /// <summary>What begins such a line, past its quotes.</summary>
    private static readonly string[] Placed = ["storeDir", "virtualStoreDir", "prunedAt"];

    private readonly TypeScriptCompilers _compilers = new(fileSystem, system, PlatformNames.ForArchitecture(RuntimeInformation.OSArchitecture));

    /// <summary>How the files of each place's tree import each other, as its last bind here left them.</summary>
    private readonly Dictionary<string, TypeScriptImports> _imports = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public string Language => TypeScriptExtractor.Name;

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => Bound;

    /// <summary>None: a project's packages are its own to install, from the network, which the graph never asks.</summary>
    public IResolverPreparationEntry? Preparation => null;

    /// <inheritdoc/>
    public bool ReadsEach => true;

    /// <inheritdoc/>
    public Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        var projects = new TypeScriptProjects(_compilers, root, files);
        return Task.FromResult<IReadOnlyList<ExtractLack>>([.. files
            .Where(file => TypeScriptProjects.IsCode(file))
            .GroupBy(file => projects.OfFile(file).Folder, StringComparer.Ordinal)
            .Select(files => (Project: projects.OfFolder(files.Key), Components: files.Any(VueExtractor.IsComponent)))
            .Select(one => one.Project.Found.Missing is { } missing ? one.Project.Lacks(missing)
                : one.Components && projects.VueOf(one.Project.Folder).Missing is { } vue ? one.Project.LacksVue(vue) : null)
            .OfType<ExtractLack>()
            .OrderBy(lack => lack.Project, StringComparer.Ordinal)]);
    }

    /// <inheritdoc/>
    public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var linked = tree.Linked(Languages);

        if (linked.Count == 0)
        {
            return new CodeGraphJudgement([]);
        }

        var projects = ProjectsOf(tree);
        var generated = await TypeScriptGenerated.OfAsync(fileSystem, tree, linked, cancellationToken).ConfigureAwait(false);
        var stamp = await StampAsync(tree, projects, generated, cancellationToken).ConfigureAwait(false);
        var own = KeptOf(tree.Place);
        var kept = await TakenAsync(tree, cancellationToken).ConfigureAwait(false);
        var anew = kept?.Index.Stamp != stamp || await ReloadsAsync(tree.Root, kept.Value.Index, cancellationToken).ConfigureAwait(false);
        var beside = await BesideOfAsync(tree, linked, generated, kept?.Index.Beside.Keys ?? [], cancellationToken).ConfigureAwait(false);
        var again = anew ? [] : kept!.Value.Again.Where(linked.Contains).Concat(Unlike(kept.Value.Index.Beside, beside));

        return new Judgement([.. (anew ? (IEnumerable<string>)projects.Folders : again.Select(path => projects.OfFile(path).Folder).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)).Select(folder => folder.Length == 0 ? "." : folder)], stamp, projects)
        {
            Anew = anew,
            Beside = beside,

            // One taken of the tree this one's graph was made from is this one's once a bind wrote it at its place.
            KeptOfAnother = own is null || own.Tree != (tree.Changed is null ? tree.DigestFor(Languages) : tree.SinceDigest),
        };
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var linked = request.Tree.Linked(Languages);

        if (linked.Count == 0)
        {
            return new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);
        }

        using var hold = await store.HoldGraphResolvedAsync(request.Place, cancellationToken).ConfigureAwait(false);
        var judged = (Judgement)(await request.JudgedAsync(false, cancellationToken).ConfigureAwait(false)).Judged;
        var taken = await TakenAsync(request.Tree, cancellationToken).ConfigureAwait(false);
        var kept = taken?.Index;
        var follow = judged.Anew || kept is null ? null : FollowOf(request.Tree, kept, linked);

        if (follow is not null && KeptOf(request.Place) is null)
        {
            var outer = new Dictionary<string, TypeScriptOutside>(kept!.Outside, StringComparer.Ordinal);
            Join(outer, await CrossedAsync(request.Tree, linked, request.Held, cancellationToken).ConfigureAwait(false));
            kept = kept with { Outside = outer };
        }

        if (follow is null && kept is not null && request.Tree.MadeFrom is not null && KeptOf(request.Place) is null)
        {
            request.MadeAnew("TypeScript is asked of every file, none taken from the graph this tree's was made from: "
                + (judged.Anew ? "the compiler or the packages installed for this tree are others than that one's" : "that one was bound again since"));
        }

        var beside = judged.Beside;
        var imports = ImportsOf(request, follow, linked);

        if (kept is not null)
        {
            imports.Behind(kept.Outside);
        }

        var untold = follow?.Changed.Where(path => WasLinked(follow, path) && WasOf(request, path) is null).Order(StringComparer.Ordinal).FirstOrDefault();

        if (untold is not null)
        {
            request.BoundWhole($"what '{untold}' held when it was last bound does not read, so which files saw what it declared is not told");
        }

        // A file refused before is asked again at each sync; what imports it is as it was for as long as what it is told, and refused for, is. So is one no compiler is here to bind: it is asked of by each sync
        // as every file nothing bound is, and shows the others what it did, for a compiler that came since has every file asked.
        var still = follow is null ? []
            : follow.Changed.Where(path => linked.Contains(path) && follow.Since.GetValueOrDefault(path)?.Blob is { } blob && blob == request.Tree.Entries[path].Blob
                && (kept!.Refused.ContainsKey(path) || judged.All.OfFile(path).Found.Compiler is null)).ToHashSet(StringComparer.Ordinal);
        using var files = await FilesOfAsync(request.Tree, linked, null, cancellationToken).ConfigureAwait(false);
        var reach = follow is not null && untold is null
            ? await ReachedAsync(follow.Changed.Where(path => !still.Contains(path)).ToHashSet(StringComparer.Ordinal), taken!.Value.Again.Concat(still).Concat(await MergedAsync(Unlike(kept!.Beside, beside)).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal), Unlike(kept!.Beside, beside)).ConfigureAwait(false) : null;

        // What Vue's tools made of a component holds where the files not asked are as an earlier bind left them: a configuration that moved, or the tools, has every file asked, and every component made.
        var loaded = kept is null ? [] : await LoadedOfAsync(request.Root, kept.Loaded.Keys, cancellationToken).ConfigureAwait(false);
        var making = reach is null || kept is null ? FileContentHash.OfText(string.Join('\n', loaded.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key}\0{file.Value}").Prepend(request.Tree.DigestFor(Languages)).Prepend(judged.Stamp))) : kept.Making;
        var (unmade, plugins, unwatched) = await MakeAsync(request.Tree, files, judged.All, new(PlacesOf(request.Tree), making, true), cancellationToken).ConfigureAwait(false);
        loaded = await LoadedOfAsync(request.Root, kept?.Making == making ? loaded.Keys.Union(plugins, StringComparer.Ordinal) : plugins, cancellationToken).ConfigureAwait(false);

        // One the tools make nothing of any more, which they did when it was last bound, is lacking, and what sees it is bound to no name of it.
        if (reach is not null && unmade.Keys.Where(path => request.Held(path) is { Lack: null }).ToHashSet(StringComparer.Ordinal) is { Count: > 0 } lost)
        {
            reach = await ReachedAsync(lost, new HashSet<string>(), new HashSet<string>()).ConfigureAwait(false) is { } more
                ? (reach.Value.Direct.Union(more.Direct, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal), [.. reach.Value.All.Union(more.All, StringComparer.Ordinal)]) : null;
        }

        // What was made of a component that is gone is kept for as long as it would be taken: which configuration compiled it, no tool says any more, and the older side of the change it went in is bound by it.
        if (kept?.Making != making)
        {
            VueComponents.Forget(fileSystem, request.Place, linked.Where(VueExtractor.IsComponent));
        }

        // What an earlier bind led the compiler to holds where the files not asked are as it left them.
        var led = reach is null ? null : LedOf(kept!.Outside);
        await using var servers = new Servers();
        var (bound, outside, refused) = (new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal), new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

        IReadOnlyList<(string Name, string Path)>? everywhere = null;

        if (reach is not var (direct, all))
        {
            await AskAsync(linked, null).ConfigureAwait(false);
        }
        else
        {
            // Of the files that reach a change, those are asked that it names, those whose code takes what moved of another, round by round, and those of which that is not told.
            var shown = Work.Each(all).ToDictionary(path => path, path => (follow!.Changed.Contains(path) && WasLinked(follow, path) ? WasOf(request, path) : follow.Since.ContainsKey(path) ? request.Held(path) : null)?.Shape, StringComparer.Ordinal);
            var changed = follow!.Changed.Where(path => !still.Contains(path)).ToHashSet(StringComparer.Ordinal);
            var behind = kept!.Outside.Concat(taken!.Value.Other).DistinctBy(file => file.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
            var moves = new TypeScriptMoves(
                shown.Where(file => file.Value is not null).Concat(BehindOf(behind, files)),
                shown.Where(file => file.Value is not null && request.Held(file.Key) is { } extract && !TypeScriptImports.IsModule(file.Key, extract) && TypeScriptImports.AddsToOthers(extract)).Select(file => file.Key)
                    .Concat(behind.Where(file => file.Value.Adds && files.IsHere(file.Key)).Select(file => files.PathOf(file.Key)!)).ToHashSet(StringComparer.Ordinal));
            var named = imports.NamedModules(follow!.Changed).Where(module => linked.Contains(module.Value)).ToList();

            foreach (var gone in changed.Where(path => !linked.Contains(path) && WasLinked(follow, path)))
            {
                moves.Show(gone, WasOf(request, gone)?.Shape, null);
            }

            // One git ignores that is as it was no more may give another thing by the same name, which nothing made of it says.
            foreach (var other in taken.Value.Other.Keys.Where(file => files.IsHere(file) && !files.IsLinked(files.PathOf(file)!)))
            {
                moves.Show(files.PathOf(other)!, null, null);
            }

            for (var next = all.Where(path => direct.Contains(path) || shown[path] is null || (shown[path]!.Through ?? []).Any(changed.Contains)).ToHashSet(StringComparer.Ordinal); next.Count > 0;)
            {
                await AskAsync(next, named).ConfigureAwait(false);

                // One refused as it was tells nothing new; one bound now that declares to every file does so to each.
                var told = next.Where(path => still.Contains(path) && (refused.TryGetValue(path, out var why) ? why != kept!.Refused.GetValueOrDefault(path) : bound[path].Extract.Lack is null)).ToList();

                if (told.Any(path => !TypeScriptImports.IsModule(path, bound[path].Extract)))
                {
                    await AskAsync([.. linked.Where(path => !bound.ContainsKey(path))], named).ConfigureAwait(false);
                    break;
                }

                foreach (var path in next.Where(path => !still.Contains(path) || told.Contains(path)))
                {
                    moves.Show(path, shown.GetValueOrDefault(path), bound[path].Extract.Shape);
                }

                next = [.. moves.Taking().Where(path => linked.Contains(path) && !bound.ContainsKey(path))];

                if (moves.Added)
                {
                    // What reaches a name bound to nothing until now may be of what that is now.
                    next.UnionWith(Work.Each(all).Concat(await ReachedAsync(new HashSet<string>(), imports.Unbound, new HashSet<string>()).ConfigureAwait(false) is { } unbound ? unbound.All : []).Where(path => !bound.ContainsKey(path)));
                }
            }
        }

        // One git ignores that comes, or holds otherwise, and declares to every file what another declares already adds to that one's: the files of whose code or whose declarations that one is.
        async Task<IEnumerable<string>> MergedAsync(IEnumerable<string> come)
        {
            ILookup<string, string>? known = null;
            var added = new HashSet<string>(StringComparer.Ordinal);

            foreach (var path in come.Where(path => beside.TryGetValue(path, out var says) && says.Length > 0 && says != Unread))
            {
                try
                {
                    if (await files.OutsideAsync(files.FullOf(path), cancellationToken).ConfigureAwait(false) is not { } read)
                    {
                        continue;
                    }

                    using var text = read.Text;
                    known ??= imports.Everywhere().Concat(DeclaredBy(kept!.Outside, files)).ToLookup(one => one.Name, one => one.Path, StringComparer.Ordinal);
                    added.UnionWith(TypeScriptImports.DeclaredEverywhere(read.Asked.Extract).SelectMany(name => known[name]).Where(by => by != path).Select(by => ExtractShape.At(by, string.Empty)));
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // One a build writes just now: the next sync looks again, whatever it holds then.
                    beside = new Dictionary<string, string>(beside, StringComparer.Ordinal) { [path] = Unread };
                }
            }

            return added.Count == 0 ? [] : [.. Work.Each(linked).Where(path => request.Held(path)?.Shape is { } shape && shape.Takes.Concat((shape.Rows ?? []).SelectMany(row => row.Of)).Any(added.Contains))];
        }

        // Each file git ignores of the programs asked that no sync has seen and that may declare to every file, held from now on.
        async Task<IReadOnlySet<string>> IgnoredAsync()
        {
            var come = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var path in (await servers.IgnoredAsync(cancellationToken).ConfigureAwait(false)).Where(path => !beside.ContainsKey(path)))
            {
                Work.Step();

                if (await SaysAsync(request.Tree, path, cancellationToken).ConfigureAwait(false) is { Length: > 0 } says)
                {
                    come[path] = says;
                }
            }

            beside = beside.Concat(come).ToDictionary(StringComparer.Ordinal);
            return come.Keys.ToHashSet(StringComparer.Ordinal);
        }

        // What is declared to every file is as the last bind left it where not every file is asked: one that declares so asks them all.
        async Task<IReadOnlyList<(string Name, string Path)>> EverywhereAsync()
        {
            if (led is not null)
            {
                return [.. imports.Everywhere()];
            }

            var declared = new List<(string Name, string Path)>();

            foreach (var path in linked)
            {
                if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { } file && !TypeScriptImports.IsModule(path, file.Asked.Extract))
                {
                    declared.AddRange(TypeScriptImports.DeclaredEverywhere(file.Asked.Extract).Select(name => (name, path)));
                }
            }

            return declared;
        }

        async Task AskAsync(IReadOnlyCollection<string> asked, IReadOnlyList<KeyValuePair<string, string>>? named)
        {
            var (more, found, lacking) = await BoundAsync(request.Tree, files, judged.All, unmade, asked, led, servers, named ?? [], kept is not null && led is not null && TypeScriptBinder.IsLedByPath(kept.Outside), everywhere ??= await EverywhereAsync().ConfigureAwait(false), led is null ? null : kept!.Outside, cancellationToken).ConfigureAwait(false);
            Join(outside, found);

            foreach (var (path, why) in lacking)
            {
                refused[path] = why;
            }

            foreach (var (path, file) in more)
            {
                bound[path] = file;
            }
        }

        // What git ignores and the compiler took in stands wherever it does: one never seen that may declare to every file is as one that came, and asks as that does, until none is new.
        while (await IgnoredAsync().ConfigureAwait(false) is { Count: > 0 } fresh && led is not null)
        {
            var naming = imports.NamedModules(follow!.Changed).Where(module => linked.Contains(module.Value)).ToList();
            var merged = (await MergedAsync(fresh).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
            await AskAsync([.. (await ReachedAsync(new HashSet<string>(), merged, fresh).ConfigureAwait(false) is { } more ? more.All : linked).Where(path => !bound.ContainsKey(path))], naming).ConfigureAwait(false);
        }

        // One git ignores that adds to what others declare is held whoever was found in it: each at a bind of all, and each that came or holds otherwise at a later one.
        var come = led is null ? null : Unlike(kept!.Beside, beside);

        foreach (var adding in beside.Where(file => file.Value.Length > 0 && file.Value != Unread && come?.Contains(file.Key) != false).Select(file => file.Key).ToList()
            .GroupBy(path => judged.All.OfFile(path).Found.Compiler).Where(group => group.Key is not null))
        {
            try
            {
                var binder = await BinderOfAsync(request.Tree, files, adding.Key!, led, servers, cancellationToken).ConfigureAwait(false);
                await binder.AddAsync(adding, cancellationToken).ConfigureAwait(false);
                Join(outside, binder.Outside);
            }
            catch (Exception ex) when (ex is not UntoldPathException && ToolServer.FailsAlone(ex))
            {
                // The next sync looks again.
                beside = beside.ToDictionary(file => file.Key, file => adding.Contains(file.Key) ? Unread : file.Value, StringComparer.Ordinal);
            }
        }

        // What was found through a file not asked is as it was; through one asked, as it is found now.
        foreach (var (file, held) in outside.ToList())
        {
            try
            {
                outside[file] = held with { Stand = await StandOfAsync(file, held, cancellationToken).ConfigureAwait(false) };
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Another program writes it just now, or took it away: who found it is asked again by the next sync, whatever stands there then.
                outside[file] = held with { Stand = Unread };
            }
        }

        if (led is not null)
        {
            Join(outside, StillNamed(kept!.Outside, path => linked.Contains(path) && !bound.ContainsKey(path)));
        }

        // It answers each file of the change it is told, and each there is where it is told none: one not asked, as it stands as this tree's last bind left it, with the binding it holds.
        foreach (var path in Work.Each(request.Changed ?? (IEnumerable<string>)linked).Where(path => linked.Contains(path) && !bound.ContainsKey(path)).ToList())
        {
            bound[path] = new CodeGraphBoundFile(request.Held(path)!, request.Tree.Entries[path].Settings!);
        }

        // What was read is what the tree lists: a file written as the compiler ran is bound at the next sync, with the others of this.
        if (request.Tree.ListedStillAsync is { } listed && files.Seen.Count > 0 && !await listed(files.Seen, cancellationToken).ConfigureAwait(false))
        {
            throw new IOException("a file of the tree changed while TypeScript read it");
        }

        var tree = request.Tree.DigestWith(Languages, bound);
        CodeGraphBind.Unkept("TypeScript and JavaScript", store.WriteGraphResolvedOrForget(IndexFile(request.Place), TypeScriptIndex.What, new TypeScriptIndex(TypeScriptIndex.CurrentSchema, tree, judged.Stamp, outside, refused, beside, making, loaded) { Untold = [.. servers.Untold.Concat(unwatched).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] }));
        imports.Put(tree, linked, follow?.Changed ?? new HashSet<string>(), bound);
        imports.Behind(outside);
        imports.Projects = judged.All;

        lock (_imports)
        {
            _imports[request.Place] = imports;
        }

        return bound;

        Task<(IReadOnlySet<string> Direct, IReadOnlyCollection<string> All)?> ReachedAsync(IReadOnlySet<string> changed, IReadOnlySet<string> moved, IReadOnlySet<string> come)
            => imports.ReachedAsync(linked, changed, moved, come, request.Held, (path, token) => IsConfigurationAsync(request.Root, path, token), request.BoundWhole, cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each file is compiled as the tree's configurations and packages say it now, as the last bind left them; the version's
    /// texts are shown to the compiler in place of the files', and nothing is written.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var linked = version.Side.Linked(Languages);
        var texts = version.Texts.ToDictionary(file => file.Key, file => file.Value.Read, StringComparer.Ordinal);

        if (!texts.Keys.Any(path => linked.Contains(path) || TypeScriptProjects.IsCode(path)))
        {
            return new Dictionary<string, FileExtract>(StringComparer.Ordinal);
        }

        var before = version.Tree.Linked(Languages);
        ThrowIfHidden(texts, before, linked);
        var imports = new TypeScriptImports();
        imports.Put(null, before, new HashSet<string>(), Work.Each(before).Select(path => (path, Held: (version.Was ?? version.Held)(path)))
            .Where(file => file.Held is not null).ToDictionary(file => file.path, file => new CodeGraphBoundFile(file.Held!, string.Empty), StringComparer.Ordinal));

        var asked = await imports.ReachedAsync(linked, texts.Keys.ToHashSet(StringComparer.Ordinal), new HashSet<string>(), new HashSet<string>(), version.Held, isConfiguration: null, _ => { }, cancellationToken).ConfigureAwait(false) is { } reach ? reach.All : [.. linked];
        await using var servers = new Servers();
        using var files = await FilesOfAsync(version.Side, linked, texts, cancellationToken).ConfigureAwait(false);
        var (projects, kept) = (new TypeScriptProjects(_compilers, version.Side.Root, version.Side.Entries.Keys), KeptOf(version.Tree.Place));
        var (unmade, _, _) = await MakeAsync(version.Side, files, projects, new(PlacesOf(version.Tree), kept?.Making, false), cancellationToken).ConfigureAwait(false);
        var (bound, _, _) = await BoundAsync(version.Side, files, projects, unmade, asked, kept is null ? null : LedOf(kept.Outside), servers, null, false, [], null, cancellationToken).ConfigureAwait(false);

        return bound.ToDictionary(file => file.Key, file => file.Value.Extract, StringComparer.Ordinal);
    }

    /// <summary>
    /// The compiler looks on the disk for the file a module's name finds, where one the version holds none of stands still: where that one is
    /// found by the name of another the version does hold - <c>area.ts</c>, written in place of <c>area.js</c> - what names the older is
    /// not told.
    /// </summary>
    /// <param name="texts">What the version holds of its files, null of one it holds none of.</param>
    /// <param name="now">The files of the tree as it stands.</param>
    /// <param name="linked">The files of the version.</param>
    /// <exception cref="CodeGraphLackingException">One is, with which.</exception>
    private static void ThrowIfHidden(IReadOnlyDictionary<string, string?> texts, IReadOnlySet<string> now, IReadOnlySet<string> linked)
    {
        var come = texts.Where(file => file.Value is null && now.Contains(file.Key)).Select(file => file.Key).Order(StringComparer.Ordinal).ToList();

        if (come.Count == 0)
        {
            return;
        }

        var held = Work.Each(linked).ToLookup(TypeScriptImports.ModuleOf, StringComparer.Ordinal);

        foreach (var path in come)
        {
            if (held[TypeScriptImports.ModuleOf(path)].Order(StringComparer.Ordinal).FirstOrDefault() is { } hidden)
            {
                throw new CodeGraphLackingException($"what named '{hidden}' before the change is not told: '{path}' stands now where a module's name found it, and TypeScript finds that one");
            }
        }
    }

    /// <summary>
    /// How what a module's name found or looked for stands at <paramref name="file"/>, by which another of it is told: of one led to its source, that it is there and what the maps beside it
    /// name; of one that leads to none, all it and they hold; of one not found, what now stands where the compiler looked; and of one found, which others its name may find before it. A name of no
    /// path is as it was.
    /// </summary>
    private async Task<string> StandOfAsync(string file, TypeScriptOutside held, CancellationToken cancellationToken)
    {
        var said = new System.Text.StringBuilder();

        foreach (var part in !Path.IsPathFullyQualified(file) ? [] : held.Unfound ? TypeScriptSources.TriedOf(file) : TypeScriptSources.MapsOf(file).Prepend(file))
        {
            Work.Step();

            if (!fileSystem.IsFileOrRaise(part))
            {
                said.Append('\n');
            }
            else if (held.Source is null && !held.Unfound)
            {
                said.Append((await FileContentHash.OfAsync(fileSystem, part, cancellationToken).ConfigureAwait(false)).Content).Append('\n');
            }
            else if (held.Unfound || part == file)
            {
                said.Append("there\n");
            }
            else
            {
                using var map = new StreamReader(fileSystem.OpenRead(part));
                said.Append(TypeScriptSources.Mapped(await map.ReadToEndAsync(cancellationToken).ConfigureAwait(false))).Append(" mapped\n");
            }
        }

        foreach (var other in !Path.IsPathFullyQualified(file) || held.Unfound ? [] : TypeScriptSources.TriedOf(file))
        {
            Work.Step();
            said.Append(fileSystem.IsFileOrRaise(other) ? "there\n" : "\n");
        }

        return FileContentHash.OfText(said.ToString());
    }

    /// <summary>
    /// Each file of code that stands beside one of <paramref name="linked"/> or of <paramref name="known"/>, or where a configuration says generated ones do, and is none of the graph's, by its path from the
    /// root: one git ignores. One its name never finds, as a build's beside its source, is left out. With each, the digest of what it holds where it may declare to every file, and nothing where it is a
    /// module that declares in no other's name. A look at each such folder, and at each such file.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> BesideOfAsync(CodeGraphTree tree, IReadOnlySet<string> linked, TypeScriptGenerated generated, IEnumerable<string> known, CancellationToken cancellationToken)
    {
        var beside = new Dictionary<string, string>(StringComparer.Ordinal);
        var found = Work.Each(linked).Concat(known).Select(TypeScriptProjects.FolderOf).Distinct(StringComparer.Ordinal).SelectMany(folder => In(folder, recursive: false))
            .Concat(generated.Folders.SelectMany(folder => In(folder, recursive: true)))
            .Concat(generated.Files.Where(path => fileSystem.IsFileOrRaise(FullOf(tree, path))));

        foreach (var path in found.Where(path => TypeScriptProjects.IsScript(path) && !TypeScriptGenerated.IsPackaged(path) && !tree.Entries.ContainsKey(path) && !TypeScriptSources.IsHidden(path, tree.Entries.ContainsKey))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            Work.Step();
            beside[path] = await SaysAsync(tree, path, cancellationToken).ConfigureAwait(false);
        }

        return beside;

        IEnumerable<string> In(string folder, bool recursive)
            => FullOf(tree, folder) is var full && fileSystem.IsDirectoryOrRaise(full)
                ? fileSystem.EnumerateFiles(full, recursive).Select(file => CodeGraphIds.In(folder, PathContainment.Forward(Path.GetRelativePath(full, file)))) : [];
    }

    private static string FullOf(CodeGraphTree tree, string path) => Path.Combine(tree.Root, path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The digest of what the file at <paramref name="path"/>, one git ignores, holds where it may declare to every file, and nothing where it is a module that declares in no other's name.</summary>
    private async Task<string> SaysAsync(CodeGraphTree tree, string path, CancellationToken cancellationToken)
    {
        try
        {
            using var read = new StreamReader(fileSystem.OpenRead(FullOf(tree, path)));
            var text = await read.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            return TypeScriptSources.SpeaksToAll(text) ? FileContentHash.OfText(text) : string.Empty;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // One a build writes just now, or took away: it may declare to every file, and holds another thing than it did.
            return Unread;
        }
    }

    /// <summary>What stands for what a file that could not be read holds: none of any other's.</summary>
    private static readonly string Unread = FileContentHash.OfText("not read");

    /// <summary>Each file one of the two holds and the other does not, or holds otherwise.</summary>
    private static HashSet<string> Unlike(IReadOnlyDictionary<string, string> was, IReadOnlyDictionary<string, string> now)
        => was.Except(now).Concat(now.Except(was)).Select(file => file.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Has <paramref name="again"/> hold each file of the tree that names one of <paramref name="by"/>, or is one, through whichever of <paramref name="outside"/> name one another: a step each name.</summary>
    private static void Name(HashSet<string> again, IReadOnlyDictionary<string, TypeScriptOutside> outside, IEnumerable<string> by)
    {
        var open = new Stack<string>(by);

        while (open.TryPop(out var one))
        {
            Work.Step();

            if (!again.Add(one) || !outside.TryGetValue(one, out var held))
            {
                continue;
            }

            foreach (var from in held.By.Keys)
            {
                open.Push(from);
            }
        }
    }

    /// <summary>Those of <paramref name="outside"/> a file that <paramref name="stays"/> names, or that adds to what others declare, or one of them such a file comes to, each by those alone: a step each name.</summary>
    private static Dictionary<string, TypeScriptOutside> StillNamed(IReadOnlyDictionary<string, TypeScriptOutside> outside, Func<string, bool> stays)
    {
        var behind = outside.SelectMany(file => file.Value.By.Keys.Where(outside.ContainsKey).Select(from => (From: from, file.Key))).ToLookup(one => one.From, one => one.Key, StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(outside.Where(file => file.Value.Adds || file.Value.By.Keys.Any(stays)).Select(file => file.Key));

        while (open.TryPop(out var file))
        {
            Work.Step();

            if (named.Add(file))
            {
                foreach (var next in behind[file])
                {
                    open.Push(next);
                }
            }
        }

        return named.ToDictionary(file => file, file => outside[file] with { By = outside[file].By.Where(from => named.Contains(from.Key) || stays(from.Key)).ToDictionary(StringComparer.Ordinal) }, StringComparer.Ordinal);
    }

    /// <summary>The files of the tree <paramref name="file"/>, one of <paramref name="outside"/>, comes to, by its own modules' names or through others of these: a step each of them, and each that names it.</summary>
    private static HashSet<string> ComeTo(IReadOnlyDictionary<string, TypeScriptOutside> outside, string file)
    {
        var behind = outside.SelectMany(one => one.Value.By.Keys.Where(outside.ContainsKey).Select(from => (From: from, one.Key))).ToLookup(one => one.From, one => one.Key, StringComparer.Ordinal);
        var (met, open, come) = (new HashSet<string>(StringComparer.Ordinal) { file }, new Stack<string>([file]), new HashSet<string>(StringComparer.Ordinal));

        while (open.TryPop(out var one))
        {
            Work.Step();
            come.UnionWith(outside[one].Names ?? []);

            foreach (var next in behind[one].Where(met.Add))
            {
                open.Push(next);
            }
        }

        return come;
    }

    /// <summary>Whether the bind <paramref name="follow"/> follows bound the file at <paramref name="path"/>: a document or a file of another language it did not.</summary>
    private bool WasLinked(Follow follow, string path) => follow.Since.GetValueOrDefault(path) is { } entry && CodeGraphTree.LinkedBy(entry) is { } language && Languages.Contains(language);

    /// <summary>What a changed file held when it was last bound; null where that does not read.</summary>
    private static FileExtract? WasOf(CodeGraphResolveRequest request, string path) => request.Tree.Before is { } before ? before.Extract(path) : request.Held(path);

    /// <summary>
    /// Each file of the tree among <paramref name="outside"/>, which the graph does not link, as one that shows nothing that is told and takes all of each file it names, of the tree and of these: what moves
    /// behind it goes on to whoever takes it. A step each and each it names.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, ExtractShape?>> BehindOf(IReadOnlyDictionary<string, TypeScriptOutside> outside, TypeScriptFiles files)
    {
        var paths = outside.Keys.Where(files.IsHere).ToDictionary(file => file, file => files.PathOf(file)!, StringComparer.Ordinal);
        var names = outside.SelectMany(file => file.Value.By.Keys.Where(paths.ContainsKey).Select(by => (By: by, File: file.Key))).Where(one => paths.ContainsKey(one.File)).ToLookup(one => one.By, one => paths[one.File], StringComparer.Ordinal);

        return paths.Where(file => !files.IsLinked(file.Value)).GroupBy(file => file.Value, file => file.Key, StringComparer.Ordinal).Select(file => new KeyValuePair<string, ExtractShape?>(file.Key,
            new ExtractShape(null, [.. file.SelectMany(written => (outside[written].Names ?? []).Concat(names[written])).Distinct(StringComparer.Ordinal).Select(path => ExtractShape.At(path, string.Empty))])));
    }

    /// <summary>Those of <paramref name="outside"/> a file <paramref name="own"/> tells names, or that one of those does in turn: what a compiler's own files come to, and none another project's do. A step each and each that names it.</summary>
    private static Dictionary<string, TypeScriptOutside> SeenBy(IReadOnlyDictionary<string, TypeScriptOutside> outside, Func<string, bool> own)
    {
        var named = outside.SelectMany(file => file.Value.By.Keys.Where(outside.ContainsKey).Select(by => (By: by, File: file.Key))).ToLookup(one => one.By, one => one.File, StringComparer.Ordinal);
        var open = new Queue<string>(outside.Where(file => file.Value.By.Keys.Any(by => !outside.ContainsKey(by) && own(by))).Select(file => file.Key));
        var seen = new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal);

        while (open.TryDequeue(out var file))
        {
            Work.Step();

            if (seen.TryAdd(file, outside[file]))
            {
                foreach (var next in named[file])
                {
                    open.Enqueue(next);
                }
            }
        }

        return seen;
    }

    /// <summary>Each name a file of the tree among <paramref name="outside"/> declares to every file, with that file's path.</summary>
    private static IEnumerable<(string Name, string Path)> DeclaredBy(IReadOnlyDictionary<string, TypeScriptOutside> outside, TypeScriptFiles files)
        => outside.Where(file => file.Value.Declares is not null && files.IsHere(file.Key)).SelectMany(file => file.Value.Declares!.Select(name => (name, files.PathOf(file.Key)!)));

    /// <summary>Each file led to a source among <paramref name="outside"/>, with it.</summary>
    private static Dictionary<string, string> LedOf(IEnumerable<KeyValuePair<string, TypeScriptOutside>> outside)
        => outside.Where(file => file.Value.Source is not null).DistinctBy(file => file.Key, StringComparer.Ordinal).ToDictionary(file => file.Key, file => file.Value.Source!, StringComparer.Ordinal);

    /// <summary>Has <paramref name="outside"/> hold <paramref name="more"/> too, one both hold named by those of each.</summary>
    private static void Join(Dictionary<string, TypeScriptOutside> outside, IEnumerable<KeyValuePair<string, TypeScriptOutside>> more)
    {
        foreach (var (file, held) in more)
        {
            Work.Step();
            outside[file] = !outside.TryGetValue(file, out var there) ? held : there with { By = there.By.Concat(held.By).GroupBy(from => from.Key).ToDictionary(from => from.Key, from => from.All(one => one.Value), StringComparer.Ordinal) };
        }
    }

    /// <summary>The manifest of each package in <paramref name="modules"/>, a scope's among them.</summary>
    private IEnumerable<string> ManifestsIn(string modules)
        => fileSystem.EnumerateDirectories(modules)
            .SelectMany(folder => Path.GetFileName(folder).StartsWith('@') ? fileSystem.EnumerateDirectories(folder) : [folder])
            .Select(folder => Path.Combine(folder, "package.json")).Where(fileSystem.IsFileOrRaise).Order(StringComparer.Ordinal);

    /// <summary>What a bind follows an earlier one by.</summary>
    /// <param name="Changed">Each path that is not as that bind left it, those a failure left unbound among them.</param>
    /// <param name="Since">The entries that bind left.</param>
    private sealed record Follow(IReadOnlySet<string> Changed, IReadOnlyDictionary<string, CodeGraphFileEntry> Since);

    /// <summary>
    /// How <paramref name="tree"/> follows the bind <paramref name="kept"/> is of, by the change it is told where that is since that bind; else - in another process than that bind's, which tells none, or
    /// tells a view's since the main checkout - by a look at each file as the graph held it when it was last bound (<see cref="CodeGraphTree.Before"/>). Null where neither is of that bind's tree.
    /// </summary>
    private Follow? FollowOf(CodeGraphTree tree, TypeScriptIndex kept, IReadOnlySet<string> linked)
    {
        if (tree is { Changed: { } changed, Since: { } since } && kept.Tree == tree.SinceDigest)
        {
            return new(changed, since);
        }

        var before = kept.Tree == tree.DigestFor(Languages) ? tree.Entries : tree.Before?.Entries is { } was && kept.Tree == CodeGraphLinkedFiles.Of(was).DigestFor(Languages) ? was : null;

        // A file the graph holds with no binding of this resolver's was read since.
        return before is null ? null : new(
            Work.Each(tree.Entries).Where(file => before.GetValueOrDefault(file.Key) is not { } was || was.Blob != file.Value.Blob || was.State != file.Value.State || was.Language != file.Value.Language
                    || (linked.Contains(file.Key) && file.Value.Settings?.StartsWith(Tag, StringComparison.Ordinal) != true)).Select(file => file.Key)
                .Concat(Work.Each(before.Keys).Where(path => !tree.Entries.ContainsKey(path)))
                .ToHashSet(StringComparer.Ordinal), before);
    }

    /// <summary>
    /// What the last bind of <paramref name="tree"/> kept, with each file whose modules' names may find others now than then, as what they found is none the graph reads and stands otherwise,
    /// and each that asks again what no tool told that bind (<see cref="TypeScriptIndex.Untold"/>).
    /// Where none did, what the last bind of the tree its graph was made from kept (<see cref="CodeGraphTree.MadeFrom"/>), told by this one's own places: what a name found in that checkout is
    /// found here at the same path of this tree, but where a package's name leads to that checkout from here too. Null where neither kept any.
    /// </summary>
    private async Task<(TypeScriptIndex Index, IReadOnlySet<string> Again, IReadOnlyDictionary<string, TypeScriptOutside> Other)?> TakenAsync(CodeGraphTree tree, CancellationToken cancellationToken)
    {
        var again = new HashSet<string>(StringComparer.Ordinal);
        var other = new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal);

        if (KeptOf(tree.Place) is { } own)
        {
            again.UnionWith(own.Untold);
            var standing = new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal);

            foreach (var (file, held) in own.Outside)
            {
                if (await StandOfAsync(file, held, cancellationToken).ConfigureAwait(false) == held.Stand)
                {
                    standing[file] = held;
                }
                else
                {
                    other[file] = held;
                    again.UnionWith(held.Adds ? ComeTo(own.Outside, file) : []);
                    Name(again, own.Outside, held.By.Keys);
                }
            }

            return (own with { Outside = standing }, again, other);
        }

        if (tree.MadeFrom is not { } from)
        {
            return null;
        }

        TypeScriptIndex? theirs;

        using (await store.HoldGraphResolvedAsync(from.Place, cancellationToken).ConfigureAwait(false))
        {
            theirs = KeptOf(from.Place);
        }

        if (theirs is null)
        {
            return null;
        }

        again.UnionWith(theirs.Untold);
        var checkouts = await CodeGraphCheckouts.OfAsync(fileSystem, tree.Root, cancellationToken).ConfigureAwait(false);
        var elsewhere = new TypeScriptElsewhere(this, tree, checkouts);
        var outside = new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal);

        foreach (var (file, held) in theirs.Outside)
        {
            Work.Step();

            // A name a package gives its own files by is found by what that says, which nothing kept tells.
            if (!Path.IsPathFullyQualified(file))
            {
                Name(again, theirs.Outside, held.By.Keys);
                continue;
            }

            var here = checkouts.Of(file) is { Here: false } there ? (there.Path, there.Checkout) : ((string Path, string Checkout)?)null;
            var at = here is { } counterpart ? TypeScriptElsewhere.At(tree.Root, counterpart.Path) : file;

            if (await StandOfAsync(at, held, cancellationToken).ConfigureAwait(false) == held.Stand)
            {
                outside[at] = held with { By = Here(held.By) };
            }

            // One not here is found there still by a package's name that leads there from here too.
            var led = here is not { } one || held.Unfound ? [] : held.By.Where(importer => importer.Value && elsewhere.Of(one.Path, theirs.Outside.ContainsKey(importer.Key) ? string.Empty : importer.Key) == one.Checkout).ToDictionary(StringComparer.Ordinal);

            // As it stands now, not as that checkout's last bind found it.
            if (led.Count > 0 && await StandOfAsync(file, held, cancellationToken).ConfigureAwait(false) != held.Stand)
            {
                Name(again, theirs.Outside, led.Keys);
                led = [];
            }

            if (led.Count > 0 && (outside.ContainsKey(at) || !fileSystem.IsFileOrRaise(at)))
            {
                outside[file] = held with { By = Here(led) };
            }

            // One that a package's name still leads to there is as it was, whatever stands here.
            if (!outside.ContainsKey(at) && !outside.ContainsKey(file))
            {
                other[at] = held with { By = Here(held.By) };
                again.UnionWith(held.Adds ? ComeTo(theirs.Outside, file) : []);
            }

            Name(again, theirs.Outside, outside.ContainsKey(at) ? [] : held.By.Keys.Where(importer => !outside.ContainsKey(file) || !led.ContainsKey(importer)));
        }

        return (theirs with { Outside = outside }, again, other);

        // One of them that names another is known here by where it stands here, and by where it stood, whichever of the two is found.
        Dictionary<string, bool> Here(IEnumerable<KeyValuePair<string, bool>> by)
            => by.SelectMany(from => theirs.Outside.ContainsKey(from.Key) && checkouts.Of(from.Key) is { Here: false } there
                    ? [from, KeyValuePair.Create(TypeScriptElsewhere.At(tree.Root, there.Path), from.Value)] : new[] { from })
                .DistinctBy(from => from.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// Each file of another package of <paramref name="tree"/> a file of it imports, as it stands in the checkout the packages above the tree link that package from: what the compiler finds from here,
    /// led to the tree's own, whether the bind that imports it found it there or in the tree. A step each import of a file of another package.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, TypeScriptOutside>> CrossedAsync(CodeGraphTree tree, IReadOnlySet<string> linked, Func<string, FileExtract?> held, CancellationToken cancellationToken)
    {
        var checkouts = await CodeGraphCheckouts.OfAsync(fileSystem, tree.Root, cancellationToken).ConfigureAwait(false);
        var elsewhere = new TypeScriptElsewhere(this, tree, checkouts);
        var crossed = new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal);

        foreach (var path in checkouts.Others.Count == 0 ? [] : Work.Each(linked))
        {
            foreach (var import in (held(path)?.Imports ?? []).Where(import => import.Form == CodeImportForms.Relative))
            {
                Work.Step();
                var target = CodeGraphIds.Clean(CodeGraphIds.In(TypeScriptProjects.FolderOf(path), import.Target));

                if (linked.Contains(target) && elsewhere.Of(target, path) is { } checkout)
                {
                    Join(crossed, [KeyValuePair.Create(TypeScriptElsewhere.At(checkout, target), new TypeScriptOutside(string.Empty, new Dictionary<string, bool>(StringComparer.Ordinal) { [path] = true }) { Source = target })]);
                }
            }
        }

        foreach (var (file, outside) in crossed.ToList())
        {
            crossed[file] = outside with { Stand = await StandOfAsync(file, outside, cancellationToken).ConfigureAwait(false) };
        }

        return crossed;
    }

    /// <summary>Where the packages of a tree are found from it.</summary>
    private sealed class TypeScriptElsewhere(TypeScriptResolver resolver, CodeGraphTree tree, CodeGraphCheckouts checkouts)
    {
        private readonly HashSet<string> _packages = Work.Each(tree.Entries.Keys).Where(path => CodeGraphIds.FileName(path) == "package.json").Select(TypeScriptProjects.FolderOf).ToHashSet(StringComparer.Ordinal);
        private readonly Dictionary<string, (string? Name, string? Checkout)> _above = new(StringComparer.Ordinal);

        /// <summary>The file at <paramref name="path"/> of <paramref name="checkout"/>, as the compiler writes it.</summary>
        public static string At(string checkout, string path) => PathContainment.Forward(Path.Combine(checkout, path.Replace('/', Path.DirectorySeparatorChar)));

        /// <summary>The checkout around the tree the package of <paramref name="target"/> is found in from <paramref name="from"/>, a file of another; null where it is found in none of them.</summary>
        public string? Of(string target, string from)
        {
            if (PackageOf(target) is not { } package || package == PackageOf(from))
            {
                return null;
            }

            if (!_above.TryGetValue(package, out var held))
            {
                var name = resolver.NameOf(Full(package, "package.json"));
                _above[package] = held = (name, name is null ? null : resolver._compilers.Above(tree.Root).Select(folder => Named(folder, name)).Where(resolver.IsFolder)
                    .Select(checkouts.Linked).FirstOrDefault(stand => stand is { Here: false } there && there.Path == package)?.Checkout);
            }

            // One the tree has an install of its own of is found there first.
            return held.Checkout is not null && !TypeScriptProjects.UpFrom(TypeScriptProjects.FolderOf(from)).Any(folder => resolver.IsFolder(Named(Full(folder), held.Name!))) ? held.Checkout : null;
        }

        private string? PackageOf(string path) => TypeScriptProjects.UpFrom(TypeScriptProjects.FolderOf(path)).FirstOrDefault(_packages.Contains);

        private string Full(params string[] path) => Path.Combine([tree.Root, .. path.SelectMany(part => part.Split('/', StringSplitOptions.RemoveEmptyEntries))]);

        private static string Named(string folder, string name) => Path.Combine([folder, "node_modules", .. name.Split('/')]);
    }

    private bool IsFolder(string path) => fileSystem.IsDirectoryOrRaise(path);

    /// <summary>The name the manifest at <paramref name="manifest"/> gives its package; null where it gives none, or none a folder is named by.</summary>
    private string? NameOf(string manifest)
    {
        try
        {
            using var read = fileSystem.OpenRead(manifest);
            using var text = new StreamReader(read);
            return JsonDepth.ParseDocument(text.ReadToEnd()).RootElement is { ValueKind: JsonValueKind.Object } held && held.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                && name.GetString() is { Length: > 0 } named && !named.Split('/').Any(part => part is "" or "." or "..") ? named : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private TypeScriptIndex? KeptOf(string place) => store.ReadGraphResolved<TypeScriptIndex>(IndexFile(place), TypeScriptIndex.What);

    private async Task<TypeScriptFiles> FilesOfAsync(CodeGraphTree tree, IReadOnlySet<string> linked, IReadOnlyDictionary<string, string?>? texts, CancellationToken cancellationToken)
        => new(fileSystem, tree, linked, await CodeGraphCheckouts.OfAsync(fileSystem, tree.Root, cancellationToken).ConfigureAwait(false), texts);

    /// <summary>The compilers a bind asks, each started once, however many rounds ask it; one that failed answers none.</summary>
    private sealed class Servers : IAsyncDisposable
    {
        private readonly Dictionary<TypeScriptCompiler, (TypeScriptServer Server, TypeScriptBinder Binder)> _held = [];
        private readonly Dictionary<TypeScriptCompiler, string> _failed = [];
        private readonly HashSet<TypeScriptCompiler> _answered = [];
        private readonly HashSet<string> _saidOfListed = new(StringComparer.Ordinal);

        /// <summary>A file of each program whose ignored files its compiler did not tell, though it told what files of it are bound to: asked of again, it has them told.</summary>
        public HashSet<string> Untold { get; } = new(StringComparer.Ordinal);

        /// <summary>Says that <paramref name="compiler"/> answered all it was asked of a round's files.</summary>
        public void Answered(TypeScriptCompiler compiler) => _answered.Add(compiler);

        /// <summary>The binder that asks <paramref name="compiler"/>, made by <paramref name="make"/> of the server <paramref name="start"/> starts where there is none yet.</summary>
        /// <exception cref="ToolServerException">It does not start, or failed before.</exception>
        public async Task<TypeScriptBinder> OfAsync(TypeScriptCompiler compiler, Func<Task<TypeScriptServer>> start, Func<TypeScriptServer, TypeScriptBinder> make)
        {
            if (_failed.TryGetValue(compiler, out var why))
            {
                throw new ToolServerException(why);
            }

            if (!_held.TryGetValue(compiler, out var held))
            {
                var server = await start().ConfigureAwait(false);
                _held[compiler] = held = (server, make(server));
            }

            return held.Binder;
        }

        /// <summary>The files git ignores that each compiler asked took in (<see cref="TypeScriptBinder.IgnoredAsync"/>); none of one that failed.</summary>
        public async Task<IReadOnlySet<string>> IgnoredAsync(CancellationToken cancellationToken)
        {
            var ignored = new HashSet<string>(StringComparer.Ordinal);

            foreach (var (compiler, held) in _held.ToList())
            {
                // One that failed at a later round's files tells nothing of those before.
                if (_failed.ContainsKey(compiler))
                {
                    Untold.UnionWith(_answered.Contains(compiler) ? held.Binder.Programs.Select(program => program.Path) : []);
                    continue;
                }

                try
                {
                    ignored.UnionWith(await held.Binder.IgnoredAsync(cancellationToken).ConfigureAwait(false));

                    foreach (var (configuration, (path, why)) in held.Binder.Unlisted.Where(one => Untold.Add(one.Value.Path)))
                    {
                        CodeGraphBind.Current?.Say($"TypeScript {compiler.Version} did not list the files '{configuration}' compiles, so which of them git ignores is not known, and the next sync asks again: {CodeGraphBind.OnOneLine(why)}");
                    }

                    foreach (var (configuration, said) in held.Binder.SaidOfListed.Where(one => _saidOfListed.Add(one.Key)))
                    {
                        CodeGraphBind.Current?.Say($"TypeScript {compiler.Version} found an error in what '{configuration}' compiles, and listed its files all the same: {CodeGraphBind.OnOneLine(said)}");
                    }
                }
                catch (Exception ex) when (ex is not UntoldPathException && ToolServer.FailsAlone(ex))
                {
                    Untold.UnionWith(held.Binder.Programs.Select(program => program.Path));
                    Fail(compiler, HarnessException.CauseOf(ex), "which files git ignores it compiles, and a file of each of its programs is asked of again by the next sync");
                }
            }

            return ignored;
        }

        /// <summary>Has <paramref name="compiler"/> asked no more, for <paramref name="why"/>, saying what it was asked and what comes of it: of the files of a round, unless <paramref name="asked"/> says.</summary>
        public void Fail(TypeScriptCompiler compiler, string why, string? asked = null)
        {
            if (_failed.TryAdd(compiler, why))
            {
                CodeGraphBind.Current?.Say($"TypeScript {compiler.Version} failed as it was asked{(asked is null ? ", and each file it had not answered is bound to nothing until the next sync asks again" : $" {asked}")}: {CodeGraphBind.OnOneLine(why)}");
            }
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            foreach (var (server, _) in _held.Values)
            {
                await server.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Has the components of <paramref name="tree"/> made by the Vue tools of the project each is of, those made before taken as they were; answers why nothing is made of one, by its path, the files of the repository's the tools loaded, and each component made of which that is not told.</summary>
    private async Task<(IReadOnlyDictionary<string, string> Unmade, IReadOnlyCollection<string> Loaded, IReadOnlyCollection<string> Unwatched)> MakeAsync(CodeGraphTree tree, TypeScriptFiles files, TypeScriptProjects projects, VueKeeping kept, CancellationToken cancellationToken)
    {
        var unmade = new Dictionary<string, string>(StringComparer.Ordinal);
        var loaded = new HashSet<string>(StringComparer.Ordinal);
        var unwatched = new List<string>();

        // A project with no compiler is lacking for that.
        foreach (var group in tree.Linked([VueExtractor.Name]).Where(path => projects.OfFile(path).Found.Compiler is not null).GroupBy(path => projects.VueOf(projects.OfFile(path).Folder)))
        {
            IReadOnlyDictionary<string, string> refused;
            var components = new VueComponents(runner, store, files, tree.Entries);

            try
            {
                (refused, var plugins) = group.Key.Tools is { } tools
                    ? await components.MakeAsync(tools, [.. group], kept, cancellationToken).ConfigureAwait(false)
                    : (group.ToDictionary(path => path, _ => group.Key.Missing!, StringComparer.Ordinal), []);
                loaded.UnionWith(plugins);
            }
            catch (Exception ex) when (ex is not UntoldPathException && ToolServer.FailsAlone(ex))
            {
                unwatched.AddRange(components.Made);
                refused = group.Where(path => files.ComponentAt(path) is null).ToDictionary(path => path, _ => $"Vue's tools {group.Key.Tools!.Version} could not be asked: {HarnessException.CauseOf(ex).TrimEnd('.')}", StringComparer.Ordinal);
                CodeGraphBind.Current?.Say($"Vue's tools {group.Key.Tools!.Version} failed as they were asked, and {(refused.Count > 0 ? "each component they had not made is bound to nothing until the next sync asks again" : "which of the project's own files they read is not known, so each component they made is made again by the next sync")}: {CodeGraphBind.OnOneLine(HarnessException.CauseOf(ex))}");
            }

            foreach (var (path, why) in refused)
            {
                unmade[path] = why;
            }
        }

        return (unmade, loaded, unwatched);
    }

    /// <summary>Where what was made of the components of <paramref name="tree"/> is read from: its own place first, then that of the graph its own was made from.</summary>
    private static IReadOnlyList<string> PlacesOf(CodeGraphTree tree) => [tree.Place, .. tree.MadeFrom is { } from ? [from.Place] : Array.Empty<string>()];

    /// <summary>Each of <paramref name="paths"/> that stands in the tree at <paramref name="root"/>, with the digest of what it holds.</summary>
    private async Task<Dictionary<string, string>> LoadedOfAsync(string root, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var loaded = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            Work.Step();
            var full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));

            if (fileSystem.IsFileOrRaise(full))
            {
                loaded[path] = (await FileContentHash.OfAsync(fileSystem, full, cancellationToken).ConfigureAwait(false)).Content;
            }
        }

        return loaded;
    }

    /// <summary>The binder that asks <paramref name="compiler"/> of the files of <paramref name="tree"/>, one a bind.</summary>
    private async Task<TypeScriptBinder> BinderOfAsync(CodeGraphTree tree, TypeScriptFiles files, TypeScriptCompiler compiler, IReadOnlyDictionary<string, string>? led, Servers servers, CancellationToken cancellationToken)
    {
        var environment = ResolverChildren.NodeEnvironment(null);
        return await servers.OfAsync(compiler, () => TypeScriptServer.StartAsync(runner, fileSystem, compiler, tree.Root, environment, Warn, cancellationToken), server => new TypeScriptBinder(server, files, tree.Entries, led)).ConfigureAwait(false);
    }

    /// <summary>Whether a file Vue's tools loaded for the bind <paramref name="kept"/> is of - a plugin of the project's own - holds other than it did, or is there no more: what they make of any component may be another.</summary>
    private async Task<bool> ReloadsAsync(string root, TypeScriptIndex kept, CancellationToken cancellationToken)
        => await LoadedOfAsync(root, kept.Loaded.Keys, cancellationToken).ConfigureAwait(false) is var now && (now.Count != kept.Loaded.Count || now.Except(kept.Loaded).Any());

    /// <summary>
    /// Each of <paramref name="asked"/>, files of <paramref name="tree"/>, bound by its project's compiler - each compiler started once - or lacking
    /// whole, with why; what the modules' names of those files found that the graph does not link there, and what found nothing (<see cref="TypeScriptBinder.Outside"/>); and each file
    /// lacking for what it alone names, where its project's others are bound, with the digest of what it is told and why it is refused.
    /// </summary>
    private async Task<(Dictionary<string, CodeGraphBoundFile> Bound, Dictionary<string, TypeScriptOutside> Outside, Dictionary<string, string> Refused)> BoundAsync(
        CodeGraphTree tree, TypeScriptFiles files, TypeScriptProjects projects, IReadOnlyDictionary<string, string> unmade, IReadOnlyCollection<string> asked, IReadOnlyDictionary<string, string>? led, Servers servers, IReadOnlyList<KeyValuePair<string, string>>? named, bool ledByPath, IEnumerable<(string Name, string Path)> everywhere, IReadOnlyDictionary<string, TypeScriptOutside>? before, CancellationToken cancellationToken)
    {
        var outside = new Dictionary<string, TypeScriptOutside>(StringComparer.Ordinal);
        var refusals = new Dictionary<string, string>(StringComparer.Ordinal);
        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        // A component nothing was made of is lacking for that, and asked of no compiler.
        foreach (var path in asked.Where(unmade.ContainsKey))
        {
            refusals[path] = FileContentHash.OfText(unmade[path]);
            await LackingAsync(path, projects.OfFile(path).LacksVue(unmade[path])).ConfigureAwait(false);
        }

        foreach (var group in asked.Where(path => !unmade.ContainsKey(path)).Order(StringComparer.Ordinal).Select(path => (Path: path, Project: projects.OfFile(path))).GroupBy(file => file.Project.Found.Compiler))
        {
            if (group.Key is not { } compiler)
            {
                foreach (var (path, project) in group)
                {
                    await LackingAsync(path, project.Lacks(project.Found.Missing!)).ConfigureAwait(false);
                }

                continue;
            }

            try
            {
                var binder = await BinderOfAsync(tree, files, compiler, led, servers, cancellationToken).ConfigureAwait(false);
                var answers = await binder.BindAsync([.. group.Select(file => file.Path)], cancellationToken).ConfigureAwait(false);

                // What each shows the others is asked where a later bind follows this one by it: a side of a comparison is followed by none.
                var shapes = named is null ? null : await binder.ShapesAsync([.. answers.Where(answer => answer.Value.Lacks || (answer.Value.Extract is { Lack: null } bound && !bound.Dynamic.Any(mark => mark.Kind == CodeGraphResolverMarks.Unbound))).Select(answer => answer.Key)], named, ledByPath, everywhere.Concat(DeclaredBy(binder.Outside, files)).Concat(before is null ? [] : DeclaredBy(SeenBy(before, path => compiler.Equals(projects.OfFile(path).Found.Compiler)), files)).Distinct().ToLookup(one => one.Name, one => ExtractShape.At(one.Path, string.Empty), StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
                var untold = new Dictionary<string, string>(StringComparer.Ordinal);

                servers.Answered(compiler);
                Join(outside, binder.Outside);

                foreach (var (path, answer) in answers)
                {
                    if (answer.Extract is { } extract)
                    {
                        Put(path, extract with { Shape = shapes?.GetValueOrDefault(path) is { } shape ? Seeing(path, shape, extract) : null });
                    }
                    else if (answer.Lacks)
                    {
                        refusals[path] = binder.ToldOf(path);
                        await LackingAsync(path, projects.OfFile(path).Lacks(answer.Why!), binder.ImportsOf(path)).ConfigureAwait(false);

                        // Refused, it shows nothing that is told, and is kept with what it takes: where that moves, whoever takes of it is asked.
                        if (shapes?.GetValueOrDefault(path) is { } taking && bound.TryGetValue(path, out var lacking))
                        {
                            bound[path] = lacking with { Extract = lacking.Extract with { Shape = taking with { Rows = null, Stars = null } } };
                        }
                    }
                    else if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { } file && file.Asked.Extract.Nodes.Any(node => node.Test))
                    {
                        untold.TryAdd(projects.OfFile(path).Folder, answer.Why!);
                    }
                }

                // What a file no configuration compiles names is not known. Only another such file reaches one, for whatever a compiled file
                // imports is compiled with it: so a project's tests are told by the change but where one of them is such a file, and then all run.
                foreach (var (path, why) in answers.Where(answer => answer.Value is { Extract: null, Lacks: false }).Select(answer => (answer.Key, answer.Value.Why!)))
                {
                    if (untold.TryGetValue(projects.OfFile(path).Folder, out var first))
                    {
                        await LackingAsync(path, projects.OfFile(path).Lacks($"a test of it is compiled by no configuration: {first}")).ConfigureAwait(false);
                    }
                    else if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { } file)
                    {
                        Put(path, file.Asked.Extract.UnboundBy(why).WithDigests(file.Whole));
                    }
                }
            }
            catch (Exception ex) when (ex is not UntoldPathException && ToolServer.FailsAlone(ex))
            {
                servers.Fail(compiler, HarnessException.CauseOf(ex));

                foreach (var (path, project) in group)
                {
                    await LackingAsync(path, project.Lacks($"TypeScript {compiler.Version} could not be asked: {HarnessException.CauseOf(ex).TrimEnd('.')}")).ConfigureAwait(false);
                }
            }
        }

        return (bound, outside, refusals);

        void Put(string path, FileExtract extract) => bound[path] = new CodeGraphBoundFile(extract, Tag + TypeScriptBinder.DigestOf(extract));

        // A component sees each one registered for every template with no import to say so, and a block's own file by no name: it takes all of each file its names are bound into, and of each it imports
        // none of its clauses does.
        ExtractShape Seeing(string path, ExtractShape shape, FileExtract extract)
        {
            if (!VueExtractor.IsComponent(path))
            {
                return shape;
            }

            var named = shape.Takes.Select(ExtractShape.Read).Where(taken => taken is not null).Select(taken => taken!.Value.Path).ToHashSet(StringComparer.Ordinal);
            var seen = Work.Each(extract.References).SelectMany(reference => reference.Targets ?? []).Select(target => TypeScriptImports.FileOf(target, files.IsLinked)).OfType<string>()
                .Concat(extract.Imports.Where(import => import.Form == CodeImportForms.Relative).Select(import => CodeGraphIds.Clean(CodeGraphIds.In(TypeScriptProjects.FolderOf(path), import.Target))).Where(file => !named.Contains(file)));
            return shape with { Takes = [.. shape.Takes.Concat(seen.Where(file => file != path).Select(file => ExtractShape.At(file, string.Empty))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] };
        }

        // What the file still imports ties its project to another's, on which it is built.
        async Task LackingAsync(string path, ExtractLack lack, IReadOnlyList<ExtractImport>? imports = null)
        {
            if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { } file)
            {
                bound[path] = CodeGraphResolvers.Lacking((file.Asked.Extract with { Imports = [.. file.Asked.Extract.Imports, .. imports ?? []] }).WithDigests(file.Whole), lack);
            }
        }
    }

    /// <inheritdoc/>
    public void Dropped(string place)
    {
        lock (_imports)
        {
            _imports.Remove(place);
        }
    }

    private static string IndexFile(string place) => Path.Combine(place, "index.json");

    /// <summary>A copy of the compiler left behind stands in the temporary folder, which the system empties; the bind has its answers.</summary>
    private static void Warn(string said)
    {
    }

    /// <summary>
    /// The projects of <paramref name="tree"/>: those of the tree it follows where this process holds them and the change is of files' texts
    /// alone, each compiler looked for again; else told by a look at every file, as any that came or went may be of another project.
    /// </summary>
    private TypeScriptProjects ProjectsOf(CodeGraphTree tree)
    {
        TypeScriptProjects? held = null;

        lock (_imports)
        {
            if (tree.Changed is { } changed && tree.Since is { } since && _imports.TryGetValue(tree.Place, out var imports) && imports.Tree is not null && imports.Tree == tree.SinceDigest
                && changed.All(path => since.ContainsKey(path) == tree.Entries.ContainsKey(path)))
            {
                held = imports.Projects;
            }
        }

        return held is null ? new TypeScriptProjects(_compilers, tree.Root, tree.Entries.Keys) : new TypeScriptProjects(_compilers, tree.Root, held);
    }

    /// <summary>How the tree's files import each other as the link it follows left them: what this process keeps of the place, where that is of that link; else read off what the graph holds, a step each file.</summary>
    private TypeScriptImports ImportsOf(CodeGraphResolveRequest request, Follow? follow, IReadOnlySet<string> linked)
    {
        lock (_imports)
        {
            if (_imports.TryGetValue(request.Place, out var held) && request.Changed is not null && held.Tree == request.Tree.SinceDigest)
            {
                return held;
            }
        }

        var imports = new TypeScriptImports();

        if (follow is not null)
        {
            // A changed file is known for what it was, one gone among them: whom it spoke to is told by that, and a name bound into it is told of its file.
            var known = linked.Concat(Work.Each(follow.Changed).Where(path => WasLinked(follow, path))).ToHashSet(StringComparer.Ordinal);
            imports.Put(null, known, new HashSet<string>(), Work.Each(linked).Where(path => !follow.Changed.Contains(path)).Select(path => (path, Held: request.Held(path)))
                .Concat(follow.Changed.Where(path => WasLinked(follow, path)).Select(path => (path, Held: WasOf(request, path))))
                .Where(file => file.Held is not null).ToDictionary(file => file.path, file => new CodeGraphBoundFile(file.Held!, string.Empty), StringComparer.Ordinal));
        }

        return imports;
    }

    /// <summary>Whether the JSON at <paramref name="path"/> may be a configuration, or what one is built on: what it holds says so, or it is there no more to say.</summary>
    private async Task<bool> IsConfigurationAsync(string root, string path, CancellationToken cancellationToken)
    {
        var full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));

        if (!fileSystem.IsFileOrRaise(full))
        {
            return true;
        }

        using var text = await CodeText.OpenAsync(() => fileSystem.OpenRead(full), path, cancellationToken).ConfigureAwait(false);
        return text.Contains("\"compilerOptions\"") || text.Contains("\"extends\"") || text.Contains("\"include\"") || text.Contains("\"files\"") || text.Contains("\"references\"");
    }

    /// <summary>What the bindings of <paramref name="tree"/> were made with that no entry of it shows: each project's compiler, by what its files hold, and what was last installed beside it.</summary>
    private async Task<string> StampAsync(CodeGraphTree tree, TypeScriptProjects projects, TypeScriptGenerated generated, CancellationToken cancellationToken)
    {
        using var hash = FileContentHash.Running();
        var compilers = new HashSet<TypeScriptCompiler>();
        var installed = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var folder in projects.Folders)
        {
            var found = projects.OfFolder(folder).Found;
            Told($"{folder}\0{found.Compiler?.Version}");

            // A compiler is what its files hold, whatever version they say: each one's read once, however many projects have it.
            if (found.Compiler is { } compiler && compilers.Add(compiler))
            {
                foreach (var file in (compiler.Program is { } program ? [program] : Array.Empty<string>()).Concat(fileSystem.EnumerateFiles(Path.Combine(compiler.Package, "lib"), recursive: false).Order(StringComparer.Ordinal)))
                {
                    Work.Step();
                    Told($"{Path.GetFileName(file)}\0{(await FileContentHash.OfAsync(fileSystem, file, cancellationToken).ConfigureAwait(false)).Content}");
                }
            }
        }

        var tools = new HashSet<string>(StringComparer.Ordinal);

        foreach (var folder in projects.WithComponents)
        {
            var found = projects.VueOf(folder);
            Told($"vue {folder}\0{found.Tools?.Version}\0{found.Tools?.TypeScriptVersion}");

            // Read as the compiler's own files are: each once, however many projects have them.
            if (found.Tools is { } vue && tools.Add(vue.Package))
            {
                foreach (var file in fileSystem.EnumerateFiles(vue.Package, recursive: true).Where(file => Path.GetExtension(file) is ".js" or ".json").Order(StringComparer.Ordinal))
                {
                    Work.Step();
                    Told($"{PathContainment.Forward(Path.GetRelativePath(vue.Package, file))}\0{(await FileContentHash.OfAsync(fileSystem, file, cancellationToken).ConfigureAwait(false)).Content}");
                }
            }
        }

        // What a project finds its packages in, the nearest first, by what stands in each and never by where: of two trees that find the same ones, as a worktree and the checkout
        // around it, the bindings are one's as the other's; and one that holds what a nearer one does, as that checkout's behind a worktree's own install, gives nothing more.
        foreach (var folder in projects.Folders)
        {
            Told($"in {folder}");
            var nearer = new HashSet<string>(StringComparer.Ordinal);

            foreach (var above in TypeScriptProjects.UpFrom(folder).Concat(_compilers.Above(tree.Root)))
            {
                if (await InstalledAsync(Path.Combine(tree.Root, above.Replace('/', Path.DirectorySeparatorChar), "node_modules")).ConfigureAwait(false) is { Length: > 0 } there && nearer.Add(there))
                {
                    Told(there);
                }
            }
        }

        // A configuration a framework writes says how its project is compiled, and is one of git's to ignore.
        foreach (var (path, holds) in generated.Configurations)
        {
            Told($"extended {path}\0{holds}");
        }

        // A checkout around the tree gives a package's name its file by its own manifest, which no entry of the tree shows.
        foreach (var checkout in (await CodeGraphCheckouts.OfAsync(fileSystem, tree.Root, cancellationToken).ConfigureAwait(false)).Others)
        {
            foreach (var manifest in Work.Each(tree.Entries.Keys).Where(path => CodeGraphIds.FileName(path) == "package.json").Order(StringComparer.Ordinal))
            {
                var file = Path.Combine(checkout, manifest.Replace('/', Path.DirectorySeparatorChar));

                // One that says what the tree's own does is as it: nothing of it is told.
                if (fileSystem.IsFileOrRaise(file) && await ContentAsync(file).ConfigureAwait(false) is var says && says != await ContentAsync(Path.Combine(tree.Root, manifest.Replace('/', Path.DirectorySeparatorChar))).ConfigureAwait(false))
                {
                    Told($"{checkout}\0{manifest}\0{says}");
                }
            }
        }

        return hash.Content();

        async Task<string> ContentAsync(string file) => (await FileContentHash.OfAsync(fileSystem, file, cancellationToken).ConfigureAwait(false)).Content;

        async Task<string> LaidAsync(string file)
        {
            using var laid = FileContentHash.Running();
            using var lines = new StreamReader(fileSystem.OpenRead(file));

            while (await lines.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                Work.Step();

                if (!Placed.Any(key => line.TrimStart(' ', '"').StartsWith(key, StringComparison.Ordinal) && line.TrimStart(' ', '"')[key.Length..].TrimStart('"', ' ').StartsWith(':')))
                {
                    laid.Append(System.Text.Encoding.UTF8.GetBytes(line + "\n"));
                }
            }

            return laid.Content();
        }

        // What stands in a folder of packages, read once a folder; empty where it is not there.
        async Task<string> InstalledAsync(string modules)
        {
            if (installed.TryGetValue(modules, out var said))
            {
                return said;
            }

            var held = new System.Text.StringBuilder();

            foreach (var name in Installed)
            {
                Work.Step();
                var file = Path.Combine(modules, name);

                if (fileSystem.IsFileOrRaise(file))
                {
                    held.Append(name).Append('\0').Append(name == Pnpms ? await LaidAsync(file).ConfigureAwait(false) : await ContentAsync(file).ConfigureAwait(false)).Append('\n');
                }
            }

            // One that writes none, as Bun, leaves the packages alone to say which stand there.
            foreach (var manifest in held.Length > 0 || !fileSystem.IsDirectoryOrRaise(modules) ? [] : ManifestsIn(modules))
            {
                Work.Step();
                held.Append(PathContainment.Forward(Path.GetRelativePath(modules, manifest))).Append('\0').Append(await ContentAsync(manifest).ConfigureAwait(false)).Append('\n');
            }

            return installed[modules] = held.ToString();
        }

        void Told(string said) => hash.Append(System.Text.Encoding.UTF8.GetBytes(said + "\n"));
    }

    /// <summary>What it judged a tree by.</summary>
    private sealed class Judgement(IReadOnlyList<string> projects, string stamp, TypeScriptProjects all) : CodeGraphJudgement(projects)
    {
        /// <summary>Every project of the tree, whichever is read again.</summary>
        public TypeScriptProjects All { get; } = all;

        /// <summary>Whether every file is asked: nothing is kept, or the compilers or their packages are others.</summary>
        public bool Anew { get; init; }

        /// <summary>The files of code beside the graph's own (<see cref="BesideOfAsync"/>).</summary>
        public required IReadOnlyDictionary<string, string> Beside { get; init; }

        /// <summary>What the tree's bindings are made with now (<see cref="StampAsync"/>).</summary>
        public string Stamp { get; } = stamp;
    }
}

/// <summary>What a place of the graph was last bound from.</summary>
/// <param name="Schema">The shape it is written in.</param>
/// <param name="Tree">The digest of the tree as that bind left it (<see cref="CodeGraphTree.DigestFor"/>).</param>
/// <param name="Stamp">What its compilers and their packages were.</param>
/// <param name="Outside">What a module's name of its files found that the graph does not link where it stands, as its compilers write it, and what one found nothing for looked for.</param>
/// <param name="Refused">Each file lacking for what it alone names, whose own imports were told all the same, with the digest of what it was told and of why it lacks.</param>
/// <param name="Beside">The files of code beside the graph's own that it does not hold, by their paths from the root, each with the digest of what it holds where it may declare to every file, and with nothing else.</param>
/// <param name="Making">What Vue's tools made its components by, digested (<see cref="VueKeeping.By"/>).</param>
/// <param name="Loaded">Each file of the tree Vue's tools loaded to make them, a plugin a configuration names, by its path from the root, with the digest of what it held.</param>
internal sealed record TypeScriptIndex(int Schema, string Tree, string Stamp, IReadOnlyDictionary<string, TypeScriptOutside> Outside, IReadOnlyDictionary<string, string> Refused, IReadOnlyDictionary<string, string> Beside, string Making, IReadOnlyDictionary<string, string> Loaded) : ICodeGraphResolvedRecord
{
    /// <summary>The shape written now; one of another is made again.</summary>
    public const int CurrentSchema = 1;

    /// <summary>What it is called where it is said.</summary>
    public const string What = "what TypeScript and JavaScript were last bound from";

    /// <summary>
    /// Files whose tool failed at its last question, so what a change of theirs goes by is not told: a file of each program whose files git ignores were not, and each component of which the files Vue's tools
    /// read were not. Bound as they are, and asked of again by the next bind, which has it told. None where every tool answered.
    /// </summary>
    public IReadOnlyList<string> Untold { get; init; } = [];

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (!FileContentHash.Spells(Tree) || !FileContentHash.Spells(Stamp) || !FileContentHash.Spells(Making) ? "it names its tree or what it was bound with by no digest"
            : Outside is null || Outside.Any(file => string.IsNullOrEmpty(file.Key) || file.Value is null || !FileContentHash.Spells(file.Value.Stand) || file.Value.By is null || file.Value.Source is { Length: 0 }) ? "it names no file that was found outside what the graph links, or how one stood by no digest"
            : Beside is null || Beside.Any(file => string.IsNullOrEmpty(file.Key) || file.Value is null || (file.Value.Length > 0 && !FileContentHash.Spells(file.Value))) ? "it holds no list of the files beside the graph's, or one with no path"
            : Loaded is null || Loaded.Any(file => string.IsNullOrEmpty(file.Key) || !FileContentHash.Spells(file.Value)) ? "it names no file Vue's tools loaded, or what one held by no digest"
            : Untold is null || Untold.Any(string.IsNullOrEmpty) ? "it names no file to be asked of again"
            : Refused is null || Refused.Any(file => string.IsNullOrEmpty(file.Key) || !FileContentHash.Spells(file.Value)) ? "it names no file that was refused, or what one was told by no digest"
            : null);
}

/// <summary>What a module's name found that the graph does not link where it stands - a generated file, a build's, one of a checkout around the tree - or looked for and did not find.</summary>
/// <param name="Stand">The digest of how it stood when it was found: what tells that a name of it may find another.</param>
/// <param name="By">Each file whose code names it, or in which an answer of the compiler's ended - one of the tree, or another of these, by the file as it is kept -, and whether by no word of where it stands: by a package's name, or by none.</param>
internal sealed record TypeScriptOutside(string Stand, IReadOnlyDictionary<string, bool> By)
{
    /// <summary>The file of the tree it was led to (<see cref="TypeScriptSources"/>); null where it leads to none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }

    /// <summary>Whether nothing was found.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unfound { get; init; }

    /// <summary>The files of the tree its own modules' names come to, by their paths from the root: whoever names it is told by those too. Null where they come to none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Names { get; init; }

    /// <summary>The names it declares to every file; null where it declares none, or was not gone behind.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Declares { get; init; }

    /// <summary>Whether it adds to what others declare (<see cref="TypeScriptImports.AddsToOthers"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Adds { get; init; }
}

/// <summary>One project of a tree: the folder it stands at, and the TypeScript it has.</summary>
/// <param name="Folder">Its folder from the root; empty for the root itself.</param>
/// <param name="Found">Its compiler, or why it has none.</param>
internal sealed record TypeScriptProject(string Folder, TypeScriptFound Found)
{
    /// <summary>What it lacks, for <paramref name="why"/>.</summary>
    public ExtractLack Lacks(string why) => new(TypeScriptExtractor.Name, why) { Project = File };

    /// <summary>What its components lack, for <paramref name="why"/>.</summary>
    public ExtractLack LacksVue(string why) => new(VueExtractor.Name, why) { Project = File };

    /// <summary>The file that says it stands there, a configuration before a manifest; null where none does, and it is all the tree holds that no project does.</summary>
    public string? File { get; init; }
}

/// <summary>The projects of a tree's TypeScript and JavaScript: each file's is the nearest folder above it that holds a package's manifest or a configuration the compiler looks for.</summary>
internal sealed class TypeScriptProjects
{
    /// <summary>What makes a folder a project's, the surest first.</summary>
    private static readonly string[] Roots = ["tsconfig.json", "jsconfig.json", "package.json"];

    private readonly Dictionary<string, TypeScriptProject> _projects = new(StringComparer.Ordinal);
    /// <summary>The file that makes each project's folder one, by it.</summary>
    private readonly Dictionary<string, string> _roots;
    private readonly TypeScriptCompilers _compilers;
    private readonly string _root;

    /// <summary>The projects among <paramref name="files"/> of the tree at <paramref name="root"/>.</summary>
    public TypeScriptProjects(TypeScriptCompilers compilers, string root, IEnumerable<string> files)
    {
        (_compilers, _root, _roots) = (compilers, root, new(StringComparer.Ordinal));
        var folders = new SortedSet<string>(StringComparer.Ordinal);
        var code = new HashSet<string>(StringComparer.Ordinal);
        var components = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in Work.Each(files))
        {
            if (Array.IndexOf(Roots, CodeGraphIds.FileName(file)) is >= 0 and var rank
                && (!_roots.TryGetValue(FolderOf(file), out var held) || rank < Array.IndexOf(Roots, CodeGraphIds.FileName(held))))
            {
                _roots[FolderOf(file)] = file;
            }

            if (IsCode(file))
            {
                code.Add(FolderOf(file));
            }

            if (VueExtractor.IsComponent(file))
            {
                components.Add(FolderOf(file));
            }
        }

        foreach (var folder in code)
        {
            folders.Add(RootOf(folder));
        }

        Folders = [.. folders];
        WithComponents = [.. components.Select(RootOf).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>The projects <paramref name="held"/> is of, of the same files, each compiler of theirs to be looked for again.</summary>
    public TypeScriptProjects(TypeScriptCompilers compilers, string root, TypeScriptProjects held)
        => (_compilers, _root, _roots, Folders, WithComponents) = (compilers, root, held._roots, held.Folders, held.WithComponents);

    /// <summary>The folder of each project that holds code, in ordinal order.</summary>
    public IReadOnlyList<string> Folders { get; }

    /// <summary>Those of them that hold a component of Vue's.</summary>
    public IReadOnlyList<string> WithComponents { get; }

    /// <summary>The Vue tools of the project at <paramref name="folder"/>, looked for once.</summary>
    public VueFound VueOf(string folder) => _vue.TryGetValue(folder, out var held) ? held : _vue[folder] = _compilers.Vue.Find(_root, folder);

    private readonly Dictionary<string, VueFound> _vue = new(StringComparer.Ordinal);

    /// <summary>The project of the file at <paramref name="path"/>.</summary>
    public TypeScriptProject OfFile(string path) => OfFolder(RootOf(FolderOf(path)));

    /// <summary>The project at <paramref name="folder"/>.</summary>
    public TypeScriptProject OfFolder(string folder)
        => _projects.TryGetValue(folder, out var held) ? held : _projects[folder] = new(folder, _compilers.Find(_root, folder)) { File = _roots.GetValueOrDefault(folder) };

    /// <summary>Whether <paramref name="path"/> is a file of TypeScript's or JavaScript's, a component of Vue's among them.</summary>
    public static bool IsCode(string path) => VueExtractor.IsComponent(path) || IsScript(path);

    /// <summary>Whether <paramref name="path"/> is a file the compiler reads itself, by its name: a component of Vue's is none, and one the graph does not hold is made nothing of.</summary>
    public static bool IsScript(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ts" or ".mts" or ".cts" or ".tsx" or ".js" or ".mjs" or ".cjs" or ".jsx";

    /// <summary><paramref name="folder"/> and each above it, up to the root.</summary>
    public static IEnumerable<string> UpFrom(string folder)
    {
        for (; folder.Length > 0; folder = FolderOf(folder))
        {
            Work.Step();
            yield return folder;
        }

        yield return string.Empty;
    }

    internal static string FolderOf(string path) => path.LastIndexOf('/') is var cut and >= 0 ? path[..cut] : string.Empty;

    private string RootOf(string folder) => UpFrom(folder).FirstOrDefault(_roots.ContainsKey) ?? string.Empty;
}
