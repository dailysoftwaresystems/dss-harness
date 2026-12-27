using System.Text.Json;
using DssHarness.Core.Codebase.NodeLookup;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A TypeScript project's <c>tsconfig.json</c>, or a JavaScript one's <c>jsconfig.json</c> - comments and trailing commas
/// allowed, as TypeScript reads them: one <c>project</c> node over the whole file, named by its path, with a
/// <c>projectReference</c> to each project its <c>references</c> name - a directory's <c>tsconfig.json</c>, or the file
/// named, an absolute path the machine's, read where the tree stands - and its <c>compilerOptions.paths</c> with its
/// <c>baseUrl</c>, as it writes them (<see cref="FileExtract.PathMappings"/>), which the files in its directory and below
/// resolve a name that is no path from the file by before any other way - JavaScript's after the import map of a page over them
/// (<see cref="ExtractAddressRoot.Local"/>) - as TypeScript reads them (<see cref="PathMappings"/>) - each place tried as the importing file's language tries a path (<see cref="NodePaths.Endings"/>), with its
/// extensions and as a directory's <c>index</c>. Each configuration it
/// <c>extends</c>, and each it references that is named otherwise and so is no project's, is an import of what the
/// project is built with (<see cref="ProjectFiles"/>); what its <c>files</c> and <c>include</c> name outside its
/// directory is what it takes in. Where the file is no JSON object, the line it stops at is marked dynamic.
/// </summary>
public sealed class TsconfigExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "tsconfig";

    /// <inheritdoc/>
    public int Version => 7;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new("tsconfig.json"), new("jsconfig.json")], []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "TypeScript and JavaScript projects (tsconfig.json, jsconfig.json, comments and trailing commas allowed): a project node for each, named by its path, a projectReference to each project its references name - the file named where it ends .json, else its directory's tsconfig.json, an absolute path the machine's, the tree's file there - and its compilerOptions.paths from its baseUrl, by which the files in its directory and below resolve every import that is no path from the file before any other way, as TypeScript does, but in JavaScript after the import map of a page in their folder or above, which a browser loads a name by first and TypeScript does not know: the pattern with no * that is the name, else of those with one * - wherever it stands, the catch-all * among them - the one with the most before it, and no other; each place it lists tried in turn as the importing file's language tries a path - TypeScript's source first, JavaScript's the file as written - a directory there by its index alone and never by its package.json, its * what the pattern's stands for, from the configuration's own directory where it begins ${configDir}, and the machine's path where it or the baseUrl is absolute. It imports each configuration it extends - one or several - as TypeScript finds it: a path beginning ./ or ../, or absolute - the machine's, the tree's file there - as written, then with .json where it does not end so; . or .. that directory's, the file the tsconfig field of its package.json names, then its tsconfig.json; a package's name alone as what the package gives TypeScript's lookup (its exports' . alone where it has exports, else the file its tsconfig field names, then its tsconfig.json, each first as its typesVersions map it); a name under a package as what its exports give it where they are truthy - the one key the name picks, its * wherever it stands, each target and condition as TypeScript takes one, and no other key where the repository holds no file of that one - else what its typesVersions map it to under the first range that holds the newest TypeScript served, each place they give tried as a directory by what they map tsconfig to from there before its tsconfig.json - the package's own directory by its tsconfig field, as . is, and none by a package.json of its own -, unless the directory it names holds a package.json of its own and the package writes no exports, where that answers in their stead, then the file of its directory with .json in place of a .json, .d.ts, .ts or .js ending, then with .json after it, then the directory it names - by its own package.json where the package writes no exports, as ..'s is, else by what the package's typesVersions map tsconfig to from there, the package's own directory by its tsconfig field - then its tsconfig.json; and a name that begins with a # and holds more as what the imports of the nearest package.json over it give that name, each of their targets and conditions a candidate - a file of that package where it ends .json, or with .json in place of a .d.ts, .ts or .js ending, and none else; another package's name as a configuration that extends it by that name finds it, no project's paths asked - and nothing where they give none - and each it references that is named otherwise, and takes in what its files and its include less its exclude name outside its directory",
        [
            ("extends", "what a configuration takes from the one it extends - its baseUrl, its paths - which are taken from the file's own alone; a configuration named otherwise (tsconfig.app.json, tsconfig.base.json), which JSON's reader reads: its paths map nothing, what it extends imported as here; and a package's name alone tried as the file beside its directory in node_modules, which no package of the tree is"),
            ("include-files", "the configuration that holds a file by its include, files or exclude, or by that of one it extends: a file resolves by the mappings of every configuration in whose directory it is, the nearest first"),
            ("bare-base-url", "a baseUrl with no paths: a bare import is not looked for under it"),
            JsonOutline.Unread,
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Json(input.Text);
    }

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

        // Each configuration it extends, by its path or its package's name, as TypeScript looks for one.
        foreach (var (run, line) in ConfigExtends.Named(ExtendsReader.TypeScript, root))
        {
            files.ImportRun(run, line);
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
        ExtractPathMapping[] patterns = options?["paths"] is { } paths
            ? ConfigExtends.Patterns(paths)
            : [];

        var node = new ExtractNode(id, CodeNodeKinds.Project, input.Path, input.Path, 1, Math.Max(lines.Count, 1), CodeGraphIds.FileName(input.Path));

        return new FileExtract([node])
        {
            References = references,
            Imports = files.Imports,
            PathMappings = patterns.Length > 0 ? new ExtractPathMappings(options?["baseUrl"]?.NonEmpty ?? ".", patterns) : null,
            Dynamic = stop is null ? [] : [new ExtractDynamic(FileExtract.LineWithin(stop.Line, lines.Count), stop.Why, JsonOutline.NotAnObject) { Unread = true }],
            Items = files.Items,
        };
    }

    /// <summary>
    /// The globs <paramref name="list"/>, a list of files a configuration holds or leaves out, names, each from its
    /// directory - where it may name <paramref name="directories"/>, with everything in a directory that the name that
    /// ends one says, as TypeScript reads it: a wildcard that ends one names files alone, and so does every one of its
    /// <c>files</c>.
    /// </summary>
    private static IEnumerable<string> Globs(JsonOutlineValue? list, bool directories)
        => PackageManifest.Strings(list).Select(said => CodeGraphIds.Slashed(said.Text!))
            .Select(written => PathText.Glob(PathMappings.FromOwnDirectory(written) ?? written))
            .SelectMany(glob => !directories || GlobPattern.IsPattern(CodeGraphIds.FileName(glob)) ? [glob] : ProjectFiles.WithContents(glob));

    /// <summary>
    /// The path of the project a reference of the file at <paramref name="path"/> names by <paramref name="written"/>, as
    /// its node is named and as TypeScript 6.0.3 makes it (<c>tsbuild.ts</c>, <c>resolveConfigFileProjectName</c>): the file
    /// named where it ends <c>.json</c> after more than that, its case as written (<c>path.ts</c>, <c>fileExtensionIs</c>, by
    /// <c>core.ts</c>'s <c>endsWith</c>), else the <c>tsconfig.json</c> of the directory named. An absolute one - which
    /// TypeScript keeps whatever the configuration's directory (<c>getNormalizedAbsolutePath</c>) - is the machine's, its
    /// separators forward ones, which the link reads where the tree stands (<see cref="CodeGraphTreeRoot.PathOf"/>);
    /// <see langword="null"/> where it climbs out of the tree, or begins at a disk alone, from that disk's own directory, which
    /// no tree says (<see cref="CodeGraphTreeRoot.IsRooted"/>).
    /// </summary>
    private static string? Referenced(string path, string written)
    {
        var named = written.Length > ".json".Length && written.EndsWith(".json", StringComparison.Ordinal) ? written : $"{written.TrimEnd('/', '\\')}/tsconfig.json";

        return CodeGraphTreeRoot.IsAbsolute(written) ? CodeGraphIds.Slashed(named)
            : CodeGraphTreeRoot.IsRooted(written) ? null
            : CodeGraphIds.Beside(path, named);
    }
}
