using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Leads the compiler from a file it finds for a module's name to the tree's own source of it, where that file is not one the graph
/// links: a workspace's package a worktree finds in the main checkout, whose <c>node_modules</c> links it there, and what a package's build
/// makes of its sources (<c>dist/index.d.ts</c>). The compiler is shown, in place of that file, one that gives out all the source
/// does, so what is bound through it is bound to the source as it stands here, by the compiler. Nothing is written.
/// </summary>
/// <param name="server">The compiler, shown and asked.</param>
/// <param name="files">The tree's files.</param>
/// <param name="entries">Every file of the tree.</param>
internal sealed class TypeScriptSources(TypeScriptServer server, TypeScriptFiles files, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
{
    /// <summary>What a source's file may end with, the declarations of one last.</summary>
    private static readonly string[] Sources = [".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs", ".d.ts", ".d.mts", ".d.cts"];

    /// <summary>What a build writes of a source, a longer ending before the one it holds.</summary>
    private static readonly string[] Written = [".d.ts", ".d.mts", ".d.cts", ".js", ".mjs", ".cjs", ".jsx"];

    /// <summary>The members of a manifest that say which file a name of the package finds.</summary>
    private static readonly string[] Entries = ["name", "exports", "imports", "main", "module", "types", "typings", "typesVersions", "type"];

    private static readonly Regex Default = LinearRegex.Compile(@"\bdefault\b");
    private static readonly Regex Exports = LinearRegex.Compile(@"^[ \t]*(?:export\b|import\s*[^\s(.])", RegexOptions.Multiline);
    private static readonly Regex Assigned = LinearRegex.Compile(@"^[ \t]*export\s*=", RegexOptions.Multiline);

    /// <summary>The tree's path of the source each file found is led to, by the file as the compiler writes it; null of one with none.</summary>
    private readonly Dictionary<string, string?> _led = new(StringComparer.Ordinal);

    private readonly Dictionary<string, (string Out, string Root, HashSet<string> Files)?> _made = new(StringComparer.Ordinal);

    /// <summary>What is said of each package's manifest asked that names other files than where the package is installed; null of one that names the same.</summary>
    private readonly Dictionary<string, string?> _unlike = new(StringComparer.Ordinal);

    private readonly Dictionary<string, string> _unlikeOf = new(StringComparer.Ordinal);

    /// <summary>Why which file of its package <paramref name="file"/> is here is not told, after its name; null where it is.</summary>
    /// <param name="file">A file led to its source (<see cref="LeadAsync"/>).</param>
    public string? Unlike(string file) => _unlikeOf.GetValueOrDefault(file);

    /// <summary>The source maps that may stand beside the file at <paramref name="path"/>, one of its own first.</summary>
    /// <param name="path">A file a build wrote.</param>
    public static IEnumerable<string> MapsOf(string path)
        => Written.FirstOrDefault(end => path.EndsWith(end, StringComparison.OrdinalIgnoreCase)) is { } ending && path[..^ending.Length] is var bare
            ? new[] { $"{path}.map", $"{bare}.js.map", $"{bare}.mjs.map", $"{bare}.cjs.map" }.Distinct(StringComparer.Ordinal) : [];

    /// <summary>Whether the file at <paramref name="path"/> is passed over for another of <paramref name="files"/> its name finds first, as what a build wrote beside its source is.</summary>
    /// <param name="path">A file's path.</param>
    /// <param name="files">The files there.</param>
    public static bool IsHidden(string path, Func<string, bool> files)
        => Sources.OrderByDescending(end => end.Length).FirstOrDefault(end => path.EndsWith(end, StringComparison.OrdinalIgnoreCase)) is { } ending && Rank(ending) is var rank
            && Sources.Where(end => Rank(end) < rank).Any(end => files(path[..^ending.Length] + end));

    /// <summary>The files of JavaScript the declarations at <paramref name="path"/> may be written for, by where they stand: none of any other file.</summary>
    /// <param name="path">A path.</param>
    public static IEnumerable<string> DescribedBy(string path)
        => new[] { (Declares: ".d.ts", Runs: new[] { ".js", ".jsx" }), (Declares: ".d.mts", Runs: [".mjs"]), (Declares: ".d.cts", Runs: [".cjs"]) }
            .Where(kind => path.EndsWith(kind.Declares, StringComparison.OrdinalIgnoreCase)).SelectMany(kind => kind.Runs.Select(ending => path[..^kind.Declares.Length] + ending));

    private static int Rank(string ending) => ending switch { ".ts" or ".mts" or ".cts" => 0, ".tsx" => 1, ".d.ts" or ".d.mts" or ".d.cts" => 2, ".jsx" => 4, _ => 3 };

    /// <summary>Whether a file of <paramref name="text"/> may declare what no import of it says: it is no module, or one that declares in another's name or to the program.</summary>
    /// <param name="text">What it holds.</param>
    public static bool SpeaksToAll(string text) => !Exports.IsMatch(text) || Global.IsMatch(text);

    private static readonly Regex Global = LinearRegex.Compile(@"\bdeclare\s+(?:global\b|module\b)");

    /// <summary>What a module's name that names <paramref name="path"/>, a full path with or without its ending, may find: the compiler tries each.</summary>
    /// <param name="path">What the name says, from the file that writes it.</param>
    public static IEnumerable<string> TriedOf(string path)
    {
        var bare = Sources.OrderByDescending(end => end.Length).FirstOrDefault(end => path.EndsWith(end, StringComparison.OrdinalIgnoreCase)) is { } ending ? path[..^ending.Length] : path;

        return new[] { path, $"{path}/package.json" }.Concat(new[] { path, bare }.Distinct(StringComparer.Ordinal).SelectMany(one => Sources.Select(end => one + end))).Concat(Sources.Select(end => $"{path}/index{end}")).Distinct(StringComparer.Ordinal);
    }

    /// <summary>Has each file <paramref name="led"/> names, by its source, led to it again, where that is still one of the tree's: what an earlier bind of the tree found, its texts as they stand now.</summary>
    /// <param name="led">Each file with its source, as <see cref="Of"/> gave it.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task RestoreAsync(IReadOnlyDictionary<string, string> led, CancellationToken cancellationToken)
    {
        foreach (var (file, source) in led.OrderBy(one => one.Key, StringComparer.Ordinal))
        {
            Work.Step();

            if (files.IsLinked(source) && files.PathOf(file) is { } path)
            {
                await ShowAsync(file, path, source, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The source <paramref name="file"/> is led to, by its path from the root; null where it is led to none.</summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    public string? Of(string file) => _led.GetValueOrDefault(file);

    /// <summary>
    /// Leads <paramref name="file"/>, one the compiler answered, to its source, where it is of the repository's and the graph links no
    /// file there; answers whether the compiler was shown anything new, by which what it answered before may be another.
    /// </summary>
    /// <param name="file">The file, as the compiler writes it.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task<bool> LeadAsync(string file, CancellationToken cancellationToken)
    {
        if (_led.ContainsKey(file) || files.PathOf(file) is not { } path || (files.IsHere(file) && files.IsLinked(path)))
        {
            return false;
        }

        Work.Step();
        var source = files.IsLinked(path) ? path : await SourceAsync(file, path, cancellationToken).ConfigureAwait(false);

        if (source is null)
        {
            _led[file] = null;
            return false;
        }

        await ShowAsync(file, path, source, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Shows the compiler <paramref name="file"/>, the tree's <paramref name="path"/>, as one that gives out <paramref name="source"/>.</summary>
    private async Task ShowAsync(string file, string path, string source, CancellationToken cancellationToken)
    {
        _led[file] = source;

        if (!files.IsHere(file))
        {
            await AlikeAsync(file, path, cancellationToken).ConfigureAwait(false);
        }

        server.Open(file, await GivingAsync(file, source, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>What <paramref name="file"/> is shown to hold: all <paramref name="source"/> gives out, in the form of a module it is.</summary>
    private async Task<string> GivingAsync(string file, string source, CancellationToken cancellationToken)
    {
        var text = await files.HeldAsync(source, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        var ending = Sources.OrderByDescending(end => end.Length).First(end => source.EndsWith(end, StringComparison.OrdinalIgnoreCase));
        var named = PathContainment.Forward(files.FullOf(source))[..^ending.Length] + ending switch { ".mts" or ".mjs" or ".d.mts" => ".mjs", ".cts" or ".cjs" or ".d.cts" => ".cjs", _ => ".js" };
        var from = JsonValue.Create(named).ToText();

        if (Assigned.IsMatch(text))
        {
            return $"import held = require({from});\nexport = held;\n";
        }

        // A script of CommonJS gives out what its module.exports is, whole.
        if (!Exports.IsMatch(text) && Path.GetExtension(file) is ".js" or ".cjs" or ".jsx")
        {
            return $"module.exports = require({from});\n";
        }

        return $"export * from {from};\n{(Default.IsMatch(text) ? $"export {{ default }} from {from};\n" : string.Empty)}";
    }

    /// <summary>
    /// The source of the file at <paramref name="path"/>, which the graph does not link, as what made it says: a source map beside it
    /// that names one file, or the project whose output folder it stands in, by what the compiler shows of it; null where neither does.
    /// </summary>
    private async Task<string?> SourceAsync(string file, string path, CancellationToken cancellationToken)
    {
        if (Written.FirstOrDefault(end => path.EndsWith(end, StringComparison.OrdinalIgnoreCase)) is not { } ending)
        {
            return null;
        }

        var bare = path[..^ending.Length];

        foreach (var map in MapsOf(path))
        {
            if (await files.BesideAsync(file, map, cancellationToken).ConfigureAwait(false) is { } text && Mapped(text) is { } from
                && CodeGraphIds.Clean(CodeGraphIds.In(TypeScriptProjects.FolderOf(path), from)) is var mapped && files.IsLinked(mapped))
            {
                return mapped;
            }
        }

        foreach (var folder in TypeScriptProjects.UpFrom(TypeScriptProjects.FolderOf(path)))
        {
            foreach (var configuration in Configurations[folder])
            {
                if (await MadeAsync(configuration, cancellationToken).ConfigureAwait(false) is { } made && bare.StartsWith(made.Out + "/", StringComparison.Ordinal))
                {
                    var source = CodeGraphIds.In(made.Root, bare[(made.Out.Length + 1)..]);

                    if (Sources.Select(end => source + end).FirstOrDefault(one => made.Files.Contains(one) && files.IsLinked(one)) is { } written)
                    {
                        return written;
                    }
                }
            }
        }

        return null;
    }

    private ILookup<string, string> Configurations => _configurations ??= Work.Each(entries.Keys)
        .Where(path => CodeGraphIds.FileName(path) is "tsconfig.json" or "jsconfig.json" || TypeScriptConfigurations.IsOther(path)).Order(StringComparer.Ordinal).ToLookup(TypeScriptProjects.FolderOf, StringComparer.Ordinal);

    private ILookup<string, string>? _configurations;

    /// <summary>The one source a source map names, from the map's own folder; null where it names several, as a bundle's does, or none.</summary>
    /// <param name="text">What the map holds.</param>
    public static string? Mapped(string text)
    {
        try
        {
            var map = JsonDepth.ParseDocument(text).RootElement;

            return map.ValueKind == JsonValueKind.Object && map.TryGetProperty("sources", out var sources) && sources.ValueKind == JsonValueKind.Array && sources.GetArrayLength() == 1
                && sources[0] is { ValueKind: JsonValueKind.String } source
                ? (map.TryGetProperty("sourceRoot", out var root) && root is { ValueKind: JsonValueKind.String } && root.GetString() is { Length: > 0 } at ? $"{at.TrimEnd('/')}/" : string.Empty) + source.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Where the project of <paramref name="configuration"/> writes its declarations, from which folder of sources, and the files it compiles; null where it says no folder, or does not read.</summary>
    private async Task<(string Out, string Root, HashSet<string> Files)?> MadeAsync(string configuration, CancellationToken cancellationToken)
    {
        if (_made.TryGetValue(configuration, out var held))
        {
            return held;
        }

        try
        {
            var shown = await server.ShownAsync(files.FullOf(configuration), cancellationToken).ConfigureAwait(false);
            var folder = TypeScriptProjects.FolderOf(configuration);
            var options = shown.TryGetProperty("compilerOptions", out var said) && said.ValueKind == JsonValueKind.Object ? said : (JsonPart?)null;
            var made = Option("declarationDir") ?? Option("outDir");
            var compiled = shown.TryGetProperty("files", out var listed) && listed.ValueKind == JsonValueKind.Array
                ? listed.EnumerateArray().Where(file => file.ValueKind == JsonValueKind.String).Select(file => At(file.GetString()!)).ToHashSet(StringComparer.Ordinal) : [];

            // With no rootDir the compiler takes the folder all its sources share, or the configuration's own where the project is one others reference.
            var root = Option("rootDir") ?? (options is { } composed && composed.TryGetProperty("composite", out var composite) && composite.ValueKind == JsonValueKind.True ? folder
                : Shared([.. compiled.Where(file => !file.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)).Select(TypeScriptProjects.FolderOf)]));
            return _made[configuration] = made is null ? null : (made, root, compiled);

            string? Option(string name) => options is { } from && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? At(value.GetString()!) : null;
            string At(string written) => CodeGraphIds.Clean(CodeGraphIds.In(folder, written)).TrimEnd('/');
        }
        catch (Exception ex) when (ex is JsonException or ToolServerException)
        {
            return _made[configuration] = null;
        }
    }

    /// <summary>The deepest folder that holds each of <paramref name="folders"/>.</summary>
    private static string Shared(IReadOnlyList<string> folders)
    {
        var shared = folders.Count == 0 ? [] : folders[0].Split('/');

        foreach (var folder in folders)
        {
            Work.Step();
            shared = [.. shared.Zip(folder.Split('/')).TakeWhile(names => names.First == names.Second).Select(names => names.First)];
        }

        return string.Join('/', shared);
    }

    /// <summary>
    /// Tells of a package the compiler finds by the manifest of the checkout it is installed from, where the tree's own says other files:
    /// which file its name finds here is then told by nothing.
    /// </summary>
    private async Task AlikeAsync(string file, string path, CancellationToken cancellationToken)
    {
        foreach (var folder in TypeScriptProjects.UpFrom(TypeScriptProjects.FolderOf(path)))
        {
            var manifest = CodeGraphIds.In(folder, "package.json");

            if (!entries.ContainsKey(manifest))
            {
                continue;
            }

            if (!_unlike.TryGetValue(manifest, out var unlike))
            {
                _unlike[manifest] = unlike = await files.BesideAsync(file, manifest, cancellationToken).ConfigureAwait(false) is { } there && EntriesOf(there) != EntriesOf(await files.HeldAsync(manifest, cancellationToken).ConfigureAwait(false))
                    ? $"'{manifest}' says other files for the package's names than where it is installed, in the checkout around this tree - install the packages in this tree as the project does" : null;
            }

            if (unlike is not null)
            {
                _unlikeOf[file] = unlike;
            }

            return;
        }
    }

    /// <summary>
    /// What the module's name <paramref name="name"/>, which the compiler finds nothing of, is, after it, and what to do, where it names a package of the tree's own: which of its
    /// files it is, and so what a change of them reaches, is then told by nothing; and the package's manifest. Null where it names none.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task<(string Why, string Manifest)?> WhyUnfoundAsync(string name, CancellationToken cancellationToken)
    {
        if (name.StartsWith('.') || name.StartsWith('/') || name.StartsWith('#'))
        {
            return null;
        }

        _packages ??= await PackagesAsync(cancellationToken).ConfigureAwait(false);
        var named = string.Join('/', name.Split('/').Take(name.StartsWith('@') ? 2 : 1));
        var within = name.Length > named.Length ? name[(named.Length + 1)..] : string.Empty;

        // A style sheet or an image of the package's is no module of the compiler's.
        return _packages.TryGetValue(named, out var folder) && !entries.ContainsKey(CodeGraphIds.In(folder, within))
            ? ($"a package of this repository ('{CodeGraphIds.In(folder, "package.json")}'), and TypeScript finds no file of that name - install the packages in this tree as the project does, and build '{named}' where its package.json names what a build makes, or map the name to its sources by \"paths\" in the tsconfig", CodeGraphIds.In(folder, "package.json")) : null;
    }

    /// <summary>The folder of each package of the tree, by the name its manifest gives it.</summary>
    private async Task<Dictionary<string, string>> PackagesAsync(CancellationToken cancellationToken)
    {
        var packages = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var manifest in Work.Each(entries.Keys).Where(path => CodeGraphIds.FileName(path) == "package.json" && !path.Split('/').Contains("node_modules")).Order(StringComparer.Ordinal))
        {
            try
            {
                if (await files.HeldAsync(manifest, cancellationToken).ConfigureAwait(false) is { } text && JsonDepth.ParseDocument(text).RootElement is { ValueKind: JsonValueKind.Object } held
                    && held.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } named)
                {
                    packages.TryAdd(named, TypeScriptProjects.FolderOf(manifest));
                }
            }
            catch (JsonException)
            {
                // A manifest that does not read names no package, to a package manager either.
            }
        }

        return packages;
    }

    private Dictionary<string, string>? _packages;

    private static string EntriesOf(string? manifest)
    {
        try
        {
            var held = JsonDepth.ParseDocument(manifest ?? "{}").RootElement;
            return held.ValueKind != JsonValueKind.Object ? string.Empty : string.Join('\n', Entries.Select(name => held.TryGetProperty(name, out var value) ? $"{name}:{JsonDepth.ParseNode(value.GetRawText())?.ToText()}" : name));
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
