using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Binds files of one compiler: each name of their code to what the compiler says it is declared as, each import to the file it
/// says, and - by the language's own rule over the bases it bound - each member of a class to the one it overrides, and each
/// member of an interface to what answers it.
/// </summary>
/// <param name="server">The compiler, asked.</param>
/// <param name="files">The tree's files.</param>
/// <param name="entries">Every file of the tree.</param>
/// <param name="led">Each file an earlier bind of the tree led to a source, with it (<see cref="Outside"/>), where every file not asked was bound then or since; null where that is not so.</param>
internal sealed class TypeScriptBinder(TypeScriptServer server, TypeScriptFiles files, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, IReadOnlyDictionary<string, string>? led = null)
{
    private readonly TypeScriptSources _sources = new(server, files, entries);

    /// <summary>What the compiler answers of each module's name asked, by its file and where it stands: asked once, before any other name.</summary>
    private readonly Dictionary<(string Path, long At), IReadOnlyList<TypeScriptPlace>> _modules = [];

    /// <summary>
    /// What the names of modules asked found that is no file the graph links where it stands, by the file as the compiler writes it, with the source it is led to and who names it;
    /// and what of them found nothing, by what the name says, whole where that is told. One another of them names, a generated file that gives on what a second holds, is named by that one.
    /// </summary>
    public IReadOnlyDictionary<string, TypeScriptOutside> Outside => _outside.ToDictionary(file => file.Key, file => _names.TryGetValue(file.Key, out var names) ? file.Value with { Names = [.. names], Declares = _declares.GetValueOrDefault(file.Key), Adds = _adds.Contains(file.Key) } : file.Value with { Declares = _declares.GetValueOrDefault(file.Key), Adds = _adds.Contains(file.Key) }, StringComparer.Ordinal);

    /// <summary>Those gone behind that add to what others declare.</summary>
    private readonly HashSet<string> _adds = new(StringComparer.Ordinal);

    /// <summary>The names each of those gone behind declares to every file.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _declares = new(StringComparer.Ordinal);

    /// <summary>The files of the tree each of those comes to by its own modules' names.</summary>
    private readonly Dictionary<string, SortedSet<string>> _names = new(StringComparer.Ordinal);

    private readonly Dictionary<string, TypeScriptOutside> _outside = new(StringComparer.Ordinal);

    /// <param name="file">The file found, or what was looked for.</param>
    /// <param name="from">The file that names it: a file of the tree, by its path, or another of these.</param>
    /// <param name="package">Whether by a package's name, or by nothing it writes: not by where it stands.</param>
    /// <param name="source">The source it is led to.</param>
    /// <param name="unfound">Whether nothing was found.</param>
    private void Outsider(string file, string from, bool package, string? source = null, bool unfound = false)
    {
        if (!_outside.TryGetValue(file, out var held))
        {
            _outside[file] = held = new TypeScriptOutside(string.Empty, new Dictionary<string, bool>(StringComparer.Ordinal)) { Source = source, Unfound = unfound };
        }

        var by = (Dictionary<string, bool>)held.By;
        by[from] = by.GetValueOrDefault(from, true) && package;
    }

    /// <summary>Has <paramref name="file"/>, one the graph does not link, name <paramref name="path"/>, one of the tree's it does.</summary>
    private void Names(string file, string path)
    {
        if (_outside.ContainsKey(file))
        {
            (_names.TryGetValue(file, out var held) ? held : _names[file] = new(StringComparer.Ordinal)).Add(path);
        }
    }

    private static bool IsPackage(string name) => name[0] is not ('.' or '/' or '#');

    private static string Whole(string from, string name) => PathContainment.Forward(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(from)!, name)));

    /// <summary>The files of the repository no graph links an answer ended in, to be gone behind once every name is asked: one that declares to every file names what it does of the tree's.</summary>
    private readonly Queue<string> _endedIn = new();

    /// <summary>The files of the repository no graph links gone behind already (<see cref="BehindAsync"/>).</summary>
    private readonly HashSet<string> _behind = new(StringComparer.Ordinal);

    /// <summary>What each configuration maps a module's name to that is no path, by it: each pattern with its targets, and the folders they may be written from; null where it maps none.</summary>
    private readonly Dictionary<string, (IReadOnlyList<(string Pattern, IReadOnlyList<string> Targets)> Mapped, IReadOnlyList<string> Folders)> _maps = new(StringComparer.Ordinal);

    /// <summary>
    /// The full paths the configuration of the file at <paramref name="from"/> has <paramref name="name"/> mean, which found nothing: what to look at for it to find something. None of a package's,
    /// which an install says.
    /// </summary>
    private async Task<IReadOnlyList<string>> MappedAsync(string from, string name, CancellationToken cancellationToken)
    {
        if (await server.ConfigurationOfAsync(files.ShownOf(from), cancellationToken).ConfigureAwait(false) is not { } configuration)
        {
            return [];
        }

        if (!_maps.TryGetValue(configuration, out var maps))
        {
            _maps[configuration] = maps = await MapsAsync(configuration, cancellationToken).ConfigureAwait(false);
        }

        return [.. maps.Mapped.SelectMany(map => map.Pattern.Split('*') is [var head, var tail]
                ? name.Length >= head.Length + tail.Length && name.StartsWith(head, StringComparison.Ordinal) && name.EndsWith(tail, StringComparison.Ordinal)
                    ? map.Targets.Select(target => target.Replace("*", name[head.Length..^tail.Length], StringComparison.Ordinal)) : []
                : map.Pattern == name ? map.Targets : [])
            .SelectMany(target => maps.Folders.Select(folder => PathContainment.Forward(Path.GetFullPath(Path.Combine(folder, target))))).Distinct(StringComparer.Ordinal)];
    }

    private async Task<(IReadOnlyList<(string, IReadOnlyList<string>)>, IReadOnlyList<string>)> MapsAsync(string configuration, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(configuration))!;
        JsonPart shown;

        try
        {
            shown = await server.ShownAsync(configuration, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ToolServerException or JsonException)
        {
            return ([], []);
        }

        if (shown.ValueKind != JsonValueKind.Object || !shown.TryGetProperty("compilerOptions", out var options) || options.ValueKind != JsonValueKind.Object)
        {
            return ([], []);
        }

        var mapped = new List<(string, IReadOnlyList<string>)>();

        foreach (var map in options.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Object ? paths.EnumerateObject() : [])
        {
            Work.Step();
            mapped.Add((map.Name, map.Value.ValueKind == JsonValueKind.Array ? [.. map.Value.EnumerateArray().Where(target => target.ValueKind == JsonValueKind.String).Select(target => target.GetString()!)] : []));
        }

        if (options.TryGetProperty("baseUrl", out var based) && based.ValueKind == JsonValueKind.String)
        {
            mapped.Add(("*", ["*"]));
            return (mapped, [Path.GetFullPath(Path.Combine(folder, based.GetString()!))]);
        }

        // With no baseUrl a target is written from the configuration that holds it, which this one may extend: one of a folder above, as far as is looked.
        var root = files.FullOf(string.Empty).TrimEnd(Path.DirectorySeparatorChar);
        var folders = new List<string>();

        for (var from = folder; from is not null && from.Length >= root.Length; from = Path.GetDirectoryName(from))
        {
            folders.Add(from);
        }

        return (mapped, folders);
    }

    /// <summary>
    /// Goes behind each of <paramref name="found"/>, files of the repository the graph does not link, to what the modules they name are: a type told through one may be told by any of them. Answers the
    /// files of the tree they come to. A step each file and each module's name.
    /// </summary>
    private async Task<List<string>> BehindAsync(Queue<string> found, CancellationToken cancellationToken)
    {
        var come = new List<string>();

        while (found.TryDequeue(out var file))
        {
            if (!_behind.Add(file) || await files.OutsideAsync(file, cancellationToken).ConfigureAwait(false) is not { } read)
            {
                continue;
            }

            using var text = read.Text;

            if (TypeScriptImports.DeclaredEverywhere(read.Asked.Extract).ToList() is { Count: > 0 } declares)
            {
                _declares[file] = declares;
            }

            if (TypeScriptImports.AddsToOthers(read.Asked.Extract))
            {
                _adds.Add(file);
            }

            var modules = read.Asked.Sites.Where(site => site.Site.Role == JsSiteRole.Module && site.Site.Name.Length > 0).Select(site => site.Site).ToList();

            if (modules.Count == 0)
            {
                continue;
            }

            server.Open(file, text.Slice(0, text.Length));

            foreach (var site in modules)
            {
                Work.Step();
                var (line, character) = read.LineOf(site.At);
                IReadOnlyList<TypeScriptPlace> places;

                try
                {
                    places = await server.DeclaredAtAsync(file, line, character, false, cancellationToken).ConfigureAwait(false);
                }
                catch (ToolServerException ex) when (ex.Refused is not null)
                {
                    places = [];
                }

                if (!places.Any(place => files.Stands(place.File)) && site.Name[0] == '.')
                {
                    Outsider(Whole(file, site.Name), file, package: false, unfound: true);
                }

                foreach (var place in places.Where(place => files.Stands(place.File) && place.File != file))
                {
                    await _sources.LeadAsync(place.File, cancellationToken).ConfigureAwait(false);

                    if (_sources.Of(place.File) is { } source)
                    {
                        Outsider(place.File, file, IsPackage(site.Name), source);
                        come.Add(source);
                        Names(file, source);
                    }
                    else if (files.PathOf(place.File) is { } path)
                    {
                        if (files.IsLinked(path) && files.IsHere(place.File))
                        {
                            come.Add(path);
                            Names(file, path);
                        }
                        else
                        {
                            Outsider(place.File, file, IsPackage(site.Name));
                            found.Enqueue(place.File);
                        }
                    }
                }
            }
        }

        return come;
    }

    /// <summary>Each configuration whose files the compiler did not list as it was asked which git ignores, with a file it compiles and why.</summary>
    public Dictionary<string, (string Path, string Why)> Unlisted { get; } = new(StringComparer.Ordinal);

    /// <summary>What the compiler told beside the files of each configuration it listed as it was asked so: an error of the code or of the configuration.</summary>
    public Dictionary<string, string> SaidOfListed { get; } = new(StringComparer.Ordinal);

    /// <summary>Each configuration a file asked is compiled by, with the first of those files: what asks of the configuration's program.</summary>
    public IEnumerable<(string Configuration, string Path)> Programs
        => _configurationOf.GroupBy(file => file.Value, file => file.Key, StringComparer.Ordinal).Select(group => (group.Key, group.Order(StringComparer.Ordinal).First()));

    /// <summary>
    /// The files git ignores that are compiled with those asked, by their paths from the root, but the packages': the compiler's own word, wherever they lie. A step each file of each program.
    /// </summary>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task<IReadOnlySet<string>> IgnoredAsync(CancellationToken cancellationToken)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (configuration, path) in Programs.Where(program => !Unlisted.ContainsKey(program.Configuration)).ToList())
        {
            TypeScriptListing compiled;

            try
            {
                compiled = await server.ProgramOfAsync(configuration, files.ShownOf(path), cancellationToken).ConfigureAwait(false);
            }
            catch (ToolServerException ex) when (ex.Refused is { } why)
            {
                Unlisted[configuration] = (path, why);
                continue;
            }

            if (compiled.Said is { } said)
            {
                SaidOfListed[configuration] = said;
            }

            foreach (var file in compiled.Files)
            {
                Work.Step();

                if (!TypeScriptGenerated.IsPackaged(file) && TypeScriptProjects.IsScript(file) && files.IsHere(file) && files.PathOf(file) is { } at && !entries.ContainsKey(at) && !files.IsShownComponent(file))
                {
                    ignored.Add(at);
                }
            }
        }

        return ignored;
    }

    /// <summary>
    /// Holds each of <paramref name="paths"/> that adds to what others declare, whatever was found in it, with the files of the tree it comes to: one that adds by what its type extends alone holds no place
    /// a name of another's is found at. A step each file and each module's name.
    /// </summary>
    /// <param name="paths">Files git ignores, by their paths from the root.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task AddAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var adding = new Queue<string>();

        foreach (var file in paths.Select(files.FullOf).Where(file => !_behind.Contains(file)))
        {
            Work.Step();

            if (await files.OutsideAsync(file, cancellationToken).ConfigureAwait(false) is not { } read)
            {
                continue;
            }

            using var text = read.Text;

            if (TypeScriptImports.AddsToOthers(read.Asked.Extract))
            {
                _outside.TryAdd(file, new TypeScriptOutside(string.Empty, new Dictionary<string, bool>(StringComparer.Ordinal)));
                adding.Enqueue(file);
            }
        }

        await BehindAsync(adding, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The mark of a module a test runner's mock names, which no compiler reads.</summary>
    internal const string Mocked = "mocked-module";

    /// <summary>The mark of a name written alone the compiler finds no declaration of.</summary>
    internal const string Undeclared = "undeclared-name";

    /// <summary>The mark of a call read as a test's with no title told, as what it calls is a library's that nothing leads from to a framework.</summary>
    internal const string LibraryTest = "library-test";

    /// <summary>What each type a file declares is built on, by the file's path: found once a file.</summary>
    private readonly Dictionary<string, ILookup<QualifiedName, Built>> _built = new(StringComparer.Ordinal);

    private readonly HashSet<string> _open = new(StringComparer.Ordinal);

    /// <summary>One thing a type is built on.</summary>
    /// <param name="Extends">Whether it extends it, rather than implements it.</param>
    /// <param name="Path">The path of the file that declares it.</param>
    /// <param name="Node">It.</param>
    private sealed record Built(bool Extends, string Path, ExtractNode Node);

    /// <summary>Each file bound, by its path; or why it is not, where no configuration says how it is compiled. It may be asked of others after, by the same compiler.</summary>
    /// <param name="asked">The files to bind, by their paths, none asked before.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    /// <returns>Each file asked, by its path: bound; or why it is not, and whether that is of its project, whose files' links are then not whole.</returns>
    public async Task<IReadOnlyDictionary<string, (FileExtract? Extract, string? Why, bool Lacks)>> BindAsync(IReadOnlyList<string> asked, CancellationToken cancellationToken)
    {
        _asked.UnionWith(asked);
        var bound = new Dictionary<string, (FileExtract? Extract, string? Why)>(StringComparer.Ordinal);
        var unled = new List<string>();

        // A component stands on no disk as the compiler takes it, so each is shown, asked of or not.
        foreach (var path in files.Shown.Concat(Emptied()).Concat(files.Components))
        {
            await OpenAsync(path, cancellationToken).ConfigureAwait(false);
        }

        // Every file is opened before any is asked of: each opened after a question has the compiler work its program out anew.
        var opened = new List<string>();

        foreach (var path in asked)
        {
            if (await OpenAsync(path, cancellationToken).ConfigureAwait(false))
            {
                opened.Add(path);
            }
        }

        var configurations = await Task.WhenAll(opened.Select(path => server.ConfigurationOfAsync(files.ShownOf(path), cancellationToken))).ConfigureAwait(false);
        unled.AddRange(opened.Where((_, at) => configurations[at] is null));

        foreach (var (path, at) in opened.Select((path, at) => (path, at)).Where(one => configurations[one.at] is not null))
        {
            _configurationOf[path] = configurations[at]!;
        }

        await LeadComponentsAsync([.. unled.Where(VueExtractor.IsComponent)], bound, cancellationToken).ConfigureAwait(false);
        unled.RemoveAll(VueExtractor.IsComponent);
        await LeadAsync(unled, bound, cancellationToken).ConfigureAwait(false);
        await FollowAsync([.. asked.Where(path => !bound.ContainsKey(path))], cancellationToken).ConfigureAwait(false);

        // Which calls make tests is known before any file is bound: a test is a node, whose code is its own.
        var tests = new TypeScriptTests(files, async (file, at, token) =>
        {
            await OpenAsync(file.Path, token).ConfigureAwait(false);
            return await DeclaredAsync(file, at, false, token).ConfigureAwait(false);
        });

        foreach (var made in await tests.MadeAsync(asked.Where(path => !bound.ContainsKey(path)), cancellationToken).ConfigureAwait(false))
        {
            files.ReadAs(made.Key, made.DistinctBy(one => one.At).ToDictionary(one => one.At, one => one.Made));
            _libraryTests[made.Key] = [.. made.Where(one => one.Made.Library).Select(one => one.At)];
        }

        foreach (var (path, through) in tests.Through)
        {
            _through[path] = through;
        }

        foreach (var path in asked.Where(path => !bound.ContainsKey(path)))
        {
            if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { } file)
            {
                bound[path] = (file.EndsLinesApart
                    ? file.Asked.Extract.UnboundBy("it holds a line or a paragraph separator (U+2028, U+2029), which TypeScript ends a line at and the graph does not, so a place of one is none of the other's").WithDigests(file.Whole)
                    : await BoundAsync(file, cancellationToken).ConfigureAwait(false), null);
            }
        }

        await AskWorkedAsync(bound, cancellationToken).ConfigureAwait(false);
        await BehindAsync(_endedIn, cancellationToken).ConfigureAwait(false);

        foreach (var path in _refused.Keys)
        {
            if (bound.TryGetValue(path, out var refused) && refused.Extract is { } extract)
            {
                _imported[path] = extract.Imports;
                _toldOf[path] = DigestOf(extract);
            }
        }

        return bound.ToDictionary(
            file => file.Key,
            file => _refused.TryGetValue(file.Key, out var refused) ? ((FileExtract?)null, (string?)refused, true) : (file.Value.Item1, file.Value.Item2, false),
            StringComparer.Ordinal);
    }

    /// <summary>The JavaScript files of the tree <c>tsserver</c> takes for empty where it reads them itself, as one that is no TypeScript and larger than 4 MB is (its <c>maxFileSize</c>): each is shown to it, asked of or not.</summary>
    private IEnumerable<string> Emptied()
        => Work.Each(entries).Where(file => file.Value.Bytes > 4 * 1024 * 1024 && files.IsLinked(file.Key) && Path.GetExtension(file.Key) is ".js" or ".jsx" or ".mjs" or ".cjs").Select(file => file.Key).Order(StringComparer.Ordinal);

    /// <summary>Why what a file asked names is not told whole, the first reason of each, by the file's path - the compiler refused a question of it, or a package of the tree it imports leads to none of the tree's files -: the others are bound.</summary>
    private readonly Dictionary<string, string> _refused = new(StringComparer.Ordinal);

    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);

    /// <summary>The files asked that no configuration includes, which the compiler binds by a project of its own.</summary>
    private readonly HashSet<string> _projectless = new(StringComparer.Ordinal);

    /// <summary>The configuration each file asked is compiled by, by its full path.</summary>
    private readonly Dictionary<string, string> _configurationOf = new(StringComparer.Ordinal);

    /// <summary>Each other file whose code told what of one asked is a test (<see cref="TypeScriptTests.Through"/>), by that one.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _through = new(StringComparer.Ordinal);

    /// <summary>
    /// What each of <paramref name="paths"/>, bound before, shows the files that import it, and what it takes of others, by its path.
    /// </summary>
    /// <param name="paths">The files.</param>
    /// <param name="named">The file of the tree each module's name that is no path is led to, as the files not asked hold it.</param>
    /// <param name="ledByPath">Whether a file not asked names one that was led to its source by where that stands, which a command line reads as it stands: it then writes nothing that is taken.</param>
    /// <param name="everywhere">Each name declared to every file, with the files that declare it, whole, by <see cref="ExtractShapeRow.Of"/>'s form.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task<IReadOnlyDictionary<string, ExtractShape>> ShapesAsync(IReadOnlyCollection<string> paths, IEnumerable<KeyValuePair<string, string>> named, bool ledByPath, ILookup<string, string> everywhere, CancellationToken cancellationToken)
    {
        var shapes = new Dictionary<string, ExtractShape>(StringComparer.Ordinal);
        Dictionary<string, string>? names = new(StringComparer.Ordinal);

        foreach (var (name, path) in named.Concat(_named))
        {
            Work.Step();

            // One name that is two files is told by who writes it, which no configuration says.
            if (names is not null && !names.TryAdd(name, path) && names[name] != path)
            {
                names = null;
            }
        }

        // Nor is a command line shown what a component is made.
        if (ledByPath || IsLedByPath(_outside) || files.Components.Any())
        {
            names = null;
        }

        // What a component shows is not told: what its tools make of it has names of theirs. Nor is what a file of no configuration does, which none can be asked to declare. What each takes is.
        foreach (var path in paths.Where(path => VueExtractor.IsComponent(path) || _projectless.Contains(path)))
        {
            await PutAsync(path, null).ConfigureAwait(false);
        }

        foreach (var group in paths.Where(path => !VueExtractor.IsComponent(path) && _configurationOf.ContainsKey(path)).GroupBy(path => _configurationOf[path], StringComparer.Ordinal))
        {
            var declared = await server.DeclarationsAsync(group.Key, [.. group.Where(path => !IsDeclaration(path)).Select(files.FullOf)], files.FullOf(string.Empty), names?.ToDictionary(name => name.Key, name => files.FullOf(name.Value), StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);

            foreach (var path in group)
            {
                await PutAsync(path, declared.GetValueOrDefault(files.FullOf(path))).ConfigureAwait(false);
            }
        }

        return shapes;

        async Task PutAsync(string path, string? text)
        {
            if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { EndsLinesApart: false } file || (file.Made is null && VueExtractor.IsComponent(path)))
            {
                return;
            }

            var markup = (file.Made?.Extension ?? Path.GetExtension(path)) is not (".ts" or ".mts" or ".cts");
            var modules = new Dictionary<string, string?>(StringComparer.Ordinal);

            foreach (var module in file.Asked.Sites.Where(site => site.Site.Role == JsSiteRole.Module).Select(site => site.Site.Name).Concat(text is null ? [] : TypeScriptDeclarations.Of(text)?.Modules ?? []).Distinct(StringComparer.Ordinal))
            {
                modules[module] = await ModuleAsync(file, module, names, cancellationToken).ConfigureAwait(false);
            }

            // Its tools' code names files its own does not: a block's own file by where it stands, and what they bring, which is none of the tree's.
            foreach (var name in file.Made is null ? [] : TypeScriptShapes.ModulesOf(file, markup).Where(name => name.StartsWith('.')))
            {
                modules.TryAdd(name, await ModuleAsync(file, name, names, cancellationToken).ConfigureAwait(false));
            }

            shapes[path] = TypeScriptShapes.Of(file, markup, text, _seen.GetValueOrDefault(path) ?? [], word => everywhere[word], name => file.Made is null || modules.ContainsKey(name) ? modules.GetValueOrDefault(name) : string.Empty)
                with { Through = _through.GetValueOrDefault(path) };
        }

        static bool IsDeclaration(string path) => path.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".d.mts", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".d.cts", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a file of the tree names one of <paramref name="outside"/> that was led to its source by where that one stands, and by no package's name.</summary>
    /// <param name="outside">Each such file, by it.</param>
    public static bool IsLedByPath(IReadOnlyDictionary<string, TypeScriptOutside> outside) => outside.Values.Any(file => file.Source is not null && file.By.Values.Any(package => !package));

    /// <summary>
    /// What the code of each file asked takes with no import to say so, by <see cref="ExtractShapeRow.Of"/>'s form: one that declares to every file its names were found in, of the tree or one git ignores,
    /// whole.
    /// </summary>
    private readonly Dictionary<string, SortedSet<string>> _seen = new(StringComparer.Ordinal);

    private void See(string path, string seen) => (_seen.TryGetValue(path, out var held) ? held : _seen[path] = new(StringComparer.Ordinal)).Add(seen);

    /// <summary>The file of the tree each module's name that is no path was led to here.</summary>
    private readonly Dictionary<string, string> _named = new(StringComparer.Ordinal);

    private ILookup<string, string>? _byModule;

    /// <summary>The file of the tree <paramref name="name"/> is, one git ignores among them, as <paramref name="file"/> or the declarations written of it name it; empty where it is none of the repository's, null where that is not told.</summary>
    private async Task<string?> ModuleAsync(TypeScriptFile file, string name, IReadOnlyDictionary<string, string>? names, CancellationToken cancellationToken)
    {
        if (name.Length == 0)
        {
            return null;
        }

        if (file.Asked.Sites.Where(site => site.Site.Role == JsSiteRole.Module && site.Site.Name == name).Select(site => _modules.GetValueOrDefault((file.Path, site.Site.At))).FirstOrDefault(places => places is not null) is { } told)
        {
            foreach (var place in told.Where(place => files.Stands(place.File)))
            {
                return _sources.Of(place.File) ?? (files.PathOf(place.File) is not { } path ? string.Empty : files.IsHere(place.File) ? path : null);
            }

            return string.Empty;
        }

        // One the compiler wrote of itself, for a type it worked out.
        if (name[0] == '.')
        {
            _byModule ??= Work.Each(entries.Keys).Where(files.IsLinked).ToLookup(TypeScriptImports.ModuleOf, StringComparer.Ordinal);
            return _byModule[TypeScriptImports.ModuleOf(CodeGraphIds.Clean(CodeGraphIds.In(TypeScriptProjects.FolderOf(file.Path), name)))].Order(StringComparer.Ordinal).FirstOrDefault();
        }

        if (names is null || name[0] is '/' or '#' || Path.IsPathFullyQualified(name))
        {
            return null;
        }

        return names.TryGetValue(name, out var known) ? known
            : await _sources.WhyUnfoundAsync(name, cancellationToken).ConfigureAwait(false) is not null || (await MappedAsync(file.Path, name, cancellationToken).ConfigureAwait(false)).Any(path => TypeScriptSources.TriedOf(path).Any(files.Stands)) ? null
            : string.Empty;
    }

    /// <summary>What <paramref name="answer"/> says of a name of the file at <paramref name="path"/>; nothing where the compiler refuses to, which is told of the file (<see cref="_refused"/>).</summary>
    private async Task<IReadOnlyList<TypeScriptPlace>> ToldAsync(string path, Task<IReadOnlyList<TypeScriptPlace>> answer)
    {
        var bound = _asked.Contains(path);

        try
        {
            return await answer.ConfigureAwait(false);
        }
        catch (ToolServerException ex) when (ex.Refused is not null && bound)
        {
            Refuse(path, $"TypeScript refused a question of '{path}': {ex.Refused.TrimEnd('.')}");
            return [];
        }
    }

    /// <summary>
    /// What the file at <paramref name="path"/>, one refused, imports all the same: each file the compiler found, and, of each of the tree's packages found nowhere, its
    /// manifest, so that what is built on the package is told though none of its files is named.
    /// </summary>
    /// <param name="path">A file asked.</param>
    public IReadOnlyList<ExtractImport> ImportsOf(string path) => [.. _imported.GetValueOrDefault(path) ?? [], .. _unbuilt.GetValueOrDefault(path) ?? []];

    /// <summary>The digest of what the file at <paramref name="path"/>, one refused, was told all the same and of why it is refused.</summary>
    /// <param name="path">A file asked.</param>
    public string ToldOf(string path) => FileContentHash.OfText($"{_toldOf.GetValueOrDefault(path)}\n{_refused[path]}");

    private readonly Dictionary<string, string> _toldOf = new(StringComparer.Ordinal);

    /// <summary>The imports of each file refused, as it was bound but for that.</summary>
    private readonly Dictionary<string, IReadOnlyList<ExtractImport>> _imported = new(StringComparer.Ordinal);

    private readonly Dictionary<string, List<ExtractImport>> _unbuilt = new(StringComparer.Ordinal);

    /// <summary>Where each call of a file stands that is read as a test's a library makes, by the file's path (<see cref="LibraryTest"/>).</summary>
    private readonly Dictionary<string, IReadOnlyList<long>> _libraryTests = new(StringComparer.Ordinal);

    /// <summary>Has the file at <paramref name="path"/> lacking, and its project with it, for <paramref name="why"/>, the first said of it.</summary>
    private void Refuse(string path, string why)
    {
        lock (_refused)
        {
            _refused.TryAdd(path, why);
        }
    }

    /// <summary>The digest of all <paramref name="extract"/> was bound to: what tells one binding of a file from another.</summary>
    /// <param name="extract">A bound extract.</param>
    public static string DigestOf(FileExtract extract)
    {
        var said = new StringBuilder();

        foreach (var reference in extract.References)
        {
            Work.Step();
            said.Append(CultureInfo.InvariantCulture, $"{reference.From}\0{reference.Kind}\0{reference.Name}\0{reference.Line}\0{reference.Arity}\0{reference.MakesNone}\0{string.Join('\u0001', reference.Targets ?? [])}\0{string.Join('\u0001', reference.Constructor ?? ["-"])}\n");
        }

        foreach (var edge in extract.Edges ?? [])
        {
            said.Append(CultureInfo.InvariantCulture, $"{edge.From}\0{edge.To}\0{edge.Kind}\0{edge.Line}\n");
        }

        foreach (var import in extract.Imports)
        {
            said.Append(CultureInfo.InvariantCulture, $"{import.Form}\0{import.Target}\0{import.Line}\0{import.TypeOnly}\n");
        }

        foreach (var mark in extract.Dynamic)
        {
            said.Append(CultureInfo.InvariantCulture, $"{mark.Line}\0{mark.Kind}\0{mark.Why}\n");
        }

        if (extract.Shape is { } shape)
        {
            foreach (var row in shape.Rows ?? [])
            {
                Work.Step();
                said.Append(CultureInfo.InvariantCulture, $"{row.Name}\0{row.Digest}\0{string.Join('\u0001', row.Of)}\n");
            }

            said.Append(CultureInfo.InvariantCulture, $"{shape.Rows is null}\0{string.Join('\u0001', shape.Takes)}\0{string.Join('\u0001', shape.Stars ?? [])}\0{string.Join('\u0001', shape.Through ?? [])}\0{string.Join('\u0001', (shape.Modules ?? new Dictionary<string, string>()).Select(module => $"{module.Key}\u0002{module.Value}"))}\n");
        }

        return FileContentHash.HalfOf(FileContentHash.OfText(said.ToString()));
    }

    /// <summary>Has each of <paramref name="unled"/>, which no configuration the compiler looks for includes, asked by the one other that does; else says why it is not bound.</summary>
    private async Task LeadAsync(IReadOnlyList<string> unled, Dictionary<string, (FileExtract?, string?)> bound, CancellationToken cancellationToken)
    {
        if (unled.Count == 0)
        {
            return;
        }

        var configurations = new TypeScriptConfigurations(
            Work.Each(entries.Keys).Where(TypeScriptConfigurations.IsOther),
            async (configuration, token) =>
            {
                try
                {
                    var listing = await server.FilesOfAsync(files.FullOf(configuration), token).ConfigureAwait(false);

                    var listed = listing.Files.Select(files.PathOf).OfType<string>().ToHashSet(StringComparer.Ordinal);

                    // One with an error of its own lists files all the same, but what it extends may be gone and its options with it: no file is led to such a one. An error in the
                    // code of a file it lists, which stands from the root as the compiler runs there, says nothing of it.
                    return listing.Said is { } said && !(listing.Faulty.Count > 0 && listing.Faulty.All(file => file is not null && listed.Contains(files.PathOf(file) ?? PathContainment.Forward(file))))
                        ? (null, TypeScriptServer.Unread(files.FullOf(configuration), said).Message.TrimEnd('.'))
                        : (listed, null);
                }
                catch (ToolServerException ex)
                {
                    return (null, ex.Message.TrimEnd('.'));
                }
            });
        var led = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var path in unled)
        {
            var (configuration, why) = await configurations.OfAsync(path, cancellationToken).ConfigureAwait(false);

            // One no configuration includes needs none: the compiler makes it a project of its own, as an editor shows it, by what its package says its modules are.
            if (configurations.Alone.Contains(path))
            {
                _projectless.Add(path);
            }
            else if (configuration is null)
            {
                bound[path] = (null, why);
            }
            else
            {
                (led.TryGetValue(configuration, out var held) ? held : led[configuration] = []).Add(path);
            }
        }

        foreach (var (configuration, paths) in led)
        {
            await server.OpenByAsync(files.FullOf(configuration), paths.Select(files.FullOf), cancellationToken).ConfigureAwait(false);

            foreach (var path in paths)
            {
                _configurationOf[path] = files.FullOf(configuration);
            }
        }

        // The compiler goes by its own rules from one configuration to those it references, which may not come to this one.
        foreach (var (configuration, paths) in led)
        {
            foreach (var path in paths)
            {
                if (await server.ConfigurationOfAsync(files.FullOf(path), cancellationToken).ConfigureAwait(false) is null)
                {
                    _configurationOf.Remove(path);
                    bound[path] = (null, $"'{configuration}' includes it, and no tsconfig.json the compiler looks for from it leads there - name '{configuration}' in the \"references\" of the nearest tsconfig.json above it");
                }
            }
        }
    }

    /// <summary>
    /// Has each of <paramref name="unled"/>, components no file the compiler compiles imports, asked by the configuration Vue's tools say includes it: the
    /// compiler itself knows a component by what imports it alone. Else says why it is not bound.
    /// </summary>
    private async Task LeadComponentsAsync(IReadOnlyList<string> unled, Dictionary<string, (FileExtract?, string?)> bound, CancellationToken cancellationToken)
    {
        foreach (var path in unled.Where(path => files.ComponentAt(path)!.Configuration is null))
        {
            bound[path] = (null, files.ComponentAt(path)!.Why);
        }

        foreach (var led in unled.Where(path => !bound.ContainsKey(path)).GroupBy(path => files.ComponentAt(path)!.Configuration!, StringComparer.Ordinal))
        {
            List<string> shown = [.. led.Select(files.ShownOf)];
            await server.OpenByAsync(files.FullOf(led.Key), shown, cancellationToken, shown).ConfigureAwait(false);

            foreach (var path in led)
            {
                if (await server.ConfigurationOfAsync(files.ShownOf(path), cancellationToken).ConfigureAwait(false) is null)
                {
                    bound[path] = (null, $"'{led.Key}' includes it as Vue's tools read it, and the compiler does not: it includes no file of TypeScript's in the component's folder - have its \"include\" name '**/*.ts' there too");
                }
            }
        }
    }

    /// <summary>
    /// Has the compiler find each module <paramref name="paths"/> name, and those the files found name in turn, where the graph reads it
    /// (<see cref="TypeScriptSources"/>), before anything is asked of what one gives: a type of one is told through every file between. A file an
    /// earlier bind asked is not gone into again. A step each file and each module's name.
    /// </summary>
    /// <remarks>A file that imports a package of the tree's own found nowhere, or by another manifest than the tree's, is refused (<see cref="_refused"/>): its own project's, and no other's.</remarks>
    private async Task FollowAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (led is not null)
        {
            await _sources.RestoreAsync(led, cancellationToken).ConfigureAwait(false);
        }

        var met = new HashSet<string>(paths, StringComparer.Ordinal);
        var behind = new Queue<string>();

        for (var wave = paths; wave.Count > 0;)
        {
            var asking = new List<(string From, JsSite Site, Task<IReadOnlyList<TypeScriptPlace>> Answer)>();

            foreach (var path in wave)
            {
                await OpenAsync(path, cancellationToken).ConfigureAwait(false);
            }

            foreach (var path in wave)
            {
                if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { EndsLinesApart: false } file && await OpenAsync(path, cancellationToken).ConfigureAwait(false))
                {
                    asking.AddRange(file.Asked.Sites.Where(site => site.Site.Role == JsSiteRole.Module).Select(site => (path, site.Site, DeclaredAsync(file, site.Site.At, false, cancellationToken))));
                }
            }

            await Task.WhenAll(asking.Select(one => one.Answer)).ConfigureAwait(false);
            var next = new List<string>();

            foreach (var (from, site, answer) in asking)
            {
                Work.Step();
                var places = _modules[(from, site.At)] = await answer.ConfigureAwait(false);

                if (!places.Any(place => files.Stands(place.File)) && await _sources.WhyUnfoundAsync(site.Name, cancellationToken).ConfigureAwait(false) is { } unfound)
                {
                    Refuse(from, $"'{from}' imports '{site.Name}', {unfound.Why}");
                    (_unbuilt.TryGetValue(from, out var unbuilt) ? unbuilt : _unbuilt[from] = []).Add(ImportOf(from, unfound.Manifest, site));
                }
                else if (!places.Any(place => files.Stands(place.File)) && site.Name.Length > 0 && !IsOther(from, site.Name))
                {
                    foreach (var looked in site.Name[0] switch { '.' => [Whole(files.FullOf(from), site.Name)], '#' => [site.Name], _ => await MappedAsync(from, site.Name, cancellationToken).ConfigureAwait(false) })
                    {
                        Outsider(looked, from, package: false, unfound: true);
                    }
                }

                // The compiler takes a component as the file it is shown alone: one it answers by its own path, or by a declaration of every one ('*.vue'), it found no module of.
                if ((WrittenIn(from, site.Name) is { } written ? files.ComponentAt(written) is not null : places.Any(place => files.IsComponentItself(place.File))) && !places.Any(place => files.IsShownComponent(place.File)))
                {
                    Refuse(from, $"'{from}' imports '{site.Name}', which the compiler finds no module of by the rules its configuration names modules by - set \"moduleResolution\" to \"bundler\", as Vue's own configurations do");
                }

                foreach (var place in places.Where(place => files.Stands(place.File)))
                {
                    var shown = await _sources.LeadAsync(place.File, cancellationToken).ConfigureAwait(false);

                    if (_sources.Unlike(place.File) is { } unlike)
                    {
                        Refuse(from, $"'{from}' imports '{site.Name}', and {unlike}");
                    }

                    if ((_sources.Of(place.File) ?? (files.IsHere(place.File) ? files.PathOf(place.File) : null)) is { } called && files.IsLinked(called) && IsPackage(site.Name))
                    {
                        _named[site.Name] = called;
                    }

                    if (_sources.Of(place.File) is var source && (source is not null || (files.PathOf(place.File) is { } stands && !(files.IsHere(place.File) && files.IsLinked(stands)))))
                    {
                        Outsider(place.File, from, IsPackage(site.Name), source);

                        if (source is null)
                        {
                            behind.Enqueue(place.File);
                        }
                    }

                    if ((source ?? files.PathOf(place.File)) is { } found && files.IsLinked(found) && (shown || led is null) && met.Add(found))
                    {
                        next.Add(found);
                    }
                }
            }

            next.AddRange((await BehindAsync(behind, cancellationToken).ConfigureAwait(false)).Where(path => led is null && files.IsLinked(path) && met.Add(path)));
            wave = next;
        }
    }

    /// <summary>Opens the file at <paramref name="path"/> as it was read, once; whether there is one.</summary>
    private async Task<bool> OpenAsync(string path, CancellationToken cancellationToken)
    {
        // A component the project's Vue tools make nothing of is none the compiler can be shown.
        if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { } file || (file.Made is null && VueExtractor.IsComponent(path)))
        {
            return false;
        }

        if (_open.Add(path))
        {
            server.Open(files.ShownOf(path), file.Showing, file.Made?.Extension);
        }

        return true;
    }

    /// <summary>The file bound: every name asked at once, each answered as the compiler comes to it.</summary>
    private async Task<FileExtract> BoundAsync(TypeScriptFile file, CancellationToken cancellationToken)
    {
        // Asked all at once, for the compiler to answer each as it comes to it; what an answer is of is read one after the other.
        await OpenAsync(file.Path, cancellationToken).ConfigureAwait(false);
        var told = file.Asked.Sites.Select(site => site.Site.Role == JsSiteRole.Mocked ? null : DeclaredAsync(file, site.Site.At, site.Site.Role == JsSiteRole.MemberCall, cancellationToken)).ToList();
        await Task.WhenAll(told.OfType<Task>()).ConfigureAwait(false);
        var answers = new List<IReadOnlyList<CodePlace>?>(told.Count);

        for (var at = 0; at < told.Count; at++)
        {
            var site = file.Asked.Sites[at].Site;
            answers.Add(told[at] is { } one ? await PlacesAsync(file, site.At, site.Role == JsSiteRole.MemberCall, await one.ConfigureAwait(false), [], cancellationToken).ConfigureAwait(false) : null);
        }

        var references = new List<ExtractReference>();
        var edges = new List<ExtractEdge>();
        var imports = file.Asked.Extract.Imports.ToList();
        var marks = file.Asked.Extract.Dynamic.Where(mark => mark.Kind is not (JsReading.FunctionValue or JsReading.AnyValue)).ToList();

        marks.AddRange((_libraryTests.GetValueOrDefault(file.Path) ?? []).Select(at => new ExtractDynamic(file.Text.LineIndex.LineAt(at), "what is called here with a title and a function is a library's, and nothing leads from it to a test framework: read as a test whose title is not told, so all of its group or its file is run", LibraryTest)));

        // The rule an element is styled by is told by its name, which no compiler reads.
        references.AddRange(file.Asked.Extract.References.Where(reference => reference.Styles));

        // A test a function declares is run by what calls that function, as the reading says; every other reference is the compiler's to say.
        references.AddRange(file.Asked.Extract.References
            .Where(reference => reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: not null })
            .Select(reference => reference with { Targets = [reference.Qualifier!.Name!.Whole()] }));

        // The lines a call on them is bound to a value that holds a function, and to no function.
        var held = new HashSet<int>();

        for (var at = 0; at < answers.Count; at++)
        {
            Work.Step();
            var (site, from) = file.Asked.Sites[at];

            if (site.Role is JsSiteRole.Call or JsSiteRole.MemberCall && (answers[at] ?? []).Any(place => files.Places.PathOf(place.File) is not null && !files.Places.NodesAt(place).Any(IsRun)))
            {
                held.Add(site.Line);
            }

            switch (site.Role)
            {
                case JsSiteRole.Mocked:
                    marks.Add(new ExtractDynamic(site.Line, $"the module a test runner's mock names, '{ExtractText.Whole(site.Name)}', is a string to the compiler, and bound to nothing", Mocked));
                    break;

                case JsSiteRole.Module:
                    Import(file, site, answers[at], imports, marks);
                    break;

                default:
                    var made = references.Count;
                    await ReferAsync(file, site, from!, answers[at], references, edges, marks, cancellationToken).ConfigureAwait(false);
                    Loaded(file.Asked, site.At, references, made);
                    break;
            }
        }

        // A call through a function value, where the compiler binds one on that line to no function: to the local, the parameter or the field that holds it.
        marks.AddRange(file.Asked.Extract.Dynamic.Where(mark => mark.Kind == JsReading.FunctionValue && held.Contains(mark.Line)));

        foreach (var type in file.Asked.Extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type))
        {
            await AnswerAsync(file, type, references, edges, cancellationToken).ConfigureAwait(false);
        }

        if (file.GivesOn is { } gives)
        {
            await GiveAsync(file, gives, references, edges, cancellationToken).ConfigureAwait(false);
        }

        return (file.Asked.Extract with
        {
            Bound = true,
            References = references,
            Edges = edges.Count > 0 ? [.. edges.Distinct()] : null,
            Imports = [.. imports.Distinct()],
            Dynamic = [.. marks.Distinct().OrderBy(mark => mark.Line)],
        }).WithDigests(file.Whole);
    }

    /// <summary>
    /// Says of the references from <paramref name="from"/> on, made of the name at <paramref name="at"/>, what the reading says as the file is
    /// loaded: that each gives what it names a value there, or that a variable of the file is made of what it names.
    /// </summary>
    private static void Loaded(JsAsked asked, long at, List<ExtractReference> references, int from)
    {
        var past = references.Count;

        foreach (var variable in asked.Given.Contains(at) ? [] : asked.Made.GetValueOrDefault(at) ?? [])
        {
            for (var index = from; index < past; index++)
            {
                Work.Step();

                if (references[index].From != variable && references[index].Targets?.Contains(variable.Whole()) != true)
                {
                    references.Add(references[index] with { From = variable });
                }
            }
        }

        for (var index = from; index < past && asked.Given.Contains(at); index++)
        {
            references[index] = references[index] with { Gives = true };
        }
    }

    /// <summary>
    /// Links the component of <paramref name="file"/> to what its script names as all it is: its script's file's default export, or what its own gives out by name. Whatever takes the component
    /// takes it itself, and is run by a change of that one through it.
    /// </summary>
    private async Task GiveAsync(TypeScriptFile file, (int Line, int Character) gives, List<ExtractReference> references, List<ExtractEdge> edges, CancellationToken cancellationToken)
    {
        var component = file.Asked.Extract.Nodes.First(node => node.SubKind == VueExtractor.Component);
        var told = await ToldAsync(file.Path, server.DeclaredAtAsync(files.ShownOf(file.Path), gives.Line, gives.Character, false, cancellationToken)).ConfigureAwait(false);

        foreach (var place in await PlacesAsync(file, -1, false, told, [], cancellationToken).ConfigureAwait(false) ?? [])
        {
            Work.Step();
            var nodes = files.Places.NodesAt(place).ToList();

            if (nodes.Count == 0 && place.At > 0 && files.PathOf(place.File) is { } path && files.Held(path)?.Around(place.At) is { } around)
            {
                nodes.Add(around);
            }

            // A class the component is, is made as it is mounted.
            references.AddRange(nodes.Where(node => node.SubKind == "class").Select(node => new ExtractReference(component.Id, CodeEdgeKinds.References, node.Name, component.Start) { Targets = [node.Id.Whole()] }));
            edges.AddRange(nodes.Where(node => node.Id != component.Id).Select(node => new ExtractEdge(component.Id.Whole(), node.Id.Whole(), CodeEdgeKinds.Uses, component.Start)));
        }
    }

    /// <summary>
    /// Where what <paramref name="site"/> names is declared, each place in a file of the tree by its path there; its own place, of a
    /// name the file itself declares there, left out, and one in a file that is not there; null where the compiler finds nothing.
    /// </summary>
    private async Task<IReadOnlyList<CodePlace>?> AskAsync(TypeScriptFile file, JsSite site, CancellationToken cancellationToken)
    {
        await OpenAsync(file.Path, cancellationToken).ConfigureAwait(false);
        var called = site.Role == JsSiteRole.MemberCall;
        return await PlacesAsync(file, site.At, called, await DeclaredAsync(file, site.At, called, cancellationToken).ConfigureAwait(false), [], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the compiler answers of the name at <paramref name="at"/> of <paramref name="file"/>, which is open.</summary>
    private Task<IReadOnlyList<TypeScriptPlace>> DeclaredAsync(TypeScriptFile file, long at, bool called, CancellationToken cancellationToken)
    {
        if (_modules.TryGetValue((file.Path, at), out var answered))
        {
            return Task.FromResult(answered);
        }

        return file.Made is null ? AskedAsync(file.LineOf(at)) : EachAsync();

        Task<IReadOnlyList<TypeScriptPlace>> AskedAsync((int Line, int Character) place)
            => ToldAsync(file.Path, server.DeclaredAtAsync(files.ShownOf(file.Path), place.Line, place.Character, called, cancellationToken));

        async Task<IReadOnlyList<TypeScriptPlace>> EachAsync()
            => [.. (await Task.WhenAll(file.AskedAt(at).Select(AskedAsync)).ConfigureAwait(false)).SelectMany(places => places).Distinct()];
    }

    /// <summary>
    /// The places <paramref name="answered"/> of the name at <paramref name="at"/>, as <see cref="AskAsync"/> gives them. A member an
    /// object or a module is given whole the value of another name is no declaration of the graph's, and is what that name is, which is
    /// asked in its place: <c>module.exports = { size }</c>; where that is of no file of the tree, it is declared where it is written all the same (<c>size: Number</c>). The names followed so are <paramref name="followed"/>, none twice.
    /// </summary>
    private async Task<IReadOnlyList<CodePlace>?> PlacesAsync(TypeScriptFile file, long at, bool called, IReadOnlyList<TypeScriptPlace> answered, HashSet<(string Path, long At)> followed, CancellationToken cancellationToken)
    {
        var places = new List<CodePlace>();

        foreach (var place in answered)
        {
            Work.Step();

            if (!files.Stands(place.File))
            {
                continue;
            }

            if (files.PathOf(place.File) is not { } path)
            {
                places.Add(new CodePlace(place.File, 0));
                continue;
            }

            // One led to its source gives out what the source does, and holds nothing itself.
            if (_sources.Of(place.File) is { } source)
            {
                places.Add(new CodePlace(files.FullOf(source), 0));
                continue;
            }

            if (!files.IsLinked(path))
            {
                Outsider(place.File, file.Path, package: true);
                _endedIn.Enqueue(place.File);
                See(file.Path, files.IsHere(place.File) ? ExtractShape.At(path, string.Empty) : ExtractShape.Untold);
                places.Add(new CodePlace(place.File, 0));
                continue;
            }

            if (!files.IsHere(place.File))
            {
                Refuse(file.Path, $"'{file.Path}' takes '{path}' from the checkout around this tree ('{place.File}'), by no import that says so - install the packages in this tree as the project does");
                continue;
            }

            if (path == file.Path && file.At(place.Line, place.Character) == at)
            {
                continue;
            }

            var declaring = await files.ReadAsync(path, cancellationToken).ConfigureAwait(false);
            var stands = declaring is { EndsLinesApart: false } ? declaring.At(place.Line, place.Character) : null;

            var named = new CodePlace(files.FullOf(path), (int)(stands ?? -1));

            // Declarations written by hand for JavaScript beside them run nothing: what runs is there, where the compiler itself leads from the one to the other.
            if (path != file.Path && TypeScriptSources.DescribedBy(path).Any(files.IsLinked))
            {
                places.AddRange(await RunsAsync(file, at, path, cancellationToken).ConfigureAwait(false));
            }

            if (path != file.Path && declaring is not null && !TypeScriptImports.IsModule(path, declaring.Asked.Extract))
            {
                See(file.Path, ExtractShape.At(path, string.Empty));
            }

            if (stands is { } member && declaring!.Asked.Shapes.Given.TryGetValue(member, out var value) && !files.Places.NodesAt(named).Any() && followed.Add((path, member)))
            {
                await OpenAsync(path, cancellationToken).ConfigureAwait(false);
                var of = await PlacesAsync(declaring, value, called, await DeclaredAsync(declaring, value, called, cancellationToken).ConfigureAwait(false), followed, cancellationToken).ConfigureAwait(false);
                places.AddRange(of ?? []);

                // One given what no file of the tree declares, as a prop its type (size: Number), is declared where it is written.
                if (of?.Any(one => files.PathOf(one.File) is { } known && files.IsLinked(known)) != true)
                {
                    places.Add(named);
                }
            }
            else
            {
                places.Add(named);
            }
        }

        return answered.Count > 0 ? places : null;
    }

    /// <summary>
    /// The code the name at <paramref name="at"/> of <paramref name="file"/> runs, where the declaration it is bound to stands at <paramref name="declared"/>, one for JavaScript of the tree beside it. That
    /// JavaScript is taken whole: no import of the file names it.
    /// </summary>
    private async Task<List<CodePlace>> RunsAsync(TypeScriptFile file, long at, string declared, CancellationToken cancellationToken)
    {
        var runs = new List<CodePlace>();

        foreach (var (line, character) in file.Made is null ? [file.LineOf(at)] : file.AskedAt(at))
        {
            foreach (var place in await ToldAsync(file.Path, server.SourceAtAsync(files.ShownOf(file.Path), line, character, cancellationToken)).ConfigureAwait(false))
            {
                Work.Step();

                if (files.PathOf(place.File) is { } path && path != declared && path != file.Path && files.IsHere(place.File) && files.IsLinked(path)
                    && await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { EndsLinesApart: false } holds)
                {
                    See(file.Path, ExtractShape.At(path, string.Empty));
                    runs.Add(new CodePlace(files.FullOf(path), (int)(holds.At(place.Line, place.Character) ?? -1)));
                }
            }
        }

        return [.. runs.Distinct()];
    }

    /// <summary>The file of the tree whose whole path the file at <paramref name="from"/> writes as <paramref name="name"/>, from its own folder; null where it writes none.</summary>
    private string? WrittenIn(string from, string name)
        => name.StartsWith('.') && CodeGraphIds.Clean(CodeGraphIds.In(TypeScriptProjects.FolderOf(from), name)) is var named && entries.ContainsKey(named) ? named : null;

    /// <summary>The file a module's name is of, imported; one outside the tree is nothing's, and one the compiler finds nothing of is said.</summary>
    private void Import(TypeScriptFile file, JsSite site, IReadOnlyList<CodePlace>? places, List<ExtractImport> imports, List<ExtractDynamic> marks)
    {
        // A style sheet, an image or a component of another language is no module of the compiler's; the path the code writes whole is the file.
        if (IsOther(file.Path, site.Name))
        {
            imports.Add(new ExtractImport(CodeImportForms.Relative, site.Name, site.Line) { TypeOnly = site.TypeOnly });
            return;
        }

        if (places is null or { Count: 0 })
        {
            marks.Add(new ExtractDynamic(site.Line, $"the compiler finds no declaration of the module '{ExtractText.Whole(site.Name)}', so what the file takes of it is bound to nothing", TypeScriptImports.Unfound));
            return;
        }

        marks.AddRange(Unread(site, places));

        foreach (var path in places.Select(place => files.Places.PathOf(place.File)).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            imports.Add(ImportOf(file.Path, path, site));
        }
    }

    /// <summary>
    /// Whether <paramref name="name"/>, as the file at <paramref name="from"/> writes it, is a file of the tree the compiler is shown nothing of: one of another language, as a style sheet or an
    /// image, or a component Vue's tools make nothing of.
    /// </summary>
    private bool IsOther(string from, string name)
        => WrittenIn(from, name) is { } written && (!TypeScriptProjects.IsCode(written) || (VueExtractor.IsComponent(written) && files.ComponentAt(written) is null));

    /// <summary>The import the file at <paramref name="from"/> writes as <paramref name="site"/>, of the file at <paramref name="path"/>.</summary>
    private static ExtractImport ImportOf(string from, string path, JsSite site)
        => new(CodeImportForms.Relative, PathContainment.Forward(Path.GetRelativePath("/" + TypeScriptProjects.FolderOf(from), "/" + path)), site.Line) { TypeOnly = site.TypeOnly };

    /// <summary>A mark for each file of the repository's among <paramref name="places"/> the graph does not read, and which nothing leads from to its source: what it declares is another file's, which none here says.</summary>
    private IEnumerable<ExtractDynamic> Unread(JsSite site, IReadOnlyList<CodePlace> places)
        => places.Select(place => place.File).Distinct(StringComparer.Ordinal)
            .Where(file => files.PathOf(file) is { } path && !files.IsLinked(path))
            .Select(file => new ExtractDynamic(site.Line, files.IsHere(file)
                ? $"'{ExtractText.Whole(site.Name)}' is found in '{files.PathOf(file)}', which the graph does not read, and nothing says which file it is made from - have its build write one source map each (\"declarationMap\": true), or lead the tsconfig to its sources by \"references\" or \"paths\""
                : $"'{ExtractText.Whole(site.Name)}' is found in '{file}', of the checkout around this tree, and the tree reads no '{files.PathOf(file)}' - install and build the packages in this tree as the project does", CodeGraphResolverMarks.Unplaced));

    /// <summary>What <paramref name="site"/>, in the code of <paramref name="from"/>, is bound to: a reference, an edge where it gives a member, or a mark where the compiler binds it to nothing.</summary>
    private async Task ReferAsync(TypeScriptFile file, JsSite site, QualifiedName from, IReadOnlyList<CodePlace>? places, List<ExtractReference> references, List<ExtractEdge> edges, List<ExtractDynamic> marks, CancellationToken cancellationToken)
    {
        if (places is null)
        {
            // What an untyped literal calls its function is a name of its own.
            if (site.Role == JsSiteRole.Given)
            {
                return;
            }

            // An attribute no prop is named by goes to the component's element.
            if (site is { Markup: true, Member: true })
            {
                return;
            }

            var name = ExtractText.Whole(site.Name);

            if (!site.Member && (name == "this" || JsSites.IsInnate(name)))
            {
                return;
            }

            marks.Add(site.Member
                ? new ExtractDynamic(site.Line, $"the compiler binds the member '{name}' to nothing: what it is of has no type it knows", JsReading.AnyValue)
                : new ExtractDynamic(site.Line, $"the compiler finds no declaration of '{name}'", Undeclared));
            return;
        }

        // An element of the platform, and what its attributes are named by, is no code of anyone's.
        if (site.Markup && places.All(place => files.PathOf(place.File) is null))
        {
            return;
        }

        if (site is { Markup: true, Member: false })
        {
            places = await RegisteredAsync(file, site, places, marks, cancellationToken).ConfigureAwait(false);
        }

        var (told, unheld) = files.Places.Bound(new ExtractReference(from, CodeEdgeKinds.Uses, ExtractText.Whole(site.Name), site.Line) { Arity = site.Arity }, places, place => files.PathOf(place.File) is null ? OutsideOf(place.File, site.Name) : null);
        marks.AddRange(Unread(site, places));
        var nodes = places.SelectMany(files.Places.NodesAt).DistinctBy(node => node.Id).ToList();
        var targets = told.Targets!.ToHashSet(StringComparer.Ordinal);

        // A declaration with no node of its own is part of the one it is written in: a member of a type written in place, a local.
        var within = new List<ExtractNode>();

        foreach (var place in unheld)
        {
            if (files.PathOf(place.File) is not { } path || await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { } declaring || place.At == 0)
            {
                continue;
            }

            if (place.At > 0 && declaring.Around(place.At) is { } around)
            {
                if (path != file.Path || around.Id != from)
                {
                    targets.Add(around.Id.Whole());
                    nodes.Add(around);
                    within.Add(around);
                }
            }
            else if (path != file.Path)
            {
                marks.Add(new ExtractDynamic(site.Line, $"'{ExtractText.Whole(site.Name)}' is declared in '{path}', where the graph holds no node of it", CodeGraphResolverMarks.Unplaced));
            }
        }

        if (site.Role == JsSiteRole.Given)
        {
            // A member written inside a type that gives it no node is the type's, to which a call of it is linked.
            foreach (var member in nodes.Where(node => IsMemberOfType(node) && node.Id != from).Concat(within.Where(node => node.Kind == CodeNodeKinds.Type)))
            {
                edges.Add(new ExtractEdge(member.Id.Whole(), from.Whole(), CodeEdgeKinds.Dispatches, site.Line));
                targets.Remove(member.Id.Whole());
            }
        }

        if (targets.Count == 0)
        {
            return;
        }

        // The compiler says a class is made where that declares no constructor of its own, and so it says of a function that is one: what it writes runs.
        var made = nodes.Where(node => node.SubKind == CodeSubKinds.Constructor)
            .Concat(site.Role != JsSiteRole.Make ? [] : places.SelectMany(ConstructorsAt))
            .Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal).ToList();
        var types = nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => node.Id.Whole()).ToList();
        var all = targets.Order(StringComparer.Ordinal).ToList();

        references.Add(site switch
        {
            // A value made is of its type, and runs the constructor written, or the one its type is given.
            { Role: JsSiteRole.Make } when types.Count > 0 || all.All(CodeGraphOutside.Is) => told with
            {
                Kind = CodeEdgeKinds.Instantiates,
                Targets = [.. all.Except(made, StringComparer.Ordinal)],
                Constructor = made.Count > 0 ? made : [.. all.Except(made, StringComparer.Ordinal)],
            },
            { Role: JsSiteRole.Call, Name: "constructor" } => told with { Kind = CodeEdgeKinds.Calls, Targets = made.Count > 0 ? made : all, Constructor = made.Count > 0 ? made : all },
            { Role: JsSiteRole.Call or JsSiteRole.MemberCall or JsSiteRole.Make } => told with { Kind = CodeEdgeKinds.Calls, Targets = all },
            { Role: JsSiteRole.Extends or JsSiteRole.Implements } when types.Count > 0 || all.All(CodeGraphOutside.Is)
                => told with { Kind = site.Role == JsSiteRole.Extends ? CodeEdgeKinds.Inherits : CodeEdgeKinds.Implements, Targets = all, Arity = null },

            // A component is a value that is handed on to be mounted: what takes it runs it.
            { Erased: false } when nodes.Count > 0 && nodes.All(node => node.SubKind == VueExtractor.Component) => told with { Kind = CodeEdgeKinds.Uses, Targets = all, Arity = null },
            _ when types.Count > 0 && types.Count == all.Count => told with { Kind = CodeEdgeKinds.References, Targets = all, MakesNone = site.Erased || (site.Holding && nodes.All(node => node.SubKind == "class")), Arity = null },
            _ => told with { Kind = CodeEdgeKinds.Uses, Targets = all, Arity = null },
        });

        // The constructor a new runs is called, besides the type a value of is made.
        if (made.Count > 0 && references[^1] is { Kind: CodeEdgeKinds.Instantiates } making)
        {
            references.Add(making with { Kind = CodeEdgeKinds.Calls, Targets = made });
        }

        // A component handed on is named too, as what takes it makes one.
        if (!site.Erased && nodes.Count > 0 && nodes.All(node => node.SubKind == VueExtractor.Component) && references[^1] is { Kind: CodeEdgeKinds.Uses } mounted)
        {
            references.Add(mounted with { Kind = CodeEdgeKinds.References });
        }

        // A type a component's compiler makes code of is used as it runs, besides being named; so is a class code writes as a value, which what takes it may
        // make one of, or takes a static member of, which makes none and has run what the class does as it is evaluated.
        if ((site.Compiled || (!site.Erased && nodes.Any(node => node.SubKind == "class"))) && references[^1] is { Kind: CodeEdgeKinds.References } named)
        {
            references.Add(named with { Kind = CodeEdgeKinds.Uses, MakesNone = false });
        }
    }

    /// <summary>
    /// <paramref name="places"/>, what a component's tag is bound to, with what each stands for that is registered for every template by a declaration -
    /// <c>interface GlobalComponents { BaseButton: typeof BaseButton }</c>, in a file of the tree or in a generated one the graph does not hold -: a type to the compiler, and the component
    /// itself as the template runs. Which one is what the compiler says of the last name of each <c>typeof</c> the declaration writes; one that names none is marked.
    /// </summary>
    private async Task<IReadOnlyList<CodePlace>> RegisteredAsync(TypeScriptFile file, JsSite site, IReadOnlyList<CodePlace> places, List<ExtractDynamic> marks, CancellationToken cancellationToken)
    {
        var all = new List<CodePlace>();
        var generated = new HashSet<string>(StringComparer.Ordinal);

        foreach (var place in places)
        {
            Work.Step();

            if (files.PathOf(place.File) is not { } path || VueExtractor.IsComponent(path))
            {
                all.Add(place);
            }
            else if (files.IsLinked(path))
            {
                all.Add(place);

                if (place.At > 0 && files.Held(path) is { } declaring && RegisteringOf(declaring).NamesAt(place.At) is { } names)
                {
                    await OpenAsync(path, cancellationToken).ConfigureAwait(false);

                    if (!await LedAsync(declaring, names, at => DeclaredAsync(declaring, at, false, cancellationToken)).ConfigureAwait(false))
                    {
                        marks.Add(new ExtractDynamic(site.Line, $"'{ExtractText.Whole(site.Name)}' is registered for every template in '{path}' by a type that names no component of the repository or of a package - write it as 'typeof' the component", CodeGraphResolverMarks.Unplaced));
                    }
                }
            }
            else
            {
                generated.Add(place.File);
            }
        }

        if (generated.Count == 0)
        {
            return all;
        }

        // A place in a file the graph does not hold is no more than that file: where in it, the compiler says again.
        var led = new HashSet<string>(StringComparer.Ordinal);

        foreach (var place in (await DeclaredAsync(file, site.At, false, cancellationToken).ConfigureAwait(false)).Where(place => generated.Contains(place.File)))
        {
            Work.Step();

            if (!_generated.TryGetValue(place.File, out var declaring))
            {
                _generated[place.File] = declaring = await files.OutsideAsync(place.File, cancellationToken).ConfigureAwait(false);

                if (declaring is not null)
                {
                    server.Open(place.File, declaring.Showing);
                }
            }

            if (declaring?.At(place.Line, place.Character) is { } stands && RegisteringOf(declaring).NamesAt(stands) is { } names
                && await LedAsync(declaring, names, at => declaring.LineOf(at) is var (line, character) ? ToldAsync(file.Path, server.DeclaredAtAsync(place.File, line, character, false, cancellationToken)) : null!).ConfigureAwait(false))
            {
                led.Add(place.File);
            }
        }

        return [.. all, .. places.Where(place => generated.Contains(place.File) && !led.Contains(place.File))];

        async Task<bool> LedAsync(TypeScriptFile declaring, IReadOnlyList<long> names, Func<long, Task<IReadOnlyList<TypeScriptPlace>>> asking)
        {
            var found = false;
            var met = new HashSet<CodePlace>();
            var open = new Queue<CodePlace>();

            foreach (var at in names)
            {
                foreach (var place in await PlacesAsync(declaring, at, false, await asking(at).ConfigureAwait(false), [], cancellationToken).ConfigureAwait(false) ?? [])
                {
                    open.Enqueue(place);
                }
            }

            while (open.TryDequeue(out var place))
            {
                Work.Step();
                found = true;

                if (files.PathOf(place.File) is not { } path || !met.Add(place))
                {
                    continue;
                }

                // A name a module gives on, and declares nothing by, is what it is given on from.
                if (place.At > 0 && files.IsLinked(path) && !files.Places.NodesAt(place).Any() && files.Held(path) is { } giving && await OpenAsync(path, cancellationToken).ConfigureAwait(false)
                    && await PlacesAsync(giving, place.At, false, await DeclaredAsync(giving, place.At, false, cancellationToken).ConfigureAwait(false), [], cancellationToken).ConfigureAwait(false) is { Count: > 0 } on)
                {
                    foreach (var next in on)
                    {
                        open.Enqueue(next);
                    }
                }
                else
                {
                    all.Add(place);
                }
            }

            return found;
        }
    }

    /// <summary>The generated files components are registered in, read and open.</summary>
    private readonly Dictionary<string, TypeScriptFile?> _generated = new(StringComparer.Ordinal);

    private VueRegistering RegisteringOf(TypeScriptFile file) => _registering.TryGetValue(file.Path, out var held) ? held : _registering[file.Path] = new(file.Text);

    private readonly Dictionary<string, VueRegistering> _registering = new(StringComparer.Ordinal);

    /// <summary>Whether a call of <paramref name="node"/> runs code its declaration writes: a function's, a method's, a type's.</summary>
    private static bool IsRun(ExtractNode node) => node.Kind == CodeNodeKinds.Type || node.SubKind is "function" or "method" or "constructor";

    /// <summary>Whether <paramref name="node"/> is a member a value of its type has.</summary>
    private static bool IsMemberOfType(ExtractNode node) => node is { Kind: CodeNodeKinds.Member, Parent: not null, SubKind: not ("constructor" or "test" or "testGroup") } && !node.Modifiers.Contains("static", StringComparer.Ordinal);

    private static bool IsConstructor(ExtractNode node) => node.SubKind == CodeSubKinds.Constructor;

    /// <summary>The constructor the type declared at <paramref name="place"/> writes itself; none where it writes none, or no type is declared there.</summary>
    private IEnumerable<ExtractNode> ConstructorsAt(CodePlace place)
        => files.PathOf(place.File) is { } path && files.Held(path) is { } declaring
            ? files.Places.NodesAt(place).Where(node => node.Kind == CodeNodeKinds.Type).SelectMany(type => declaring.MembersOf(type.Id)).Where(IsConstructor)
            : [];

    /// <summary>
    /// What the members of the class <paramref name="type"/> override in the classes it extends, and what answers each member of
    /// the interfaces it, or one of them, implements: its own of that name, or the nearest of theirs - the language's own rule,
    /// over the bases the compiler bound. What one class inherits is worked out once and handed to those built on it, so the
    /// work is a step each member declared and each link made, however deep the classes go.
    /// </summary>
    /// <remarks>What a class is built on by a type or a value the compiler works out is asked of it at the end (<see cref="AskWorkedAsync"/>).</remarks>
    private async Task AnswerAsync(TypeScriptFile file, ExtractNode type, List<ExtractReference> references, List<ExtractEdge> edges, CancellationToken cancellationToken)
    {
        if (type.SubKind != "class")
        {
            return;
        }

        var held = await HeldAsync(file, type, cancellationToken).ConfigureAwait(false);

        // A class that writes no constructor runs the nearest one above it as a value of it is made, which no word of it says.
        if (held.Above.Constructors is { Count: > 0 } run && !file.MembersOf(type.Id).Any(IsConstructor))
        {
            edges.AddRange(run.Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal).Select(runs => new ExtractEdge(type.Id.Whole(), runs, CodeEdgeKinds.Calls, type.Start) { Initializes = true }));
        }

        foreach (var member in file.MembersOf(type.Id).Where(IsMemberOfType))
        {
            Work.Step();

            if (held.Above.Members.TryGetValue(member.Name, out var overridden))
            {
                references.Add(new ExtractReference(member.Id, CodeEdgeKinds.Overrides, member.Name, member.Start) { Targets = [overridden.Id.Whole()] });
            }

            foreach (var owed in held.Above.Owed.GetValueOrDefault(member.Name) ?? [])
            {
                edges.Add(new ExtractEdge(owed.Id.Whole(), member.Id.Whole(), CodeEdgeKinds.Dispatches, member.Start));
            }
        }

        foreach (var owed in held.Contracts)
        {
            Work.Step();

            if (held.Members.TryGetValue(owed.Name, out var answering))
            {
                edges.Add(new ExtractEdge(owed.Id.Whole(), answering.Id.Whole(), CodeEdgeKinds.Dispatches, type.Start));
            }
        }

        if ((held.OwesWorked || held.ExtendsWorked) && file.Built[type.Id].FirstOrDefault(built => built.Class) is { } built)
        {
            _worked.Add(new Worked(file, type, held, built));
        }
    }

    /// <summary>A class built on what the compiler alone works out - <c>implements Partial&lt;Repo&gt;</c>, <c>extends mixin(Base)</c>, or on a class or an interface that is.</summary>
    private sealed record Worked(TypeScriptFile File, ExtractNode Class, Held Held, JsBuilt Built);

    private readonly List<Worked> _worked = [];

    /// <summary>
    /// One name asked of a class so built: the member of it, or of one it owes, whose name it is, and whether it is asked of what the class
    /// extends, or of a type it implements.
    /// </summary>
    private sealed record WorkedName(Worked Of, ExtractNode Member, bool Above, int Line, int Character);

    /// <summary>
    /// Asks the compiler, of each class built on what it alone works out, which member of that each of the class's answers: by its name, on
    /// <c>super</c> and on a value of each type the class implements, in a method the compiler is shown at the class's end. It is the last thing asked, for
    /// it moves what stands after it on its line. A step each member the class has, its bases' with its own, as the compiler itself takes to
    /// check that the class is what it says.
    /// </summary>
    private async Task AskWorkedAsync(Dictionary<string, (FileExtract? Extract, string? Why)> bound, CancellationToken cancellationToken)
    {
        var asked = new List<WorkedName>();
        var put = new Dictionary<string, Dictionary<int, List<(int From, int To, int Moved)>>>(StringComparer.Ordinal);
        var added = new Dictionary<string, (List<ExtractReference> References, List<ExtractEdge> Edges, List<ExtractDynamic> Marks)>(StringComparer.Ordinal);

        foreach (var classes in _worked.GroupBy(one => one.File))
        {
            var (file, shown, copied) = (classes.Key, new StringBuilder(), 0L);
            added[file.Path] = ([], [], []);

            // What Vue's tools make of a component is shown as they make it, so nothing is asked of a class in one that they do not write.
            if (file.Made is not null)
            {
                added[file.Path].Marks.AddRange(classes.Select(one => new ExtractDynamic(one.Class.Start, $"'{one.Class.Name}', a class in a component, is built on a type or a value the compiler works out: which of its members answer that is not asked", CodeGraphResolverMarks.Unplaced)));
                continue;
            }

            var inserted = put[file.Path] = [];

            foreach (var one in classes.OrderBy(one => one.Built.Close))
            {
                Work.Step();
                var (line, character) = file.LineOf(one.Built.Close);
                var on = inserted.TryGetValue(line, out var before) ? before : inserted[line] = [];
                var moved = on.Count > 0 ? on[^1].Moved : 0;
                var from = character + moved;
                var text = Asking(one, line, from, asked);
                shown.Append(file.Text.Slice(copied, one.Built.Close)).Append(text);
                copied = one.Built.Close;
                on.Add((from, from + text.Length, moved + text.Length));

                if (one.Held is { OwesWorked: true, ExtendsWorked: true })
                {
                    added[file.Path].Marks.Add(new ExtractDynamic(one.Class.Start, $"'{one.Class.Name}' implements a type the compiler works out, on a base it works out: which of the base's members answer it is told by no name of the class", CodeGraphResolverMarks.Unplaced));
                }
            }

            server.Change(files.FullOf(file.Path), shown.Append(file.Text.Slice(copied, file.Text.Length)).ToString());
        }

        var answers = asked.Select(name => ToldAsync(name.Of.File.Path, server.DeclaredAtAsync(files.FullOf(name.Of.File.Path), name.Line, name.Character, called: false, cancellationToken))).ToList();
        await Task.WhenAll(answers).ConfigureAwait(false);

        for (var at = 0; at < asked.Count; at++)
        {
            var (name, (references, edges, _)) = (asked[at], added[asked[at].Of.File.Path]);

            foreach (var place in await answers[at].ConfigureAwait(false))
            {
                Work.Step();

                if (files.PathOf(place.File) is not { } path || !files.IsHere(place.File) || await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { EndsLinesApart: false } declaring
                    || Unmoved(put.GetValueOrDefault(path), place) is not { } character || declaring.At(place.Line, character) is not { } stands)
                {
                    continue;
                }

                IReadOnlyList<ExtractNode> answered = files.Places.NodesAt(new CodePlace(files.FullOf(path), (int)stands)) is { Count: > 0 } standing ? standing
                    : declaring.Around(stands) is { Kind: CodeNodeKinds.Type } around ? [around] : [];

                foreach (var node in answered.Where(node => IsMemberOfType(node) || node.Kind == CodeNodeKinds.Type).Where(node => node.Id != name.Member.Id))
                {
                    if (!name.Above)
                    {
                        edges.Add(new ExtractEdge(node.Id.Whole(), name.Member.Id.Whole(), CodeEdgeKinds.Dispatches, name.Of.Class.Start));
                    }
                    else if (name.Member.Parent != name.Of.Class.Id)
                    {
                        // One the class owes, which its base answers.
                        edges.Add(new ExtractEdge(name.Member.Id.Whole(), node.Id.Whole(), CodeEdgeKinds.Dispatches, name.Of.Class.Start));
                    }
                    else if (node.Parent is { } holder && declaring.Nodes.GetValueOrDefault(holder) is { SubKind: "class" })
                    {
                        references.Add(new ExtractReference(name.Member.Id, CodeEdgeKinds.Overrides, name.Member.Name, name.Member.Start) { Targets = [node.Id.Whole()] });
                    }
                    else
                    {
                        edges.Add(new ExtractEdge(node.Id.Whole(), name.Member.Id.Whole(), CodeEdgeKinds.Dispatches, name.Member.Start));
                    }
                }
            }
        }

        foreach (var (path, (references, edges, marks)) in added)
        {
            var extract = bound[path].Extract!;
            var told = extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Overrides).Select(Overridden).ToHashSet();

            bound[path] = (extract with
            {
                References = [.. extract.References, .. references.Where(reference => told.Add(Overridden(reference)))],
                Edges = (extract.Edges ?? []).Concat(edges).Distinct().ToList() is { Count: > 0 } all ? all : null,
                Dynamic = [.. extract.Dynamic.Concat(marks).Distinct().OrderBy(mark => mark.Line)],
            }, null);
        }

        static (QualifiedName From, string To) Overridden(ExtractReference reference) => (reference.From, string.Join('\u0001', reference.Targets ?? []));
    }

    /// <summary>The method that asks of <paramref name="one"/>, written to stand on the line <paramref name="line"/> from <paramref name="character"/> on, each name of it added to <paramref name="asked"/>.</summary>
    private static string Asking(Worked one, int line, int character, List<WorkedName> asked)
    {
        var types = one.Held.OwesWorked ? one.Built.Listed.Select(listed => listed.Written.ReplaceLineEndings(" ")).ToList() : [];
        var text = new StringBuilder(";__dssharness(").AppendJoin(", ", types.Select((type, at) => $"_{at}: {type}")).Append("){");

        foreach (var member in one.Held.ExtendsWorked ? one.File.MembersOf(one.Class.Id).Where(IsMemberOfType).Concat(one.Held.Contracts.Where(owed => !one.Held.Members.ContainsKey(owed.Name))) : [])
        {
            Name("super", member, above: true);
        }

        for (var at = 0; at < types.Count; at++)
        {
            foreach (var member in one.Held.Members.Values)
            {
                Name($"_{at}", member, above: false);
            }
        }

        return text.Append('}').ToString();

        void Name(string of, ExtractNode member, bool above)
        {
            Work.Step();
            var name = member.Name.TrimEnd('=');

            if (name.StartsWith('#'))
            {
                return;
            }

            text.Append(of).Append("[\"");
            asked.Add(new WorkedName(one, member, above, line, character + text.Length));
            text.Append(name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\"];");
        }
    }

    /// <summary>The character of its line <paramref name="place"/> stands at in the text the graph read, with none of <paramref name="put"/> on it; null of one in what was put. A step by halves to it.</summary>
    private static int? Unmoved(Dictionary<int, List<(int From, int To, int Moved)>>? put, TypeScriptPlace place)
    {
        if (put?.GetValueOrDefault(place.Line) is not { } on)
        {
            return place.Character;
        }

        var (low, high) = (0, on.Count);

        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = on[middle].From <= place.Character ? (middle + 1, high) : (low, middle);
        }

        return low == 0 ? place.Character : place.Character < on[low - 1].To ? null : place.Character - on[low - 1].Moved;
    }

    /// <summary>What a class holds: its members by name, its own before those it inherits, and the members of the interfaces it or a class it extends implements.</summary>
    /// <param name="Members">The nearest member of each name.</param>
    /// <param name="Owed">The interfaces' members, by name.</param>
    private sealed record Held(ImmutableDictionary<string, ExtractNode> Members, ImmutableDictionary<string, ImmutableList<ExtractNode>> Owed)
    {
        /// <summary>What nothing holds: what a class that extends none is built on.</summary>
        public static readonly Held Nothing = new(ImmutableDictionary.Create<string, ExtractNode>(StringComparer.Ordinal), ImmutableDictionary.Create<string, ImmutableList<ExtractNode>>(StringComparer.Ordinal));

        /// <summary>What the class it extends holds.</summary>
        public Held Above { get => field ?? Nothing; init; }

        /// <summary>The constructor a value of it is made by: its own, or the nearest above it where it writes none.</summary>
        public IReadOnlyList<ExtractNode> Constructors { get; init; } = [];

        /// <summary>The members of the interfaces it names itself, and of those they are built on.</summary>
        public IReadOnlyList<ExtractNode> Contracts { get; init; } = [];

        /// <summary>Whether it, or an interface it is built on, implements a type whose members only the compiler tells.</summary>
        public bool OwesWorked { get; init; }

        /// <summary>Whether it, or a class above it, extends a value whose members only the compiler tells.</summary>
        public bool ExtendsWorked { get; init; }
    }

    private readonly Dictionary<QualifiedName, Held> _held = [];

    /// <summary>What the class <paramref name="type"/> holds, each class above it worked out once, the farthest first.</summary>
    private async Task<Held> HeldAsync(TypeScriptFile file, ExtractNode type, CancellationToken cancellationToken)
    {
        var below = new Stack<(TypeScriptFile File, ExtractNode Class, List<ExtractNode> Contracts, bool Owes, bool Extends)>();
        var met = new HashSet<QualifiedName>();
        var above = Held.Nothing;

        for (var (at, node) = (file, type); ;)
        {
            if (_held.TryGetValue(node.Id, out var known))
            {
                above = known;
                break;
            }

            // A class that extends itself does not compile, and holds what it writes alone.
            if (!met.Add(node.Id))
            {
                break;
            }

            var built = (await BuiltOnAsync(at, cancellationToken).ConfigureAwait(false))[node.Id].ToList();
            var (contracts, owes) = await ContractsAsync(built.Where(one => !one.Extends || one.Node.SubKind != "class"), cancellationToken).ConfigureAwait(false);
            below.Push((at, node, contracts, owes || OwesWorked(at, node.Id), ExtendsWorked(at, node.Id)));

            if (built.FirstOrDefault(one => one.Extends && one.Node.SubKind == "class") is not { } extended || await files.ReadAsync(extended.Path, cancellationToken).ConfigureAwait(false) is not { } declaring)
            {
                break;
            }

            (at, node) = (declaring, extended.Node);
        }

        while (below.TryPop(out var one))
        {
            var (members, owed) = (above.Members.ToBuilder(), above.Owed.ToBuilder());

            // The first of a name is what the class declares it as, an overload's others its parts.
            foreach (var member in one.File.MembersOf(one.Class.Id).Where(IsMemberOfType).Reverse())
            {
                Work.Step();
                members[member.Name] = member;
            }

            foreach (var member in one.Contracts)
            {
                owed[member.Name] = (owed.GetValueOrDefault(member.Name) ?? []).Add(member);
            }

            var own = one.File.MembersOf(one.Class.Id).Where(IsConstructor).ToList();
            above = _held[one.Class.Id] = new Held(members.ToImmutable(), owed.ToImmutable()) { Constructors = own.Count > 0 ? own : above.Constructors, Above = above, Contracts = one.Contracts, OwesWorked = one.Owes, ExtendsWorked = one.Extends || above.ExtendsWorked };
        }

        return above;
    }

    /// <summary>Whether the node of <paramref name="type"/> lists a type whose members only the compiler tells: one worked out of others, by a type given types or an alias of more than its own members. Told once what it is built on is asked (<see cref="BuiltOnAsync"/>).</summary>
    private bool OwesWorked(TypeScriptFile file, QualifiedName type)
        => file.Built[type].SelectMany(built => built.Listed).Any(listed => _answered.GetValueOrDefault((file.Path, listed.Name)) is { Count: > 0 } places
            && (places.All(place => files.Places.PathOf(place.File) is null) ? listed.Arguments
                : !places.Any(place => files.Places.NodesAt(place).Any(node => node.Kind == CodeNodeKinds.Type) && !(files.Places.PathOf(place.File) is { } path && files.Held(path)!.Asked.Shapes.Worked.Contains(place.At)))));

    /// <summary>Whether the class of <paramref name="type"/> extends what no class of the tree nor of a package is by its name: a call's answer, a value.</summary>
    private bool ExtendsWorked(TypeScriptFile file, QualifiedName type)
        => file.Built[type].Any(built => built.Extends && (built.Named is not { } named
            || (_answered.GetValueOrDefault((file.Path, named)) is { Count: > 0 } places && places.Any(place => files.Places.PathOf(place.File) is not null) && !places.SelectMany(files.Places.NodesAt).Any(node => node.Kind == CodeNodeKinds.Type))));

    /// <summary>What the compiler answers of each name a type is built on, by its file and where it stands (<see cref="BuiltOnAsync"/>).</summary>
    private readonly Dictionary<(string Path, long At), IReadOnlyList<CodePlace>> _answered = [];

    /// <summary>The members of <paramref name="built"/> and of each interface they are built on, each interface's once; and whether one of those is built on a type whose members only the compiler tells.</summary>
    private async Task<(List<ExtractNode> Members, bool Worked)> ContractsAsync(IEnumerable<Built> built, CancellationToken cancellationToken)
    {
        var members = new List<ExtractNode>();
        var met = new HashSet<QualifiedName>();
        var open = new Queue<Built>(built);
        var worked = false;

        while (open.TryDequeue(out var one))
        {
            Work.Step();

            if (met.Add(one.Node.Id) && await files.ReadAsync(one.Path, cancellationToken).ConfigureAwait(false) is { } declaring)
            {
                members.AddRange(Work.Each(declaring.MembersOf(one.Node.Id)).Where(IsMemberOfType));

                foreach (var further in (await BuiltOnAsync(declaring, cancellationToken).ConfigureAwait(false))[one.Node.Id])
                {
                    open.Enqueue(further);
                }

                worked |= OwesWorked(declaring, one.Node.Id);
            }
        }

        return (members, worked);
    }

    /// <summary>What each type <paramref name="file"/> declares is built on, as the compiler binds it: asked once a file, whichever files are bound.</summary>
    private async Task<ILookup<QualifiedName, Built>> BuiltOnAsync(TypeScriptFile file, CancellationToken cancellationToken)
    {
        if (_built.TryGetValue(file.Path, out var held))
        {
            return held;
        }

        await OpenAsync(file.Path, cancellationToken).ConfigureAwait(false);
        var built = new List<(QualifiedName Type, Built On)>();

        foreach (var (site, from) in file.Asked.Sites.Where(site => site.Site.Role is JsSiteRole.Extends or JsSiteRole.Implements))
        {
            var places = _answered[(file.Path, site.At)] = await AskAsync(file, site, cancellationToken).ConfigureAwait(false) ?? [];

            foreach (var place in places)
            {
                if (files.PathOf(place.File) is { } path)
                {
                    built.AddRange(files.Places.NodesAt(place).Where(node => node.Kind == CodeNodeKinds.Type).Select(node => (from!, new Built(site.Role == JsSiteRole.Extends, path, node))));
                }
            }
        }

        return _built[file.Path] = built.ToLookup(one => one.Type, one => one.On);
    }

    /// <summary>The outside id of <paramref name="name"/> as <paramref name="file"/> declares it: of the package whose folder of <c>node_modules</c> holds it, or of TypeScript, which declares the language's own.</summary>
    private static string OutsideOf(string file, string name)
    {
        const string Modules = "/node_modules/";
        var path = PathContainment.Forward(file);
        var at = path.LastIndexOf(Modules, StringComparison.Ordinal);
        var parts = at < 0 ? [] : path[(at + Modules.Length)..].Split('/');
        var package = parts switch
        {
            [] => "typescript",
            [['@', ..] scope, var named, ..] => $"{scope}/{named}",
            [var named, ..] => named,
        };

        return CodeGraphOutside.Of(package.Replace(':', '_'), ExtractText.Whole(name));
    }
}
