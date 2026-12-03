namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The tools Node packages are built and tested with, each by its documentation: the package managers and Node, the
/// runners whose tests the graph reads (<see cref="CodeTestFrameworks"/>) and Karma, which runs two of them, and what
/// compiles or bundles code for those - never what only checks, formats or measures it. Every name here is one its tool
/// looks for by itself, in every form it takes, but for the TypeScript configurations other than <c>tsconfig.json</c>,
/// which the frameworks' command lines make and then give their compilers by name.
/// </summary>
/// <remarks>
/// What is looked for above a package as well as beside it is what a tool reads from there: what the package managers and
/// the workspaces' task runners keep for every package below, what a compiler or a runner goes up to look for, and the
/// configuration of every runner, since each may run the tests of the packages below its own directory.
/// </remarks>
internal static class NpmTools
{
    /// <summary>The extensions of a configuration that is code, as Node and TypeScript load one.</summary>
    private static readonly string[] Code = ["js", "cjs", "mjs", "ts", "cts", "mts"];

    /// <summary>The sections of <c>package.json</c> that hold a tool's configuration.</summary>
    public static IReadOnlyList<string> Sections { get; } = ["babel", "jest", "mocha"];

    /// <summary>
    /// The kind of the mark of what a runner's configuration has the runner load that its reading does not read - a value it
    /// does not read, the rest of a file it stops reading - in code, JSON or YAML alike: each such mark a doubt of every change
    /// below the file's projects (<see cref="ExtractDynamic.ProjectWide"/>), the sign of each of those languages' limit that
    /// says it (<see cref="CodeGraphLimit.Signs"/>).
    /// </summary>
    internal const string RunnerLoad = "runner-load";

    /// <summary>The directory Jest's own configuration names its files from, as it writes it.</summary>
    public const string RootDirectory = "<rootDir>/";

    /// <summary>
    /// The runners' configurations, by the name each is written under before its extension, that the runner reads for the
    /// files it loads before or around the tests (<see cref="Loads"/>): Jest's, Vitest's - its own, its workspace's, and
    /// Vite's, which holds its test section - Playwright's, Mocha's and Cypress's.
    /// </summary>
    public static IReadOnlySet<string> Runners { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "jest.config", "vitest.config", "vitest.workspace", "vite.config", "playwright.config", ".mocharc", "cypress.config", "cypress",
    };

    /// <summary>
    /// The keys of a runner's configuration that name the files it loads before or around the tests, whatever object holds
    /// them: Jest's and Vitest's set-up files, a global set-up or tear-down, what Mocha requires or loads first
    /// (<c>file</c>), Cypress's support file, and the code Jest and Vitest run the tests in or with - a test environment,
    /// its transformers and module mappings, a resolver, a runner, a sequencer, a snapshot resolver.
    /// </summary>
    public static IReadOnlySet<string> Loads { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "setupFiles", "setupFilesAfterEnv", "globalSetup", "globalTeardown", "require", "file", "supportFile",
        "testEnvironment", "environment", "transform", "moduleNameMapper", "resolver", "runner", "testRunner", "testSequencer", "snapshotResolver",
    };

    /// <summary>Whether the file named <paramref name="name"/> is a runner's configuration (<see cref="Runners"/>), whatever extension it has.</summary>
    /// <param name="name">A file's name, with no directory.</param>
    public static bool IsRunnerConfiguration(string name)
        => name.LastIndexOf('.') is var dot and > 0 && Runners.Contains(name[..dot]);

    /// <summary>
    /// The paths a tool tries <paramref name="text"/> as, a string of its configuration that may name a file it loads, the one
    /// rule of every configuration that says so: from <paramref name="from"/> - or from Jest's own root, where
    /// <see cref="RootDirectory"/> begins it - as Node looks for a module where it is written as one (<c>./</c>,
    /// <c>../</c>, <c>&lt;rootDir&gt;/</c>), and as a file where only its extension says it is one; none where it names a
    /// package's module - <c>jsdom</c>, <c>ts-jest/presets/default</c> - or is no path at all.
    /// </summary>
    /// <param name="text">The string, as the configuration holds it.</param>
    /// <param name="from">The directory its paths are from, from the configuration's own.</param>
    public static IReadOnlyList<string> Loaded(string text, string from)
    {
        ArgumentNullException.ThrowIfNull(text);

        var rooted = text.StartsWith(RootDirectory, StringComparison.Ordinal);
        var path = rooted ? text[RootDirectory.Length..] : text;

        if (!PackageManifest.IsPath(path) || ProjectFiles.Join(from, path) is not { } file)
        {
            return [];
        }

        // Any other name is a package's: jsdom, ts-jest/presets/default.
        return rooted || path.StartsWith("./", StringComparison.Ordinal) || path.StartsWith("../", StringComparison.Ordinal) ? [.. PackageManifest.Module(file)]
            : CodeGraphIds.FileName(path).Contains('.', StringComparison.Ordinal) ? [file]
            : [];
    }

    /// <summary>The extensions a file a tool loads is tried with where it is named without one.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [.. Code.Select(extension => $".{extension}"), ".jsx", ".tsx", ".json"];

    /// <summary>What the tools look for, and their programs.</summary>
    public static PackageTools Tools { get; } = new(
        [
            // Node, whose test runner it configures, and the environments it and Vite load.
            "node.config.json", ".env", ".env.local", ".env.test", ".env.test.local",

            // What the runners load of their own besides their configuration.
            "test/mocha.opts",
            .. Each("cypress/support/e2e", "js", "jsx", "ts", "tsx"),
            .. Each("cypress/support/component", "js", "jsx", "ts", "tsx"),
            .. Each("cypress/support/index", "js", "jsx", "ts", "tsx"),
            .. Each("cypress/plugins/index", "js", "ts"),

            // Compilers: Babel, and the TypeScript configurations the frameworks make.
            ".babelrc", .. Each(".babelrc", "js", "cjs", "mjs", "cts", "json"),
            .. Each("tsconfig", "app.json", "base.json", "build.json", "lib.json", "node.json", "spec.json", "test.json"),

            // Bundlers.
            .. Each("webpack.config", Code), .. Each("rollup.config", Code), .. Each("rspack.config", Code), ".parcelrc",

            // Frameworks that bundle.
            "angular.json", "project.json",
            .. Each("next.config", Code), .. Each("nuxt.config", Code), .. Each("svelte.config", Code), .. Each("vue.config", Code),
            .. Each("astro.config", Code), .. Each("metro.config", [.. Code, "json"]),
        ],
        [
            // The package managers and Node: where packages come from, what they are locked to, and Node's version.
            ".npmrc", "package-lock.json", "npm-shrinkwrap.json", ".yarnrc", ".yarnrc.yml", "yarn.lock", ".pnpmfile.cjs", "pnpm-lock.yaml", "pnpm-workspace.yaml",
            "bun.lock", "bun.lockb", "bunfig.toml", ".node-version", ".nvmrc",

            // The workspaces' task runners.
            "lerna.json", "nx.json", "turbo.json",

            // The runners.
            .. Each("jest.config", [.. Code, "json"]),
            .. Each("vitest.config", Code), .. Each("vitest.workspace", [.. Code, "json"]), .. Each("vite.config", Code),
            .. Each("playwright.config", Code),
            .. Each("cypress.config", "js", "cjs", "mjs", "ts"), "cypress.json",
            .. Each(".mocharc", "js", "cjs", "mjs", "json", "jsonc", "yaml", "yml"),
            .. Each("spec/support/jasmine", "json", "js", "mjs"), .. Each("spec/support/jasmine-browser", "json", "js", "mjs"),
            .. Each("karma.conf", "js", "cjs", "mjs", "ts", "coffee"), .. Each(".config/karma.conf", "js", "cjs", "mjs", "ts", "coffee"),

            // The compilers that look above.
            .. Each("babel.config", "js", "cjs", "mjs", "cts", "ts", "json"),
            ".swcrc", ".browserslistrc", "browserslist",
            ".postcssrc", .. Each(".postcssrc", [.. Code, "json", "yaml", "yml"]), .. Each("postcss.config", Code),
        ],
        new HashSet<string>(StringComparer.Ordinal)
        {
            "node", "bun", "ts-node", "tsx",
            "jest", "vitest", "playwright", "mocha", "_mocha", "jasmine", "jasmine-browser-runner", "cypress", "karma", "react-scripts",
            "babel", "babel-node", "tsc", "swc", "vue-tsc",
            "vite", "webpack", "webpack-cli", "rollup", "rspack", "esbuild", "parcel",
            "ng", "nx", "next", "nuxt", "astro", "vue-cli-service", "metro", "react-native",
        },
        new HashSet<string>(StringComparer.Ordinal) { "tsc", "vue-tsc" });

    /// <summary>
    /// Imports what a runner's configuration written as data - JSON or YAML: jest.config.json, .mocharc.json, .mocharc.yml,
    /// cypress.json - has the runner load before or around the tests: each string a member of that name
    /// (<see cref="Loads"/>), however deep, holds - alone, or however deep in its lists and objects - read as package.json's
    /// sections' are (<see cref="Loaded"/>) - from the file's directory, or the <c>rootDir</c> its top gives - each the first
    /// of the paths it is tried as that the tree holds; a value that is a YAML alias is read as the value its anchor names,
    /// wherever that is. What the reading cannot tell is marked (<see cref="RunnerLoad"/>), a doubt of every change below the
    /// file's projects, never nothing: such a value that is an alias whose anchor the file does not hold, and a merge of one
    /// anywhere in the file, which may bring such a member. Read on stacks of its own, each value once, and what each such
    /// member holds once the file is gone through.
    /// </summary>
    /// <param name="root">The file's value, as its reader walks it.</param>
    /// <param name="links">What the file says of other files.</param>
    /// <param name="marks">The file's marks, where what is not read is marked.</param>
    internal static void LoadsOf(IDataValue root, FileLinks links, DataNodes marks)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(marks);

        var from = root.Members.Where(member => member.Place.Name == "rootDir").Select(member => member.Value.Text).LastOrDefault(text => !string.IsNullOrWhiteSpace(text)) ?? ".";
        var anchored = new Dictionary<object, IDataValue>(ReferenceEqualityComparer.Instance);
        var loads = new List<(string Key, IDataValue Value, int Line)>();
        var pending = new Stack<IDataValue>([root]);

        while (pending.TryPop(out var value))
        {
            if (value.Identity is { } identity)
            {
                anchored.TryAdd(identity, value);
            }

            foreach (var (alias, line) in value.Unmerged)
            {
                marks.Wide(line, $"a merge of the alias *{alias}, whose anchor the file does not hold, which may bring what the runner loads", RunnerLoad);
            }

            foreach (var (place, line, member) in value.Members)
            {
                if (place.Name is { } name && Loads.Contains(name))
                {
                    loads.Add((name, member, line));
                }

                pending.Push(member);
            }
        }

        // Each string such a member holds, however deep - a list's items, an object's values: a transformer's options, a
        // module mapping's files - in the order the file writes them, each value an anchor names read once a member.
        foreach (var (key, value, line) in loads)
        {
            var seen = new HashSet<IDataValue>(ReferenceEqualityComparer.Instance);
            var held = new Stack<(IDataValue Value, int Line)>([(Anchored(value), line)]);

            while (held.TryPop(out var one))
            {
                if (!seen.Add(one.Value))
                {
                    continue;
                }

                if (one.Value.Holds)
                {
                    foreach (var item in one.Value.Members.Reverse())
                    {
                        held.Push((Anchored(item.Value), item.Line));
                    }
                }
                else if (one.Value.Alias is { } alias)
                {
                    marks.Wide(one.Line, $"what {key} loads, given the alias *{alias.Name}, whose anchor the file does not hold", RunnerLoad);
                }
                else if (one.Value.Text is { } text && Loaded(text, from) is { Count: > 0 } tried)
                {
                    links.File(one.Line, tried);
                }
            }
        }

        // The value an alias names, which the walk met where its anchor is; any other, itself.
        IDataValue Anchored(IDataValue value)
            => value.Alias is { Target: { } target } && anchored.TryGetValue(target, out var named) ? named : value;
    }

    /// <summary><paramref name="name"/> with each of <paramref name="extensions"/>.</summary>
    private static IEnumerable<string> Each(string name, params string[] extensions) => extensions.Select(extension => $"{name}.{extension}");
}
