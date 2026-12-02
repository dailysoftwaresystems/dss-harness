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

    /// <summary><paramref name="name"/> with each of <paramref name="extensions"/>.</summary>
    private static IEnumerable<string> Each(string name, params string[] extensions) => extensions.Select(extension => $"{name}.{extension}");
}
