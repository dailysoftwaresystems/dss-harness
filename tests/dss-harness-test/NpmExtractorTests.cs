using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>A Node package's package.json, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class NpmExtractorTests : CodeGraphExtractorContractTests<NpmExtractor>
{
    private const string Workspace = """
        {
          "name": "workspace",
          "private": true,
          "workspaces": ["packages/*"],
          "devDependencies": {
            "@acme/shapes": "workspace:*",
            "typescript": "^5.6.0"
          }
        }
        """;

    private const string Shapes = """
        {
          "name": "@acme/shapes",
          "description": "Shapes to draw. And to measure.",
          "type": "module",
          "exports": {
            ".": {
              "import": "./src/index.ts",
              "require": "./dist/index.cjs"
            },
            "./geometry": "./src/geometry.ts",
            "./parts/*": "./src/parts/*",
            "./private/*": null
          },
          "dependencies": {
            "@acme/geometry": "workspace:*",
            "lodash": "^4.17.21"
          },
          "peerDependencies": {
            "react": ">=18"
          }
        }
        """;

    private const string Geometry = """
        {
          "name": "@acme/geometry",
          "main": "lib/index.js",
          "optionalDependencies": { "@acme/shapes": "*" }
        }
        """;

    private const string Tools = """
        {
          "files": ["dist", "types/*", "!dist/test"],
          "scripts": { "test": "jest --config ../geometry/package.json && node -r ./setup" },
          "jest": { "rootDir": "src", "setupFiles": ["<rootDir>/setup", "./other.js"] }
        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("packages/tools/package.json", Tools)
        {
            Edges = [new("file:packages/tools/package.json", "file:packages/geometry/package.json", CodeEdgeKinds.Imports, 3, CodeConfidences.Exact)],
        },
        new("package.json", Workspace)
        {
            Nodes = [new("npm:package.json", CodeNodeKinds.Project, (1, 9))],
            Edges = [new("npm:package.json", "npm:packages/shapes/package.json", CodeEdgeKinds.ProjectReference, 6, CodeConfidences.Unique)],
        },
        new("packages/shapes/package.json", Shapes)
        {
            Nodes = [new("npm:packages/shapes/package.json", CodeNodeKinds.Project, (1, 21))],
            Edges = [new("npm:packages/shapes/package.json", "npm:packages/geometry/package.json", CodeEdgeKinds.ProjectReference, 15, CodeConfidences.Unique)],
        },
        new("packages/geometry/package.json", Geometry)
        {
            Nodes = [new("npm:packages/geometry/package.json", CodeNodeKinds.Project, (1, 5))],
            Edges = [new("npm:packages/geometry/package.json", "npm:packages/shapes/package.json", CodeEdgeKinds.ProjectReference, 4, CodeConfidences.Unique)],
        },

        // A manifest that is no object, and one whose jest section's projects name their files from their own rootDir - one
        // the reader cannot tell - so a change of what it says of either is a change of its stored extract.
        new("broken/package.json", "[\"shapes\"]\n"),
        new("rooted/package.json", "{\n  \"name\": \"rooted\",\n  \"jest\": {\n    \"rootDir\": \"src\",\n    \"setupFiles\": [\"<rootDir>/setup.js\"],\n    \"projects\": [{ \"rootDir\": 2, \"setupFiles\": [\"<rootDir>/other.js\"] }]\n  }\n}\n"),
    ];

    /// <summary>
    /// A package is a project named by its name, its header the line that names it and its summary its description's first
    /// sentence; each package it depends on - in its dependencies, its dev, peer and optional ones - is a reference to that
    /// package by its name; its address roots are its entry - its exports' . conditions in the order written, then its
    /// source, module, main, types and typings, then the usual index files, each tried as TypeScript and Node try a path,
    /// TypeScript's first - and each subpath its exports name, a pattern's a directory's and a blocked one's none; a package that
    /// names its exports has no root of its directory.
    /// </summary>
    [Fact]
    public void APackage_IsNamedByItsName_ReferencesWhatItDependsOn_AndRootsItsAddresses()
    {
        var extract = Read("packages/shapes/package.json", Shapes);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal(("@acme/shapes", "\"name\": \"@acme/shapes\",", "Shapes to draw."), (node.Name, node.Signature, node.Summary));
        Assert.Equal([("@acme/geometry", 15), ("lodash", 16), ("react", 19)], extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.All(extract.References, reference => Assert.Equal(CodeEdgeKinds.ProjectReference, reference.Kind));
        Assert.Equal(
            ["src/index.ts", "dist/index.cts", "dist/index.d.cts", "dist/index.cjs", .. Indexes.Except(["src/index.ts"])],
            extract.AddressRoots.Where(root => root.Prefix == "@acme/shapes").Select(root => root.Directory));
        Assert.All(extract.AddressRoots.Where(root => root.Prefix == "@acme/shapes"), root => Assert.True(root.Whole));
        Assert.Equal(
            [("@acme/shapes/geometry", "src/geometry.ts", true), ("@acme/shapes/parts/", "src/parts", false)],
            extract.AddressRoots.Where(root => root.Prefix != "@acme/shapes").Select(root => (root.Prefix, root.Directory, root.Whole)));
        Assert.All(extract.AddressRoots, root => Assert.False(root.Local));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// An entry is what its exports give whatever shape they take - a string, an array of fallbacks, an object of
    /// conditions with no subpath, nested conditions, a subpath's array - then its fields, each file once, each tried with
    /// TypeScript's source first; a subpath pattern whose * is not its last character, one mapped to no pattern or to a
    /// place whose * does not follow a / and end it, one with no * mapped to a pattern, and what lies outside ./ is no root.
    /// </summary>
    [Fact]
    public void AnEntry_IsWhatItsExportsGive_ThenItsFields_EachFileOnce()
    {
        string[] Whole(string text)
            => [.. Read("package.json", text).AddressRoots.Where(root => root.Whole && root.Prefix == "p").Select(root => root.Directory).Except(Indexes)];

        Assert.Equal(
            ["x.ts", "x.tsx", "x.d.ts", "x.js", "lib/main.ts", "lib/main.tsx", "lib/main.d.ts", "lib/main.js"],
            Whole("""{ "name": "p", "exports": "./x.js", "main": "lib/main.js", "module": "./x.js" }"""));
        var once = Read("package.json", """{ "name": "p", "exports": "./x.js", "module": "./x.js", "main": "x.js" }""").AddressRoots;
        Assert.Equal(once.Distinct(), once);
        Assert.Equal(["x.ts", "x.tsx", "x.d.ts", "x.js", .. Indexes], once.Select(root => root.Directory));
        Assert.Equal(["e.mts", "e.d.mts", "e.mjs", "f.json"], Whole("""{ "name": "p", "exports": ["./e.mjs", "./f.json"] }"""));
        Assert.Equal(
            ["esm/index.ts", "esm/index.tsx", "esm/index.d.ts", "esm/index.js", "types/index.d.ts", "cjs/index.ts", "cjs/index.tsx", "cjs/index.d.ts", "cjs/index.js"],
            Whole("""{ "name": "p", "exports": { "node": { "import": "./esm/index.js", "types": "./types/index.d.ts" }, "default": "./cjs/index.js" } }"""));
        Assert.Equal(["a.ts", "a.tsx", "a.d.ts", "a.js", "b.css"], Whole("""{ "name": "p", "exports": { ".": ["./a.js", { "default": "./b.css" }] } }"""));
        Assert.Equal(["src/p.ts", "m.ts", "m.tsx", "m.d.ts", "m.js", "t.d.ts"], Whole("""{ "name": "p", "source": "src/p.ts", "module": "m.js", "main": "", "typings": "t.d.ts" }"""));

        var subpaths = Read("package.json", """
            { "name": "p", "exports": { "./a/*/b": "./a/*/b.js", "./c": "./c/*", "./d/*": "./d.js", "./e/*.js": "./e/*.js", "./g/*": "./src/g*", "x": "./x.js", "./f*": "./src/f/*", "./h": null } }
            """);

        Assert.Equal([("p/f", "src/f")], subpaths.AddressRoots.Where(root => root.Prefix != "p").Select(root => (root.Prefix, root.Directory)));
        Assert.Equal(("p/", "."), Assert.Single(Read("package.json", """{ "name": "p" }""").AddressRoots, root => !root.Whole) is var directory ? (directory.Prefix, directory.Directory) : default);
        Assert.Single(Read("package.json", """{ "name": "p", "exports": null }""").AddressRoots, root => root is { Prefix: "p/", Whole: false });
    }

    /// <summary>
    /// A file that is no JSON object - one that does not parse, an array, nothing - is a project named by its file,
    /// nothing in it read, the line it stops at marked dynamic - a doubt of every change below the project, for what its
    /// sections have its tools load first is not read; one with no name declares no address root and marks
    /// nothing. However deep it nests, it is read - a file nested a hundred arrays deep is an object like any other.
    /// </summary>
    [Fact]
    public void AFileThatIsNoObject_IsAProjectOfItsFileName_NothingReadAndTheLineItStopsAtMarked()
    {
        foreach (var (text, line) in new[]
        {
            ("{\n  \"name\": \"p\",\n  \"dependencies\": {\n    \"a\": 1,,\n", 4), ("{ \"name\": \"p\", // a comment\n}", 1), ("[\"name\"]", 1), ("", 1), ("{ \"name\": \"p\" }\n}", 2),
        })
        {
            var extract = Read("package.json", text);

            Assert.Equal("package.json", Assert.Single(extract.Nodes).Name);
            Assert.Empty(extract.References);
            Assert.Empty(extract.AddressRoots);
            var mark = Assert.Single(extract.Dynamic);

            Assert.Equal((line, JsonOutline.NotAnObject, true, true), (mark.Line, mark.Kind, mark.Unread, mark.ProjectWide));
            Assert.Null(extract.Items);
            CodeGraphContract.Signed(new NpmExtractor(), extract, "package.json");
        }

        var unnamed = Read("tool/package.json", "{ \"description\": \"no name\", \"name\": \"\" }");
        Assert.Equal("package.json", Assert.Single(unnamed.Nodes).Name);
        Assert.Empty(unnamed.AddressRoots);
        Assert.Empty(unnamed.Dynamic);
    }

    /// <summary>
    /// A bare import finds the file a package's roots give it, whichever language imports it: the entry the first of its
    /// files the repository holds, a subpath the file it names, a pattern's address the file under its directory; a path a
    /// package that names its exports does not export, and a package no repository's package has the name of, are found in
    /// none.
    /// </summary>
    [Fact]
    public void ABareImport_FindsTheFileAPackagesRootsGiveIt()
    {
        var linked = Link(
            ("packages/shapes/package.json", Shapes),
            ("packages/shapes/dist/index.cjs", "module.exports = { draw() {} };"),
            ("packages/shapes/src/geometry.ts", "export function area() {}"),
            ("packages/shapes/src/parts/circle.ts", "export class Circle {}"),
            ("packages/shapes/README.js", "export const readme = 1;"),
            ("app/main.ts", """
                import { draw } from '@acme/shapes';
                import { area } from '@acme/shapes/geometry';
                import { Circle } from '@acme/shapes/parts/circle';
                import { readme } from '@acme/shapes/README.js';
                import { chunk } from 'lodash';
                export function go() { draw(); area(); return new Circle(); }
                """));

        Assert.Equal(
            [
                ("file:app/main.ts", "file:packages/shapes/dist/index.cjs", 1), ("file:app/main.ts", "file:packages/shapes/src/geometry.ts", 2),
                ("file:app/main.ts", "file:packages/shapes/src/parts/circle.ts", 3),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
        Assert.Contains(new CodeEdge("typescript:app/main.ts.go", "typescript:packages/shapes/src/geometry.ts.area", CodeEdgeKinds.Calls, 6, CodeConfidences.Unique), linked.Edges);
        Assert.Contains(new CodeEdge("typescript:app/main.ts.go", "typescript:packages/shapes/src/parts/circle.ts.Circle", CodeEdgeKinds.Instantiates, 6, CodeConfidences.Unique), linked.Edges);
    }

    /// <summary>
    /// An entry written as Node takes it - with no extension, or a directory - finds the file Node finds, and a package that
    /// names no exports has every path under its directory imported by its name.
    /// </summary>
    [Fact]
    public void AnEntryWrittenWithNoExtension_OrADirectory_FindsTheFileNodeFinds()
    {
        var linked = Link(
            ("packages/old/package.json", """{ "name": "old", "main": "lib/index" }"""),
            ("packages/old/lib/index.js", "exports.a = 1;"),
            ("packages/old/lib/deep.js", "exports.b = 1;"),
            ("packages/dir/package.json", """{ "name": "dir", "main": "./lib" }"""),
            ("packages/dir/lib/index.js", "exports.c = 1;"),
            ("packages/cjs/package.json", """{ "name": "cjs", "main": "lib/main" }"""),
            ("packages/cjs/lib/main.cjs", "exports.d = 1;"),
            ("app/x.js", "const old = require('old');\nconst deep = require('old/lib/deep');\nconst dir = require('dir');\nconst cjs = require('cjs');"));

        Assert.Equal(
            [
                ("file:app/x.js", "file:packages/old/lib/index.js", 1), ("file:app/x.js", "file:packages/old/lib/deep.js", 2), ("file:app/x.js", "file:packages/dir/lib/index.js", 3),
                ("file:app/x.js", "file:packages/cjs/lib/main.cjs", 4),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>A line is the one the core counts whatever the file encodes before it: a byte order mark, CR LF endings, characters of two and four bytes.</summary>
    [Fact]
    public void ALine_IsTheOneTheCoreCounts_WhateverTheFileEncodesBeforeIt()
    {
        var extract = Read("package.json", "\uFEFF{\r\n  \"description\": \"\u00FC\u00E9 \U0001F600" + new string('\u00E9', 40) + "\",\r\n  \"name\": \"p\",\r\n  \"dependencies\": {\r\n    \"\u00E5\U0001F600\": \"1\",\r\n    \"b\": \"2\"\r\n  }\r\n}");

        Assert.Equal([5, 6], extract.References.Select(reference => reference.Line));
        Assert.Equal("\"name\": \"p\",", Assert.Single(extract.Nodes).Signature);
        Assert.Equal([4], Read("package.json", "\uFEFF{\n\"name\": \"p\",\n\"dependencies\": {\n\"a\": \"1\"\n}\n}").References.Select(reference => reference.Line));
        Assert.Equal(4, Assert.Single(Read("package.json", "\uFEFF{\r\n\"a\": 1,\r\n\"\U0001F600\": [\r\n1,,\r\n]}").Dynamic).Line);
    }

    /// <summary>The usual index files a package's entry is tried as last, each as TypeScript and then Node try it: what a package that names no entry has as its entry.</summary>
    private static IReadOnlyList<string> Indexes { get; } =
        [.. new NpmExtractor().Extract(new CodeFileInput("package.json", """{ "name": "p" }""")).AddressRoots.Where(root => root.Whole).Select(root => root.Directory)];

    /// <summary>
    /// An export's conditions nested a hundred thousand deep are read on a stack of the reader's own, in a child given a
    /// small stack: the file the innermost one names is the package's entry. A walk of the conditions that recursed once a
    /// level would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ConditionsAHundredThousandDeep_AreReadWhole()
        => Assert.Equal(new ChildRunAnswer(0, "x.ts x.tsx x.d.ts x.js", ""), await ChildRun.MethodAsync(typeof(NpmExtractorTests), nameof(HundredThousandConditions), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ConditionsAHundredThousandDeep_AreReadWhole"/>: the files the package's entry names, past its directory's indexes.</summary>
    internal static string HundredThousandConditions() => SmallStack.Run(() =>
    {
        var text = $"{{ \"name\": \"p\", \"exports\": {string.Concat(Enumerable.Repeat("{ \"import\": ", 100_000))}\"./x.js\"{new string('}', 100_000)} }}";

        return string.Join(' ', Read("package.json", text).AddressRoots.Where(root => root.Whole && root.Prefix == "p").Select(root => root.Directory).Except(Indexes));
    });

    /// <summary>
    /// A package imports what its tools look for, whether it parses or not: in its own directory what only they look for
    /// there, and in it and each directory above it what the package managers, the workspaces' tools, the compilers that
    /// look above and the runners do, each in every form it takes.
    /// </summary>
    [Fact]
    public void WhatThePackagesToolsLookFor_IsImported_AtEachLevelWhereTheyLookThere()
    {
        string[] beside =
        [
            "node.config.json", ".env", ".env.local", ".env.test", ".env.test.local",
            "test/mocha.opts",
            "cypress/support/e2e.js", "cypress/support/e2e.jsx", "cypress/support/e2e.ts", "cypress/support/e2e.tsx",
            "cypress/support/component.js", "cypress/support/component.jsx", "cypress/support/component.ts", "cypress/support/component.tsx",
            "cypress/support/index.js", "cypress/support/index.jsx", "cypress/support/index.ts", "cypress/support/index.tsx",
            "cypress/plugins/index.js", "cypress/plugins/index.ts",
            ".babelrc", ".babelrc.js", ".babelrc.cjs", ".babelrc.mjs", ".babelrc.cts", ".babelrc.json",
            "tsconfig.app.json", "tsconfig.base.json", "tsconfig.build.json", "tsconfig.lib.json", "tsconfig.node.json", "tsconfig.spec.json", "tsconfig.test.json",
            .. Code("webpack.config"), .. Code("rollup.config"), .. Code("rspack.config"), ".parcelrc",
            "angular.json", "project.json",
            .. Code("next.config"), .. Code("nuxt.config"), .. Code("svelte.config"), .. Code("vue.config"), .. Code("astro.config"), .. Code("metro.config"), "metro.config.json",
        ];
        string[] above =
        [
            ".npmrc", "package-lock.json", "npm-shrinkwrap.json", ".yarnrc", ".yarnrc.yml", "yarn.lock", ".pnpmfile.cjs", "pnpm-lock.yaml", "pnpm-workspace.yaml",
            "bun.lock", "bun.lockb", "bunfig.toml", ".node-version", ".nvmrc",
            "lerna.json", "nx.json", "turbo.json",
            .. Code("jest.config"), "jest.config.json", .. Code("vitest.config"), .. Code("vitest.workspace"), "vitest.workspace.json", .. Code("vite.config"), .. Code("playwright.config"),
            "cypress.config.ts", "cypress.config.mjs", "cypress.config.cjs", "cypress.config.js", "cypress.config.mts", "cypress.config.cts", "cypress.json",
            ".mocharc.js", ".mocharc.cjs", ".mocharc.mjs", ".mocharc.json", ".mocharc.jsonc", ".mocharc.yaml", ".mocharc.yml",
            "spec/support/jasmine.json", "spec/support/jasmine.js", "spec/support/jasmine.mjs",
            "spec/support/jasmine-browser.json", "spec/support/jasmine-browser.js", "spec/support/jasmine-browser.mjs",
            "karma.conf.js", "karma.conf.cjs", "karma.conf.mjs", "karma.conf.ts", "karma.conf.coffee",
            ".config/karma.conf.js", ".config/karma.conf.cjs", ".config/karma.conf.mjs", ".config/karma.conf.ts", ".config/karma.conf.coffee",
            "babel.config.js", "babel.config.cjs", "babel.config.mjs", "babel.config.cts", "babel.config.ts", "babel.config.json",
            ".swcrc", ".browserslistrc", "browserslist",
            ".postcssrc", .. Code(".postcssrc"), ".postcssrc.json", ".postcssrc.yaml", ".postcssrc.yml", .. Code("postcss.config"),
        ];

        ProjectExtracts.Found(new NpmExtractor(), "package.json", "{}", beside, above);
        ProjectExtracts.Found(new NpmExtractor(), "packages/shapes/package.json", "[", beside, above);

        static IEnumerable<string> Code(string name) => new[] { "js", "cjs", "mjs", "ts", "cts", "mts" }.Select(extension => $"{name}.{extension}");
    }

    /// <summary>
    /// A package imports each path its <c>babel</c>, <c>jest</c> and <c>mocha</c> sections load, however deep it is
    /// written - one written as a path, from its directory or Jest's <c>rootDir</c>, as a module is looked for but never
    /// as a directory's index, and one that only its extension says is a file as written - and none a key chooses files
    /// by, passes over or measures, none that is a package, a pattern, a mapping's or an address, none of a tool that
    /// only checks code, and none of its own entries.
    /// </summary>
    [Fact]
    public void WhatAPackagesSectionsLoad_IsImported_AndNothingTheyChooseOrThePackageIs()
    {
        static string Module(int line, string path)
            => $"{line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {path}{string.Concat(new[] { ".js", ".cjs", ".mjs", ".ts", ".cts", ".mts", ".jsx", ".tsx", ".json" }.Select(extension => $" | {path}{extension}"))}";

        Assert.Equal(
            [
                Module(2, "babel-plugin"), Module(2, "../shared"),
                Module(5, "../app/test/setup"), Module(5, "../app/mocks/style.js"), Module(6, "../app/local"), "6: ../app/reporter.js",
                Module(10, "hooks"), "10: test/start.ts",
            ],
            ProjectExtracts.Written(new NpmExtractor(), "lib/package.json", """
                {
                  "babel": { "presets": ["@babel/env", ["./babel-plugin", {}], "../shared"], "only": ["./only.js"], "ignore": ["./ignored.js"] },
                  "jest": {
                    "rootDir": "../app", "preset": "ts-jest/presets/default", "testMatch": ["./a.test.js"], "roots": ["<rootDir>/src"], "coverageReporters": ["./coverage.js"],
                    "setupFiles": ["<rootDir>/test/setup"], "moduleNameMapper": { "\\.css$": "<rootDir>/mocks/style.js", "^@/(.*)$": "<rootDir>/src/$1" },
                    "transform": { "a": ["./local", { "b": "https://a.example/b.js" }] }, "reporters": ["default", "reporter.js", "./lib/**/*.js", "a b.js", ""],
                    "collectCoverageFrom": ["./c.js"], "testPathIgnorePatterns": ["./d.js"], "testRegex": "./e.js", "maxWorkers": 2
                  },
                  "eslintConfig": { "extends": "./eslint.js" }, "main": "./main.js", "bin": { "run": "./bin.js" }, "types": "./main.d.ts", "browser": "./browser.js",
                  "mocha": { "require": ["./hooks", "test/start.ts", "ts-node/register"], "spec": ["./f.js"], "watchFiles": ["./g.js"], "watch-files": ["./h.js"], "files": ["./i.js"], "include": ["./j.js"], "exclude": ["./k.js"] }
                }
                """));
    }

    /// <summary>
    /// A package imports the file a script gives one of its tools by an option, written in one word with its value or as
    /// the word after it, whatever its quotes and its separators: a configuration as written, and a module as one is
    /// looked for. A compiler's project, and each it is told to build, is the file given or else the one in that
    /// directory. An option of a command that names no such tool, one that names no file, a value that is another option
    /// or no path, and a word that is no option's value give none.
    /// </summary>
    [Fact]
    public void WhatAScriptGivesATool_IsImported_AndNothingAnyOtherCommandIsGiven()
    {
        string[] Given(string command) => ProjectExtracts.Written(new NpmExtractor(), "package.json", $$"""{ "scripts": { "test": "{{command}}" } }""");

        foreach (var option in new[] { "-b", "--bootstrap", "--build", "-c", "-C", "--config", "--config-file", "--configFile", "--configuration", "--env-file", "--opts", "-p", "--project", "--tsconfig" })
        {
            Assert.Equal(["1: a/b.json"], Given($"cross-env A=b npx jest {option} a/b.json c/d.json"));
            Assert.Equal(["1: a/b.json"], Given($"jest {option}=a/b.json"));
        }

        foreach (var option in new[] { "-r", "--require", "--import", "--loader", "--experimental-loader" })
        {
            Assert.Equal(["1: a.js | a.js.js | a.js.cjs | a.js.mjs | a.js.ts | a.js.cts | a.js.mts | a.js.jsx | a.js.tsx | a.js.json"], Given($"node {option} ./a.js b.js"));
        }

        Assert.Equal(["1: a.json", "1: b.json"], Given("node_modules\\\\.bin\\\\jest.cmd --config 'a.json' && mocha --config=\\\"b.json\\\""));
        Assert.Equal(["1: a/b.json"], Given("./node_modules/.bin/vitest --config a\\\\b.json"));
        Assert.Empty(Given("eslint -c a.json; jest | prettier --config b.json & tsc --watch c.json --outDir d.json"));
        Assert.Empty(Given("jest --config --watch a.json -c *.json --project={a.json} --config=https://a.example/b.json --config /a.json --config C:/a.json"));
        Assert.Equal(["1: a.json | a.json/tsconfig.json"], ProjectExtracts.Written(new NpmExtractor(), "package.json", "{ \"scripts\": { \"a\": [\"tsc -p a.json\", 1], \"b\": null } }"));

        foreach (var compiler in new[] { "tsc", "vue-tsc" })
        {
            foreach (var option in new[] { "-b", "--build", "-p", "--project" })
            {
                Assert.Equal(["1: a/b | a/b/tsconfig.json"], Given($"npx {compiler} {option} ./a/b"));
                Assert.Equal(["1: a/b | a/b/tsconfig.json"], Given($"{compiler} {option}=a/b"));
            }
        }

        Assert.Equal(["1: a | a/tsconfig.json", "1: b | b/tsconfig.json", "1: c"], Given("tsc -b a --verbose b && jest -p c d"));
        Assert.Equal(["1: a | a/tsconfig.json", "1: b.js"], Given("tsc -p a c --outDir d --config b.js; tsc e"));
    }

    /// <summary>Linked, a compiler given a project by its directory imports the configuration there.</summary>
    [Fact]
    public void Linked_AScriptThatBuildsTheProjectOfADirectory_ImportsItsConfiguration()
        => Assert.Equal(
            [("file:package.json", "file:packages/a/tsconfig.json", 1)],
            Link(("package.json", "{ \"scripts\": { \"build\": \"tsc -b packages/a\" } }"), ("packages/a/tsconfig.json", "{}"))
                .Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));

    /// <summary>
    /// What can be no name is none: a package called by a blank or over several lines is named by its file and roots no
    /// address, and a dependency so called is no reference. An address longer than any path is no root.
    /// </summary>
    [Fact]
    public void WhatCanBeNoName_IsNone_AndAnAddressLongerThanAnyPathIsNoRoot()
    {
        const string Dependencies = """ "dependencies": { " ": "1", "\n": "1", "b": "1" } """;

        foreach (var name in new[] { "\" \"", "\"a\\nb\"" })
        {
            var text = $"{{ \"name\": {name}, {Dependencies}}}";
            var extract = Read("package.json", text);

            Assert.Equal(("package.json", "package.json"), (Assert.Single(extract.Nodes).Name, extract.Nodes[0].Signature));
            Assert.Equal(["b"], extract.References.Select(reference => reference.Name));
            Assert.Empty(extract.AddressRoots);
            Assert.Null(extract.WithDigests(text).Problem("npm", 1));
        }

        var longest = new string('a', ProjectFiles.LongestPath - 2);

        Assert.Equal([$"{longest}/b"], Read("package.json", $$"""{ "name": "{{longest}}", "exports": { "./b": "./x.js", "./cc": "./y.js" } }""").AddressRoots
            .Select(root => root.Prefix).Where(prefix => prefix != longest).Distinct());
    }

    /// <summary>
    /// What a package's <c>files</c> list is what it takes in, from its directory: a directory's everything in it, those a
    /// wildcard names among them, less each exclusion no later entry may bring back. One with no <c>files</c>, none, or
    /// nothing in them takes nothing in.
    /// </summary>
    [Fact]
    public void WhatAPackagesFilesList_IsWhatItTakesIn()
    {
        string[] Packed(string files) => ProjectExtracts.Items(Read("lib/package.json", $"{{\n\"files\": {files}\n}}").Items);

        Assert.Equal(
            ["2: dist, dist/**, lib/**, types/*.d.ts, types/*.d.ts/**, README.md, README.md/**, bin/** - dist/test, dist/test/**, **/*.map, **/*.map/**"],
            Packed("""["!before", "/dist/", "./lib/*", "types/*.d.ts", "README.md", "bin/**", "!dist/test", "!**/*.map"]"""));
        Assert.Equal(["2: **"], Packed("""["."]"""));
        Assert.Equal(["2: **"], Packed("""["*"]"""));
        Assert.Empty(Packed("""["", "!dist", "../out/../../up", 1]"""));
        Assert.Empty(Packed("[]"));
        Assert.Empty(Packed("\"dist\""));
        Assert.Null(Read("package.json", "{}").Items);
    }

    /// <summary>
    /// Linked, a package imports each configuration the tree holds, the first file a module is of those it is tried as,
    /// and none of its own code; what it packs it includes.
    /// </summary>
    [Fact]
    public void Linked_APackageImportsItsConfigurations_AndIncludesWhatItPacks()
    {
        var linked = Link(
            ("package-lock.json", "{}"),
            ("lib/package.json", "{\n  \"main\": \"./index.js\",\n  \"files\": [\"data\"],\n  \"jest\": { \"setupFiles\": [\"./setup\"] }\n}"),
            ("lib/jest.config.js", "module.exports = {};"),
            ("lib/setup.ts", "export {};"),
            ("lib/setup/index.js", "exports.a = 1;"),
            ("lib/index.js", "exports.b = 1;"),
            ("lib/data/a.json", "{}"));

        Assert.Equal(
            [("file:lib/package.json", "file:lib/jest.config.js", 1), ("file:lib/package.json", "file:lib/setup.ts", 4), ("file:lib/package.json", "file:package-lock.json", 1)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)).OrderBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal(
            [new CodeEdge("npm:lib/package.json", new CodeFileSet("lib/data/**").Id, CodeEdgeKinds.Includes, 3, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Includes));
    }

    private static FileExtract Read(string path, string text) => new NpmExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>The files linked together, each read by the implementation that claims it.</summary>
    internal static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => CodeGraphExtractors.OfThisBuild.ClaimantsOf(file.Path)[0].Extractor)
            .Zip(files, (extractor, file) => new CodeGraphFile(file.Path, extractor.Language, extractor.Extract(new CodeFileInput(file.Path, file.Text))))]);
}
