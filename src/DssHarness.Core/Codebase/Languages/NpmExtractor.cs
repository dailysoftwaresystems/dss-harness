using System.Text.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Node package's <c>package.json</c>: one <c>project</c> node over the whole file, named by the package's <c>name</c> -
/// its header the line that names it, its summary the first sentence of its <c>description</c> - with a
/// <c>projectReference</c> to each package it depends on, by that package's name, which links where the repository holds a
/// package of that name - a workspace's - and the address roots that give a bare import its meaning: <c>&lt;name&gt;</c>
/// alone is its entry - each file its <c>exports</c> give <c>.</c>, then its <c>source</c>, <c>module</c>, <c>main</c>,
/// <c>types</c> and <c>typings</c>, then the usual <c>index</c> files, each tried as TypeScript and Node try a path and the
/// first the repository holds taken - each subpath its <c>exports</c> name is the file or directory it maps to, and,
/// where it has no <c>exports</c>, <c>&lt;name&gt;/</c> is the package's directory. What the package is built and tested
/// with are its imports (<see cref="ProjectFiles"/>): what its tools look for (<see cref="NpmTools"/>), and what its
/// scripts and the sections that configure those tools name; what its <c>files</c> list it packs, which is what it takes
/// in. Its own entries - <c>main</c>, <c>exports</c>, <c>types</c>, <c>bin</c> and the rest - are neither: they are its
/// code, which follows from what uses it. Where the file is no JSON object, the line it stops at is marked dynamic.
/// </summary>
public sealed class NpmExtractor : ICodeGraphExtractor
{
    /// <summary>The sections that name a package's dependencies.</summary>
    private static readonly string[] Sections = ["dependencies", "devDependencies", "peerDependencies", "optionalDependencies"];

    /// <summary>The fields that name a package's entry, after its <c>exports</c>, in the order they are tried.</summary>
    private static readonly string[] Entries = ["source", "module", "main", "types", "typings"];

    /// <summary>The files a package's entry is where none of its fields names one, as Node and the bundlers try them.</summary>
    private static readonly string[] Indexes = ["index.ts", "index.tsx", "index.js", "index.mjs", "index.cjs", "src/index.ts", "src/index.tsx", "src/index.js"];

    /// <summary>The keys of a tool's section that choose files rather than load them: where the tool looks for tests and code, and which it takes (<see cref="Chooses"/>).</summary>
    private static readonly HashSet<string> Choices = new(StringComparer.Ordinal)
    {
        "exclude", "files", "include", "only", "rootDir", "roots", "spec", "testMatch", "testRegex", "watch-files", "watchFiles",
    };

    /// <inheritdoc/>
    public string Language => "npm";

    /// <inheritdoc/>
    public int Version => 5;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new("package.json")], []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Node packages (package.json): a project node for each, named by its name, its summary from its description, a projectReference to each package it depends on that the repository holds - a workspace's - and its address roots: <name> its entry (its exports' ., source, module, main, types, typings, else an index file, each tried as TypeScript and Node try a path, the first the repository holds), each subpath its exports name, and <name>/ its directory where it has no exports. What a package is built and tested with it imports: what its tools look for by names of their own - the package managers' lock files, workspaces and settings, Node's version, the task runners' (lerna, nx, turbo), and the configuration of Jest, Vitest, Playwright, Cypress, Mocha, Jasmine, Karma, Vite, Babel, SWC, PostCSS and Browserslist in its directory and each above it; Babel's .babelrc, the TypeScript configurations frameworks make, the configuration of the bundlers and the frameworks that bundle, the environment files and what Cypress and Mocha load in its own - the paths its babel, jest and mocha sections name, the jest section's from its rootDir and each object of its projects from its own, and the file a script gives one of those programs by an option (--config, --project, --require and the like), or the tsconfig.json in the directory of a project it gives tsc or vue-tsc. What its files list it packs, which is what it takes in",
        [
            ("own-entries", "the package's own code - main, exports, types, bin, browser, directories - as something it is built or tested with or takes in: a test that uses it is found by what it names"),
            ("other-configurations", "a configuration under a name no tool looks for, unless the package's own babel, jest or mocha section or a script's option names it as a path with no space, and what a configuration names in turn - a file it extends, a preset - unless its own language links it, as JavaScript's and JSON's do the files a runner's configuration loads (setupFiles, globalSetup, require and the like); Jest's __mocks__ directories, which it looks for by the names of modules; and what only checks, formats or measures code, such as ESLint's, Prettier's and nyc's configurations"),
            ("pack-ignores", "what an .npmignore leaves out of a package, an exclusion in files before a later entry, and what npm packs whatever files lists"),
            ("registry-packages", "a dependency from a registry, from git or from a URL: no project of the repository, unless one of the repository's packages has its name"),
            ("export-conditions", "an export's conditions (import, require, node, browser, types and the rest): each is tried in the order the file writes them, the first file the repository holds taken"),
            ("export-patterns", $"an exports subpath that is {ProjectRoots.Unread}: not read"),
            ("workspace-members", "a workspace's members as references: each member's package.json is a project of its own, and what workspaces lists is not read"),
            JsonOutline.Unread,
            new CodeGraphLimit("runner-loads", "what the jest section, or a project of it, loads, where its rootDir is no string or one from the root of a disk: marked dynamic, and it may be any file of the package, so a change of any of them is in doubt for its tests") { Signs = [NpmTools.RunnerLoad] },
        ]);

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return PackageManifest.Read(Language, input, Sections, _ => true, NpmTools.Tools, Says, Roots);
    }

    /// <summary>
    /// Gathers what the file <paramref name="root"/> says of other files into <paramref name="files"/>: what its tools'
    /// sections load, each path as Node looks for a module where it is written as one - from the package's directory, or
    /// the root the section, or a project of Jest's <c>projects</c>, gives as its tool reads one there
    /// (<see cref="NpmTools.RootOfSection"/>, <see cref="NpmTools.Root"/>): Jest's <c>rootDir</c>, a project's own - and as a
    /// file where only its extension says it is; and what its <c>files</c> pack. A root given a value the reader does not read
    /// is marked (<see cref="NpmTools.RunnerLoad"/>): what the section loads may be any file of the package.
    /// </summary>
    private static void Says(JsonOutlineValue root, ProjectFiles files)
    {
        foreach (var name in NpmTools.Sections)
        {
            if (root[name] is not { } section)
            {
                continue;
            }

            var rule = NpmTools.RootOfSection(name);
            var configurations = new Stack<JsonOutlineValue>([section]);

            // The section, then each project of its own a list of them holds, each named from its own root alone.
            while (configurations.TryPop(out var configuration))
            {
                var from = ".";

                if (rule is { } given && configuration[given.Key] is { } written)
                {
                    var told = NpmTools.Root(written.Kind == JsonValueKind.String ? written.Text : null);

                    if (told.Unread)
                    {
                        files.Wide(written.Line, $"the {given.Key} the files its {name} section loads are named from, given a value the reader does not read", NpmTools.RunnerLoad);
                    }

                    from = told.Directory ?? ".";
                }

                foreach (var property in (configuration.Properties ?? []).Where(property => !Chooses(property.Name)))
                {
                    if (rule is not null && property.Name == "projects" && ReferenceEquals(configuration, section) && property.Value.Kind == JsonValueKind.Array)
                    {
                        foreach (var project in Enumerable.Reverse(property.Value.Items ?? []).Where(project => project.Kind == JsonValueKind.Object))
                        {
                            configurations.Push(project);
                        }
                    }

                    var values = property.Name == "projects" && rule is not null ? (property.Value.Items ?? []).Where(project => project.Kind != JsonValueKind.Object) : [property.Value];

                    foreach (var said in values.SelectMany(PackageManifest.Strings))
                    {
                        if (NpmTools.Loaded(said.Text!, from) is { Count: > 0 } tried)
                        {
                            files.Import(tried, said.Line);
                        }
                    }
                }
            }
        }

        Packs(root["files"], files);
    }

    /// <summary>Whether the key <paramref name="name"/> of a tool's section chooses files, passes them over or measures them, rather than loads them.</summary>
    private static bool Chooses(string name)
        => Choices.Contains(name) || name.Contains("coverage", StringComparison.OrdinalIgnoreCase) || name.Contains("ignore", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Takes in what <paramref name="list"/>, the package's <c>files</c>, packs: each entry from the package's directory,
    /// with everything below a directory it names, less each exclusion (<c>!dist/test</c>) that no entry after it may
    /// bring back.
    /// </summary>
    private static void Packs(JsonOutlineValue? list, ProjectFiles files)
    {
        var packed = new List<string>();
        var left = new List<string>();

        foreach (var entry in (list?.Items ?? []).Select(item => item.NonEmpty?.Trim().Replace('\\', '/')).OfType<string>())
        {
            if (entry.StartsWith('!'))
            {
                left.AddRange(ProjectFiles.WithContents(PathText.Glob(entry[1..])));
                continue;
            }

            packed.AddRange(ProjectFiles.WithContents(PathText.Glob(entry)));
            left.Clear();
        }

        if (list is not null)
        {
            files.Take(packed, list.Line, left);
        }
    }

    /// <summary>The address roots of the package <paramref name="name"/> the file <paramref name="root"/> is: its entry's files, each subpath its exports name, and its directory where they name none.</summary>
    private static IReadOnlyList<ExtractAddressRoot> Roots(string name, JsonOutlineValue root)
    {
        var roots = new ProjectRoots();
        var exports = root["exports"];
        var subpaths = exports is { Kind: JsonValueKind.Object } && exports.Properties!.Any(property => property.Name.StartsWith('.')) ? exports.Properties! : [];

        // "exports": "./x.js", ["./x.js", ...], { "import": ..., "require": ... } or { ".": ... }: the entry's own.
        var entry = exports is { Kind: JsonValueKind.String or JsonValueKind.Array } || (exports is { Kind: JsonValueKind.Object } && subpaths.Count == 0) ? exports : exports?["."];

        foreach (var file in PackageManifest.Strings(entry).Select(file => file.Text!).Concat(Entries.Select(field => root[field]?.NonEmpty).OfType<string>()).Concat(Indexes))
        {
            roots.AddFile(name, file, local: false);
        }

        foreach (var subpath in subpaths.Where(property => property.Name.StartsWith("./", StringComparison.Ordinal)))
        {
            // An address longer than any path is of no file either.
            if (ProjectFiles.Join(name, subpath.Name[2..]) is not { } address)
            {
                continue;
            }

            // "./*": "./src/*" - a directory and every address under it; "./x": "./src/x.js" - one file.
            foreach (var file in PackageManifest.Strings(subpath.Value))
            {
                roots.AddMapping(address, file.Text!, ".", local: false);
            }
        }

        // Where a package names what it exports - "exports": null names none - nothing else of it is imported.
        if (exports is null or { Kind: JsonValueKind.Null })
        {
            roots.AddDirectory($"{name}/", ".", local: false);
        }

        return roots.All;
    }
}
