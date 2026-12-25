using System.Runtime.CompilerServices;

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

    /// <summary>
    /// The sections of <c>package.json</c> that hold a runner's configuration, whose paths are read as what it loads
    /// (<see cref="Loaded"/>): a tool's that names files by a reading of its own is read by that reading
    /// (<see cref="ConfigExtends.PackageMembers"/>) - Babel's <c>babel</c> among them.
    /// </summary>
    public static IReadOnlyList<string> Sections { get; } = ["jest", "mocha"];

    /// <summary>
    /// The kind of the mark of what a runner's configuration has the runner load that its reading does not read - a value it
    /// does not read, the rest of a file it stops reading - in code, JSON or YAML alike: the sign of each of those languages' limit that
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
    /// <c>../</c>, <c>&lt;rootDir&gt;/</c>), and as a file where only its extension says it is one; one written as a path of
    /// the machine (<see cref="CodeGraphTreeRoot.IsAbsolute"/>) as that path alone, whatever directory the rest are from, as
    /// Node looks for a module, its separators forward ones (jest-config 30.5.2: <c>replaceRootDirInPath</c> leaves it as it is
    /// and <c>resolve</c> finds that module; vitest 3.0.0: <c>resolvePath</c> takes it as a module, else <c>resolve(root, path)</c>,
    /// itself; mocha 11.7.0: <c>handleRequires</c> takes it by <c>path.resolve(mod)</c>); none where it names a package's module - <c>jsdom</c>,
    /// <c>ts-jest/presets/default</c> - or is no path at all. Each is imported as a path is
    /// (<see cref="CodeImportForms.OfPath"/>).
    /// </summary>
    /// <param name="text">The string, as the configuration holds it.</param>
    /// <param name="from">The directory its paths are from, from the configuration's own.</param>
    public static IReadOnlyList<string> Loaded(string text, string from)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (CodeGraphTreeRoot.IsAbsolute(text))
        {
            var machine = CodeGraphIds.Slashed(text);
            return PackageManifest.IsPath(machine) ? [.. PackageManifest.Module(machine)] : [];
        }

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
            .. CodeTestFrameworks.CypressConfigurations, "cypress.json",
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
    /// The key a runner's configuration names the directory it names its loads from by (<see cref="Loads"/>, <see cref="Loaded"/>),
    /// by the configuration's file name, and whether it reaches into the objects inside the one that holds it - the one rule of
    /// every reader of a runner's configuration that says so. Jest's <c>rootDir</c> is the configuration's, or a project's of its
    /// <c>projects</c>, alone: a project that gives none names its files from the configuration's directory, not from the root
    /// around it (jest-config 30.5.2: <c>readConfigFileAndSetRootDir</c> joins a relative one to the file's directory,
    /// <c>readInitialOptions</c> gives a project the parent configuration's directory). Vitest's and Vite's <c>root</c> is of the
    /// object that holds it and every one inside it, the nearest taken: <c>test.root</c> before the top's <c>root</c>, a
    /// workspace's project's own before none (vitest 3.0.0: <c>resolveConfig</c> resolves setupFiles and globalSetup by
    /// <c>resolvePath(file, resolved.root)</c>, its plugins take <c>test.root || root</c>, and a project's is joined to the
    /// workspace file's directory). Each is from the directory the run starts in, read as the configuration's own, as every path
    /// of these readers is - so one a configuration merged into the run's gives is from the run's configuration's directory,
    /// and only one joined to <c>__dirname</c> from its own file's (<see cref="ExtractRoot.Beside"/>). None for the rest: Playwright names its global set-up and tear-down from the configuration's
    /// directory (playwright 1.56.0: <c>resolveScript(s, configDir)</c>), Mocha what it requires from the directory the run
    /// starts in (mocha 12.0.3: <c>handleRequires</c>), and Cypress its support file from its project's, by its documentation.
    /// </summary>
    /// <param name="name">The configuration's file name, with no directory.</param>
    public static (string Key, bool Reaches)? RootOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.StartsWith("jest.config.", StringComparison.Ordinal) ? ("rootDir", false)
            : name.StartsWith("vitest.config.", StringComparison.Ordinal) || name.StartsWith("vitest.workspace.", StringComparison.Ordinal) || name.StartsWith("vite.config.", StringComparison.Ordinal) ? ("root", true)
            : null;
    }

    /// <summary>
    /// The key a section of package.json (<see cref="Sections"/>) names the directory it names its loads from by, read as its
    /// tool's own configuration file is (<see cref="RootOf"/>): Jest's section as a <c>jest.config.json</c>.
    /// </summary>
    /// <param name="section">The section's name.</param>
    public static (string Key, bool Reaches)? RootOfSection(string section) => RootOf($"{section}.config.json");

    /// <summary>
    /// The directory a root a configuration gives (<see cref="RootOf"/>) names its loads from, its value a string written
    /// <paramref name="text"/>: the string, from the configuration's directory - one that begins with Jest's
    /// <c>&lt;rootDir&gt;</c>, the configuration's directory, what follows it from there, the directory itself where nothing does
    /// (jest-config's <c>replaceRootDirInPath</c>, by which it reads a project's <c>rootDir</c>); <see cref="RunnerRoot.NoneGiven"/>
    /// where it is blank, which each runner takes as none given; <see cref="RunnerRoot.Untold"/> where it is no string -
    /// <see langword="null"/> - or one written from a root of the machine (<see cref="CodeGraphTreeRoot.IsRooted"/>), which names no
    /// directory the tree's paths are from.
    /// </summary>
    /// <param name="text">The root's string; <see langword="null"/> where its value is none.</param>
    public static RunnerRoot Root(string? text)
        => text is null ? RunnerRoot.Untold
            : string.IsNullOrWhiteSpace(text) ? RunnerRoot.NoneGiven
            : text.StartsWith(RootDirectory[..^1], StringComparison.Ordinal) ? new RunnerRoot(text[(RootDirectory.Length - 1)..].TrimStart('/', '\\') is { Length: > 0 } rest ? rest : ".", false)
            : CodeGraphTreeRoot.IsRooted(text) ? RunnerRoot.Untold
            : new RunnerRoot(text, false);

    /// <summary>
    /// Imports what a runner's configuration written as data - JSON or YAML: jest.config.json, .mocharc.json, .mocharc.yml,
    /// cypress.json, vitest.workspace.json - has the runner load before or around the tests: each string a member of that name
    /// (<see cref="Loads"/>) holds - alone, or however deep in its lists and objects - read as package.json's sections' are
    /// (<see cref="Loaded"/>), from the root the object that holds the member gives (<see cref="RootOf"/>), or the file's
    /// directory, each the first of the paths it is tried as that the tree holds; a value that is a YAML alias is read as the
    /// value its anchor names, wherever that is. A member of such a name inside what another loads is that one's alone. What
    /// the reading cannot tell is marked (<see cref="RunnerLoad"/>), a doubt of every change below the file's projects, never
    /// nothing: such a value that is an alias whose anchor the file does not hold, a merge of one anywhere in the file, which
    /// may bring such a member, and a root its loads are named from that is no string. Read on stacks of its own, each value
    /// once however many members reach it, and what each such member holds once the file is gone through, a counted step each.
    /// </summary>
    /// <param name="root">The file's value, as its reader walks it.</param>
    /// <param name="name">The file's name, with no directory.</param>
    /// <param name="links">What the file says of other files.</param>
    /// <param name="marks">The file's marks, where what is not read is marked.</param>
    internal static void LoadsOf(IDataValue root, string name, FileLinks links, DataNodes marks)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(marks);

        var rule = RootOf(name);
        var anchored = new Dictionary<object, IDataValue>(ReferenceEqualityComparer.Instance);
        var loads = new List<(string Key, IDataValue Value, int Line, IDataValue Holder)>();

        // By each object that gives a root, the last it gives and its line; by each value, the one around it, where a root
        // reaches inside.
        var roots = new Dictionary<IDataValue, (RunnerRoot Root, int Line)>(ReferenceEqualityComparer.Instance);
        var around = new Dictionary<IDataValue, IDataValue>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(IDataValue Value, bool Loaded)>([(root, false)]);

        while (pending.TryPop(out var next))
        {
            Work.Step();
            var (value, loaded) = next;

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
                // What a load holds is its own: a member inside it names nothing the runner loads or roots of its own.
                var load = !loaded && place.Name is { } key && Loads.Contains(key);

                if (!loaded && rule is { } given && place.Name == given.Key)
                {
                    roots[value] = (Root(member.String), line);
                }
                else if (load)
                {
                    loads.Add((place.Name!, member, line, value));
                }

                if (rule is { Reaches: true })
                {
                    around[member] = value;
                }

                pending.Push((member, loaded || load));
            }
        }

        var froms = new Dictionary<IDataValue, (RunnerRoot Root, int Line)?>(ReferenceEqualityComparer.Instance);
        var unread = new HashSet<int>();

        // Each value of every member, however many reach it - an anchor's for each alias of it - walked once from each root
        // its members are named from, each walk's imports its own: in the order the file writes them, each string a list or
        // an object holds, a transformer's options, a module mapping's files.
        var seen = new HashSet<(object Value, string From)>(Walked.Instance);

        foreach (var (key, value, line, holder) in loads)
        {
            var from = rule is null ? null : From(holder);

            if (from is { Root.Unread: true, Line: var rootLine } && unread.Add(rootLine))
            {
                marks.Wide(rootLine, "the root the files it loads are named from, given a value the reader does not read", RunnerLoad);
            }

            var directory = from?.Root.Directory ?? ".";
            var held = new Stack<(IDataValue Value, int Line)>([(Anchored(value), line)]);

            while (held.TryPop(out var one))
            {
                Work.Step();

                if (!seen.Add((one.Value.Identity ?? one.Value, directory)))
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
                else if (one.Value.Text is { } text && Loaded(text, directory) is { Count: > 0 } tried)
                {
                    links.File(one.Line, tried);
                }
            }
        }

        // The value an alias names, which the walk met where its anchor is; any other, itself.
        IDataValue Anchored(IDataValue value)
            => value.Alias is { Target: { } target } && anchored.TryGetValue(target, out var named) ? named : value;

        // The root the members of holder are named from: its own; where a root reaches inside, the nearest around it - each
        // value's found once, by a walk up to the first known and back down.
        (RunnerRoot Root, int Line)? From(IDataValue holder)
        {
            var unknown = new List<IDataValue>();
            (RunnerRoot Root, int Line)? found = null;

            for (IDataValue? at = holder; at is not null; at = rule is { Reaches: true } ? around.GetValueOrDefault(at) : null)
            {
                if (froms.TryGetValue(at, out found))
                {
                    break;
                }

                unknown.Add(at);

                if (roots.TryGetValue(at, out var own) && own.Root.Given)
                {
                    found = own;
                    break;
                }
            }

            foreach (var at in unknown)
            {
                froms[at] = found;
            }

            return found;
        }
    }

    /// <summary>A value walked from a root, the value by its reference and the root by its text.</summary>
    private sealed class Walked : IEqualityComparer<(object Value, string From)>
    {
        public static Walked Instance { get; } = new();

        public bool Equals((object Value, string From) x, (object Value, string From) y)
            => ReferenceEquals(x.Value, y.Value) && string.Equals(x.From, y.From, StringComparison.Ordinal);

        public int GetHashCode((object Value, string From) obj)
            => HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Value), StringComparer.Ordinal.GetHashCode(obj.From));
    }

    /// <summary><paramref name="name"/> with each of <paramref name="extensions"/>.</summary>
    private static IEnumerable<string> Each(string name, params string[] extensions) => extensions.Select(extension => $"{name}.{extension}");
}

/// <summary>
/// What a root a runner's configuration gives names its loads from (<see cref="NpmTools.Root"/>): a directory, from the
/// configuration's; none, where it is blank, which each runner takes as none given; or one the reading cannot tell.
/// </summary>
/// <param name="Directory">The directory, from the configuration's; <see langword="null"/> where none is given or it is not read.</param>
/// <param name="Unread">Whether it is one the reading cannot tell.</param>
internal readonly record struct RunnerRoot(string? Directory, bool Unread)
{
    /// <summary>
    /// Whether it is joined to the configuration's own directory - <c>path.resolve(__dirname, 'src')</c> - rather than written
    /// alone, which a runner names from the directory the run starts in (<see cref="ExtractRoot.Beside"/>).
    /// </summary>
    public bool Beside { get; init; }

    /// <summary>A blank root: none given.</summary>
    public static RunnerRoot NoneGiven => default;

    /// <summary>A root the reading cannot tell.</summary>
    public static RunnerRoot Untold => new(null, true);

    /// <summary>Whether it gives one: a directory, or one the reading cannot tell.</summary>
    public bool Given => Directory is not null || Unread;
}
