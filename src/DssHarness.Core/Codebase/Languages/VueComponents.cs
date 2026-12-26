using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>One component of a bind, as it is shown to TypeScript.</summary>
/// <param name="Made">What Vue's tools make of it.</param>
/// <param name="Configuration">The configuration that compiles it, by its path from the root; null where none does.</param>
/// <param name="Why">Why none does; null where one does.</param>
internal sealed record VueComponent(VueMade Made, string? Configuration, string? Why)
{
    /// <summary>The ending of the file TypeScript is shown it as, after the component's own: a script's in JavaScript as TypeScript's where its configuration compiles no JavaScript, and would find none; it is told as JavaScript all the same, for its types stand in its comments.</summary>
    public required string Ending { get; init; }
}

/// <summary>
/// The components of a tree as TypeScript is shown them: each made by its project's Vue tools (<see cref="VueCompiler"/>) by the configuration that
/// compiles it, once for what it holds - what was made is kept in the graph's place, so a sync has the tools make those alone that changed, and
/// starts none where none did.
/// </summary>
/// <param name="runner">Starts the tools.</param>
/// <param name="store">Keeps what was made.</param>
/// <param name="files">The tree's files, which hold the components made.</param>
/// <param name="entries">Every file of the tree.</param>
internal sealed class VueComponents(IProcessRunner runner, OrchestrationStore store, TypeScriptFiles files, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
{
    /// <summary>The names of a configuration the compiler looks for by itself, in the order it does.</summary>
    private static readonly string[] Found = ["tsconfig.json", "jsconfig.json"];

    /// <summary>Has each of <paramref name="paths"/> made and held by the tree's files (<see cref="TypeScriptFiles.Hold"/>); answers why the tools make nothing of one, by its path, and each file of the repository's they loaded to make those they did: a plugin's.</summary>
    /// <param name="tools">The tools.</param>
    /// <param name="paths">The components, by their paths from the root.</param>
    /// <param name="kept">Where what was made is kept, and by what.</param>
    /// <param name="cancellationToken">Stops the tools.</param>
    /// <exception cref="ToolServerException">The tools answer nothing more, with why.</exception>
    public async Task<(IReadOnlyDictionary<string, string> Refused, IReadOnlyList<string> Loaded)> MakeAsync(VueTools tools, IReadOnlyCollection<string> paths, VueKeeping kept, CancellationToken cancellationToken)
    {
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        var making = new List<(string Path, string Text, string Digest, VueKept? Was)>();
        var holding = new Dictionary<(string Folder, string Package), string>();

        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            Work.Step();

            if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { } file)
            {
                continue;
            }

            var text = file.Text.Slice(0, file.Text.Length);
            var digest = FileContentHash.OfText(text);
            var was = kept.By is null ? null : kept.Places.Select(place => store.ReadGraphResolved<VueKept>(FileOf(place, path), VueKept.What)).FirstOrDefault(one => one?.Path == path && one.Settings == kept.By);

            if (was?.Digest == digest)
            {
                Hold(path, was);
            }
            else
            {
                making.Add((path, text, digest, was));
            }
        }

        if (making.Count == 0)
        {
            return (refused, []);
        }

        await using var compiler = VueCompiler.Start(runner, tools, files.StandingOf(string.Empty), ResolverChildren.NodeEnvironment(null), cancellationToken);
        var configurations = new Configurations(compiler, files, entries);
        var made = new List<(string Path, string Digest, string? Configuration, string? Why, bool Scripts, Task<VueMade> Making)>();

        foreach (var (path, text, digest, was) in making)
        {
            // Which configuration compiles a file is told by its name, never by what it holds.
            var (configuration, why, scripts) = was is null ? await configurations.OfAsync(path, cancellationToken).ConfigureAwait(false) : (was.Configuration, was.Why, was.Scripts);
            var by = configuration ?? configurations.Nearest(path);
            made.Add((path, digest, configuration, why, scripts, compiler.MakeAsync(by is null ? null : files.StandingOf(by), path, package => Holding(path, package), files.StandingOf(path), text, cancellationToken)));
        }

        foreach (var (path, digest, configuration, why, scripts, one) in made)
        {
            try
            {
                var component = VueKept.Of(path, kept.By ?? string.Empty, digest, configuration, why, scripts, await one.ConfigureAwait(false));
                Hold(path, component);

                if (kept is { Writes: true, By: not null, Places: [var place, ..] })
                {
                    store.WriteGraphResolved(FileOf(place, path), VueKept.What, component);
                }
            }
            catch (ToolServerException ex) when (ex.Refused is { } said)
            {
                refused[path] = $"Vue's tools {tools.Version} make nothing of '{path}': {said.TrimEnd('.')}";
            }
        }

        return (refused, [.. (await compiler.LoadedAsync(cancellationToken).ConfigureAwait(false)).Select(files.PathOf).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);

        string Holding(string path, string package)
        {
            var folder = TypeScriptProjects.FolderOf(path);

            if (!holding.TryGetValue((folder, package), out var held))
            {
                holding[(folder, package)] = held = TypeScriptProjects.UpFrom(folder).FirstOrDefault(from => files.IsThere(CodeGraphIds.In(from, $"node_modules/{package}/package.json"))) ?? string.Empty;
            }

            return held;
        }

        void Hold(string path, VueKept one)
        {
            var component = one.Component();

            if (Taking(path, component.Ending) is { } taken)
            {
                refused[path] = $"'{taken}' stands where the compiler is shown what Vue's tools make of '{path}', and it finds that file for every import of the component - give it another name";
            }
            else
            {
                files.Hold(path, component);
            }
        }
    }

    /// <summary>
    /// The file that stands where the component at <paramref name="path"/> is shown as one of the ending <paramref name="shown"/>, or that the compiler finds before that one for its name; null
    /// where none does. One of the graph's in JavaScript is taken for the shown one too, for its own name finds TypeScript's first.
    /// </summary>
    private string? Taking(string path, string shown)
        => Endings[..(Array.IndexOf(Endings, shown) + 1)].Select(ending => path + ending).FirstOrDefault(file => entries.ContainsKey(file) || files.IsThere(file))
            ?? Endings.Where(ending => ending is ".js" or ".jsx").Select(ending => path + ending).FirstOrDefault(entries.ContainsKey);

    /// <summary>What the compiler finds a file by after a module's name, in the order it tries them.</summary>
    private static readonly string[] Endings = [".ts", ".tsx", ".d.ts", ".js", ".jsx"];

    /// <summary>Takes out of <paramref name="place"/> what was made of a component that is none of <paramref name="paths"/>: a step each component made there.</summary>
    /// <param name="fileSystem">Lists and deletes them.</param>
    /// <param name="place">A graph's place.</param>
    /// <param name="paths">The components there are, by their paths from the root.</param>
    public static void Forget(IFileSystem fileSystem, string place, IEnumerable<string> paths)
    {
        var folder = Path.Combine(place, Folder);

        if (!fileSystem.IsDirectoryOrRaise(folder))
        {
            return;
        }

        var kept = paths.Select(path => Path.GetFileName(FileOf(place, path))).ToHashSet(StringComparer.Ordinal);

        foreach (var file in fileSystem.EnumerateFiles(folder, recursive: false).Where(file => file.EndsWith(".json", StringComparison.Ordinal) && !kept.Contains(Path.GetFileName(file))).ToList())
        {
            Work.Step();
            fileSystem.DeleteFile(file);
        }
    }

    /// <summary>The folder of a graph's place what was made is kept in.</summary>
    private const string Folder = "vue";

    /// <summary>Where what is made of the component at <paramref name="path"/> is kept: a file named by its path's digest.</summary>
    private static string FileOf(string place, string path) => Path.Combine(place, Folder, $"{FileContentHash.HalfOf(FileContentHash.OfText(path))}.json");

    /// <summary>Which configuration compiles each component, as Vue's tools read each: every one asked once.</summary>
    private sealed class Configurations(VueCompiler compiler, TypeScriptFiles files, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
    {
        private readonly Dictionary<string, (HashSet<string> Files, IReadOnlyList<string> References, bool Scripts, string? Why)> _read = new(StringComparer.Ordinal);

        private TypeScriptConfigurations? _others;

        /// <summary>The nearest configuration above the file at <paramref name="path"/> the compiler looks for; null where none stands there.</summary>
        public string? Nearest(string path)
            => TypeScriptProjects.UpFrom(TypeScriptProjects.FolderOf(path)).SelectMany(folder => Found.Select(name => CodeGraphIds.In(folder, name))).FirstOrDefault(entries.ContainsKey);

        /// <summary>
        /// The configuration of the component at <paramref name="path"/>, or why it has none, as the compiler gives a file of its own one: the nearest it looks
        /// for, where that includes it; else the first that one references, and those reference in turn, that does; else the one other of its project
        /// that does (<see cref="TypeScriptConfigurations"/>).
        /// </summary>
        public async Task<(string? Configuration, string? Why, bool Scripts)> OfAsync(string path, CancellationToken cancellationToken)
        {
            var met = new HashSet<string>(StringComparer.Ordinal);
            var open = new Queue<string>(Nearest(path) is { } nearest ? [nearest] : []);

            while (open.TryDequeue(out var configuration))
            {
                Work.Step();

                if (!met.Add(configuration))
                {
                    continue;
                }

                var read = await ReadAsync(configuration, cancellationToken).ConfigureAwait(false);

                if (read.Files.Contains(path))
                {
                    return (configuration, null, read.Scripts);
                }

                foreach (var reference in read.References)
                {
                    open.Enqueue(reference);
                }
            }

            _others ??= new TypeScriptConfigurations(
                Work.Each(entries.Keys).Where(TypeScriptConfigurations.IsOther),
                async (configuration, token) => await ReadAsync(configuration, token).ConfigureAwait(false) is var read && read.Why is { } unread ? (null, unread) : (read.Files, null));
            var (other, why) = await _others.OfAsync(path, cancellationToken).ConfigureAwait(false);
            return (other, why, (other ?? Nearest(path)) is { } by && (await ReadAsync(by, cancellationToken).ConfigureAwait(false)).Scripts);
        }

        private async Task<(HashSet<string> Files, IReadOnlyList<string> References, bool Scripts, string? Why)> ReadAsync(string configuration, CancellationToken cancellationToken)
        {
            if (_read.TryGetValue(configuration, out var held))
            {
                return held;
            }

            try
            {
                var said = await compiler.ConfigurationAsync(files.StandingOf(configuration), cancellationToken).ConfigureAwait(false);
                return _read[configuration] = ([.. said.Files.Select(files.PathOf).OfType<string>()], [.. said.References.Select(files.PathOf).OfType<string>().Where(entries.ContainsKey)], said.Scripts, null);
            }
            catch (ToolServerException ex) when (ex.Refused is { } why)
            {
                return _read[configuration] = ([], [], false, why.TrimEnd('.'));
            }
        }
    }
}

/// <summary>Where what Vue's tools made of a tree's components is kept.</summary>
/// <param name="Places">The graph's places it is read from, the tree's own first, which is the one it is written in.</param>
/// <param name="By">What it was made by besides what each component holds, digested: the tools, the packages and the configurations; null where that is not known, and all is made.</param>
/// <param name="Writes">Whether what is made is kept: not of a version of the tree, which is no more once it was asked of.</param>
internal sealed record VueKeeping(IReadOnlyList<string> Places, string? By, bool Writes);

/// <summary>What Vue's tools made of one component, kept.</summary>
/// <param name="Schema">The shape it is written in.</param>
/// <param name="Path">The component's path from the root.</param>
/// <param name="Settings">What it was made by, digested.</param>
/// <param name="Digest">The digest of what it held.</param>
/// <param name="Configuration">The configuration that compiles it; null where none does.</param>
/// <param name="Why">Why none does; null where one does.</param>
/// <param name="Scripts">Whether that one compiles JavaScript.</param>
/// <param name="Extension">The ending of a file of what was made's kind.</param>
/// <param name="Text">What was made.</param>
/// <param name="Places">What of it stands where, four numbers a place, as <see cref="VuePlace"/> holds them.</param>
/// <param name="Types">The types the tools declare to every file, where they wrote them into what was made (<see cref="VueMade.Types"/>); null where they stand in the tools' own files.</param>
internal sealed record VueKept(int Schema, string Path, string Settings, string Digest, string? Configuration, string? Why, bool Scripts, string Extension, string Text, IReadOnlyList<int> Places, VueTypes? Types) : ICodeGraphResolvedRecord
{
    /// <summary>The shape written now; one of another is made again.</summary>
    public const int CurrentSchema = 1;

    /// <summary>What it is called where it is said.</summary>
    public const string What = "what Vue's tools made of a component";

    /// <summary>It of what was <paramref name="made"/>.</summary>
    public static VueKept Of(string path, string settings, string digest, string? configuration, string? why, bool scripts, VueMade made)
        => new(CurrentSchema, path, settings, digest, configuration, why, scripts, made.Extension, made.Text, [.. made.Places.SelectMany(place => (int[])[place.At, place.Length, place.MadeAt, place.MadeLength])], made.Types);

    /// <summary>The component it is of.</summary>
    public VueComponent Component()
        => new(new VueMade(Extension, Text, [.. Places.Chunk(4).Select(place => new VuePlace(place[0], place[1], place[2], place[3]))]) { Types = Types }, Configuration, Why)
        {
            Ending = (Scripts, Extension) switch { (false, ".js") => ".ts", (false, ".jsx") => ".tsx", _ => Extension },
        };

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (string.IsNullOrEmpty(Path) || !FileContentHash.Spells(Settings) || !FileContentHash.Spells(Digest) ? "it names no component, or what it was made of by no digest"
            : Extension is not (".ts" or ".tsx" or ".js" or ".jsx") || Text is null ? "it holds nothing made"
            : Types is { } types && (string.IsNullOrEmpty(types.Text) || types.Folder is null) ? "it holds none of the types it names"
            : Places is null || Places.Count % 4 != 0 || Places.Any(number => number < 0) || Places.Chunk(4).Any(place => place[2] + place[3] > Text.Length) ? "it says of a part of what was made no place in it"
            : null);
}
