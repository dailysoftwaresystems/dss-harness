using System.Text.Json;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A TypeScript project's <c>tsconfig.json</c>, or a JavaScript one's <c>jsconfig.json</c> - comments and trailing commas
/// allowed, as TypeScript reads them: one <c>project</c> node over the whole file, named by its path, with a
/// <c>projectReference</c> to each project its <c>references</c> name - a directory's <c>tsconfig.json</c>, or the file
/// named - and local address roots for its <c>compilerOptions.paths</c>, from its <c>baseUrl</c>, which the files in its
/// directory and below resolve by before any other root: <c>@app/*</c> mapped to <c>src/*</c> a directory and every
/// address under it, a pattern with no <c>*</c> one file - tried as TypeScript and Node try a path, with their
/// extensions and as a directory's <c>index</c> - each place a pattern lists tried in turn. Each configuration it
/// <c>extends</c>, and each it references that is named otherwise and so is no project's, is an import of what the
/// project is built with (<see cref="ProjectFiles"/>); what its <c>files</c> and <c>include</c> name outside its
/// directory is what it takes in. Where the file is no JSON object, the line it stops at is marked dynamic.
/// </summary>
public sealed class TsconfigExtractor : ICodeGraphExtractor
{
    /// <summary>A configuration's own directory, as a path in one may begin.</summary>
    private const string OwnDirectory = "${configDir}";

    /// <inheritdoc/>
    public string Language => "tsconfig";

    /// <inheritdoc/>
    public int Version => 4;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new("tsconfig.json"), new("jsconfig.json")], []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "TypeScript and JavaScript projects (tsconfig.json, jsconfig.json, comments and trailing commas allowed): a project node for each, named by its path, a projectReference to each project its references name, and address roots for its compilerOptions.paths from its baseUrl, which the files in its directory and below resolve a bare import by before any other root, each place a pattern lists tried in turn. It imports each configuration it extends - one or several, by its path with or without .json or by its package's name - and each it references that is named otherwise, and takes in what its files and its include less its exclude name outside its directory",
        [
            ("extends", "what a configuration takes from the one it extends - its baseUrl, its paths - which are taken from the file's own alone; and a configuration named otherwise (tsconfig.app.json, tsconfig.base.json): its paths are no roots, and what it extends in turn is no import"),
            ("include-files", "the configuration that holds a file by its include, files or exclude, or by that of one it extends: a file resolves by the mappings of every configuration in whose directory it is, the nearest first"),
            ("bare-base-url", "a baseUrl with no paths: a bare import is not looked for under it"),
            ("path-patterns", $"a path mapping that is {ProjectRoots.Unread}, and the catch-all *: not read"),
            JsonOutline.Unread,
        ]);

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var id = $"{Language}:{input.Path}";
        var root = JsonOutline.Load(input.Text, lenient: true, out var stop);
        var references = new List<ExtractReference>();
        var files = new ProjectFiles(input.Path, lines.Count);

        foreach (var reference in root?["references"] is { Kind: JsonValueKind.Array } listed ? listed.Items! : [])
        {
            if (reference["path"]?.NonEmpty is { } path && Referenced(input.Path, path) is { } project)
            {
                references.Add(new ExtractReference(id, CodeEdgeKinds.ProjectReference, project, FileExtract.LineWithin(reference.Line, lines.Count)));

                if (CodeGraphIds.FileName(project) is not ("tsconfig.json" or "jsconfig.json"))
                {
                    files.Import([path], reference.Line);
                }
            }
        }

        foreach (var extended in PackageManifest.Strings(root?["extends"]))
        {
            Extends(extended, files);
        }

        // What exclude leaves out, include alone names: a file listed by itself is held whatever it says, and is a file.
        (JsonOutlineValue? Included, JsonOutlineValue? Excluded, bool Directories)[] held = [(root?["files"], null, false), (root?["include"], root?["exclude"], true)];

        foreach (var (included, excluded, directories) in held)
        {
            if (included is not null)
            {
                files.TakeOutside(Globs(included, directories), included.Line, Globs(excluded, directories: true));
            }
        }

        var options = root?["compilerOptions"];
        var baseUrl = options?["baseUrl"]?.NonEmpty ?? ".";
        var roots = new ProjectRoots();

        foreach (var pattern in options?["paths"] is { Kind: JsonValueKind.Object } paths ? paths.Properties! : [])
        {
            foreach (var place in pattern.Value is { Kind: JsonValueKind.Array } places ? places.Items!.Select(item => item.NonEmpty).OfType<string>() : [])
            {
                // One place longer than any path is no file's, which is told before it is put together.
                if (ProjectFiles.Join(baseUrl, place) is not null)
                {
                    roots.AddMapping(pattern.Name, place, baseUrl, local: true);
                }
            }
        }

        var node = new ExtractNode(id, CodeNodeKinds.Project, input.Path, input.Path, 1, Math.Max(lines.Count, 1), CodeGraphIds.FileName(input.Path));

        return new FileExtract([node])
        {
            References = references,
            Imports = files.Imports,
            AddressRoots = roots.All,
            Dynamic = stop is null ? [] : [new ExtractDynamic(FileExtract.LineWithin(stop.Line, lines.Count), stop.Why, JsonOutline.NotAnObject) { Unread = true }],
            Items = files.Items,
        };
    }

    /// <summary>
    /// Imports the configuration <paramref name="extended"/> names as TypeScript looks for one: by its path, with the
    /// extension it may leave out, or - where it is written as no path - by its package's name, as the file it names
    /// there or the package's own configuration.
    /// </summary>
    private static void Extends(JsonOutlineValue extended, ProjectFiles files)
    {
        var written = extended.Text!;
        var whole = written.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

        if (written.StartsWith("./", StringComparison.Ordinal) || written.StartsWith("../", StringComparison.Ordinal))
        {
            files.Import(whole ? [written] : [written, $"{written}.json"], extended.Line);
        }
        else
        {
            files.Import(whole ? [written] : [written, $"{written}.json", $"{written}/tsconfig.json"], extended.Line, CodeImportForms.Address);
        }
    }

    /// <summary>
    /// The globs <paramref name="list"/>, a list of files a configuration holds or leaves out, names, each from its
    /// directory - where it may name <paramref name="directories"/>, with everything in a directory that the name that
    /// ends one says, as TypeScript reads it: a wildcard that ends one names files alone, and so does every one of its
    /// <c>files</c>.
    /// </summary>
    private static IEnumerable<string> Globs(JsonOutlineValue? list, bool directories)
        => PackageManifest.Strings(list).Select(said => said.Text!.Replace('\\', '/'))
            .Select(written => PathText.Glob(written.StartsWith(OwnDirectory, StringComparison.Ordinal) ? $".{written[OwnDirectory.Length..]}" : written))
            .SelectMany(glob => !directories || GlobPattern.IsPattern(CodeGraphIds.FileName(glob)) ? [glob] : ProjectFiles.WithContents(glob));

    /// <summary>
    /// The path of the project a reference of the file at <paramref name="path"/> names by <paramref name="written"/>, as
    /// its node is named: the file named, or the <c>tsconfig.json</c> of the directory named; <see langword="null"/> where it
    /// climbs out of the tree.
    /// </summary>
    private static string? Referenced(string path, string written)
        => CodeGraphIds.Beside(path, written.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? written : $"{written.TrimEnd('/')}/tsconfig.json");
}
