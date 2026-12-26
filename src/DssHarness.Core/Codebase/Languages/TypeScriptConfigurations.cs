using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The configuration of each file no <c>tsconfig.json</c> or <c>jsconfig.json</c> leads the compiler to: the one other
/// <c>tsconfig</c> of the project that includes it, by the compiler's own word of what each includes - never by its name.
/// Where none does, or more than one, no word of the project's says which options the file is compiled with, and it is bound
/// by none.
/// </summary>
/// <param name="configurations">Each configuration of the tree that is no <c>tsconfig.json</c> nor <c>jsconfig.json</c> (<see cref="IsOther"/>), by its path from the root.</param>
/// <param name="included">The files a configuration includes, by its path from the root, each by its path from the root, or why it does not say; asked of the compiler once a configuration.</param>
internal sealed class TypeScriptConfigurations(IEnumerable<string> configurations, Func<string, CancellationToken, Task<(IReadOnlySet<string>? Files, string? Why)>> included)
{
    /// <summary>The names the compiler looks for by itself.</summary>
    private static readonly string[] Found = ["tsconfig.json", "jsconfig.json"];

    private readonly ILookup<string, string> _byFolder = configurations.Order(StringComparer.Ordinal).ToLookup(FolderOf, StringComparer.Ordinal);
    private readonly Dictionary<string, (IReadOnlySet<string>? Files, string? Why)> _included = new(StringComparer.Ordinal);

    /// <summary>Whether the file at <paramref name="path"/> is a configuration a command names, which the compiler does not look for: <c>tsconfig.test.json</c>.</summary>
    /// <param name="path">A path.</param>
    public static bool IsOther(string path)
        => CodeGraphIds.FileName(path) is var name && name.EndsWith(".json", StringComparison.Ordinal)
            && (name.StartsWith("tsconfig.", StringComparison.Ordinal) || name.StartsWith("jsconfig.", StringComparison.Ordinal))
            && !Found.Contains(name, StringComparer.Ordinal);

    /// <summary>Whether the file at <paramref name="path"/> is a configuration by its name, one the compiler looks for or one a command names.</summary>
    /// <param name="path">A path.</param>
    public static bool Is(string path) => IsOther(path) || Found.Contains(CodeGraphIds.FileName(path), StringComparer.Ordinal);

    /// <summary>The files asked of that no configuration includes, each that might having been read.</summary>
    public IReadOnlySet<string> Alone => _alone;

    private readonly HashSet<string> _alone = new(StringComparer.Ordinal);

    /// <summary>The configuration of <paramref name="file"/>, or why it has none.</summary>
    /// <param name="file">The file's path from the root.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task<(string? Configuration, string? Why)> OfAsync(string file, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        var including = new List<string>();
        string? unread = null;

        for (var folder = FolderOf(file); ; folder = FolderOf(folder))
        {
            foreach (var configuration in _byFolder[folder])
            {
                Work.Step();

                if (!_included.TryGetValue(configuration, out var told))
                {
                    _included[configuration] = told = await included(configuration, cancellationToken).ConfigureAwait(false);
                }

                unread ??= told.Why;

                if (told.Files?.Contains(file) == true)
                {
                    including.Add(configuration);
                }
            }

            if (folder.Length == 0)
            {
                break;
            }
        }

        const string Mend = "include it in one, or name the one it is compiled by in the \"references\" of the project's tsconfig.json: { \"path\": \"./tsconfig.test.json\" }";


        // One that does not read may include it too, as a build that runs it would find.
        if (unread is not null)
        {
            return (null, $"no tsconfig.json or jsconfig.json leads to it, and which other tsconfig does is not told: {unread}");
        }

        if (including.Count == 0)
        {
            _alone.Add(file);
        }

        return including switch
        {
            [var one] => (one, null),
            [] => (null, $"no tsconfig.json or jsconfig.json leads to it, and no other tsconfig of its project includes it - {Mend}"),
            _ => (null, $"no tsconfig.json or jsconfig.json leads to it, and {ReportText.Listed([.. including.Select(path => $"'{path}'")], "and")} each include it - {Mend}"),
        };
    }

    /// <summary>
    /// <paramref name="text"/>, a configuration's, referencing <paramref name="configuration"/> too: what a language server is told the
    /// project's <c>tsconfig.json</c> holds, no file written, so its own rules lead it on to that one.
    /// </summary>
    /// <param name="text">What the configuration holds; null where there is none, for one that includes no file itself.</param>
    /// <param name="configuration">The other configuration, from the folder of this one.</param>
    /// <exception cref="JsonException">The text does not read as a configuration.</exception>
    internal static string Referencing(string? text, string configuration)
    {
        var reference = new JsonObject { ["path"] = $"./{configuration}" }.ToText();

        if (text is null)
        {
            return $$"""{ "files": [], "references": [{{reference}}] }""";
        }

        var bytes = Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF'));
        var reader = new Utf8JsonReader(bytes, JsonDepth.Reader with { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("it is no object");
        }

        var (at, put) = ((int)reader.TokenStartIndex + 1, $"\"references\": [{reference}],");

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var references = reader.ValueTextEquals("references");
            reader.Read();

            if (references && reader.TokenType == JsonTokenType.StartArray)
            {
                (at, put) = ((int)reader.TokenStartIndex + 1, $"{reference},");
            }

            reader.Skip();
        }

        return Encoding.UTF8.GetString([.. bytes.AsSpan(0, at), .. Encoding.UTF8.GetBytes(put), .. bytes.AsSpan(at)]);
    }

    /// <summary>
    /// A configuration of ours that is <paramref name="configuration"/>, standing in another folder: what <c>tsserver</c>, which opens
    /// by name none but a <c>tsconfig.json</c>, is given in its place. It extends that one, whose settings stay relative to where
    /// they are written; what is told by the folder a configuration stands in is written out: its files, its references, where
    /// types are looked for, and each setting of <c>${configDir}</c>, as the compiler itself worked it out.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="shown">What the compiler shows it to be (<c>--showConfig</c>).</param>
    /// <param name="exists">Whether a folder is there.</param>
    /// <param name="writing">The settings it has the compiler write by, over those that one has, each with its value, which this takes for its own; null where it is asked and writes nothing. It references no project then: what one would have built is read from its sources.</param>
    /// <param name="also">Files it compiles beside those it is shown to: ones shown to the compiler where none stands, each full.</param>
    /// <exception cref="ToolServerException">It holds a setting whose folder cannot be told.</exception>
    internal static string StandingFor(string configuration, JsonPart shown, Func<string, bool> exists, IReadOnlyDictionary<string, JsonNode?>? writing = null, IReadOnlyList<string>? also = null)
    {
        var folder = Path.GetDirectoryName(configuration)!;
        var options = new JsonObject();
        var given = shown.TryGetProperty("compilerOptions", out var held) && held.ValueKind == JsonValueKind.Object ? held : default;

        foreach (var name in (string[])["baseUrl", "paths", "rootDirs", "typeRoots"])
        {
            if (given.ValueKind != JsonValueKind.Object || !given.TryGetProperty(name, out var value))
            {
                continue;
            }

            var paths = PathsOf(value).ToList();

            // One written relative is relative to the file that writes it, which extending keeps; one the compiler shows whole was told by the folder.
            if (paths.Any(Path.IsPathFullyQualified))
            {
                options[name] = paths.All(Path.IsPathFullyQualified)
                    ? JsonDepth.ParseNode(value.GetRawText())
                    : throw new ToolServerException($"'{configuration}' names some of its \"{name}\" by ${{configDir}} and others relative to a file it is made of, which cannot be told apart here: write them all one way");
            }
        }

        if (given.ValueKind != JsonValueKind.Object || !given.TryGetProperty("typeRoots", out _))
        {
            // A type package named in "types" is looked for as a module is too, from the configuration's folder up.
            var named = given.ValueKind == JsonValueKind.Object && given.TryGetProperty("types", out var types) && PathsOf(types).ToList() is var written && !written.Contains("*");
            var roots = new JsonArray();

            for (var above = folder; above is not null; above = Path.GetDirectoryName(above))
            {
                foreach (var root in (string[])[Path.Combine(above, "node_modules", "@types"), .. named ? [Path.Combine(above, "node_modules")] : Array.Empty<string>()])
                {
                    if (exists(root))
                    {
                        roots.Add(PathContainment.Forward(root));
                    }
                }
            }

            options["typeRoots"] = roots;
        }

        // The compiler itself takes JavaScript of any size: the limit is the server's alone, which turns itself off at it.
        options["disableSizeLimit"] = true;

        foreach (var (name, value) in writing ?? new Dictionary<string, JsonNode?>())
        {
            options[name] = value;
        }

        // One of these the project sets has the compiler write another file, or none.
        foreach (var name in writing is null ? [] : (string[])["outFile", "tsBuildInfoFile"])
        {
            if (given.ValueKind == JsonValueKind.Object && given.TryGetProperty(name, out _))
            {
                options[name] = null;
            }
        }

        return new JsonObject
        {
            ["extends"] = PathContainment.Forward(configuration),
            ["compilerOptions"] = options,
            ["files"] = new JsonArray([.. (shown.TryGetProperty("files", out var files) ? PathsOf(files) : []).Concat(also ?? []).Select(file => (JsonNode)PathContainment.Forward(Path.GetFullPath(Path.Combine(folder, file))))]),
            ["include"] = new JsonArray(),
            ["references"] = writing is not null ? new JsonArray() : new JsonArray([.. (shown.TryGetProperty("references", out var references) ? PathsOf(references) : []).Select(path => (JsonNode)new JsonObject { ["path"] = PathContainment.Forward(Path.GetFullPath(Path.Combine(folder, path))) })]),
        }.ToText();

    }

    /// <summary>Every text <paramref name="value"/> holds: itself, a list's, or those an object's members hold.</summary>
    private static IEnumerable<string> PathsOf(JsonPart value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Array => value.EnumerateArray().SelectMany(PathsOf),
        JsonValueKind.Object => value.EnumerateObject().SelectMany(member => PathsOf(member.Value)),
        _ => [],
    };

    private static string FolderOf(string path) => path.LastIndexOf('/') is var cut and >= 0 ? path[..cut] : string.Empty;
}
