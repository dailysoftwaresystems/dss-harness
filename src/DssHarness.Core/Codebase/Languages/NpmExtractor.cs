using System.Text.Json;
using DssHarness.Core.Codebase.NodeLookup;
using DssHarness.Core.Output;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Node package's <c>package.json</c>: one <c>project</c> node over the whole file, named by the package's <c>name</c> -
/// its header the line that names it, its summary the first sentence of its <c>description</c> - with a
/// <c>projectReference</c> to each package it depends on, by that package's name, which links where the repository holds a
/// package of that name - a workspace's - and the address roots that give a bare import its meaning: <c>&lt;name&gt;</c>
/// alone is its entry - each file its <c>exports</c> give <c>.</c> that the repository holds, every one a candidate; where it
/// holds none of those, however the <c>exports</c> are written, each file its <c>source</c>, <c>module</c>, <c>main</c>,
/// <c>types</c> and <c>typings</c> name that it holds, every one a candidate (<see cref="ExtractAddressRoot.Group"/>); else the
/// first of the usual <c>index</c> files it holds - each tried as the importing file's language tries a path; a name under it
/// is what its <c>exports</c> give that name
/// (<see cref="ProjectRoots.AddExports"/>), and, where it has no <c>exports</c>, <c>&lt;name&gt;/</c> is the package's
/// directory; and what TypeScript takes for a configuration that extends the package by its name, or a name under it
/// (<see cref="ConfigExtends.TypeScriptRoots"/>). What its directory is loaded as by a path that names it is what its fields
/// give who asks (<see cref="FileExtract.DirectoryFiles"/>), and what its own files import by a name that begins with a <c>#</c>
/// is what its <c>imports</c> give it (<see cref="FileExtract.OwnNames"/>). What the package is built and tested
/// with are its imports (<see cref="ProjectFiles"/>): what its tools look for (<see cref="NpmTools"/>), and what its
/// scripts and the sections that configure those tools name; what its <c>files</c> list it packs, which is what it takes
/// in. Its own entries - <c>main</c>, <c>exports</c>, <c>types</c>, <c>bin</c> and the rest - are neither: they are its
/// code, which follows from what uses it. Where the file is no JSON object, the line it stops at is marked dynamic.
/// </summary>
public sealed class NpmExtractor : ICodeGraphExtractor, IOwnNameLookups
{
    /// <inheritdoc/>
    IReadOnlyList<(string Named, string? Through)> IOwnNameLookups.OwnGiven(string lookup, PackageTarget given)
        => [.. ConfigExtends.OwnGiven(lookup, given).Select(target => (target.Named, target.Through))];

    /// <summary>The sections that name a package's dependencies.</summary>
    private static readonly string[] Sections = ["dependencies", "devDependencies", "peerDependencies", "optionalDependencies"];

    /// <summary>The fields that name a package's entry, after its <c>exports</c>: each that names a file of the tree one it may be, for which a run reads no file says.</summary>
    private static readonly string[] Entries = ["source", "module", "main", "types", "typings"];

    /// <summary>The group of a package's entry roots its <see cref="Entries"/> are (<see cref="ExtractAddressRoot.Group"/>): after what its <c>exports</c> give, which are 0.</summary>
    private const int FieldsGroup = 1;

    /// <summary>The <see cref="Entries"/> TypeScript alone reads, and no bundler (<see cref="Named"/>).</summary>
    private static readonly string[] Typings = ["types", "typings"];

    /// <summary>What a package's entry is where none of its fields names one: the index of its directory, as Node and the bundlers take one, then its source's, each tried as code tries a path.</summary>
    private static readonly string[] Indexes = [".", "src/index"];

    /// <summary>The keys of a tool's section that choose files rather than load them: where the tool looks for tests and code, and which it takes (<see cref="Chooses"/>).</summary>
    private static readonly HashSet<string> Choices = new(StringComparer.Ordinal)
    {
        "exclude", "files", "include", "only", "rootDir", "roots", "spec", "testMatch", "testRegex", "watch-files", "watchFiles",
    };

    /// <inheritdoc/>
    public string Language => "npm";

    /// <inheritdoc/>
    public int Version => 16;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new("package.json")], []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        $"Node packages (package.json): a project node for each, named by its name, its summary from its description, a projectReference to each package it depends on that the repository holds - a workspace's - and its address roots: <name> its entry (its exports' ., {string.Join(", ", Entries)}, else an index file, each tried as the language of the file that imports it tries a path - JavaScript's the file as written first, whatever declarations stand beside it, and TypeScript's its source first - every one its exports may give that the repository holds, else - where it holds none of those, however its exports are written - every one of its fields it holds, for which of their conditions and which field a run takes no file says, else the first index file it holds; a {ReportText.Listed(Entries.Except(Typings), "or")} that begins with a / is read from its directory, as a bundler reads it, and {ReportText.Listed(Typings, "and")}, which TypeScript alone reads, are then the machine's and none of its files), each name under it what its exports give that name, each target tried as a path of code is and each a candidate, and <name>/ its directory where it has no exports - and what its directory is loaded as by a path that names it (to code its {ReportText.Listed(Entries, "and")}, to a tool that loads a module as Node's require.resolve does its main, and to a TypeScript configuration its tsconfig, as its typesVersions map it first, before the directory's index) - and the file TypeScript takes for a configuration that extends the package by its name, or by a name under it, as TypeScript 6.0.3's lookup of a configuration reads the package (moduleNameResolver.ts): where its exports are truthy, they alone, what they give . for its name and what they give a name under it, a target taken where it ends .json, with .json in place of a .d.ts, .ts or .js at its end, and none else; a list's items in turn; of an object the require, types, node and default conditions, and a types@ one whose range holds the newest TypeScript served, each in the order the file writes them, the next tried where one names no file and a null ending it - else the file its tsconfig field names, or tsconfig where it has none, as its typesVersions map it, then the file that field names and its tsconfig.json, and for a name under it what its typesVersions map it to, each place they give tried as a directory by what they map tsconfig to from there before its tsconfig.json - but where its exports are absent and the directory the name names holds a package.json of its own - then the file of its directory. Its exports give a name under it, as an import writes it, what the one key the name picks gives, as TypeScript 6.0.3 picks it: the key that writes the name, else, of the keys that hold one * or end with /, the first that takes it, the one with the most before its * first - ./*, ./presets/*.json, ./lib*, a directory's ./x/ - each * of its target, wherever it stands, what the key's stands for; a target a string beginning ./, with no ., .. or node_modules segment after it or in what its * stands for. That key decides: where the repository holds none of its files, nothing is imported, whatever another key would give, until one of them is there. Its imports give a name of its own, one that begins with a # (#db, #lib/*), to the files in its directory and below that no nearer package.json is over, by the one key the name picks alike, a target that begins with no ./ another package's name, looked up as an import of it, by what maps names over the importing file first, and each target a candidate as its exports' are. What a package is built and tested with it imports: what its tools look for by names of their own - the package managers' lock files, workspaces and settings, Node's version, the task runners' (lerna, nx, turbo), and the configuration of Jest, Vitest, Playwright, Cypress, Mocha, Jasmine, Karma, Vite, Babel, SWC, PostCSS and Browserslist in its directory and each above it; Babel's .babelrc, the TypeScript configurations frameworks make, the configuration of the bundlers and the frameworks that bundle, the environment files and what Cypress and Mocha load in its own - what the extends of its eslintConfig and stylelint configurations names, and of each of their overrides - ESLint's however deep - as ESLint and stylelint find it, what its babel configuration names - the extends, presets, plugins and browserslistConfigFile of it, each of its env's, each of its overrides and each of those's env's - as Babel names and finds it, the paths its jest and mocha sections name, the jest section's from its rootDir and each object of its projects from its own, an absolute one the machine's, the tree's file there, and the file a script gives one of those programs by an option (--config, --project, --require and the like), or the tsconfig.json in the directory of a project it gives tsc or vue-tsc. What its files list it packs, which is what it takes in",
        [
            ("own-entries", "the package's own code - main, exports, types, bin, browser, directories - as something it is built or tested with or takes in: a test that uses it is found by what it names"),
            ("other-configurations", "a configuration under a name no tool looks for, unless the package's own jest or mocha section or a script's option names it as a path with no space, or its babel configuration as Babel finds it, and what a configuration names in turn - a file it extends, a preset - unless the package itself holds that configuration (its eslintConfig, stylelint and babel sections), or its own language links it, as JavaScript's and JSON's do the files a runner's configuration loads (setupFiles, globalSetup, require and the like); Jest's __mocks__ directories, which it looks for by the names of modules; and what only checks, formats or measures code, such as ESLint's, Prettier's and nyc's configurations, but what the extends of the package's own eslintConfig and stylelint sections names"),
            ("pack-ignores", "what an .npmignore leaves out of a package, an exclusion in files before a later entry, and what npm packs whatever files lists"),
            ("registry-packages", "a dependency from a registry, from git or from a URL: no project of the repository, unless one of the repository's packages has its name"),
            new CodeGraphLimit("export-conditions", $"which conditions (import, require, node, browser, types and the rest) of what its exports and its imports give a run takes, and which of its entry fields ({string.Join(", ", Entries)}) gives its name where its exports give none of its files: every file they may give that the repository holds is a candidate, each of a list's among them, which a run tries in turn") { Signs = [CodeGraphLimit.CandidateImports] },
            ("typescript-versions", $"which project's TypeScript reads a package that gives a configuration by its version, by typesVersions or a types@ condition: each range is read as TypeScript {TypeScriptCompilers.Newest} reads it, so where a package gives 6 and 7 two configurations, a project of 6 that extends it is linked to the one of 7"),
            ("workspace-members", "a workspace's members as references: each member's package.json is a project of its own, and what workspaces lists is not read"),
            JsonOutline.Unread,
            new CodeGraphLimit("runner-loads", "what the jest section, or a project of it, loads, where its rootDir is no string or one from the root of a disk: marked dynamic, and no test is chosen by it") { Signs = [NpmTools.RunnerLoad] },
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
        return PackageManifest.Read(Language, input, Sections, _ => true, NpmTools.Tools, Says, Roots, Directory, OwnNames);
    }

    /// <summary>
    /// What the package's directory is loaded as by a path that names it, as the manifest <paramref name="root"/> says, whatever
    /// the package is called: to code, each file its fields name (<see cref="Entries"/>), each one it may be, which the link
    /// tries as an import of code is - its <c>exports</c>, which are a name's alone, not asked; to a
    /// tool that loads a module as Node's <c>require.resolve</c> finds it, its <c>main</c>, tried as Node tries one
    /// (<c>LOAD_AS_DIRECTORY</c>); to a TypeScript configuration that extends the directory, its <c>tsconfig</c>, as its
    /// <c>typesVersions</c> map it first (<see cref="ConfigExtends.TypeScriptOwn"/>). The index the directory is loaded as where
    /// its fields give no file is left to who asks, as the next it tries - and so is a <c>main</c> or a <c>tsconfig</c> that
    /// names the directory itself. <see langword="null"/> where the fields name no file.
    /// </summary>
    private static IReadOnlyList<ExtractDirectoryFiles>? Directory(JsonOutlineValue root)
    {
        ExtractDirectoryFiles[] given =
        [
            new(CodeDirectoryLookups.Code, Files(EntryFiles(root), file => [file])),
            new(CodeDirectoryLookups.Main, Files(Named(root, "main") is { } main and not "." ? [main] : [], ConfigExtends.Node)),
            new(CodeDirectoryLookups.Configuration, ConfigExtends.TypeScriptOwn(root)),
        ];

        return given.Any(one => one.Files.Count > 0) ? [.. given.Where(one => one.Files.Count > 0)] : null;

        static string[] Files(IEnumerable<string> named, Func<string, IEnumerable<string>> tried)
            => [.. named.SelectMany(tried).Select(CodeGraphIds.Clean).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What the package <paramref name="root"/> gives the names its own files import by a <c>#</c> (<see cref="CodeImportForms.Own"/>),
    /// its <c>imports</c>: each key that begins so, once, with what its value gives whatever condition each is of, as its
    /// <c>exports</c>' keys are read (<see cref="ProjectRoots.AddExports"/>) - a target (<see cref="PackageExports.IsTarget"/>),
    /// or a package's name, which Node and TypeScript look up from this package as an import of it, and no other text: a path
    /// out of the package, a URL or another name of its own.
    /// </summary>
    private static IReadOnlyList<ExtractExport> OwnNames(JsonOutlineValue root)
        => root["imports"] is not { Kind: JsonValueKind.Object } imports ? []
            : [.. ConfigExtends.Keys(imports).Where(key => PackageExports.IsOwnName(key.Name)).Select(key => new ExtractExport(key.Name, [.. PackageManifest.Strings(key.Value).Select(target => target.Text!).Where(Given).Distinct(StringComparer.Ordinal)]))];

    /// <summary>Whether a name of a package's own may be given <paramref name="target"/>: a target, or a package's name or one under it.</summary>
    private static bool Given(string target)
        => PackageExports.IsTarget(target) || (JsReading.SpecifierForm(target) == CodeImportForms.Address && !PackageExports.IsOwnName(target) && !target.Contains(':', StringComparison.Ordinal));

    /// <summary>
    /// The files the fields of the package <paramref name="root"/> that name its entry name (<see cref="Entries"/>), in the
    /// order they are written here, each as <see cref="Named"/> reads it: the one answer of them, for an import of the package by its
    /// name and for one of its directory by a path.
    /// </summary>
    private static IEnumerable<string> EntryFiles(JsonOutlineValue root)
        => Entries.Select(field => Named(root, field, bundled: !Typings.Contains(field))).OfType<string>();

    /// <summary>
    /// The file the field <paramref name="field"/> of the package <paramref name="root"/> names, from the package's directory,
    /// cleaned (<see cref="CodeGraphIds.Clean"/>): the one reading of a field that names one. None where it is no text, or
    /// blank once cleaned; and where it begins at a root, what each that reads it takes it as: Node and TypeScript the
    /// machine's path, which is none of the package's (Node v24.0.0, <c>lib/internal/modules/cjs/loader.js</c>,
    /// <c>tryPackage</c>, and <c>src/node_file.cc</c>, <c>LegacyMainResolve</c>, both a resolve of it from the directory;
    /// TypeScript 6.0.3, <c>src/compiler/moduleNameResolver.ts</c>, <c>readPackageJsonPathField</c>, by <c>combinePaths</c>),
    /// and a bundler one from the directory, for webpack puts <c>./</c> before a field's path that begins with none
    /// (enhanced-resolve 5.18.3, <c>lib/MainFieldPlugin.js</c>, <c>forceRelative</c>, which <c>lib/ResolverFactory.js</c> sets
    /// for each field given by its name) - but where a disk's letter begins it, which is no name below a directory.
    /// </summary>
    /// <param name="root">The <c>package.json</c>'s value.</param>
    /// <param name="field">The field.</param>
    /// <param name="bundled">Whether a bundler reads the field, so a path a separator begins is one from the directory.</param>
    internal static string? Named(JsonOutlineValue root, string field, bool bundled = false)
        => root[field]?.NonEmpty is { } written && (bundled ? !CodeGraphTreeRoot.IsOnDisk(written) : !CodeGraphTreeRoot.IsRooted(written))
            && CodeGraphIds.Clean(written) is var file && !string.IsNullOrWhiteSpace(file) ? file : null;

    /// <summary>
    /// Gathers what the file <paramref name="root"/> says of other files into <paramref name="files"/>: what a tool's
    /// configuration it holds names, as that tool finds it (<see cref="ConfigExtends.PackageMembers"/>); what its runners'
    /// sections load, each path as Node looks for a module where it is written as one - from the package's directory, or
    /// the root the section, or a project of Jest's <c>projects</c>, gives as its tool reads one there
    /// (<see cref="NpmTools.RootOfSection"/>, <see cref="NpmTools.Root"/>): Jest's <c>rootDir</c>, a project's own - and as a
    /// file where only its extension says it is; and what its <c>files</c> pack. A root given a value the reader does not read
    /// is marked (<see cref="NpmTools.RunnerLoad"/>): what the section loads may be any file of the package.
    /// </summary>
    private static void Says(JsonOutlineValue root, ProjectFiles files)
    {
        // The configuration of a tool the manifest holds, what it names found as that tool finds it.
        foreach (var (member, reader) in ConfigExtends.PackageMembers)
        {
            foreach (var (run, line) in ConfigExtends.Named(reader, root[member]))
            {
                files.ImportRun(run, line);
            }
        }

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

        foreach (var entry in (list?.Items ?? []).Select(item => CodeGraphIds.Slashed(item.NonEmpty?.Trim())).OfType<string>())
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

    /// <summary>The address roots of the package <paramref name="name"/> the file <paramref name="root"/> is: its entry's files, what its exports give the names under it, and its directory where it has none.</summary>
    private static IReadOnlyList<ExtractAddressRoot> Roots(string name, JsonOutlineValue root)
    {
        var roots = new ProjectRoots();
        var exports = root["exports"];

        // What its exports give it as they give a name under it: a target alone (PackageExports.IsTarget).
        foreach (var file in PackageManifest.Strings(ConfigExtends.Entry(exports)).Select(file => file.Text!).Where(PackageExports.IsTarget))
        {
            roots.AddFile(name, file, either: true, group: 0);
        }

        // Its fields, each one it may be: which a run reads - a bundler's source or module, Node's main, TypeScript's types - no
        // file says, as no file says which condition of its exports one takes. A group after its exports': candidates exactly
        // where the tree holds none of the files those give - the link tries each of those first, whether the tree holds it or
        // not, so one that comes or goes moves what the name links.
        foreach (var file in EntryFiles(root))
        {
            roots.AddFile(name, file, either: true, group: FieldsGroup);
        }

        foreach (var file in Indexes)
        {
            roots.AddFile(name, file, either: false, group: 0);
        }

        // The names under it its exports give, whatever condition each target is of, each tried as a path of code is.
        roots.AddExports($"{NodePaths.ExportsLookup}{name}/", exports is null ? [] : ConfigExtends.Keys(exports), value => PackageManifest.Strings(value).Select(file => file.Text!));

        // Where a package names what it exports - "exports": null names none - nothing else of it is imported.
        if (exports is null or { Kind: JsonValueKind.Null })
        {
            roots.AddDirectory($"{name}/", ".");
        }

        // TypeScript's own lookup of a configuration a tsconfig extends by the package's name.
        ConfigExtends.TypeScriptRoots(roots, name, root);

        return roots.All;
    }
}
