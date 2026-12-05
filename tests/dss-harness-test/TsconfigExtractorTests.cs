using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>A TypeScript project's tsconfig.json, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class TsconfigExtractorTests : CodeGraphExtractorContractTests<TsconfigExtractor>
{
    private const string Root = """
        // The repository's projects.
        {
          "compilerOptions": {
            "baseUrl": "./",
            /* Where a bare import is looked for. */
            "paths": {
              "@app/*": ["src/*", "./generated/*",],
              "@config": ["config/index.ts"],
              "*": ["types/*"],
              "@bad/*/x": ["bad/*/x"],
            },
          },
          "references": [
            { "path": "./packages/shapes" },
            { "path": "web/jsconfig.json" },
            { "path": "../outside" },
          ],
        }
        """;

    private const string Shapes = """
        {
          "extends": "../../tsconfig.json",
          "compilerOptions": { "composite": true }
        }
        """;

    private const string Web = """
        { "compilerOptions": { "checkJs": true } }
        """;

    private const string Apps = """
        {
          "extends": ["../tsconfig", "@acme/base"],
          "files": ["../web/jsconfig.json"],
          "include": ["../shared/*/src", "${configDir}/../lib"],
          "exclude": ["../lib/no"]
        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("apps/tsconfig.json", Apps)
        {
            Edges =
            [
                new("file:apps/tsconfig.json", "file:tsconfig.json", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
                new("tsconfig:apps/tsconfig.json", "file:web/jsconfig.json", CodeEdgeKinds.Includes, 3, CodeConfidences.Exact),
            ],
        },
        new("tsconfig.json", Root)
        {
            Nodes = [new("tsconfig:tsconfig.json", CodeNodeKinds.Project, (1, 18))],
            Edges =
            [
                new("tsconfig:tsconfig.json", "tsconfig:packages/shapes/tsconfig.json", CodeEdgeKinds.ProjectReference, 14, CodeConfidences.Unique),
                new("tsconfig:tsconfig.json", "tsconfig:web/jsconfig.json", CodeEdgeKinds.ProjectReference, 15, CodeConfidences.Unique),
            ],
        },
        new("packages/shapes/tsconfig.json", Shapes)
        {
            Nodes = [new("tsconfig:packages/shapes/tsconfig.json", CodeNodeKinds.Project, (1, 4))],
            Edges = [new("file:packages/shapes/tsconfig.json", "file:tsconfig.json", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact)],
        },
        new("web/jsconfig.json", Web) { Nodes = [new("tsconfig:web/jsconfig.json", CodeNodeKinds.Project, (1, 1))] },
    ];

    /// <summary>
    /// A project is named by its path, comments and trailing commas read as TypeScript reads them; each project its
    /// references name is a reference by that project's path - a directory's tsconfig.json or the file named - one out of
    /// the tree none; each path mapping is a local root from its baseUrl, each place in turn - a pattern whose * ends it a
    /// directory's, one with no * a file's, the catch-all and any other pattern none.
    /// </summary>
    [Fact]
    public void AProject_ReferencesWhatItsReferencesName_AndRootsEachPathMapping()
    {
        var extract = Read("tsconfig.json", Root);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal(("tsconfig.json", "tsconfig.json"), (node.Name, node.Signature));
        Assert.Equal(
            [("packages/shapes/tsconfig.json", 14), ("web/jsconfig.json", 15)],
            extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.Equal(
            [("@app/", "src", false), ("@app/", "generated", false), ("@config", "config/index.ts", true)],
            extract.AddressRoots.Select(root => (root.Prefix, root.Directory, root.Whole)));
        Assert.All(extract.AddressRoots, root => Assert.True(root.Local));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A pattern whose * ends it maps every address it begins - with or without a / before its * - to a place whose *
    /// follows a / and ends it, and no other, nor a pattern and a place of which one has a * and the other none; a pattern
    /// with no * maps its one address to each path TypeScript and Node try its place as: as written, with each of their
    /// extensions, then as a directory's index with each.
    /// </summary>
    [Fact]
    public void APathMapping_IsADirectorysWhereItsStarEndsIt_AndAFilesTriedAsTypeScriptAndNodeTryAPath()
    {
        var extract = Read("tsconfig.json", """{ "compilerOptions": { "paths": { "@lib*": ["lib/*"], "@bad/*": ["src/bad*"], "@icons/*": ["src/icons/*.svg"], "@mid/*": ["src/*/index"], "@one": ["src/*"], "@many/*": ["src/one.ts"], "@mid*/x": ["src/*"], "@cfg": ["src/config"] } } }""");

        Assert.Equal([("@lib", "lib")], extract.AddressRoots.Where(root => !root.Whole).Select(root => (root.Prefix, root.Directory)));
        Assert.Equal(
            [
                "src/config", "src/config.ts", "src/config.tsx", "src/config.d.ts", "src/config.js", "src/config.jsx", "src/config.mjs", "src/config.cjs",
                "src/config.json", "src/config/index.ts", "src/config/index.tsx", "src/config/index.d.ts", "src/config/index.js", "src/config/index.jsx",
                "src/config/index.mjs", "src/config/index.cjs", "src/config/index.json",
            ],
            extract.AddressRoots.Where(root => root.Whole).Select(root => root.Directory));
    }

    /// <summary>A baseUrl the mappings are from - one written with ./, one with a trailing separator, one with a backslash, a parent's - joins each place to one clean path, a place written with a backslash too.</summary>
    [Fact]
    public void ABaseUrl_JoinsEachPlaceToOneCleanPath()
    {
        foreach (var (baseUrl, place, directory) in new[]
        {
            ("./", "./src/*", "src"), (".", "src/*", "src"), ("lib/", "./src/*", "lib/src"), ("lib\\\\", "src/*", "lib/src"), ("..", "shared/*", "../shared"), ("./", "*", "."), (".", "src\\\\*", "src"),
        })
        {
            var extract = Read("app/tsconfig.json", $$"""{ "compilerOptions": { "baseUrl": "{{baseUrl}}", "paths": { "@x/*": ["{{place}}"] } } }""");

            Assert.Equal(directory, Assert.Single(extract.AddressRoots).Directory);
        }
    }

    /// <summary>A mapping of a blank address or to a blank place is no root, and neither is one declared again.</summary>
    [Fact]
    public void ABlankMapping_IsNoRoot_AndOneDeclaredAgain_IsOne()
    {
        var extract = Read("tsconfig.json", """{ "compilerOptions": { "paths": { " *": ["a/*"], "@a/*": ["./ /*", "a/*", "./a/*"], " ": ["a.ts"], "@b/*": ["b/*", "a/../b/*"] } } }""");

        Assert.Equal([("@a/", "a"), ("@b/", "b")], extract.AddressRoots.Select(root => (root.Prefix, root.Directory)));
        Assert.Null(extract.Problem("tsconfig", 1));
    }

    /// <summary>A place that is longer than any path from the directory the mappings are from is no root.</summary>
    [Fact]
    public void APlaceLongerThanAnyPath_IsNoRoot()
    {
        var longest = new string('a', ProjectFiles.LongestPath - 4);

        Assert.Equal(
            [("@x/", $"{longest}/b")],
            Read("tsconfig.json", $$"""{ "compilerOptions": { "baseUrl": "{{longest}}", "paths": { "@x/*": ["b/*"], "@y/*": ["bb/*"] } } }""").AddressRoots
                .Select(root => (root.Prefix, root.Directory)));
    }

    /// <summary>
    /// A file that is no JSON object - one that does not parse, an array, nothing - is a project named by its path, nothing
    /// in it read, the line it stops at marked dynamic.
    /// </summary>
    [Fact]
    public void AFileThatIsNoObject_IsAProject_NothingReadAndTheLineItStopsAtMarked()
    {
        foreach (var (text, line) in new[] { ("{\n  \"references\": [\n    { \"path\": \"a\" \n    { \"path\": \"b\" }\n", 4), ("[{ \"path\": \"a\" }]", 1), ("", 1) })
        {
            var extract = Read("tsconfig.json", text);

            Assert.Equal("tsconfig.json", Assert.Single(extract.Nodes).Name);
            Assert.Empty(extract.References);
            Assert.Empty(extract.AddressRoots);
            var mark = Assert.Single(extract.Dynamic);

            Assert.Equal((line, JsonOutline.NotAnObject, true), (mark.Line, mark.Kind, mark.Unread));
            Assert.Empty(extract.Imports);
            Assert.Null(extract.Items);
            CodeGraphContract.Signed(new TsconfigExtractor(), extract, "tsconfig.json");
        }
    }

    /// <summary>
    /// A bare import a path mapping gives finds its file: each place the mapping lists tried in turn until one holds it, a
    /// file's mapping the file it names - as TypeScript and Node try it, with an extension before as a directory's index -
    /// and nothing under it, from the directory the configuration is in.
    /// </summary>
    [Fact]
    public void ABareImportAPathMappingGives_FindsTheFirstPlaceThatHoldsIt()
    {
        var linked = NpmExtractorTests.Link(
            ("web/tsconfig.json", """{ "compilerOptions": { "paths": { "@app/*": ["src/*", "generated/*"], "@config": ["config/index.ts"], "@settings": ["settings"], "jquery": ["vendor/jquery/dist/jquery"], "@data": ["data"] } } }"""),
            ("web/data.mjs", "export const data = 1;"),
            ("web/data/index.ts", "export const data = 2;"),
            ("web/settings/index.ts", "export const settings = 1;"),
            ("web/vendor/jquery/dist/jquery.js", "var $ = 1;"),
            ("web/src/util.ts", "export function util() {}"),
            ("web/generated/util.ts", "export function util() {}"),
            ("web/generated/api.ts", "export function api() {}"),
            ("web/config/index.ts", "export const config = 1;"),
            ("web/config/more.ts", "export const more = 1;"),
            ("web/main.ts", """
                import { util } from '@app/util';
                import { api } from '@app/api';
                import { config } from '@config';
                import { more } from '@config/more';
                export function go() { util(); api(); }
                import { settings } from '@settings';
                import $ from 'jquery';
                import { data } from '@data';
                """));

        Assert.Equal(
            [
                ("file:web/main.ts", "file:web/src/util.ts", 1), ("file:web/main.ts", "file:web/generated/api.ts", 2), ("file:web/main.ts", "file:web/config/index.ts", 3),
                ("file:web/main.ts", "file:web/settings/index.ts", 6), ("file:web/main.ts", "file:web/vendor/jquery/dist/jquery.js", 7),
                ("file:web/main.ts", "file:web/data.mjs", 8),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
        Assert.Contains(new CodeEdge("typescript:web/main.ts.go", "typescript:web/src/util.ts.util", CodeEdgeKinds.Calls, 5, CodeConfidences.Unique), linked.Edges);
        Assert.Contains(new CodeEdge("typescript:web/main.ts.go", "typescript:web/generated/api.ts.api", CodeEdgeKinds.Calls, 5, CodeConfidences.Unique), linked.Edges);
    }

    /// <summary>
    /// A project's path mappings are its own files': two apps mapping one pattern each find their own file, a file in no
    /// project's directory finds none by them, the nearest project's mapping comes before a farther one's, and a mapping
    /// before a package of the repository by the same name.
    /// </summary>
    [Fact]
    public void AProjectsPathMappings_AreItsOwnFiles_TheNearestFirst_BeforeAPackage()
    {
        var linked = NpmExtractorTests.Link(
            ("apps/a/tsconfig.json", """{ "compilerOptions": { "paths": { "@/*": ["./src/*"] } } }"""),
            ("apps/a/src/components/Button.tsx", "export function Button() {}"),
            ("apps/b/tsconfig.json", """{ "compilerOptions": { "paths": { "@/*": ["./src/*"] } } }"""),
            ("apps/b/src/components/Button.tsx", "export function Button() {}"),
            ("apps/b/src/page.tsx", "import { Button } from '@/components/Button';"),
            ("tools/run.ts", "import { Button } from '@/components/Button';"),
            ("libs/tsconfig.json", """{ "compilerOptions": { "paths": { "@acme/ui": ["shim/ui.ts"], "@x/*": ["outer/*"] } } }"""),
            ("libs/shim/ui.ts", "export const ui = 1;"),
            ("libs/outer/y.ts", "export const y = 1;"),
            ("libs/inner/tsconfig.json", """{ "compilerOptions": { "paths": { "@x/*": ["near/*"] } } }"""),
            ("libs/inner/near/y.ts", "export const y = 1;"),
            ("libs/inner/use.ts", "import { y } from '@x/y';\nimport { ui } from '@acme/ui';"),
            ("packages/ui/package.json", """{ "name": "@acme/ui", "main": "index.ts" }"""),
            ("packages/ui/index.ts", "export const ui = 2;"));

        Assert.Equal(
            [
                ("file:apps/b/src/page.tsx", "file:apps/b/src/components/Button.tsx", 1), ("file:libs/inner/use.ts", "file:libs/inner/near/y.ts", 1),
                ("file:libs/inner/use.ts", "file:libs/shim/ui.ts", 2),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>A configuration at the tree's top maps the bare imports of every file in the tree.</summary>
    [Fact]
    public void ATopProjectsPathMappings_AreEveryFiles()
    {
        var linked = NpmExtractorTests.Link(
            ("tsconfig.json", """{ "compilerOptions": { "paths": { "@/*": ["src/*"] } } }"""),
            ("src/util.ts", "export function util() {}"),
            ("tools/run.ts", "import { util } from '@/util';"));

        Assert.Equal(
            [("file:tools/run.ts", "file:src/util.ts", 1)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// A project imports each configuration it extends - by its path, its extension the file's where it writes none, or
    /// by its package's name, as the file it names there or the package's own - and each it references that is named
    /// otherwise, one that is a project's an edge to that project alone.
    /// </summary>
    [Fact]
    public void AProject_ImportsWhatItExtends_AndWhatItReferencesThatIsNoProject()
    {
        Assert.Equal(["1: ../base.json"], ProjectExtracts.Imports(Read("app/tsconfig.json", """{ "extends": "../base.json" }""").Imports));
        Assert.Equal(
            [
                "3: ../base | ../base.json",
                "4: address @acme/config/strict.json",
                "5: address base | base.json | base/tsconfig.json",
                "7: other.json",
            ],
            ProjectExtracts.Imports(Read("app/tsconfig.json", """
                {
                  "extends": [
                    "../base",
                    "@acme/config/strict.json",
                    "base"
                  ],
                  "references": [{ "path": "./other.json" }, { "path": "./lib" }, { "path": "web/jsconfig.json" }, { "path": "../x/tsconfig.json" }]
                }
                """).Imports.OrderBy(import => import.Line)));
    }

    /// <summary>
    /// A project takes in what its files and its include name outside its directory, the directory of the configuration
    /// written as a variable or not, less what its exclude does there - of what it includes, not of its files - and
    /// nothing it holds there already: a name its include or its exclude ends with, the file and everything in the
    /// directory of that name, and one of its files, the file alone.
    /// </summary>
    [Fact]
    public void WhatAProjectHoldsOutsideItsDirectory_IsWhatItTakesIn()
    {
        Assert.Equal(
            ["2: ../types/a.d.ts", "3: ../shared, ../shared/**, ../lib/**/*, ../kit/*/src, ../kit/*/src/**, ../kit/*, ../more/src, ../more/src/** - ../lib/test, ../lib/test/**"],
            ProjectExtracts.Items(Read("app/tsconfig.json", """
                {
                  "files": ["main.ts", "../types/a.d.ts"],
                  "include": ["src/**/*", "../shared", "../lib/**/*", "../kit/*/src", "../kit/*", "${configDir}/../more/src", "${configDir}/own", "../app/in"],
                  "exclude": ["node_modules", "../lib/test"]
                }
                """).Items));
        Assert.Null(Read("app/tsconfig.json", """{ "include": ["src"], "exclude": ["../lib"] }""").Items);
    }

    /// <summary>
    /// Linked, a project imports the configuration it extends where the tree holds it: the first of those its path is
    /// tried as, and the one a package of the tree holds.
    /// </summary>
    [Fact]
    public void Linked_AProjectImportsTheConfigurationItExtends()
    {
        var linked = NpmExtractorTests.Link(
            ("app/tsconfig.json", "{ \"extends\": [\n\"../base\",\n\"@acme/config/strict\",\n\"@acme/config\",\n\"@outside/config\"] }"),
            ("base.json", "{}"),
            ("config/package.json", """{ "name": "@acme/config" }"""),
            ("config/strict.json", "{}"),
            ("config/tsconfig.json", "{}"));

        Assert.Equal(
            [("file:app/tsconfig.json", "file:base.json", 2), ("file:app/tsconfig.json", "file:config/strict.json", 3), ("file:app/tsconfig.json", "file:config/tsconfig.json", 4)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
        Assert.DoesNotContain(CodeGraphLimit.OutsideImport, linked.Signs.Values.SelectMany(signs => signs));
    }

    private static FileExtract Read(string path, string text) => new TsconfigExtractor().Extract(new CodeFileInput(path, text));
}
